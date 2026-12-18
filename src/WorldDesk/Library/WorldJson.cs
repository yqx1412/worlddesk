using System.Text.Json.Serialization;

namespace WorldDesk.Library;

/// <summary>
/// Deserialized from a world's optional world.json file.
/// Every field is optional — a world without world.json is fully valid.
/// Schema matches spec section 8.
/// </summary>
public sealed class WorldJson
{
    [JsonPropertyName("name")]        public string?       Name        { get; init; }
    [JsonPropertyName("author")]      public string?       Author      { get; init; }
    [JsonPropertyName("description")] public string?       Description { get; init; }
    [JsonPropertyName("license")]     public string?       License     { get; init; }
    [JsonPropertyName("source")]      public string?       Source      { get; init; }
    /// <summary>Remote URL to navigate to instead of the local entry file (for hosted built-in worlds).</summary>
    [JsonPropertyName("url")]      public string?       Url      { get; init; }
    [JsonPropertyName("entry")]    public string?       Entry    { get; init; }
    [JsonPropertyName("needs")]    public WorldNeeds?   Needs    { get; init; }
    [JsonPropertyName("controls")] public Dictionary<string, string>? Controls { get; init; }
    [JsonPropertyName("extraCapture")] public string[]? ExtraCapture { get; init; }
    /// <summary>User key-binding overrides: action-id → DOM code (e.g. "move.forward" → "KeyW").</summary>
    [JsonPropertyName("keyBindings")] public Dictionary<string, string>? KeyBindings { get; set; }
    /// <summary>Per-world mouse-look sensitivity override (e.g. 0.003). Null = use global setting.</summary>
    [JsonPropertyName("sensitivity")] public float? Sensitivity { get; set; }
    [JsonPropertyName("patch")]    public WorldPatch?   Patch    { get; init; }
    [JsonPropertyName("detail")]   public WorldDetail?  Detail   { get; init; }
}

public sealed class WorldNeeds
{
    [JsonPropertyName("webgpu")] public bool WebGpu { get; init; }
    [JsonPropertyName("webgl")]  public bool WebGl  { get; init; }
}

public sealed class WorldPatch
{
    [JsonPropertyName("keyNameFix")]      public bool?          KeyNameFix      { get; init; }
    [JsonPropertyName("fakePointerLock")] public bool?          FakePointerLock { get; init; }
    [JsonPropertyName("fakeFullscreen")]  public bool?          FakeFullscreen  { get; init; }
    [JsonPropertyName("focusGuard")]      public bool?          FocusGuard      { get; init; }
    [JsonPropertyName("autoStart")]       public WorldAutoStart? AutoStart      { get; init; }
    [JsonPropertyName("hide")]            public string[]?      Hide            { get; init; }
}

public sealed class WorldAutoStart
{
    /// <summary>CSS selector to click after the page loads (e.g. "#d" for Abyssal Garden).</summary>
    [JsonPropertyName("click")] public string? Click { get; init; }
    /// <summary>Arbitrary JS snippet to run after the page loads.</summary>
    [JsonPropertyName("js")]    public string? Js    { get; init; }
}

public sealed class WorldDetail
{
    [JsonPropertyName("low")]    public string? Low    { get; init; }
    [JsonPropertyName("medium")] public string? Medium { get; init; }
    [JsonPropertyName("high")]   public string? High   { get; init; }
}
