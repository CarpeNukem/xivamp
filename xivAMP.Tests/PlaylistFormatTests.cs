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

    [Theory]
    [InlineData("Artist - Title (114 BPM) [D] (00:03:31)", 114)]
    [InlineData("Artist - Title (99 BPM) [Am] (00:03:19)", 99)]
    [InlineData("Track 146bpm", 146)]
    [InlineData("Track 128 bpm mix", 128)]
    public void TryParseEmbeddedBpmReadsTrackNames(string value, int expectedBpm)
    {
        var parsed = PlaylistFormat.TryParseEmbeddedBpm(value, out var bpm);

        Assert.True(parsed);
        Assert.Equal(expectedBpm, bpm);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Track without tempo")]
    [InlineData("Track (00:03:31)")]
    public void TryParseEmbeddedBpmRejectsNamesWithoutTempo(string value)
    {
        Assert.False(PlaylistFormat.TryParseEmbeddedBpm(value, out _));
    }

    [Theory]
    [InlineData("Track (7 BPM)")]
    [InlineData("Track (999 BPM)")]
    [InlineData("Track (301 BPM)")]
    public void TryParseEmbeddedBpmRejectsImplausibleTempos(string value)
    {
        Assert.False(PlaylistFormat.TryParseEmbeddedBpm(value, out _));
    }

    [Fact]
    public void TryParseEmbeddedBpmIgnoresDigitsRunningIntoTheNumber()
    {
        // "2049" must not read as a 49 BPM track.
        Assert.False(PlaylistFormat.TryParseEmbeddedBpm("Blade Runner 2049 BPM edit", out _));
    }

    [Theory]
    [InlineData(
        "Maarten de Jong - Zillion (142 BPM) [A] (00:05:09)",
        "Maarten de Jong - Zillion")]
    [InlineData(
        "LSR, CITY, Gareth Emery, Robert Miles - Fable - Radio (146 BPM) [Dm] (00:02:35)",
        "LSR, CITY, Gareth Emery, Robert Miles - Fable - Radio")]
    [InlineData(
        "Paul van Dyk, Aly & Fila - Is This Only a Dream_ (A Dreamstate Anthem) (142 BPM) [A#m] (00:04:03)",
        "Paul van Dyk, Aly & Fila - Is This Only a Dream_ (A Dreamstate Anthem)")]
    public void StripTrackMetadataRemovesEditorTags(string value, string expected)
    {
        Assert.Equal(expected, PlaylistFormat.StripTrackMetadata(value));
    }

    [Theory]
    [InlineData("Ferry Tayle - Lost In Dreams (UnKonscious 2024 Anthem)")]
    [InlineData("CIRCA96 - Electronic Malfunction - Extended Mix")]
    [InlineData("Some Track (Power Glove Remix)")]
    public void StripTrackMetadataKeepsTitleParentheses(string value)
    {
        Assert.Equal(value, PlaylistFormat.StripTrackMetadata(value));
    }

    [Fact]
    public void StripTrackMetadataKeepsTheNameWhenNothingWouldRemain()
    {
        // A track whose entire name is a tag must not become blank.
        Assert.Equal("(140 BPM)", PlaylistFormat.StripTrackMetadata("(140 BPM)"));
    }

    [Fact]
    public void PresentNameOnlyStripsWhenThePreferenceIsOn()
    {
        const string raw = "Nikolauss - Dreamfire (140 BPM) [E] (00:04:26)";
        var original = PlaylistFormat.HideTrackMetadata;
        try
        {
            PlaylistFormat.HideTrackMetadata = false;
            Assert.Equal(raw, PlaylistFormat.PresentName(raw));

            PlaylistFormat.HideTrackMetadata = true;
            Assert.Equal("Nikolauss - Dreamfire", PlaylistFormat.PresentName(raw));
        }
        finally
        {
            PlaylistFormat.HideTrackMetadata = original;
        }
    }

    [Fact]
    public void HidingMetadataDoesNotAffectSortingOrParsing()
    {
        var entry = new PlaylistEntry
        {
            OptionGroup = "Synthwave",
            OptionName = "Nikolauss - Dreamfire (140 BPM) [E] (00:04:26)",
        };

        var original = PlaylistFormat.HideTrackMetadata;
        try
        {
            PlaylistFormat.HideTrackMetadata = true;

            Assert.Equal("Nikolauss - Dreamfire", entry.Label);

            // The stored name is untouched, so tempo and length still parse.
            Assert.True(PlaylistFormat.TryParseEmbeddedBpm(entry.OptionName, out var bpm));
            Assert.Equal(140, bpm);
            Assert.True(PlaylistFormat.TryParseEmbeddedDuration(entry.OptionName, out var seconds));
            Assert.Equal(266, seconds);
        }
        finally
        {
            PlaylistFormat.HideTrackMetadata = original;
        }
    }

    [Fact]
    public void LabelIsNotSerializedByEitherSerializer()
    {
        // Label is derived from the other fields plus a display preference. Persisting it
        // would bake a UI setting into saved playlists and shared presets, so both the
        // preset serializer (System.Text.Json) and the config serializer (Newtonsoft) must
        // leave it out.
        var entry = new PlaylistEntry
        {
            OptionGroup = "Synthwave",
            OptionName = "Nikolauss - Dreamfire (140 BPM) [E] (00:04:26)",
        };

        var original = PlaylistFormat.HideTrackMetadata;
        try
        {
            PlaylistFormat.HideTrackMetadata = true;

            var systemTextJson = System.Text.Json.JsonSerializer.Serialize(entry);
            var newtonsoft = Newtonsoft.Json.JsonConvert.SerializeObject(entry);

            Assert.DoesNotContain("Label", systemTextJson);
            Assert.DoesNotContain("Label", newtonsoft);

            // The identity Penumbra matches on must still be written, in full.
            Assert.Contains("Nikolauss - Dreamfire (140 BPM) [E] (00:04:26)", systemTextJson);
            Assert.Contains("Nikolauss - Dreamfire (140 BPM) [E] (00:04:26)", newtonsoft);
        }
        finally
        {
            PlaylistFormat.HideTrackMetadata = original;
        }
    }

    [Fact]
    public void ExistingFilesWithALabelStillLoad()
    {
        // Files written before Label was ignored still carry it; loading must discard it
        // rather than fail, and must not treat it as a rename.
        const string legacy = """
            {
              "OptionGroup": "Synthwave",
              "OptionName": "Nikolauss - Dreamfire (140 BPM) [E] (00:04:26)",
              "DisplayName": "",
              "Label": "some stale value"
            }
            """;

        var fromSystemTextJson = System.Text.Json.JsonSerializer.Deserialize<PlaylistEntry>(legacy);
        var fromNewtonsoft = Newtonsoft.Json.JsonConvert.DeserializeObject<PlaylistEntry>(legacy);

        Assert.NotNull(fromSystemTextJson);
        Assert.NotNull(fromNewtonsoft);
        Assert.Empty(fromSystemTextJson!.DisplayName);
        Assert.Empty(fromNewtonsoft!.DisplayName);
        Assert.Equal("Nikolauss - Dreamfire (140 BPM) [E] (00:04:26)", fromSystemTextJson.OptionName);
        Assert.Equal("Nikolauss - Dreamfire (140 BPM) [E] (00:04:26)", fromNewtonsoft.OptionName);
    }

    [Fact]
    public void RenamedTracksAreShownVerbatim()
    {
        var entry = new PlaylistEntry
        {
            OptionName = "Nikolauss - Dreamfire (140 BPM) [E] (00:04:26)",
            DisplayName = "Opener (140 BPM)",
        };

        var original = PlaylistFormat.HideTrackMetadata;
        try
        {
            // A rename is the user's own wording; hiding tags must not edit it.
            PlaylistFormat.HideTrackMetadata = true;
            Assert.Equal("Opener (140 BPM)", entry.Label);
        }
        finally
        {
            PlaylistFormat.HideTrackMetadata = original;
        }
    }
}
