using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using WorldDesk.Library;
using WorldDesk.Patch;
using WorldDesk.PlayMode;
using WorldDesk.Power;

namespace WorldDesk.Host;

/// <summary>
/// A borderless WinForms Form that sits behind the desktop icons and hosts
/// WebView2.  Using a real Form means:
/// - The HWND belongs to the WinForms message loop thread.
/// - WebView2 async continuations stay on that thread automatically.
/// - SetParent into WorkerW works (plain GDI window, not DComp like WinUI 3).
/// </summary>
public sealed class WallpaperWindow : Form
{
    private WorldEntry              _entry;
    private Settings                _settings;
    private CoreWebView2Controller? _controller;
    private PlayModeController?     _playMode;
    private InputBridge?            _input;
    private PowerWatcher?           _power;
    private ShellEventSink?         _shellSink;
    private string?                 _patchScriptId;
    private string?                 _remapScriptId;
    private bool                    _webViewSuspended;  // true only after TrySuspendAsync succeeds
    private bool                    _isMuted;           // set from settings at init; toggled at runtime

    public string CurrentWorldId => _entry.Id;

    public WallpaperWindow(WorldEntry entry, Settings settings)
    {
        _entry    = entry;
        _settings = settings;
        _isMuted  = settings.Mute;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar   = false;
        BackColor       = System.Drawing.Color.Black;
        Bounds          = Screen.PrimaryScreen!.Bounds;
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

        // Keep a top-level helper window alive to receive the TaskbarCreated
        // broadcast Explorer sends when the shell (re)starts.
        _shellSink = new ShellEventSink(OnTaskbarCreated);

        await WallpaperHost.Attach(Handle);

        _input    = new InputBridge(Handle);
        _input.SetRawMouseScale(0.006f);
        _playMode = new PlayModeController(Handle, OnPlayModeChanged,
                        () => _settings.HideTaskbarInPlayMode);
        _input.OnExitRequested = () => _playMode?.ExitPlayMode();
        _input.OnRestoreFocus  = () => _playMode?.RestoreFocus();

        // Power watcher: marshal callback to the UI thread.
        _power = new PowerWatcher(
            () => _settings,
            shouldPause =>
            {
                if (!IsDisposed && IsHandleCreated)
                    BeginInvoke(() => SetPaused(shouldPause));
            });

        try
        {
            string udFolder = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WorldDesk", "WebView2");
            System.IO.Directory.CreateDirectory(udFolder);

            var env = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: udFolder);

            _controller = await env.CreateCoreWebView2ControllerAsync(Handle);
            _controller.Bounds    = ClientRectangle;
            _controller.IsVisible = true;

            var wv = _controller.CoreWebView2;
            wv.Settings.IsStatusBarEnabled            = false;
            wv.Settings.AreDefaultContextMenusEnabled = false;
            wv.Settings.IsWebMessageEnabled           = false;  // wallpaper worlds have no message handler
#if DEBUG
            wv.Settings.AreDevToolsEnabled            = true;
#else
            wv.Settings.AreDevToolsEnabled            = false;
#endif
            wv.IsMuted                                = _isMuted;

            // Base patch: applies on every document creation; includes detail + fps.
            _patchScriptId = await PatchLayer.ApplyAsync(
                wv, PatchOptions.From(_entry.Meta?.Patch, _settings,
                    trusted: _entry.Source == WorldSource.BuiltIn));

            // Key-remap: user-defined binding overrides (e.g. W → R).
            _remapScriptId = await PatchLayer.ApplyKeyRemapAsync(
                wv, BuildRemapTable(_entry.Meta));

            // Per-navigation: world-specific hide + auto-start; friendly error on URL worlds that fail offline.
            wv.NavigationCompleted += async (_, args) =>
            {
                if (!args.IsSuccess)
                {
                    if (_entry.Source == WorldSource.ImportedUrl)
                    {
                        string name = System.Net.WebUtility.HtmlEncode(_entry.Name ?? _entry.NavigateUrl);
                        string url  = System.Net.WebUtility.HtmlEncode(_entry.NavigateUrl);
                        await wv.ExecuteScriptAsync("void 0"); // ensure page is ready
                        wv.NavigateToString($@"<!DOCTYPE html><html><head><meta charset='utf-8'>
<style>body{{margin:0;display:flex;align-items:center;justify-content:center;height:100vh;
background:#09091a;font-family:system-ui,sans-serif;color:#cbd5e1;text-align:center;}}
.box{{max-width:380px;}}.ico{{font-size:48px;margin-bottom:16px;opacity:.6;}}
h2{{font-size:18px;font-weight:700;color:#e2e8f0;margin:0 0 8px;}}
p{{font-size:13px;color:#64748b;line-height:1.6;margin:0 0 12px;}}
code{{background:#1a1a30;padding:2px 7px;border-radius:4px;font-size:11px;color:#818cf8;word-break:break-all;}}</style>
</head><body><div class='box'>
<div class='ico'>🌐</div>
<h2>{name}</h2>
<p>This world loads from the internet and needs a connection to run.</p>
<p>Check your network, then switch to another world and back to retry.</p>
<code>{url}</code>
</div></body></html>");
                    }
                    return;
                }
                if (_entry.Meta?.Patch is not { } patch) return;
                await PatchLayer.ApplyPerNavAsync(wv, PatchOptions.From(patch, _settings,
                    trusted: _entry.Source == WorldSource.BuiltIn));
            };

            // Security: block pop-ups and deny all permission requests.
            wv.NewWindowRequested    += (_, e) => e.Handled = true;
            wv.PermissionRequested   += (_, e) => e.State = CoreWebView2PermissionState.Deny;

            // Security: block navigation outside the world's own origin / folder.
            // about: and data: are allowed so NavigateToString (error pages) still works.
            wv.NavigationStarting += (_, e) =>
            {
                if (string.IsNullOrEmpty(e.Uri) ||
                    e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
                    e.Uri.StartsWith("data:",  StringComparison.OrdinalIgnoreCase))
                    return;

                if (!IsAllowedNavigation(e.Uri, _entry))
                    e.Cancel = true;
            };

            wv.Navigate(DetailUrl(_entry));
            _input?.SetWebView(wv);
            _input?.SetWorldControls(_entry.Meta);
            ApplySensitivity(_entry.Meta?.Sensitivity);

            // Re-apply Z-order now that WebView2 is running — the compositor
            // occasionally re-orders Progman children during controller creation.
            WallpaperHost.EnsureZOrder(Handle);

            // Apply pending power state if battery check fired before controller existed.
            if (_power?.IsPaused == true)
                SetPaused(true);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"WebView2 init failed:\n{ex.Message}",
                "WorldDesk",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>Navigate to a different world without restarting WebView2.</summary>
    public async void SwitchTo(WorldEntry entry)
    {
        try
        {
            _entry = entry;
            _input?.SetWorldControls(entry.Meta);
            // Apply per-world sensitivity if set, else global setting.
            ApplySensitivity(entry.Meta?.Sensitivity);
            if (_controller?.CoreWebView2 is not { } wv) return;

            // Update remap script for the new world.
            if (_remapScriptId != null)
                wv.RemoveScriptToExecuteOnDocumentCreated(_remapScriptId);
            _remapScriptId = await PatchLayer.ApplyKeyRemapAsync(wv, BuildRemapTable(entry.Meta));

            wv.Navigate(DetailUrl(entry));
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            // WebView2 was closed while switching — ignore.
        }
    }

    /// <summary>
    /// Apply updated settings.  Re-registers the patch script and re-navigates
    /// if detail level or FPS cap changed, so the new script takes effect.
    /// </summary>
    public async void UpdateSettings(Settings newSettings)
    {
        bool visualChanged = newSettings.Detail != _settings.Detail
                          || newSettings.FpsCap != _settings.FpsCap;
        _settings = newSettings;
        if (_isMuted != newSettings.Mute)
            SetMuted(newSettings.Mute);

        if (_controller?.CoreWebView2 is not { } wv) return;

        if (visualChanged)
        {
            // Remove old script and add a new one with updated options.
            if (_patchScriptId != null)
            {
                wv.RemoveScriptToExecuteOnDocumentCreated(_patchScriptId);
                _patchScriptId = null;
            }
            _patchScriptId = await PatchLayer.ApplyAsync(
                wv, PatchOptions.From(_entry.Meta?.Patch, _settings,
                    trusted: _entry.Source == WorldSource.BuiltIn));
            wv.Navigate(DetailUrl(_entry));
        }
    }

    /// <summary>Toggle play mode on/off.</summary>
    public void TogglePlayMode() => _playMode?.Toggle();

    /// <summary>Mute or unmute the WebView2 audio immediately.</summary>
    public void SetMuted(bool muted)
    {
        _isMuted = muted;
        if (_controller?.CoreWebView2 is { } wv)
            wv.IsMuted = muted;
    }

    /// <summary>Current mute state.</summary>
    public bool IsMuted => _isMuted;

    /// <summary>Apply a sensitivity value immediately (from per-world save or global settings).</summary>
    public void SetSensitivity(float s) => _input?.SetSensitivity(s);

    /// <summary>Apply a raw mouse scale directly (per-world value like 0.005).</summary>
    public void SetRawSensitivity(float v) => _input?.SetRawMouseScale(v);

    /// <summary>Apply per-world raw scale if set, else fall back to the global multiplier.</summary>
    void ApplySensitivity(float? perWorldRaw)
    {
        if (perWorldRaw.HasValue)
            _input?.SetRawMouseScale(perWorldRaw.Value);
        else
            _input?.SetRawMouseScale(0.006f);
    }

    /// <summary>Apply new key-binding overrides after the user edits them in the UI.</summary>
    public async void SetKeyBindings(WorldJson updatedMeta)
    {
        try
        {
            // WorldEntry is a class; update the Meta field directly via reflection isn't possible,
            // so we store the updated meta separately and use it for remap/input.
            _input?.SetWorldControls(updatedMeta);

            if (_controller?.CoreWebView2 is not { } wv) return;
            if (_remapScriptId != null)
                wv.RemoveScriptToExecuteOnDocumentCreated(_remapScriptId);
            _remapScriptId = await PatchLayer.ApplyKeyRemapAsync(wv, BuildRemapTable(updatedMeta));
            // Re-navigate so the new remap script takes effect.
            wv.Navigate(DetailUrl(_entry));
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            // WebView2 was closed while applying bindings — ignore.
        }
    }

    /// <summary>Build the userCode→defaultCode remap table from world metadata.</summary>
    static Dictionary<string, string> BuildRemapTable(WorldJson? meta)
    {
        var table = new Dictionary<string, string>();
        if (meta?.Controls == null || meta.KeyBindings == null) return table;
        foreach (var (action, defaultCode) in meta.Controls)
        {
            if (meta.KeyBindings.TryGetValue(action, out var userCode)
                && !string.Equals(userCode, defaultCode, StringComparison.OrdinalIgnoreCase))
            {
                table[userCode] = defaultCode; // press userCode → world sees defaultCode
            }
        }
        return table;
    }

    /// <summary>Manually pause or resume (from the tray Pause toggle).</summary>
    public void SetManualPause(bool paused) => _power?.SetManualPause(paused);

    /// <summary>True when the power watcher has applied a manual pause.</summary>
    public bool IsManualPause => _power?.IsManualPause ?? false;

    // ── Resize + DPI ──────────────────────────────────────────────────────────

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_controller != null)
            _controller.Bounds = ClientRectangle;
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_HOTKEY     = 0x0312;
        const int WM_DPICHANGED = 0x02E0;

        if (m.Msg == WM_HOTKEY)
        {
            _playMode?.OnHotKey((int)m.WParam);
            return;
        }
        if (m.Msg == WM_DPICHANGED)
        {
            var rect = (NativeMethods.RECT)System.Runtime.InteropServices.Marshal.PtrToStructure(
                m.LParam, typeof(NativeMethods.RECT))!;
            NativeMethods.SetWindowPos(Handle, IntPtr.Zero,
                rect.Left, rect.Top,
                rect.Right - rect.Left, rect.Bottom - rect.Top,
                NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            if (_controller != null)
                _controller.Bounds = ClientRectangle;
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    // ── Cleanup ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Called by ShellEventSink when Explorer broadcasts TaskbarCreated.
    /// Detaches from the old (destroyed) WorkerW and re-attaches to the new one.
    /// </summary>
    void OnTaskbarCreated()
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(async () =>
        {
            WallpaperHost.Detach(Handle);
            try   { await WallpaperHost.Attach(Handle); }
            catch { return; } // shell not yet ready — next TaskbarCreated will retry
            if (_controller != null) WallpaperHost.EnsureZOrder(Handle);
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _shellSink?.Dispose();
            _power?.Dispose();
            _playMode?.Dispose();
            _input?.Dispose();
            _controller?.Close();
        }
        base.Dispose(disposing);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns true when navigating to <paramref name="newUrl"/> is within the
    /// world's allowed scope: same folder for local worlds, same origin for URL worlds.
    /// </summary>
    static bool IsAllowedNavigation(string newUrl, WorldEntry entry)
    {
        if (!Uri.TryCreate(newUrl, UriKind.Absolute, out var nav))
            return false;
        if (!Uri.TryCreate(entry.NavigateUrl, UriKind.Absolute, out var origin))
            return false;

        if (origin.IsFile)
        {
            // Local world: stay within the world's own folder.
            // Append the separator so "worlds/moon/" never matches "worlds/moonrise/".
            string? folder = Path.GetDirectoryName(origin.LocalPath);
            return nav.IsFile && folder is not null &&
                   nav.LocalPath.StartsWith(
                       folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                             + Path.DirectorySeparatorChar,
                       StringComparison.OrdinalIgnoreCase);
        }

        // URL world: same origin (scheme + host + port).
        return nav.Scheme.Equals(origin.Scheme, StringComparison.OrdinalIgnoreCase) &&
               nav.Host.Equals(origin.Host,   StringComparison.OrdinalIgnoreCase) &&
               nav.Port == origin.Port;
    }

    /// <summary>
    /// Appends the detail-level query string from world.json (if present).
    /// Example: "?q=low" appended to "https://world.worlddesk/index.html".
    /// </summary>
    string DetailUrl(WorldEntry entry)
    {
        var suffix = _settings.Detail switch
        {
            DetailLevel.Low    => entry.Meta?.Detail?.Low,
            DetailLevel.Medium => entry.Meta?.Detail?.Medium,
            DetailLevel.High   => entry.Meta?.Detail?.High,
            _                  => null,
        };
        if (string.IsNullOrEmpty(suffix)) return entry.NavigateUrl;

        var baseUrl = entry.NavigateUrl;
        // Convert "?k=v" to "&k=v" when the URL already carries a query string.
        if (suffix.StartsWith('?') && baseUrl.Contains('?'))
            suffix = '&' + suffix[1..];
        return baseUrl + suffix;
    }

    async void SetPaused(bool shouldPause)
    {
        if (_controller?.CoreWebView2 is not { } wv) return;
        try
        {
            if (shouldPause && !_webViewSuspended)
            {
                bool ok = await wv.TrySuspendAsync();
                if (ok) _webViewSuspended = true;
            }
            else if (!shouldPause && _webViewSuspended)
            {
                wv.Resume();
                _webViewSuspended = false;
            }
            // If states already match, do nothing — avoids the 0x8007139F state error.
        }
        catch { /* ignore transient COM state errors */ }
    }

    // ── Play mode callbacks ───────────────────────────────────────────────────

    void OnPlayModeChanged(bool entered)
    {
        if (entered)
            _input?.Enable();
        else
            _input?.Disable();

        if (_controller?.CoreWebView2 is not { } wv) return;

        if (entered)
        {
            _ = wv.ExecuteScriptAsync("""
                (function() {
                  var d = document.createElement('div');
                  d.id = '__wd_hint';
                  d.style.cssText = 'position:fixed;top:16px;left:50%;transform:translateX(-50%);' +
                    'background:rgba(0,0,0,.55);color:#fff;font:14px/1 system-ui;' +
                    'padding:8px 18px;border-radius:20px;z-index:999999;pointer-events:none;' +
                    'transition:opacity .4s';
                  d.textContent = 'Play mode  \u2022  Ctrl+Alt+P to exit';
                  document.body.appendChild(d);
                  setTimeout(function(){d.style.opacity='0';setTimeout(function(){d.remove();},500);},3000);
                })();
                """);
        }
        else
        {
            _ = wv.ExecuteScriptAsync(
                "var h=document.getElementById('__wd_hint');if(h)h.remove();");
        }
    }
}
