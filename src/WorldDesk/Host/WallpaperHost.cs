namespace WorldDesk.Host;

/// <summary>
/// Puts a window behind the desktop icons using the WorkerW trick —
/// the same method used by Lively Wallpaper.
/// </summary>
public static class WallpaperHost
{
    /// <summary>
    /// Re-parents <paramref name="hwnd"/> into the WorkerW layer so it
    /// renders behind desktop icons on the primary monitor.
    /// </summary>
    public static void Attach(IntPtr hwnd)
    {
        // 1. Find Progman (the shell desktop window).
        IntPtr progman = NativeMethods.FindWindow("Progman", null);
        if (progman == IntPtr.Zero)
            throw new InvalidOperationException("Cannot find Progman.");

        // 2. Send undocumented message 0x052C to Progman.
        //    This makes Progman spawn a WorkerW window between the two
        //    existing WorkerW layers (below icons, above actual wallpaper).
        NativeMethods.SendMessage(progman, 0x052C, new IntPtr(0xD), new IntPtr(0x1));

        // 3. Find the WorkerW that sits BELOW the desktop icons.
        //    Strategy: walk top-level windows; when we find one whose child
        //    is SHELLDLL_DefView (the icons host), the sibling WorkerW
        //    directly below it is our target.
        IntPtr workerW = IntPtr.Zero;
        NativeMethods.EnumWindowsProc callback = (hWnd, _) =>
        {
            IntPtr defView = NativeMethods.FindWindowEx(
                hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
                workerW = NativeMethods.FindWindowEx(
                    IntPtr.Zero, hWnd, "WorkerW", null);
            return true;
        };
        NativeMethods.EnumWindows(callback, IntPtr.Zero);
        GC.KeepAlive(callback);

        // Fall back to Progman itself (works on some older builds).
        if (workerW == IntPtr.Zero)
            workerW = progman;

        // 4. Strip caption + borders so there is no visible chrome.
        nint style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE);
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE,
            style
            & ~(nint)NativeMethods.WS_CAPTION
            & ~(nint)NativeMethods.WS_THICKFRAME
            & ~(nint)NativeMethods.WS_MINIMIZEBOX
            & ~(nint)NativeMethods.WS_MAXIMIZEBOX
            & ~(nint)NativeMethods.WS_SYSMENU);

        // 5. Remove from taskbar / Alt+Tab.
        nint exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE,
            (exStyle | (nint)NativeMethods.WS_EX_TOOLWINDOW)
            & ~(nint)NativeMethods.WS_EX_APPWINDOW);

        // 6. Re-parent into the WorkerW layer.
        NativeMethods.SetParent(hwnd, workerW);

        // 7. Size the window to cover the full primary monitor in PHYSICAL pixels.
        //    Screen.PrimaryScreen.Bounds returns LOGICAL pixels; SetWindowPos on a
        //    PerMonitorV2-aware window takes PHYSICAL pixels.  Multiply by the
        //    monitor's DPI factor (GetDpiForWindow / 96) to get the right value.
        uint dpi    = NativeMethods.GetDpiForWindow(hwnd);
        float scale = dpi / 96f;
        var logical = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        int physW   = (int)Math.Ceiling(logical.Width  * scale);
        int physH   = (int)Math.Ceiling(logical.Height * scale);
        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, physW, physH,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
    }

    /// <summary>
    /// Detaches the window from WorkerW (restores it to a top-level window).
    /// Call on app exit.
    /// </summary>
    public static void Detach(IntPtr hwnd) =>
        NativeMethods.SetParent(hwnd, IntPtr.Zero);
}
