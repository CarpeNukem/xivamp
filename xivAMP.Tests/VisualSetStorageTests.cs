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
    public void Duplicate_CreatesIndependentCollisionSafeCopy()
    {
        var storage = new VisualSetStorage(this.configDirectory, new TestPluginLog());
        const string modDirectory = "DJ VFX";
        var source = new VisualSet
        {
            Name = "Cyberpunk",
            ModDirectory = modDirectory,
            OptionSelections = new Dictionary<string, string> { ["Stage"] = "Blue" },
            SuppressFallbackEmote = true,
            Emotes = [new ModEmoteTrigger { EmoteId = 42, Name = "Dance" }],
        };
        storage.Save(source);

        var firstCopy = storage.Duplicate(source);
        var secondCopy = storage.Duplicate(source);
        firstCopy.OptionSelections["Stage"] = "Red";
        firstCopy.SuppressFallbackEmote = false;
        firstCopy.Emotes[0].Name = "Wave";
        storage.Save(firstCopy);

        Assert.Equal("Cyberpunk copy", firstCopy.Name);
        Assert.Equal("Cyberpunk copy (2)", secondCopy.Name);
        var original = storage.Find("Cyberpunk", modDirectory);
        Assert.NotNull(original);
        Assert.Equal("Blue", original!.OptionSelections["Stage"]);
        Assert.True(original.SuppressFallbackEmote);
        Assert.Equal("Dance", original.Emotes[0].Name);
        Assert.True(secondCopy.SuppressFallbackEmote);
        Assert.False(storage.Find(firstCopy.Name, modDirectory)!.SuppressFallbackEmote);
    }

    [Fact]
    public void Duplicate_KeepsGeneratedNamesWithinEditorLimit()
    {
        var storage = new VisualSetStorage(this.configDirectory, new TestPluginLog());
        const string modDirectory = "DJ VFX";
        var source = new VisualSet
        {
            Name = new string('A', 64),
            ModDirectory = modDirectory,
        };
        storage.Save(source);

        var firstCopy = storage.Duplicate(source);
        var secondCopy = storage.Duplicate(source);

        Assert.Equal(64, firstCopy.Name.Length);
        Assert.Equal(64, secondCopy.Name.Length);
        Assert.EndsWith(" copy", firstCopy.Name, StringComparison.Ordinal);
        Assert.EndsWith(" copy (2)", secondCopy.Name, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_RoundTripsExplicitFallbackSuppression()
    {
        var storage = new VisualSetStorage(this.configDirectory, new TestPluginLog());
        const string modDirectory = "DJ VFX";
        var set = new VisualSet
        {
            Name = "Silent",
            ModDirectory = modDirectory,
            SuppressFallbackEmote = true,
        };

        storage.Save(set);

        var loaded = storage.Find(set.Name, modDirectory);
        Assert.NotNull(loaded);
        Assert.True(loaded!.SuppressFallbackEmote);
        Assert.Empty(loaded.Emotes);
    }

    [Fact]
    public void Save_PersistsFullSetReset()
    {
        var storage = new VisualSetStorage(this.configDirectory, new TestPluginLog());
        const string modDirectory = "DJ VFX";
        var set = new VisualSet
        {
            Name = "Reset Me",
            ModDirectory = modDirectory,
            OptionSelections = new Dictionary<string, string> { ["Stage"] = "Blue" },
            SuppressFallbackEmote = true,
            Emotes = [new ModEmoteTrigger { EmoteId = 42, Name = "Dance" }],
        };
        storage.Save(set);

        set.OptionSelections.Clear();
        set.Emotes.Clear();
        set.SuppressFallbackEmote = false;
        storage.Save(set);

        var loaded = storage.Find(set.Name, modDirectory);
        Assert.NotNull(loaded);
        Assert.Empty(loaded!.OptionSelections);
        Assert.Empty(loaded.Emotes);
        Assert.False(loaded.SuppressFallbackEmote);
    }

    [Fact]
    public void Save_AllowsCaseOnlyRename()
    {
        var storage = new VisualSetStorage(this.configDirectory, new TestPluginLog());
        const string modDirectory = "DJ VFX";
        var set = new VisualSet { Name = "cyberpunk", ModDirectory = modDirectory };
        storage.Save(set);
        set.Name = "Cyberpunk";

        storage.Save(set, "cyberpunk");

        Assert.Equal("Cyberpunk", storage.Find("cyberpunk", modDirectory)?.Name);
        Assert.Single(Directory.EnumerateFiles(storage.VisualSetsDirectory, "*.json", SearchOption.AllDirectories));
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
