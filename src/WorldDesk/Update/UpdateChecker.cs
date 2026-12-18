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
    // Short timeout for the lightweight API check only.
    static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

    // Separate client for large binary downloads — no short timeout.
    static readonly HttpClient _httpDownload = new() { Timeout = Timeout.InfiniteTimeSpan };

    static UpdateChecker()
    {
        _http.DefaultRequestHeaders.Add("User-Agent", "WorldDesk-UpdateChecker/1.0");
        _httpDownload.DefaultRequestHeaders.Add("User-Agent", "WorldDesk-UpdateChecker/1.0");
    }

    const string ApiUrl = "https://api.github.com/repos/yqx1412/worlddesk/releases/latest";

    /// <summary>
    /// Flag file written before exiting for an update; checked on the next launch.
    /// Stored in the app's own data folder so only WorldDesk itself can set it.
    /// </summary>
    public static readonly string JustUpdatedFlagPath =
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WorldDesk", "just_updated");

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
        Action<string>          onStatus,
        Action<ProcessStartInfo> onLaunch)
    {
        try
        {
            var arch     = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
            var filename = $"WorldDesk_Setup_{info.Latest}_{arch}.exe";
            var destDir  = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WorldDesk", "updates");
            Directory.CreateDirectory(destDir);
            var destPath = Path.Combine(destDir, filename);

            onStatus("Downloading…");
            using var response = await _httpDownload
                .GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var total = response.Content.Headers.ContentLength;
            await using (var src  = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            await using (var dest = File.Create(destPath))
            {
                var buf        = new byte[81920]; // 80 KB chunks
                long downloaded = 0;
                int  read;
                while ((read = await src.ReadAsync(buf).ConfigureAwait(false)) > 0)
                {
                    await dest.WriteAsync(buf.AsMemory(0, read)).ConfigureAwait(false);
                    downloaded += read;
                    if (total > 0)
                        onStatus($"Downloading… {downloaded * 100 / total}%");
                }
            } // dest flushed and closed here, before signature check

            // Verify the Authenticode signature before running anything.
            onStatus("Verifying signature…");
            int trustHr = WinVerifyTrustRaw(destPath);
            const int TRUST_E_SUCCESS              = 0;
            const int TRUST_E_NOSIGNATURE          = unchecked((int)0x800B0100);
            const int TRUST_E_SUBJECT_FORM_UNKNOWN = unchecked((int)0x800B0003); // unsigned on some Windows builds
            if (trustHr != TRUST_E_SUCCESS && trustHr != TRUST_E_NOSIGNATURE && trustHr != TRUST_E_SUBJECT_FORM_UNKNOWN)
            {
                try { File.Delete(destPath); } catch { }
                onStatus($"Update aborted: installer signature is invalid (hr=0x{(uint)trustHr:X8}). The file may have been tampered with.");
                return;
            }

            onStatus("Launching installer…");
            var psi = new ProcessStartInfo(destPath)
            {
                // /CLOSEAPPLICATIONS — installer closes WorldDesk before copying files
                // /RESTARTAPPLICATIONS — installer restarts it after
                Arguments       = "/SILENT /FORCECLOSEAPPLICATIONS /RESTARTAPPLICATIONS /SUPPRESSMSGBOXES",
                UseShellExecute = true,
            };

            onLaunch(psi);
        }
        catch (Exception ex)
        {
            onStatus($"Update failed: {ex.Message}");
        }
    }

    // ── Authenticode verification (WinVerifyTrust) ────────────────────────────

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
    static extern int WinVerifyTrust(
        IntPtr hWnd, [In] ref Guid pgActionID, [In] ref WINTRUST_DATA pWVTData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WINTRUST_FILE_INFO
    {
        public uint   cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WINTRUST_DATA
    {
        public uint   cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint   dwUIChoice;           // 2 = WTD_UI_NONE
        public uint   fdwRevocationChecks;  // 0x2 = WTD_REVOKE_CHAIN
        public uint   dwUnionChoice;        // 1 = WTD_CHOICE_FILE
        public IntPtr pUnion;               // → WINTRUST_FILE_INFO
        public uint   dwStateAction;        // 0 = WTD_STATEACTION_IGNORE
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint   dwProvFlags;          // 0x10 = revocation chain excl. root
        public uint   dwUIContext;
        public IntPtr pSignatureSettings;
    }

    /// <summary>
    /// Returns the raw WinVerifyTrust HRESULT for the file.
    /// 0 = valid trusted signature; 0x800B0100 = unsigned; anything else = bad/tampered.
    /// </summary>
    static int WinVerifyTrustRaw(string path)
    {
        var fi = new WINTRUST_FILE_INFO
        {
            cbStruct       = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
            pcwszFilePath  = path,
            hFile          = IntPtr.Zero,
            pgKnownSubject = IntPtr.Zero,
        };

        nint pFi = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        try
        {
            Marshal.StructureToPtr(fi, pFi, false);

            var wd = new WINTRUST_DATA
            {
                cbStruct            = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                pPolicyCallbackData = IntPtr.Zero,
                pSIPClientData      = IntPtr.Zero,
                dwUIChoice          = 2,           // WTD_UI_NONE
                fdwRevocationChecks = 0x2,         // WTD_REVOKE_CHAIN: reject revoked certs
                dwUnionChoice       = 1,           // WTD_CHOICE_FILE
                pUnion              = pFi,
                dwStateAction       = 0,           // WTD_STATEACTION_IGNORE
                hWVTStateData       = IntPtr.Zero,
                pwszURLReference    = IntPtr.Zero,
                dwProvFlags         = 0x00000010,  // WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT
                dwUIContext         = 0,
                pSignatureSettings  = IntPtr.Zero,
            };

            // WINTRUST_ACTION_GENERIC_VERIFY_V2
            var actionId = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            int hr = WinVerifyTrust(IntPtr.Zero, ref actionId, ref wd);

            // 0                    = TRUST_E_SUCCESS              — valid signature
            // unchecked 0x800B0100 = TRUST_E_NOSIGNATURE            — unsigned (most Windows builds)
            // unchecked 0x800B0003 = TRUST_E_SUBJECT_FORM_UNKNOWN   — unsigned (some Windows builds)
            // anything else        = bad/tampered
            System.Diagnostics.Debug.WriteLine($"[UpdateChecker] WinVerifyTrust hr=0x{(uint)hr:X8} path={path}");
            return hr;
        }
        finally
        {
            Marshal.FreeHGlobal(pFi);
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
