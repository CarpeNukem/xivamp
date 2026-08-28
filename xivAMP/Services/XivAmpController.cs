using Dalamud.Plugin.Services;

namespace xivAMP.Services;

public sealed class XivAmpController
{
    private readonly Plugin plugin;
    private readonly AudioMetadataService audioMetadata;
    private readonly IPluginLog log;
    private readonly IObjectTable objectTable;
    private readonly Random random = new();
    private readonly HashSet<string> shuffleHistory = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<PenumbraMod> mods = [];
    private IReadOnlyDictionary<string, PenumbraOptionGroup> groups = new Dictionary<string, PenumbraOptionGroup>();
    private bool dataLoaded;
    private string status = "Ready";
    private System.Numerics.Vector3? playbackMovementAnchor;
    private DateTime movementStopArmedAtUtc;
    private bool movementStopTracking;

    private bool? modAvailable;
    private DateTime lastModCheckUtc;

    private static readonly TimeSpan ModCheckInterval = TimeSpan.FromSeconds(2);

    private const float MovementStopDistance = 0.05f;
    private static readonly TimeSpan MovementStopGracePeriod = TimeSpan.FromMilliseconds(750);

    // True while the mod's "on play" emote has already been fired for the current playback
    // session, so auto-advancing between tracks doesn't restart it. Reset on stop/pause/etc.
    private bool emoteActive;

    public XivAmpController(Plugin plugin, IPluginLog log, IObjectTable objectTable)
    {
        this.plugin = plugin;
        this.log = log;
        this.objectTable = objectTable;
        this.audioMetadata = new AudioMetadataService();
        this.NormalizePlaylistEntries();
    }

    /// <summary>
    /// The latest plain-text status. Kept for existing consumers; new UI should prefer
    /// <see cref="Notice"/> for severity and change tracking.
    /// </summary>
    public string Status
    {
        get => this.status;
        private set => this.UpdateStatus(value, InferStatusSeverity(value));
    }

    public StatusNotice Notice { get; private set; } = new(
        "Ready",
        StatusNoticeSeverity.Info,
        DateTimeOffset.UtcNow,
        0);

    public IReadOnlyList<PenumbraMod> Mods
    {
        get
        {
            this.EnsureDataLoaded();
            return this.mods;
        }
    }

    public IReadOnlyDictionary<string, PenumbraOptionGroup> Groups
    {
        get
        {
            this.EnsureDataLoaded();
            return this.groups;
        }
    }

    public AudioMetadataService AudioMetadata => this.audioMetadata;

    public bool IsSupportedMusicGroup(string groupName)
    {
        this.EnsureDataLoaded();
        return this.groups.TryGetValue(groupName, out var group) && group.IsSingleSelection;
    }

    public static bool IsVisualSetDisabled(string name)
        => string.Equals(name, VisualSet.DisabledName, StringComparison.Ordinal);

    /// <summary>
    /// The mod whose emotes/animations are used. In "dual mod setup" this is the separate
    /// animation mod; otherwise it's the music mod. Falls back to the music mod when dual
    /// mode is on but no animation mod has been chosen yet.
    /// </summary>
    public string EmoteSourceModDirectory
        => this.plugin.Configuration.DualSourceMode
            && !string.IsNullOrWhiteSpace(this.plugin.Configuration.AnimationModDirectory)
            ? this.plugin.Configuration.AnimationModDirectory
            : this.plugin.Configuration.SelectedModDirectory;

    /// <summary>
    /// Select the animation-source mod (dual mod setup). Unlike <see cref="SelectMod"/>, this
    /// only changes where emotes come from - it does not clear the playlist or selection.
    /// </summary>
    public void SelectAnimationMod(string directory)
    {
        if (string.Equals(this.plugin.Configuration.AnimationModDirectory, directory, StringComparison.Ordinal))
            return;

        var previousSource = this.EmoteSourceModDirectory;
        // Allow the new animation's emote to fire on the next play.
        this.emoteActive = false;
        this.plugin.Configuration.AnimationModDirectory = directory;
        this.ClearVisualSelectionIfSourceChanged(previousSource);
        this.MarkActivePlaylistModified();
        this.plugin.Save();
    }

    public void SetDualSourceMode(bool enabled)
    {
        if (this.plugin.Configuration.DualSourceMode == enabled)
            return;

        var previousSource = this.EmoteSourceModDirectory;
        this.plugin.Configuration.DualSourceMode = enabled;
        this.emoteActive = false;
        this.ClearVisualSelectionIfSourceChanged(previousSource);
        this.MarkActivePlaylistModified();
        this.plugin.Save();
    }

    public PlaylistEntry? CurrentEntry()
    {
        var index = this.plugin.Configuration.CurrentIndex;
        return index >= 0 && index < this.plugin.Configuration.Playlist.Count
            ? this.plugin.Configuration.Playlist[index]
            : null;
    }

    /// <summary>
    /// The playlist entry that is actually applied/playing (which can differ from
    /// <see cref="CurrentEntry"/> — a single click changes the selection without applying).
    /// </summary>
    public PlaylistEntry? AppliedEntry()
    {
        if (string.IsNullOrWhiteSpace(this.plugin.Configuration.LastAppliedOptionName))
            return null;

        return this.plugin.Configuration.Playlist.FirstOrDefault(entry => this.IsEntryIdentity(
            entry,
            this.plugin.Configuration.LastAppliedOptionGroup,
            this.plugin.Configuration.LastAppliedOptionName));
    }

    public bool PresetExists(string name)
        => this.plugin.PlaylistPresets.Exists(name, this.plugin.Configuration.SelectedModDirectory);

    public VisualSet? FindVisualSet(string name)
        => this.plugin.VisualSets.Find(name, this.EmoteSourceModDirectory);

    public IEnumerable<VisualSet> VisualSetsForMod(string modDirectory)
        => this.plugin.VisualSets.LoadForMod(modDirectory);

    public string VisualSetLabel(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "PLAYLIST DEFAULT";

        if (IsVisualSetDisabled(name))
            return "USE MOD DEFAULTS";

        return name;
    }

    public void DiscardPersistedPlaybackState()
    {
        if (string.IsNullOrWhiteSpace(this.plugin.Configuration.LastAppliedOptionName)
            && string.IsNullOrWhiteSpace(this.plugin.Configuration.LastAppliedOptionGroup)
            && this.plugin.Configuration.LastAppliedAtUtc == default
            && this.plugin.Configuration.EstimatedSeekOffsetSeconds == 0
            && !this.plugin.Configuration.IsPaused
            && !this.plugin.Configuration.IsStopped)
        {
            return;
        }

        this.ClearAppliedState();
        this.plugin.Configuration.IsStopped = false;
        this.plugin.Save();
    }

    public void ReloadPenumbraData()
    {
        this.audioMetadata.InvalidateCache();
        var modsResult = this.plugin.Penumbra.GetMods();
        if (!modsResult.Success || modsResult.Value is null)
        {
            this.Status = modsResult.Error;
            this.mods = [];
            this.groups = new Dictionary<string, PenumbraOptionGroup>();
            this.dataLoaded = true;
            return;
        }

        this.mods = modsResult.Value;
        this.ReloadGroups();
        this.dataLoaded = true;
    }

    /// <summary>
    /// Re-read the Penumbra mod list so mods installed/renamed since load appear in the mod
    /// dropdown. Leaves the current selection, groups and playlist untouched.
    /// </summary>
    public void RefreshMods()
    {
        this.dataLoaded = true;
        var modsResult = this.plugin.Penumbra.GetMods();
        if (modsResult.Success && modsResult.Value is not null)
            this.mods = modsResult.Value;
    }

    /// <summary>
    /// Re-read the selected mod's option groups from Penumbra so options added to the mod
    /// since it was last loaded show up in the Add panel. Keeps the current selection.
    /// </summary>
    public void RefreshGroups()
    {
        if (string.IsNullOrWhiteSpace(this.plugin.Configuration.SelectedModDirectory))
        {
            this.Status = "Choose a Penumbra mod first.";
            return;
        }

        this.audioMetadata.InvalidateCache();
        this.ReloadGroups();
        var count = this.groups.TryGetValue(this.plugin.Configuration.SelectedOptionGroup, out var group) && group.IsSingleSelection
            ? group.Options.Length
            : 0;
        var supportedGroups = this.groups.Values.Count(value => value.IsSingleSelection);
        var status = count > 0
            ? $"Refreshed - {count} options in group."
            : this.groups.Count > 0 && supportedGroups == 0
                ? "Refreshed - no single-selection music groups found."
                : "Refreshed options.";
        this.UpdateStatus(
            status,
            count > 0
                ? StatusNoticeSeverity.Success
                : supportedGroups > 0
                    ? StatusNoticeSeverity.Info
                    : StatusNoticeSeverity.Warning);
    }

