namespace xivAMP;

[Serializable]
public sealed class PlaylistEntry
{
    public string OptionGroup { get; set; } = string.Empty;

    public string OptionName { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public string Duration { get; set; } = string.Empty;

    public double DurationSeconds { get; set; }

    public int SampleRate { get; set; }

    public int BitrateKbps { get; set; }

    public string ScdPath { get; set; } = string.Empty;

    /// <summary>Empty = inherit playlist default, <see cref="VisualSet.DisabledName"/> = VFX OFF.</summary>
    public string VisualSetName { get; set; } = string.Empty;

    /// <summary>
    /// What the UI shows. A user rename wins outright; otherwise the mod's option name is
    /// presented according to the hide-metadata preference. <see cref="OptionName"/> stays
    /// untouched either way - it is Penumbra's identity for this track.
    /// </summary>
    /// <remarks>
    /// Never serialized. It is derived from the other fields plus a display preference, so
    /// persisting it would bake a UI setting into saved playlists and shared presets. It has
    /// no setter, so it was already discarded on load - both attributes are needed because
    /// presets use System.Text.Json while the Dalamud config uses Newtonsoft.
    /// </remarks>
    [System.Text.Json.Serialization.JsonIgnore]
    [Newtonsoft.Json.JsonIgnore]
    public string Label => string.IsNullOrWhiteSpace(this.DisplayName)
        ? PlaylistFormat.PresentName(this.OptionName)
        : this.DisplayName;
}
