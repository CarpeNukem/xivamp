using System.Globalization;
using System.Text.RegularExpressions;

namespace xivAMP;

/// <summary>
/// Shared helpers for playlist entry identity and duration parsing/formatting.
/// Single source of truth — do not duplicate these in windows or services.
/// </summary>
/// <summary>How a one-shot playlist sort orders entries.</summary>
public enum PlaylistSortMode
{
    Title,
    Duration,
    Bpm,
}

[Flags]
public enum TrackNameTags
{
    None = 0,
    Bpm = 1,
    Key = 2,
    Length = 4,
    All = Bpm | Key | Length,
}

public static class PlaylistFormat
{
    // Playlist editors (Pickles and friends) append tempo, key and length to every option
    // name. Matched as specific trailing tokens, never as "anything in brackets" - titles
    // legitimately contain parentheses, e.g. "Lost In Dreams (UnKonscious 2024 Anthem)".
    private static readonly Regex MetadataBpmRegex = new(
        @"\s*\((?<!\d)\d{2,3}\s*BPM\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex MetadataKeyRegex = new(
        @"\s*\[(?:(?:1[0-2]|[1-9])[AB](?:\s+[A-G][#b]?m?)?|[A-G][#b]?m?)\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex MetadataDurationRegex = new(
        @"\s*\(\d{1,2}:[0-5]\d(?::[0-5]\d)?\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Energy rating 1-10, which editors insert after the title: "Artist - Title [E5] (142 BPM)".
    // Uppercase E with a number only, so a bare key tag like "[E]" or "[Em]" never matches.
    private static readonly Regex MetadataEnergyRegex = new(
        @"\s*\[E(?:10|[1-9])\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex CollapseWhitespaceRegex = new(
        @"\s{2,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex EmbeddedBpmRegex = new(
        @"(?<!\d)(\d{2,3})\s*BPM",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex EmbeddedDurationRegex = new(
        @"(?<!\d)(\d{1,3}:[0-5]\d(?::[0-5]\d)?)(?!\d)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Pull a tempo out of a track name, as music mods conventionally embed it - for example
    /// "Some Track (128 BPM) [Am]". Returns false when the name carries no tempo.
    /// </summary>
    public static bool TryParseEmbeddedBpm(string value, out int bpm)
    {
        bpm = 0;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var match = EmbeddedBpmRegex.Match(value);
        if (!match.Success || !int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return false;

        // Anything outside this range is a number that happened to sit before "BPM".
        if (parsed is < 40 or > 300)
            return false;

        bpm = parsed;
        return true;
    }

    /// <summary>
    /// Display preference: hide playlist-editor tempo/key/length tags in track names. This
    /// is presentation only - the stored option name is Penumbra's identity for the track
    /// and is never rewritten, so sorting, duration parsing and search keep working on the
    /// full name. Mirrored from <see cref="Configuration"/> when it loads or changes.
    /// </summary>
    public static TrackNameTags HiddenTrackNameTags { get; set; }

    /// <summary>
    /// Remove the energy, tempo, key and length tags a playlist editor added to a track name,
    /// leaving the bare title that identifies the track across renames. Returns the original
    /// when stripping would leave nothing behind.
    /// </summary>
    public static string StripTrackMetadata(string value)
        => StripTrackMetadata(value, TrackNameTags.All, normalizeUntagged: true, stripEnergy: true);

    private static string StripTrackMetadata(string value, TrackNameTags tags, bool normalizeUntagged, bool stripEnergy = false)
    {
        if ((tags == TrackNameTags.None && !stripEnergy) || string.IsNullOrWhiteSpace(value))
            return value;

        var stripped = value;
        if (stripEnergy)
            stripped = MetadataEnergyRegex.Replace(stripped, string.Empty);
        if ((tags & TrackNameTags.Bpm) != 0)
            stripped = MetadataBpmRegex.Replace(stripped, string.Empty);
        if ((tags & TrackNameTags.Key) != 0)
            stripped = MetadataKeyRegex.Replace(stripped, string.Empty);
        if ((tags & TrackNameTags.Length) != 0)
            stripped = MetadataDurationRegex.Replace(stripped, string.Empty);

        if (!normalizeUntagged && stripped == value)
            return value;

        stripped = CollapseWhitespaceRegex.Replace(stripped, " ").Trim().Trim('-').Trim();
        return string.IsNullOrWhiteSpace(stripped) ? value : stripped;
    }

    /// <summary>The name as displayed with the selected metadata tags hidden.</summary>
    public static string PresentName(string optionName)
        => StripTrackMetadata(optionName, HiddenTrackNameTags, normalizeUntagged: false);

    /// <summary>
    /// Find the option a saved track now goes by after a playlist editor added or removed
    /// its energy/tempo/key/length tags. Both sides are compared with the tags stripped, so a
    /// July playlist saying "Artist - Title" still finds "Artist - Title (142 BPM) (00:04:18)"
    /// and vice versa. Only an unambiguous match counts: two options that collapse to the
    /// same stripped name mean a guess, and a wrong track mid-set is worse than a missing one.
    /// </summary>
    public static bool TryMatchRenamedOption(string optionName, IEnumerable<string> options, out string match)
    {
        match = string.Empty;
        if (string.IsNullOrWhiteSpace(optionName))
            return false;

        var wanted = StripTrackMetadata(optionName);
        string? found = null;
        foreach (var option in options)
        {
            if (string.IsNullOrWhiteSpace(option)
                || !string.Equals(StripTrackMetadata(option), wanted, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (found is not null && !string.Equals(found, option, StringComparison.OrdinalIgnoreCase))
                return false;

            found = option;
        }

        if (found is null || string.Equals(found, optionName, StringComparison.OrdinalIgnoreCase))
            return false;

        match = found;
        return true;
    }

    public static string EntryKey(string optionGroup, string optionName)
        => $"{optionGroup}\u001F{optionName}";

    public static bool IsEntryIdentity(PlaylistEntry entry, string optionGroup, string optionName)
        => string.Equals(entry.OptionGroup, optionGroup, StringComparison.OrdinalIgnoreCase)
            && string.Equals(entry.OptionName, optionName, StringComparison.OrdinalIgnoreCase);

    public static string FormatDuration(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.TotalHours >= 1
            ? FormattableString.Invariant($"{time.Days * 24 + time.Hours}:{time.Minutes:00}:{time.Seconds:00}")
            : time.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    internal static string FormatPlaylistSummary(int trackCount, double totalSeconds, int maxCharacters)
    {
        var count = trackCount.ToString(CultureInfo.InvariantCulture);
        var label = trackCount == 1 ? "1 track" : $"{count} tracks";
        if (totalSeconds <= 0)
            return label;

        var duration = FormatDuration(totalSeconds);
        var countWidth = maxCharacters - duration.Length - 2;
        if (label.Length > countWidth)
            label = $"{count} tr";
        if (label.Length > countWidth)
            label = count.Length <= countWidth ? count : "";

        return label + duration.PadLeft(Math.Max(duration.Length, maxCharacters - label.Length));
    }

    /// <summary>Parse plain seconds, m:ss, mm:ss, or h:mm:ss.</summary>
    public static bool TryParseDuration(string value, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds))
            return seconds > 0;

        var parts = value.Split(':');
        if (parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var secs))
        {
            seconds = minutes * 60 + secs;
            return seconds > 0;
        }

        if (parts.Length == 3
            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out minutes)
            && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out secs))
        {
            seconds = hours * 3600 + minutes * 60 + secs;
            return seconds > 0;
        }

        return false;
    }

    /// <summary>
    /// Parse the last m:ss or h:mm:ss value embedded in a track or option name.
    /// Penumbra music mods commonly append durations such as "(00:09:42)".
    /// </summary>
    public static bool TryParseEmbeddedDuration(string value, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var matches = EmbeddedDurationRegex.Matches(value);
        return matches.Count > 0
            && TryParseDuration(matches[^1].Groups[1].Value, out seconds);
    }
}
