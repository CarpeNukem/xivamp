using xivAMP.Services;
using Xunit;

namespace xivAMP.Tests;

public sealed class UpNextQueueTests
{
    private static PlaylistEntry Track() => new() { OptionGroup = "Music", OptionName = Guid.NewGuid().ToString() };

    [Fact]
    public void QueueVisualsAreScopedAndActiveRequestKeepsItsSnapshot()
    {
        var queue = new UpNextQueue();
        var template = new VisualSet { ModDirectory = "DJ VFX", OptionSelections = new() { ["Backdrop"] = "Blue" } };
        queue.SetVisualSet(template);
        template.OptionSelections["Backdrop"] = "Red";
        Assert.Null(queue.VisualSetFor("Other Mod"));

        var request = Track();
        queue.Enqueue([request], false);
        queue.RequestStarted(request, null, queue.VisualSetFor("dj vfx"));
        queue.SetVisualSet(null);

        Assert.Null(queue.VisualSetFor("DJ VFX"));
        Assert.Equal("Blue", queue.ActiveRequestVisualSet!.OptionSelections["Backdrop"]);
        queue.ResumeSet();
        Assert.Null(queue.ActiveRequestVisualSet);
    }

    [Fact]
    public void CancellingARequestResumesTheSetAndSkipsTheFulfilledRequest()
    {
        var a = Track();
        var b = Track();
        var c = Track();
        var d = Track();
        List<PlaylistEntry> set = [a, b, c, d];
        var queue = new UpNextQueue();
        queue.Enqueue([b, c], playNext: false);
        queue.Remove(b);
        Assert.Equal(c, Assert.Single(queue.Pending));

        queue.RequestStarted(c, previous: a);
        var newTraversal = false;
        Assert.Equal(1, queue.FindSequential(set, 2, 1, false, _ => true, ref newTraversal, out _));
        queue.ResumeSet();
        Assert.Equal(3, queue.FindSequential(set, 1, 1, false, _ => true, ref newTraversal, out _));
        Assert.Empty(queue.Pending);
        Assert.Equal(new[] { a, b, c, d }, set);
    }

    [Fact]
    public void PromotingMultipleRequestsKeepsPickOrderAndSingleCopies()
    {
        var a = Track();
        var b = Track();
        var c = Track();
        var queue = new UpNextQueue();
        queue.Enqueue([a, b, c], playNext: false);
        queue.Enqueue([c, b], playNext: true);
        Assert.Equal(new[] { c, b, a }, queue.Pending);
        queue.Enqueue([c], playNext: false);
        Assert.Equal(new[] { b, a, c }, queue.Pending);
    }

    [Fact]
    public void RemovingAnchorDuringBackToBackRequestsResumesAtItsSuccessor()
    {
        List<PlaylistEntry> set = [Track(), Track(), Track(), Track(), Track()];
        var queue = new UpNextQueue();
        queue.Enqueue([set[4], set[3], set[0]], playNext: false);
        queue.RequestStarted(set[4], previous: set[1]);
        queue.RequestStarted(set[3], previous: set[4]);
        var removed = set.Take(2).ToHashSet();
        var successor = set[2];
        queue.BeforeRemoving(set, removed.Contains);
        set.RemoveAll(removed.Contains);

        var newTraversal = false;
        var next = queue.FindSequential(set, 1, 1, false, _ => true, ref newTraversal, out _);
        Assert.Equal(set.IndexOf(successor), next);
        Assert.Empty(queue.Pending);
    }

    [Fact]
    public void ResumePreviewSkipsPendingRequestsAndMatchesPlaybackAfterTheyRun()
    {
        var opening = Track();
        var next = Track();
        var backup = Track();
        var unavailable = Track();
        var closer = Track();
        List<PlaylistEntry> set = [opening, next, backup, unavailable, closer];
        HashSet<PlaylistEntry> queueOnly = [backup];
        var requested = new PlaylistEntry { OptionGroup = "music", OptionName = next.OptionName };
        var outside = Track();
        var queue = new UpNextQueue();
        queue.Enqueue([requested, outside], playNext: false);
        bool Available(PlaylistEntry entry) => entry != unavailable;

        Assert.Equal(4, queue.PreviewSequentialResume(set, 0, false, Available, queueOnly));
        Assert.Null(queue.ActiveRequest);
        Assert.Equal(new[] { requested, outside }, queue.Pending);

        queue.RequestStarted(next, opening);
        Assert.Equal(4, queue.PreviewSequentialResume(set, 1, false, Available, queueOnly));
        queue.RequestStarted(outside, next);
        var newTraversal = false;
        Assert.Equal(4, queue.FindSequential(set, -1, 1, false, Available, ref newTraversal, out _, queueOnly));

        Assert.Null(queue.PreviewSequentialResume([opening, next], 1, false, Available, queueOnly));
        Assert.Equal(0, queue.PreviewSequentialResume([opening, next], 1, true, Available, queueOnly));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, null)]
    public void AllRemainingRequestsPlayedHonorsRepeat(bool repeat, int? expected)
    {
        List<PlaylistEntry> set = [Track(), Track(), Track()];
        var queue = new UpNextQueue();
        queue.RequestStarted(set[2], previous: set[0]);
        var newTraversal = false;
        var next = queue.FindSequential(set, 2, 1, repeat, entry => entry != set[1], ref newTraversal, out var missing);
        Assert.Equal(expected, next);
        Assert.Equal(1, missing);
        Assert.Equal(repeat, newTraversal);
    }
}
