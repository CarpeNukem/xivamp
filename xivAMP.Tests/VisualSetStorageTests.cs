using Dalamud.Plugin.Services;
using Xunit;
using xivAMP.Services;

namespace xivAMP.Tests;

public sealed class VisualSetStorageTests : IDisposable
{
    private readonly string configDirectory = Path.Combine(Path.GetTempPath(), $"xivamp-tests-{Guid.NewGuid():N}");

    [Fact]
    public void Save_RenamesExistingSetAndRemovesOldFile()
    {
        var storage = new VisualSetStorage(this.configDirectory, new TestPluginLog());
        const string modDirectory = "DJ VFX";
        storage.Save(new VisualSet
        {
            Name = "Old Name",
            ModDirectory = modDirectory,
            OptionSelections = new Dictionary<string, string> { ["Stage"] = "Blue" },
        });

        var renamed = storage.Find("Old Name", modDirectory);
        Assert.NotNull(renamed);
        renamed!.Name = "New Name";

        storage.Save(renamed, "Old Name");

        Assert.Null(storage.Find("Old Name", modDirectory));
        var loaded = storage.Find("New Name", modDirectory);
        Assert.NotNull(loaded);
        Assert.Equal("Blue", loaded!.OptionSelections["Stage"]);
        Assert.Single(Directory.EnumerateFiles(storage.VisualSetsDirectory, "*.json", SearchOption.AllDirectories));
    }

    [Fact]
    public void Save_RejectsRenameOntoAnotherSet()
    {
        var storage = new VisualSetStorage(this.configDirectory, new TestPluginLog());
        const string modDirectory = "DJ VFX";
        storage.Save(new VisualSet { Name = "First", ModDirectory = modDirectory });
        storage.Save(new VisualSet { Name = "Second", ModDirectory = modDirectory });

        var first = storage.Find("First", modDirectory);
        Assert.NotNull(first);
        first!.Name = "Second";

        var error = Assert.Throws<InvalidOperationException>(() => storage.Save(first, "First"));

        Assert.Contains("already exists", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(storage.Find("First", modDirectory));
        Assert.NotNull(storage.Find("Second", modDirectory));
    }

    [Fact]
    public void Delete_ReturnsFalseForUnknownSet()
    {
        var storage = new VisualSetStorage(this.configDirectory, new TestPluginLog());

        Assert.False(storage.Delete("Missing", "DJ VFX"));
    }

    public void Dispose()
    {
        if (Directory.Exists(this.configDirectory))
            Directory.Delete(this.configDirectory, true);
    }

    private sealed class TestPluginLog : IPluginLog
    {
        public void Warning(Exception exception, string messageTemplate, params object[] values)
        {
        }
    }
}
