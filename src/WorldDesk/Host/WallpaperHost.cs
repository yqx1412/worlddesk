namespace WorldDesk.Host;

/// <summary>
/// Puts a window behind the desktop icons using the WorkerW trick.
///
/// DETECTION RULE — the wallpaper WorkerW must be BELOW Progman in Z-order:
///   EnumWindows walks Z-order top→bottom.  The wallpaper WorkerW created by
///   the 0x052C message is an empty WorkerW that appears *after* Progman in
///   that walk.  Many other WorkerW windows exist for the taskbar, shell tray,
///   etc., and they all appear *before* Progman.  Picking the wrong one (above
///   Progman) would place the wallpaper on top of the icons.
///
/// PROGMAN FALLBACK:
///   On some machines/builds the 0x052C message does not create a bottom
///   WorkerW (SHELLDLL_DefView stays in Progman).  In that case we parent
///   directly into Progman and place our window just below SHELLDLL_DefView
///   in Progman's child Z-order.  EnsureZOrder() re-applies this after
///   WebView2 initialises in case the compositor re-orders children.
/// </summary>
public static class WallpaperHost
{
    static IntPtr _progman;
    static IntPtr _parent;   // workerW or Progman
    static IntPtr _defView;  // SHELLDLL_DefView when parent==Progman

