using System.Runtime.InteropServices;
using WorldDesk.Host;

namespace WorldDesk.PlayMode;

/// <summary>
/// Manages play-mode state: global hotkey (Ctrl+Alt+P) and Escape exit.
///
/// NOTE: The original EVENT_SYSTEM_FOREGROUND hook was removed because
/// WebView2 (Chromium) calls SetForegroundWindow on itself every time it
/// receives a CDP mouse event, triggering an immediate exit on the first
/// mouse move. Alt+Tab detection will be re-added via WH_KEYBOARD_LL in
/// a later iteration.  For now, exit is Ctrl+Alt+P or Esc only.
/// </summary>
public sealed class PlayModeController : IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] static extern IntPtr FindWindowEx(IntPtr hWndParent, IntPtr hWndChildAfter, string? cls, string? title);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] static extern int ShowCursor(bool bShow);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint dwProcessId);

    const uint MOD_ALT     = 0x0001;
    const uint MOD_CONTROL = 0x0002;
    const uint VK_P        = 0x50;
    const uint VK_ESCAPE   = 0x1B;
    const int  HOTKEY_ID   = 1;
    const int  SW_HIDE     = 0;
    const int  SW_SHOW     = 5;

    readonly IntPtr       _hwnd;
    readonly Action<bool> _onPlayModeChanged;
    bool                  _inPlayMode;
    IntPtr                _iconHandle;
    IntPtr                _prevForeground;   // window that had focus when play mode was entered
    System.Threading.Timer? _hintTimer;

    const uint ASFW_ANY = 0xFFFFFFFF;

    public bool IsInPlayMode => _inPlayMode;

    public PlayModeController(IntPtr hwnd, Action<bool> onPlayModeChanged)
    {
        _hwnd              = hwnd;
        _onPlayModeChanged = onPlayModeChanged;
        _iconHandle        = FindDesktopIcons();
        RegisterHotKey(_hwnd, HOTKEY_ID, MOD_CONTROL | MOD_ALT, VK_P);
    }

    public void OnHotKey(int id)
    {
        if (id == HOTKEY_ID) Toggle();
    }

    public void OnKeyDown(int vk)
    {
        if (_inPlayMode && vk == (int)VK_ESCAPE)
            ExitPlayMode();
    }

    public void Dispose()
    {
        UnregisterHotKey(_hwnd, HOTKEY_ID);
        _hintTimer?.Dispose();
        if (_inPlayMode) ExitPlayMode();
    }

    void Toggle() { if (_inPlayMode) ExitPlayMode(); else EnterPlayMode(); }

    void EnterPlayMode()
    {
        _prevForeground = GetForegroundWindow(); // save before hiding everything
        _inPlayMode = true;
        if (_iconHandle != IntPtr.Zero) ShowWindow(_iconHandle, SW_HIDE);
        while (ShowCursor(false) >= 0) { }
        _onPlayModeChanged(true);
    }

    public void ExitPlayMode()
    {
        if (!_inPlayMode) return;
        _inPlayMode = false;
        if (_iconHandle != IntPtr.Zero) ShowWindow(_iconHandle, SW_SHOW);
        while (ShowCursor(true) < 0) { }
        _hintTimer?.Dispose();
        _hintTimer = null;
        _onPlayModeChanged(false);
        // Restore keyboard focus to whatever app was in front before play mode.
        // AllowSetForegroundWindow is needed because our window has no foreground rights.
        if (_prevForeground != IntPtr.Zero)
        {
            AllowSetForegroundWindow(ASFW_ANY);
            SetForegroundWindow(_prevForeground);
            _prevForeground = IntPtr.Zero;
        }
    }

    static IntPtr FindDesktopIcons()
    {
        IntPtr progman = NativeMethods.FindWindow("Progman", null);
        IntPtr defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView == IntPtr.Zero)
        {
            NativeMethods.EnumWindowsProc cb = (h, _) =>
            {
                defView = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
                return defView == IntPtr.Zero;
            };
            NativeMethods.EnumWindows(cb, IntPtr.Zero);
            GC.KeepAlive(cb);
        }
        return defView == IntPtr.Zero
            ? IntPtr.Zero
            : FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
    }
}
