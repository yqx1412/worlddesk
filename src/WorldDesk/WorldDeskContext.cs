using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using WorldDesk.Assets;
using WorldDesk.Host;
using WorldDesk.Library;
using WorldDesk.Tray;
using WorldDesk.Update;

namespace WorldDesk;

sealed class WorldDeskContext : ApplicationContext
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    const int SW_RESTORE = 9;

    private readonly WorldLibrary    _library;
    private readonly WallpaperWindow _wallpaper;
    private readonly TrayManager     _tray;
    private readonly Icon            _appIcon;
    private Settings                 _settings;
    private readonly bool            _justUpdated;

    private MainWindow? _mainWindow;

    public WorldDeskContext(WorldLibrary library, WorldEntry initialWorld, Settings settings, EventWaitHandle showSignal, bool silentStart = false, bool justUpdated = false)
    {
        _settings     = settings;
        _library      = library;
        _justUpdated  = justUpdated;
        _wallpaper = new WallpaperWindow(initialWorld, settings);
        _wallpaper.Show();

        _appIcon = AppIcon.Create();

        _tray = new TrayManager(_wallpaper, ExitThread);
        _tray.LibraryRequested      += OpenMain;
        _tray.SettingsRequested     += OpenMainSettings;
        _tray.UpdateRequested       += StartInstall;
        _tray.MuteToggleRequested   += ToggleMute;

        // Fire-and-forget: check GitHub for a newer release after a short delay
        // so startup isn't slowed down.
        _ = CheckForUpdateAsync();

        // When a second instance starts (e.g. desktop shortcut), it sets this
        // event; we respond by opening the main library window on the UI thread.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                while (true)
                {
                    showSignal.WaitOne();
                    _wallpaper.BeginInvoke(OpenMain);
                }
            }
            catch (ObjectDisposedException) { } // app is shutting down
        });

        // On a manual launch (search, shortcut, double-click) show the library
        // window immediately.  Auto-start passes --startup to suppress this.
        if (!silentStart)
            _wallpaper.BeginInvoke(OpenMain);
    }

    // ── Main window ───────────────────────────────────────────────────────────

    void OpenMain()
    {
        EnsureMainWindow();
        _mainWindow!.Show();
        if (_mainWindow.WindowState == FormWindowState.Minimized)
            _mainWindow.WindowState = FormWindowState.Normal;
        // After an in-app update, force the window to the front even if
        // Windows would normally block focus-stealing.
        if (_justUpdated)
        {
            ShowWindow(_mainWindow.Handle, SW_RESTORE);
            SetForegroundWindow(_mainWindow.Handle);
        }
        else
        {
            _mainWindow.Activate();
        }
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

    void ToggleMute()
    {
        bool muted = !_wallpaper.IsMuted;
        _wallpaper.SetMuted(muted);
        _tray.SetMuted(muted);
    }

    void ApplySettings(Settings updated)
    {
        _settings = updated;
        _settings.Save();
        _settings.ApplyStartWithWindows();
        _wallpaper.UpdateSettings(_settings);
        _tray.SetMuted(_settings.Mute);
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
            _wallpaper.SetRawSensitivity(0.006f);
    }

    // ── Auto-update ───────────────────────────────────────────────────────────

    private UpdateInfo? _pendingUpdate;

    async Task CheckForUpdateAsync()
    {
        await Task.Delay(3000).ConfigureAwait(false); // let startup finish first
        var info = await UpdateChecker.CheckAsync().ConfigureAwait(false);
        if (info is null) return;

        _pendingUpdate = info;
        // All WebView2/tray COM calls must run on the UI (STA) thread.
        _wallpaper.BeginInvoke(() =>
        {
            _tray.SetUpdateAvailable(info);
            _mainWindow?.NotifyUpdateAvailable(info);
        });
    }

    void StartInstall(UpdateInfo info)
    {
        _tray.SetUpdateStatus("Downloading…");
        _mainWindow?.PostUpdateStatus("Downloading…");

        _ = UpdateChecker.DownloadAndInstallAsync(
            info,
            status => _wallpaper.BeginInvoke(() =>
            {
                _tray.SetUpdateStatus(status);
                _mainWindow?.PostUpdateStatus(status);
            }),
            psi => _wallpaper.BeginInvoke(() =>
            {
                // Ensure the data folder exists before writing the flag.
                // %LOCALAPPDATA%\WorldDesk\ is created by Settings.Save() on first run,
                // but the flag write happens just before exit — guard against the edge
                // case where the app is updated before settings were ever saved.
                try
                {
                    Directory.CreateDirectory(
                        Path.GetDirectoryName(UpdateChecker.JustUpdatedFlagPath)!);
                    File.WriteAllText(UpdateChecker.JustUpdatedFlagPath, "1");
                }
                catch { }
                try { File.AppendAllText(
                    Path.Combine(Path.GetTempPath(), "worlddesk_startup.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] launching installer, flag written={File.Exists(UpdateChecker.JustUpdatedFlagPath)}\n");
                } catch { }
                // Start the installer — do NOT self-exit here.
                // RegisterApplicationRestart (called at startup) registers us with Windows
                // Restart Manager.  The installer's /FORCECLOSEAPPLICATIONS tells RM to close
                // us, install the new files, then /RESTARTAPPLICATIONS tells RM to restart us.
                // RM only restarts processes it closed itself; if we call ExitThread() first
                // we self-exit before RM touches us, so RM never restarts us.
                Process.Start(psi);
            }));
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