    public bool SelectMod(string directory)
    {
        if (string.Equals(this.plugin.Configuration.SelectedModDirectory, directory, StringComparison.Ordinal))
            return true;

        var previousSource = this.EmoteSourceModDirectory;
        if (!this.ResetActiveTrack("Reset previous mod option.", false))
            return false;

        this.shuffleHistory.Clear();
        this.ClearActivePlaylistPreset();
        this.plugin.Configuration.SelectedModDirectory = directory;
        this.plugin.Configuration.SelectedOptionGroup = string.Empty;
        this.plugin.Configuration.Playlist.Clear();
        this.plugin.Configuration.CurrentIndex = -1;
        this.ClearVisualSelectionIfSourceChanged(previousSource);
        this.plugin.Save();
        this.audioMetadata.InvalidateCache();
        this.ReloadGroups();
        return true;
    }

    private void ClearVisualSelectionIfSourceChanged(string previousSource)
    {
        if (StorageScope.SameMod(previousSource, this.EmoteSourceModDirectory))
            return;

        this.plugin.Configuration.DefaultVisualSetName = string.Empty;
        foreach (var entry in this.plugin.Configuration.Playlist)
        {
            if (!string.IsNullOrWhiteSpace(entry.VisualSetName) && !IsVisualSetDisabled(entry.VisualSetName))
                entry.VisualSetName = string.Empty;
        }
    }

    public void SelectGroup(string group)
    {
        if (!this.TryGetMusicGroup(group, out _))
            return;

        if (!string.Equals(this.plugin.Configuration.SelectedOptionGroup, group, StringComparison.OrdinalIgnoreCase))
            this.ResetActiveTrack("Reset previous option group.", false);

        this.ClearActivePlaylistPreset();
        this.plugin.Configuration.SelectedOptionGroup = group;
        this.BuildPlaylistFromGroup(group);
        this.plugin.Save();
    }

    public void LoadSelectedGroup()
    {
        if (string.IsNullOrWhiteSpace(this.plugin.Configuration.SelectedOptionGroup))
        {
            this.Status = "Choose an option group first.";
            return;
        }

        if (!this.TryGetMusicGroup(this.plugin.Configuration.SelectedOptionGroup, out _))
            return;

        this.BuildPlaylistFromGroup(this.plugin.Configuration.SelectedOptionGroup);
        this.ClearActivePlaylistPreset();
        this.plugin.Save();
    }

    public void ApplyRelative(int delta)
    {
        var playlist = this.plugin.Configuration.Playlist;
        if (playlist.Count == 0)
        {
            this.Status = "Playlist is empty.";
            return;
        }

        var baseIndex = -1;
        if (!string.IsNullOrWhiteSpace(this.plugin.Configuration.LastAppliedOptionName))
        {
            baseIndex = playlist.FindIndex(entry =>
                this.IsEntryIdentity(
                    entry,
                    this.plugin.Configuration.LastAppliedOptionGroup,
                    this.plugin.Configuration.LastAppliedOptionName));
        }

        if (baseIndex < 0)
            baseIndex = this.plugin.Configuration.CurrentIndex;

        int next;
        if (this.plugin.Configuration.ShuffleEnabled)
        {
            // Play every track once before any repeats (Winamp-style play-through).
            var unplayed = new List<int>();
            for (var i = 0; i < playlist.Count; i++)
            {
                if (i != baseIndex && !this.shuffleHistory.Contains(EntryKey(playlist[i].OptionGroup, playlist[i].OptionName)))
                    unplayed.Add(i);
            }

            if (unplayed.Count == 0)
            {
                if (!this.plugin.Configuration.RepeatEnabled)
                {
                    this.Status = "End of playlist.";
                    this.shuffleHistory.Clear();
                    this.StopPlaybackEmotes();
                    this.ClearAppliedState();
                    this.plugin.Save();
                    return;
                }

                // Repeat on: start a new shuffle round.
                this.shuffleHistory.Clear();
                for (var i = 0; i < playlist.Count; i++)
                {
                    if (i != baseIndex)
                        unplayed.Add(i);
                }
            }

            next = unplayed.Count == 0
                ? Math.Max(0, baseIndex)
                : unplayed[this.random.Next(unplayed.Count)];
        }
        else
        {
            var raw = baseIndex < 0 ? 0 : baseIndex + delta;
            if (!this.plugin.Configuration.RepeatEnabled && (raw < 0 || raw >= playlist.Count))
            {
                this.Status = "End of playlist.";
                this.StopPlaybackEmotes();
                this.ClearAppliedState();
                this.plugin.Save();
                return;
            }

            next = (raw + playlist.Count) % playlist.Count;
        }

        this.plugin.Configuration.CurrentIndex = next;
        this.plugin.Save();
        this.ApplyCurrent();
    }

    public void ApplyCurrent()
    {
        var entry = this.CurrentEntry();
        if (entry is null)
        {
            this.Status = "No playlist entry selected.";
            return;
        }

        if (!this.TryGetMusicGroup(entry.OptionGroup, out var musicGroup)
            || !musicGroup.Options.Contains(entry.OptionName, StringComparer.OrdinalIgnoreCase))
        {
            if (musicGroup.IsSingleSelection)
                this.Status = $"{entry.Label} no longer exists in {entry.OptionGroup}.";
            return;
        }

        var player = this.objectTable.LocalPlayer;
        if (player is null)
        {
            this.Status = "Local player is not available.";
            return;
        }

        // Populate metadata from SCD file if not yet loaded.
        this.audioMetadata.Populate(entry, this.plugin.Configuration.SelectedModDirectory, this.plugin.Penumbra);
        if (!this.ResetPreviousGroupIfNeeded(entry.OptionGroup))
            return;

        var objectIndex = (int)player.ObjectIndex;
        var visualWarning = this.ApplyResolvedVisualSet(objectIndex, entry);
        var result = this.plugin.Penumbra.ApplyTrack(
            objectIndex,
            this.plugin.Configuration.SelectedModDirectory,
            entry.OptionGroup,
            entry.OptionName,
            this.plugin.Configuration.UseTemporarySettings,
            false);

        if (result.Success)
        {
            if (this.plugin.Configuration.RedrawAfterApply)
            {
                var redraw = this.plugin.Penumbra.RedrawPlayer(objectIndex);
                if (!redraw.Success)
                {
                    this.Status = redraw.Error;
                    return;
                }
            }

            this.shuffleHistory.Add(EntryKey(entry.OptionGroup, entry.OptionName));
            this.plugin.Configuration.LastAppliedOptionGroup = entry.OptionGroup;
            this.plugin.Configuration.LastAppliedOptionName = entry.OptionName;
            this.plugin.Configuration.LastAppliedAtUtc = DateTime.UtcNow;
            this.plugin.Configuration.EstimatedSeekOffsetSeconds = 0;
            this.plugin.Configuration.IsPaused = false;
            this.plugin.Configuration.IsStopped = false;
            this.plugin.Save();
            this.MaybeFireModEmote(entry);
            var conditionWarning = this.audioMetadata.HasConditions(entry.OptionGroup, entry.OptionName)
                ? "Penumbra conditions may prevent this option from applying"
                : string.Empty;
            var warning = string.Join("; ", new[] { visualWarning, conditionWarning }.Where(value => !string.IsNullOrWhiteSpace(value)));
            this.Status = string.IsNullOrWhiteSpace(warning)
                ? $"Playing {entry.Label}"
                : $"Playing {entry.Label}; {warning}";
            return;
        }

        this.Status = result.Error;
    }

    private string ApplyResolvedVisualSet(int objectIndex, PlaylistEntry entry)
    {
        var requestedName = this.RequestedVisualSetName(entry);
        var set = this.ResolveVisualSet(entry, out var disabled);
        if (disabled)
            return this.ApplyVisualDefaults(objectIndex);

        if (set is null)
            return string.IsNullOrWhiteSpace(requestedName)
                ? string.Empty
                : $"VFX set '{requestedName}' not found";

        var modDir = VisualSetModDirectory(set);
        if (string.IsNullOrWhiteSpace(modDir))
            return $"VFX set '{set.Name}' has no mod";

        // An empty set is valid: it can be used only for emote behavior, or deliberately
        // leave every visual option unchanged after RESET SET.
        if (set.OptionSelections.Count == 0)
            return string.Empty;

        var settings = this.plugin.Penumbra.GetAvailableSettings(modDir);
        if (!settings.Success || settings.Value is null)
            return $"VFX set '{set.Name}': {settings.Error}";

        var valid = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var invalid = 0;
        foreach (var (group, option) in set.OptionSelections)
        {
            if (!settings.Value.TryGetValue(group, out var optionGroup)
                || !optionGroup.Options.Contains(option, StringComparer.OrdinalIgnoreCase))
            {
                invalid++;
                continue;
            }

            valid[group] = option;
        }

        if (valid.Count == 0)
            return $"VFX set '{set.Name}' has no valid options";

        var result = this.plugin.Penumbra.ApplyOptions(
            objectIndex,
            modDir,
            valid,
            temporary: this.plugin.Configuration.UseTemporarySettings,
            redraw: false,
            label: $"VFX set '{set.Name}'");
        if (!result.Success)
            return result.Error;

        return invalid == 0
            ? string.Empty
            : $"VFX set '{set.Name}' skipped {invalid} missing option{(invalid == 1 ? string.Empty : "s")}";
    }

