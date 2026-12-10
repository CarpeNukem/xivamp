namespace xivAMP;

public sealed record PlayedTrack(string Mod, string Group, string Option, string Title, DateTime StartedUtc);

internal sealed class PlayHistory
{
    private readonly List<PlayedTrack> entries;
    private readonly Dictionary<string, DateTime> lastPlayed = new(StringComparer.OrdinalIgnoreCase);

    public PlayHistory(List<PlayedTrack> entries)
    {
        this.entries = entries;
        foreach (var track in entries)
            this.lastPlayed[Key(track.Mod, track.Group, track.Option)] = track.StartedUtc;
    }

    public IReadOnlyList<PlayedTrack> Entries => this.entries;

    public void Record(string mod, PlaylistEntry entry, DateTime startedUtc)
    {
        this.entries.Add(new PlayedTrack(mod, entry.OptionGroup, entry.OptionName, entry.Label, startedUtc));
        this.lastPlayed[Key(mod, entry.OptionGroup, entry.OptionName)] = startedUtc;
    }

    public DateTime? LastPlayed(string mod, PlaylistEntry entry)
        => this.lastPlayed.TryGetValue(Key(mod, entry.OptionGroup, entry.OptionName), out var started) ? started : null;

    public string Setlist() => string.Join(Environment.NewLine, this.entries.Select(track => track.Title));

    public void Clear()
    {
        this.entries.Clear();
        this.lastPlayed.Clear();
    }

    private static string Key(string mod, string group, string option) => mod + "\u001f" + PlaylistFormat.EntryKey(group, option);
}
