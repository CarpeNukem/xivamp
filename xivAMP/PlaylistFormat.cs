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

public static class PlaylistFormat
{
    // Playlist editors (Pickles and friends) append tempo, key and length to every option
    // name. Matched as specific trailing tokens, never as "anything in brackets" - titles
    // legitimately contain parentheses, e.g. "Lost In Dreams (UnKonscious 2024 Anthem)".
    private static readonly Regex MetadataBpmRegex = new(
        @"\s*\((?<!\d)\d{2,3}\s*BPM\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex MetadataKeyRegex = new(
        @"\s*\[[A-G](#|b)?m?\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex MetadataDurationRegex = new(
        @"\s*\(\d{1,2}:[0-5]\d(?::[0-5]\d)?\)",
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
    public static bool HideTrackMetadata { get; set; }

    /// <summary>
    /// Remove the tempo, key and length tags a playlist editor appended to a track name.
    /// Returns the original when stripping would leave nothing behind.
    /// </summary>
    public static string StripTrackMetadata(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return value;

        var stripped = MetadataDurationRegex.Replace(
            MetadataKeyRegex.Replace(
                MetadataBpmRegex.Replace(value, string.Empty),
                string.Empty),
            string.Empty);

        stripped = CollapseWhitespaceRegex.Replace(stripped, " ").Trim().Trim('-').Trim();
        return string.IsNullOrWhiteSpace(stripped) ? value : stripped;
    }

    /// <summary>The name as it should be shown, honouring <see cref="HideTrackMetadata"/>.</summary>
    public static string PresentName(string optionName)
        => HideTrackMetadata ? StripTrackMetadata(optionName) : optionName;

    public static string EntryKey(string optionGroup, string optionName)
        => $"{optionGroup}\u001F{optionName}";

    public static bool IsEntryIdentity(PlaylistEntry entry, string optionGroup, string optionName)
        => string.Equals(entry.OptionGroup, optionGroup, StringComparison.OrdinalIgnoreCase)
            && string.Equals(entry.OptionName, optionName, StringComparison.OrdinalIgnoreCase);

    public static string FormatDuration(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.TotalHours >= 1
            ? time.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : time.ToString(@"m\:ss", CultureInfo.InvariantCulture);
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
