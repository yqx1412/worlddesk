using System.Runtime.InteropServices;
using System.Windows.Forms;
using WorldDesk.Host;

namespace WorldDesk.PlayMode;

/// <summary>
/// Manages play-mode state: global hotkey (Ctrl+Alt+P), Escape exit,
/// cursor hiding, desktop icon visibility, and the 3-second hint overlay.
/// </summary>
public sealed class PlayModeController : IDisposable
{
    // ── P/Invokes ────────────────────────────────────────────────────────────

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] static extern IntPtr FindWindowEx(IntPtr hWndParent, IntPtr hWndChildAfter, string? cls, string? title);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] static extern int ShowCursor(bool bShow);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hModWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    const uint MOD_ALT     = 0x0001;
    const uint MOD_CONTROL = 0x0002;
    const uint VK_P        = 0x50;
    const uint VK_ESCAPE   = 0x1B;
    const int  HOTKEY_ID   = 1;
    const int  SW_HIDE     = 0;
    const int  SW_SHOW     = 5;
    const uint EVENT_SYSTEM_FOREGROUND = 3;
    const uint WINEVENT_OUTOFCONTEXT   = 0;

    // ── Fields ────────────────────────────────────────────────────────────────

    readonly IntPtr        _hwnd;
    readonly Action<bool>  _onPlayModeChanged;
    bool                   _inPlayMode;
    IntPtr                 _iconHandle;
    IntPtr                 _focusHook;
    WinEventDelegate?      _hookDelegate;
    System.Threading.Timer? _hintTimer;
    DateTime               _enteredAt;   // grace-period start

    // ── Public API ────────────────────────────────────────────────────────────

    public bool IsInPlayMode => _inPlayMode;

    public PlayModeController(IntPtr hwnd, Action<bool> onPlayModeChanged)
    {
        _hwnd               = hwnd;
        _onPlayModeChanged  = onPlayModeChanged;

        // Find the desktop icons HWND once at startup
        _iconHandle = FindDesktopIcons();

        // Register Ctrl+Alt+P global hotkey
        RegisterHotKey(_hwnd, HOTKEY_ID, MOD_CONTROL | MOD_ALT, VK_P);

        // Hook foreground-window changes so play mode exits on Alt+Tab
        _hookDelegate = OnForegroundChanged;
        _focusHook = SetWinEventHook(
            EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _hookDelegate, 0, 0, WINEVENT_OUTOFCONTEXT);
    }

    /// <summary>Call from WndProc when WM_HOTKEY is received.</summary>
    public void OnHotKey(int id)
    {
        if (id == HOTKEY_ID)
            Toggle();
    }

    /// <summary>Call from WndProc when WM_KEYDOWN is received (for Escape).</summary>
    public void OnKeyDown(int vk)
    {
        if (_inPlayMode && vk == (int)VK_ESCAPE)
            ExitPlayMode();
    }

    public void Dispose()
    {
        UnregisterHotKey(_hwnd, HOTKEY_ID);
        if (_focusHook != IntPtr.Zero) UnhookWinEvent(_focusHook);
        _hintTimer?.Dispose();
        if (_inPlayMode) ExitPlayMode();
    }

    // ── Private ───────────────────────────────────────────────────────────────

    void Toggle()
    {
        if (_inPlayMode) ExitPlayMode();
        else             EnterPlayMode();
    }

    void EnterPlayMode()
    {
        _inPlayMode = true;
        _enteredAt  = DateTime.UtcNow;   // start grace period

        // Hide desktop icons
        if (_iconHandle != IntPtr.Zero) ShowWindow(_iconHandle, SW_HIDE);

        // Hide cursor
        while (ShowCursor(false) >= 0) { }

        _onPlayModeChanged(true);
        ShowHint();
    }

    public void ExitPlayMode()
    {
        if (!_inPlayMode) return;
        _inPlayMode = false;

        // Restore desktop icons
        if (_iconHandle != IntPtr.Zero) ShowWindow(_iconHandle, SW_SHOW);

        // Restore cursor
        while (ShowCursor(true) < 0) { }

        _hintTimer?.Dispose();
        _hintTimer = null;
        _onPlayModeChanged(false);
    }

    void ShowHint()
    {
        // The hint is injected into the page — 3 seconds then auto-removed
        // The actual ExecuteScriptAsync call is handled by WallpaperWindow
        // which listens to onPlayModeChanged. Here we just schedule cleanup.
        _hintTimer?.Dispose();
        _hintTimer = new System.Threading.Timer(_ =>
        {
            // Hint removal is also handled by the page script timeout
        }, null, 3000, System.Threading.Timeout.Infinite);
    }

    void OnForegroundChanged(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        if (!_inPlayMode || hwnd == IntPtr.Zero || hwnd == _hwnd) return;

        // Grace period: WebView2 and other internal windows shift foreground
        // in the first few hundred ms after play mode starts (esp. on first
        // CDP mouse event). Ignore foreground changes for 600 ms.
        if ((DateTime.UtcNow - _enteredAt).TotalMilliseconds < 600) return;

        ExitPlayMode();
    }

    static IntPtr FindDesktopIcons()
    {
        // Walk: Progman → WorkerW → SHELLDLL_DefView → SysListView32
        IntPtr progman  = NativeMethods.FindWindow("Progman", null);
        IntPtr defView  = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView == IntPtr.Zero)
        {
            // May be under a WorkerW after the 0x052C split
            IntPtr workerW = IntPtr.Zero;
            NativeMethods.EnumWindowsProc cb = (h, _) =>
            {
                defView = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView != IntPtr.Zero) { workerW = h; return false; }
                return true;
            };
            NativeMethods.EnumWindows(cb, IntPtr.Zero);
            GC.KeepAlive(cb);
        }
        return defView == IntPtr.Zero
            ? IntPtr.Zero
            : FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
    }
}
