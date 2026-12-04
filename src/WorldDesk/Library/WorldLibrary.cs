using System.Text.Json;

namespace WorldDesk.Library;

/// <summary>
/// Manages the full list of worlds: built-in library worlds (from the Assets folder)
/// plus user-imported worlds (persisted in %LOCALAPPDATA%\WorldDesk\worlds.json).
/// </summary>
public sealed class WorldLibrary
{
    // ── Storage paths ─────────────────────────────────────────────────────────

    static readonly string DataRoot   = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WorldDesk");
    static readonly string ImportRoot = Path.Combine(DataRoot, "worlds");
    static readonly string IndexPath  = Path.Combine(DataRoot, "worlds.json");

    static readonly JsonSerializerOptions JsonOpts =
        new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    // ── State ─────────────────────────────────────────────────────────────────

    readonly List<WorldEntry> _entries = new();

    /// <summary>All worlds: built-in first, then user imports.</summary>
    public IReadOnlyList<WorldEntry> All => _entries;

    /// <summary>Built-in worlds only (shipped inside the app).</summary>
    public IEnumerable<WorldEntry> BuiltIn => _entries.Where(e => e.Source == WorldSource.BuiltIn);

    /// <summary>User-imported worlds.</summary>
    public IEnumerable<WorldEntry> Imported => _entries.Where(e => e.Source != WorldSource.BuiltIn);

    // ── Load ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Populates the library. Call once at startup on the UI thread.
    /// </summary>
    /// <param name="assetsFolder">
    /// The app's Assets directory. Every subdirectory that contains at least one
    /// .html file is treated as a built-in world.
    /// </param>
    public void Load(string assetsFolder)
    {
        _entries.Clear();

        // 1. Built-in worlds
        if (Directory.Exists(assetsFolder))
        {
            foreach (string dir in Directory.GetDirectories(assetsFolder).OrderBy(d => d))
            {
                if (!Directory.GetFiles(dir, "*.html").Any()) continue;
                _entries.Add(WorldLoader.FromFolder(dir, WorldSource.BuiltIn));
            }
        }

        // 2. Imported worlds
        Directory.CreateDirectory(ImportRoot);
        if (File.Exists(IndexPath))
        {
            try
            {
                var records = JsonSerializer.Deserialize<List<ImportRecord>>(
                    File.ReadAllText(IndexPath), JsonOpts) ?? new();
                foreach (ImportRecord r in records)
                    TryAddImport(r);
            }
            catch { /* ignore a corrupt index */ }
        }
    }

    // ── Import ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Import from a folder: copies the whole folder into the data directory.
    /// </summary>
    public WorldEntry ImportFolder(string sourceFolderPath)
    {
        string id   = ShortGuid();
        string dest = Path.Combine(ImportRoot, id);
        CopyDirectory(sourceFolderPath, dest);
        WorldEntry entry = WorldLoader.FromFolder(dest, WorldSource.ImportedFolder, id);
        _entries.Add(entry);
        SaveIndex();
        return entry;
    }

    /// <summary>
    /// Import from a single HTML file: copies its parent folder into the data directory.
    /// </summary>
    public WorldEntry ImportHtmlFile(string htmlFilePath)
    {
        string id      = ShortGuid();
        string dest    = Path.Combine(ImportRoot, id);
        string srcDir  = Path.GetDirectoryName(htmlFilePath)!;
        CopyDirectory(srcDir, dest);
        string destHtml = Path.Combine(dest, Path.GetFileName(htmlFilePath));
        WorldEntry entry = WorldLoader.FromHtmlFile(destHtml, WorldSource.ImportedFolder, id);
        _entries.Add(entry);
        SaveIndex();
        return entry;
    }

    /// <summary>
    /// Import from a URL: no download, link-only.
    /// </summary>
    public WorldEntry ImportUrl(string url, string? name = null)
    {
        string id    = ShortGuid();
        WorldEntry entry = WorldLoader.FromUrl(url, id, name);
        _entries.Add(entry);
        SaveIndex();
        return entry;
    }

    /// <summary>
    /// Remove an imported world. Deletes its copied folder if it is a local import.
    /// Built-in worlds cannot be removed.
    /// </summary>
    public bool Remove(string id)
    {
        WorldEntry? entry = _entries.FirstOrDefault(e => e.Id == id);
        if (entry == null || entry.Source == WorldSource.BuiltIn) return false;

        if (entry.Source == WorldSource.ImportedFolder
            && entry.FolderPath != null
            && Directory.Exists(entry.FolderPath))
        {
            Directory.Delete(entry.FolderPath, recursive: true);
        }

        _entries.Remove(entry);
        SaveIndex();
        return true;
    }

    // ── Persistence ───────────────────────────────────────────────────────────

    void SaveIndex()
    {
        List<ImportRecord> records = _entries
            .Where(e => e.Source != WorldSource.BuiltIn)
            .Select(e => new ImportRecord(
                e.Id,
                e.Source == WorldSource.ImportedUrl ? "url" : "folder",
                e.Source == WorldSource.ImportedUrl ? e.NavigateUrl : e.FolderPath!,
                e.Name))
            .ToList();

        Directory.CreateDirectory(DataRoot);
        File.WriteAllText(IndexPath, JsonSerializer.Serialize(records, JsonOpts));
    }

    void TryAddImport(ImportRecord r)
    {
        try
        {
            WorldEntry entry = r.Kind == "url"
                ? WorldLoader.FromUrl(r.Path, r.Id, r.Name)
                : Directory.Exists(r.Path)
                    ? WorldLoader.FromFolder(r.Path, WorldSource.ImportedFolder, r.Id)
                    : throw new DirectoryNotFoundException(r.Path);
            _entries.Add(entry);
        }
        catch { /* skip missing or corrupt imports silently */ }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    static string ShortGuid() => Guid.NewGuid().ToString("N")[..8];

    static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (string file in Directory.GetFiles(src))
            File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), overwrite: true);
        foreach (string dir in Directory.GetDirectories(src))
            CopyDirectory(dir, Path.Combine(dst, Path.GetFileName(dir)));
    }

    // ── Persistence record ────────────────────────────────────────────────────

    sealed record ImportRecord(string Id, string Kind, string Path, string? Name);
}
