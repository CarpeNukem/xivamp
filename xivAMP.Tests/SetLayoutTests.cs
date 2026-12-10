using System.Text.Json;
using xivAMP.Services;
using Xunit;

namespace xivAMP.Tests;

public sealed class SetLayoutTests
{
    [Fact]
    public void MovingFoldersPreservesMembershipAcrossSaveAndCollapse()
    {
        PlaylistEntry intro = new(), a = new(), interlude = new(), b = new(), end = new();
        List<PlaylistEntry> tracks = [intro, a, interlude, b, end];
        List<SetFolder> folders = [];
        var layout = new SetLayout(tracks, folders);
        var main = layout.Create("Main", [a, b]);
        var backup = layout.Create("Backup", []);
        layout.Place([end], backup);
        var last = layout.Visible([]).Single(row => row.Folder == backup && row.Header);
        layout.MoveFolder(main, last, after: true);
        Assert.Equal(new[] { intro, interlude, end, a, b }, tracks);
        Assert.Equal((2, 1), (backup.Start, backup.Count));
        Assert.Equal((3, 2), (main.Start, main.Count));
        layout.PlaceBeforeFolder([a], main);
        layout.Remove(entry => entry == end);
        Assert.Equal((2, 0), (backup.Start, backup.Count));
        var saved = JsonSerializer.Deserialize<List<SetFolder>>(JsonSerializer.Serialize(folders))!;
        var restored = new SetLayout(tracks, saved);
        var rows = restored.Visible(new HashSet<SetFolder>(saved, ReferenceEqualityComparer.Instance));
        Assert.Equal(new[] { intro, interlude, a }, rows.Where(row => !row.Header).Select(row => row.Track));
        Assert.Equal(new[] { intro, interlude, a, b }, tracks);
        restored.Ungroup(saved[1]);
        Assert.Single(saved);
        Assert.Null(restored.Visible([]).Last().Folder);
    }

    [Fact]
    public void QueueOnlyTracksCanInterruptAndResumeNormalRotation()
    {
        PlaylistEntry opener = new() { OptionName = "Opener" }, request = new() { OptionName = "Backup" }, closer = new() { OptionName = "Closer" };
        List<PlaylistEntry> tracks = [opener, request, closer];
        var queue = new UpNextQueue();
        HashSet<PlaylistEntry> excluded = [request];
        var fresh = false;
        Assert.Equal(2, queue.FindSequential(tracks, 0, 1, false, _ => true, ref fresh, out var missing, excluded));
        Assert.Equal(0, missing);
        queue.Enqueue([request], true);
        queue.RequestStarted(Assert.Single(queue.Pending), opener);
        Assert.Equal(2, queue.FindSequential(tracks, 1, 1, false, _ => true, ref fresh, out _, excluded));
        queue.ResumeSet();
        Assert.Equal(0, queue.FindSequential(tracks, 2, 1, true, _ => true, ref fresh, out _, excluded));
        Assert.Equal(0, queue.FindSequential(tracks, 2, -1, false, _ => true, ref fresh, out _, excluded));
    }

    [Fact]
    public void HeadersReportKnownDurationAndSortPreservesMembership()
    {
        PlaylistEntry a = new() { DurationSeconds = 61 }, b = new() { Duration = "1:03" }, c = new(), loose = new();
        List<PlaylistEntry> tracks = [loose, a, b, c];
        var layout = new SetLayout(tracks, []);
        var folder = layout.Create("Backup", [a, b, c]);
        folder.QueueOnly = true;
        layout.ApplySortOrder([c, b, a, loose]);
        Assert.Equal(new[] { loose, c, b, a }, tracks);
        Assert.Equal("Queue only | 3 tracks | 2:04+", layout.Summary(folder));
    }
}