    private string ApplyVisualDefaults(int objectIndex)
    {
        var clear = this.plugin.Penumbra.ClearTemporaryPlayerSettings(objectIndex, redraw: false);
        if (!clear.Success)
            return clear.Error;

        var modDir = this.EmoteSourceModDirectory;
        if (string.IsNullOrWhiteSpace(modDir))
            return string.Empty;

        var groups = this.VisualSetsForMod(modDir)
            .SelectMany(set => set.OptionSelections.Keys)
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (groups.Count == 0)
            return string.Empty;

        var settings = this.plugin.Penumbra.GetAvailableSettings(modDir);
        if (!settings.Success || settings.Value is null)
            return $"Mod defaults: {settings.Error}";

        var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var missing = 0;
        foreach (var group in groups)
        {
            if (!settings.Value.TryGetValue(group, out var optionGroup)
                || optionGroup.Options.Length == 0
                || string.IsNullOrWhiteSpace(optionGroup.Options[0]))
            {
                missing++;
                continue;
            }

            defaults[group] = optionGroup.Options[0];
        }

        if (defaults.Count == 0)
            return missing == 0 ? string.Empty : "Mod defaults found no default options";

        var result = this.plugin.Penumbra.ApplyOptions(
            objectIndex,
            modDir,
            defaults,
            temporary: this.plugin.Configuration.UseTemporarySettings,
            redraw: false,
            label: "mod defaults");
        if (!result.Success)
            return result.Error;

        return missing == 0
            ? string.Empty
            : $"Mod defaults skipped {missing} missing default{(missing == 1 ? string.Empty : "s")}";
    }

    private VisualSet? ResolveVisualSet(PlaylistEntry entry, out bool disabled)
    {
        disabled = false;
        var name = this.RequestedVisualSetName(entry);
        if (IsVisualSetDisabled(name))
        {
            disabled = true;
            return null;
        }

        return string.IsNullOrWhiteSpace(name) ? null : this.FindVisualSet(name);
    }

    private string RequestedVisualSetName(PlaylistEntry entry)
        => string.IsNullOrWhiteSpace(entry.VisualSetName)
            ? this.plugin.Configuration.DefaultVisualSetName
            : entry.VisualSetName;

    /// <summary>
    /// Fire the selected visual/fallback "on play" emote once per playback session.
    /// Skipped if one is already considered active, so auto-advancing tracks does not
    /// restart the emote.
    /// </summary>
    private void MaybeFireModEmote(PlaylistEntry entry)
    {
        var requestedName = this.RequestedVisualSetName(entry);
        var set = this.ResolveVisualSet(entry, out var disabled);
        if (!disabled && set is null && !string.IsNullOrWhiteSpace(requestedName))
            return;

        var modDir = disabled ? string.Empty : set is null ? this.EmoteSourceModDirectory : VisualSetModDirectory(set);
        var emotes = set?.Emotes;
        if (set?.SuppressFallbackEmote == true && (emotes is null || emotes.Count == 0))
            return;

        if ((emotes is null || emotes.Count == 0)
            && !string.IsNullOrWhiteSpace(modDir)
            && this.plugin.Configuration.ModEmoteSets.TryGetValue(modDir, out var fallback))
        {
            emotes = fallback;
        }

        if (string.IsNullOrWhiteSpace(modDir) || emotes is null || emotes.Count == 0)
            return;

        // Don't restart if one of this mod's selected emotes is already playing (matched by
        // the live emote id, so idle/sit/doze don't count). Treat it as satisfied this session.
        var player = this.objectTable.LocalPlayer;
        var alreadyPerforming = player is not null
            && emotes.Any(emote => this.plugin.Emotes.IsPerformingEmote(player.Address, (ushort)emote.EmoteId));
        if (alreadyPerforming)
        {
            this.emoteActive = true;
            return;
        }

        if (this.emoteActive)
            this.emoteActive = false;

        // A mod can have several selected emotes; pick one at random for this session.
        var trigger = emotes[this.random.Next(emotes.Count)];
        if (trigger.EmoteId == 0)
            return;

        if (this.plugin.Emotes.TryExecute((ushort)trigger.EmoteId, out var error))
            this.emoteActive = true;
        else
            this.log.Warning("Did not play emote {Name}: {Error}", trigger.Name, error);
    }

    public void PauseCurrent()
    {
        // Toggle pause/resume. Resuming re-applies the selected track (true per-track
        // seek isn't possible with Penumbra option-swapping, so it restarts the track).
        if (this.plugin.Configuration.IsPaused)
        {
            this.ApplyCurrent();
            return;
        }

        this.ApplyDefaultOption(
            preserveCurrentIndex: true,
            paused: true,
            status: "Paused.",
            severity: StatusNoticeSeverity.Info);
    }

    public void StopCurrent(
        string status = "Stopped.",
        StatusNoticeSeverity severity = StatusNoticeSeverity.Info)
    {
        // Stop = switch to the group's default/"off" option (applied directly through
        // Penumbra), or clear xivAMP's temporary settings if the group has no off option.
        // This silences the music whether or not an "off" entry exists in the playlist.
        // The current selection is kept, so Play resumes the same track.
        if (!this.ApplyDefaultOption(
                preserveCurrentIndex: true,
                paused: false,
                status: status,
                severity: severity))
            return;

        // Show a stopped state (no running clock / visualizer) and don't auto-advance.
        this.plugin.Configuration.IsStopped = true;
        this.plugin.Save();

        // The music is off, but the play emote is a real in-game emote and only the player
        // moving cancels it where other clients can see. Say so rather than leaving them
        // looping silently for everyone around them.
        var player = this.objectTable.LocalPlayer;
        if (player is not null && this.plugin.Emotes.IsInEmoteLoop(player.Address))
        {
            // Keep the caller's wording - the movement watchdog has its own reason, and
            // replacing it with a bare "Stopped" loses why playback stopped.
            this.UpdateStatus(
                $"{status.TrimEnd('.')} - move to end the emote.",
                StatusNoticeSeverity.Warning);
        }
    }

    /// <summary>
    /// Keep playback synchronized with movement-sensitive performances. Position is sampled
    /// during framework updates; a short grace period after play/resume ignores redraw jitter.
    /// </summary>
    /// <summary>
    /// Watch whether the music mod is still reachable in the player's active collection.
    /// Switching collection is silent otherwise - the first sign is a rejected option change
    /// at play time, which reads as a Penumbra error rather than "you changed collection".
    /// Reports only on transitions, so a wrong collection is stated once, not every tick.
    /// </summary>
    public void UpdateModAvailability()
    {
        if (!this.plugin.Penumbra.IsAvailable
            || string.IsNullOrWhiteSpace(this.plugin.Configuration.SelectedModDirectory))
        {
            this.modAvailable = null;
            return;
        }

        var now = DateTime.UtcNow;
        if (now - this.lastModCheckUtc < ModCheckInterval)
            return;

        this.lastModCheckUtc = now;

        // Zoning and cutscenes drop the local player; treat that as "unknown" rather than
        // letting a loading screen masquerade as a missing mod.
        var player = this.objectTable.LocalPlayer;
        if (player is null)
            return;

        var available = this.plugin.Penumbra
            .CheckModAvailable((int)player.ObjectIndex, this.plugin.Configuration.SelectedModDirectory)
            .Success;

        if (this.modAvailable == available)
            return;

        var first = this.modAvailable is null;
        this.modAvailable = available;
        if (!available)
        {
            this.UpdateStatus(
                $"'{this.plugin.Configuration.SelectedModDirectory}' is not in your active Penumbra collection.",
                StatusNoticeSeverity.Warning);
        }
        else if (!first)
        {
            this.UpdateStatus("Music mod is back in your active collection.", StatusNoticeSeverity.Success);
        }
    }

    /// <summary>True when the selected music mod is known to be missing from the collection.</summary>
    public bool ModUnavailable => this.modAvailable == false;

    public void UpdateMovementStop()
    {
        if (!this.plugin.Configuration.StopPlaybackOnMovement || !this.HasActivePlayback())
        {
            this.ResetMovementStopTracking();
            return;
        }

        var player = this.objectTable.LocalPlayer;
        if (player is null)
        {
            this.ResetMovementStopTracking();
            return;
        }

        var position = player.Position;
        if (!this.movementStopTracking || this.playbackMovementAnchor is null)
        {
            this.movementStopTracking = true;
            this.playbackMovementAnchor = position;
            this.movementStopArmedAtUtc = DateTime.UtcNow + MovementStopGracePeriod;
            return;
        }

        if (DateTime.UtcNow < this.movementStopArmedAtUtc)
        {
            // Follow any redraw adjustment during the grace period, then treat the settled
            // position as the movement origin.
            this.playbackMovementAnchor = position;
            return;
        }

        var movement = position - this.playbackMovementAnchor.Value;
        if (movement.LengthSquared() < MovementStopDistance * MovementStopDistance)
            return;

        this.ResetMovementStopTracking();
        this.StopCurrent("Stopped because you moved.", StatusNoticeSeverity.Warning);
    }

