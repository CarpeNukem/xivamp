using Xunit;

namespace xivAMP.Tests;

public sealed class PenumbraModMetadataReaderTests : IDisposable
{
    private readonly string modPath = Path.Combine(Path.GetTempPath(), "xivamp-metadata-tests", Guid.NewGuid().ToString("N"));

    public PenumbraModMetadataReaderTests()
        => Directory.CreateDirectory(this.modPath);

    [Fact]
    public void ReadsV4MetaAndChoosesLargestExistingScd()
    {
        var small = this.CreateFile("files/small.scd", 4);
        var large = this.CreateFile("files/large.scd", 12);
        this.WriteMeta(
            """
            {
              "FileVersion": 4,
              "Name": "DJ Test",
              "Groups": [
                {
                  "Type": "Single",
                  "Name": "Music",
                  "Options": [
                    {
                      "Name": "Track A",
                      "Files": {
                        "sound/bgm/a.scd": "files/small.scd",
                        "sound/bgm/b.scd": "files/large.scd"
                      }
                    }
                  ]
                }
              ]
            }
            """);

        var index = PenumbraModMetadataReader.Read(this.modPath);

        Assert.Equal(PenumbraMetadataFormat.MetaV4, index.Format);
        Assert.Equal(1, index.EntryCount);
        AssertPath(large, Resolve(index, "Music", "Track A"));
        AssertPath(large, Resolve(index, string.Empty, "Track A"));
        Assert.NotEqual(small, large);
    }

    [Fact]
    public void V4MetaIsAuthoritativeOverStaleLegacyFiles()
    {
        var current = this.CreateFile("current/track.scd", 8);
        this.CreateFile("legacy/track.scd", 16);
        this.WriteMeta(V4WithTrack("Music", "Track", "current/track.scd"));
        this.WriteLegacyGroup("group_001_music.json", "Music", "Track", "legacy/track.scd");

        var index = PenumbraModMetadataReader.Read(this.modPath);

        Assert.Equal(PenumbraMetadataFormat.MetaV4, index.Format);
        AssertPath(current, Resolve(index, "Music", "Track"));
    }

    [Fact]
    public void FallsBackToLegacyGroupsWhenMetaIsUnreadable()
    {
        var legacy = this.CreateFile("legacy/track.scd", 8);
        File.WriteAllText(Path.Combine(this.modPath, "meta.json"), "{ not valid json");
        this.WriteLegacyGroup("group_001_music.json", "Music", "Track", "legacy/track.scd");

        var index = PenumbraModMetadataReader.Read(this.modPath);

        Assert.Equal(PenumbraMetadataFormat.LegacyGroupFiles, index.Format);
        Assert.NotEmpty(index.Error);
        AssertPath(legacy, Resolve(index, "Music", "Track"));
    }

    [Fact]
    public void NameOnlyFallbackIsDisabledForDuplicateOptionNames()
    {
        var first = this.CreateFile("files/first.scd", 8);
        var second = this.CreateFile("files/second.scd", 8);
        this.WriteMeta(
            """
            {
              "FileVersion": 4,
              "Name": "DJ Test",
              "Groups": [
                { "Type": "Single", "Name": "First", "Options": [
                  { "Name": "Same", "Files": { "sound/a.scd": "files/first.scd" } }
                ] },
                { "Type": "Single", "Name": "Second", "Options": [
                  { "Name": "Same", "Files": { "sound/b.scd": "files/second.scd" } }
                ] }
              ]
            }
            """);

        var index = PenumbraModMetadataReader.Read(this.modPath);

        AssertPath(first, Resolve(index, "First", "Same"));
        AssertPath(second, Resolve(index, "Second", "Same"));
        Assert.False(index.TryGetScdPath(string.Empty, "Same", out _));
    }

    [Fact]
    public void OptionWithoutFilesStillMakesNameOnlyFallbackAmbiguous()
    {
        this.CreateFile("files/first.scd", 8);
        this.WriteMeta(
            """
            {
              "FileVersion": 4,
              "Name": "DJ Test",
              "Groups": [
                { "Type": "Single", "Name": "First", "Options": [
                  { "Name": "Same", "Files": { "sound/a.scd": "files/first.scd" } }
                ] },
                { "Type": "Single", "Name": "Second", "Options": [
                  { "Name": "Same" }
                ] }
              ]
            }
            """);

        var index = PenumbraModMetadataReader.Read(this.modPath);

        Assert.False(index.TryGetScdPath(string.Empty, "Same", out _));
    }

