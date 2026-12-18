namespace WorldDesk.Library;

public enum WorldSource
{
    BuiltIn,        // shipped inside the app's Assets folder
    ImportedFolder, // user imported a local folder / HTML file
    ImportedUrl,    // user imported a URL (link-only, nothing downloaded)
}

/// <summary>
/// Runtime representation of one world in the library.
/// Immutable after construction.
/// </summary>
public sealed class WorldEntry
{
    /// <summary>Stable identifier (folder name for built-in, 8-char GUID for imports).</summary>
    public required string      Id          { get; init; }

    /// <summary>Display name: from world.json "name", or the folder/host name.</summary>
    public required string      Name        { get; init; }

    public required WorldSource Source      { get; init; }

    /// <summary>Absolute folder path. Null for URL-only worlds.</summary>
    public string?              FolderPath  { get; init; }

    /// <summary>URL passed to WebView2.Navigate (file:// for local, https:// for URL worlds).</summary>
    public required string      NavigateUrl { get; init; }

    /// <summary>Absolute path to thumb.jpg / thumb.png, or null if none found.</summary>
    public string?              ThumbPath   { get; internal set; }

    /// <summary>Parsed world.json, or null if the world has no world.json.</summary>
    public WorldJson?           Meta        { get; internal set; }

    /// <summary>True when world.json declares { "needs": { "webgpu": true } }.</summary>
    public bool NeedsWebGpu => Meta?.Needs?.WebGpu == true;
}
