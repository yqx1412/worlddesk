using System.Text.Json;

namespace WorldDesk.Library;

public enum DetailLevel { Low, Medium, High }
public enum FpsCap     { Uncapped = 0, Cap30 = 30, Cap60 = 60 }

/// <summary>
/// Persistent settings for WorldDesk.
/// Writes %LOCALAPPDATA%\WorldDesk\settings.json atomically.
/// All failures are silently swallowed so the app never crashes on a bad file.
/// </summary>
public sealed class Settings
{
    static readonly string FilePath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WorldDesk", "settings.json");

    static readonly JsonSerializerOptions Opts =
        new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    // ── World ─────────────────────────────────────────────────────────────────
    public string? ActiveWorldId { get; set; }

    // ── Visual ───────────────────────────────────────────────────────────────
    public DetailLevel Detail { get; set; } = DetailLevel.High;
    public FpsCap      FpsCap { get; set; } = FpsCap.Cap60;

    // ── Auto-pause ───────────────────────────────────────────────────────────
    public bool AutoPauseFullScreen { get; set; } = true;
    public bool AutoPauseLocked     { get; set; } = true;

    // ── Play mode ────────────────────────────────────────────────────────────
    /// <summary>Mouse look sensitivity in play mode. Raw scale value: 0.006 = default (display 3 on 1-10 scale).</summary>
    public float MouseSensitivity { get; set; } = 0.006f;

    // ── System ───────────────────────────────────────────────────────────────
    public bool   StartWithWindows { get; set; } = false;
    public string Hotkey           { get; set; } = "Ctrl+Alt+P";

    // ── Load ─────────────────────────────────────────────────────────────────
    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Opts)
                       ?? new Settings();
        }
        catch { /* corrupt file – start fresh */ }
        return new Settings();
    }

    // ── Save ─────────────────────────────────────────────────────────────────
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Opts));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch { /* best-effort */ }
    }

    // ── Start-with-Windows ───────────────────────────────────────────────────
    const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string AppRegName = "WorldDesk";

    /// <summary>Writes or removes the HKCU Run value to match StartWithWindows.</summary>
    public void ApplyStartWithWindows()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser
                                      .OpenSubKey(RunKeyPath, writable: true);
            if (key == null) return;
            if (StartWithWindows)
            {
                string? exe = System.Diagnostics.Process.GetCurrentProcess()
                                                       .MainModule?.FileName;
                if (exe != null) key.SetValue(AppRegName, $"\"{exe}\"");
            }
            else
            {
                key.DeleteValue(AppRegName, throwOnMissingValue: false);
            }
        }
        catch { /* best-effort */ }
    }
}
