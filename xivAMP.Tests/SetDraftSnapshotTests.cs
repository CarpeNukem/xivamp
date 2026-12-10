using Xunit;

namespace xivAMP.Tests;

public sealed class SetDraftSnapshotTests
{
    [Fact]
    public void UndoRestoresTrackOrderSectionSettingsAndPlayPosition()
    {
        var first = new PlaylistEntry { OptionName = "Intro" };
        var second = new PlaylistEntry { OptionName = "Main" };
        var section = new SetFolder { Name = "Warmup", Start = 0, Count = 2 };
        var draft = new PlaylistPreset { Entries = [first, second], Folders = [section], CurrentIndex = 1 };
        var before = new SetDraftSnapshot(draft, "Friday");

        var layout = new SetLayout(draft.Entries, draft.Folders);
        layout.Remove(entry => entry == first);
        draft.CurrentIndex = 0;
        section.Name = "Backup";
        section.QueueOnly = true;
        Assert.False(before.Matches(draft, "Saturday"));

        before.Restore(draft);

        Assert.Equal("Friday", before.Name);
        Assert.Equal(new[] { first, second }, draft.Entries);
        Assert.Equal(1, draft.CurrentIndex);
        var restored = Assert.Single(draft.Folders);
        Assert.Equal("Warmup", restored.Name);
        Assert.False(restored.QueueOnly);
        Assert.Equal(2, restored.Count);
        Assert.True(before.Matches(draft, before.Name));
        Assert.False(before.Matches(draft, "Saturday"));

        restored.Name = "Renamed";
        Assert.False(before.Matches(draft, before.Name));
        before.Restore(draft);
        Assert.Equal("Warmup", Assert.Single(draft.Folders).Name);
    }
}
