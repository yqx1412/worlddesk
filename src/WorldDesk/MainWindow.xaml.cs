using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using WinRT.Interop;
using WorldDesk.Host;
using WorldDesk.Tray;

namespace WorldDesk;

public sealed partial class MainWindow : Window
{
    private TrayManager? _tray;

    public MainWindow()
    {
        InitializeComponent();

        var hwnd = WindowNative.GetWindowHandle(this);

        // No title bar
        ExtendsContentIntoTitleBar = true;
        if (AppWindow.Presenter is OverlappedPresenter p)
            p.SetBorderAndTitleBar(false, false);

        // Size to primary monitor before reparenting
        int w = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSCREEN);
        int h = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYSCREEN);
        AppWindow.MoveAndResize(new RectInt32(0, 0, w, h));

        // Put window behind desktop icons
        WallpaperHost.Attach(hwnd);

        // Load test world (a simple offline CSS animation)
        var testPath = System.IO.Path.Combine(
            AppContext.BaseDirectory, "Assets", "TestWorld", "index.html");
        WebView.Source = System.IO.File.Exists(testPath)
            ? new Uri(testPath)
            : new Uri("https://threejs.org/examples/webgl_animation_keyframes.html");

        // Tray icon with Quit
        _tray = new TrayManager(onQuit: () =>
            DispatcherQueue.TryEnqueue(Application.Current.Exit));
    }
}