    [Fact]
    public void IgnoresPathsOutsideTheModDirectory()
    {
        var outside = Path.Combine(Directory.GetParent(this.modPath)!.FullName, "outside.scd");
        File.WriteAllBytes(outside, new byte[8]);
        try
        {
            this.WriteMeta(V4WithTrack("Music", "Track", "../outside.scd"));

            var index = PenumbraModMetadataReader.Read(this.modPath);

            Assert.Equal(0, index.EntryCount);
            Assert.False(index.TryGetScdPath("Music", "Track", out _));
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [Fact]
    public void TracksGroupAndOptionConditionsSeparately()
    {
        this.WriteMeta(
            """
            {
              "FileVersion": 4,
              "Name": "DJ Test",
              "Groups": [
                {
                  "Type": "Single",
                  "Name": "Conditional Group",
                  "Condition": { "Type": "True" },
                  "Options": [ { "Name": "A" }, { "Name": "B" } ]
                },
                {
                  "Type": "Single",
                  "Name": "Conditional Option",
                  "Options": [
                    { "Name": "A" },
                    { "Name": "B", "Condition": { "Type": "True" } }
                  ]
                }
              ]
            }
            """);

        var index = PenumbraModMetadataReader.Read(this.modPath);

        Assert.True(index.HasConditions("Conditional Group"));
        Assert.True(index.HasConditions("Conditional Group", "A"));
        Assert.True(index.HasConditions("Conditional Group", "B"));
        Assert.True(index.HasConditions("Conditional Option"));
        Assert.False(index.HasConditions("Conditional Option", "A"));
        Assert.True(index.HasConditions("Conditional Option", "B"));
    }

    [Fact]
    public void SourceStampChangesWhenMetaChanges()
    {
        this.WriteMeta(V4WithTrack("Music", "Track", "files/track.scd"));
        var before = PenumbraModMetadataReader.GetSourceStamp(this.modPath);

        File.AppendAllText(Path.Combine(this.modPath, "meta.json"), " ");
        var after = PenumbraModMetadataReader.GetSourceStamp(this.modPath);

        Assert.NotEqual(before, after);
    }

    [Fact]
    public void DuplicateGroupFilesAreReadAndTheFirstWins()
    {
        this.WriteLegacyGroup("group_001_requests.json", "Requests", "Old Track", "files/old.scd");
        this.WriteLegacyGroup("group_002_requests.json", "Requests", "New Track", "files/new.scd");
        this.WriteLegacyGroup("group_003_music.json", "Music", "Track", "files/track.scd");
        File.WriteAllText(Path.Combine(this.modPath, "group_004_broken.json"), "{ \"Name\": \"Brok");

        var groups = PenumbraModMetadataReader.ReadOptionGroups(this.modPath);
        var index = PenumbraModMetadataReader.IndexOptionGroups(groups, group => group.Name, out var duplicates);

        Assert.Equal(3, groups.Count);
        Assert.Equal(2, index.Count);
        Assert.Equal(["Requests"], duplicates);
        Assert.Equal(["Old Track"], index["requests"].Options);
        Assert.Equal("Single", index["Music"].Type);
    }

    public void Dispose()
    {
        if (Directory.Exists(this.modPath))
            Directory.Delete(this.modPath, true);
    }

    private static string V4WithTrack(string group, string option, string relativePath)
        => $$"""
           {
             "FileVersion": 4,
             "Name": "DJ Test",
             "Groups": [
               {
                 "Type": "Single",
                 "Name": "{{group}}",
                 "Options": [
                   { "Name": "{{option}}", "Files": { "sound/bgm/test.scd": "{{relativePath}}" } }
                 ]
               }
             ]
           }
           """;

    private string CreateFile(string relativePath, int size)
    {
        var fullPath = Path.Combine(this.modPath, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllBytes(fullPath, new byte[size]);
        return Path.GetFullPath(fullPath);
    }

    private void WriteMeta(string json)
        => File.WriteAllText(Path.Combine(this.modPath, "meta.json"), json);

    private void WriteLegacyGroup(string fileName, string group, string option, string relativePath)
        => File.WriteAllText(
            Path.Combine(this.modPath, fileName),
            $$"""
            {
              "Name": "{{group}}",
              "Type": "Single",
              "Options": [
                { "Name": "{{option}}", "Files": { "sound/bgm/test.scd": "{{relativePath}}" } }
              ]
            }
            """);

    private static string Resolve(PenumbraModMetadataIndex index, string group, string option)
    {
        Assert.True(index.TryGetScdPath(group, option, out var path));
        return path;
    }

    private static void AssertPath(string expected, string actual)
        => Assert.True(
            string.Equals(Path.GetFullPath(expected), Path.GetFullPath(actual), StringComparison.OrdinalIgnoreCase),
            $"Expected '{expected}', got '{actual}'.");
}
