using System.Runtime.InteropServices;
using WorldDesk.Host;

namespace WorldDesk.PlayMode;

/// <summary>
/// Manages play-mode state: global hotkey (Ctrl+Alt+P), enter and exit.
///
/// DESIGN: play mode may only be entered from the desktop (no app window in front).
/// This avoids the Windows foreground-lock problem: since we start from the shell,
/// exiting returns naturally to the shell with no keyboard hand-off needed.
///
/// ESC EXIT NOTE: Ctrl+Alt+P exit naturally passes Alt keyup through the hook to
/// the desktop, which nudges Windows to settle focus back to the last app. Esc has
/// no passthrough key, so we inject an equivalent Alt down/up after exit.
/// </summary>
public sealed class PlayModeController : IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] static extern IntPtr FindWindowEx(IntPtr hWndParent, IntPtr hWndChildAfter, string? cls, string? title);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, uint dwExtraInfo);
    [DllImport("user32.dll")] static extern int ShowCursor(bool bShow);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder sb, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    const uint MOD_ALT     = 0x0001;
    const uint MOD_CONTROL = 0x0002;
    const uint VK_P        = 0x50;
    const int  HOTKEY_ID   = 1;
    const int  SW_HIDE     = 0;
    const int  SW_SHOW     = 5;

    readonly IntPtr         _hwnd;
    readonly Action<bool>   _onPlayModeChanged;
    bool                    _inPlayMode;
    bool                    _exitedViaEsc;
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

    void Toggle()
    {
        if (_inPlayMode)
        {
            ExitPlayMode();
        }
        else
        {
            // Only enter from the desktop -- ignore if any app window is in front.
            IntPtr fg = GetForegroundWindow();
            if (IsShellWindow(fg) || fg == IntPtr.Zero)
                EnterPlayMode();
        }
    }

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

        // Ctrl+Alt+P exit passes Alt keyup through the hook to the desktop, which
        // nudges Windows to settle focus back to the last real app. Esc has no
        // passthrough key so inject the equivalent Alt down/up.
        if (_exitedViaEsc)
        {
            _exitedViaEsc = false;
            keybd_event(0x12, 0x38, 0, 0);        // VK_MENU down
            keybd_event(0x12, 0x38, 0x0002, 0);   // VK_MENU up
        }
    }

    /// <summary>Called from hook thread on Esc exit -- marks that an Alt nudge is needed on exit.</summary>
    public void RestoreFocus() => _exitedViaEsc = true;

    static bool IsShellWindow(IntPtr hwnd)
    {
        var sb = new System.Text.StringBuilder(64);
        GetClassName(hwnd, sb, 64);
        string c = sb.ToString();
        return c is "WorkerW" or "Progman" or "Shell_TrayWnd"
                  or "DV2ControlHost" or "Windows.UI.Core.CoreWindow"
                  or "ThumbnailDeviceHelperWnd" or "EdgeUiInputTopWndClass"
                  or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow";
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
