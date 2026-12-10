using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace WorldDesk.Library;

/// <summary>
/// Floating library window: a WinForms Form that hosts a full-window WebView2
/// rendering the world-card grid built by LibraryHtml.
///
/// Communication model:
///   C# → page  PostWebMessageAsString(LibraryHtml.BuildWorldData(...))
///   page → C#  WebMessageReceived event carrying { action, id?, data? }
/// </summary>
public sealed class LibraryWindow : Form
{
    private CoreWebView2Controller? _controller;
    private CoreWebView2Environment? _env;
    private readonly WorldLibrary   _library;
    private string?                 _activeWorldId;
    private readonly Dictionary<string, CheckResult> _checks = new();

    /// <summary>Raised on the UI thread when the user selects or imports a world.</summary>
    public event Action<WorldEntry>? WorldSelected;

    public LibraryWindow(WorldLibrary library, string? activeWorldId)
    {
        _library       = library;
        _activeWorldId = activeWorldId;

        Text             = "WorldDesk \u2014 Library";
        Size             = new System.Drawing.Size(900, 580);
        MinimumSize      = new System.Drawing.Size(620, 420);
        StartPosition    = FormStartPosition.CenterScreen;
        BackColor        = System.Drawing.Color.FromArgb(13, 13, 20);
        ShowInTaskbar    = true;
        FormBorderStyle  = FormBorderStyle.Sizable;
        Icon             = WorldDesk.Assets.AppIcon.Create();
    }

    /// <summary>Update the highlighted card without reopening the window.</summary>
    public void SetActiveWorld(string worldId)
    {
        _activeWorldId = worldId;
        RefreshWorlds();
    }

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

        string udFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WorldDesk", "WebView2-UI");
        Directory.CreateDirectory(udFolder);

        var env = await CoreWebView2Environment.CreateAsync(null, udFolder);
        _env = env;
        _controller = await env.CreateCoreWebView2ControllerAsync(Handle);
        _controller.Bounds    = ClientRectangle;
        _controller.IsVisible = true;

        var wv = _controller.CoreWebView2;
        wv.Settings.AreDefaultContextMenusEnabled = false;
        wv.Settings.IsStatusBarEnabled            = false;
        wv.Settings.AreDevToolsEnabled            = true;

        wv.WebMessageReceived  += OnWebMessage;
        wv.NavigationCompleted += (_, _) => SendWorlds(wv);

        wv.NavigateToString(LibraryHtml.Build());
    }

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
        string json = LibraryHtml.BuildWorldData(_library.All, _activeWorldId, _checks);
        wv.PostWebMessageAsString(json);
    }

    void RefreshWorlds()
    {
        if (_controller?.CoreWebView2 is { } wv) SendWorlds(wv);
    }

    async Task RunCheckAsync(WorldEntry entry)
    {
        if (_env == null) return;
        try
        {
            var result = await ImportChecker.RunAsync(entry, _env);
            _checks[entry.Id] = result;
            RefreshWorlds();
        }
        catch { /* best-effort: check never crashes the app */ }
    }

    void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string raw;
        try   { raw = e.TryGetWebMessageAsString(); }
        catch { return; }

        LibMsg? msg;
        try   { msg = JsonSerializer.Deserialize<LibMsg>(raw, _jsonOpts); }
        catch { return; }
        if (msg == null) return;

        switch (msg.Action)
        {
            case "selectWorld":
                if (_library.All.FirstOrDefault(w => w.Id == msg.Id) is { } entry)
                {
                    _activeWorldId = entry.Id;
                    WorldSelected?.Invoke(entry);
                }
                break;

            case "importFile":
                Invoke(HandleImportFile);
                break;

            case "importFolder":
                Invoke(HandleImportFolder);
                break;

            case "importUrl":
                if (!string.IsNullOrWhiteSpace(msg.Data))
                    Invoke(() =>
                    {
                        WorldEntry ie = _library.ImportUrl(msg.Data!);
                        _activeWorldId = ie.Id;
                        WorldSelected?.Invoke(ie);
                        RefreshWorlds();
                        _ = RunCheckAsync(ie);
                    });
                break;

            case "removeWorld":
                if (msg.Id != null)
                    Invoke(() => { _library.Remove(msg.Id); RefreshWorlds(); });
                break;
        }
    }

    // ── Import dialogs (must run on UI thread) ────────────────────────────────

    void HandleImportFile()
    {
        using var dlg = new OpenFileDialog
        {
            Title  = "Import world (HTML file)",
            Filter = "HTML files|*.html;*.htm|All files|*.*",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        WorldEntry entry = _library.ImportHtmlFile(dlg.FileName);
        _activeWorldId = entry.Id;
        WorldSelected?.Invoke(entry);
        RefreshWorlds();
        _ = RunCheckAsync(entry);
    }

    void HandleImportFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description            = "Select a world folder",
            UseDescriptionForTitle = true,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        WorldEntry entry = _library.ImportFolder(dlg.SelectedPath);
        _activeWorldId = entry.Id;
        WorldSelected?.Invoke(entry);
        RefreshWorlds();
        _ = RunCheckAsync(entry);
    }

    // ── Types ─────────────────────────────────────────────────────────────────

    static readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };

    sealed record LibMsg(
        [property: JsonPropertyName("action")] string  Action,
        [property: JsonPropertyName("id")]     string? Id   = null,
        [property: JsonPropertyName("data")]   string? Data = null);
}