    private void ResetMovementStopTracking()
    {
        this.movementStopTracking = false;
        this.playbackMovementAnchor = null;
        this.movementStopArmedAtUtc = default;
    }

    public void MovePlaylistEntry(int sourceIndex, int targetIndex)
    {
        var playlist = this.plugin.Configuration.Playlist;
        if (sourceIndex == targetIndex || sourceIndex < 0 || sourceIndex >= playlist.Count || targetIndex < 0 || targetIndex >= playlist.Count)
            return;

        var currentEntry = this.CurrentEntry();
        var entry = playlist[sourceIndex];
        playlist.RemoveAt(sourceIndex);
        playlist.Insert(targetIndex, entry);
        this.plugin.Configuration.CurrentIndex = currentEntry is null ? -1 : playlist.IndexOf(currentEntry);
        this.MarkActivePlaylistModified();
        this.plugin.Save();
    }




    // ---- Selection-aware playlist operations -------------------------------------------
    //
    // These take entries rather than indices. The playlist holds the same PlaylistEntry
    // instances the UI hands back, so reference identity keeps an operation correct even
    // while indices shift underneath it as items are removed and reinserted.

    /// <summary>
    /// Move <paramref name="entries"/> so they sit directly after the playing (or selected)
    /// track, in the order they were selected rather than playlist order - queueing three
    /// tracks should play them back in the order they were picked.
    /// </summary>
    public void QueuePlaylistEntriesAfterCurrent(IReadOnlyList<PlaylistEntry> entries)
    {
        var playlist = this.plugin.Configuration.Playlist;
        var anchor = this.AppliedEntry() ?? this.CurrentEntry();
        if (anchor is null)
        {
            this.Status = "Select a current track first.";
            return;
        }

        var queued = entries
            .Where(entry => playlist.Contains(entry) && !ReferenceEquals(entry, anchor))
            .ToList();
        if (queued.Count == 0)
        {
            this.Status = "That is the current track.";
            return;
        }

        var selectedEntry = this.CurrentEntry();
        foreach (var entry in queued)
            playlist.Remove(entry);

        var anchorIndex = playlist.IndexOf(anchor);
        playlist.InsertRange(Math.Min(anchorIndex + 1, playlist.Count), queued);
        this.plugin.Configuration.CurrentIndex = selectedEntry is null ? -1 : playlist.IndexOf(selectedEntry);

        var disabledShuffle = this.plugin.Configuration.ShuffleEnabled;
        this.plugin.Configuration.ShuffleEnabled = false;
        this.MarkActivePlaylistModified();
        this.plugin.Save();

        var label = DescribeEntries(queued);
        this.UpdateStatus(
            disabledShuffle ? $"Shuffle off. {label} will play next." : $"{label} will play next.",
            StatusNoticeSeverity.Info);
    }

    /// <summary>Move <paramref name="entries"/> to the top, keeping their playlist order.</summary>
    public void MovePlaylistEntriesToTop(IReadOnlyList<PlaylistEntry> entries)
        => this.MovePlaylistEntriesToEdge(entries, toTop: true);

    /// <summary>Move <paramref name="entries"/> to the end, keeping their playlist order.</summary>
    public void MovePlaylistEntriesToEnd(IReadOnlyList<PlaylistEntry> entries)
        => this.MovePlaylistEntriesToEdge(entries, toTop: false);

    private void MovePlaylistEntriesToEdge(IReadOnlyList<PlaylistEntry> entries, bool toTop)
    {
        var playlist = this.plugin.Configuration.Playlist;
        var selected = AsSet(entries);

        // Playlist order, not selection order: "move to top" should preserve how the block
        // already reads, otherwise a shift-selected range comes out scrambled.
        var moving = playlist.Where(selected.Contains).ToList();
        if (moving.Count == 0)
            return;

        var alreadyThere = toTop
            ? playlist.Take(moving.Count).All(selected.Contains)
            : playlist.Skip(playlist.Count - moving.Count).All(selected.Contains);
        if (alreadyThere)
        {
            this.Status = toTop
                ? $"{DescribeEntries(moving)} already at the top."
                : $"{DescribeEntries(moving)} already at the end.";
            return;
        }

        var selectedEntry = this.CurrentEntry();
        foreach (var entry in moving)
            playlist.Remove(entry);

        if (toTop)
            playlist.InsertRange(0, moving);
        else
            playlist.AddRange(moving);

        this.plugin.Configuration.CurrentIndex = selectedEntry is null ? -1 : playlist.IndexOf(selectedEntry);
        this.MarkActivePlaylistModified();
        this.plugin.Save();
        this.UpdateStatus(
            $"Moved {DescribeEntries(moving)} to the {(toTop ? "top" : "end")}.",
            StatusNoticeSeverity.Info);
    }

    /// <summary>Insert <paramref name="entries"/> at <paramref name="targetIndex"/> as a block.</summary>
    public void MovePlaylistEntries(IReadOnlyList<PlaylistEntry> entries, int targetIndex)
    {
        var playlist = this.plugin.Configuration.Playlist;
        var selected = AsSet(entries);
        var moving = playlist.Where(selected.Contains).ToList();
        if (moving.Count == 0 || targetIndex < 0 || targetIndex >= playlist.Count)
            return;

        // Resolve the drop point to an entry before mutating, so the block lands where the
        // user aimed rather than at a stale index.
        var target = playlist[targetIndex];
        if (selected.Contains(target))
            return;

        var selectedEntry = this.CurrentEntry();
        foreach (var entry in moving)
            playlist.Remove(entry);

        var insertAt = playlist.IndexOf(target);
        if (insertAt < 0)
            insertAt = playlist.Count;

        playlist.InsertRange(insertAt, moving);
        this.plugin.Configuration.CurrentIndex = selectedEntry is null ? -1 : playlist.IndexOf(selectedEntry);
        this.MarkActivePlaylistModified();
        this.plugin.Save();
    }

    /// <summary>Remove <paramref name="entries"/>, stopping playback first if one is applied.</summary>
    public void RemovePlaylistEntries(IReadOnlyList<PlaylistEntry> entries)
    {
        var playlist = this.plugin.Configuration.Playlist;
        var selected = AsSet(entries);
        var removing = playlist.Where(selected.Contains).ToList();
        if (removing.Count == 0)
            return;

        var label = DescribeEntries(removing);
        var firstIndex = playlist.FindIndex(selected.Contains);
        if (removing.Any(this.IsAppliedEntry) && !this.ResetActiveTrack($"Stopped {label}.", false))
            return;

        var currentEntry = this.CurrentEntry();
        var keepCurrent = currentEntry is not null && !selected.Contains(currentEntry);
        playlist.RemoveAll(selected.Contains);

        this.plugin.Configuration.CurrentIndex = keepCurrent
            ? playlist.IndexOf(currentEntry!)
            : Math.Min(firstIndex, playlist.Count - 1);

        this.MarkActivePlaylistModified();
        this.plugin.Save();
        this.Status = $"Removed {label}.";
    }

    /// <summary>Keep only <paramref name="entries"/>, in playlist order.</summary>
    public void CropToEntries(IReadOnlyList<PlaylistEntry> entries)
    {
        var playlist = this.plugin.Configuration.Playlist;
        var selected = AsSet(entries);
        var keep = playlist.Where(selected.Contains).ToList();
        if (keep.Count == 0)
        {
            this.Status = "Select at least one track first.";
            return;
        }

        if (keep.Count == playlist.Count)
        {
            this.Status = "Playlist already contains only those tracks.";
            return;
        }

        // Stop playback before dropping the applied track. If Penumbra can not restore the
        // default option, leave the playlist untouched so the UI remains truthful.
        if (!string.IsNullOrWhiteSpace(this.plugin.Configuration.LastAppliedOptionName)
            && !keep.Any(this.IsAppliedEntry)
            && !this.ResetActiveTrack("Stopped cropped track.", false))
            return;

        var currentEntry = this.CurrentEntry();
        playlist.Clear();
        playlist.AddRange(keep);
        this.plugin.Configuration.CurrentIndex = currentEntry is not null && selected.Contains(currentEntry)
            ? playlist.IndexOf(currentEntry)
            : 0;

        this.MarkActivePlaylistModified();
        this.plugin.Save();
        this.Status = $"Cropped playlist to {DescribeEntries(keep)}.";
    }

    private bool IsAppliedEntry(PlaylistEntry entry)
        => this.IsEntryIdentity(
            entry,
            this.plugin.Configuration.LastAppliedOptionGroup,
            this.plugin.Configuration.LastAppliedOptionName);

    // Reference equality: PlaylistEntry does not override Equals, and two rows can hold
    // identical option names while being distinct entries the user selected separately.
    private static HashSet<PlaylistEntry> AsSet(IEnumerable<PlaylistEntry> entries)
        => new(entries);

    private static string DescribeEntries(IReadOnlyList<PlaylistEntry> entries)
        => entries.Count == 1 ? entries[0].Label : $"{entries.Count} tracks";

