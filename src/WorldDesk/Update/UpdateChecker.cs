using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WorldDesk.Update;

/// <summary>Holds info about a newer release fetched from GitHub.</summary>
public sealed record UpdateInfo(Version Latest, string DownloadUrl, string TagName, string? Notes);

/// <summary>
/// Checks the GitHub Releases API for a newer version and
/// downloads + launches the installer when asked.
/// </summary>
public static class UpdateChecker
{
    static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

    static UpdateChecker()
    {
        _http.DefaultRequestHeaders.Add("User-Agent", "WorldDesk-UpdateChecker/1.0");
    }

    const string ApiUrl = "https://api.github.com/repos/yqx1412/worlddesk/releases/latest";

    /// <summary>Running app version (Major.Minor.Build from assembly).</summary>
    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v is null ? new Version(0, 0, 0) : new Version(v.Major, v.Minor, v.Build);
        }
    }

    /// <summary>
    /// Returns an <see cref="UpdateInfo"/> when a newer release exists, null otherwise.
    /// Never throws — network failures are swallowed silently.
    /// </summary>
    public static async Task<UpdateInfo?> CheckAsync()
    {
        try
        {
            var json    = await _http.GetStringAsync(ApiUrl).ConfigureAwait(false);
            var release = JsonSerializer.Deserialize<GhRelease>(json, _opts);
            if (release?.TagName is null) return null;

            var tag = release.TagName.TrimStart('v');
            if (!Version.TryParse(tag, out var latest)) return null;
            if (latest <= CurrentVersion) return null;

            var arch  = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
            var asset = release.Assets?.FirstOrDefault(a =>
                a.Name?.Contains(arch, StringComparison.OrdinalIgnoreCase) == true &&
                a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

            var url = asset?.DownloadUrl ?? release.HtmlUrl ?? string.Empty;
            return new UpdateInfo(latest, url, release.TagName, release.Body);
        }
        catch { return null; }
    }

    /// <summary>
    /// Downloads the installer to %TEMP% and launches it silently.
    /// Calls <paramref name="onStatus"/> with progress text, then <paramref name="onDone"/> when the
    /// installer process has started (the app should exit at that point).
    /// </summary>
    public static async Task DownloadAndInstallAsync(
        UpdateInfo info,
        Action<string> onStatus,
        Action         onDone)
    {
        try
        {
            var arch     = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
            var filename = $"WorldDesk_Setup_{info.Latest}_{arch}.exe";
            var dest     = Path.Combine(Path.GetTempPath(), filename);

            onStatus("Downloading…");
            var bytes = await _http.GetByteArrayAsync(info.DownloadUrl).ConfigureAwait(false);
            await File.WriteAllBytesAsync(dest, bytes).ConfigureAwait(false);

            onStatus("Launching installer…");
            Process.Start(new ProcessStartInfo(dest)
            {
                // /CLOSEAPPLICATIONS — installer closes WorldDesk before copying files
                // /RESTARTAPPLICATIONS — installer restarts it after
                Arguments       = "/SILENT /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
                UseShellExecute = true,
            });

            onDone();
        }
        catch (Exception ex)
        {
            onStatus($"Update failed: {ex.Message}");
        }
    }

    // ── GitHub API types ──────────────────────────────────────────────────────

    static readonly JsonSerializerOptions _opts = new() { PropertyNameCaseInsensitive = true };

    record GhRelease(
        [property: JsonPropertyName("tag_name")] string?        TagName,
        [property: JsonPropertyName("html_url")]  string?        HtmlUrl,
        [property: JsonPropertyName("body")]      string?        Body,
        [property: JsonPropertyName("assets")]    List<GhAsset>? Assets);

    record GhAsset(
        [property: JsonPropertyName("name")]                 string? Name,
        [property: JsonPropertyName("browser_download_url")] string? DownloadUrl);
}
