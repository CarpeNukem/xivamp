using System.Text.Json;
using xivAMP.Services;
using Xunit;

namespace xivAMP.Tests;

public sealed class PlaylistWorkspaceTests
{
    [Fact]
    public void LibraryHidesOffInBothScopesAndKeepsSetRowIndexes()
    {
        var off = new PlaylistEntry { OptionGroup = "House", OptionName = "Off" };
        var track = new PlaylistEntry { OptionGroup = "House", OptionName = "Off the Grid" };
        var library = new TrackLibrary([off, track], [("House", "Off"), ("House", "Off the Grid"), ("Rock", " OFF "), ("Rock", "Intro")]);

        Assert.Equal(new[] { "Off the Grid", "Intro" }, library.Search("", false).Select(result => result.Entry.OptionName));
        var visible = Assert.Single(library.Search("off", true));
        Assert.Same(track, visible.Entry);
        Assert.Equal(1, visible.SetIndex);
    }

    [Fact]
    public void SearchFindsAcrossGroupsAndResolvesThePreparedVersion()
    {
        var saved = new PlaylistEntry { OptionGroup = "Rock", OptionName = "Signal", DisplayName = "Opening mix" };
        var library = new TrackLibrary([saved], [("House", "Signal (4:15)"), ("Rock", "SIGNAL")]);

        var request = Assert.Single(library.Search("signal HOUSE", false));
        Assert.Equal(-1, request.SetIndex);
        Assert.Equal(255, request.Entry.DurationSeconds);
        Assert.Empty(library.Search("house", true));
        Assert.Same(saved, Assert.Single(library.Search("opening rock", false)).Entry);
        Assert.Equal(0, Assert.Single(library.Search("1", true)).SetIndex);
    }

    [Fact]
    public void ReorderingRequestsAndPlayingAnOutsideTrackPreservesTheSet()
    {
        var first = new PlaylistEntry { OptionGroup = "Set", OptionName = "Intro" };
        var second = new PlaylistEntry { OptionGroup = "Set", OptionName = "Main" };
        List<PlaylistEntry> set = [first, second];
        var library = new TrackLibrary(set, [("Requests", "A"), ("Requests", "B"), ("Requests", "C")]);
        var tracks = library.Search("", false).Select(track => track.Entry).ToArray();
        var queue = new UpNextQueue();
        queue.Enqueue(tracks, false);
        queue.Move(tracks[2], tracks[1], after: false);
        Assert.Equal(new[] { tracks[0], tracks[2], tracks[1] }, queue.Pending);
        queue.Move(tracks[0], tracks[1], after: true);
        Assert.Equal(new[] { tracks[2], tracks[1], tracks[0] }, queue.Pending);

        queue.RequestStarted(tracks[2], first);
        queue.Move(tracks[2], tracks[0], after: true); // The dragged request started before the drop.
        Assert.Equal(new[] { tracks[1], tracks[0] }, queue.Pending);
        queue.RequestStarted(tracks[1], tracks[2]);
        queue.RequestStarted(tracks[0], tracks[1]);
        var newTraversal = false;
        Assert.Equal(1, queue.FindSequential(set, -1, 1, false, _ => true, ref newTraversal, out _));
        Assert.Equal(new[] { first, second }, set);
    }

    [Fact]
    public void RequeueAfterRefreshingLibraryUsesGroupAndOptionIdentity()
    {
        var a = new PlaylistEntry { OptionGroup = "One", OptionName = "Track" };
        var b = new PlaylistEntry { OptionGroup = "Two", OptionName = "Track" };
        var fresh = new PlaylistEntry { OptionGroup = "ONE", OptionName = "track" };
        var queue = new UpNextQueue();
        queue.Enqueue([a, b], false);
        queue.Enqueue([fresh], false);
        Assert.Equal(new[] { b, fresh }, queue.Pending);
        queue.RequestStarted(a, null);
        Assert.Same(b, Assert.Single(queue.Pending));
    }

    [Fact]
    public void HistoryRestoresSetlistOrderAndPerModLastPlayAcrossMidnight()
    {
        var started = new DateTime(2026, 12, 9, 23, 58, 0, DateTimeKind.Utc);
        var track = new PlaylistEntry { OptionGroup = "Main", OptionName = "Song", DisplayName = "First mix" };
        var history = new PlayHistory([]);
        history.Record("DJ", track, started);
        track.DisplayName = "Encore";
        history.Record("DJ", track, started.AddMinutes(6));
        var restored = new PlayHistory(JsonSerializer.Deserialize<List<PlayedTrack>>(JsonSerializer.Serialize(history.Entries))!);
        Assert.Equal($"First mix{Environment.NewLine}Encore", restored.Setlist());
        Assert.Equal(started.AddMinutes(6), restored.LastPlayed("dj", track));
        Assert.Null(restored.LastPlayed("Different mod", track));
        restored.Clear();
        Assert.Empty(restored.Entries);
        Assert.Null(restored.LastPlayed("dj", track));
    }
}
