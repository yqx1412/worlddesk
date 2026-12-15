using System.Runtime.InteropServices;
using WorldDesk.Assets;
using WorldDesk.Library;
using WorldDesk.Update;

namespace WorldDesk.Tray;

/// <summary>
/// Native Win32 system-tray icon and popup menu.
/// Runs a dedicated STA message loop so it never blocks the WinForms UI thread.
/// TrackPopupMenu handles cursor position and screen-edge avoidance automatically.
/// </summary>
public sealed class TrayManager : IDisposable
{
    // ── Menu item ids ─────────────────────────────────────────────────────────
    const int IDM_LIBRARY  = 101;
    const int IDM_MUTE     = 106;
    const int IDM_UPDATE   = 105;   // "Update to v…" — shown only when available
    const int IDM_SETTINGS = 107;
    const int IDM_QUIT     = 108;

    // ── P/Invokes ────────────────────────────────────────────────────────────

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATA d);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern ushort RegisterClassEx(ref WNDCLASSEX wc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWindowEx(uint exStyle, string cls, string? title,
        uint style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr hInst, IntPtr param);

    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool AppendMenu(IntPtr hMenu, uint flags, IntPtr id, string? text);
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr hMenu);
    [DllImport("user32.dll")] static extern uint TrackPopupMenu(IntPtr hMenu, uint flags,
        int x, int y, int r, IntPtr hWnd, IntPtr rect);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] static extern IntPtr CopyIcon(IntPtr hIcon);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string? name);

    // ── Structs ───────────────────────────────────────────────────────────────

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATA
    {
        public uint   cbSize;
        public IntPtr hWnd;
        public uint   uID;
        public uint   uFlags;
        public uint   uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint   dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint   uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]  public string szInfoTitle;
        public uint   dwInfoFlags;
        public Guid   guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX
    {
        public uint    cbSize, style;
        public WndProc lpfnWndProc;
        public int     cbClsExtra, cbWndExtra;
        public IntPtr  hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string  lpszClassName;
        public IntPtr  hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG
    {
        public IntPtr hwnd; public uint message;
        public IntPtr wParam, lParam; public uint time; public POINT pt;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int x, y; }

    delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);

    // ── Constants ─────────────────────────────────────────────────────────────

    const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    const uint NOTIFYICON_VERSION_4 = 4;
    const uint NIF_MSG = 0x01, NIF_ICON = 0x02, NIF_TIP = 0x04, NIF_INFO = 0x10;
    const uint WM_RBUTTONUP     = 0x0205;
    const uint WM_CONTEXTMENU   = 0x007B;
    const uint WM_LBUTTONDBLCLK = 0x0203;
    const uint WM_TRAY          = 0x8001;
    const uint WM_QUIT          = 0x0012;
    const uint MF_STRING        = 0x00;
    const uint MF_SEPARATOR     = 0x800;
    const uint MF_POPUP         = 0x10;
    const uint MF_CHECKED       = 0x08;
    const uint TPM_RIGHTBUTTON  = 0x0002;
    const uint TPM_RETURNCMD    = 0x0100;
    static readonly IntPtr HWND_MESSAGE = new(-3);

    // ── Fields ────────────────────────────────────────────────────────────────

    readonly System.Windows.Forms.Control _invoker;
    readonly Action  _onQuit;
    readonly Thread  _thread;
    WndProc?         _proc;
    IntPtr           _hwnd;
    IntPtr           _hIconOwned;
    UpdateInfo?      _updateInfo;    // non-null when an update is waiting
    volatile bool    _isMuted = true; // mirrors the wallpaper mute state

    // ── Public API ────────────────────────────────────────────────────────────

    public event Action?             LibraryRequested;
    public event Action?             SettingsRequested;
    public event Action<UpdateInfo>? UpdateRequested;
    public event Action?             MuteToggleRequested;

    /// <summary>Sync the tray's mute-state display after the wallpaper changes it.</summary>
    public void SetMuted(bool muted) => _isMuted = muted;

    public TrayManager(System.Windows.Forms.Control invoker, Action onQuit)
    {
        _invoker = invoker;
        _onQuit  = onQuit;

        _thread = new Thread(Run) { IsBackground = true, Name = "TrayThread" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero)
            PostMessage(_hwnd, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Call once when a newer version is found — shows a balloon and adds a menu item.</summary>
    public void SetUpdateAvailable(UpdateInfo info)
    {
        _updateInfo = info;
        if (_hwnd == IntPtr.Zero) return;

        var balloon = new NOTIFYICONDATA
        {
            cbSize            = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd              = _hwnd, uID = 1, uFlags = NIF_INFO,
            szTip             = string.Empty,
            szInfo            = $"WorldDesk {info.TagName} is ready to install.",
            szInfoTitle       = "Update available",
            dwInfoFlags       = 1,
            uTimeoutOrVersion = 5000,
        };
        Shell_NotifyIcon(NIM_MODIFY, ref balloon);
    }

    /// <summary>Updates the tray tooltip to show download/install progress.</summary>
    public void SetUpdateStatus(string status)
    {
        if (_hwnd == IntPtr.Zero) return;
        var tip = new NOTIFYICONDATA
        {
            cbSize            = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd              = _hwnd, uID = 1,
            uFlags            = NIF_INFO,
            szTip             = string.Empty,
            szInfo            = status,
            szInfoTitle       = "WorldDesk",
            dwInfoFlags       = 1,
            uTimeoutOrVersion = 3000,
        };
        Shell_NotifyIcon(NIM_MODIFY, ref tip);
    }

    // ── Private ───────────────────────────────────────────────────────────────

    void Run()
    {
        // Create the HICON from AppIcon (indigo sphere) — entirely on this thread,
        // no cross-thread handle passing.
        using var bmp = AppIcon.CreateBitmap(32);
        _hIconOwned = bmp.GetHicon();

        IntPtr hInst = GetModuleHandle(null);
        const string cls = "WorldDeskTrayWnd3";
        _proc = WndProcImpl;
        var wc = new WNDCLASSEX
        {
            cbSize        = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc   = _proc,
            hInstance     = hInst,
            lpszClassName = cls,
        };
        RegisterClassEx(ref wc);

        _hwnd = CreateWindowEx(0, cls, null, 0, 0, 0, 0, 0,
            HWND_MESSAGE, IntPtr.Zero, hInst, IntPtr.Zero);

        var nid = new NOTIFYICONDATA
        {
            cbSize           = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd             = _hwnd,
            uID              = 1,
            uFlags           = NIF_MSG | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAY,
            hIcon            = _hIconOwned,
            szTip            = "WorldDesk",
            szInfo           = string.Empty,
            szInfoTitle      = string.Empty,
        };
        Shell_NotifyIcon(NIM_ADD, ref nid);

        var ver = new NOTIFYICONDATA
        {
            cbSize            = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd              = _hwnd, uID = 1,
            uTimeoutOrVersion = NOTIFYICON_VERSION_4,
            szTip = string.Empty, szInfo = string.Empty, szInfoTitle = string.Empty,
        };
        Shell_NotifyIcon(NIM_SETVERSION, ref ver);

        // Balloon so the user can find the icon.
        var balloon = new NOTIFYICONDATA
        {
            cbSize            = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd              = _hwnd, uID = 1, uFlags = NIF_INFO,
            szTip             = string.Empty,
            szInfo            = "Right-click this globe for the menu.",
            szInfoTitle       = "WorldDesk",
            dwInfoFlags       = 1,
            uTimeoutOrVersion = 4000,
        };
        Shell_NotifyIcon(NIM_MODIFY, ref balloon);

        while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0))
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }

        Shell_NotifyIcon(NIM_DELETE, ref nid);
        DestroyWindow(_hwnd);
        _hwnd = IntPtr.Zero;
        if (_hIconOwned != IntPtr.Zero) { DestroyIcon(_hIconOwned); _hIconOwned = IntPtr.Zero; }
    }

    IntPtr WndProcImpl(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_TRAY)
        {
            uint inner = (uint)(lParam.ToInt64() & 0xFFFF);
            // WM_RBUTTONUP (pre-v4) or WM_CONTEXTMENU (v4, Windows 11)
            if (inner == WM_RBUTTONUP || inner == WM_CONTEXTMENU)
                ShowMenu(hWnd);
            if (inner == WM_LBUTTONDBLCLK)
                FireOnUi(() => LibraryRequested?.Invoke());
            return IntPtr.Zero;
        }
        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    void ShowMenu(IntPtr hWnd)
    {
        IntPtr menu = CreatePopupMenu();
        // Show update item at the top when a newer version is available.
        if (_updateInfo != null)
        {
            AppendMenu(menu, MF_STRING,    (IntPtr)IDM_UPDATE,   $"Update to {_updateInfo.TagName}\u2026");
            AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, null);
        }
        AppendMenu(menu, MF_STRING,    (IntPtr)IDM_LIBRARY,  "Library\u2026");
        AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, null);
        AppendMenu(menu, MF_STRING | (_isMuted ? MF_CHECKED : 0), (IntPtr)IDM_MUTE, "Mute sound");
        AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, null);
        AppendMenu(menu, MF_STRING,    (IntPtr)IDM_SETTINGS, "Settings\u2026");
        AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, null);
        AppendMenu(menu, MF_STRING,    (IntPtr)IDM_QUIT,     "Quit");

        GetCursorPos(out POINT pt);
        SetForegroundWindow(hWnd);
        uint cmd = TrackPopupMenu(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD,
            pt.x, pt.y, 0, hWnd, IntPtr.Zero);
        DestroyMenu(menu);

        switch (cmd)
        {
            case IDM_UPDATE:   if (_updateInfo != null) FireOnUi(() => UpdateRequested?.Invoke(_updateInfo)); break;
            case IDM_LIBRARY:  FireOnUi(() => LibraryRequested?.Invoke());    break;
            case IDM_MUTE:     FireOnUi(() => MuteToggleRequested?.Invoke()); break;
            case IDM_SETTINGS: FireOnUi(() => SettingsRequested?.Invoke());   break;
            case IDM_QUIT:     FireOnUi(() => { _onQuit(); PostMessage(hWnd, WM_QUIT, IntPtr.Zero, IntPtr.Zero); }); break;
        }
    }

    void FireOnUi(Action action)
    {
        try { _invoker.BeginInvoke(action); } catch { }
    }
}
