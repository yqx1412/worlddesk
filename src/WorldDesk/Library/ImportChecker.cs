using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace WorldDesk.Library;

/// <summary>
/// Verdict from a world import check.
/// </summary>
public sealed record CheckResult(
    string Verdict,  // "Works" | "WorksWithWarnings" | "Failed"
    string Reason,
    bool   WebGpuFound,
    int    Errors,
    double Fps,
    string? ThumbPath = null);

/// <summary>
/// Loads a world in a hidden off-screen WebView2, measures WebGPU support,
/// JS errors and frame rate for up to 20 seconds, then returns a verdict.
/// Must be called on the STA (UI) thread.
/// </summary>
public static class ImportChecker
{
    const int NavTimeoutMs   = 10_000;
    const int FrameWindowMs  = 6_000;
    const int TotalTimeoutMs = 20_000;

    static readonly JsonSerializerOptions _opts =
        new() { PropertyNameCaseInsensitive = true };

    // ── Public entry point ───────────────────────────────────────────────────

    public static async Task<CheckResult> RunAsync(
        WorldEntry entry,
        CoreWebView2Environment env)
    {
        // Hidden off-screen form supplies the HWND WebView2 needs.
        // 854×480 is 16:9 so the captured thumbnail matches the card's aspect ratio.
        var ghost = new Form
        {
            Width           = 854,
            Height          = 480,
            Left            = -10_000,
            Top             = -10_000,
            ShowInTaskbar   = false,
            FormBorderStyle = FormBorderStyle.None,
        };
        ghost.Handle.ToInt64(); // force HWND creation without showing the window

        CoreWebView2Controller? ctrl = null;
        try
        {
            ctrl         = await env.CreateCoreWebView2ControllerAsync(ghost.Handle);
            ctrl.Bounds  = new System.Drawing.Rectangle(0, 0, 854, 480);
            ctrl.IsVisible = true;
            return await RunOnController(ctrl.CoreWebView2, entry);
        }
        catch (Exception ex)
        {
            return Fail("Check error: " + ex.Message);
        }
        finally
        {
            ctrl?.Close();
            ghost.Close();
            ghost.Dispose();
        }
    }

    // ── Core logic ───────────────────────────────────────────────────────────

    static async Task<CheckResult> RunOnController(CoreWebView2 wv, WorldEntry entry)
    {
        // Inject monitoring script before any page script runs.
        await wv.AddScriptToExecuteOnDocumentCreatedAsync(MonitorScript());

        var navTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var chkTcs = new TaskCompletionSource<Payload>(TaskCreationOptions.RunContinuationsAsynchronously);

        wv.NavigationCompleted += (_, a) => navTcs.TrySetResult(a.IsSuccess);
        wv.WebMessageReceived  += (_, e) =>
        {
            try
            {
                var d = JsonSerializer.Deserialize<Payload>(e.TryGetWebMessageAsString(), _opts);
                if (d?.Type == "wd_check") chkTcs.TrySetResult(d);
            }
            catch { /* ignore malformed messages */ }
        };
        wv.NewWindowRequested  += (_, e) => e.Handled = true; // block popups from online pages

        wv.Navigate(entry.NavigateUrl);

        // Wait for navigation.
        bool navOk = await Task.WhenAny(navTcs.Task, Task.Delay(NavTimeoutMs)) == navTcs.Task
                     && navTcs.Task.Result;
        if (!navOk) return Fail("Page failed to load");

        // Wait for frame-count window to finish.
        int remaining = TotalTimeoutMs - NavTimeoutMs;
        bool got = await Task.WhenAny(chkTcs.Task, Task.Delay(remaining)) == chkTcs.Task;
        if (!got) return Fail("No rendering in 20 s — page may need user interaction");

        CheckResult result = BuildVerdict(chkTcs.Task.Result);

        // Capture thumbnail if the world has a local folder.
        if (entry.FolderPath != null)
        {
            string? thumbPath = await CaptureThumbAsync(wv, entry.FolderPath);
            if (thumbPath != null) result = result with { ThumbPath = thumbPath };
        }

        return result;
    }

