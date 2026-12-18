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
    static readonly string ImportRoot  = Path.Combine(DataRoot, "worlds");
    static readonly string IndexPath   = Path.Combine(DataRoot, "worlds.json");
    static readonly string TemplatePath     = Path.Combine(DataRoot, "keyTemplate.json");

    static readonly JsonSerializerOptions JsonOpts =
        new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    /// <summary>
    /// Standard control set written into URL-import stubs so the key-bindings
    /// modal has rows to show. Matches the default whitelist in InputBridge.
    /// </summary>
    static readonly Dictionary<string, string> DefaultControls = new()
    {
        ["move.forward"] = "KeyW",
        ["move.back"]    = "KeyS",
        ["move.left"]    = "KeyA",
        ["move.right"]   = "KeyD",
        ["move.up"]      = "KeyE",
        ["move.down"]    = "KeyQ",
        ["move.fast"]    = "ShiftLeft",
    };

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
                // Accept folders with HTML files (local worlds) OR a world.json that
                // supplies a "url" field (hosted worlds that navigate to a remote URL).
                bool hasHtml      = Directory.GetFiles(dir, "*.html").Any();
                bool hasWorldJson = File.Exists(Path.Combine(dir, "world.json"));
                if (!hasHtml && !hasWorldJson) continue;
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
    public WorldEntry ImportFolder(string sourceFolderPath, string? name = null)
    {
        string id   = ShortGuid();
        string dest = Path.Combine(ImportRoot, id);
        CopyDirectory(sourceFolderPath, dest);
        WorldEntry entry = WorldLoader.FromFolder(dest, WorldSource.ImportedFolder, id, name);
        _entries.Add(entry);
        ApplyTemplateIfNew(entry);
        SeedSensitivityIfAbsent(entry);
        SaveIndex();
        return entry;
    }

    /// <summary>
    /// Update the thumbnail path for an imported world (called after the checker captures one).
    /// </summary>
    public void SetThumbPath(string id, string thumbPath)
    {
        WorldEntry? entry = _entries.FirstOrDefault(e => e.Id == id);
        if (entry != null) entry.ThumbPath = thumbPath;
    }

    /// <summary>
    /// Import from a single HTML file: copies its parent folder into the data directory.
    /// </summary>
    public WorldEntry ImportHtmlFile(string htmlFilePath, string? name = null)
    {
        string id      = ShortGuid();
        string dest    = Path.Combine(ImportRoot, id);
        string srcDir  = Path.GetDirectoryName(htmlFilePath)!;
        CopyDirectory(srcDir, dest);
        string destHtml = Path.Combine(dest, Path.GetFileName(htmlFilePath));
        WorldEntry entry = WorldLoader.FromHtmlFile(destHtml, WorldSource.ImportedFolder, id, name);
        _entries.Add(entry);
        ApplyTemplateIfNew(entry);
        SeedSensitivityIfAbsent(entry);
        SaveIndex();
        return entry;
    }

    /// <summary>
    /// Import from a URL: creates a data folder containing a world.json stub so the
    /// world supports key bindings, sensitivity and patch config like any other import.
    /// Only http:// and https:// are accepted; file://, javascript: and other
    /// schemes are rejected to prevent local-filesystem exposure.
    /// </summary>
    public WorldEntry ImportUrl(string url, string? name = null)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException(
                "Only http:// and https:// URLs are accepted.", nameof(url));

        string id   = ShortGuid();
        string dest = Path.Combine(ImportRoot, id);
        Directory.CreateDirectory(dest);

        // Write a stub world.json with the remote URL so FromFolder can resolve it.
        // The user can expand this file to add controls, patch options, etc.
        string displayName = name ?? parsed.Host;
        var stub = new { url, name = displayName, controls = DefaultControls };
        File.WriteAllText(
            Path.Combine(dest, "world.json"),
            JsonSerializer.Serialize(stub, JsonOpts));

        WorldEntry entry = WorldLoader.FromFolder(dest, WorldSource.ImportedUrl, id, displayName);
        _entries.Add(entry);
        ApplyTemplateIfNew(entry);
        SeedSensitivityIfAbsent(entry);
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

        if ((entry.Source == WorldSource.ImportedFolder || entry.Source == WorldSource.ImportedUrl)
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
                e.FolderPath!,   // URL imports now have a folder path too
                e.Name))
            .ToList();

        Directory.CreateDirectory(DataRoot);
        File.WriteAllText(IndexPath, JsonSerializer.Serialize(records, JsonOpts));
    }

    void TryAddImport(ImportRecord r)
    {
        try
        {
            WorldSource source = r.Kind == "url"
                ? WorldSource.ImportedUrl
                : WorldSource.ImportedFolder;

            string folderPath = r.Path;

            // Migrate old records that stored the raw URL instead of a folder path.
            if (r.Kind == "url" &&
                (r.Path.StartsWith("http://",  StringComparison.OrdinalIgnoreCase) ||
                 r.Path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            {
                folderPath = Path.Combine(ImportRoot, r.Id);
                if (!Directory.Exists(folderPath))
                {
                    Directory.CreateDirectory(folderPath);
                    string displayName = r.Name ?? new Uri(r.Path).Host;
                    var stub = new { url = r.Path, name = displayName };
                    File.WriteAllText(
                        Path.Combine(folderPath, "world.json"),
                        JsonSerializer.Serialize(stub, JsonOpts));
                }
            }

            WorldEntry entry = Directory.Exists(folderPath)
                ? WorldLoader.FromFolder(folderPath, source, r.Id)
                : throw new DirectoryNotFoundException(folderPath);
            // Patch stubs created before v1.1.17 that have no controls.
            if (source == WorldSource.ImportedUrl)
                EnsureUrlControls(entry, folderPath);
            _entries.Add(entry);
        }
        catch { /* skip missing or corrupt imports silently */ }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Saves the user's extra capture keys for a world to its world.json.
    /// Only updates "extraCapture"; the author's "controls" metadata is untouched.
    /// </summary>
    public string? SaveControls(string id, string[] extraCapture)
    {
        WorldEntry? entry = _entries.FirstOrDefault(e => e.Id == id);
        if (entry?.FolderPath == null) return null;

        string jsonPath = Path.Combine(entry.FolderPath, "world.json");
        WorldJson existing;
        try   { existing = File.Exists(jsonPath)
                    ? (JsonSerializer.Deserialize<WorldJson>(File.ReadAllText(jsonPath), JsonOpts) ?? new WorldJson())
                    : new WorldJson(); }
        catch { existing = new WorldJson(); }

        var merged = new
        {
            name         = existing.Name,
            author       = existing.Author,
            description  = existing.Description,
            license      = existing.License,
            source       = existing.Source,
            url          = existing.Url,
            entry        = existing.Entry,
            needs        = existing.Needs,
            controls     = existing.Controls,
            extraCapture = extraCapture.Length > 0 ? extraCapture : null,
            keyBindings  = existing.KeyBindings,
            patch        = existing.Patch,
            detail       = existing.Detail,
        };
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(merged, JsonOpts));
        return entry.FolderPath;
    }

    /// <summary>Saves the user's key-binding overrides (action → DOM code) to world.json.</summary>
    public string? SaveKeyBindings(string id, Dictionary<string, string> keyBindings)
    {
        return SaveKeyBindingsAndSensitivity(id, keyBindings, null, applySensitivity: false);
    }

    public string? SaveKeyBindingsAndSensitivity(
        string id, Dictionary<string, string> keyBindings,
        float? sensitivity, bool applySensitivity)
    {
        WorldEntry? entry = _entries.FirstOrDefault(e => e.Id == id);
        if (entry?.FolderPath == null) return null;

        string jsonPath = Path.Combine(entry.FolderPath, "world.json");
        WorldJson disk;
        try   { disk = File.Exists(jsonPath)
                    ? (JsonSerializer.Deserialize<WorldJson>(File.ReadAllText(jsonPath), JsonOpts) ?? new WorldJson())
                    : new WorldJson(); }
        catch { disk = new WorldJson(); }

        var meta = entry.Meta ?? disk;
        // Keep existing sensitivity unless we're explicitly updating it.
        float? newSens = applySensitivity ? sensitivity : meta.Sensitivity ?? disk.Sensitivity;
        var merged = new
        {
            name         = meta.Name         ?? disk.Name,
            author       = meta.Author       ?? disk.Author,
            description  = meta.Description  ?? disk.Description,
            license      = meta.License      ?? disk.License,
            source       = meta.Source       ?? disk.Source,
            url          = meta.Url          ?? disk.Url,
            entry        = meta.Entry        ?? disk.Entry,
            needs        = meta.Needs        ?? disk.Needs,
            controls     = meta.Controls     ?? disk.Controls,
            extraCapture = meta.ExtraCapture ?? disk.ExtraCapture,
            keyBindings  = keyBindings.Count > 0 ? keyBindings : null,
            sensitivity  = newSens,
            patch        = meta.Patch        ?? disk.Patch,
            detail       = meta.Detail       ?? disk.Detail,
        };
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(merged, JsonOpts));

        entry.Meta = new WorldJson
        {
            Name         = meta.Name,
            Author       = meta.Author,
            Description  = meta.Description,
            License      = meta.License,
            Source       = meta.Source,
            Url          = meta.Url,
            Entry        = meta.Entry,
            Needs        = meta.Needs,
            Controls     = meta.Controls,
            ExtraCapture = meta.ExtraCapture,
            KeyBindings  = keyBindings.Count > 0 ? keyBindings : null,
            Sensitivity  = newSens,
            Patch        = meta.Patch,
            Detail       = meta.Detail,
        };

        return entry.FolderPath;
    }

    // ── Key template ─────────────────────────────────────────────────────────

    /// <summary>Load the global key-binding template (action → DOM code).</summary>
    public Dictionary<string, string> LoadTemplate() => LoadFullTemplate().KeyBindings;

    public float? LoadTemplateSensitivity() => LoadFullTemplate().Sensitivity;

    public record KeyTemplate(
        Dictionary<string, string> KeyBindings,
        float? Sensitivity = null);

    internal KeyTemplate LoadFullTemplate()
    {
        try
        {
            if (File.Exists(TemplatePath))
            {
                var raw = File.ReadAllText(TemplatePath);
                // New format: { "keyBindings": {...}, "sensitivity": 0.005 }
                using var doc = System.Text.Json.JsonDocument.Parse(raw);
                if (doc.RootElement.TryGetProperty("keyBindings", out var kbEl))
                {
                    var kb = JsonSerializer.Deserialize<Dictionary<string, string>>(kbEl.GetRawText(), JsonOpts) ?? new();
                    float? sens = null;
                    if (doc.RootElement.TryGetProperty("sensitivity", out var sEl)
                        && sEl.ValueKind == System.Text.Json.JsonValueKind.Number)
                        sens = sEl.GetSingle();
                    return new KeyTemplate(kb, sens);
                }
                // Legacy format: plain dictionary
                var legacy = JsonSerializer.Deserialize<Dictionary<string, string>>(raw, JsonOpts) ?? new();
                return new KeyTemplate(legacy);
            }
        }
        catch { }
        return new KeyTemplate(new());
    }

    /// <summary>Save the global key-binding template with optional sensitivity.</summary>
    public void SaveTemplate(Dictionary<string, string> template, float? sensitivity = null)
    {
        Directory.CreateDirectory(DataRoot);
        var obj = new { keyBindings = template, sensitivity };
        File.WriteAllText(TemplatePath, JsonSerializer.Serialize(obj, JsonOpts));
    }

    /// <summary>
    /// Apply the template to an entry that has no per-world keyBindings yet.
    /// Only actions present in BOTH the world's controls and the template are affected.
    /// Never overwrites an entry that already has explicit keyBindings.
    /// </summary>
    void ApplyTemplateIfNew(WorldEntry entry)
    {
        if (entry.Meta?.Controls == null) return;
        if (entry.Meta.KeyBindings != null) return;   // per-world binding wins

        var template = LoadTemplate();
        if (template.Count == 0) return;

        var bindings = new Dictionary<string, string>();
        foreach (var (action, _) in entry.Meta.Controls)
        {
            if (template.TryGetValue(action, out var key))
                bindings[action] = key;
        }
        if (bindings.Count == 0) return;
        // Applied in-memory only; persisted to disk only when user explicitly saves.
        entry.Meta.KeyBindings = bindings;
    }

    /// <summary>
    /// Seeds a 0.006 raw sensitivity into a newly imported world's world.json
    /// when neither the world.json nor any user override already supplies one.
    /// No-ops for URL worlds (no folder to write to).
    /// </summary>
    void SeedSensitivityIfAbsent(WorldEntry entry)
    {
        if (entry.Meta?.Sensitivity != null) return;
        float seed = LoadTemplateSensitivity() ?? 0.006f;
        // Applied in-memory only; persisted to disk only when user explicitly saves.
        if (entry.Meta == null) entry.Meta = new WorldJson();
        entry.Meta.Sensitivity = seed;
    }

    /// <summary>
    /// Patches a URL-import's world.json with default controls when the stub
    /// was created before v1.1.17 and has no controls entry. Updates Meta in-memory too.
    /// </summary>
    void EnsureUrlControls(WorldEntry entry, string folderPath)
    {
        if (entry.Meta?.Controls != null) return;   // already has controls

        string jsonPath = Path.Combine(folderPath, "world.json");
        WorldJson existing;
        try   { existing = File.Exists(jsonPath)
                    ? (JsonSerializer.Deserialize<WorldJson>(File.ReadAllText(jsonPath), JsonOpts) ?? new WorldJson())
                    : new WorldJson(); }
        catch { existing = new WorldJson(); }

        var patched = new
        {
            name        = existing.Name,
            url         = existing.Url,
            controls    = DefaultControls,
            sensitivity = existing.Sensitivity,
            keyBindings = existing.KeyBindings,
            patch       = existing.Patch,
        };
        try { File.WriteAllText(jsonPath, JsonSerializer.Serialize(patched, JsonOpts)); }
        catch { /* non-critical: modal will be empty this run, fixed on next writable access */ }

        entry.Meta = new WorldJson
        {
            Name        = existing.Name,
            Url         = existing.Url,
            Controls    = DefaultControls,
            Sensitivity = existing.Sensitivity,
            KeyBindings = existing.KeyBindings,
            Patch       = existing.Patch,
        };
    }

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
