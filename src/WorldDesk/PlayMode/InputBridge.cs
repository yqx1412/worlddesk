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

    // ── Fields ────────────────────────────────────────────────────────────────

    readonly IntPtr  _hwnd;
    CoreWebView2?    _webView;
    bool             _active;
    int              _physCenterX, _physCenterY;
    bool             _skipNextMouseMove;
    IntPtr           _mouseHook, _kbHook;
    HookProc?        _mouseCb, _kbCb;   // keep delegates alive (GC guard)

    public Action? OnExitRequested;     // set by WallpaperWindow to exit play mode

    // ── Public API ────────────────────────────────────────────────────────────

    public InputBridge(IntPtr hwnd) => _hwnd = hwnd;

    public void SetWebView(CoreWebView2 wv) => _webView = wv;

    public void Enable()
    {
        if (_active) return;
        _active = true;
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
        _skipNextMouseMove = true; // skip the SetCursorPos WM_MOUSEMOVE event
    }

    public void Disable()
    {
        if (!_active) return;
        _active = false;
        if (_mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
        if (_kbHook    != IntPtr.Zero) { UnhookWindowsHookEx(_kbHook);    _kbHook    = IntPtr.Zero; }
    }

    public void Dispose() => Disable();

    // ── Mouse hook ────────────────────────────────────────────────────────────

    IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode == HC_ACTION && (int)wParam == WM_MOUSEMOVE && _webView != null)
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
        // CDP Input.dispatchMouseEvent does NOT set movementX/movementY on the
        // resulting JS event — those fields are only computed by the browser from
        // pointer lock / consecutive positions. Inject via ExecuteScriptAsync so
        // the MouseEvent constructor can carry the exact delta values.
        var js = $"document.dispatchEvent(new MouseEvent('mousemove',{{movementX:{dx},movementY:{dy},bubbles:true,cancelable:true}}))";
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

        // Alt+Tab or Escape → exit play mode
        bool altDown  = (k.flags & LLKHF_ALTDOWN) != 0
                     || (GetAsyncKeyState(0x12) & 0x8000) != 0;
        // GetAsyncKeyState for Ctrl: our hook consumed Ctrl keydown earlier, so
        // GetKeyState(Ctrl) returns 0 even when Ctrl is physically held.
        bool ctrlDown = (GetAsyncKeyState(0x11) & 0x8000) != 0;

        if (isDown && ((k.vkCode == VK_TAB && altDown) || k.vkCode == VK_ESCAPE))
        {
            OnExitRequested?.Invoke();
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        // Ctrl+Alt+P → exit play mode
        if (isDown && k.vkCode == 0x50 && altDown && ctrlDown)
        {
            OnExitRequested?.Invoke();
            return new IntPtr(1);
        }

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