    // ── Thumbnail capture ────────────────────────────────────────────────────

    static async Task<string?> CaptureThumbAsync(CoreWebView2 wv, string folderPath)
    {
        try
        {
            string path = Path.Combine(folderPath, "thumb.jpg");
            using var ms = new System.IO.MemoryStream();
            await wv.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg, ms);
            if (ms.Length > 0)
            {
                await System.IO.File.WriteAllBytesAsync(path, ms.ToArray());
                return path;
            }
        }
        catch { /* thumbnail is optional — never fail the check over it */ }
        return null;
    }

    // ── Verdict builder ──────────────────────────────────────────────────────

    static CheckResult BuildVerdict(Payload d)
    {
        bool   gpuFound = d.WebGpuFound;
        bool   gpuNeed  = d.WebGpuNeeded;
        int    err      = d.Errors;
        double fps      = Math.Round(d.Fps, 1);

        if (gpuNeed && !gpuFound)
            return new("Failed", "WebGPU required but not available on this device",
                        gpuFound, err, fps);

        if (err > 0 && fps < 5)
            return new("Failed", $"JS errors ({err}) and no rendering detected",
                        gpuFound, err, fps);

        if (err > 0)
            return new("WorksWithWarnings", $"{err} JS error(s) detected",
                        gpuFound, err, fps);

        if (fps < 5)
            return new("WorksWithWarnings", $"Very low frame rate ({fps} fps) — may need user interaction",
                        gpuFound, err, fps);

        string note = gpuFound ? $"{fps} fps · WebGPU" : $"{fps} fps";
        return new("Works", note, gpuFound, err, fps);
    }

    static CheckResult Fail(string reason) => new("Failed", reason, false, 0, 0);

    // ── Monitor script ───────────────────────────────────────────────────────
    // Built as plain string concatenation to avoid $$""" brace-escaping issues.

    static string MonitorScript()
    {
        string dur = FrameWindowMs.ToString();
        return
            "(function() {\n"
          + "  var errors=0, frames=0, start=null;\n"
          + "  var webgpuFound = typeof navigator!=='undefined' && !!navigator.gpu;\n"
          + "  var webgpuNeeded = false;\n"
          + "\n"
          + "  window.addEventListener('error', function(){ errors++; });\n"
          + "  window.addEventListener('unhandledrejection', function(e){\n"
          + "    if(e.reason && String(e.reason).toLowerCase().indexOf('gpu')>=0) webgpuNeeded=true;\n"
          + "    errors++;\n"
          + "  });\n"
          + "\n"
          + "  if(navigator.gpu && navigator.gpu.requestAdapter){\n"
          + "    var _ra=navigator.gpu.requestAdapter.bind(navigator.gpu);\n"
          + "    navigator.gpu.requestAdapter=function(){ webgpuNeeded=true; return _ra.apply(this,arguments); };\n"
          + "  }\n"
          + "\n"
          + "  function raf(ts){\n"
          + "    if(start===null) start=ts;\n"
          + "    frames++;\n"
          + "    if(ts-start < " + dur + "){\n"
          + "      requestAnimationFrame(raf);\n"
          + "    } else {\n"
          + "      window.chrome.webview.postMessage(JSON.stringify({\n"
          + "        type:'wd_check',\n"
          + "        webgpuFound:webgpuFound, webgpuNeeded:webgpuNeeded,\n"
          + "        errors:errors,\n"
          + "        fps: frames/(" + dur + "/1000)\n"
          + "      }));\n"
          + "    }\n"
          + "  }\n"
          + "  window.addEventListener('load', function(){ requestAnimationFrame(raf); });\n"
          + "})();\n";
    }

    // ── DTO ──────────────────────────────────────────────────────────────────

    sealed record Payload(
        [property: JsonPropertyName("type")]        string Type        = "",
        [property: JsonPropertyName("webgpuFound")] bool   WebGpuFound  = false,
        [property: JsonPropertyName("webgpuNeeded")]bool   WebGpuNeeded = false,
        [property: JsonPropertyName("errors")]      int    Errors       = 0,
        [property: JsonPropertyName("fps")]         double Fps          = 0);
}
