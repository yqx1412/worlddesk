using System.Text.Json;

namespace WorldDesk.Library;

/// <summary>
/// Creates a single <see cref="WorldEntry"/> from a folder, an HTML file, or a URL.
/// Does not modify the filesystem — callers that copy files do so before calling here.
/// </summary>
public static class WorldLoader
{
    static readonly JsonSerializerOptions _jsonOpts =
        new() { PropertyNameCaseInsensitive = true };

    // ── Public factory methods ────────────────────────────────────────────────

    /// <summary>
    /// Load from a folder. Reads world.json if present; falls back to any .html file.
    /// </summary>
    /// <param name="id">
    /// ID to stamp on the entry. When null, uses the folder's leaf name.
    /// </param>
    public static WorldEntry FromFolder(string folderPath, WorldSource source, string? id = null, string? displayName = null)
    {
        WorldJson? meta = ReadWorldJson(folderPath);

        string resolvedId = id ?? Path.GetFileName(folderPath.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        // A world.json with a "url" field navigates to a hosted URL instead of a local file.
        // The folder still holds world.json (and optionally a thumbnail) but no HTML is needed.
        string navigateUrl;
        if (meta?.Url is { Length: > 0 } remoteUrl)
        {
            navigateUrl = remoteUrl;
        }
        else
        {
            string entryFile = meta?.Entry ?? "index.html";
            string entryPath = Path.Combine(folderPath, entryFile);
            if (!File.Exists(entryPath))
            {
                // Fall back to the first .html file found in the folder root
                string? fallback = Directory.GetFiles(folderPath, "*.html").FirstOrDefault();
                if (fallback != null)
                    entryPath = fallback;
            }
            navigateUrl = new Uri(entryPath).AbsoluteUri;
        }

        return new WorldEntry
        {
            Id          = resolvedId,
            Name        = meta?.Name ?? displayName ?? resolvedId,
            Source      = source,
            FolderPath  = folderPath,
            NavigateUrl = navigateUrl,
            ThumbPath   = FindThumb(folderPath),
            Meta        = meta,
        };
    }

    /// <summary>
    /// Load from a single HTML file. Looks for world.json in the same directory.
    /// </summary>
    public static WorldEntry FromHtmlFile(string htmlFilePath, WorldSource source, string? id = null, string? displayName = null)
    {
        string folder = Path.GetDirectoryName(htmlFilePath)!;
        WorldJson? meta = ReadWorldJson(folder);

        string resolvedId = id ?? Path.GetFileNameWithoutExtension(htmlFilePath);

        return new WorldEntry
        {
            Id          = resolvedId,
            Name        = meta?.Name ?? displayName ?? resolvedId,
            Source      = source,
            FolderPath  = folder,
            NavigateUrl = new Uri(htmlFilePath).AbsoluteUri,
            ThumbPath   = FindThumb(folder),
            Meta        = meta,
        };
    }

    /// <summary>
    /// Create a link-only entry for a URL world. Nothing is copied or downloaded.
    /// </summary>
    public static WorldEntry FromUrl(string url, string? id = null, string? name = null)
    {
        string host = Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.Host : "url-world";
        string resolvedId = id ?? host;
        return new WorldEntry
        {
            Id          = resolvedId,
            Name        = name ?? host,
            Source      = WorldSource.ImportedUrl,
            FolderPath  = null,
            NavigateUrl = url,
            ThumbPath   = null,
            Meta        = null,
        };
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    static WorldJson? ReadWorldJson(string folder)
    {
        string path = Path.Combine(folder, "world.json");
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<WorldJson>(
                File.ReadAllText(path), _jsonOpts);
        }
        catch
        {
            return null; // malformed world.json is treated as absent
        }
    }

    static string? FindThumb(string folder)
    {
        foreach (string name in new[] { "thumb.jpg", "thumb.png", "thumbnail.jpg", "thumbnail.png" })
        {
            string p = Path.Combine(folder, name);
            if (File.Exists(p)) return p;
        }
        return null;
    }
}
