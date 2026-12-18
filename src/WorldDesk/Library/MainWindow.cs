using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using WorldDesk.Update;

namespace WorldDesk.Library;

/// <summary>
/// Single main window with a sidebar nav — Library and Settings are views within it.
/// Replaces the separate LibraryWindow + SettingsWindow.
/// </summary>
public sealed class MainWindow : Form
{
    public event Action<WorldEntry>? WorldSelected;
    public event Action<Settings>?  SettingsChanged;
    public event Action<string, Dictionary<string,string>>? ControlsSaved;
    public event Action<string, Dictionary<string,string>, float?>? KeyBindingsSaved;
    public event Action? InstallUpdateRequested;

    private CoreWebView2Controller?  _controller;
    private CoreWebView2Environment? _env;
    private readonly WorldLibrary   _library;
    private readonly Settings       _settings;
    private string?                 _activeWorldId;
    private readonly Dictionary<string, CheckResult> _checks = new();

    public MainWindow(WorldLibrary library, string? activeWorldId, Settings settings)
    {
        _library       = library;
        _activeWorldId = activeWorldId;
        _settings      = settings;

        Text            = "WorldDesk";
        Size            = new System.Drawing.Size(960, 600);
        MinimumSize     = new System.Drawing.Size(640, 440);
        StartPosition   = FormStartPosition.CenterScreen;
        BackColor       = System.Drawing.Color.FromArgb(13, 13, 20);
        ShowInTaskbar   = true;
        FormBorderStyle = FormBorderStyle.Sizable;
    }

    public void SetActiveWorld(string id)
    {
        _activeWorldId = id;
        RefreshWorlds();
    }

    /// <summary>Switch to a named view ("library" or "settings") after the page loads.</summary>
    public void ShowView(string view)
    {
        if (_controller?.CoreWebView2 is { } wv)
            wv.PostWebMessageAsString($"{{\"type\":\"showView\",\"view\":\"{view}\"}}");
        else
            _pendingView = view; // applied in NavigationCompleted
    }
    private string? _pendingView;

    /// <summary>
    /// Set before the window opens so <see cref="NotifyUpdateAvailable"/> fires after WebView2 is ready.
    /// </summary>
    public UpdateInfo? PendingUpdate { get; set; }

