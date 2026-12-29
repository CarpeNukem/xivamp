using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Penumbra.Api.Enums;
using Penumbra.Api.Helpers;
using Penumbra.Api.IpcSubscribers;

namespace xivAMP;

public sealed class PenumbraService : IDisposable
{
    // Arbitrary key to identify xivAMP's temporary settings in Penumbra.
    private const int TemporaryKey = -1487601;
    private const string TemporarySource = "xivAMP";

    private readonly IPluginLog log;
    private readonly EventSubscriber? penumbraInitialized;
    private readonly EventSubscriber? penumbraDisposed;
    private readonly EventSubscriber<nint, int>? gameObjectRedrawn;
    private readonly GetAvailableModSettings? getAvailableModSettings;
    private readonly GetCollectionForObject? getCollectionForObject;
    private readonly GetCurrentModSettingsWithTemp? getCurrentModSettingsWithTemp;
    private readonly GetModDirectory? getModDirectory;
    private readonly GetModList? getModList;
    private readonly GetChangedItems? getChangedItems;
    private readonly RedrawObject? redrawObject;
    private readonly RemoveAllTemporaryModSettingsPlayer? removeAllTemporaryModSettingsPlayer;
    private readonly RemoveTemporaryModSettingsPlayer? removeTemporaryModSettingsPlayer;
    private readonly SetTemporaryModSettingsPlayer? setTemporaryModSettingsPlayer;
    private readonly TrySetModSetting? trySetModSetting;
    private (string Mod, bool RestoreOptions, bool Enabled, Dictionary<string, IReadOnlyList<string>> Options)? queueVisualRestore;

