namespace xivAMP;

internal sealed record LibraryTrack(PlaylistEntry Entry, int SetIndex);

internal sealed class TrackLibrary
{
    private readonly List<LibraryTrack> catalog = [];
    private readonly List<LibraryTrack> set = [];

    public TrackLibrary(IReadOnlyList<PlaylistEntry> playlist, IEnumerable<(string Group, string Option)> options)
    {
        var existing = new Dictionary<string, LibraryTrack>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < playlist.Count; i++)
        {
            var entry = playlist[i];
            if (IsOffOption(entry.OptionName))
                continue;

            var track = new LibraryTrack(entry, i);
            this.set.Add(track);
            existing.TryAdd(PlaylistFormat.EntryKey(entry.OptionGroup, entry.OptionName), track);
        }

        foreach (var (group, option) in options)
        {
            if (IsOffOption(option))
                continue;

            if (!existing.TryGetValue(PlaylistFormat.EntryKey(group, option), out var track))
            {
                var entry = new PlaylistEntry { OptionGroup = group, OptionName = option };
                if (PlaylistFormat.TryParseEmbeddedDuration(option, out var seconds))
                    entry.DurationSeconds = seconds;
                track = new LibraryTrack(entry, -1);
            }
            this.catalog.Add(track);
        }
    }

    private static bool IsOffOption(string name)
        => name.AsSpan().Trim().Equals("Off", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<LibraryTrack> Search(string query, bool setOnly)
    {
        var source = setOnly ? this.set : this.catalog;
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (terms.Length == 0)
            return source;

        return source.Where(track => terms.All(term =>
            track.Entry.Label.Contains(term, StringComparison.OrdinalIgnoreCase)
            || track.Entry.OptionName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || track.Entry.OptionGroup.Contains(term, StringComparison.OrdinalIgnoreCase)
            || (track.SetIndex >= 0 && (track.SetIndex + 1).ToString() == term))).ToList();
    }
}