    /// <summary>Sends an updateAvailable message to the HTML page.</summary>
    public void NotifyUpdateAvailable(UpdateInfo info)
    {
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            type    = "updateAvailable",
            version = info.TagName,
            notes   = info.Notes ?? string.Empty,
        });
        if (_controller?.CoreWebView2 is { } wv)
            wv.PostWebMessageAsString(payload);
        else
            PendingUpdate = info; // will be sent after NavigationCompleted
    }

    /// <summary>Forwards a download/install status string to the HTML banner.</summary>
    public void PostUpdateStatus(string status)
    {
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            type   = "updateStatus",
            status,
        });
        if (_controller?.CoreWebView2 is { } wv)
            wv.PostWebMessageAsString(payload);
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try
        {
            await InitWebViewAsync();
        }
        catch (Exception ex)
        {
            try { File.AppendAllText(
                Path.Combine(Path.GetTempPath(), "worlddesk_crash.txt"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] MainWindow.OnLoad: {ex}\n"); } catch { }
            // Show plain error text so the window still appears.
            using var lbl = new System.Windows.Forms.Label
            {
                Text     = "Library failed to load. Try restarting WorldDesk.",
                Dock     = DockStyle.Fill,
                ForeColor = System.Drawing.Color.White,
                Font      = new System.Drawing.Font("Segoe UI", 10f),
                Padding   = new Padding(20),
            };
            Controls.Add(lbl);
        }
    }

    async Task InitWebViewAsync()
    {

        string ud = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WorldDesk", "WebView2-UI");
        Directory.CreateDirectory(ud);

        _env = await CoreWebView2Environment.CreateAsync(null, ud);
        _controller = await _env.CreateCoreWebView2ControllerAsync(Handle);
        _controller.Bounds    = ClientRectangle;
        _controller.IsVisible = true;

        var wv = _controller.CoreWebView2;
        wv.Settings.AreDefaultContextMenusEnabled = false;
        wv.Settings.IsStatusBarEnabled            = false;
        wv.Settings.AreDevToolsEnabled            = true;

        wv.WebMessageReceived  += OnMessage;
        wv.NavigationCompleted += (_, _) =>
        {
            SendWorlds(wv);
            SendSettings(wv);
            if (_pendingView != null)
            {
                wv.PostWebMessageAsString($"{{\"type\":\"showView\",\"view\":\"{_pendingView}\"}}");
                _pendingView = null;
            }
            if (PendingUpdate != null)
            {
                var p = System.Text.Json.JsonSerializer.Serialize(new
                {
                    type    = "updateAvailable",
                    version = PendingUpdate.TagName,
                    notes   = PendingUpdate.Notes ?? string.Empty,
                });
                wv.PostWebMessageAsString(p);
            }
        };

        wv.NavigateToString(BuildHtml());
    } // end InitWebViewAsync

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_controller != null) _controller.Bounds = ClientRectangle;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _controller?.Close();
        base.Dispose(disposing);
    }

    // ── Messaging ─────────────────────────────────────────────────────────────

    void SendWorlds(CoreWebView2 wv)
    {
        var tpl = _library.LoadFullTemplate();
        string json = LibraryHtml.BuildWorldData(
            _library.All, _activeWorldId, _checks,
            tpl.KeyBindings.Count > 0 ? tpl.KeyBindings : null,
            tpl.Sensitivity);
        wv.PostWebMessageAsString(json);
    }

    void SendSettings(CoreWebView2 wv)
    {
        var s = _settings;
        var payload = JsonSerializer.Serialize(new
        {
            type                = "settings",
            autoPauseFullScreen = s.AutoPauseFullScreen,
            autoPauseLocked     = s.AutoPauseLocked,
            detail              = s.Detail.ToString().ToLower(),
            fpsCap              = s.FpsCap == FpsCap.Cap30 ? "30"
                                : s.FpsCap == FpsCap.Cap60 ? "60" : "0",
            startWithWindows    = s.StartWithWindows,
            mute                = s.Mute,
            hideTaskbarInPlayMode = s.HideTaskbarInPlayMode,        });
        wv.PostWebMessageAsString(payload);
    }

    void RefreshWorlds()
    {
        if (_controller?.CoreWebView2 is { } wv) SendWorlds(wv);
    }

    void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string raw;
        try { raw = e.TryGetWebMessageAsString(); } catch { return; }

        Msg? msg;
        try { msg = JsonSerializer.Deserialize<Msg>(raw, _json); } catch { return; }
        if (msg == null) return;

        switch (msg.Action)
        {
            // ── Library actions ───────────────────────────────────────────────
            case "selectWorld":
                if (_library.All.FirstOrDefault(w => w.Id == msg.Id) is { } entry)
                {
                    _activeWorldId = entry.Id;
                    WorldSelected?.Invoke(entry);
                }
                break;

            case "importFile":   Invoke(HandleImportFile);   break;
            case "importFolder": Invoke(HandleImportFolder); break;

            case "importUrl":
                if (!string.IsNullOrWhiteSpace(msg.Data))
                    Invoke(() =>
                    {
                        // Ask the user to name the world before importing.
                        string suggested = Uri.TryCreate(msg.Data, UriKind.Absolute, out var u)
                            ? u.Host : msg.Data!;
                        string? name = PromptName(this, suggested);
                        if (name == null) return; // user cancelled
                        try
                        {
                            var ie = _library.ImportUrl(msg.Data!, name);
                            _activeWorldId = ie.Id;
                            WorldSelected?.Invoke(ie);
                            RefreshWorlds();
                            SwitchToImported();
                            _ = RunCheckAsync(ie);
                        }
                        catch (ArgumentException)
                        {
                            MessageBox.Show(this,
                                "Only http:// and https:// links are accepted.",
                                "Invalid URL",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    });
                break;

            case "removeWorld":
                if (msg.Id != null)
                    Invoke(() =>
                    {
                        string removedId = msg.Id;
                        _library.Remove(removedId);
                        // If the removed world was playing, switch to the first built-in.
                        if (_activeWorldId == removedId)
                        {
                            WorldEntry? fallback = _library.BuiltIn.FirstOrDefault();
                            if (fallback != null)
                            {
                                _activeWorldId = fallback.Id;
                                WorldSelected?.Invoke(fallback);
                            }
                        }
                        RefreshWorlds();
                    });
                break;

            case "installUpdate":
                Invoke(() => InstallUpdateRequested?.Invoke());
                break;

            // ── Settings actions ──────────────────────────────────────────────
            case "saveControls" when msg.Id != null:
                var extra = msg.ExtraCapture ?? Array.Empty<string>();
                _library.SaveControls(msg.Id, extra);
                Invoke(() => ControlsSaved?.Invoke(msg.Id,
                    extra.ToDictionary(k => k, k => k)));
                break;

            case "saveTemplate":
                Dictionary<string,string> tmpl;
                float? tmplSens = null;
                try
                {
                    using var tdoc = System.Text.Json.JsonDocument.Parse(raw);
                    tmpl = tdoc.RootElement.TryGetProperty("keyBindings", out var tEl)
                        ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string,string>>(tEl.GetRawText()) ?? new()
                        : new();
                    if (tdoc.RootElement.TryGetProperty("sensitivity", out var tsEl)
                        && tsEl.ValueKind == System.Text.Json.JsonValueKind.Number)
                        tmplSens = tsEl.GetSingle();
                }
                catch { tmpl = new(); }
                _library.SaveTemplate(tmpl, tmplSens);
                break;

            case "saveBindings" when msg.Id != null:
                // Parse keyBindings and sensitivity directly from raw JSON.
                Dictionary<string,string> kb2;
                float? worldSens = null;
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(raw);
                    kb2 = doc.RootElement.TryGetProperty("keyBindings", out var kbEl)
                        ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string,string>>(kbEl.GetRawText()) ?? new()
                        : new();
                    if (doc.RootElement.TryGetProperty("sensitivity", out var sensEl)
                        && sensEl.ValueKind == System.Text.Json.JsonValueKind.Number)
                        worldSens = sensEl.GetSingle();
                }
                catch { kb2 = new(); }
                var kbFolder2 = _library.SaveKeyBindingsAndSensitivity(msg.Id, kb2, worldSens, applySensitivity: true);
                if (kbFolder2 != null)
                {
                    var kbEntry2 = _library.All.FirstOrDefault(w => w.Id == msg.Id);
                    if (kbEntry2 != null)
                        Invoke(() => KeyBindingsSaved?.Invoke(msg.Id, kb2, worldSens));
                }
                break;

            case "saveSettings" when msg.S != null:
                var sp = msg.S;
                var updated = new Settings
                {
                    ActiveWorldId       = _settings.ActiveWorldId,
                    Hotkey              = _settings.Hotkey,
                    AutoPauseFullScreen = sp.AutoPauseFullScreen,
                    AutoPauseLocked     = sp.AutoPauseLocked,
                    Detail              = sp.Detail == "low"    ? DetailLevel.Low
                                        : sp.Detail == "medium" ? DetailLevel.Medium
                                                               : DetailLevel.High,
                    FpsCap              = sp.FpsCap == "30" ? FpsCap.Cap30
                                        : sp.FpsCap == "0"  ? FpsCap.Uncapped
                                                           : FpsCap.Cap60,
                    StartWithWindows    = sp.StartWithWindows,
                    Mute                = sp.Mute,
                    HideTaskbarInPlayMode = sp.HideTaskbarInPlayMode,
                };
                Invoke(() => SettingsChanged?.Invoke(updated));
                break;
        }
    }

    // ── Import helpers ────────────────────────────────────────────────────────

    async Task RunCheckAsync(WorldEntry entry)
    {
        if (_env == null) return;
        try
        {
            var r = await ImportChecker.RunAsync(entry, _env);
            _checks[entry.Id] = r;
            if (r.ThumbPath != null)
                _library.SetThumbPath(entry.Id, r.ThumbPath);
            RefreshWorlds();
        }
        catch { }
    }

    void SwitchToImported()
    {
        if (_controller?.CoreWebView2 is { } wv)
            wv.PostWebMessageAsString("{\"type\":\"switchTab\",\"tab\":\"mine\"}");
    }

    async void HandleImportFile()
    {
        string? htmlFilePath;
        using (var dlg = new OpenFileDialog
        {
            Title  = "Import world (HTML file)",
            Filter = "HTML files|*.html;*.htm|All files|*.*",
        })
        {
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            htmlFilePath = dlg.FileName;
        }
        // Suggest the filename (without extension) as the world name.
        string suggested = Path.GetFileNameWithoutExtension(htmlFilePath);
        string? name = PromptName(this, suggested);
        if (name == null) return; // user cancelled
        try
        {
            var e2 = await Task.Run(() => _library.ImportHtmlFile(htmlFilePath, name));
            _activeWorldId = e2.Id;
            WorldSelected?.Invoke(e2);
            RefreshWorlds();
            SwitchToImported();
            _ = RunCheckAsync(e2);
        }
        catch (Exception)
        {
            MessageBox.Show(this,
                "Could not import the file. Make sure it is a valid HTML file and try again.",
                "Import failed",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    async void HandleImportFolder()
    {
        string? folderPath;
        using (var dlg = new FolderBrowserDialog
        {
            Description            = "Select a world folder",
            UseDescriptionForTitle = true,
        })
        {
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            folderPath = dlg.SelectedPath;
        }
        // Suggest the folder's leaf name as the world name.
        string suggested = Path.GetFileName(folderPath.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        string? name = PromptName(this, suggested);
        if (name == null) return; // user cancelled
        try
        {
            var e2 = await Task.Run(() => _library.ImportFolder(folderPath, name));
            _activeWorldId = e2.Id;
            WorldSelected?.Invoke(e2);
            RefreshWorlds();
            SwitchToImported();
            _ = RunCheckAsync(e2);
        }
        catch (Exception)
        {
            MessageBox.Show(this,
                "Could not import the folder. Make sure it contains a valid HTML file and try again.",
                "Import failed",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ── Types ─────────────────────────────────────────────────────────────────

    static readonly JsonSerializerOptions _json =
        new() { PropertyNamingPolicy        = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true };

    record SettingsPayload(
        bool AutoPauseFullScreen, bool AutoPauseLocked,
        string Detail, string FpsCap, bool StartWithWindows, bool Mute,
        bool HideTaskbarInPlayMode);

    sealed record Msg(
        [property: JsonPropertyName("action")]       string    Action,
        [property: JsonPropertyName("id")]           string?   Id           = null,
        [property: JsonPropertyName("data")]         string?   Data         = null,
        [property: JsonPropertyName("extraCapture")] string[]? ExtraCapture = null,
        [property: JsonPropertyName("keyBindings")]  Dictionary<string,string>? KeyBindings = null,
        [property: JsonPropertyName("s")]            SettingsPayload? S     = null);

    // ── Name prompt ───────────────────────────────────────────────────────────

    /// <summary>
    /// Shows a small dialog asking the user to name a world.
    /// Returns the trimmed name, or null if the user cancelled.
    /// An empty submission falls back to <paramref name="defaultValue"/>.
    /// </summary>
    static string? PromptName(IWin32Window owner, string defaultValue)
    {
        using var dlg = new Form
        {
            Text            = "Name this world",
            Width           = 340,
            Height          = 132,
            MinimizeBox     = false,
            MaximizeBox     = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition   = FormStartPosition.CenterParent,
        };
        var lbl = new Label   { Text = "Name:", Left = 12, Top = 15, Width = 42, Height = 20, TextAlign = System.Drawing.ContentAlignment.MiddleLeft };
        var txt = new TextBox { Left = 56, Top = 13, Width = 254, Text = defaultValue };
        txt.SelectAll();
        var ok  = new Button  { Text = "Add",    Left = 150, Top = 50, Width = 76, DialogResult = DialogResult.OK };
        var can = new Button  { Text = "Cancel", Left = 234, Top = 50, Width = 76, DialogResult = DialogResult.Cancel };
        dlg.Controls.AddRange(new Control[] { lbl, txt, ok, can });
        dlg.AcceptButton = ok;
        dlg.CancelButton = can;
        if (dlg.ShowDialog(owner) != DialogResult.OK) return null;
        string name = txt.Text.Trim();
        return name.Length > 0 ? name : defaultValue;
    }

    // ── HTML ──────────────────────────────────────────────────────────────────

    static string BuildHtml() => LibraryHtml.BuildMain();
}