    /// <summary>
    /// Reorder the playlist once. This is deliberately a one-shot action rather than a view
    /// mode: manual order is the DJ's set order, so a sort hands back a normal playlist that
    /// can then be dragged around, not a sorted view that fights every later edit.
    /// </summary>
    public void SortPlaylist(PlaylistSortMode mode, bool descending)
    {
        var playlist = this.plugin.Configuration.Playlist;
        if (playlist.Count < 2)
            return;

        var current = this.CurrentEntry();

        // Entries with no value for the chosen key sink to the bottom in both directions,
        // so reversing does not float a block of unknowns to the top of the set.
        var known = new List<PlaylistEntry>();
        var unknown = new List<PlaylistEntry>();
        foreach (var entry in playlist)
        {
            if (mode == PlaylistSortMode.Title || SortKey(mode, entry) > 0)
                known.Add(entry);
            else
                unknown.Add(entry);
        }

        var sorted = mode switch
        {
            PlaylistSortMode.Title => known.OrderBy(entry => entry.Label, StringComparer.OrdinalIgnoreCase).ToList(),
            _ => known.OrderBy(entry => SortKey(mode, entry)).ToList(),
        };

        if (descending)
            sorted.Reverse();

        sorted.AddRange(unknown);
        playlist.Clear();
        playlist.AddRange(sorted);
        this.plugin.Configuration.CurrentIndex = current is null ? -1 : playlist.IndexOf(current);
        this.MarkActivePlaylistModified();
        this.plugin.Save();

        var label = mode switch
        {
            PlaylistSortMode.Title => "title",
            PlaylistSortMode.Duration => "duration",
            _ => "BPM",
        };
        var skipped = unknown.Count > 0 ? $" ({unknown.Count} without {label} left at the end)" : string.Empty;
        this.UpdateStatus($"Sorted playlist by {label}{skipped}.", StatusNoticeSeverity.Info);
    }

    public void ReversePlaylist()
    {
        var playlist = this.plugin.Configuration.Playlist;
        if (playlist.Count < 2)
            return;

        var current = this.CurrentEntry();
        playlist.Reverse();
        this.plugin.Configuration.CurrentIndex = current is null ? -1 : playlist.IndexOf(current);
        this.MarkActivePlaylistModified();
        this.plugin.Save();
        this.UpdateStatus("Reversed playlist order.", StatusNoticeSeverity.Info);
    }

    private static double SortKey(PlaylistSortMode mode, PlaylistEntry entry)
    {
        if (mode == PlaylistSortMode.Duration)
            return entry.DurationSeconds;

        // The mod's own option name is where the tempo lives; a user rename may have dropped
        // it, so fall back to the original before giving up.
        if (PlaylistFormat.TryParseEmbeddedBpm(entry.OptionName, out var bpm)
            || PlaylistFormat.TryParseEmbeddedBpm(entry.DisplayName, out bpm))
            return bpm;

        return 0;
    }

    public void AddPlaylistEntry(string optionGroup, string optionName)
    {
        if (string.IsNullOrWhiteSpace(optionGroup) || string.IsNullOrWhiteSpace(optionName))
            return;

        if (!this.TryGetMusicGroup(optionGroup, out var group)
            || !group.Options.Contains(optionName, StringComparer.OrdinalIgnoreCase))
        {
            if (group.IsSingleSelection)
                this.Status = "That option is no longer available.";
            return;
        }

        var playlist = this.plugin.Configuration.Playlist;
        if (playlist.Any(entry => this.IsEntryIdentity(entry, optionGroup, optionName)))
        {
            this.Status = "Playlist already contains that option.";
            return;
        }

        var entry = new PlaylistEntry { OptionGroup = optionGroup, OptionName = optionName };
        this.audioMetadata.Populate(entry, this.plugin.Configuration.SelectedModDirectory, this.plugin.Penumbra);
        playlist.Add(entry);
        if (this.plugin.Configuration.CurrentIndex < 0)
            this.plugin.Configuration.CurrentIndex = 0;

        this.MarkActivePlaylistModified();
        this.plugin.Save();
        this.Status = $"Added {entry.Label}.{this.ConditionalGroupSuffix(optionGroup)}";
    }

    public void AddPlaylistEntries(string optionGroup, IEnumerable<string> optionNames)
    {
        if (string.IsNullOrWhiteSpace(optionGroup))
            return;

        if (!this.TryGetMusicGroup(optionGroup, out var group))
            return;

        var added = 0;
        foreach (var optionName in optionNames
                     .Where(option => !string.IsNullOrWhiteSpace(option) && group.Options.Contains(option, StringComparer.OrdinalIgnoreCase))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (this.plugin.Configuration.Playlist.Any(entry => this.IsEntryIdentity(entry, optionGroup, optionName)))
                continue;

            var entry = new PlaylistEntry { OptionGroup = optionGroup, OptionName = optionName };
            this.audioMetadata.Populate(entry, this.plugin.Configuration.SelectedModDirectory, this.plugin.Penumbra);
            this.plugin.Configuration.Playlist.Add(entry);
            added++;
        }

        if (this.plugin.Configuration.CurrentIndex < 0 && this.plugin.Configuration.Playlist.Count > 0)
            this.plugin.Configuration.CurrentIndex = 0;

        if (added > 0)
            this.MarkActivePlaylistModified();

        this.plugin.Save();
        this.Status = added == 0
            ? "No new supported options were selected."
            : $"Added {added} tracks.{this.ConditionalGroupSuffix(optionGroup)}";
    }

    public void AddPlaylistGroup(string optionGroup)
    {
        if (!this.TryGetMusicGroup(optionGroup, out var group))
            return;

        var options = group.Options;

        // The group's first option is the default / "off" value; don't add it when adding the
        // whole group (it can still be added individually via its checkbox).
        var defaultOption = this.DefaultOptionForGroup(optionGroup);

        var added = 0;
        foreach (var option in options)
        {
            if (string.Equals(option, defaultOption, StringComparison.OrdinalIgnoreCase))
                continue;

            if (this.plugin.Configuration.Playlist.Any(entry => this.IsEntryIdentity(entry, optionGroup, option)))
                continue;

            var entry = new PlaylistEntry { OptionGroup = optionGroup, OptionName = option };
            this.audioMetadata.Populate(entry, this.plugin.Configuration.SelectedModDirectory, this.plugin.Penumbra);
            this.plugin.Configuration.Playlist.Add(entry);
            added++;
        }

        if (this.plugin.Configuration.CurrentIndex < 0 && this.plugin.Configuration.Playlist.Count > 0)
            this.plugin.Configuration.CurrentIndex = 0;

        if (added > 0)
            this.MarkActivePlaylistModified();

        this.plugin.Save();
        this.Status = added == 0
            ? "Group is already in the playlist."
            : $"Added {added} tracks from {optionGroup}.{this.ConditionalGroupSuffix(optionGroup)}";
    }



    public void ClearPlaylist()
    {
        if (!this.ResetActiveTrack("Stopped current playlist.", false))
            return;

        this.shuffleHistory.Clear();
        this.plugin.Configuration.Playlist.Clear();
        this.plugin.Configuration.CurrentIndex = -1;
        this.ClearAppliedState();
        this.MarkActivePlaylistModified();
        this.plugin.Save();
        this.Status = "Playlist cleared.";
    }

    public bool SaveCurrentPlaylistAs(string name)
    {
        name = name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            this.Status = "Enter a playlist name first.";
            return false;
        }

        var preset = this.FindPreset(name) ?? new PlaylistPreset();

        preset.Name = name;
        preset.SelectedModDirectory = this.plugin.Configuration.SelectedModDirectory;
        preset.DualSourceMode = this.plugin.Configuration.DualSourceMode;
        preset.AnimationModDirectory = this.plugin.Configuration.AnimationModDirectory;
        preset.DefaultVisualSetName = this.plugin.Configuration.DefaultVisualSetName;
        preset.CurrentIndex = this.plugin.Configuration.CurrentIndex;
        preset.Entries = this.CloneEntries(this.plugin.Configuration.Playlist);

