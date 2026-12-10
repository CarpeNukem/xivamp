namespace xivAMP;

/// <summary>A contiguous section of the flat playback list. Empty sections share a boundary in list order.</summary>
public sealed record SetFolder
{
    public string Name { get; set; } = "";
    public int Start { get; set; }
    public int Count { get; set; }
    public bool QueueOnly { get; set; }
}

internal readonly record struct SetRow(PlaylistEntry? Track, SetFolder? Folder, int TrackIndex)
{
    public bool Header => Track is null;
}

/// <summary>Edits a single ordered sequence of folder headers and tracks, then writes its flat playback order.</summary>
internal sealed class SetLayout
{
    private readonly List<PlaylistEntry> entries;
    private readonly List<SetFolder> folders;
    private readonly List<SetRow> rows = [];

    public SetLayout(List<PlaylistEntry> entries, List<SetFolder> folders)
    {
        this.entries = entries;
        this.folders = folders;
        var index = 0;
        foreach (var folder in folders)
        {
            var start = Math.Clamp(folder.Start, index, entries.Count);
            while (index < start)
                this.rows.Add(new SetRow(entries[index], null, index++));
            this.rows.Add(new SetRow(null, folder, index));
            var end = start + Math.Clamp(folder.Count, 0, entries.Count - start);
            while (index < end)
                this.rows.Add(new SetRow(entries[index], folder, index++));
        }
        while (index < entries.Count)
            this.rows.Add(new SetRow(entries[index], null, index++));
    }

    public List<SetRow> Visible(HashSet<SetFolder> collapsed)
        => this.rows.Where(row => row.Header || row.Folder is null || !collapsed.Contains(row.Folder)).ToList();

    public string Summary(SetFolder folder)
    {
        var seconds = 0d;
        var unknown = false;
        for (var i = folder.Start; i < folder.Start + folder.Count; i++)
        {
            var entry = this.entries[i];
            if (entry.DurationSeconds > 0) seconds += entry.DurationSeconds;
            else if (PlaylistFormat.TryParseDuration(entry.Duration, out var parsed)) seconds += parsed;
            else unknown = true;
        }
        var count = folder.Count == 1 ? "1 track" : $"{folder.Count} tracks";
        return $"{(folder.QueueOnly ? "Queue only | " : "")}{count} | {PlaylistFormat.FormatDuration(seconds)}{(unknown ? "+" : "")}";
    }

    private int Header(SetFolder folder) => this.rows.FindIndex(row => row.Header && ReferenceEquals(row.Folder, folder));
    private int End(SetFolder folder) => this.rows.FindLastIndex(row => ReferenceEquals(row.Folder, folder)) + 1;

    public SetFolder Create(string name, IReadOnlyCollection<PlaylistEntry> selection)
    {
        var folder = new SetFolder { Name = name };
        var first = this.rows.FindIndex(row => row.Track is not null && selection.Contains(row.Track));
        var index = first < 0 ? this.rows.Count : this.rows[first].Folder is { } parent ? Header(parent) : first;
        this.rows.Insert(index, new SetRow(null, folder, -1));
        this.Place(selection, folder);
        return folder;
    }

    // A header accepts tracks at its end. A track accepts a drop just before or after it.
    // With no destination, the tracks become loose at the end of the set.
    public void Place(IEnumerable<PlaylistEntry> tracks, SetFolder? folder, PlaylistEntry? target = null, bool after = false, bool prependLoose = false)
    {
        var ordered = tracks.Distinct().ToList();
        if (target is not null && ordered.Contains(target))
            return;
        var moving = ordered.ToHashSet();
        this.rows.RemoveAll(row => row.Track is not null && moving.Contains(row.Track));
        var index = target is not null ? this.rows.FindIndex(row => row.Track == target) + (after ? 1 : 0)
            : folder is null ? (prependLoose ? 0 : this.rows.Count) : this.End(folder);
        this.rows.InsertRange(index, ordered.Select(track => new SetRow(track, folder, -1)));
        this.Commit();
    }

    public void PlaceBeforeFolder(IReadOnlyCollection<PlaylistEntry> tracks, SetFolder folder)
    {
        var moving = tracks.ToHashSet();
        this.rows.RemoveAll(row => row.Track is not null && moving.Contains(row.Track));
        this.rows.InsertRange(Header(folder), tracks.Select(track => new SetRow(track, null, -1)));
        this.Commit();
    }

    public static void NormalizeFolders(List<SetFolder> folders, int trackCount)
    {
        folders.RemoveAll(folder => folder is null);
        var index = 0;
        foreach (var folder in folders)
        {
            folder.Start = Math.Clamp(folder.Start, index, trackCount);
            folder.Count = Math.Clamp(folder.Count, 0, trackCount - folder.Start);
            if (string.IsNullOrWhiteSpace(folder.Name))
                folder.Name = "Folder";
            index = folder.Start + folder.Count;
        }
    }

    public void MoveFolder(SetFolder folder, SetRow? target, bool after)
    {
        if (target is { } same && ReferenceEquals(same.Folder, folder))
            return;
        var block = this.rows.Where(row => ReferenceEquals(row.Folder, folder)).ToList();
        this.rows.RemoveAll(row => ReferenceEquals(row.Folder, folder));
        var index = this.rows.Count;
        if (target is { } row)
            index = row.Folder is { } other ? (after ? End(other) : Header(other))
                : this.rows.FindIndex(item => item.Track == row.Track) + (after ? 1 : 0);
        this.rows.InsertRange(index, block);
        this.Commit();
    }

    public void ApplySortOrder(IReadOnlyList<PlaylistEntry> sorted)
    {
        var ranks = sorted.Select((track, i) => (track, i)).ToDictionary(pair => pair.track, pair => pair.i);
        for (var start = 0; start < this.rows.Count;)
        {
            if (this.rows[start].Header)
            {
                start++;
                continue;
            }
            var end = start + 1;
            while (end < this.rows.Count && !this.rows[end].Header && ReferenceEquals(this.rows[end].Folder, this.rows[start].Folder))
                end++;
            this.rows.Sort(start, end - start, Comparer<SetRow>.Create((a, b) => ranks[a.Track!].CompareTo(ranks[b.Track!])));
            start = end;
        }
        this.Commit();
    }

    public void Ungroup(SetFolder folder)
    {
        this.rows.RemoveAt(Header(folder));
        for (var i = 0; i < this.rows.Count; i++)
            if (ReferenceEquals(this.rows[i].Folder, folder))
                this.rows[i] = this.rows[i] with { Folder = null };
        this.Commit();
    }

    public void Remove(Predicate<PlaylistEntry> remove)
    {
        this.rows.RemoveAll(row => row.Track is { } track && remove(track));
        this.Commit();
    }

    private void Commit()
    {
        this.entries.Clear();
        this.folders.Clear();
        for (var i = 0; i < this.rows.Count; i++)
        {
            var row = this.rows[i] with { TrackIndex = this.entries.Count };
            this.rows[i] = row;
            if (row.Header)
            {
                var folder = row.Folder!;
                folder.Start = this.entries.Count;
                folder.Count = 0;
                this.folders.Add(folder);
            }
            else
            {
                this.entries.Add(row.Track!);
                if (row.Folder is { } memberOf)
                    memberOf.Count++;
            }
        }
    }
}
