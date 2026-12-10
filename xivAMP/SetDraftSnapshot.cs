namespace xivAMP;

internal sealed class SetDraftSnapshot(PlaylistPreset draft, string name)
{
    public string Name { get; } = name;
    private readonly int currentIndex = draft.CurrentIndex;
    // The editor moves and removes tracks by reference. Section edits also mutate the section itself.
    private readonly PlaylistEntry[] entries = draft.Entries.ToArray();
    private readonly SetFolder[] sections = draft.Folders.Select(section => section with { }).ToArray();

    public bool Matches(PlaylistPreset draft, string name)
        => this.Name == name && this.currentIndex == draft.CurrentIndex
            && this.entries.SequenceEqual(draft.Entries) && this.sections.SequenceEqual(draft.Folders);

    public void Restore(PlaylistPreset draft)
    {
        draft.CurrentIndex = this.currentIndex;
        draft.Entries = [.. this.entries];
        draft.Folders = this.sections.Select(section => section with { }).ToList();
    }
}
