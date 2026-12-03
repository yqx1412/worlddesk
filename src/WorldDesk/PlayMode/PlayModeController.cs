using System.Runtime.InteropServices;
using WorldDesk.Host;

namespace WorldDesk.PlayMode;

/// <summary>
/// Manages play-mode state: global hotkey (Ctrl+Alt+P), enter and exit.
///
/// NOTE: SetForegroundWindow is intentionally NOT called on exit.
/// Our wallpaper window never steals OS focus during play mode (input is
/// intercepted by hooks, not by activating the window), so focus is
/// undisturbed and needs no restoration.  Calling SetForegroundWindow on
/// an already-active window sends WM_SETFOCUS to it, which resets its
/// internal element focus — this was causing the chat composer in Kiro to
/// lose focus after exit, making W fire a shortcut instead of typing.
/// </summary>
public sealed class PlayModeController : IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] static extern IntPtr FindWindowEx(IntPtr hWndParent, IntPtr hWndChildAfter, string? cls, string? title);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] static extern int ShowCursor(bool bShow);

    const uint MOD_ALT     = 0x0001;
    const uint MOD_CONTROL = 0x0002;
    const uint VK_P        = 0x50;
    const int  HOTKEY_ID   = 1;
    const int  SW_HIDE     = 0;
    const int  SW_SHOW     = 5;

    readonly IntPtr         _hwnd;
    readonly Action<bool>   _onPlayModeChanged;
    bool                    _inPlayMode;
    IntPtr                  _iconHandle;
    System.Threading.Timer? _hintTimer;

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

    public void Dispose()
    {
        UnregisterHotKey(_hwnd, HOTKEY_ID);
        _hintTimer?.Dispose();
        if (_inPlayMode) ExitPlayMode();
    }

    void Toggle() { if (_inPlayMode) ExitPlayMode(); else EnterPlayMode(); }

    void EnterPlayMode()
    {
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
        // Focus intentionally NOT restored — see class-level comment.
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
