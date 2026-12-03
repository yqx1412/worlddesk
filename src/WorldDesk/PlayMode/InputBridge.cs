using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace WorldDesk.PlayMode;

/// <summary>
/// Captures mouse and keyboard input in play mode using low-level system hooks
/// (WH_MOUSE_LL, WH_KEYBOARD_LL).  Hooks require no specific HWND and work
/// regardless of window hierarchy — RIDEV_INPUTSINK on a WorkerW child window
/// does not reliably deliver WM_INPUT when that window is not in the foreground.
///
/// Hooks run on the calling thread's message loop (WinForms Application.Run).
/// </summary>
public sealed class InputBridge : IDisposable
{
    // ── P/Invokes ────────────────────────────────────────────────────────────

    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint threadId);
    [DllImport("user32.dll")] static extern bool   UnhookWindowsHookEx(IntPtr hHook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hHook, int nCode, IntPtr wP, IntPtr lP);
    [DllImport("user32.dll")] static extern bool   SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern short  GetKeyState(int vk);
    [DllImport("user32.dll")] static extern short  GetAsyncKeyState(int vk); // physical state, unaffected by hook consumption
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint dwFlags);
    [DllImport("user32.dll")] static extern bool   GetMonitorInfo(IntPtr hMon, ref MONITORINFO mi);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string? n);

    delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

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
    const uint LLKHF_ALTDOWN = 0x20;
    const int VK_TAB         = 0x09;
    const int VK_ESCAPE      = 0x1B;

    // Keys that are consumed in play mode and sent to the world.
    // Everything NOT in this set passes through to other apps unchanged.
    // Covers common 3D-world controls; expand for specific worlds via world.json later.
    static readonly HashSet<uint> GameKeys = new()
    {
        // Movement (WASD + ESDF left-hand + arrows)
        0x57, 0x41, 0x53, 0x44,       // W A S D
        0x45, 0x51,                    // E Q  (up / down)
        0x25, 0x26, 0x27, 0x28,       // ← ↑ → ↓
        // Action keys
        0x20,                          // Space (jump)
        0xA0, 0xA1, 0x10,             // LShift, RShift, Shift  (sprint)
        0xA2, 0xA3, 0x11,             // LCtrl,  RCtrl,  Ctrl   (crouch/down)
        // Function and number rows (some worlds use them)
        0x31, 0x32, 0x33, 0x34, 0x35, // 1-5  (hotbar / viewpoints)
        0x70, 0x71, 0x72, 0x73,       // F1-F4
        // Interaction
        0x46, 0x52, 0x47,             // F R G  (use / reload / grab)
    };

    readonly IntPtr  _hwnd;
    CoreWebView2?    _webView;
    bool             _active;
    bool             _passThrough;      // set on exit-request; makes hooks transparent immediately
    int              _physCenterX, _physCenterY;
    bool             _skipNextMouseMove;
    IntPtr           _mouseHook, _kbHook;
    HookProc?        _mouseCb, _kbCb;
    int              _virtualX, _virtualY;
    const float      MouseScale = 0.005f;

    public Action? OnExitRequested;     // set by WallpaperWindow to exit play mode

    // ── Public API ────────────────────────────────────────────────────────────

    public InputBridge(IntPtr hwnd) => _hwnd = hwnd;

    public void SetWebView(CoreWebView2 wv) => _webView = wv;

    public void Enable()
    {
        if (_active) return;
        _active      = true;
        _passThrough = false;
        _skipNextMouseMove = false;
        UpdatePhysCenter();

        IntPtr mod = GetModuleHandle(null);

        // Mouse hook: captures movement, computes delta, dispatches CDP event
        _mouseCb   = MouseHook;
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseCb, mod, 0);

        // Keyboard hook: dispatches keys to world AND blocks them from other apps
        _kbCb   = KeyboardHook;
        _kbHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbCb, mod, 0);

        // Move cursor to physical centre once so first delta is from there
        SetCursorPos(_physCenterX, _physCenterY);
        _skipNextMouseMove = true;
        _virtualX = _physCenterX;   // start virtual cursor at screen centre
        _virtualY = _physCenterY;
    }

    public void Disable()
    {
        if (!_active) return;
        DisableImmediate();
    }

    // Called from within the WH_KEYBOARD_LL callback — safe for LL hooks because
    // they don't hold the hook-chain lock the way local hooks (WH_CALLWNDPROC) do.
    // Zeroing handles BEFORE UnhookWindowsHookEx avoids any chance of re-use.
    void DisableImmediate()
    {
        _active      = false;
        _passThrough = true; // belt-and-suspenders
        var mh = _mouseHook; _mouseHook = IntPtr.Zero;
        var kh = _kbHook;    _kbHook    = IntPtr.Zero;
        if (mh != IntPtr.Zero) UnhookWindowsHookEx(mh);
        if (kh != IntPtr.Zero) UnhookWindowsHookEx(kh);
    }

    public void Dispose() => Disable();

    // ── Mouse hook ────────────────────────────────────────────────────────────

    IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode == HC_ACTION && !_passThrough && (int)wParam == WM_MOUSEMOVE && _webView != null)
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
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    void DispatchMouse(int dx, int dy)
    {
        // Scale down hardware delta — the world multiplies by 2 internally,
        // and hardware deltas can be large (e.g. 10–30 px per poll).
        float fx = dx * MouseScale;
        float fy = dy * MouseScale;
        _virtualX += (int)fx;
        _virtualY += (int)fy;
        var js = $"(function(){{var t=document.querySelector('canvas')||document;t.dispatchEvent(new MouseEvent('mousemove',{{clientX:{_virtualX},clientY:{_virtualY},movementX:{fx:F2},movementY:{fy:F2},bubbles:true,cancelable:true}}))}})();";
        _ = _webView!.ExecuteScriptAsync(js);
    }

    // ── Keyboard hook ─────────────────────────────────────────────────────────

    IntPtr KeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode != HC_ACTION)
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);

        int msg = (int)wParam;
        bool isDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
        bool isUp   = msg == WM_KEYUP   || msg == WM_SYSKEYUP;
        if (!isDown && !isUp)
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);

        var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);

        bool altDown  = (k.flags & LLKHF_ALTDOWN) != 0
                     || (GetAsyncKeyState(0x12) & 0x8000) != 0;
        bool ctrlDown = (GetAsyncKeyState(0x11) & 0x8000) != 0;

        if (isDown && ((k.vkCode == VK_TAB && altDown) || k.vkCode == VK_ESCAPE))
        {
            // Unhook immediately — WH_KEYBOARD_LL callbacks may call UnhookWindowsHookEx
            // safely; this guarantees keyboard is live before this function even returns,
            // without relying on BeginInvoke (which is unreliable on WorkerW-parented forms).
            DisableImmediate();
            OnExitRequested?.Invoke(); // sync call — hooks already gone, no re-entrancy risk
            return new IntPtr(1);      // consume Esc so it never opens Start menu
        }

        // Ctrl+Alt+P → exit play mode
        if (isDown && k.vkCode == 0x50 && altDown && ctrlDown)
        {
            DisableImmediate();
            OnExitRequested?.Invoke();
            return new IntPtr(1);
        }

        // Pass through everything if we're winding down
        if (_passThrough)
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);

        // Only consume and forward keys that are in the game-key whitelist.
        // All other keys pass through to whatever app is in the foreground.
        if (!GameKeys.Contains(k.vkCode))
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);

        // Dispatch to world via CDP
        if (_webView != null)
        {
            bool shift = (GetKeyState(0x10) & 0x8000) != 0;
            var (key, code, keyCode) = VkCodes.Get((ushort)k.vkCode, (ushort)k.scanCode, shift);
            if (key != "Unidentified")
            {
                string type = isUp ? "keyUp" : "keyDown";
                var json = JsonSerializer.Serialize(new
                {
                    type, key, code, keyCode,
                    nativeVirtualKeyCode  = (int)k.vkCode,
                    windowsVirtualKeyCode = (int)k.vkCode,
                    autoRepeat = false,
                });
                _ = _webView.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", json);
                if (!isUp && key.Length == 1)
                {
                    var cj = JsonSerializer.Serialize(new { type = "char", key, code, keyCode,
                        nativeVirtualKeyCode = (int)k.vkCode, windowsVirtualKeyCode = (int)k.vkCode,
                        autoRepeat = false });
                    _ = _webView.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", cj);
                }
            }
        }

        // Consume key — don't let it reach other apps
        return new IntPtr(1);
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
