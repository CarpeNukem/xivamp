using Xunit;

namespace xivAMP.Tests;

public sealed class PlaylistFormatTests
{
    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(3723, "1:02:03")]
    [InlineData(36000, "10:00:00")]
    [InlineData(90123, "25:02:03")]
    public void FormatDurationUsesTotalHours(double seconds, string expected)
        => Assert.Equal(expected, PlaylistFormat.FormatDuration(seconds));

    [Theory]
    [InlineData(100, 16508, "100 tr", "4:35:08")]
    [InlineData(100, 38108, "100 tr", "10:35:08")]
    [InlineData(10000000, 38108, "10000000", "10:35:08")]
    public void PlaylistSummaryKeepsFullDurationAndGap(int count, double seconds, string trackCount, string duration)
    {
        var summary = PlaylistFormat.FormatPlaylistSummary(count, seconds, 18);
        Assert.Equal(18, summary.Length);
        Assert.Equal(trackCount + duration.PadLeft(18 - trackCount.Length), summary);
        Assert.EndsWith("  " + duration, summary);
    }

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
    [InlineData("Artist - Title (128 BPM) [9A Em] (00:04:05)", "Artist - Title")]
    [InlineData("Artist - Title [12B]", "Artist - Title")]
    [InlineData("Artist - Title [1A Abm]", "Artist - Title")]
    [InlineData("Artist - Title [E5] (142 BPM) [6A Gm] (00:04:18)", "Artist - Title")]
    [InlineData("Artist - Title [E10] (135 BPM) [Dm] (00:03:45)", "Artist - Title")]
    [InlineData("Artist - Title [E] (00:03:45)", "Artist - Title")]
    public void StripTrackMetadataRemovesEditorTags(string value, string expected)
    {
        Assert.Equal(expected, PlaylistFormat.StripTrackMetadata(value));
    }

    [Theory]
    [InlineData("Ferry Tayle - Lost In Dreams (UnKonscious 2024 Anthem)")]
    [InlineData("CIRCA96 - Electronic Malfunction - Extended Mix")]
    [InlineData("Some Track (Power Glove Remix)")]
    [InlineData("Artist - Title [Live Set]")]
    [InlineData("Artist - Title [13A Em]")]
    public void StripTrackMetadataKeepsTitleParentheses(string value)
    {
        Assert.Equal(value, PlaylistFormat.StripTrackMetadata(value));
    }

    [Fact]
    public void TryMatchRenamedOptionFindsTheOptionAfterTagsWereAdded()
    {
        string[] options = ["Off", "Artist - Title (142 BPM) (00:04:18)", "Other - Song (99 BPM) (00:03:19)"];

        Assert.True(PlaylistFormat.TryMatchRenamedOption("Artist - Title", options, out var match));
        Assert.Equal("Artist - Title (142 BPM) (00:04:18)", match);
    }

    [Fact]
    public void TryMatchRenamedOptionFindsTheOptionAfterTagsWereRemoved()
    {
        string[] options = ["Off", "Artist - Title"];

        Assert.True(PlaylistFormat.TryMatchRenamedOption("Artist - Title (142 BPM) [8A Am] (00:04:18)", options, out var match));
        Assert.Equal("Artist - Title", match);
    }

    [Fact]
    public void TryMatchRenamedOptionFindsTheOptionAfterAnEnergyTagWasAdded()
    {
        // A playlist saved before the mod gained energy ratings (the 193-track Synthwave set).
        string[] options =
        [
            "Off",
            "ALEX, TOKYO ROSE, Power Glove - Mean Streets (Power Glove Remix) [E1] (114 BPM) [D] (00:03:31)",
            "ALEX, TOKYO ROSE, THE AKUMA - SACRIFICE [E5] (99 BPM) [Am] (00:03:19)",
        ];

        Assert.True(PlaylistFormat.TryMatchRenamedOption(
            "ALEX, TOKYO ROSE, Power Glove - Mean Streets (Power Glove Remix) (114 BPM) [D] (00:03:31)",
            options,
            out var match));
        Assert.Equal(options[1], match);
    }

    [Fact]
    public void PresentNameLeavesTheEnergyTagVisible()
    {
        // Energy is only ignored for rename matching; there is no display toggle for it.
        const string raw = "Artist - Title [E5] (142 BPM) [6A Gm] (00:04:18)";
        var original = PlaylistFormat.HiddenTrackNameTags;
        try
        {
            PlaylistFormat.HiddenTrackNameTags = TrackNameTags.All;
            Assert.Equal("Artist - Title [E5]", PlaylistFormat.PresentName(raw));
        }
        finally
        {
            PlaylistFormat.HiddenTrackNameTags = original;
        }
    }

    [Fact]
    public void TryMatchRenamedOptionRefusesAmbiguousMatches()
    {
        string[] options = ["Artist - Title (142 BPM) (00:04:18)", "Artist - Title (128 BPM) (00:05:00)"];

        Assert.False(PlaylistFormat.TryMatchRenamedOption("Artist - Title", options, out _));
    }

    [Theory]
    [InlineData("Artist - Title (142 BPM) (00:04:18)")]
    [InlineData("Completely different")]
    [InlineData("")]
    public void TryMatchRenamedOptionIgnoresExactAndUnrelatedNames(string optionName)
    {
        string[] options = ["Off", "Artist - Title (142 BPM) (00:04:18)"];

        Assert.False(PlaylistFormat.TryMatchRenamedOption(optionName, options, out _));
    }

    [Fact]
    public void StripTrackMetadataKeepsTheNameWhenNothingWouldRemain()
    {
        // A track whose entire name is a tag must not become blank.
        Assert.Equal("(140 BPM)", PlaylistFormat.StripTrackMetadata("(140 BPM)"));
    }

    [Theory]
    [InlineData(TrackNameTags.None, "Nikolauss - Dreamfire (140 BPM) [12B E] (00:04:26)")]
    [InlineData(TrackNameTags.Bpm, "Nikolauss - Dreamfire [12B E] (00:04:26)")]
    [InlineData(TrackNameTags.Key, "Nikolauss - Dreamfire (140 BPM) (00:04:26)")]
    [InlineData(TrackNameTags.Length, "Nikolauss - Dreamfire (140 BPM) [12B E]")]
    [InlineData(TrackNameTags.Bpm | TrackNameTags.Key, "Nikolauss - Dreamfire (00:04:26)")]
    [InlineData(TrackNameTags.Bpm | TrackNameTags.Length, "Nikolauss - Dreamfire [12B E]")]
    [InlineData(TrackNameTags.Key | TrackNameTags.Length, "Nikolauss - Dreamfire (140 BPM)")]
    [InlineData(TrackNameTags.All, "Nikolauss - Dreamfire")]
    public void PresentNameHidesOnlySelectedTags(TrackNameTags hiddenTags, string expected)
    {
        const string raw = "Nikolauss - Dreamfire (140 BPM) [12B E] (00:04:26)";
        var original = PlaylistFormat.HiddenTrackNameTags;
        try
        {
            PlaylistFormat.HiddenTrackNameTags = hiddenTags;
            Assert.Equal(expected, PlaylistFormat.PresentName(raw));
        }
        finally
        {
            PlaylistFormat.HiddenTrackNameTags = original;
        }
    }

    [Fact]
    public void HidingAnAbsentTagKeepsTheNameVerbatim()
    {
        const string raw = "- Nikolauss  [E] -";
        var original = PlaylistFormat.HiddenTrackNameTags;
        try
        {
            PlaylistFormat.HiddenTrackNameTags = TrackNameTags.Bpm;
            Assert.Equal(raw, PlaylistFormat.PresentName(raw));
        }
        finally
        {
            PlaylistFormat.HiddenTrackNameTags = original;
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

        var original = PlaylistFormat.HiddenTrackNameTags;
        try
        {
            PlaylistFormat.HiddenTrackNameTags = TrackNameTags.All;

            Assert.Equal("Nikolauss - Dreamfire", entry.Label);

            // The stored name is untouched, so tempo and length still parse.
            Assert.True(PlaylistFormat.TryParseEmbeddedBpm(entry.OptionName, out var bpm));
            Assert.Equal(140, bpm);
            Assert.True(PlaylistFormat.TryParseEmbeddedDuration(entry.OptionName, out var seconds));
            Assert.Equal(266, seconds);
        }
        finally
        {
            PlaylistFormat.HiddenTrackNameTags = original;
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

        var original = PlaylistFormat.HiddenTrackNameTags;
        try
        {
            PlaylistFormat.HiddenTrackNameTags = TrackNameTags.All;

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
            PlaylistFormat.HiddenTrackNameTags = original;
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

        var original = PlaylistFormat.HiddenTrackNameTags;
        try
        {
            // A rename is the user's own wording; hiding tags must not edit it.
            PlaylistFormat.HiddenTrackNameTags = TrackNameTags.All;
            Assert.Equal("Opener (140 BPM)", entry.Label);
        }
        finally
        {
            PlaylistFormat.HiddenTrackNameTags = original;
        }
    }
}
