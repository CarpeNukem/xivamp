namespace xivAMP.Services;

/// <summary>Requests last for one DJ session. References follow tracks through playlist edits.</summary>
internal sealed class UpNextQueue
{
    private readonly List<PlaylistEntry> pending = [];
    private readonly HashSet<PlaylistEntry> playedEarly = [];
    private PlaylistEntry? resumeAfter;

    public IReadOnlyList<PlaylistEntry> Pending => this.pending;
    public PlaylistEntry? ActiveRequest { get; private set; }
    private VisualSet? visualSet;
    public VisualSet? ActiveRequestVisualSet { get; private set; }

    public VisualSet? VisualSetFor(string modDirectory)
        => this.visualSet is { } set && StorageScope.SameMod(set.ModDirectory, modDirectory) ? set : null;

    public void SetVisualSet(VisualSet? draft)
        => this.visualSet = draft is null ? null : VisualSetStorage.CloneSet(draft);

    public void Enqueue(IEnumerable<PlaylistEntry> entries, bool playNext)
    {
        var ordered = entries.DistinctBy(Key, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var entry in ordered)
            this.Remove(entry);

        if (playNext)
            this.pending.InsertRange(0, ordered);
        else
            this.pending.AddRange(ordered);
    }

    private static string Key(PlaylistEntry entry) => PlaylistFormat.EntryKey(entry.OptionGroup, entry.OptionName);

    public void Remove(PlaylistEntry entry) => this.pending.RemoveAll(item =>
        ReferenceEquals(item, entry) || PlaylistFormat.IsEntryIdentity(item, entry.OptionGroup, entry.OptionName));

    public void Move(PlaylistEntry source, PlaylistEntry target, bool after)
    {
        if (source == target || !this.pending.Contains(target) || !this.pending.Remove(source))
            return;

        this.pending.Insert(this.pending.IndexOf(target) + (after ? 1 : 0), source);
    }

    public void RequestStarted(PlaylistEntry entry, PlaylistEntry? previous, VisualSet? visuals = null)
    {
        if (this.ActiveRequest is null)
            this.resumeAfter = previous;
        this.ActiveRequest = entry;
        this.ActiveRequestVisualSet = visuals;
        this.Remove(entry);
        this.playedEarly.Add(entry);
    }

    public int? PreviewSequentialResume(List<PlaylistEntry> playlist, int current, bool repeat,
        Predicate<PlaylistEntry> available, IReadOnlySet<PlaylistEntry> requestsOnly)
    {
        var upcoming = new HashSet<PlaylistEntry>();
        foreach (var request in this.pending)
        {
            if (available(request) && playlist.Find(entry =>
                PlaylistFormat.IsEntryIdentity(entry, request.OptionGroup, request.OptionName)) is { } setEntry)
                upcoming.Add(setEntry);
        }

        var newTraversal = false;
        return this.FindSequential(playlist, current, 1, repeat, available, ref newTraversal, out _, requestsOnly, upcoming);
    }

    public int? FindSequential(List<PlaylistEntry> playlist, int current, int delta, bool repeat,
        Predicate<PlaylistEntry> available, ref bool newTraversal, out int missing,
        IReadOnlySet<PlaylistEntry>? requestsOnly = null, IReadOnlySet<PlaylistEntry>? upcoming = null)
    {
        if (!newTraversal && this.ActiveRequest is not null)
            current = this.resumeAfter is null ? -1 : playlist.IndexOf(this.resumeAfter);

        var step = delta < 0 ? -1 : 1;
        var index = current < 0 ? 0 : current + step;
        missing = 0;
        // First finish the interrupted set. Repeat starts a fresh pass in which requests
        // played early are eligible again, including when every remaining row was a request.
        for (var pass = 0; pass < (repeat ? 2 : 1); pass++)
        {
            for (; index >= 0 && index < playlist.Count; index += step)
            {
                var entry = playlist[index];
                if (requestsOnly?.Contains(entry) == true)
                    continue;
                if (!available(entry))
                    missing++;
                else if (newTraversal || (!this.playedEarly.Contains(entry) && upcoming?.Contains(entry) != true))
                    return index;
            }

            if (repeat)
            {
                index = step < 0 ? playlist.Count - 1 : 0;
                newTraversal = true;
            }
        }

        return null;
    }

    public void ResumeSet()
    {
        this.ActiveRequest = null;
        this.ActiveRequestVisualSet = null;
        this.resumeAfter = null;
    }

    public void ResetTraversal()
    {
        this.ResumeSet();
        this.playedEarly.Clear();
    }

    public void BeforeRemoving(List<PlaylistEntry> playlist, Predicate<PlaylistEntry> removing)
    {
        this.pending.RemoveAll(removing);
        this.playedEarly.RemoveWhere(removing);
        if (this.resumeAfter is { } anchor && removing(anchor))
            this.resumeAfter = playlist.TakeWhile(entry => entry != anchor).LastOrDefault(entry => !removing(entry));
    }

    public void Clear()
    {
        this.pending.Clear();
        this.ResetTraversal();
    }
}
