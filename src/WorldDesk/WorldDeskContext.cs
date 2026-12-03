using System.Windows.Forms;
using WorldDesk.Host;

namespace WorldDesk;

sealed class WorldDeskContext : ApplicationContext
{
    private readonly WallpaperWindow _wallpaper;
    private readonly NotifyIcon      _tray;

    public WorldDeskContext(string url)
    {
        _wallpaper = new WallpaperWindow(url);
        _wallpaper.Show(); // triggers OnLoad → WorkerW attach → WebView2 init

        _tray = new NotifyIcon
        {
            Visible = true,
            Text    = "WorldDesk",
            Icon    = SystemIcons.Application,
        };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Quit", null, (_, _) => ExitThread());
        _tray.ContextMenuStrip = menu;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _wallpaper.Dispose();
        }
        base.Dispose(disposing);
    }
}
