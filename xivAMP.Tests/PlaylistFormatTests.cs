using Xunit;

namespace xivAMP.Tests;

public sealed class PlaylistFormatTests
{
    [Theory]
    [InlineData("Track title (00:09:42)", 582)]
    [InlineData("Track title 4:07", 247)]
    [InlineData("Mix 2026 [1:02:03]", 3723)]
    public void TryParseEmbeddedDurationReadsTrackNames(string value, double expectedSeconds)
    {
        var parsed = PlaylistFormat.TryParseEmbeddedDuration(value, out var seconds);

        Assert.True(parsed);
        Assert.Equal(expectedSeconds, seconds);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Track without duration")]
    [InlineData("Track 145 BPM")]
    [InlineData("Track 4:99")]
    public void TryParseEmbeddedDurationRejectsMissingOrInvalidValues(string value)
    {
        Assert.False(PlaylistFormat.TryParseEmbeddedDuration(value, out _));
    }
}
