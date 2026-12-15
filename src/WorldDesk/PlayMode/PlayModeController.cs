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
    [DllImport("user32.dll")] static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, EntryHookProc fn, IntPtr mod, uint threadId);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hHook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hHook, int nCode, IntPtr wP, IntPtr lP);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string? n);
    [DllImport("user32.dll")] static extern uint GetCurrentThreadId();

    delegate IntPtr EntryHookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct KBDLL { public uint vkCode, scanCode, flags, time; public IntPtr extra; }
    [DllImport("user32.dll")] static extern int ShowCursor(bool bShow);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder sb, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    // ── Taskbar hide/show ─────────────────────────────────────────────────────

    [DllImport("user32.dll")] static extern IntPtr FindWindow(string cls, string? title);

    // Returns handles for all taskbar windows on all monitors.
    static IntPtr[] FindTaskbars()
    {
        var list = new System.Collections.Generic.List<IntPtr>();
        var main = FindWindow("Shell_TrayWnd", null);
        if (main != IntPtr.Zero) list.Add(main);
        // Secondary taskbars (additional monitors).
        var sec = FindWindow("Shell_SecondaryTrayWnd", null);
        if (sec != IntPtr.Zero) list.Add(sec);
        return list.ToArray();
    }

    IntPtr[]? _hiddenTaskbars;

    void HideTaskbar()
    {
        var bars = FindTaskbars();
        var hidden = new System.Collections.Generic.List<IntPtr>();
        foreach (var bar in bars)
        {
            if (IsWindowVisible(bar))
            {
                ShowWindow(bar, SW_HIDE);
                hidden.Add(bar);
            }
        }
        _hiddenTaskbars = hidden.ToArray();
    }

    void RestoreTaskbar()
    {
        if (_hiddenTaskbars == null) return;
        foreach (var bar in _hiddenTaskbars)
            ShowWindow(bar, SW_SHOW);
        _hiddenTaskbars = null;
    }

    // ── Field for settings getter ─────────────────────────────────────────────

    Func<bool>? _getHideTaskbar;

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
    IntPtr                  _lastRealFg;
    System.Threading.Timer? _hintTimer;
    System.Threading.Timer? _fgPoller;
    IntPtr                  _entryHook;
    EntryHookProc?          _entryCb;

    public bool IsInPlayMode => _inPlayMode;

    public PlayModeController(IntPtr hwnd, Action<bool> onPlayModeChanged, Func<bool>? getHideTaskbar = null)
    {
        _hwnd              = hwnd;
        _onPlayModeChanged = onPlayModeChanged;
        _getHideTaskbar    = getHideTaskbar;
        _iconHandle        = FindDesktopIcons();

        // Crash recovery: a previous run may have hidden the icons or cursor
        // while in play mode and exited without cleanup.  Restore both.
        if (_iconHandle != IntPtr.Zero)
            ShowWindow(_iconHandle, SW_SHOW);
        while (ShowCursor(true) < 0) { }

        RegisterHotKey(_hwnd, HOTKEY_ID, MOD_CONTROL | MOD_ALT, VK_P);
        uint ourPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        _fgPoller = new System.Threading.Timer(_ =>
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || !IsWindowVisible(fg) || IsShellWindow(fg)) return;
            GetWindowThreadProcessId(fg, out uint pid);
            if (pid == ourPid) return;
            _lastRealFg = fg;
        }, null, 0, 100);
    }

    public void OnHotKey(int id)
    {
        if (id == HOTKEY_ID) Toggle();
    }

    public void Dispose()
    {
        UnregisterHotKey(_hwnd, HOTKEY_ID);
        _hintTimer?.Dispose();
        _fgPoller?.Dispose();
        if (_entryHook != IntPtr.Zero) { UnhookWindowsHookEx(_entryHook); _entryHook = IntPtr.Zero; }
        if (_inPlayMode) ExitPlayMode();
    }

    IntPtr EscEntryHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode == 0 && !_inPlayMode && ((int)wParam == 0x0100 || (int)wParam == 0x0104))
        {
            var k = System.Runtime.InteropServices.Marshal.PtrToStructure<KBDLL>(lParam);
            if (k.vkCode == 0x1B) // VK_ESCAPE
            {
                IntPtr fg = GetForegroundWindow();
                if (IsShellWindow(fg) || fg == IntPtr.Zero)
                {
                    EnterPlayMode();
                    return new IntPtr(1); // consume only on desktop
                }
            }
        }
        return CallNextHookEx(_entryHook, nCode, wParam, lParam);
    }

    public void Toggle()
    {
        if (_inPlayMode) ExitPlayMode();
        else             EnterPlayMode(); // tray / hotkey callers both welcome
    }

    void EnterPlayMode()
    {
        _inPlayMode = true;
        if (_iconHandle != IntPtr.Zero) ShowWindow(_iconHandle, SW_HIDE);
        if (_getHideTaskbar?.Invoke() == true) HideTaskbar();
        while (ShowCursor(false) >= 0) { }
        _onPlayModeChanged(true);
    }

    public void ExitPlayMode()
    {
        if (!_inPlayMode) return;
        _inPlayMode = false;
        if (_iconHandle != IntPtr.Zero) ShowWindow(_iconHandle, SW_SHOW);
        RestoreTaskbar();
        while (ShowCursor(true) < 0) { }
        _hintTimer?.Dispose();
        _hintTimer = null;
        _onPlayModeChanged(false);
    }

    /// <summary>
    /// Called from the hook thread while still inside the Esc keydown callback.
    /// For Ctrl+Alt+P, real hardware Alt goes to WorkerW (not consumed by the hook),
    /// which causes Windows to settle Kiro's chat-composer element focus when the
    /// user clicks back into it. Esc has no such passthrough key.
    /// Fix: PostMessage Alt directly to Kiro's window so Electron sees the same
    /// Alt down/up and settles its element focus identically.
    /// PostMessage bypasses the LLKHF_INJECTED flag that blocks keybd_event.
    /// </summary>
    public void RestoreFocus()
    {
        if (_lastRealFg == IntPtr.Zero) return;
        // WM_SYSKEYDOWN Alt: lParam = scan 0x38, context=1, prev=0, trans=0
        PostMessage(_lastRealFg, 0x0104, (IntPtr)0x12, (IntPtr)0x20380001);
        // WM_SYSKEYUP   Alt: lParam = scan 0x38, context=1, prev=1, trans=1
        PostMessage(_lastRealFg, 0x0105, (IntPtr)0x12, (IntPtr)0xC0380001);
    }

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
