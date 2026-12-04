using System.Windows.Forms;
using WorldDesk.Host;
using WorldDesk.Library;

namespace WorldDesk;

sealed class WorldDeskContext : ApplicationContext
{
    private readonly WorldLibrary    _library;
    private readonly WallpaperWindow _wallpaper;
    private readonly NotifyIcon      _tray;
    private LibraryWindow?           _libraryWindow;

    public WorldDeskContext(WorldLibrary library, WorldEntry initialWorld)
    {
        _library   = library;
        _wallpaper = new WallpaperWindow(initialWorld);
        _wallpaper.Show(); // triggers OnLoad → WorkerW attach → WebView2 init

        _tray = new NotifyIcon
        {
            Visible = true,
            Text    = "WorldDesk",
            Icon    = SystemIcons.Application,
        };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Library\u2026",        null, (_, _) => OpenLibrary());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => ExitThread());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick     += (_, _) => OpenLibrary();
    }

    // ── Library window ────────────────────────────────────────────────────────

    void OpenLibrary()
    {
        if (_libraryWindow == null || _libraryWindow.IsDisposed)
        {
            _libraryWindow = new LibraryWindow(_library, _wallpaper.CurrentWorldId);
            _libraryWindow.WorldSelected += SwitchWorld;
        }

        if (_libraryWindow.WindowState == FormWindowState.Minimized)
            _libraryWindow.WindowState = FormWindowState.Normal;

        _libraryWindow.Show();
        _libraryWindow.Activate();
    }

    void SwitchWorld(WorldEntry entry)
    {
        _wallpaper.SwitchTo(entry);
        _libraryWindow?.SetActiveWorld(entry.Id);
        new Settings { ActiveWorldId = entry.Id }.Save();
    }

    // ── Cleanup ───────────────────────────────────────────────────────────────

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _libraryWindow?.Dispose();
            _wallpaper.Dispose();
        }
        base.Dispose(disposing);
    }
}