    public PenumbraService(IDalamudPluginInterface pluginInterface, IPluginLog log)
    {
        this.log = log;
        try
        {
            this.getAvailableModSettings = new GetAvailableModSettings(pluginInterface);
            this.getCollectionForObject = new GetCollectionForObject(pluginInterface);
            this.getCurrentModSettingsWithTemp = new GetCurrentModSettingsWithTemp(pluginInterface);
            this.getModDirectory = new GetModDirectory(pluginInterface);
            this.getModList = new GetModList(pluginInterface);
            this.getChangedItems = new GetChangedItems(pluginInterface);
            this.redrawObject = new RedrawObject(pluginInterface);
            this.removeAllTemporaryModSettingsPlayer = new RemoveAllTemporaryModSettingsPlayer(pluginInterface);
            this.removeTemporaryModSettingsPlayer = new RemoveTemporaryModSettingsPlayer(pluginInterface);
            this.setTemporaryModSettingsPlayer = new SetTemporaryModSettingsPlayer(pluginInterface);
            this.trySetModSetting = new TrySetModSetting(pluginInterface);

            // Probe whether Penumbra is actually loaded right now.
            try
            {
                _ = new ApiVersion(pluginInterface).Invoke();
                this.IsAvailable = true;
            }
            catch
            {
                this.IsAvailable = false;
                this.log.Warning("Penumbra is not loaded yet; waiting for its Initialized event.");
            }

            // Track Penumbra load/unload so availability recovers without a plugin reload.
            this.penumbraInitialized = Initialized.Subscriber(pluginInterface, this.OnPenumbraInitialized);
            this.penumbraDisposed = Disposed.Subscriber(pluginInterface, this.OnPenumbraDisposed);
            this.gameObjectRedrawn = GameObjectRedrawn.Subscriber(pluginInterface,
                (address, index) => this.PlayerRedrawn?.Invoke(address, index));
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "Penumbra IPC is not available.");
            this.IsAvailable = false;
        }
    }

    public bool IsAvailable { get; private set; }

    /// <summary>Raised when Penumbra (re)initializes after this plugin loaded.</summary>
    public event Action? PenumbraReady;
    public event Action<nint, int>? PlayerRedrawn;

    public void Dispose()
    {
        this.penumbraInitialized?.Dispose();
        this.penumbraDisposed?.Dispose();
        this.gameObjectRedrawn?.Dispose();
    }

    /// <summary>
    /// Resolve a Penumbra mod directory name to its full filesystem path.
    /// Combines the Penumbra root mods folder with the mod directory name.
    /// </summary>
    public string? ResolveModPath(string modDirectory)
    {
        if (!this.IsAvailable || this.getModDirectory is null || string.IsNullOrWhiteSpace(modDirectory))
            return null;

        try
        {
            var rootPath = this.getModDirectory.Invoke();
            if (string.IsNullOrWhiteSpace(rootPath))
                return null;

            var fullPath = Path.Combine(rootPath, modDirectory);
            return Directory.Exists(fullPath) ? fullPath : null;
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "Could not resolve mod path for {ModDirectory}.", modDirectory);
            return null;
        }
    }

    public Result<IReadOnlyList<PenumbraMod>> GetMods()
    {
        if (!this.IsAvailable || this.getModList is null)
            return Result<IReadOnlyList<PenumbraMod>>.Fail("Penumbra is not available.");

        try
        {
            var mods = this.getModList.Invoke()
                .Select(pair => new PenumbraMod(pair.Key, pair.Value))
                .OrderBy(mod => mod.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(mod => mod.Directory, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return Result<IReadOnlyList<PenumbraMod>>.Ok(mods);
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "Could not read Penumbra mods.");
            return Result<IReadOnlyList<PenumbraMod>>.Fail($"Could not read Penumbra mods: {ex.Message}");
        }
    }

    public Result<IReadOnlyDictionary<string, PenumbraOptionGroup>> GetAvailableSettings(string modDirectory)
    {
        if (!this.IsAvailable || this.getAvailableModSettings is null)
            return Result<IReadOnlyDictionary<string, PenumbraOptionGroup>>.Fail("Penumbra is not available.");

        if (string.IsNullOrWhiteSpace(modDirectory))
            return Result<IReadOnlyDictionary<string, PenumbraOptionGroup>>.Ok(new Dictionary<string, PenumbraOptionGroup>());

        try
        {
            var settings = this.getAvailableModSettings.Invoke(modDirectory, string.Empty);
            if (settings is null)
                return Result<IReadOnlyDictionary<string, PenumbraOptionGroup>>.Fail("Penumbra could not find the selected mod.");

            var groups = PenumbraModMetadataReader.IndexOptionGroups(
                settings.Select(pair => new PenumbraOptionGroup(pair.Key, pair.Value.Item1, pair.Value.Item2)),
                group => group.Name,
                out var duplicates);
            this.WarnAboutDuplicateGroups(modDirectory, duplicates);

            return Result<IReadOnlyDictionary<string, PenumbraOptionGroup>>.Ok(groups);
        }
        catch (Exception ex)
        {
            // Penumbra itself cannot list a mod that holds two groups of one name. Read the
            // mod's files instead so the library keeps working until the mod is repaired.
            var fromFiles = this.ReadOptionGroupsFromFiles(modDirectory);
            if (fromFiles is not null)
            {
                this.log.Warning(ex, "Penumbra could not list options for {ModDirectory}; read them from the mod files instead.", modDirectory);
                return Result<IReadOnlyDictionary<string, PenumbraOptionGroup>>.Ok(fromFiles);
            }

            this.log.Error(ex, "Could not read Penumbra options for {ModDirectory}.", modDirectory);
            return Result<IReadOnlyDictionary<string, PenumbraOptionGroup>>.Fail($"Could not read Penumbra options: {ex.Message}");
        }
    }

    private Dictionary<string, PenumbraOptionGroup>? ReadOptionGroupsFromFiles(string modDirectory)
    {
        try
        {
            var modPath = this.ResolveModPath(modDirectory);
            if (modPath is null)
                return null;

            var groups = PenumbraModMetadataReader.ReadOptionGroups(modPath);
            if (groups.Count == 0)
                return null;

            var index = PenumbraModMetadataReader.IndexOptionGroups(
                groups.Select(group => new PenumbraOptionGroup(
                    group.Name,
                    group.Options,
                    Enum.TryParse<GroupType>(group.Type, true, out var type) ? type : GroupType.Single)),
                group => group.Name,
                out var duplicates);
            this.WarnAboutDuplicateGroups(modDirectory, duplicates);
            return index;
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "Could not read option groups from the files of {ModDirectory}.", modDirectory);
            return null;
        }
    }

    private void WarnAboutDuplicateGroups(string modDirectory, IReadOnlyList<string> duplicates)
    {
        if (duplicates.Count == 0)
            return;

        this.log.Warning(
            "Mod {ModDirectory} has more than one option group named {Groups}; only the first of each is used. Remove or rename the extra group in Penumbra's Edit Mod tab.",
            modDirectory,
            string.Join(", ", duplicates.Distinct(StringComparer.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// The mod's "Changed Items" as Penumbra identifies them: each entry is the changed
    /// object's display name, the runtime type name of its identified value (so emotes /
    /// actions can be told apart from gear), and - when the value is a Lumina row (e.g. an
    /// Emote) - that row's id, which doubles as the in-game emote id for ExecuteEmote.
    /// Mirrors the Changed Items tab (whole mod).
    /// </summary>
    public Result<IReadOnlyList<ChangedItem>> GetChangedItemsList(string modDirectory)
    {
        if (!this.IsAvailable || this.getChangedItems is null)
            return Result<IReadOnlyList<ChangedItem>>.Fail("Penumbra is not available.");

        if (string.IsNullOrWhiteSpace(modDirectory))
            return Result<IReadOnlyList<ChangedItem>>.Ok(Array.Empty<ChangedItem>());

        try
        {
            var changed = this.getChangedItems.Invoke(modDirectory, string.Empty) ?? new Dictionary<string, object?>();
            var list = changed
                .Select(pair => new ChangedItem(
                    pair.Key,
                    pair.Value?.GetType().Name ?? "Unknown",
                    ExtractRowId(pair.Value)))
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            return Result<IReadOnlyList<ChangedItem>>.Ok(list);
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "Could not read Penumbra changed items for {ModDirectory}.", modDirectory);
            return Result<IReadOnlyList<ChangedItem>>.Fail($"Could not read changed items: {ex.Message}");
        }
    }

    // Penumbra hands back the identified value as a boxed Lumina row (e.g. an Emote struct).
    // Lumina rows expose a uint RowId; for an Emote that id is the same id ExecuteEmote wants.
    private static uint ExtractRowId(object? value)
    {
        if (value is null)
            return 0;

        try
        {
            var prop = value.GetType().GetProperty("RowId");
            if (prop?.GetValue(value) is { } raw)
                return Convert.ToUInt32(raw);
        }
        catch
        {
            // Non-row value (e.g. a boxed int count) - no usable id.
        }

        return 0;
    }

    public Result ApplyTrack(int objectIndex, string modDirectory, string optionGroup, string optionName, bool temporary, bool redraw)
        => this.ApplyOptions(
            objectIndex,
            modDirectory,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [optionGroup] = optionName },
            temporary,
            redraw,
            "playlist entry");

    public Result ApplyOptions(
        int objectIndex,
        string modDirectory,
        IReadOnlyDictionary<string, string> optionSelections,
        bool temporary,
        bool redraw,
        string label)
    {
        if (!this.IsAvailable)
            return Result.Fail("Penumbra is not available.");

        if (string.IsNullOrWhiteSpace(modDirectory))
            return Result.Fail("Choose a Penumbra mod first.");

        if (optionSelections.Count == 0)
            return Result.Ok();

        foreach (var (optionGroup, optionName) in optionSelections)
        {
            if (string.IsNullOrWhiteSpace(optionGroup))
                return Result.Fail("Choose an option group first.");

            if (string.IsNullOrWhiteSpace(optionName))
                return Result.Fail($"{label} has an empty option.");
        }

        try
        {
            var code = temporary
                ? this.ApplyTemporary(objectIndex, modDirectory, optionSelections)
                : this.ApplyPersistent(objectIndex, modDirectory, optionSelections);

            if (!IsSuccess(code))
                return Result.Fail(DescribeFailure(code, modDirectory));

            if (redraw)
                return this.RedrawPlayer(objectIndex);

            return Result.Ok();
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "Could not apply {Label} from {ModDirectory}.", label, modDirectory);
            return Result.Fail($"Could not apply {label}: {ex.Message}");
        }
    }

    /// <summary>
    /// Whether the mod resolves in the collection assigned to this object, without changing
    /// anything. Asking Penumbra for the mod's current settings is the same lookup an apply
    /// performs, so this reports the exact condition that would make playback fail.
    /// </summary>
    public Result CheckModAvailable(int objectIndex, string modDirectory)
    {
        if (!this.IsAvailable || this.getCollectionForObject is null || this.getCurrentModSettingsWithTemp is null)
            return Result.Fail("Penumbra is not available.");

        if (string.IsNullOrWhiteSpace(modDirectory))
            return Result.Ok();

        try
        {
            var (valid, _, (collectionId, _)) = this.getCollectionForObject.Invoke(objectIndex);
            if (!valid)
                return Result.Fail(DescribeFailure(PenumbraApiEc.CollectionMissing, modDirectory));

            var (code, settings) = this.getCurrentModSettingsWithTemp.Invoke(
                collectionId, modDirectory, string.Empty, false, false, TemporaryKey);
            if (!IsSuccess(code))
                return Result.Fail(DescribeFailure(code, modDirectory));

            return settings is null
                ? Result.Fail(DescribeFailure(PenumbraApiEc.ModMissing, modDirectory))
                : Result.Ok();
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "Could not check availability of {ModDirectory}.", modDirectory);
            return Result.Fail($"Could not check mod availability: {ex.Message}");
        }
    }

    public Result RedrawPlayer(int objectIndex)
    {
        if (!this.IsAvailable || this.redrawObject is null)
            return Result.Ok();

        try
        {
            this.redrawObject.Invoke(objectIndex, RedrawType.Redraw);
            return Result.Ok();
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "Could not redraw player after applying settings.");
            return Result.Fail($"Could not redraw player: {ex.Message}");
        }
    }

    public Result ClearTemporaryPlayerSettings(int objectIndex, bool redraw)
    {
        if (!this.IsAvailable || this.removeAllTemporaryModSettingsPlayer is null)
            return Result.Ok();

        try
        {
            var code = this.removeAllTemporaryModSettingsPlayer.Invoke(objectIndex, TemporaryKey);
            if (!IsSuccess(code))
                return Result.Fail($"Penumbra rejected temporary reset: {code}");
            this.queueVisualRestore = null;

            if (redraw && this.redrawObject is not null)
                this.redrawObject.Invoke(objectIndex, RedrawType.Redraw);

            return Result.Ok();
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "Could not clear xivAMP temporary settings.");
            return Result.Fail($"Could not reset temporary Penumbra settings: {ex.Message}");
        }
    }

    internal Result ApplyQueueVisuals(int objectIndex, string modDirectory, IReadOnlyDictionary<string, string> selections, bool restoreOptions)
    {
        if (selections.Count == 0)
            return Result.Ok();
        if (!this.IsAvailable)
            return Result.Fail("Penumbra is not available.");

        try
        {
            var options = selections.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<string>)[pair.Value], StringComparer.OrdinalIgnoreCase);
            var previous = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            var enabled = true;
            var code = this.MergeTemporary(objectIndex, modDirectory, options, previous: previous, before: value => enabled = value);
            if (!IsSuccess(code))
                return Result.Fail(DescribeFailure(code, modDirectory));
            this.queueVisualRestore = (modDirectory, restoreOptions, enabled, previous);
            return Result.Ok();
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "Could not apply the queue VFX override.");
            return Result.Fail($"Queue VFX: {ex.Message}");
        }
    }

    internal Result RestoreQueueVisuals(int objectIndex)
    {
        if (this.queueVisualRestore is not { } restore)
            return Result.Ok();
        try
        {
            var code = restore.RestoreOptions
                ? this.MergeTemporary(objectIndex, restore.Mod, restore.Options, enable: restore.Enabled)
                : this.removeTemporaryModSettingsPlayer!.Invoke(objectIndex, restore.Mod, TemporaryKey, string.Empty);
            if (!IsSuccess(code) && code != PenumbraApiEc.ModMissing)
                return Result.Fail("Could not restore queue VFX. " + DescribeFailure(code, restore.Mod));
            this.queueVisualRestore = null;
            return Result.Ok();
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "Could not restore the queue VFX override.");
            return Result.Fail($"Could not restore queue VFX: {ex.Message}");
        }
    }

    private PenumbraApiEc ApplyTemporary(int objectIndex, string modDirectory, IReadOnlyDictionary<string, string> optionSelections)
        => this.MergeTemporary(objectIndex, modDirectory, optionSelections.ToDictionary(
            pair => pair.Key, pair => (IReadOnlyList<string>)[pair.Value], StringComparer.OrdinalIgnoreCase));

    private PenumbraApiEc MergeTemporary(int objectIndex, string modDirectory,
        IReadOnlyDictionary<string, IReadOnlyList<string>> optionSelections, bool enable = true,
        Dictionary<string, IReadOnlyList<string>>? previous = null, Action<bool>? before = null)
    {
        if (this.getCollectionForObject is null || this.getCurrentModSettingsWithTemp is null || this.setTemporaryModSettingsPlayer is null)
            return PenumbraApiEc.InvalidArgument;

        var (valid, _, (collectionId, _)) = this.getCollectionForObject.Invoke(objectIndex);
        // The second boolean only says whether the object's identifier has a direct
        // collection assignment. It can be false while Penumbra still returns the valid
        // effective collection inherited from Yourself or Default.
        if (!valid)
            return PenumbraApiEc.CollectionMissing;

        var (resultCode, currentSettings) = this.getCurrentModSettingsWithTemp.Invoke(collectionId, modDirectory, string.Empty, false, false, TemporaryKey);
        if (!IsSuccess(resultCode))
            return resultCode;
        if (currentSettings is not { } settings)
            return PenumbraApiEc.ModMissing;

        var (enabled, priority, settingsDict, _, _) = settings;
        before?.Invoke(enabled);
        var merged = settingsDict.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<string>)pair.Value.ToList(),
            StringComparer.OrdinalIgnoreCase);
        foreach (var (group, options) in optionSelections)
        {
            previous?.Add(group, merged.GetValueOrDefault(group) ?? []);
            merged[group] = options;
        }

        // Play must work even when the mod is disabled in the player's persistent
        // collection. This temporary override is removed when xivAMP releases control,
        // so enabling it here does not permanently alter the user's Penumbra settings.
        return this.setTemporaryModSettingsPlayer.Invoke(
            objectIndex,
            modDirectory,
            false,
            enable,
            priority,
            merged,
            TemporarySource,
            TemporaryKey,
            string.Empty);
    }

    private PenumbraApiEc ApplyPersistent(int objectIndex, string modDirectory, IReadOnlyDictionary<string, string> optionSelections)
    {
        if (this.getCollectionForObject is null || this.trySetModSetting is null)
            return PenumbraApiEc.NothingChanged;

        var (valid, _, (collectionId, _)) = this.getCollectionForObject.Invoke(objectIndex);
        // See ApplyTemporary: the second flag only reports a direct assignment, not whether
        // an (inherited) effective collection exists.
        if (!valid)
            return PenumbraApiEc.CollectionMissing;

        foreach (var (optionGroup, optionName) in optionSelections)
        {
            var code = this.trySetModSetting.Invoke(collectionId, modDirectory, optionGroup, optionName, string.Empty);
            if (!IsSuccess(code))
                return code;
        }

        return PenumbraApiEc.Success;
    }

    private void OnPenumbraInitialized()
    {
        this.IsAvailable = true;
        this.log.Information("Penumbra initialized; IPC is now available.");
        this.PenumbraReady?.Invoke();
    }

    private void OnPenumbraDisposed()
    {
        this.IsAvailable = false;
        this.queueVisualRestore = null;
        this.log.Information("Penumbra disposed; IPC is no longer available.");
    }

    /// <summary>
    /// Turn Penumbra's error code into something a user can act on. ModMissing and
    /// CollectionMissing almost always mean the active collection was switched to one that
    /// does not carry the mod, which reads as nonsense as a bare enum name.
    /// </summary>
    private static string DescribeFailure(PenumbraApiEc code, string modDirectory)
        => code switch
        {
            PenumbraApiEc.ModMissing =>
                $"'{modDirectory}' is not in your active Penumbra collection - switch collection or pick another mod in Settings.",
            PenumbraApiEc.CollectionMissing =>
                "No Penumbra collection is assigned to your character.",
            _ => $"Penumbra rejected the option change: {code}",
        };

    private static bool IsSuccess(PenumbraApiEc code)
        => code is PenumbraApiEc.Success or PenumbraApiEc.NothingChanged;
}