        try
        {
            this.plugin.PlaylistPresets.Save(preset);
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "Could not save playlist preset {Name}.", name);
            this.Status = $"Could not save playlist '{name}': {ex.Message}";
            return false;
        }

        this.plugin.Configuration.ActivePlaylistPresetName = preset.Name;
        this.plugin.Configuration.ActivePlaylistPresetModified = false;
        this.plugin.Save();
        this.Status = $"Saved playlist '{name}' ({preset.Entries.Count} tracks).";
        return true;
    }

    public bool LoadPlaylistPreset(string name)
    {
        var preset = this.FindPreset(name);
        if (preset is null)
        {
            this.Status = "Saved playlist no longer exists.";
            return false;
        }

        if (!this.ResetActiveTrack("Stopped current playlist.", false))
            return false;

        this.shuffleHistory.Clear();
        this.plugin.Configuration.SelectedModDirectory = preset.SelectedModDirectory;
        this.plugin.Configuration.DualSourceMode = preset.DualSourceMode;
        this.plugin.Configuration.AnimationModDirectory = preset.AnimationModDirectory;
        this.plugin.Configuration.DefaultVisualSetName = preset.DefaultVisualSetName;
        this.plugin.Configuration.Playlist = this.CloneEntries(preset.Entries);
        this.plugin.Configuration.CurrentIndex = this.NormalizePresetIndex(preset.CurrentIndex);
        var firstPresetGroup = this.plugin.Configuration.Playlist
            .Select(entry => entry.OptionGroup)
            .FirstOrDefault(group => !string.IsNullOrWhiteSpace(group)) ?? string.Empty;
        this.plugin.Configuration.SelectedOptionGroup = string.Empty;
        this.ClearAppliedState();
        this.audioMetadata.InvalidateCache();
        this.ReloadGroups();
        this.plugin.Configuration.SelectedOptionGroup = this.groups.TryGetValue(firstPresetGroup, out var presetGroup)
            && presetGroup.IsSingleSelection
            ? firstPresetGroup
            : string.Empty;
        this.NormalizePlaylistEntries();

        var missing = this.CountMissingPresetEntries();
        this.plugin.Configuration.ActivePlaylistPresetName = preset.Name;
        this.plugin.Configuration.ActivePlaylistPresetModified = false;
        this.plugin.Save();
        this.Status = missing == 0
            ? $"Loaded playlist '{preset.Name}' ({this.plugin.Configuration.Playlist.Count} tracks)."
            : $"Loaded playlist '{preset.Name}' ({this.plugin.Configuration.Playlist.Count} tracks, {missing} missing options).";
        return true;
    }

    public bool DeletePlaylistPreset(string name)
    {
        var preset = this.FindPreset(name);
        if (preset is null)
        {
            this.Status = "Saved playlist no longer exists.";
            return false;
        }

        try
        {
            if (!this.plugin.PlaylistPresets.Delete(name, this.plugin.Configuration.SelectedModDirectory))
            {
                this.Status = "Saved playlist no longer exists.";
                return false;
            }
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "Could not delete playlist preset {Name}.", name);
            this.Status = $"Could not delete playlist '{name}': {ex.Message}";
            return false;
        }

        if (this.IsActivePlaylistPreset(preset.Name))
        {
            this.ClearActivePlaylistPreset();
            this.plugin.Save();
        }

        this.Status = $"Deleted playlist '{preset.Name}'.";
        return true;
    }

    public bool RenamePlaylistPreset(string oldName, string newName)
    {
        newName = newName.Trim();
        if (string.IsNullOrWhiteSpace(newName))
        {
            this.Status = "Enter a new playlist name first.";
            return false;
        }

        var preset = this.FindPreset(oldName);
        if (preset is null)
        {
            this.Status = "Saved playlist no longer exists.";
            return false;
        }

        if (!string.Equals(preset.Name, newName, StringComparison.OrdinalIgnoreCase) && this.PresetExists(newName))
        {
            this.Status = $"A playlist named '{newName}' already exists.";
            return false;
        }

        try
        {
            if (!this.plugin.PlaylistPresets.Rename(oldName, newName, this.plugin.Configuration.SelectedModDirectory))
            {
                this.Status = "Saved playlist no longer exists.";
                return false;
            }
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "Could not rename playlist preset {OldName} to {NewName}.", oldName, newName);
            this.Status = $"Could not rename playlist: {ex.Message}";
            return false;
        }

        if (this.IsActivePlaylistPreset(oldName))
        {
            this.plugin.Configuration.ActivePlaylistPresetName = newName;
            this.plugin.Save();
        }

        this.Status = $"Renamed playlist to '{newName}'.";
        return true;
    }

    public void SetEstimatedSeek(double seconds)
    {
        this.plugin.Configuration.EstimatedSeekOffsetSeconds = Math.Max(0, seconds);
        this.plugin.Configuration.LastAppliedAtUtc = DateTime.UtcNow;
        this.plugin.Save();
        this.SetLocalStatus("Seek is visual-only until audio hook support.");
    }

    public void RescanPlaylistMetadata()
    {
        var playlist = this.plugin.Configuration.Playlist;
        if (playlist.Count == 0)
        {
            this.Status = "Playlist is empty.";
            return;
        }

        var modDir = this.plugin.Configuration.SelectedModDirectory;
        this.audioMetadata.InvalidateCache();
        var found = 0;
        foreach (var entry in playlist)
        {
            // Clear existing metadata so Populate always re-reads from SCD.
            entry.Duration = string.Empty;
            entry.ScdPath = string.Empty;
            entry.DurationSeconds = 0;
            entry.SampleRate = 0;
            entry.BitrateKbps = 0;

            this.audioMetadata.Populate(entry, modDir, this.plugin.Penumbra);
            if (entry.DurationSeconds > 0)
                found++;
        }

        this.MarkActivePlaylistModified();
        this.plugin.Save();
        var missing = playlist.Count - found;
        this.UpdateStatus(
            $"Rescanned {playlist.Count} tracks: {found} found, {missing} missing ({this.audioMetadata.MetadataSourceDescription}).",
            missing == 0 ? StatusNoticeSeverity.Success : StatusNoticeSeverity.Warning);
    }

    public void RescanPlaylistEntryMetadata(int index)
    {
        var playlist = this.plugin.Configuration.Playlist;
        if (index < 0 || index >= playlist.Count)
            return;

        var entry = playlist[index];
        entry.Duration = string.Empty;
        entry.ScdPath = string.Empty;
        entry.DurationSeconds = 0;
        entry.SampleRate = 0;
        entry.BitrateKbps = 0;

        this.audioMetadata.InvalidateCache();
        this.audioMetadata.Populate(
            entry,
            this.plugin.Configuration.SelectedModDirectory,
            this.plugin.Penumbra);
        this.MarkActivePlaylistModified();
        this.plugin.Save();
        var metadataFound = entry.DurationSeconds > 0;
        this.UpdateStatus(
            metadataFound
                ? $"Rescanned {entry.Label}: {PlaylistFormat.FormatDuration(entry.DurationSeconds)}, {entry.BitrateKbps} kbps, {entry.SampleRate / 1000.0:0.#} kHz."
                : $"No audio metadata found for {entry.Label}.",
            metadataFound ? StatusNoticeSeverity.Success : StatusNoticeSeverity.Warning);
    }

    public void SetStatus(string status)
        => this.Status = status;

    /// <summary>Update UI status without publishing a transient control change to chat.</summary>
    public void SetLocalStatus(string status)
        => this.UpdateStatus(status, InferStatusSeverity(status), false);

    /// <summary>Update UI status with an explicit severity without publishing it to chat.</summary>
    public void SetLocalStatus(string status, StatusNoticeSeverity severity)
        => this.UpdateStatus(status, severity, false);

    /// <summary>
    /// Publish a status with an explicit severity when wording alone would be ambiguous.
    /// </summary>
    public void SetStatus(string status, StatusNoticeSeverity severity)
        => this.UpdateStatus(status, severity);

    private void UpdateStatus(string status, StatusNoticeSeverity severity, bool publishToChat = true)
    {
        this.status = status ?? string.Empty;
        this.Notice = new StatusNotice(
            this.status,
            severity,
            DateTimeOffset.UtcNow,
            unchecked(this.Notice.Version + 1));
        if (publishToChat)
            this.plugin.EchoStatus(this.status, severity);
    }

    private static StatusNoticeSeverity InferStatusSeverity(string status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return StatusNoticeSeverity.Info;

        var message = status.Trim();
        if (StartsWithAny(
                message,
                "Error:",
                "Could not ",
                "Failed ",
                "Penumbra is not available",
                "Penumbra could not ",
                "Penumbra rejected ")
            || ContainsAny(message, "; could not ", "; failed ", " has an empty option"))
        {
            return StatusNoticeSeverity.Error;
        }

        if (StartsWithAny(
                message,
                "Choose ",
                "Enter ",
                "No ",
                "Select ",
                "That ",
                "The selected ",
                "This mod has no ",
                "Local player is not available",
                "Playlist is empty",
                "End of playlist",
                "Saved playlist no longer exists",
                "Skin did not ",
                "VFX set no longer exists")
            || ContainsAny(
                message,
                " already exists",
                " already contains",
                " does not exist",
                " no longer exists",
                " not found",
                " missing option",
                " may prevent ",
                " requires single selection",
                " visual-only"))
        {
            return StatusNoticeSeverity.Warning;
        }

        if (StartsWithAny(
                message,
                "Added ",
                "Applied ",
                "Cloned ",
                "Copied ",
                "Cropped ",
                "Deleted ",
                "Loaded ",
                "Playing ",
                "Refreshed ",
                "Removed ",
                "Renamed ",
                "Rescanned ",
                "Reset ",
                "Restored ",
                "Saved ",
                "Playlist cleared"))
        {
            return StatusNoticeSeverity.Success;
        }

        return StatusNoticeSeverity.Info;
    }

    private static bool StartsWithAny(string value, params string[] prefixes)
        => prefixes.Any(prefix => value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static bool ContainsAny(string value, params string[] fragments)
        => fragments.Any(fragment => value.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    public void MarkActivePlaylistModified()
    {
        if (string.IsNullOrWhiteSpace(this.plugin.Configuration.ActivePlaylistPresetName)
            || this.plugin.Configuration.ActivePlaylistPresetModified)
        {
            return;
        }

        this.plugin.Configuration.ActivePlaylistPresetModified = true;
        this.plugin.Save();
    }

    /// <summary>
    /// Fully release control over xivAMP's mod settings. Active playback redraws to restore
    /// the game state; stopped/paused/idle close only clears temporary ownership.
    /// Called when the UI closes or the plugin unloads.
    /// </summary>
    public void ReleaseControl()
    {
        // Best effort: releasing must never be abortable. If the mod has gone from the
        // active collection there is nothing to restore, but xivAMP's temporary settings
        // still need dropping - and the applied state still needs clearing, or every later
        // attempt retries the same failure and republishes the same error.
        if (this.HasActivePlayback())
            this.ResetActiveTrack(
                "Stopped - released mod control.",
                true,
                this.plugin.Configuration.RedrawAfterApply,
                bestEffort: true);
        else
            this.ReleaseInactiveControl("Stopped - released mod control.");

        this.plugin.Save();
    }

    private void ClearActivePlaylistPreset()
    {
        this.plugin.Configuration.ActivePlaylistPresetName = string.Empty;
        this.plugin.Configuration.ActivePlaylistPresetModified = false;
    }

    private bool IsActivePlaylistPreset(string name)
        => string.Equals(
            this.plugin.Configuration.ActivePlaylistPresetName.Trim(),
            name.Trim(),
            StringComparison.OrdinalIgnoreCase);

    private void EnsureDataLoaded()
    {
        if (this.dataLoaded)
            return;

        this.ReloadPenumbraData();
    }

    private void ReloadGroups()
    {
        var groupsResult = this.plugin.Penumbra.GetAvailableSettings(this.plugin.Configuration.SelectedModDirectory);
        if (!groupsResult.Success || groupsResult.Value is null)
        {
            this.Status = groupsResult.Error;
            this.groups = new Dictionary<string, PenumbraOptionGroup>();
            return;
        }

        this.groups = groupsResult.Value;
        var supportedGroups = this.groups.Values.Count(group => group.IsSingleSelection);
        this.Status = this.groups.Count == 0
            ? string.IsNullOrWhiteSpace(this.plugin.Configuration.SelectedModDirectory)
                ? "Choose a Penumbra mod."
                : "The selected mod has no option groups."
            : supportedGroups == 0
                ? "This mod has no single-selection music groups."
                : $"Penumbra options loaded ({supportedGroups} music groups).";

        if (!string.IsNullOrWhiteSpace(this.plugin.Configuration.SelectedOptionGroup)
            && !this.groups.ContainsKey(this.plugin.Configuration.SelectedOptionGroup))
        {
            this.plugin.Configuration.SelectedOptionGroup = string.Empty;
            this.plugin.Configuration.Playlist.Clear();
            this.plugin.Configuration.CurrentIndex = -1;
            this.ClearAppliedState();
            this.plugin.Save();
            this.Status = "Selected option group no longer exists.";
        }
        else if (!string.IsNullOrWhiteSpace(this.plugin.Configuration.SelectedOptionGroup)
                 && !this.groups[this.plugin.Configuration.SelectedOptionGroup].IsSingleSelection)
        {
            this.Status = "The selected group is not a single-selection music group.";
        }
    }

    private bool HasActivePlayback()
        => !this.plugin.Configuration.IsPaused
            && !this.plugin.Configuration.IsStopped
            && !string.IsNullOrWhiteSpace(this.plugin.Configuration.LastAppliedOptionName)
            && this.plugin.Configuration.LastAppliedAtUtc != default;

    private void ReleaseInactiveControl(string successStatus)
    {
        this.StopPlaybackEmotes();
        this.ClearAppliedState();
        this.plugin.Configuration.IsStopped = false;

        var player = this.objectTable.LocalPlayer;
        if (player is null)
        {
            this.Status = successStatus;
            return;
        }

        var result = this.plugin.Penumbra.ClearTemporaryPlayerSettings((int)player.ObjectIndex, redraw: false);
        this.Status = result.Success ? successStatus : result.Error;
    }

    /// <param name="bestEffort">
    /// When true, a failure to restore the group's default option does not abort: the
    /// temporary settings are cleared anyway and the applied state is always reset. Used by
    /// release paths, where refusing to finish leaves xivAMP owning settings forever.
    /// </param>
    private bool ResetActiveTrack(
        string successStatus,
        bool clearTemporaryAfterDefault,
        bool redraw = true,
        bool bestEffort = false)
    {
        // Releasing/clearing playback - the emote may fire again on the next play.
        this.StopPlaybackEmotes();

        var previousMod = this.plugin.Configuration.SelectedModDirectory;
        var previousGroup = !string.IsNullOrWhiteSpace(this.plugin.Configuration.LastAppliedOptionGroup)
            ? this.plugin.Configuration.LastAppliedOptionGroup
            : this.plugin.Configuration.SelectedOptionGroup;
        var defaultOption = this.DefaultOptionForGroup(previousGroup);
        var player = this.objectTable.LocalPlayer;
        if (player is null)
        {
            this.ClearAppliedState();
            this.Status = successStatus;
            return true;
        }

        var appliedDefault = false;
        if (!string.IsNullOrWhiteSpace(previousMod)
            && !string.IsNullOrWhiteSpace(previousGroup)
            && !string.IsNullOrWhiteSpace(defaultOption))
        {
            if (!clearTemporaryAfterDefault)
            {
                var clear = this.plugin.Penumbra.ClearTemporaryPlayerSettings((int)player.ObjectIndex, redraw: false);
                if (!clear.Success && !bestEffort)
                {
                    this.Status = clear.Error;
                    return false;
                }
            }

            var defaultRedraw = redraw && !clearTemporaryAfterDefault;
            var defaultResult = this.plugin.Penumbra.ApplyTrack(
                (int)player.ObjectIndex,
                previousMod,
                previousGroup,
                defaultOption,
                this.plugin.Configuration.UseTemporarySettings,
                defaultRedraw);
            if (!defaultResult.Success)
            {
                this.Status = defaultResult.Error;
                if (!bestEffort)
                    return false;
            }
            else
            {
                appliedDefault = true;
            }
        }

        if (appliedDefault && !clearTemporaryAfterDefault)
        {
            this.ClearAppliedState();
            this.Status = successStatus;
            return true;
        }

        var result = this.plugin.Penumbra.ClearTemporaryPlayerSettings(
            (int)player.ObjectIndex,
            redraw);
        if (result.Success || bestEffort)
            this.ClearAppliedState();

        this.Status = result.Success ? successStatus : result.Error;
        return result.Success || bestEffort;
    }

    private string DefaultOptionForGroup(string group)
        => !string.IsNullOrWhiteSpace(group)
            && this.groups.TryGetValue(group, out var optionGroup)
            && optionGroup.IsSingleSelection
            && optionGroup.Options.Length > 0
            ? optionGroup.Options[0]
            : string.Empty;

    private bool ApplyDefaultOption(
        bool preserveCurrentIndex,
        bool paused,
        string status,
        StatusNoticeSeverity severity)
    {
        // Playback is stopping/pausing - allow the emote to fire again on the next play.
        this.StopPlaybackEmotes();

        var currentEntry = this.CurrentEntry();
        var optionGroup = !string.IsNullOrWhiteSpace(currentEntry?.OptionGroup)
            ? currentEntry.OptionGroup
            : this.plugin.Configuration.SelectedOptionGroup;
        var player = this.objectTable.LocalPlayer;
        if (player is null)
        {
            this.Status = "Local player is not available.";
            return false;
        }

        var defaultOption = this.DefaultOptionForGroup(optionGroup);
        var originalIndex = this.plugin.Configuration.CurrentIndex;

        // Swap to the group's default/"off" option to silence the music. If no default
        // option can be resolved (e.g. the mod's option groups aren't loaded), fall back
        // to clearing xivAMP's temporary Penumbra settings so the music still stops.
        Result result;
        if (string.IsNullOrWhiteSpace(defaultOption))
        {
            result = this.plugin.Penumbra.ClearTemporaryPlayerSettings((int)player.ObjectIndex, this.plugin.Configuration.RedrawAfterApply);
        }
        else
        {
            // Only the music groups are reset. Clearing every temporary setting here would
            // also drop the applied VFX set, which lives under the same temporary key, and
            // nothing would put it back - Penumbra merges per group, so selecting the off
            // option is enough to silence the music on its own.
            var selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // A track from a different group may still be applied; park that group too, or
            // it would keep playing underneath the off option.
            var previousGroup = this.plugin.Configuration.LastAppliedOptionGroup;
            if (!string.IsNullOrWhiteSpace(previousGroup)
                && !string.Equals(previousGroup, optionGroup, StringComparison.OrdinalIgnoreCase))
            {
                var previousDefault = this.DefaultOptionForGroup(previousGroup);
                if (!string.IsNullOrWhiteSpace(previousDefault))
                    selections[previousGroup] = previousDefault;
            }

            selections[optionGroup] = defaultOption;

            result = this.plugin.Penumbra.ApplyOptions(
                (int)player.ObjectIndex,
                this.plugin.Configuration.SelectedModDirectory,
                selections,
                this.plugin.Configuration.UseTemporarySettings,
                this.plugin.Configuration.RedrawAfterApply,
                "off option");
        }

        if (!result.Success)
        {
            this.Status = result.Error;
            return false;
        }

        if (preserveCurrentIndex)
        {
            this.plugin.Configuration.CurrentIndex = originalIndex;
        }
        else
        {
            var defaultIndex = this.plugin.Configuration.Playlist.FindIndex(entry =>
                this.IsEntryIdentity(entry, optionGroup, defaultOption));
            this.plugin.Configuration.CurrentIndex = defaultIndex >= 0 ? defaultIndex : this.plugin.Configuration.CurrentIndex;
        }

        this.plugin.Configuration.LastAppliedOptionGroup = string.Empty;
        this.plugin.Configuration.LastAppliedOptionName = string.Empty;
        this.plugin.Configuration.LastAppliedAtUtc = default;
        this.plugin.Configuration.EstimatedSeekOffsetSeconds = 0;
        this.plugin.Configuration.IsPaused = paused;
        this.plugin.Configuration.IsStopped = false;
        this.plugin.Save();
        this.UpdateStatus(status, severity);
        return true;
    }

    /// <summary>
    /// Release xivAMP's claim on the playback emote so the next play can fire one again.
    /// </summary>
    /// <remarks>
    /// This deliberately does not cancel the emote in-game. The only cancel a plugin can
    /// reach (Character::SetMode) writes local state without telling the server, so every
    /// other client keeps rendering the loop - and worse, the game then never sends its own
    /// cancel when the player moves, because from the client's point of view there is
    /// nothing left to cancel. Stop and pause silence the music through the Penumbra option
    /// swap; the emote ends the way any emote ends, when the player moves.
    /// </remarks>
    private void StopPlaybackEmotes()
        => this.emoteActive = false;

    private void ClearAppliedState()
    {
        this.plugin.Configuration.LastAppliedOptionGroup = string.Empty;
        this.plugin.Configuration.LastAppliedOptionName = string.Empty;
        this.plugin.Configuration.LastAppliedAtUtc = default;
        this.plugin.Configuration.EstimatedSeekOffsetSeconds = 0;
        this.plugin.Configuration.IsPaused = false;
    }

    private void BuildPlaylistFromGroup(string group)
    {
        if (!this.TryGetMusicGroup(group, out var optionGroup))
            return;

        var options = optionGroup.Options;

        this.shuffleHistory.Clear();

        var previousEntries = new Dictionary<string, PlaylistEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in this.plugin.Configuration.Playlist)
        {
            var key = EntryKey(entry.OptionGroup, entry.OptionName);
            if (string.IsNullOrWhiteSpace(entry.OptionName) || previousEntries.ContainsKey(key))
                continue;

            previousEntries[key] = entry;
        }

        this.plugin.Configuration.Playlist = options
            .Select(option =>
            {
                var hasPrevious = previousEntries.TryGetValue(EntryKey(group, option), out var previous);
                return new PlaylistEntry
                {
                    OptionGroup = group,
                    OptionName = option,
                    DisplayName = hasPrevious ? previous!.DisplayName : string.Empty,
                    Duration = hasPrevious ? previous!.Duration : string.Empty,
                    DurationSeconds = hasPrevious ? previous!.DurationSeconds : 0,
                    BitrateKbps = hasPrevious ? previous!.BitrateKbps : 0,
                    SampleRate = hasPrevious ? previous!.SampleRate : 0,
                    ScdPath = hasPrevious ? previous!.ScdPath : string.Empty,
                    VisualSetName = hasPrevious ? previous!.VisualSetName : string.Empty,
                };
            })
            .ToList();
        foreach (var entry in this.plugin.Configuration.Playlist)
            this.audioMetadata.Populate(entry, this.plugin.Configuration.SelectedModDirectory, this.plugin.Penumbra);

        this.plugin.Configuration.CurrentIndex = this.plugin.Configuration.Playlist.Count > 0 ? 0 : -1;
        this.Status = $"Loaded {this.plugin.Configuration.Playlist.Count} playlist entries.{this.ConditionalGroupSuffix(group)}";
    }

    private bool ResetPreviousGroupIfNeeded(string targetGroup)
    {
        var previousGroup = this.plugin.Configuration.LastAppliedOptionGroup;
        if (string.IsNullOrWhiteSpace(previousGroup)
            || string.IsNullOrWhiteSpace(targetGroup)
            || string.Equals(previousGroup, targetGroup, StringComparison.OrdinalIgnoreCase))
            return true;

        var defaultOption = this.DefaultOptionForGroup(previousGroup);
        if (string.IsNullOrWhiteSpace(defaultOption))
            return true;

        var player = this.objectTable.LocalPlayer;
        if (player is null)
        {
            this.Status = "Local player is not available.";
            return false;
        }

        var reset = this.plugin.Penumbra.ApplyTrack(
            (int)player.ObjectIndex,
            this.plugin.Configuration.SelectedModDirectory,
            previousGroup,
            defaultOption,
            this.plugin.Configuration.UseTemporarySettings,
            false);
        if (reset.Success)
            return true;

        this.Status = reset.Error;
        return false;
    }

    private void NormalizePlaylistEntries()
    {
        var changed = false;
        foreach (var entry in this.plugin.Configuration.Playlist)
        {
            if (!string.IsNullOrWhiteSpace(entry.OptionGroup))
                continue;

            entry.OptionGroup = this.plugin.Configuration.SelectedOptionGroup;
            changed = true;
        }

        if (string.IsNullOrWhiteSpace(this.plugin.Configuration.LastAppliedOptionGroup)
            && !string.IsNullOrWhiteSpace(this.plugin.Configuration.LastAppliedOptionName))
        {
            this.plugin.Configuration.LastAppliedOptionGroup = this.plugin.Configuration.SelectedOptionGroup;
            changed = true;
        }

        if (changed)
            this.plugin.Save();
    }

    private PlaylistPreset? FindPreset(string name)
        => this.plugin.PlaylistPresets.Find(name, this.plugin.Configuration.SelectedModDirectory);

    private List<PlaylistEntry> CloneEntries(IEnumerable<PlaylistEntry> entries)
        => entries.Select(CloneEntry).ToList();

    private static PlaylistEntry CloneEntry(PlaylistEntry entry)
        => new()
        {
            OptionGroup = entry.OptionGroup,
            OptionName = entry.OptionName,
            DisplayName = entry.DisplayName,
            Duration = entry.Duration,
            DurationSeconds = entry.DurationSeconds,
            SampleRate = entry.SampleRate,
            BitrateKbps = entry.BitrateKbps,
            ScdPath = entry.ScdPath,
            VisualSetName = entry.VisualSetName,
        };

    private int NormalizePresetIndex(int index)
    {
        var playlist = this.plugin.Configuration.Playlist;
        if (playlist.Count == 0)
            return -1;

        return index >= 0 && index < playlist.Count ? index : 0;
    }

    private int CountMissingPresetEntries()
    {
        var missing = 0;
        foreach (var entry in this.plugin.Configuration.Playlist)
        {
            if (string.IsNullOrWhiteSpace(entry.OptionGroup)
                || string.IsNullOrWhiteSpace(entry.OptionName)
                || !this.groups.TryGetValue(entry.OptionGroup, out var group)
                || !group.IsSingleSelection
                || !group.Options.Contains(entry.OptionName, StringComparer.OrdinalIgnoreCase))
            {
                missing++;
            }
        }

        return missing;
    }

    private bool TryGetMusicGroup(string groupName, out PenumbraOptionGroup group)
    {
        this.EnsureDataLoaded();
        group = default;
        if (string.IsNullOrWhiteSpace(groupName) || !this.groups.TryGetValue(groupName, out group))
        {
            this.Status = "Choose an available option group first.";
            return false;
        }

        if (group.IsSingleSelection)
            return true;

        this.Status = $"'{group.Name}' is a {group.Type} group; xivAMP music requires single selection.";
        return false;
    }

    private string ConditionalGroupSuffix(string groupName)
        => this.audioMetadata.HasConditions(groupName)
            ? " Penumbra conditions may control whether some options apply."
            : string.Empty;

    private string VisualSetModDirectory(VisualSet set)
        => !string.IsNullOrWhiteSpace(set.ModDirectory)
            ? set.ModDirectory
            : this.EmoteSourceModDirectory;

    private bool IsEntryIdentity(PlaylistEntry entry, string optionGroup, string optionName)
        => PlaylistFormat.IsEntryIdentity(entry, optionGroup, optionName);

    private static string EntryKey(string optionGroup, string optionName)
        => PlaylistFormat.EntryKey(optionGroup, optionName); // legacy: $"{optionGroup}\u001F{optionName}";
}
