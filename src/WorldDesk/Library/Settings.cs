using System.Text.Json;

namespace WorldDesk.Library;

/// <summary>
/// Tiny persistent settings store.
/// Writes %LOCALAPPDATA%\WorldDesk\settings.json atomically on each save.
/// All failures are silently swallowed so the app never crashes on a bad settings file.
/// </summary>
public sealed class Settings
{
    static readonly string Path = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WorldDesk", "settings.json");

    static readonly JsonSerializerOptions Opts =
        new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public string? ActiveWorldId { get; set; }

    // ── Load ──────────────────────────────────────────────────────────────────

    public static Settings Load()
    {
        try
        {
            if (File.Exists(Path))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path), Opts)
                       ?? new Settings();
        }
        catch { /* corrupt file – start fresh */ }
        return new Settings();
    }

    // ── Save ──────────────────────────────────────────────────────────────────

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            string tmp = Path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Opts));
            File.Move(tmp, Path, overwrite: true);
        }
        catch { /* best-effort */ }
    }
}
