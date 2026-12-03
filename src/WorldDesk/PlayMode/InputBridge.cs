using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace WorldDesk.PlayMode;

/// <summary>
/// Reads raw keyboard and mouse input (via RegisterRawInputDevices) and
/// dispatches clean DOM events into WebView2 via the Chrome DevTools Protocol.
/// Only active while play mode is on.
/// </summary>
public sealed class InputBridge : IDisposable
{
    // ── P/Invokes ────────────────────────────────────────────────────────────

    [DllImport("user32.dll")]
    static extern bool RegisterRawInputDevices(
        [MarshalAs(UnmanagedType.LPArray)] RAWINPUTDEVICE[] devices,
        int numDevices, int cbSize);

    [DllImport("user32.dll")]
    static extern int GetRawInputData(IntPtr hRawInput, uint command,
        IntPtr pData, ref int pcbSize, int cbSizeHeader);

    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] static extern bool ClipCursor(ref RECT lpRect);
    [DllImport("user32.dll")] static extern bool ClipCursor(IntPtr lpRect);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint dwFlags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor, rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTDEVICE { public ushort usUsagePage, usUsage; public uint dwFlags; public IntPtr hwndTarget; }

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTHEADER { public uint dwType, dwSize; public IntPtr hDevice; public IntPtr wParam; }

    [StructLayout(LayoutKind.Sequential)]
    struct RAWKEYBOARD
    {
        public ushort MakeCode, Flags, Reserved;
        public ushort VKey;
        public uint   Message, ExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RAWMOUSE
    {
        public ushort usFlags;
        public uint   ulButtons;
        public ushort usButtonFlags;
        public ushort usButtonData;
        public uint   ulRawButtons;
        public int    lLastX, lLastY;
        public uint   ulExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int x, y; }

    const uint RIM_TYPEMOUSE    = 0;
    const uint RIM_TYPEKEYBOARD = 1;
    const uint RID_INPUT        = 0x10000003;
    const uint RIDEV_INPUTSINK  = 0x00000100;
    const uint RIDEV_REMOVE     = 0x00000001;
    const uint RI_KEY_BREAK     = 0x01;   // key up

    // ── Fields ────────────────────────────────────────────────────────────────

    readonly IntPtr _hwnd;
    CoreWebView2?   _webView;
    bool            _active;
    int             _centerX, _centerY;

    public InputBridge(IntPtr hwnd)
    {
        _hwnd = hwnd;
        UpdateCenter();
    }

    public void SetWebView(CoreWebView2 wv) => _webView = wv;

    // ── Activation ────────────────────────────────────────────────────────────

    public void Enable()
    {
        if (_active) return;
        _active = true;
        UpdateCenter();
        Register(true);

        // Get exact physical center from GetMonitorInfo (no DPI arithmetic).
        // rcMonitor gives physical pixel coords regardless of DPI awareness.
        var mi = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        IntPtr hmon = MonitorFromWindow(_hwnd, 2 /*MONITOR_DEFAULTTONEAREST*/);
        GetMonitorInfo(hmon, ref mi);
        int physX = (mi.rcMonitor.Left + mi.rcMonitor.Right)  / 2;
        int physY = (mi.rcMonitor.Top  + mi.rcMonitor.Bottom) / 2;

        SetCursorPos(physX, physY);
        var clip = new RECT { Left = physX, Top = physY, Right = physX + 1, Bottom = physY + 1 };
        ClipCursor(ref clip);
    }

    public void Disable()
    {
        if (!_active) return;
        _active = false;
        ClipCursor(IntPtr.Zero); // release clip before un-registering
        Register(false);
    }

    public void Dispose() => Disable();

    // ── WM_INPUT handling (call from WndProc) ────────────────────────────────

    public void OnRawInput(IntPtr lParam)
    {
        if (!_active || _webView == null) return;

        int size = 0;
        GetRawInputData(lParam, RID_INPUT, IntPtr.Zero, ref size,
            Marshal.SizeOf<RAWINPUTHEADER>());
        if (size <= 0) return;

        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            GetRawInputData(lParam, RID_INPUT, buf, ref size,
                Marshal.SizeOf<RAWINPUTHEADER>());

            var header = Marshal.PtrToStructure<RAWINPUTHEADER>(buf);

            if (header.dwType == RIM_TYPEKEYBOARD)
                HandleKeyboard(buf);
            else if (header.dwType == RIM_TYPEMOUSE)
                HandleMouse(buf);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    // ── Keyboard ──────────────────────────────────────────────────────────────

    void HandleKeyboard(IntPtr buf)
    {
        int headerSize = Marshal.SizeOf<RAWINPUTHEADER>();
        var kb = Marshal.PtrToStructure<RAWKEYBOARD>(buf + headerSize);

        bool isUp      = (kb.Flags & RI_KEY_BREAK) != 0;
        bool isRepeat  = !isUp && (kb.Message == 0x0101 /*WM_KEYDOWN repeat*/);
        bool shift     = (GetKeyState(0x10) & 0x8000) != 0;

        var (key, code, keyCode) = VkCodes.Get(kb.VKey, kb.MakeCode, shift);
        if (key == "Unidentified") return;

        string type = isUp ? "keyUp" : "keyDown";

        // Dispatch via CDP Input.dispatchKeyEvent
        var json = JsonSerializer.Serialize(new
        {
            type,
            key,
            code,
            keyCode,
            nativeVirtualKeyCode  = (int)kb.VKey,
            windowsVirtualKeyCode = (int)kb.VKey,
            autoRepeat = isRepeat,
        });

        _ = _webView!.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", json);

        // For printable characters, also send a 'char' event on keyDown
        if (!isUp && key.Length == 1)
        {
            var charJson = JsonSerializer.Serialize(new
            {
                type    = "char",
                key,
                code,
                keyCode,
                nativeVirtualKeyCode  = (int)kb.VKey,
                windowsVirtualKeyCode = (int)kb.VKey,
                autoRepeat = isRepeat,
            });
            _ = _webView!.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", charJson);
        }
    }

    // ── Mouse ─────────────────────────────────────────────────────────────────

    void HandleMouse(IntPtr buf)
    {
        int headerSize = Marshal.SizeOf<RAWINPUTHEADER>();
        var mouse = Marshal.PtrToStructure<RAWMOUSE>(buf + headerSize);

        int dx = mouse.lLastX;
        int dy = mouse.lLastY;
        if (dx == 0 && dy == 0) return;

        // Send mousemove with movementX/movementY via CDP
        var json = JsonSerializer.Serialize(new
        {
            type       = "mouseMoved",
            x          = _centerX,
            y          = _centerY,
            movementX  = dx,
            movementY  = dy,
            button     = "none",
            buttons    = 0,
        });
        _ = _webView!.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", json);

        // No SetCursorPos here — ClipCursor already confines the cursor to
        // a 1×1 rect so it cannot drift and generate feedback-loop events.
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    void Register(bool enable)
    {
        var devices = new[]
        {
            new RAWINPUTDEVICE
            {
                usUsagePage = 0x01, // HID_USAGE_PAGE_GENERIC
                usUsage     = 0x06, // HID_USAGE_GENERIC_KEYBOARD
                dwFlags     = enable ? RIDEV_INPUTSINK : RIDEV_REMOVE,
                hwndTarget  = enable ? _hwnd : IntPtr.Zero,
            },
            new RAWINPUTDEVICE
            {
                usUsagePage = 0x01,
                usUsage     = 0x02, // HID_USAGE_GENERIC_MOUSE
                dwFlags     = enable ? RIDEV_INPUTSINK : RIDEV_REMOVE,
                hwndTarget  = enable ? _hwnd : IntPtr.Zero,
            },
        };
        RegisterRawInputDevices(devices, devices.Length, Marshal.SizeOf<RAWINPUTDEVICE>());
    }

    void UpdateCenter()
    {
        var bounds = Screen.PrimaryScreen?.Bounds ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        _centerX = bounds.Width  / 2;
        _centerY = bounds.Height / 2;
    }
}
