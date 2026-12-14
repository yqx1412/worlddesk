using System.Drawing;
using System.Windows.Forms;
using WorldDesk.Assets;
using WorldDesk.Host;
using WorldDesk.Library;
using WorldDesk.Tray;
using WorldDesk.Update;

namespace WorldDesk;

sealed class WorldDeskContext : ApplicationContext
{
    private readonly WorldLibrary    _library;
    private readonly WallpaperWindow _wallpaper;
    private readonly TrayManager     _tray;
    private readonly Icon            _appIcon;
    private Settings                 _settings;

    private MainWindow? _mainWindow;

    public WorldDeskContext(WorldLibrary library, WorldEntry initialWorld, Settings settings)
    {
        _settings  = settings;
        _library   = library;
        _wallpaper = new WallpaperWindow(initialWorld, settings);
        _wallpaper.Show();

        _appIcon = AppIcon.Create();

        _tray = new TrayManager(_wallpaper, ExitThread);
        _tray.LibraryRequested  += OpenMain;
        _tray.SettingsRequested += OpenMainSettings;
        _tray.UpdateRequested   += StartInstall;

        // Fire-and-forget: check GitHub for a newer release after a short delay
        // so startup isn't slowed down.
        _ = CheckForUpdateAsync();
    }

    // ── Main window ───────────────────────────────────────────────────────────

    void OpenMain()
    {
        EnsureMainWindow();
        _mainWindow!.Show();
        _mainWindow.Activate();
    }

    void OpenMainSettings()
    {
        EnsureMainWindow();
        // A message tells the page to switch to the settings view.
        _mainWindow!.ShowView("settings");
        _mainWindow.Show();
        _mainWindow.Activate();
    }

    void EnsureMainWindow()
    {
        if (_mainWindow == null || _mainWindow.IsDisposed)
        {
            _mainWindow = new MainWindow(_library, _wallpaper.CurrentWorldId, _settings);
            _mainWindow.WorldSelected             += SwitchWorld;
            _mainWindow.SettingsChanged           += ApplySettings;
            _mainWindow.ControlsSaved             += ApplyControls;
            _mainWindow.KeyBindingsSaved          += ApplyKeyBindings;
            _mainWindow.InstallUpdateRequested    += () => { if (_pendingUpdate != null) StartInstall(_pendingUpdate); };
            if (_pendingUpdate != null)
                _mainWindow.PendingUpdate = _pendingUpdate;
        }
        if (_mainWindow.WindowState == FormWindowState.Minimized)
            _mainWindow.WindowState = FormWindowState.Normal;
    }

    void SwitchWorld(WorldEntry entry)
    {
        _wallpaper.SwitchTo(entry);
        _mainWindow?.SetActiveWorld(entry.Id);
        _settings.ActiveWorldId = entry.Id;
        _settings.Save();
    }

    void ApplySettings(Settings updated)
    {
        _settings = updated;
        _settings.Save();
        _settings.ApplyStartWithWindows();
        _wallpaper.UpdateSettings(_settings);
    }

    void ApplyControls(string worldId, Dictionary<string, string> controls)
    {
        // Legacy path — kept for compatibility; no-op in the new binding system.
    }

    void ApplyKeyBindings(string worldId, Dictionary<string, string> keyBindings, float? sensitivity)
    {
        if (worldId != _wallpaper.CurrentWorldId) return;
        // Reload entry meta from library so the full controls+bindings are merged.
        var entry = _library.All.FirstOrDefault(e => e.Id == worldId);
        if (entry == null) return;
        // Build an updated WorldJson with the saved bindings applied.
        var meta = entry.Meta == null
            ? new Library.WorldJson { KeyBindings = keyBindings }
            : new Library.WorldJson
            {
                Name         = entry.Meta.Name,
                Controls     = entry.Meta.Controls,
                ExtraCapture = entry.Meta.ExtraCapture,
                KeyBindings  = keyBindings.Count > 0 ? keyBindings : null,
                Patch        = entry.Meta.Patch,
                Detail       = entry.Meta.Detail,
            };
        _wallpaper.SetKeyBindings(meta);
        // Apply per-world sensitivity if set, else fall back to global setting.
        if (sensitivity.HasValue)
            _wallpaper.SetRawSensitivity(sensitivity.Value);
        else
            _wallpaper.SetRawSensitivity(_settings.MouseSensitivity);
    }

    // ── Auto-update ───────────────────────────────────────────────────────────

    private UpdateInfo? _pendingUpdate;

    async Task CheckForUpdateAsync()
    {
        await Task.Delay(3000).ConfigureAwait(false); // let startup finish first
        var info = await UpdateChecker.CheckAsync().ConfigureAwait(false);
        if (info is null) return;

        _pendingUpdate = info;
        _tray.SetUpdateAvailable(info);
        _mainWindow?.NotifyUpdateAvailable(info);
    }

    void StartInstall(UpdateInfo info)
    {
        _tray.SetUpdateStatus("Downloading…");
        _mainWindow?.PostUpdateStatus("Downloading…");

        _ = UpdateChecker.DownloadAndInstallAsync(
            info,
            status =>
            {
                _tray.SetUpdateStatus(status);
                _mainWindow?.PostUpdateStatus(status);
            },
            () => _wallpaper.BeginInvoke(Application.Exit));
    }

    // ── Cleanup ───────────────────────────────────────────────────────────────

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tray.Dispose();
            _appIcon.Dispose();
            _mainWindow?.Dispose();
            _wallpaper.Dispose();
        }
        base.Dispose(disposing);
    }
}
