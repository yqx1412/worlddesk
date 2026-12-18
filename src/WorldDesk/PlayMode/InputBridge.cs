using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using WorldDesk.Library;

namespace WorldDesk.PlayMode;

/// <summary>
/// Captures mouse and keyboard input in play mode.
///
/// ARCHITECTURE — dedicated hook thread:
///   WH_KEYBOARD_LL and WH_MOUSE_LL are installed on a dedicated background
///   thread that has its own GetMessage/DispatchMessage loop.  This is the
///   Microsoft-recommended pattern (see LowLevelKeyboardProc remarks):
///
///     "If the application must use low level hooks, it should run the hooks on
///      a dedicated thread that passes the work off to a worker thread and then
///      immediately returns."
///
///   With the hooks on a separate thread the UI thread is NEVER blocked inside
///   the SendMessage delivery Windows uses to call the hook.  That means
///   SynchronizationContext.Post from the hook callback lands on the UI thread
///   immediately after the callback returns — fixing every previous "keyboard
///   still captured" report where BeginInvoke/SyncContext.Post was queued into
///   a thread already stuck inside SendMessage.
///
/// MSDN note on GetAsyncKeyState:
///   "When this callback is called, the asynchronous state of the key cannot
///    be determined by calling GetAsyncKeyState."
///   We therefore track Ctrl manually from the event stream instead of calling
///   GetAsyncKeyState.  LLKHF_ALTDOWN in the struct flags is reliable.
/// </summary>
public sealed class InputBridge : IDisposable
{
    // ── P/Invokes ────────────────────────────────────────────────────────────

    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint threadId);
    [DllImport("user32.dll")] static extern bool   UnhookWindowsHookEx(IntPtr hHook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hHook, int nCode, IntPtr wP, IntPtr lP);
    [DllImport("user32.dll")] static extern bool   SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint dwFlags);
    [DllImport("user32.dll")] static extern bool   GetMonitorInfo(IntPtr hMon, ref MONITORINFO mi);
    [DllImport("user32.dll")] static extern short  GetKeyState(int vk);  // called on UI thread only
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string? n);
    [DllImport("kernel32.dll")] static extern uint  GetCurrentThreadId();

    // Required for the dedicated hook thread's own message pump
    [DllImport("user32.dll")] static extern int  GetMessage(out MSG lpMsg, IntPtr hWnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG lpMsg);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG lpmsg);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint idThread, uint Msg, IntPtr wParam, IntPtr lParam);

    delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    struct MSLLHOOKSTRUCT { public int x, y; public uint mouseData, flags, time; public IntPtr extra; }

    [StructLayout(LayoutKind.Sequential)]
    struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr extra; }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public uint cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    const int WH_KEYBOARD_LL = 13;
    const int WH_MOUSE_LL    = 14;
    const int HC_ACTION      = 0;
    const int WM_KEYDOWN     = 0x0100;
    const int WM_KEYUP       = 0x0101;
    const int WM_SYSKEYDOWN  = 0x0104;
    const int WM_SYSKEYUP    = 0x0105;
    const int WM_MOUSEMOVE   = 0x0200;
    const int WM_LBUTTONDOWN = 0x0201;
    const int WM_LBUTTONUP   = 0x0202;
    const int WM_RBUTTONDOWN = 0x0204;
    const int WM_RBUTTONUP   = 0x0205;
    const int WM_MBUTTONDOWN = 0x0207;
    const int WM_MBUTTONUP   = 0x0208;
    const uint LLKHF_ALTDOWN = 0x20;
    const int VK_TAB         = 0x09;
    const uint WM_QUIT       = 0x0012;

    // Keys forwarded to the world in play mode.
    // The world's world.json "controls" extends this base set via SetWorldControls().
    static readonly HashSet<uint> DefaultGameKeys = new()
    {
        0x57, 0x41, 0x53, 0x44,       // W A S D
        0x45, 0x51,                    // E Q  (up / down)
        0x25, 0x26, 0x27, 0x28,       // ← ↑ → ↓
        0x20,                          // Space (jump)
        0xA0, 0xA1, 0x10,             // LShift, RShift, Shift
        0xA2, 0xA3, 0x11,             // LCtrl,  RCtrl,  Ctrl
        0x31, 0x32, 0x33, 0x34, 0x35, // 1-5
        0x70, 0x71, 0x72, 0x73,       // F1-F4
        0x46, 0x52, 0x47,             // F R G
    };

    // Active set — updated by SetWorldControls(); always a superset of DefaultGameKeys.
    HashSet<uint> _gameKeys = DefaultGameKeys;

    // ── Fields ────────────────────────────────────────────────────────────────

    readonly IntPtr _hwnd;

    // Captured on the UI thread at construction; used to post work back to it.
    readonly SynchronizationContext? _uiContext;

    CoreWebView2? _webView;         // set/read on UI thread; captured before posting

    // volatile: written from either thread, read from either thread
    volatile bool _active;
    volatile bool _passThrough;     // true → callbacks pass everything through immediately


    // Hook-thread-only state (no synchronisation needed)
    uint    _hookThreadId;
    IntPtr  _mouseHook, _kbHook;
    HookProc? _mouseCb, _kbCb;
    int     _physCenterX, _physCenterY;
    bool    _skipNextMouseMove;
    int     _virtualX, _virtualY;
    bool  _ctrlHeld;              // manual tracking — GetAsyncKeyState unreliable in LL callback
    float _mouseScale = 0.005f;  // base 0.005 × sensitivity multiplier

    public Action? OnExitRequested;
    public Action? OnRestoreFocus;    // called from hook thread while still handling key event

    // ── Construction ─────────────────────────────────────────────────────────

    public InputBridge(IntPtr hwnd)
    {
        _hwnd       = hwnd;
        // SynchronizationContext.Current is the WinForms WindowsFormsSynchronizationContext
        // when called from OnLoad — capture it now so the hook thread can post to it.
        _uiContext  = SynchronizationContext.Current;
    }

    public void SetWebView(CoreWebView2 wv) => _webView = wv;

    /// <summary>Apply a sensitivity multiplier (1.0 = default). Thread-safe.</summary>
    public void SetSensitivity(float s) =>
        _mouseScale = 0.005f * Math.Clamp(s, 0.1f, 5.0f);

    /// <summary>Set the raw mouse scale directly (e.g. 0.005 = default). Thread-safe.</summary>
    public void SetRawMouseScale(float v) =>
        _mouseScale = Math.Clamp(v, 0.0001f, 0.020f);

    /// <summary>
    /// Called when a world is loaded. Builds the forwarding key set from:
    /// 1. The default WASD/arrow base set.
    /// 2. Values in world.json "controls" (DOM codes like "KeyR", "ShiftLeft") — these
    ///    are the keys the world actually listens to.
    /// 3. User-added "extraCapture" entries (DOM key names like "1", "ArrowLeft").
    /// Pass null to reset to defaults.
    /// </summary>
    public void SetWorldControls(WorldJson? meta)
    {
        if (meta == null) { _gameKeys = DefaultGameKeys; return; }

        var keys = new HashSet<uint>(DefaultGameKeys);

        // Controls values are DOM code strings like "KeyR", "ShiftLeft", "Digit1"
        // If the user has a keyBinding override for an action, use that key instead,
        // and remove the original default key so only the override works.
        if (meta.Controls != null)
        {
            foreach (var (action, defaultCode) in meta.Controls)
            {
                var userCode = meta.KeyBindings?.GetValueOrDefault(action);
                var code = userCode ?? defaultCode;
                var vk = DomCodeToVk(code);
                if (vk.HasValue) keys.Add(vk.Value);

                // If overridden, drop the original default key from the forwarded set.
                if (userCode != null && !string.Equals(userCode, defaultCode, StringComparison.OrdinalIgnoreCase))
                {
                    var origVk = DomCodeToVk(defaultCode);
                    if (origVk.HasValue) keys.Remove(origVk.Value);
                }
            }
        }

        // ExtraCapture entries are DOM key names like "1", "ArrowLeft", "f"
        if (meta.ExtraCapture != null)
        {
            foreach (var name in meta.ExtraCapture)
            {
                var vk = VkCodes.KeyNameToVk(name);
                if (vk.HasValue) keys.Add(vk.Value);
            }
        }

        _gameKeys = keys;
    }

    /// <summary>Convert a DOM code string (e.g. "KeyR", "ShiftLeft", "Digit1") to a VK code.</summary>
    static uint? DomCodeToVk(string code)
    {
        if (code.StartsWith("Key", StringComparison.OrdinalIgnoreCase) && code.Length == 4)
            return VkCodes.KeyNameToVk(code[3..].ToLower());   // "KeyR" → "r"
        if (code.StartsWith("Digit", StringComparison.OrdinalIgnoreCase) && code.Length == 6)
            return VkCodes.KeyNameToVk(code[5..]);              // "Digit1" → "1"
        return VkCodes.KeyNameToVk(code);                       // "ArrowLeft", "ShiftLeft", etc.
    }

    // ── Public API ────────────────────────────────────────────────────────────

    public void Enable()
    {
        if (_active) return;
        _active      = true;
        _passThrough = false;

        _ctrlHeld = false;
        UpdatePhysCenter();
        // Reset virtual cursor to screen centre so the first click of a new
        // play session fires at a known position, not wherever last session left off.
        _virtualX = _physCenterX;
        _virtualY = _physCenterY;

        var t = new Thread(HookThreadProc) { IsBackground = true, Name = "WorldDesk-HookThread" };
        t.Start();
    }

    public void Disable()
    {
        if (!_active) return;
        _active      = false;
        _passThrough = true;

        // Ask the hook thread's message loop to exit — it will unhook in its finally block.
        if (_hookThreadId != 0)
            PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
    }

    public void Dispose() => Disable();

    // ── Hook thread ───────────────────────────────────────────────────────────

    void HookThreadProc()
    {
        _hookThreadId = GetCurrentThreadId();

        IntPtr mod = GetModuleHandle(null);
        _mouseCb   = MouseHook;
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseCb, mod, 0);
        _kbCb      = KeyboardHook;
        _kbHook    = SetWindowsHookEx(WH_KEYBOARD_LL, _kbCb, mod, 0);

        // Place cursor at screen centre once so the first delta is from centre.
        SetCursorPos(_physCenterX, _physCenterY);
        _skipNextMouseMove = true;
        _virtualX = _physCenterX;
        _virtualY = _physCenterY;

        // Pump messages.  WM_QUIT (from Disable or from an exit key) breaks the loop.
        MSG msg;
        while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }

        // Unhook after the loop exits
        var mh = _mouseHook; _mouseHook = IntPtr.Zero;
        var kh = _kbHook;    _kbHook    = IntPtr.Zero;
        if (mh != IntPtr.Zero) UnhookWindowsHookEx(mh);
        if (kh != IntPtr.Zero) UnhookWindowsHookEx(kh);
    }

    // ── Mouse hook (hook thread) ───────────────────────────────────────────────

    IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode == HC_ACTION && !_passThrough && (int)wParam == WM_MOUSEMOVE)
        {
            if (_skipNextMouseMove)
            {
                _skipNextMouseMove = false;
            }
            else
            {
                var s = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                int dx = s.x - _physCenterX;
                int dy = s.y - _physCenterY;
                if (dx != 0 || dy != 0)
                {
                    DispatchMouse(dx, dy);
                    _skipNextMouseMove = true;
                    SetCursorPos(_physCenterX, _physCenterY);
                }
            }
        }
        else if (nCode == HC_ACTION && !_passThrough)
        {
            int msg = (int)wParam;
            if (msg is WM_LBUTTONDOWN or WM_LBUTTONUP
                    or WM_RBUTTONDOWN or WM_RBUTTONUP
                    or WM_MBUTTONDOWN or WM_MBUTTONUP)
            {
                bool isDown = msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN;
                int button  = msg switch
                {
                    WM_LBUTTONDOWN or WM_LBUTTONUP => 0,
                    WM_MBUTTONDOWN or WM_MBUTTONUP => 1,
                    WM_RBUTTONDOWN or WM_RBUTTONUP => 2,
                    _                              => 0,
                };
                DispatchClick(button, isDown);
                return new IntPtr(1);   // swallow — prevent click reaching desktop
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    void DispatchMouse(int dx, int dy)
    {
        float fx = dx * _mouseScale;
        float fy = dy * _mouseScale;
        _virtualX += (int)fx;
        _virtualY += (int)fy;

        // Capture values — the posted delegate runs on a different thread.
        int   capX  = _virtualX, capY  = _virtualY;
        float capFx = fx,        capFy = fy;
        var   wv    = _webView;
        if (wv == null) return;

        // CoreWebView2 must be called from the UI thread.
        _uiContext?.Post(_ =>
        {
            if (wv == null) return;
            var js = $"(function(){{var t=document.querySelector('canvas')||document;" +
                     $"t.dispatchEvent(new MouseEvent('mousemove',{{" +
                     $"clientX:{capX},clientY:{capY}," +
                     $"movementX:{capFx:F2},movementY:{capFy:F2}," +
                     $"bubbles:true,cancelable:true}}))}})();";
            _ = wv.ExecuteScriptAsync(js);
        }, null);
    }

    void DispatchClick(int button, bool isDown)
    {
        int capX = _virtualX, capY = _virtualY;
        var wv   = _webView;
        if (wv == null) return;

        _uiContext?.Post(_ =>
        {
            if (wv == null) return;
            // 'buttons' bitmask (held-down state): left=1, right=2, middle=4
            int held = isDown ? button switch { 0 => 1, 2 => 2, 1 => 4, _ => 0 } : 0;
            string type = isDown ? "mousedown" : "mouseup";
            string js =
                $"(function(){{var t=document.querySelector('canvas')||document;" +
                $"t.dispatchEvent(new MouseEvent('{type}',{{" +
                $"button:{button},buttons:{held}," +
                $"clientX:{capX},clientY:{capY}," +
                $"bubbles:true,cancelable:true}}));" +
                (!isDown && button == 0
                    ? $"t.dispatchEvent(new MouseEvent('click',{{" +
                      $"button:0,buttons:0,clientX:{capX},clientY:{capY}," +
                      $"bubbles:true,cancelable:true}}));"
                    : "") +
                $"}})();";
            _ = wv.ExecuteScriptAsync(js);
        }, null);
    }

    // ── Keyboard hook (hook thread) ────────────────────────────────────────────

    IntPtr KeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode != HC_ACTION)
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);

        int msg    = (int)wParam;
        bool isDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
        bool isUp   = msg == WM_KEYUP   || msg == WM_SYSKEYUP;
        if (!isDown && !isUp)
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);

        var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);

        // Track Ctrl manually — MSDN explicitly states GetAsyncKeyState is unreliable
        // when called from inside a WH_KEYBOARD_LL callback ("called before the
        // asynchronous state of the key is updated").
        if (k.vkCode is 0xA2 or 0xA3 or 0x11)   // LCtrl, RCtrl, VK_CONTROL
            _ctrlHeld = isDown;

        bool altDown = (k.flags & LLKHF_ALTDOWN) != 0;

        // Immediate pass-through once we are winding down.
        if (_passThrough)
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);

        // ── Exit conditions ───────────────────────────────────────────────────

        if (isDown && k.vkCode == VK_TAB && altDown)
        {
            TriggerExit();
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);  // let Alt+Tab switch windows
        }

        if (isDown && k.vkCode == 0x50 && altDown && _ctrlHeld)    // Ctrl+Alt+P
        {
            TriggerExit();
            return new IntPtr(1);
        }

        // ── Game-key whitelist ────────────────────────────────────────────────

        if (!_gameKeys.Contains(k.vkCode))
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);

        // Forward to the world via the UI thread.
        uint capturedVk   = k.vkCode;
        uint capturedScan = k.scanCode;
        bool capturedUp   = isUp;
        var  wv           = _webView;
        if (wv != null)
        {
            _uiContext?.Post(_ =>
            {
                if (wv == null) return;
                // GetKeyState is called here on the UI thread — not from inside a hook.
                bool shift = (GetKeyState(0x10) & 0x8000) != 0;
                var (key, code, keyCode) = VkCodes.Get((ushort)capturedVk, (ushort)capturedScan, shift);
                if (key == "Unidentified") return;

                string type = capturedUp ? "keyUp" : "keyDown";
                var json = JsonSerializer.Serialize(new
                {
                    type, key, code, keyCode,
                    nativeVirtualKeyCode  = (int)capturedVk,
                    windowsVirtualKeyCode = (int)capturedVk,
                    autoRepeat = false,
                });
                _ = wv.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", json);

                if (!capturedUp && key.Length == 1)
                {
                    var cj = JsonSerializer.Serialize(new
                    {
                        type = "char", key, code, keyCode,
                        nativeVirtualKeyCode  = (int)capturedVk,
                        windowsVirtualKeyCode = (int)capturedVk,
                        autoRepeat = false,
                    });
                    _ = wv.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", cj);
                }
            }, null);
        }

        return new IntPtr(1);   // consume game key
    }

    /// <summary>
    /// Called from hook callbacks on the hook thread.
    /// Sets pass-through immediately (keyboard usable at once), posts exit work
    /// to the UI thread (runs after this callback returns), then signals the hook
    /// thread's own message loop to stop.
    /// </summary>
    void TriggerExit()
    {
        _passThrough = true;    // immediate — future callback invocations pass through

        // Restore OS focus NOW, while still inside the hook callback.
        // Windows only allows SetForegroundWindow from the thread that handled
        // the last input event.  That is true here (hook thread, mid-callback)
        // but is no longer true once we post to the UI thread.
        OnRestoreFocus?.Invoke();

        // Post exit processing to UI thread.
        _uiContext?.Post(_ => OnExitRequested?.Invoke(), null);

        // Stop the hook thread's message loop.
        if (_hookThreadId != 0)
            PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    void UpdatePhysCenter()
    {
        var mi = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(MonitorFromWindow(_hwnd, 2), ref mi);
        _physCenterX = (mi.rcMonitor.Left + mi.rcMonitor.Right)  / 2;
        _physCenterY = (mi.rcMonitor.Top  + mi.rcMonitor.Bottom) / 2;
    }
}
