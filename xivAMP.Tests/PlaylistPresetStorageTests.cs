using Dalamud.Plugin.Services;
using xivAMP.Services;
using Xunit;

namespace xivAMP.Tests;

public sealed class PlaylistPresetStorageTests
{
    [Fact]
    public void MovingSavedSetKeepsItsNameAndSurvivesSavingFromAnOlderDraft()
    {
        var directory = Directory.CreateTempSubdirectory("xivamp-sets-");
        try
        {
            var store = new PlaylistPresetStorage(directory.FullName, new TestLog());
            var preset = new PlaylistPreset
            {
                Name = "Warmup",
                SelectedModDirectory = "Music",
                Entries = [new PlaylistEntry { OptionGroup = "House", OptionName = "Intro" }],
            };
            store.Save(preset);
            store.MoveToFolder("Warmup", "Music", "The Grid");
            var moved = store.Find("Warmup", "Music")!;
            Assert.Equal("The Grid", moved.Folder);
            Assert.True(PlaylistPresetStorage.SamePreset(preset, moved));

            preset.Entries.Add(new PlaylistEntry { OptionGroup = "House", OptionName = "Roll In" });
            store.Save(preset);
            Assert.Equal("The Grid", store.Find("Warmup", "Music")!.Folder);

            store.MoveToFolder("Warmup", "Music", "");
            var reopened = store.Find("Warmup", "Music")!;
            Assert.Empty(reopened.Folder);
            Assert.Equal(2, reopened.Entries.Count);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private sealed class TestLog : IPluginLog
    {
        public void Warning(Exception exception, string messageTemplate, params object[] values) { }
    }
}