    public static async Task Attach(IntPtr hwnd)
    {
        var log = new System.Text.StringBuilder();
        void L(string s) { log.AppendLine(s); System.Diagnostics.Debug.WriteLine(s); }

        // 1. Find Progman — retry for up to 30 s without blocking the UI thread.
        //    The app may launch before the shell is fully ready on slow logins.
        IntPtr _progman2 = IntPtr.Zero;
        for (int i = 0; i < 60 && _progman2 == IntPtr.Zero; i++)
        {
            _progman2 = NativeMethods.FindWindow("Progman", null);
            if (_progman2 == IntPtr.Zero) await Task.Delay(500);
        }
        _progman = _progman2;
        L($"progman=0x{_progman.ToInt64():X}");
        if (_progman == IntPtr.Zero)
            throw new InvalidOperationException("Cannot find Progman after 30 s.");

        // 2. Send 0x052C twice — asking Progman to spawn a wallpaper WorkerW.
        //    On some machines/builds the first send is ignored; a second send
        //    ensures the WorkerW exists before the EnumWindows scan below.
        NativeMethods.SendMessage(_progman, 0x052C, new IntPtr(0xD), new IntPtr(0x1));
        NativeMethods.SendMessage(_progman, 0x052C, new IntPtr(0xD), new IntPtr(0x1));

        // 3. Walk ALL top-level windows in Z-order (top→bottom) to find:
        //      iconWorkerW      — WorkerW that hosts SHELLDLL_DefView
        //      wallpaperWorkerW — empty WorkerW that appears *after* Progman
        //    We track whether we have passed Progman so we reject the many
        //    WorkerW windows that belong to the taskbar/shell (all above Progman).
        bool   passedProgman    = false;
        IntPtr iconWorkerW      = IntPtr.Zero;
        IntPtr wallpaperWorkerW = IntPtr.Zero;
        _defView = IntPtr.Zero;

        NativeMethods.EnumWindowsProc scan = (hWnd, _) =>
        {
            var sb = new System.Text.StringBuilder(64);
            NativeMethods.GetClassName(hWnd, sb, 64);
            string cls = sb.ToString();

            if (hWnd == _progman)
            {
                passedProgman = true;
                _defView = NativeMethods.FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                L($"  progman hit  defView=0x{_defView.ToInt64():X}");
            }

            if (cls == "WorkerW")
            {
                IntPtr dv = NativeMethods.FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                L($"  WorkerW=0x{hWnd.ToInt64():X}  passedProgman={passedProgman}  hasDefView={dv!=IntPtr.Zero}");
                if (dv != IntPtr.Zero)
                    iconWorkerW = hWnd;
                else if (passedProgman && wallpaperWorkerW == IntPtr.Zero)
                    wallpaperWorkerW = hWnd;   // first empty WorkerW BELOW Progman
            }
            return true;
        };
        NativeMethods.EnumWindows(scan, IntPtr.Zero);
        GC.KeepAlive(scan);

        L($"iconWorkerW=0x{iconWorkerW.ToInt64():X}  wallpaperWorkerW=0x{wallpaperWorkerW.ToInt64():X}");

        // 3b. Standard Windows 10/11 layout: Progman is the LAST top-level window,
        //     so nothing is ever "after Progman". The wallpaper WorkerW spawned by
        //     0x052C is the next top-level sibling after the WorkerW that hosts
        //     SHELLDLL_DefView. Parenting into Progman here would leave our window
        //     hidden behind that (opaque) WorkerW.
        if (wallpaperWorkerW == IntPtr.Zero && iconWorkerW != IntPtr.Zero)
        {
            wallpaperWorkerW = NativeMethods.FindWindowEx(IntPtr.Zero, iconWorkerW, "WorkerW", null);
            L($"  sibling-after-icon WorkerW=0x{wallpaperWorkerW.ToInt64():X}");
        }

        // 3c. Windows 11 24H2+ layout: the wallpaper WorkerW is a CHILD of Progman
        //     (next to SHELLDLL_DefView) rather than a top-level window.
        if (wallpaperWorkerW == IntPtr.Zero)
        {
            wallpaperWorkerW = NativeMethods.FindWindowEx(_progman, IntPtr.Zero, "WorkerW", null);
            L($"  progman-child WorkerW=0x{wallpaperWorkerW.ToInt64():X}");
        }

        // 4. Choose parent.
        //    If a bottom-layer WorkerW exists, use it (normal path).
        //    Otherwise fall back to Progman (we'll fix Z-order separately).
        _parent = wallpaperWorkerW != IntPtr.Zero ? wallpaperWorkerW : _progman;
        L($"parent=0x{_parent.ToInt64():X}  ({(_parent == _progman ? "Progman-fallback" : "WorkerW")})");

        // 5. Strip caption + borders.
        nint style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE);
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE,
            style
            & ~(nint)NativeMethods.WS_CAPTION
            & ~(nint)NativeMethods.WS_THICKFRAME
            & ~(nint)NativeMethods.WS_MINIMIZEBOX
            & ~(nint)NativeMethods.WS_MAXIMIZEBOX
            & ~(nint)NativeMethods.WS_SYSMENU);

        // 6. Remove from taskbar/Alt+Tab; prevent keyboard focus theft.
        //    WS_EX_NOACTIVATE means clicking the wallpaper never activates it,
        //    so WASD/mouse events don't reach WebView2 outside play mode.
        nint exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE,
            (exStyle | (nint)NativeMethods.WS_EX_TOOLWINDOW | (nint)NativeMethods.WS_EX_NOACTIVATE)
            & ~(nint)NativeMethods.WS_EX_APPWINDOW);

        // 7. Re-parent.
        NativeMethods.SetParent(hwnd, _parent);

        // 8. Size to full primary monitor (physical pixels).
        uint  dpi    = NativeMethods.GetDpiForWindow(hwnd);
        float scale  = dpi / 96f;
        var   logical = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        int   physW  = (int)Math.Ceiling(logical.Width  * scale);
        int   physH  = (int)Math.Ceiling(logical.Height * scale);
        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, physW, physH,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

        // 9. Ensure Z-order: wallpaper must be below the icon layer.
        EnsureZOrder(hwnd);

        // Write diagnostic log.
        string logPath = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WorldDesk", "attach.log");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(logPath)!);
        System.IO.File.WriteAllText(logPath, log.ToString());
    }

    /// <summary>
    /// Re-applies the wallpaper-below-icons Z-order.  Call once after WebView2
    /// finishes initialising in case the compositor re-ordered children.
    /// </summary>
    public static void EnsureZOrder(IntPtr hwnd)
    {
        if (_parent == IntPtr.Zero) return;

        if (_parent != _progman)
        {
            // Normal WorkerW path: our window is already the only child of the
            // bottom-layer WorkerW, so no Z-order adjustment is needed.
            return;
        }

        // Progman fallback: position our window just below SHELLDLL_DefView so
        // the icon layer (SysListView32 inside SHELLDLL_DefView) paints on top.
        IntPtr insertAfter = _defView != IntPtr.Zero ? _defView : NativeMethods.HWND_BOTTOM;
        NativeMethods.SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    public static void Detach(IntPtr hwnd) =>
        NativeMethods.SetParent(hwnd, IntPtr.Zero);
}
