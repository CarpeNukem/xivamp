using System.Numerics;
using System.Reflection;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using StbImageSharp;
using xivAMP.Services;
using xivAMP.Skin;

namespace xivAMP.Windows;

public sealed class SetupPopup : IDisposable
{
    private const string SkinMuseumUrl = "https://skins.webamp.org/";
    private static float ButtonHeight => 20 * SkinnedPanel.Scale;
    private static float RowGap => 5 * SkinnedPanel.Scale;
    internal const float SetupColumnTargetWidth = 460;
    internal const float VfxColumnTargetWidth = 460;
    private static readonly Vector2 PresetConfirmSize = new(420, 160);
    private static readonly Vector2 SourceConfirmSize = new(440, 210);
    private static readonly Vector2 VisualSetConfirmSize = new(430, 170);

    private readonly Plugin plugin;
    private readonly XivAmpController controller;
    private readonly FileDialogManager fileDialogManager;
    private ContactLogo? nRootLogo;
    private ContactLogo? koFiLogo;
    private bool contactLogosLoaded;
    private string modFilter = string.Empty;
    private string animationModFilter = string.Empty;
    private string selectedPresetName = string.Empty;
    private string presetNameBuffer = string.Empty;
    private string renamePresetBuffer = string.Empty;
    private string pendingPresetName = string.Empty;
    private string pendingLoadPresetName = string.Empty;
    private SettingsPage settingsPage = SettingsPage.Sources;
    private PendingSourceChange? pendingSourceChange;
    private bool openSourceChangeConfirmation;
    private string changedItemsModDir = string.Empty;
    private IReadOnlyList<ChangedItem> changedItems = Array.Empty<ChangedItem>();
    private string changedItemsError = string.Empty;
    private string selectedVisualSetName = string.Empty;
    private string visualSetNameBuffer = string.Empty;
    private string visualOptionFilter = string.Empty;
    private string pendingResetVisualSetName = string.Empty;
    private string pendingDeleteVisualSetName = string.Empty;
    private bool creatingVisualSet;
    private bool focusVisualSetName;
    private bool showOnlyOverriddenVisualGroups;
    private float setupColumnLeft = float.NaN;
    private float setupColumnWidth;
    private float vfxColumnLeft = float.NaN;
    private float vfxColumnWidth;
    private string visualGroupsModDir = string.Empty;
    private IReadOnlyDictionary<string, PenumbraOptionGroup> visualGroups = new Dictionary<string, PenumbraOptionGroup>();
    private string visualGroupsError = string.Empty;

    public SetupPopup(Plugin plugin, XivAmpController controller, FileDialogManager fileDialogManager)
    {
        this.plugin = plugin;
        this.controller = controller;
        this.fileDialogManager = fileDialogManager;
    }

    public void DrawSettings()
    {
        var columnWidth = this.BeginSetupColumn();
        switch (this.settingsPage)
        {
            case SettingsPage.General:
                this.DrawGeneralSettings(columnWidth);
                break;
            case SettingsPage.Playback:
                this.DrawPlaybackSettings(columnWidth);
                break;
            case SettingsPage.Sources:
                this.DrawSourcesSettings(columnWidth);
                break;
            case SettingsPage.PlaylistVfx:
                this.DrawPlaylistVfxSettings(columnWidth);
                break;
        }

        this.DrawSourceChangeConfirmation();
    }

    public void DrawSettingsNavigation()
    {
        var columnWidth = this.BeginSetupColumn();
        this.DrawSettingsTabs(columnWidth);
    }

    public string SettingsScrollId => $"##settings_body_{(int)this.settingsPage}";

    public void SelectPlaylistSettings()
        => this.settingsPage = SettingsPage.PlaylistVfx;

    public void ConfigureSettingsLayout(float left, float width)
    {
        this.setupColumnLeft = left;
        this.setupColumnWidth = MathF.Max(1, width);
    }

    public void ConfigureVfxLayout(float left, float width)
    {
        this.vfxColumnLeft = left;
        this.vfxColumnWidth = MathF.Max(1, width);
    }

    public void DrawVfxSets()
    {
        var cursor = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(cursor + new Vector2(0, 7 * SkinnedPanel.Scale));

        var columnWidth = this.BeginVfxColumn();
        this.DrawVisualSetLibrary(columnWidth);
    }

    public void Dispose()
    {
        this.nRootLogo?.Dispose();
        this.koFiLogo?.Dispose();
    }

    private float BeginSetupColumn()
    {
        if (!float.IsNaN(this.setupColumnLeft) && this.setupColumnWidth > 0)
        {
            var cursor = ImGui.GetCursorScreenPos();
            ImGui.SetCursorScreenPos(new Vector2(this.setupColumnLeft, cursor.Y));
            return this.setupColumnWidth;
        }

        var columnWidth = MathF.Min(SetupColumnTargetWidth * SkinnedPanel.Scale, MathF.Max(1, ImGui.GetContentRegionAvail().X));
        CenterCurrentContent(columnWidth);
        return columnWidth;
    }

    private void DrawSettingsTabs(float columnWidth)
    {
        string[] labels = ["GENERAL", "PLAYBACK", "SOURCES", "PLAYLIST/VFX"];
        var availableWidth = MathF.Max(4, columnWidth - (RowGap * 3));
        var preferredWidths = labels.Select(label => ImGui.CalcTextSize(label).X + 16 * SkinnedPanel.Scale).ToArray();
        var preferredTotal = preferredWidths.Sum();
        var extraPerTab = MathF.Max(0, availableWidth - preferredTotal) / labels.Length;
        var scale = preferredTotal > availableWidth ? availableWidth / preferredTotal : 1;
        var tabWidths = preferredWidths.Select(width => (width * scale) + extraPerTab).ToArray();
        tabWidths[^1] = availableWidth - tabWidths.Take(tabWidths.Length - 1).Sum();

        this.DrawSettingsTab("##settings_general", labels[0], SettingsPage.General, tabWidths[0]);
        SkinnedPanel.SameRow(RowGap);
        this.DrawSettingsTab("##settings_playback", labels[1], SettingsPage.Playback, tabWidths[1]);
        SkinnedPanel.SameRow(RowGap);
        this.DrawSettingsTab("##settings_sources", labels[2], SettingsPage.Sources, tabWidths[2]);
        SkinnedPanel.SameRow(RowGap);
        this.DrawSettingsTab("##settings_playlist_vfx", labels[3], SettingsPage.PlaylistVfx, tabWidths[3]);
    }

    private void DrawSettingsTab(string id, string label, SettingsPage page, float width)
    {
        if (SkinnedPanel.Button(
                this.plugin.CurrentSkin,
                id,
                label,
                new Vector2(width, ButtonHeight),
                this.settingsPage == page))
        {
            this.settingsPage = page;
        }
    }

    private void DrawGeneralSettings(float columnWidth)
    {
        this.Section("skin", columnWidth);
        this.BeginSetupColumn();
        var skinName = string.IsNullOrWhiteSpace(this.plugin.Configuration.SelectedSkinPath)
            ? "Built-in default"
            : Path.GetFileNameWithoutExtension(this.plugin.Configuration.SelectedSkinPath);
        ImGui.TextUnformatted(skinName);
        if (ImGui.IsItemHovered() && !string.IsNullOrWhiteSpace(this.plugin.Configuration.SelectedSkinPath))
            ImGui.SetTooltip(this.plugin.Configuration.SelectedSkinPath);

        this.BeginSetupColumn();
        var skinActionWidth = (columnWidth - (RowGap * 2)) / 3;
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##load_skin", "LOAD SKIN", new Vector2(skinActionWidth, ButtonHeight)))
            this.fileDialogManager.OpenFileDialog("Choose Winamp skin", "Winamp skin{.wsz},.*", this.OnSkinSelected);

        SkinnedPanel.SameRow(RowGap);
        var usingCustomSkin = !string.IsNullOrWhiteSpace(this.plugin.Configuration.SelectedSkinPath);
        ImGui.BeginDisabled(!usingCustomSkin);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##clear_skin", "USE DEFAULT", new Vector2(skinActionWidth, ButtonHeight)))
        {
            this.plugin.Configuration.SelectedSkinPath = string.Empty;
            this.plugin.Save();
            this.plugin.LoadConfiguredSkin();
            this.controller.SetLocalStatus("Restored the built-in skin.", StatusNoticeSeverity.Success);
        }

        ImGui.EndDisabled();
        SkinnedPanel.SameRow(RowGap);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##browse_skins", "BROWSE SKINS", new Vector2(skinActionWidth, ButtonHeight)))
            Dalamud.Utility.Util.OpenLink(SkinMuseumUrl);

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(SkinMuseumUrl);

        this.Section("interface", columnWidth);
        if (this.DrawFullWidthToggle(
                "##keep_ui",
                "KEEP WINDOWS VISIBLE WITH HUD HIDDEN",
                this.plugin.Configuration.KeepUiWhenHudHidden,
                columnWidth,
                "Keep xivAMP visible when the game HUD is hidden, including screenshot mode."))
        {
            this.plugin.Configuration.KeepUiWhenHudHidden = !this.plugin.Configuration.KeepUiWhenHudHidden;
            this.plugin.Save();
            this.plugin.ApplyUiHidePreference();
            this.controller.SetLocalStatus(
                this.plugin.Configuration.KeepUiWhenHudHidden
                    ? "xivAMP will stay visible when the HUD is hidden."
                    : "xivAMP will hide with the game HUD.");
        }

        if (this.DrawFullWidthToggle(
                "##show_hover_hints",
                "SHOW PLAYER AND PLAYLIST HOVER HINTS",
                this.plugin.Configuration.ShowHoverHints,
                columnWidth,
                "Show short explanations when hovering player and playlist controls"))
        {
            this.plugin.Configuration.ShowHoverHints = !this.plugin.Configuration.ShowHoverHints;
            this.plugin.Save();
            this.controller.SetLocalStatus(this.plugin.Configuration.ShowHoverHints ? "Hover hints on" : "Hover hints off");
        }

        if (this.DrawFullWidthToggle(
                "##echo_status_messages",
                "SHOW STATUS MESSAGES IN DALAMUD CHAT",
                this.plugin.Configuration.ShowStatusMessagesInEchoChat,
                columnWidth,
                "Also show xivAMP status updates through Dalamud's configured chat channel"))
        {
            this.plugin.Configuration.ShowStatusMessagesInEchoChat =
                !this.plugin.Configuration.ShowStatusMessagesInEchoChat;
            this.plugin.Save();
            this.controller.SetLocalStatus(
                this.plugin.Configuration.ShowStatusMessagesInEchoChat
                    ? "Dalamud chat status messages on"
                    : "Dalamud chat status messages off");
        }

        var config = this.plugin.Configuration;
        var toggleSize = new Vector2((columnWidth - 2 * RowGap) / 3, ButtonHeight);
        this.BeginSetupColumn();
        var hideBpm = this.DrawTrackNameTagToggle("BPM", TrackNameTags.Bpm, toggleSize);
        SkinnedPanel.SameRow(RowGap);
        var hideKey = this.DrawTrackNameTagToggle("KEY", TrackNameTags.Key, toggleSize);
        SkinnedPanel.SameRow(RowGap);
        var hideLength = this.DrawTrackNameTagToggle("LENGTH", TrackNameTags.Length, toggleSize);
        var hiddenTags = hideBpm | hideKey | hideLength;
        if (hiddenTags != config.HiddenTrackNameTags)
        {
            config.HiddenTrackNameTags = hiddenTags;
            PlaylistFormat.HiddenTrackNameTags = hiddenTags;
            this.plugin.Save();
        }

        var doubleSize = this.plugin.Configuration.SkinScale >= 1.5f;
        if (this.DrawFullWidthToggle(
                "##double_player_size",
                "DOUBLE PLAYER AND PLAYLIST SIZE",
                doubleSize,
                columnWidth,
                "Render the player and playlist at a pixel-crisp 2x size."))
        {
            this.plugin.Configuration.SkinScale = doubleSize ? 1.0f : 2.0f;
            this.plugin.Save();
            this.plugin.LoadConfiguredSkin();
            this.controller.SetLocalStatus(doubleSize ? "Player size restored to 1x." : "Player size changed to 2x.");
        }

        var doubleOtherWindows = this.plugin.Configuration.DoubleOtherWindowSizes;
        if (this.DrawFullWidthToggle(
                "##double_other_window_sizes",
                "DOUBLE ALL OTHER WINDOW SIZES",
                doubleOtherWindows,
                columnWidth,
                "Double the text, controls, and frame in Settings, the editor, and other xivAMP windows."))
        {
            this.plugin.Configuration.DoubleOtherWindowSizes = !doubleOtherWindows;
            this.plugin.Save();
            this.controller.SetLocalStatus(doubleOtherWindows ? "Other window sizes restored to 1x." : "Other window sizes changed to 2x.");
        }

        // Same column setup the toggles above use, so the row lines up with them.
        this.BeginSetupColumn();
        if (SkinnedPanel.Button(
                this.plugin.CurrentSkin,
                "##reset_window_positions",
                "RESET WINDOW POSITIONS",
                new Vector2(columnWidth, ButtonHeight)))
        {
            this.plugin.ResetWindowPositions();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Recentre the player and re-dock the playlist.\n\nAlso available as /xivamp reset.");

        this.BeginSetupColumn();
        var library = this.DrawPlaylistTabToggle("LIBRARY", config.ShowPlaylistLibrary, toggleSize);
        SkinnedPanel.SameRow(RowGap);
        var queue = this.DrawPlaylistTabToggle("QUEUE", config.ShowPlaylistQueue, toggleSize);
        SkinnedPanel.SameRow(RowGap);
        var history = this.DrawPlaylistTabToggle("HISTORY", config.ShowPlaylistHistory, toggleSize);
        if ((library, queue, history) != (config.ShowPlaylistLibrary, config.ShowPlaylistQueue, config.ShowPlaylistHistory))
        {
            config.ShowPlaylistLibrary = library;
            config.ShowPlaylistQueue = queue;
            config.ShowPlaylistHistory = history;
            this.plugin.PlaylistWindow.RefreshTabVisibility();
            this.plugin.Save();
        }
    }

    private TrackNameTags DrawTrackNameTagToggle(string label, TrackNameTags tag, Vector2 size)
    {
        var hidden = (this.plugin.Configuration.HiddenTrackNameTags & tag) != 0;
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, $"##hide_tag_{label}", $"HIDE {label}", size, hidden))
            hidden = !hidden;

        if (ImGui.IsItemHovered())
        {
            var tagName = tag switch
            {
                TrackNameTags.Key => "musical key and Camelot",
                TrackNameTags.Length => "length",
                _ => label,
            };
            ImGui.SetTooltip($"{(hidden ? "Show" : "Hide")} {tagName} tags in track names.");
        }

        return hidden ? tag : TrackNameTags.None;
    }

    private bool DrawPlaylistTabToggle(string label, bool visible, Vector2 size)
    {
        var clicked = SkinnedPanel.Button(this.plugin.CurrentSkin, $"##playlist_tab_{label}", label, size, visible);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"{(visible ? "Hide" : "Show")} the {label.ToLowerInvariant()} tab in the playlist.");

        return clicked ? !visible : visible;
    }

    public void DrawSettingsFooter(Vector2 position, float width)
    {
        this.EnsureContactLogosLoaded();

        if (WindowStatusFooter.IsVisible(this.controller.Notice))
        {
            WindowStatusFooter.Draw(
                this.plugin.CurrentSkin,
                "##settings_status",
                this.controller.Notice,
                position,
                width);
            return;
        }

        var nRootSize = (this.nRootLogo?.Size ?? Vector2.Zero) * SkinnedPanel.Scale;
        var koFiSize = (this.koFiLogo?.Size ?? Vector2.Zero) * SkinnedPanel.Scale;
        var hasBoth = this.nRootLogo is not null && this.koFiLogo is not null;
        var brandWidth = nRootSize.X + koFiSize.X + (hasBoth ? RowGap : 0);

        var drawList = ImGui.GetWindowDrawList();
        drawList.AddLine(position, position + new Vector2(width, 0), ImGui.GetColorU32(this.plugin.CurrentSkin.GenColors.Divider));
        if (brandWidth <= 0)
            return;

        var brandLeft = position.X + width - brandWidth;
        if (this.nRootLogo is not null)
        {
            var nRootPosition = new Vector2(
                brandLeft,
                position.Y + MathF.Max(0, (WindowStatusFooter.Height - nRootSize.Y) * 0.5f));
            this.DrawContactLogo(
                "##settings_nroot",
                this.nRootLogo,
                nRootPosition,
                Plugin.DiscordUrl,
                "Join the //n_root Discord");
        }

        if (this.koFiLogo is not null)
        {
            var koFiPosition = new Vector2(
                position.X + width - koFiSize.X,
                position.Y + MathF.Max(0, (WindowStatusFooter.Height - koFiSize.Y) * 0.5f));
            this.DrawContactLogo(
                "##settings_kofi",
                this.koFiLogo,
                koFiPosition,
                Plugin.KoFiUrl,
                "Support CarpeNukem on Ko-fi");
        }
    }

    private void DrawPlaybackSettings(float columnWidth)
    {
        this.Section("applying tracks", columnWidth);
        if (this.DrawFullWidthToggle(
                "##temporary_settings",
                "USE TEMPORARY PENUMBRA SETTINGS",
                this.plugin.Configuration.UseTemporarySettings,
                columnWidth,
                "Recommended. xivAMP's changes are released cleanly without rewriting your saved Penumbra settings."))
        {
            this.plugin.Configuration.UseTemporarySettings = !this.plugin.Configuration.UseTemporarySettings;
            this.plugin.Save();
            this.controller.SetLocalStatus(
                this.plugin.Configuration.UseTemporarySettings
                    ? "Temporary Penumbra settings enabled."
                    : "Persistent Penumbra settings enabled.",
                this.plugin.Configuration.UseTemporarySettings ? StatusNoticeSeverity.Success : StatusNoticeSeverity.Warning);
        }

        if (this.DrawFullWidthToggle(
                "##redraw_after_apply",
                "REDRAW AFTER TRACK CHANGES",
                this.plugin.Configuration.RedrawAfterApply,
                columnWidth,
                "Recommended when the mod includes visual changes. Redraws your character after each applied track."))
        {
            this.plugin.Configuration.RedrawAfterApply = !this.plugin.Configuration.RedrawAfterApply;
            this.plugin.Save();
            this.controller.SetLocalStatus(
                this.plugin.Configuration.RedrawAfterApply
                    ? "Character redraw enabled."
                    : "Character redraw disabled; some visual changes may not appear.",
                this.plugin.Configuration.RedrawAfterApply ? StatusNoticeSeverity.Success : StatusNoticeSeverity.Warning);
        }

        this.Section("playback behavior", columnWidth);
        if (this.DrawFullWidthToggle(
                "##stop_on_movement",
                "STOP WHEN YOUR CHARACTER MOVES",
                this.plugin.Configuration.StopPlaybackOnMovement,
                columnWidth,
                "While a track is playing, moving your character presses STOP automatically. Paused and stopped playback are ignored."))
        {
            this.plugin.Configuration.StopPlaybackOnMovement = !this.plugin.Configuration.StopPlaybackOnMovement;
            this.plugin.Save();
            this.controller.SetLocalStatus(
                this.plugin.Configuration.StopPlaybackOnMovement
                    ? "Movement stop enabled."
                    : "Movement stop disabled.",
                this.plugin.Configuration.StopPlaybackOnMovement ? StatusNoticeSeverity.Success : StatusNoticeSeverity.Info);
        }

        this.Section("track timing", columnWidth);
        this.BeginSetupColumn();
        ImGui.TextUnformatted("Delay before the next track");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Holds the current track after its estimated end so Penumbra or sync tools have time to receive the next change.");

        this.BeginSetupColumn();
        var gap = (float)this.plugin.Configuration.TrackGapSeconds;
        ImGui.SetNextItemWidth(columnWidth);
        if (ImGui.SliderFloat("##trackgap", ref gap, 0f, 10f, "%.1f seconds"))
        {
            this.plugin.Configuration.TrackGapSeconds = Math.Clamp(gap, 0f, 10f);
            this.plugin.Save();
        }
    }

    private void DrawSourcesSettings(float columnWidth)
    {
        this.Section("mod sources", columnWidth);
        var dual = this.plugin.Configuration.DualSourceMode;
        if (this.DrawFullWidthToggle(
                "##dual_source_mode",
                "USE A SEPARATE VFX / ANIMATION MOD",
                dual,
                columnWidth,
                "Music comes from the first mod. VFX, animation options and emotes come from the second."))
        {
            this.RequestDualSourceModeChange(!dual);
        }

        this.BeginSetupColumn();
        ImGui.TextUnformatted("Music mod");
        this.DrawModCombo(columnWidth);

        if (dual)
        {
            this.BeginSetupColumn();
            ImGui.TextUnformatted("VFX, animation and emote mod");
            this.DrawAnimationModCombo(columnWidth);
        }
        else
        {
            this.BeginSetupColumn();
            ImGui.TextDisabled("VFX, animation options and emotes use the music mod.");
        }

        this.BeginSetupColumn();
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##continue_playlist_vfx", "PLAYLIST & VFX SETTINGS", new Vector2(186 * SkinnedPanel.Scale, ButtonHeight)))
            this.settingsPage = SettingsPage.PlaylistVfx;
    }

    private void DrawPlaylistVfxSettings(float columnWidth)
    {
        if (string.IsNullOrWhiteSpace(this.plugin.Configuration.SelectedModDirectory))
        {
            this.Section("playlist and vfx", columnWidth);
            this.BeginSetupColumn();
            ImGui.TextWrapped("Choose a music mod before configuring saved playlists or VFX behavior.");
            this.BeginSetupColumn();
            if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##choose_source_first", "CHOOSE A MOD", new Vector2(112 * SkinnedPanel.Scale, ButtonHeight)))
                this.settingsPage = SettingsPage.Sources;

            return;
        }

        this.BeginSetupColumn();
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##edit_set", "OPEN SET EDITOR", new Vector2(columnWidth, ButtonHeight)))
            this.plugin.SetEditor.OpenEditor();
        this.DrawPresetControls(columnWidth);
        this.DrawVfxSettings(columnWidth);
        this.DrawChangedItems(columnWidth);
    }

    private bool DrawFullWidthToggle(
        string id,
        string label,
        bool enabled,
        float columnWidth,
        string tooltip)
    {
        this.BeginSetupColumn();
        var clicked = SkinnedPanel.Button(
            this.plugin.CurrentSkin,
            id,
            label,
            new Vector2(columnWidth, ButtonHeight),
            enabled);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"{tooltip}\n\nCurrently {(enabled ? "on" : "off")}.");

        return clicked;
    }

    private float BeginVfxColumn()
    {
        if (!float.IsNaN(this.vfxColumnLeft) && this.vfxColumnWidth > 0)
        {
            var cursor = ImGui.GetCursorScreenPos();
            ImGui.SetCursorScreenPos(new Vector2(this.vfxColumnLeft, cursor.Y));
            return this.vfxColumnWidth;
        }

        var columnWidth = MathF.Min(VfxColumnTargetWidth * SkinnedPanel.Scale, MathF.Max(1, ImGui.GetContentRegionAvail().X));
        CenterCurrentContent(columnWidth);
        return columnWidth;
    }

    private void BeginVfxColumn(float columnWidth)
    {
        if (!float.IsNaN(this.vfxColumnLeft) && this.vfxColumnWidth > 0)
        {
            var configuredWidth = MathF.Min(columnWidth, this.vfxColumnWidth);
            var cursor = ImGui.GetCursorScreenPos();
            var left = this.vfxColumnLeft + MathF.Max(0, (this.vfxColumnWidth - configuredWidth) * 0.5f);
            ImGui.SetCursorScreenPos(new Vector2(left, cursor.Y));
            return;
        }

        var width = MathF.Min(columnWidth, MathF.Max(1, ImGui.GetContentRegionAvail().X));
        CenterCurrentContent(width);
    }

    private static void CenterCurrentContent(float width)
    {
        var cursor = ImGui.GetCursorScreenPos();
        var available = ImGui.GetContentRegionAvail().X;
        ImGui.SetCursorScreenPos(new Vector2(cursor.X + MathF.Max(0, (available - width) * 0.5f), cursor.Y));
    }

    private void Section(string label, float columnWidth)
    {
        this.BeginSetupColumn();
        SkinnedPanel.SectionInCurrentRegion(this.plugin.CurrentSkin, label, columnWidth);
    }

    private void DrawPresetControls(float columnWidth)
    {
        this.Section("playlists", columnWidth);
        var presets = this.plugin.PlaylistPresets.LoadForMod(this.plugin.Configuration.SelectedModDirectory);
        this.EnsureSelectedPreset(presets);

        var selectedPreset = this.SelectedPreset(presets);
        var activePresetName = this.plugin.Configuration.ActivePlaylistPresetName;
        var activeModified = this.plugin.Configuration.ActivePlaylistPresetModified;
        var activePresetExists = !string.IsNullOrWhiteSpace(activePresetName)
            && presets.Any(preset => string.Equals(preset.Name, activePresetName, StringComparison.OrdinalIgnoreCase));
        var hasUnsavedPlaylist = activeModified
            || (!activePresetExists
                && (!string.IsNullOrWhiteSpace(activePresetName)
                    || this.plugin.Configuration.Playlist.Count > 0
                    || !string.IsNullOrWhiteSpace(this.plugin.Configuration.DefaultVisualSetName)));
        var comboLabel = selectedPreset is null
            ? "No saved playlists"
            : $"{selectedPreset.Name} ({selectedPreset.Entries.Count} tracks)";

        this.BeginSetupColumn();
        var currentLabel = !string.IsNullOrWhiteSpace(activePresetName)
            ? $"Current: {activePresetName} · {this.plugin.Configuration.Playlist.Count} tracks"
            : this.plugin.Configuration.Playlist.Count > 0
                ? $"Current: Unsaved playlist · {this.plugin.Configuration.Playlist.Count} tracks"
                : "Current: Empty playlist";
        var currentState = !activePresetExists && !string.IsNullOrWhiteSpace(activePresetName)
            ? "SAVED COPY MISSING"
            : activeModified
                ? "UNSAVED CHANGES"
                : activePresetExists
                    ? "SAVED"
                    : this.plugin.Configuration.Playlist.Count > 0
                        || !string.IsNullOrWhiteSpace(this.plugin.Configuration.DefaultVisualSetName)
                        ? "NOT SAVED"
                        : "EMPTY";
        ImGui.TextUnformatted(currentLabel);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"{currentLabel}\nStatus: {currentState}\n\nSelecting a saved playlist below does not load it until you press LOAD.");
        this.BeginSetupColumn();
        ImGui.TextDisabled($"Status: {currentState}");

        this.BeginSetupColumn();
        var canUpdateActive = !string.IsNullOrWhiteSpace(activePresetName)
            && (activeModified || !activePresetExists);
        ImGui.BeginDisabled(!canUpdateActive);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##update_active_preset", "SAVE CHANGES", new Vector2(112 * SkinnedPanel.Scale, ButtonHeight)))
        {
            if (activePresetExists)
            {
                this.pendingPresetName = activePresetName;
                ImGui.OpenPopup("overwrite_playlist_preset");
            }
            else if (this.controller.SaveCurrentPlaylistAs(activePresetName))
            {
                this.selectedPresetName = activePresetName;
                this.renamePresetBuffer = activePresetName;
            }
        }

        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(canUpdateActive
                ? activePresetExists
                    ? $"Save the current changes to '{activePresetName}'."
                    : $"Save a new copy of the missing playlist '{activePresetName}'."
                : "Available after making changes to a loaded playlist.");

        this.BeginSetupColumn();
        var saveAsButtonWidth = 74 * SkinnedPanel.Scale;
        ImGui.SetNextItemWidth(MathF.Max(145 * SkinnedPanel.Scale, columnWidth - saveAsButtonWidth - RowGap));
        var submitSaveAs = ImGui.InputTextWithHint(
            "##presetname",
            "new playlist name",
            ref this.presetNameBuffer,
            64,
            ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll);
        SkinnedPanel.SameRow(RowGap);
        var clickedSaveAs = SkinnedPanel.Button(this.plugin.CurrentSkin, "##save_preset", "SAVE AS", new Vector2(saveAsButtonWidth, ButtonHeight));
        if (submitSaveAs || clickedSaveAs)
        {
            var name = this.presetNameBuffer.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                this.controller.SetStatus("Enter a new playlist name first.");
            }
            else if (this.controller.PresetExists(name))
            {
                this.pendingPresetName = name;
                ImGui.OpenPopup("overwrite_playlist_preset");
            }
            else if (this.controller.SaveCurrentPlaylistAs(name))
            {
                this.selectedPresetName = name;
                this.renamePresetBuffer = name;
                this.presetNameBuffer = string.Empty;
            }
        }

        this.BeginSetupColumn();
        var loadButtonWidth = 56 * SkinnedPanel.Scale;
        var deleteButtonWidth = 68 * SkinnedPanel.Scale;
        ImGui.SetNextItemWidth(MathF.Max(145 * SkinnedPanel.Scale, columnWidth - loadButtonWidth - deleteButtonWidth - RowGap * 2));
        ImGui.BeginDisabled(presets.Count == 0);
        if (SkinnedPanel.BeginCombo("##preset", comboLabel))
        {
            foreach (var preset in presets)
            {
                var selected = string.Equals(preset.Name, this.selectedPresetName, StringComparison.OrdinalIgnoreCase);
                if (ImGui.Selectable($"{preset.Name} ({preset.Entries.Count})", selected))
                {
                    this.selectedPresetName = preset.Name;
                    this.renamePresetBuffer = preset.Name;
                }

                if (selected)
                    ImGui.SetItemDefaultFocus();
            }

            ImGui.EndCombo();
        }
        ImGui.EndDisabled();

        SkinnedPanel.SameRow(RowGap);
        var selectedIsCurrentAndClean = selectedPreset is not null
            && activePresetExists
            && !activeModified
            && string.Equals(selectedPreset.Name, activePresetName, StringComparison.OrdinalIgnoreCase);
        ImGui.BeginDisabled(selectedPreset is null || selectedIsCurrentAndClean);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##load_preset", "LOAD", new Vector2(loadButtonWidth, ButtonHeight)))
        {
            if (selectedPreset is null)
            {
                this.controller.SetStatus("Choose a saved playlist first.");
            }
            else if (hasUnsavedPlaylist)
            {
                this.pendingLoadPresetName = selectedPreset.Name;
                ImGui.OpenPopup("load_playlist_preset");
            }
            else
            {
                this.controller.LoadPlaylistPreset(selectedPreset.Name);
            }
        }

        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled) && selectedIsCurrentAndClean)
            ImGui.SetTooltip("This saved playlist is already current and has no unsaved changes.");

        SkinnedPanel.SameRow(RowGap);
        ImGui.BeginDisabled(selectedPreset is null);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##delete_preset", "DELETE", new Vector2(deleteButtonWidth, ButtonHeight)))
        {
            this.pendingPresetName = selectedPreset?.Name ?? string.Empty;
            ImGui.OpenPopup("delete_playlist_preset");
        }

        ImGui.EndDisabled();

        this.BeginSetupColumn();
        var renameButtonWidth = 72 * SkinnedPanel.Scale;
        ImGui.SetNextItemWidth(MathF.Max(145 * SkinnedPanel.Scale, columnWidth - renameButtonWidth - RowGap));
        ImGui.BeginDisabled(selectedPreset is null);
        var submitRename = ImGui.InputTextWithHint(
            "##presetrename",
            "rename selected playlist",
            ref this.renamePresetBuffer,
            64,
            ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll);
        ImGui.EndDisabled();
        SkinnedPanel.SameRow(RowGap);
        var renameChanged = selectedPreset is not null
            && !string.IsNullOrWhiteSpace(this.renamePresetBuffer)
            && !string.Equals(selectedPreset.Name, this.renamePresetBuffer.Trim(), StringComparison.Ordinal);
        ImGui.BeginDisabled(!renameChanged);
        var clickedRename = SkinnedPanel.Button(this.plugin.CurrentSkin, "##rename_preset", "RENAME", new Vector2(renameButtonWidth, ButtonHeight));
        ImGui.EndDisabled();
        if ((submitRename && renameChanged) || clickedRename)
        {
            var oldName = this.selectedPresetName;
            var newName = this.renamePresetBuffer.Trim();
            if (this.controller.RenamePlaylistPreset(oldName, newName))
            {
                this.selectedPresetName = newName;
            }
        }

        this.BeginSetupColumn();
        ImGui.TextDisabled("Saved selection and current playback are separate until LOAD is pressed.");

        this.DrawPresetConfirmPopups();
    }

    private void DrawPresetConfirmPopups()
    {
        if (SkinnedPanel.BeginPopup(this.plugin.CurrentSkin, "overwrite_playlist_preset", PresetConfirmSize, PresetConfirmSize, false, null,
                SkinHelper.OtherWindowScale(this.plugin.Configuration)))
        {
            SkinnedPanel.Title(this.plugin.CurrentSkin, "Overwrite playlist");
            SkinnedPanel.BodyTopCursor(this.plugin.CurrentSkin);
            SkinnedPanel.TextCentered(
                this.plugin.CurrentSkin,
                $"Replace saved '{this.pendingPresetName}' with {this.plugin.Configuration.Playlist.Count} current tracks?",
                true);
            SkinnedPanel.BottomButtonRow(this.plugin.CurrentSkin, (96 + 80) * SkinnedPanel.Scale + RowGap, ButtonHeight);
            if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##confirm_overwrite_preset", "OVERWRITE", new Vector2(96 * SkinnedPanel.Scale, ButtonHeight)))
            {
                if (this.controller.SaveCurrentPlaylistAs(this.pendingPresetName))
                {
                    this.selectedPresetName = this.pendingPresetName;
                    this.presetNameBuffer = string.Empty;
                    this.renamePresetBuffer = this.pendingPresetName;
                }

                this.pendingPresetName = string.Empty;
                ImGui.CloseCurrentPopup();
            }

            SkinnedPanel.SameRow(RowGap);
            if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##cancel_overwrite_preset", "CANCEL", new Vector2(80 * SkinnedPanel.Scale, ButtonHeight)))
            {
                this.pendingPresetName = string.Empty;
                ImGui.CloseCurrentPopup();
            }

            SkinnedPanel.EndPopup(this.plugin.CurrentSkin);
        }

        if (SkinnedPanel.BeginPopup(this.plugin.CurrentSkin, "load_playlist_preset", PresetConfirmSize, PresetConfirmSize, false, null,
                SkinHelper.OtherWindowScale(this.plugin.Configuration)))
        {
            SkinnedPanel.Title(this.plugin.CurrentSkin, "Load playlist");
            SkinnedPanel.BodyTopCursor(this.plugin.CurrentSkin);
            SkinnedPanel.TextCentered(
                this.plugin.CurrentSkin,
                $"Replace the current unsaved playlist with '{this.pendingLoadPresetName}'? Saved playlists are not deleted.",
                true);
            SkinnedPanel.BottomButtonRow(this.plugin.CurrentSkin, (80 + 80) * SkinnedPanel.Scale + RowGap, ButtonHeight);
            if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##confirm_load_preset", "LOAD", new Vector2(80 * SkinnedPanel.Scale, ButtonHeight)))
            {
                this.controller.LoadPlaylistPreset(this.pendingLoadPresetName);
                this.pendingLoadPresetName = string.Empty;
                ImGui.CloseCurrentPopup();
            }

            SkinnedPanel.SameRow(RowGap);
            if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##cancel_load_preset", "CANCEL", new Vector2(80 * SkinnedPanel.Scale, ButtonHeight)))
            {
                this.pendingLoadPresetName = string.Empty;
                ImGui.CloseCurrentPopup();
            }

            SkinnedPanel.EndPopup(this.plugin.CurrentSkin);
        }

        if (SkinnedPanel.BeginPopup(this.plugin.CurrentSkin, "delete_playlist_preset", PresetConfirmSize, PresetConfirmSize, false, null,
                SkinHelper.OtherWindowScale(this.plugin.Configuration)))
        {
            SkinnedPanel.Title(this.plugin.CurrentSkin, "Delete playlist");
            SkinnedPanel.BodyTopCursor(this.plugin.CurrentSkin);
            SkinnedPanel.TextCentered(
                this.plugin.CurrentSkin,
                $"Delete saved '{this.pendingPresetName}'? The current tracks stay loaded.",
                true);
            SkinnedPanel.BottomButtonRow(this.plugin.CurrentSkin, (80 + 80) * SkinnedPanel.Scale + RowGap, ButtonHeight);
            if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##confirm_delete_preset", "DELETE", new Vector2(80 * SkinnedPanel.Scale, ButtonHeight)))
            {
                if (this.controller.DeletePlaylistPreset(this.pendingPresetName)
                    && string.Equals(this.selectedPresetName, this.pendingPresetName, StringComparison.OrdinalIgnoreCase))
                {
                    this.selectedPresetName = string.Empty;
                    this.renamePresetBuffer = string.Empty;
                    this.EnsureSelectedPreset(this.plugin.PlaylistPresets.LoadForMod(this.plugin.Configuration.SelectedModDirectory));
                }

                this.pendingPresetName = string.Empty;
                ImGui.CloseCurrentPopup();
            }

            SkinnedPanel.SameRow(RowGap);
            if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##cancel_delete_preset", "CANCEL", new Vector2(80 * SkinnedPanel.Scale, ButtonHeight)))
            {
                this.pendingPresetName = string.Empty;
                ImGui.CloseCurrentPopup();
            }

            SkinnedPanel.EndPopup(this.plugin.CurrentSkin);
        }
    }

    private void EnsureSelectedPreset(IReadOnlyList<PlaylistPreset> presets)
    {
        if (!string.IsNullOrWhiteSpace(this.selectedPresetName) && this.SelectedPreset(presets) is not null)
            return;

        var activeName = this.plugin.Configuration.ActivePlaylistPresetName;
        if (!string.IsNullOrWhiteSpace(activeName))
        {
            var active = presets.FirstOrDefault(preset =>
                string.Equals(preset.Name, activeName, StringComparison.OrdinalIgnoreCase));
            if (active is not null)
            {
                this.selectedPresetName = active.Name;
                this.renamePresetBuffer = active.Name;
                return;
            }
        }

        var first = presets.FirstOrDefault();
        if (first is null)
        {
            this.selectedPresetName = string.Empty;
            this.renamePresetBuffer = string.Empty;
            return;
        }

        this.selectedPresetName = first.Name;
        this.renamePresetBuffer = first.Name;
    }

    private PlaylistPreset? SelectedPreset(IReadOnlyList<PlaylistPreset> presets)
        => presets.FirstOrDefault(preset =>
            string.Equals(preset.Name, this.selectedPresetName, StringComparison.OrdinalIgnoreCase));

    private void DrawModCombo(float columnWidth)
    {
        var selectedMod = this.controller.Mods.FirstOrDefault(mod => mod.Directory == this.plugin.Configuration.SelectedModDirectory);
        var selectedLabel = string.IsNullOrWhiteSpace(selectedMod.Directory) ? "Choose Penumbra mod" : selectedMod.Label;
        this.BeginSetupColumn();
        ImGui.SetNextItemWidth(columnWidth);

        // Pin the dropdown to the combo's width so it doesn't keep reflowing (shrinking its
        // right edge) as the filter narrows the longest visible mod name. Long labels clip
        // instead of widening the popup. Height is left to auto-fit.
        ImGui.SetNextWindowSizeConstraints(new Vector2(columnWidth, 0f), new Vector2(columnWidth, float.MaxValue));
        if (!SkinnedPanel.BeginCombo("##mod", selectedLabel))
            return;

        ImGui.SetNextItemWidth(-1);
        if (ImGui.IsWindowAppearing())
        {
            // Refresh the mod list from Penumbra each time the dropdown opens, so newly
            // installed/renamed mods appear without reloading the plugin.
            this.controller.RefreshMods();
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.InputTextWithHint("##modfilter", "filter mods", ref this.modFilter, 128);
        ImGui.Separator();

        foreach (var mod in this.FilteredMods())
        {
            var selected = mod.Directory == this.plugin.Configuration.SelectedModDirectory;
            if (ImGui.Selectable(mod.Label, selected))
            {
                this.modFilter = string.Empty;
                this.RequestMusicModChange(mod.Directory);
            }

            if (selected)
                ImGui.SetItemDefaultFocus();
        }

        ImGui.EndCombo();
    }

    private void DrawAnimationModCombo(float columnWidth)
    {
        var selectedMod = this.controller.Mods.FirstOrDefault(mod => mod.Directory == this.plugin.Configuration.AnimationModDirectory);
        var selectedLabel = string.IsNullOrWhiteSpace(selectedMod.Directory) ? "Choose animation mod" : selectedMod.Label;
        this.BeginSetupColumn();
        ImGui.SetNextItemWidth(columnWidth);

        // Pin the dropdown width like the music combo so long labels clip instead of reflowing.
        ImGui.SetNextWindowSizeConstraints(new Vector2(columnWidth, 0f), new Vector2(columnWidth, float.MaxValue));
        if (!SkinnedPanel.BeginCombo("##animmod", selectedLabel))
            return;

        ImGui.SetNextItemWidth(-1);
        if (ImGui.IsWindowAppearing())
        {
            this.controller.RefreshMods();
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.InputTextWithHint("##animmodfilter", "filter mods", ref this.animationModFilter, 128);
        ImGui.Separator();

        foreach (var mod in this.FilteredMods(this.animationModFilter))
        {
            var selected = mod.Directory == this.plugin.Configuration.AnimationModDirectory;
            if (ImGui.Selectable(mod.Label, selected))
            {
                this.animationModFilter = string.Empty;
                this.RequestAnimationModChange(mod.Directory);
            }

            if (selected)
                ImGui.SetItemDefaultFocus();
        }

        ImGui.EndCombo();
    }

    private void RequestMusicModChange(string directory)
    {
        if (string.Equals(this.plugin.Configuration.SelectedModDirectory, directory, StringComparison.Ordinal))
            return;

        var tracks = this.plugin.Configuration.Playlist.Count;
        var hasSavedPlaylist = !string.IsNullOrWhiteSpace(this.plugin.Configuration.ActivePlaylistPresetName);
        var hasAppliedTrack = !string.IsNullOrWhiteSpace(this.plugin.Configuration.LastAppliedOptionName);
        var visualSourceWillChange = !this.plugin.Configuration.DualSourceMode
            || string.IsNullOrWhiteSpace(this.plugin.Configuration.AnimationModDirectory);
        var clearsPlaylistFallback = visualSourceWillChange
            && !string.IsNullOrWhiteSpace(this.plugin.Configuration.DefaultVisualSetName);
        if (tracks == 0 && !hasSavedPlaylist && !hasAppliedTrack && !clearsPlaylistFallback)
        {
            this.ApplySourceChange(new PendingSourceChange(SourceChangeKind.MusicMod, directory, false, string.Empty));
            return;
        }

        var impact = new List<string>();
        if (tracks > 0)
            impact.Add($"clear {tracks} track{(tracks == 1 ? string.Empty : "s")}");
        if (hasSavedPlaylist)
            impact.Add($"detach '{this.plugin.Configuration.ActivePlaylistPresetName}'");
        if (hasAppliedTrack)
            impact.Add("release the active track");
        if (clearsPlaylistFallback)
            impact.Add("clear the playlist VFX fallback");

        this.QueueSourceChange(new PendingSourceChange(
            SourceChangeKind.MusicMod,
            directory,
            false,
            $"Changing the music mod will {JoinImpact(impact)}. Saved playlists are not deleted."));
    }

    private void RequestAnimationModChange(string directory)
    {
        if (string.Equals(this.plugin.Configuration.AnimationModDirectory, directory, StringComparison.Ordinal))
            return;

        var visualAssignments = this.CountVisualAssignments();
        var sourceWillChange = this.plugin.Configuration.DualSourceMode
            && !StorageScope.SameMod(this.controller.EmoteSourceModDirectory, directory);
        var change = new PendingSourceChange(SourceChangeKind.AnimationMod, directory, false, string.Empty);
        if (!sourceWillChange || visualAssignments == 0)
        {
            this.ApplySourceChange(change);
            return;
        }

        this.QueueSourceChange(change with
        {
            Description = $"Changing the VFX source will clear {visualAssignments} playlist VFX assignment{(visualAssignments == 1 ? string.Empty : "s")}. Your VFX set files are not deleted.",
        });
    }

    private void RequestDualSourceModeChange(bool enabled)
    {
        if (this.plugin.Configuration.DualSourceMode == enabled)
            return;

        var nextSource = enabled && !string.IsNullOrWhiteSpace(this.plugin.Configuration.AnimationModDirectory)
            ? this.plugin.Configuration.AnimationModDirectory
            : this.plugin.Configuration.SelectedModDirectory;
        var sourceWillChange = !StorageScope.SameMod(this.controller.EmoteSourceModDirectory, nextSource);
        var visualAssignments = this.CountVisualAssignments();
        var change = new PendingSourceChange(SourceChangeKind.DualMode, string.Empty, enabled, string.Empty);
        if (!sourceWillChange || visualAssignments == 0)
        {
            this.ApplySourceChange(change);
            return;
        }

        this.QueueSourceChange(change with
        {
            Description = $"Changing the VFX source will clear {visualAssignments} playlist VFX assignment{(visualAssignments == 1 ? string.Empty : "s")}. Your VFX set files are not deleted.",
        });
    }

    private int CountVisualAssignments()
    {
        var count = string.IsNullOrWhiteSpace(this.plugin.Configuration.DefaultVisualSetName) ? 0 : 1;
        count += this.plugin.Configuration.Playlist.Count(entry =>
            !string.IsNullOrWhiteSpace(entry.VisualSetName)
            && !XivAmpController.IsVisualSetDisabled(entry.VisualSetName));
        return count;
    }

    private void QueueSourceChange(PendingSourceChange change)
    {
        this.pendingSourceChange = change;
        this.openSourceChangeConfirmation = true;
    }

    private void DrawSourceChangeConfirmation()
    {
        if (this.openSourceChangeConfirmation)
        {
            ImGui.OpenPopup("confirm_source_change");
            this.openSourceChangeConfirmation = false;
        }

        if (!SkinnedPanel.BeginPopup(
                this.plugin.CurrentSkin,
                "confirm_source_change",
                SourceConfirmSize,
                SourceConfirmSize,
                false,
                null,
                SkinHelper.OtherWindowScale(this.plugin.Configuration)))
        {
            return;
        }

        var change = this.pendingSourceChange;
        SkinnedPanel.Title(this.plugin.CurrentSkin, "Change source");
        SkinnedPanel.BodyTopCursor(this.plugin.CurrentSkin);
        SkinnedPanel.TextCentered(
            this.plugin.CurrentSkin,
            change is null
                ? "The source has already changed."
                : $"{this.SourceChangeTarget(change.Value)}\n\n{change.Value.Description}",
            true);
        SkinnedPanel.BottomButtonRow(this.plugin.CurrentSkin, (118 + 80) * SkinnedPanel.Scale + RowGap, ButtonHeight);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##confirm_source_change", "CHANGE SOURCE", new Vector2(118 * SkinnedPanel.Scale, ButtonHeight)))
        {
            if (change is not null)
                this.ApplySourceChange(change.Value);

            this.pendingSourceChange = null;
            ImGui.CloseCurrentPopup();
        }

        SkinnedPanel.SameRow(RowGap);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##cancel_source_change", "CANCEL", new Vector2(80 * SkinnedPanel.Scale, ButtonHeight)))
        {
            this.pendingSourceChange = null;
            ImGui.CloseCurrentPopup();
        }

        SkinnedPanel.EndPopup(this.plugin.CurrentSkin);
    }

    private void ApplySourceChange(PendingSourceChange change)
    {
        switch (change.Kind)
        {
            case SourceChangeKind.MusicMod:
                if (!this.controller.SelectMod(change.Directory))
                    return;

                this.selectedPresetName = string.Empty;
                this.presetNameBuffer = string.Empty;
                this.renamePresetBuffer = string.Empty;
                this.pendingPresetName = string.Empty;
                this.pendingLoadPresetName = string.Empty;
                break;
            case SourceChangeKind.AnimationMod:
                this.controller.SelectAnimationMod(change.Directory);
                this.controller.SetLocalStatus($"VFX source changed to {this.ModLabel(change.Directory)}.", StatusNoticeSeverity.Success);
                break;
            case SourceChangeKind.DualMode:
                this.controller.SetDualSourceMode(change.Enabled);
                this.controller.SetLocalStatus(
                    change.Enabled ? "Separate VFX / animation mod enabled." : "VFX now uses the music mod.",
                    StatusNoticeSeverity.Success);
                break;
        }

        this.ResetVisualSetEditor();
    }

    private string ModLabel(string directory)
        => this.controller.Mods.FirstOrDefault(mod =>
            string.Equals(mod.Directory, directory, StringComparison.Ordinal)).Label ?? directory;

    private string SourceChangeTarget(PendingSourceChange change)
        => change.Kind switch
        {
            SourceChangeKind.MusicMod => $"Change music mod to '{this.ModLabel(change.Directory)}'?",
            SourceChangeKind.AnimationMod => $"Change VFX source to '{this.ModLabel(change.Directory)}'?",
            SourceChangeKind.DualMode when change.Enabled => "Use a separate VFX / animation mod?",
            SourceChangeKind.DualMode => "Use the music mod for VFX and animation?",
            _ => "Change source?",
        };

    private static string JoinImpact(IReadOnlyList<string> impact)
        => impact.Count switch
        {
            0 => "change the active source",
            1 => impact[0],
            2 => $"{impact[0]} and {impact[1]}",
            _ => $"{string.Join(", ", impact.Take(impact.Count - 1))}, and {impact[^1]}",
        };

    private void DrawVfxSettings(float columnWidth)
    {
        var modDir = this.controller.EmoteSourceModDirectory;
        if (string.IsNullOrWhiteSpace(modDir))
            return;

        this.Section("playlist vfx behavior", columnWidth);
        this.BeginSetupColumn();
        ImGui.TextWrapped("Tracks set to Playlist Default use this VFX set. Individual tracks can override it or turn VFX off.");
        this.DrawDefaultVisualSetCombo(columnWidth, modDir);

        this.BeginSetupColumn();
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##open_vfx_sets", "EDIT VFX SETS", new Vector2(116 * SkinnedPanel.Scale, ButtonHeight)))
        {
            this.plugin.VfxSetsWindow.IsOpen = true;
            this.plugin.SettingsWindow.IsOpen = false;
        }
    }

    private void DrawVisualSetLibrary(float columnWidth)
    {
        var modDir = this.controller.EmoteSourceModDirectory;
        if (string.IsNullOrWhiteSpace(modDir))
        {
            this.BeginVfxColumn(columnWidth);
            ImGui.TextWrapped("Choose a VFX / animation source in Settings before editing VFX sets.");
            return;
        }

        this.EnsureVisualGroups(modDir);
        this.BeginVfxColumn(columnWidth);
        ImGui.TextUnformatted($"Source: {this.ModLabel(modDir)}");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(modDir);

        this.DrawVisualSetSelector(columnWidth, modDir);
        this.DrawVisualSetConfirmPopups(modDir);

        var set = this.SelectedVisualSet(modDir);
        if (set is null)
        {
            this.BeginVfxColumn(columnWidth);
            ImGui.TextDisabled(this.creatingVisualSet
                ? "Enter a set name, then CREATE."
                : "No VFX set selected.");
            return;
        }

        set.ModDirectory = modDir;
        this.DrawVisualSetSummary(columnWidth, modDir, set);
        this.DrawVisualSetEmoteCombo(columnWidth, set);
        if (!string.IsNullOrWhiteSpace(this.visualGroupsError))
        {
            this.BeginVfxColumn(columnWidth);
            ImGui.TextWrapped(this.visualGroupsError);
            return;
        }

        this.DrawMissingVisualOverrides(columnWidth, set);

        if (this.visualGroups.Count == 0)
        {
            this.BeginVfxColumn(columnWidth);
            ImGui.TextDisabled("No option groups found for this mod.");
            return;
        }

        this.BeginVfxColumn(columnWidth);
        var changedButtonWidth = 96 * SkinnedPanel.Scale;
        ImGui.SetNextItemWidth(MathF.Max(160 * SkinnedPanel.Scale, columnWidth - changedButtonWidth - RowGap));
        ImGui.InputTextWithHint("##visual_option_filter", "filter option groups", ref this.visualOptionFilter, 96);
        SkinnedPanel.SameRow(RowGap);
        if (SkinnedPanel.Button(
                this.plugin.CurrentSkin,
                "##only_overridden_visual_groups",
                "OVERRIDDEN",
                new Vector2(changedButtonWidth, ButtonHeight),
                this.showOnlyOverriddenVisualGroups))
        {
            this.showOnlyOverriddenVisualGroups = !this.showOnlyOverriddenVisualGroups;
        }

        var overriddenCount = set.OptionSelections.Count(pair => !string.IsNullOrWhiteSpace(pair.Value));
        this.BeginVfxColumn(columnWidth);
        ImGui.TextDisabled($"{overriddenCount} override{(overriddenCount == 1 ? string.Empty : "s")} · {this.visualGroups.Count} groups available");

        this.BeginVfxColumn(columnWidth);
        var scrollHeight = MathF.Max(1, ImGui.GetContentRegionAvail().Y - 2 * SkinnedPanel.Scale);
        var optionScrollId = $"##visual_option_scroll_{StorageScope.KeyForMod(modDir)}";
        if (!ImGui.BeginChild(optionScrollId, new Vector2(columnWidth, scrollHeight), false))
        {
            ImGui.EndChild();
            return;
        }

        var optionWidth = MathF.Min(columnWidth, MathF.Max(1, ImGui.GetContentRegionAvail().X));

        var visibleGroups = this.visualGroups
            .Where(pair => this.MatchesVisualOptionFilter(pair.Key, pair.Value, set))
            .Where(pair => !this.showOnlyOverriddenVisualGroups || HasVisualOverride(set, pair.Key))
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (visibleGroups.Count == 0)
        {
            this.BeginVfxColumn(optionWidth);
            ImGui.TextDisabled(this.showOnlyOverriddenVisualGroups
                ? "No overridden groups match this filter."
                : "No option groups match this filter.");
        }

        foreach (var (group, optionGroup) in visibleGroups)
        {
            var options = optionGroup.Options;
            this.BeginVfxColumn(optionWidth);
            ImGui.PushID(group);
            ImGui.TextUnformatted(group);
            if (!optionGroup.IsSingleSelection)
            {
                ImGui.SameLine();
                ImGui.TextDisabled($"[{optionGroup.Type}]");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Penumbra defines this as a multi-choice group. xivAMP currently stores one chosen option for it.");
            }

            this.BeginVfxColumn(optionWidth);

            set.OptionSelections.TryGetValue(group, out var selectedOption);
            var hasSelected = !string.IsNullOrWhiteSpace(selectedOption);
            var selectionExists = hasSelected && options.Contains(selectedOption, StringComparer.OrdinalIgnoreCase);
            ImGui.SetNextItemWidth(columnWidth);
            var label = !hasSelected
                ? "(unchanged)"
                    : selectionExists
                    ? selectedOption
                    : $"{selectedOption} (missing)";

            ImGui.SetNextItemWidth(optionWidth);
            if (SkinnedPanel.BeginCombo("##vfx_option", label))
            {
                if (ImGui.Selectable("(unchanged)", !hasSelected))
                {
                    if (set.OptionSelections.Remove(group) && this.SaveVisualSetFile(set))
                        this.controller.SetLocalStatus($"{group}: unchanged in '{set.Name}'.");
                }

                foreach (var option in options)
                {
                    var selected = string.Equals(option, selectedOption, StringComparison.OrdinalIgnoreCase);
                    if (ImGui.Selectable(option, selected))
                    {
                        set.OptionSelections[group] = option;
                        if (this.SaveVisualSetFile(set))
                            this.controller.SetLocalStatus($"{group}: {option} in '{set.Name}'.");
                    }

                    if (selected)
                        ImGui.SetItemDefaultFocus();
                }

                ImGui.EndCombo();
            }
            ImGui.PopID();
        }

        ImGui.EndChild();
    }

    private void DrawMissingVisualOverrides(float columnWidth, VisualSet set)
    {
        var missingKeys = set.OptionSelections
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Value))
            .Where(pair => !this.visualGroups.TryGetValue(pair.Key, out var group)
                || !group.Options.Contains(pair.Value, StringComparer.OrdinalIgnoreCase))
            .Select(pair => pair.Key)
            .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (missingKeys.Count == 0)
            return;

        this.BeginVfxColumn(columnWidth);
        ImGui.TextDisabled($"{missingKeys.Count} saved override{(missingKeys.Count == 1 ? string.Empty : "s")} missing from this mod");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(string.Join("\n", missingKeys));
        SkinnedPanel.SameRow(RowGap);
        if (!SkinnedPanel.Button(this.plugin.CurrentSkin, "##remove_missing_visual_options", "REMOVE MISSING", new Vector2(112 * SkinnedPanel.Scale, ButtonHeight)))
            return;

        foreach (var key in missingKeys)
            set.OptionSelections.Remove(key);

        if (this.SaveVisualSetFile(set))
        {
            this.controller.SetLocalStatus(
                $"Removed {missingKeys.Count} missing override{(missingKeys.Count == 1 ? string.Empty : "s")} from '{set.Name}'.",
                StatusNoticeSeverity.Success);
        }
    }

    private void DrawDefaultVisualSetCombo(float columnWidth, string modDir)
    {
        var configuredName = this.plugin.Configuration.DefaultVisualSetName;
        var current = this.controller.VisualSetsForMod(modDir).FirstOrDefault(set =>
            string.Equals(set.Name, configuredName, StringComparison.OrdinalIgnoreCase));
        var missing = current is null && !string.IsNullOrWhiteSpace(configuredName);

        var currentLabel = missing
            ? $"{configuredName} (missing)"
            : current is null ? "No automatic VFX" : current.Name;
        this.BeginSetupColumn();
        ImGui.TextUnformatted("Fallback for Playlist Default tracks");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("This is saved with the playlist. It is not a property of the VFX set itself.");
        this.BeginSetupColumn();
        ImGui.SetNextItemWidth(columnWidth);

        if (SkinnedPanel.BeginCombo("##default_visual_set", currentLabel))
        {
            if (ImGui.Selectable("No automatic VFX", current is null && !missing))
            {
                if (current is not null || missing)
                {
                    this.plugin.Configuration.DefaultVisualSetName = string.Empty;
                    this.plugin.Save();
                    this.controller.MarkActivePlaylistModified();
                    this.controller.SetLocalStatus("Playlist fallback VFX disabled.", StatusNoticeSeverity.Success);
                }
            }

            foreach (var set in this.controller.VisualSetsForMod(modDir))
            {
                var selected = current is not null && string.Equals(current.Name, set.Name, StringComparison.OrdinalIgnoreCase);
                if (ImGui.Selectable(set.Name, selected))
                {
                    if (!selected)
                    {
                        this.plugin.Configuration.DefaultVisualSetName = set.Name;
                        this.plugin.Save();
                        this.controller.MarkActivePlaylistModified();
                        this.controller.SetLocalStatus($"Playlist fallback VFX: {set.Name}.", StatusNoticeSeverity.Success);
                    }
                }

                if (selected)
                    ImGui.SetItemDefaultFocus();
            }

            ImGui.EndCombo();
        }

        if (missing)
        {
            this.BeginSetupColumn();
            ImGui.TextWrapped($"Saved fallback '{configuredName}' is missing. Choose a replacement or disable it.");
        }
    }

    private void DrawVisualSetSelector(float columnWidth, string modDir)
    {
        this.EnsureSelectedVisualSet(modDir);
        var sets = this.controller.VisualSetsForMod(modDir)
            .OrderBy(set => set.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var selectedSet = this.SelectedVisualSet(modDir);
        var comboLabel = this.creatingVisualSet
            ? "Creating a new set..."
            : selectedSet?.Name ?? "No saved sets";

        this.BeginVfxColumn(columnWidth);
        var newButtonWidth = 44 * SkinnedPanel.Scale;
        var cloneButtonWidth = 58 * SkinnedPanel.Scale;
        var deleteButtonWidth = 62 * SkinnedPanel.Scale;
        ImGui.SetNextItemWidth(MathF.Max(135 * SkinnedPanel.Scale, columnWidth - newButtonWidth - cloneButtonWidth - deleteButtonWidth - RowGap * 3));
        ImGui.BeginDisabled(sets.Count == 0);
        if (SkinnedPanel.BeginCombo("##visual_set", comboLabel))
        {
            foreach (var set in sets)
            {
                var selected = string.Equals(set.Name, this.selectedVisualSetName, StringComparison.OrdinalIgnoreCase);
                if (ImGui.Selectable(set.Name, selected))
                {
                    this.creatingVisualSet = false;
                    this.selectedVisualSetName = set.Name;
                    this.visualSetNameBuffer = set.Name;
                }

                if (selected)
                    ImGui.SetItemDefaultFocus();
            }

            ImGui.EndCombo();
        }
        ImGui.EndDisabled();

        SkinnedPanel.SameRow(RowGap);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##new_visual_set", "NEW", new Vector2(newButtonWidth, ButtonHeight)))
            this.StartNewVisualSet();

        SkinnedPanel.SameRow(RowGap);
        ImGui.BeginDisabled(selectedSet is null);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##clone_visual_set", "CLONE", new Vector2(cloneButtonWidth, ButtonHeight)))
            this.CloneSelectedVisualSet(modDir);

        ImGui.EndDisabled();

        SkinnedPanel.SameRow(RowGap);
        ImGui.BeginDisabled(selectedSet is null);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##delete_visual_set", "DELETE", new Vector2(deleteButtonWidth, ButtonHeight)))
        {
            this.pendingDeleteVisualSetName = selectedSet?.Name ?? string.Empty;
            ImGui.OpenPopup("delete_visual_set");
        }

        ImGui.EndDisabled();

        this.BeginVfxColumn(columnWidth);
        var nameButtonWidth = 76 * SkinnedPanel.Scale;
        ImGui.SetNextItemWidth(MathF.Max(160 * SkinnedPanel.Scale, columnWidth - nameButtonWidth - RowGap));
        if (this.focusVisualSetName)
        {
            ImGui.SetKeyboardFocusHere();
            this.focusVisualSetName = false;
        }

        var submitName = ImGui.InputTextWithHint(
            "##visual_set_name",
            this.creatingVisualSet ? "new set name" : "rename selected set",
            ref this.visualSetNameBuffer,
            64,
            ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll);
        var trimmedName = this.visualSetNameBuffer.Trim();
        var canSubmitName = !string.IsNullOrWhiteSpace(trimmedName)
            && (this.creatingVisualSet
                || (selectedSet is not null && !string.Equals(selectedSet.Name, trimmedName, StringComparison.Ordinal)));
        SkinnedPanel.SameRow(RowGap);
        ImGui.BeginDisabled(!canSubmitName);
        var clickedNameAction = SkinnedPanel.Button(
            this.plugin.CurrentSkin,
            "##save_visual_set",
            this.creatingVisualSet ? "CREATE" : "RENAME",
            new Vector2(nameButtonWidth, ButtonHeight));
        ImGui.EndDisabled();
        if ((submitName && canSubmitName) || clickedNameAction)
            this.SaveVisualSet(modDir);
    }

    private void StartNewVisualSet()
    {
        this.creatingVisualSet = true;
        this.focusVisualSetName = true;
        this.selectedVisualSetName = string.Empty;
        this.visualSetNameBuffer = string.Empty;
    }

    private void CloneSelectedVisualSet(string modDir)
    {
        var selected = this.SelectedVisualSet(modDir);
        if (selected is null)
        {
            this.controller.SetStatus("Choose a VFX set to clone first.");
            return;
        }

        try
        {
            var copy = this.plugin.VisualSets.Duplicate(selected);
            this.creatingVisualSet = false;
            this.selectedVisualSetName = copy.Name;
            this.visualSetNameBuffer = copy.Name;
            this.focusVisualSetName = true;
            this.controller.SetLocalStatus($"Cloned '{selected.Name}' as '{copy.Name}'.");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Could not clone visual set {Name}.", selected.Name);
            this.controller.SetStatus($"Could not clone VFX set '{selected.Name}': {ex.Message}");
        }
    }

    private void DrawVisualSetSummary(float columnWidth, string modDir, VisualSet set)
    {
        var overrideCount = set.OptionSelections.Count(pair => !string.IsNullOrWhiteSpace(pair.Value));
        var fallbackEmote = this.SelectedEmote(modDir);
        var emoteLabel = set.Emotes.Count > 0
            ? set.Emotes[0].Name
            : set.SuppressFallbackEmote
                ? "off"
                : fallbackEmote is null ? "inherit (none configured)" : $"inherit {fallbackEmote.Name}";
        var usageCount = this.CountActiveVisualSetUsage(set.Name);
        var usageLabel = usageCount == 0
            ? "unused"
            : $"used by {usageCount} rule{(usageCount == 1 ? string.Empty : "s")}";

        this.BeginVfxColumn(columnWidth);
        ImGui.TextDisabled($"{overrideCount} override{(overrideCount == 1 ? string.Empty : "s")} · emote: {emoteLabel} · {usageLabel}");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Usage refers to the current playlist. Option and emote changes save automatically.");

        this.BeginVfxColumn(columnWidth);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##refresh_visual_options", "REFRESH MOD", new Vector2(102 * SkinnedPanel.Scale, ButtonHeight)))
            this.RefreshVisualModOptions(modDir);

        SkinnedPanel.SameRow(RowGap);
        var canReset = overrideCount > 0 || set.Emotes.Count > 0 || set.SuppressFallbackEmote;
        ImGui.BeginDisabled(!canReset);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##reset_visual_set", "RESET SET", new Vector2(86 * SkinnedPanel.Scale, ButtonHeight)))
        {
            this.pendingResetVisualSetName = set.Name;
            ImGui.OpenPopup("reset_visual_set");
        }

        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(canReset
                ? "Return every option to unchanged and the emote behavior to inherit fallback."
                : "This set already leaves every option unchanged and inherits the fallback emote.");
    }

    private int CountActiveVisualSetUsage(string name)
    {
        var count = string.Equals(
            this.plugin.Configuration.DefaultVisualSetName,
            name,
            StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        count += this.plugin.Configuration.Playlist.Count(entry =>
            string.Equals(entry.VisualSetName, name, StringComparison.OrdinalIgnoreCase));
        return count;
    }

    private void DrawVisualSetConfirmPopups(string modDir)
    {
        if (SkinnedPanel.BeginPopup(
                this.plugin.CurrentSkin,
                "reset_visual_set",
                VisualSetConfirmSize,
                VisualSetConfirmSize,
                false,
                null,
                SkinHelper.OtherWindowScale(this.plugin.Configuration)))
        {
            var set = this.controller.VisualSetsForMod(modDir).FirstOrDefault(candidate =>
                string.Equals(candidate.Name, this.pendingResetVisualSetName, StringComparison.OrdinalIgnoreCase));
            var overrideCount = set?.OptionSelections.Count(pair => !string.IsNullOrWhiteSpace(pair.Value)) ?? 0;
            SkinnedPanel.Title(this.plugin.CurrentSkin, "Reset VFX set");
            SkinnedPanel.BodyTopCursor(this.plugin.CurrentSkin);
            SkinnedPanel.TextCentered(
                this.plugin.CurrentSkin,
                $"{(overrideCount == 0 ? "Keep all options unchanged" : $"Return {overrideCount} override{(overrideCount == 1 ? string.Empty : "s")} to unchanged")} and reset emote behavior to inherit fallback for '{this.pendingResetVisualSetName}'?",
                true);
            SkinnedPanel.BottomButtonRow(this.plugin.CurrentSkin, (86 + 80) * SkinnedPanel.Scale + RowGap, ButtonHeight);
            if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##confirm_reset_visual_set", "RESET SET", new Vector2(86 * SkinnedPanel.Scale, ButtonHeight)))
            {
                this.ResetVisualSet(modDir, this.pendingResetVisualSetName);
                this.pendingResetVisualSetName = string.Empty;
                ImGui.CloseCurrentPopup();
            }

            SkinnedPanel.SameRow(RowGap);
            if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##cancel_reset_visual_set", "CANCEL", new Vector2(80 * SkinnedPanel.Scale, ButtonHeight)))
            {
                this.pendingResetVisualSetName = string.Empty;
                ImGui.CloseCurrentPopup();
            }

            SkinnedPanel.EndPopup(this.plugin.CurrentSkin);
        }

        if (SkinnedPanel.BeginPopup(
                this.plugin.CurrentSkin,
                "delete_visual_set",
                VisualSetConfirmSize,
                VisualSetConfirmSize,
                false,
                null,
                SkinHelper.OtherWindowScale(this.plugin.Configuration)))
        {
            SkinnedPanel.Title(this.plugin.CurrentSkin, "Delete VFX set");
            SkinnedPanel.BodyTopCursor(this.plugin.CurrentSkin);
            SkinnedPanel.TextCentered(
                this.plugin.CurrentSkin,
                $"Delete '{this.pendingDeleteVisualSetName}'? Its current and saved playlist references will be cleared.",
                true);
            SkinnedPanel.BottomButtonRow(this.plugin.CurrentSkin, (80 + 80) * SkinnedPanel.Scale + RowGap, ButtonHeight);
            if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##confirm_delete_visual_set", "DELETE", new Vector2(80 * SkinnedPanel.Scale, ButtonHeight)))
            {
                this.DeleteVisualSet(modDir, this.pendingDeleteVisualSetName);
                this.pendingDeleteVisualSetName = string.Empty;
                ImGui.CloseCurrentPopup();
            }

            SkinnedPanel.SameRow(RowGap);
            if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##cancel_delete_visual_set", "CANCEL", new Vector2(80 * SkinnedPanel.Scale, ButtonHeight)))
            {
                this.pendingDeleteVisualSetName = string.Empty;
                ImGui.CloseCurrentPopup();
            }

            SkinnedPanel.EndPopup(this.plugin.CurrentSkin);
        }
    }

    private void ResetVisualSet(string modDir, string name)
    {
        var set = this.controller.VisualSetsForMod(modDir).FirstOrDefault(candidate =>
            string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
        if (set is null)
        {
            this.controller.SetStatus("VFX set no longer exists.");
            return;
        }

        set.OptionSelections.Clear();
        set.Emotes.Clear();
        set.SuppressFallbackEmote = false;
        if (this.SaveVisualSetFile(set))
        {
            this.controller.SetLocalStatus(
                $"Reset '{set.Name}': all options unchanged; emote inherits fallback.",
                StatusNoticeSeverity.Success);
        }
    }

    private void DrawVisualSetEmoteCombo(float columnWidth, VisualSet set)
    {
        var modDir = VisualSetModDirectory(set, this.controller.EmoteSourceModDirectory);
        this.EnsureChangedItems(modDir);
        var fallback = this.SelectedEmote(modDir);
        var emoteItems = this.changedItems.Where(item => item.IsEmote).ToList();
        var current = set.Emotes.Count > 0 ? set.Emotes[0] : null;
        var inheritsFallback = current is null && !set.SuppressFallbackEmote;
        var suppressesEmote = current is null && set.SuppressFallbackEmote;
        var fallbackLabel = fallback is null ? "none configured" : fallback.Name;
        var comboLabel = current is not null
            ? current.Name
            : suppressesEmote
                ? "Do not play an emote"
                : $"Inherit fallback — {fallbackLabel}";

        this.BeginVfxColumn(columnWidth);
        ImGui.TextUnformatted("Emote when this set starts");
        this.BeginVfxColumn(columnWidth);
        ImGui.SetNextItemWidth(columnWidth);
        if (SkinnedPanel.BeginCombo("##visual_set_emote", comboLabel))
        {
            if (ImGui.Selectable($"Inherit fallback — {fallbackLabel}", inheritsFallback))
            {
                set.Emotes.Clear();
                set.SuppressFallbackEmote = false;
                if (this.SaveVisualSetFile(set))
                {
                    this.controller.SetLocalStatus(
                        $"'{set.Name}' now inherits the fallback emote.",
                        StatusNoticeSeverity.Success);
                }
            }

            if (ImGui.Selectable("Do not play an emote", suppressesEmote))
            {
                set.Emotes.Clear();
                set.SuppressFallbackEmote = true;
                if (this.SaveVisualSetFile(set))
                {
                    this.controller.SetLocalStatus(
                        $"Emotes disabled for '{set.Name}'.",
                        StatusNoticeSeverity.Success);
                }
            }

            if (emoteItems.Count > 0)
                ImGui.Separator();

            foreach (var item in emoteItems)
            {
                var selected = current is not null && current.EmoteId == item.RowId;
                if (ImGui.Selectable(item.DisplayName, selected))
                {
                    set.SuppressFallbackEmote = false;
                    set.Emotes =
                    [
                        new ModEmoteTrigger { EmoteId = item.RowId, Name = item.DisplayName },
                    ];
                    if (this.SaveVisualSetFile(set))
                    {
                        this.controller.SetLocalStatus(
                            $"Emote for '{set.Name}': {item.DisplayName}.",
                            StatusNoticeSeverity.Success);
                    }
                }

                if (selected)
                    ImGui.SetItemDefaultFocus();
            }

            ImGui.EndCombo();
        }

        if (!string.IsNullOrWhiteSpace(this.changedItemsError))
        {
            this.BeginVfxColumn(columnWidth);
            ImGui.TextDisabled($"Mod emote list unavailable: {this.changedItemsError}");
        }
        else if (emoteItems.Count == 0)
        {
            this.BeginVfxColumn(columnWidth);
            ImGui.TextDisabled("No explicit emotes found; inherit or disable is still available.");
        }
    }

    private void EnsureVisualGroups(string modDir)
    {
        if (string.Equals(this.visualGroupsModDir, modDir, StringComparison.Ordinal))
            return;

        this.LoadVisualGroups(modDir);
    }

    private void LoadVisualGroups(string modDir)
    {
        this.visualGroupsModDir = modDir;
        var result = this.plugin.Penumbra.GetAvailableSettings(modDir);
        this.visualGroups = result.Success && result.Value is not null
            ? result.Value
            : new Dictionary<string, PenumbraOptionGroup>();
        this.visualGroupsError = result.Success ? string.Empty : result.Error;
    }

    private void RefreshVisualModOptions(string modDir)
    {
        this.LoadVisualGroups(modDir);
        this.LoadChangedItems(modDir);

        if (!string.IsNullOrWhiteSpace(this.visualGroupsError))
        {
            this.controller.SetStatus(this.visualGroupsError);
            return;
        }

        if (!string.IsNullOrWhiteSpace(this.changedItemsError))
            this.controller.SetStatus($"Refreshed VFX options; {this.changedItemsError}");
        else
            this.controller.SetLocalStatus($"Refreshed VFX options: {this.visualGroups.Count} groups.");
    }

    private bool MatchesVisualOptionFilter(string group, PenumbraOptionGroup optionGroup, VisualSet set)
    {
        var filter = this.visualOptionFilter.Trim();
        if (string.IsNullOrWhiteSpace(filter))
            return true;

        if (group.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || optionGroup.Type.ToString().Contains(filter, StringComparison.OrdinalIgnoreCase)
            || optionGroup.Options.Any(option => option.Contains(filter, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return set.OptionSelections.TryGetValue(group, out var selected)
            && !string.IsNullOrWhiteSpace(selected)
            && selected.Contains(filter, StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasVisualOverride(VisualSet set, string group)
        => set.OptionSelections.TryGetValue(group, out var selected)
            && !string.IsNullOrWhiteSpace(selected);

    private void ResetVisualSetEditor()
    {
        this.creatingVisualSet = false;
        this.focusVisualSetName = false;
        this.selectedVisualSetName = string.Empty;
        this.visualSetNameBuffer = string.Empty;
        this.visualOptionFilter = string.Empty;
        this.pendingResetVisualSetName = string.Empty;
        this.pendingDeleteVisualSetName = string.Empty;
        this.showOnlyOverriddenVisualGroups = false;
        this.visualGroupsModDir = string.Empty;
        this.visualGroups = new Dictionary<string, PenumbraOptionGroup>();
        this.visualGroupsError = string.Empty;
    }

    private void EnsureSelectedVisualSet(string modDir)
    {
        if (this.creatingVisualSet)
            return;

        if (!string.IsNullOrWhiteSpace(this.selectedVisualSetName)
            && this.SelectedVisualSet(modDir) is not null)
            return;

        var first = this.controller.VisualSetsForMod(modDir).FirstOrDefault();
        if (first is null)
        {
            this.creatingVisualSet = true;
            this.focusVisualSetName = true;
            this.selectedVisualSetName = string.Empty;
            this.visualSetNameBuffer = string.Empty;
            return;
        }

        this.selectedVisualSetName = first.Name;
        this.visualSetNameBuffer = this.selectedVisualSetName;
    }

    private VisualSet? SelectedVisualSet(string modDir)
        => this.creatingVisualSet
            ? null
            : this.controller.VisualSetsForMod(modDir).FirstOrDefault(set =>
                string.Equals(set.Name, this.selectedVisualSetName, StringComparison.OrdinalIgnoreCase));

    private void SaveVisualSet(string modDir)
    {
        var name = this.visualSetNameBuffer.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            this.controller.SetStatus("Enter a VFX set name first.");
            return;
        }

        if (XivAmpController.IsVisualSetDisabled(name))
        {
            this.controller.SetStatus("That VFX set name is reserved for the USE MOD DEFAULTS playlist option.");
            return;
        }

        var selected = this.SelectedVisualSet(modDir);
        var oldName = selected?.Name ?? string.Empty;
        var isRename = !string.IsNullOrWhiteSpace(oldName)
            && !string.Equals(oldName, name, StringComparison.Ordinal);
        if (this.creatingVisualSet && this.plugin.VisualSets.Exists(name, modDir))
        {
            this.controller.SetStatus($"A VFX set named '{name}' already exists.");
            return;
        }

        if (!this.creatingVisualSet
            && isRename
            && !string.Equals(oldName, name, StringComparison.OrdinalIgnoreCase)
            && this.plugin.VisualSets.Exists(name, modDir))
        {
            this.controller.SetStatus($"A VFX set named '{name}' already exists.");
            return;
        }

        var set = selected ?? new VisualSet();
        set.Name = name;
        set.ModDirectory = modDir;
        set.OptionSelections ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        set.Emotes ??= [];
        if (!this.SaveVisualSetFile(set, oldName))
            return;

        var savedPlaylists = Result<int>.Ok(0);
        if (isRename)
            savedPlaylists = this.RenameVisualSetReferences(oldName, name, modDir);

        this.selectedVisualSetName = name;
        this.visualSetNameBuffer = name;
        this.creatingVisualSet = false;
        this.focusVisualSetName = false;
        this.plugin.Save();
        var successMessage = string.IsNullOrWhiteSpace(oldName)
            ? $"Created VFX set '{name}'."
            : isRename
                ? $"Renamed VFX set '{oldName}' to '{name}'."
                : $"Saved VFX set '{name}'.";
        if (savedPlaylists.Success)
        {
            this.controller.SetLocalStatus(successMessage, StatusNoticeSeverity.Success);
        }
        else
        {
            this.controller.SetStatus(
                $"{successMessage.TrimEnd('.')} but saved playlists may need cleanup.",
                StatusNoticeSeverity.Warning);
        }
    }

    private void DeleteVisualSet(string modDir, string name)
    {
        var set = this.controller.VisualSetsForMod(modDir).FirstOrDefault(candidate =>
            string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
        if (set is null)
        {
            this.controller.SetStatus("VFX set no longer exists.");
            return;
        }

        try
        {
            if (!this.plugin.VisualSets.Delete(set.Name, modDir))
            {
                this.controller.SetStatus("VFX set no longer exists.");
                return;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Could not delete visual set {Name}.", set.Name);
            this.controller.SetStatus($"Could not delete VFX set '{set.Name}': {ex.Message}");
            return;
        }

        var activePlaylistChanged = false;
        if (this.ActivePlaylistUsesVisualMod(modDir)
            && string.Equals(this.plugin.Configuration.DefaultVisualSetName, set.Name, StringComparison.OrdinalIgnoreCase))
        {
            this.plugin.Configuration.DefaultVisualSetName = string.Empty;
            activePlaylistChanged = true;
        }

        if (this.ActivePlaylistUsesVisualMod(modDir))
        {
            foreach (var entry in this.plugin.Configuration.Playlist)
            {
                if (string.Equals(entry.VisualSetName, set.Name, StringComparison.OrdinalIgnoreCase))
                {
                    entry.VisualSetName = string.Empty;
                    activePlaylistChanged = true;
                }
            }
        }

        var savedPlaylists = this.plugin.PlaylistPresets.RewriteAll(preset =>
        {
            if (!PlaylistUsesVisualMod(preset, modDir))
                return false;

            var changed = false;
            if (string.Equals(preset.DefaultVisualSetName, set.Name, StringComparison.OrdinalIgnoreCase))
            {
                preset.DefaultVisualSetName = string.Empty;
                changed = true;
            }

            foreach (var entry in preset.Entries)
            {
                if (!string.Equals(entry.VisualSetName, set.Name, StringComparison.OrdinalIgnoreCase))
                    continue;

                entry.VisualSetName = string.Empty;
                changed = true;
            }

            return changed;
        });
        if (activePlaylistChanged && !savedPlaylists.Success)
            this.controller.MarkActivePlaylistModified();

        this.selectedVisualSetName = string.Empty;
        this.visualSetNameBuffer = string.Empty;
        this.creatingVisualSet = false;
        this.focusVisualSetName = false;
        this.EnsureSelectedVisualSet(modDir);
        this.plugin.Save();
        if (savedPlaylists.Success)
        {
            this.controller.SetLocalStatus($"Deleted VFX set '{set.Name}'.", StatusNoticeSeverity.Success);
        }
        else
        {
            this.controller.SetStatus(
                $"Deleted VFX set '{set.Name}', but saved playlists may need cleanup.",
                StatusNoticeSeverity.Warning);
        }
    }

    private Result<int> RenameVisualSetReferences(string oldName, string newName, string modDir)
    {
        var activePlaylistChanged = false;
        if (this.ActivePlaylistUsesVisualMod(modDir)
            && string.Equals(this.plugin.Configuration.DefaultVisualSetName, oldName, StringComparison.OrdinalIgnoreCase))
        {
            this.plugin.Configuration.DefaultVisualSetName = newName;
            activePlaylistChanged = true;
        }

        if (this.ActivePlaylistUsesVisualMod(modDir))
        {
            foreach (var entry in this.plugin.Configuration.Playlist)
            {
                if (string.Equals(entry.VisualSetName, oldName, StringComparison.OrdinalIgnoreCase))
                {
                    entry.VisualSetName = newName;
                    activePlaylistChanged = true;
                }
            }
        }

        var savedPlaylists = this.plugin.PlaylistPresets.RewriteAll(preset =>
        {
            if (!PlaylistUsesVisualMod(preset, modDir))
                return false;

            var changed = false;
            if (string.Equals(preset.DefaultVisualSetName, oldName, StringComparison.OrdinalIgnoreCase))
            {
                preset.DefaultVisualSetName = newName;
                changed = true;
            }

            foreach (var entry in preset.Entries)
            {
                if (!string.Equals(entry.VisualSetName, oldName, StringComparison.OrdinalIgnoreCase))
                    continue;

                entry.VisualSetName = newName;
                changed = true;
            }

            return changed;
        });
        if (activePlaylistChanged && !savedPlaylists.Success)
            this.controller.MarkActivePlaylistModified();

        return savedPlaylists;
    }

    private bool ActivePlaylistUsesVisualMod(string modDir)
        => StorageScope.SameMod(this.controller.EmoteSourceModDirectory, modDir);

    private static bool PlaylistUsesVisualMod(PlaylistPreset preset, string modDir)
    {
        var source = preset.DualSourceMode && !string.IsNullOrWhiteSpace(preset.AnimationModDirectory)
            ? preset.AnimationModDirectory
            : preset.SelectedModDirectory;
        return StorageScope.SameMod(source, modDir);
    }

    private bool SaveVisualSetFile(VisualSet set, string? originalName = null)
    {
        try
        {
            this.plugin.VisualSets.Save(set, originalName);
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Could not save visual set {Name}.", set.Name);
            this.controller.SetStatus($"Could not save VFX set '{set.Name}': {ex.Message}");
            return false;
        }
    }

    private void DrawChangedItems(float columnWidth)
    {
        // Refresh the cached list only when the emote-source mod changes (the IPC call is not
        // free, so we don't run it every frame). In dual mod setup this is the animation mod.
        var modDir = this.controller.EmoteSourceModDirectory;
        this.EnsureChangedItems(modDir);

        if (string.IsNullOrWhiteSpace(modDir))
            return;

        this.Section("fallback emote", columnWidth);
        this.BeginSetupColumn();
        ImGui.TextWrapped("Used when a track has no VFX set, or when its VFX set inherits this fallback.");

        var modDirKey = modDir;
        var emoteItems = this.changedItems.Where(item => item.IsEmote).ToList();
        this.BeginSetupColumn();
        const string noneLabel = "No fallback emote";
        var current = this.SelectedEmote(modDirKey);
        var comboLabel = current is null ? noneLabel : current.Name;

        ImGui.TextUnformatted("Fallback emote");
        this.BeginSetupColumn();
        ImGui.SetNextItemWidth(columnWidth);
        if (SkinnedPanel.BeginCombo("##playemote", comboLabel))
        {
            if (ImGui.Selectable(noneLabel, current is null))
                this.ClearModEmote(modDirKey);

            foreach (var item in emoteItems)
            {
                var isOn = current is not null && current.EmoteId == item.RowId;
                if (ImGui.Selectable(item.DisplayName, isOn))
                    this.SetModEmote(modDirKey, item);

                if (isOn)
                    ImGui.SetItemDefaultFocus();
            }

            ImGui.EndCombo();
        }

        if (!string.IsNullOrWhiteSpace(this.changedItemsError))
        {
            this.BeginSetupColumn();
            ImGui.TextDisabled($"Mod emote list unavailable: {this.changedItemsError}");
        }
        else if (emoteItems.Count == 0)
        {
            this.BeginSetupColumn();
            ImGui.TextDisabled("No emotes found in this mod. An existing fallback can still be cleared.");
        }
    }

    private ModEmoteTrigger? SelectedEmote(string modDir)
        => this.plugin.Configuration.ModEmoteSets.TryGetValue(modDir, out var list) && list.Count > 0
            ? list[0]
            : null;

    private void SetModEmote(string modDir, ChangedItem item)
    {
        if (string.IsNullOrWhiteSpace(modDir) || !item.IsEmote)
            return;

        this.plugin.Configuration.ModEmoteSets[modDir] =
        [
            new ModEmoteTrigger { EmoteId = item.RowId, Name = item.DisplayName },
        ];
        this.plugin.Save();
        this.controller.SetLocalStatus($"Fallback emote: {item.DisplayName}.", StatusNoticeSeverity.Success);
    }

    private void ClearModEmote(string modDir)
    {
        if (this.plugin.Configuration.ModEmoteSets.Remove(modDir))
        {
            this.plugin.Save();
            this.controller.SetLocalStatus("Fallback emote disabled.", StatusNoticeSeverity.Success);
        }
    }

    private void EnsureChangedItems(string modDir)
    {
        if (string.Equals(modDir, this.changedItemsModDir, StringComparison.Ordinal))
            return;

        this.LoadChangedItems(modDir);
    }

    private void LoadChangedItems(string modDir)
    {
        this.changedItemsModDir = modDir;
        var result = this.plugin.Penumbra.GetChangedItemsList(modDir);
        this.changedItems = result.Success && result.Value is not null ? result.Value : Array.Empty<ChangedItem>();
        this.changedItemsError = result.Success ? string.Empty : result.Error;
    }

    private static string VisualSetModDirectory(VisualSet set, string fallback)
        => !string.IsNullOrWhiteSpace(set.ModDirectory) ? set.ModDirectory : fallback;

    private void DrawContactLogo(string id, ContactLogo logo, Vector2 position, string link, string tooltip)
    {
        ImGui.SetCursorScreenPos(position);
        var size = logo.Size * SkinnedPanel.Scale;
        if (ImGui.InvisibleButton(id, size))
            Dalamud.Utility.Util.OpenLink(link);

        var hovered = ImGui.IsItemHovered();
        if (hovered)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);

        var tint = hovered ? Vector4.One : new Vector4(0.86f, 0.86f, 0.9f, 1);
        ImGui.GetWindowDrawList().AddImage(
            logo.Texture.Handle,
            position,
            position + size,
            Vector2.Zero,
            Vector2.One,
            ImGui.GetColorU32(tint));

        if (hovered)
            ImGui.SetTooltip(tooltip);
    }

    // Don't ask why I don't just load these at startup like normal human being...
    private void EnsureContactLogosLoaded()
    {
        if (this.contactLogosLoaded)
            return;

        this.contactLogosLoaded = true;
        this.nRootLogo = LoadContactLogo("n_root.png");
        this.koFiLogo = LoadContactLogo("kofi.png", 18);
    }

    private static ContactLogo? LoadContactLogo(string fileName, float? displayHeight = null)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var pluginDirectory = Path.GetDirectoryName(assembly.Location) ?? string.Empty;
        var path = Path.Combine(pluginDirectory, fileName);
        if (File.Exists(path))
        {
            try
            {
                using var stream = File.OpenRead(path);
                return LoadContactLogo(stream, fileName, displayHeight);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Could not load contact logo {FileName} from {Path}.", fileName, path);
            }
        }

        var resourceName = $"xivAMP.{fileName}";
        using var resource = assembly.GetManifestResourceStream(resourceName);
        if (resource is null)
            return null;

        try
        {
            return LoadContactLogo(resource, fileName, displayHeight);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Could not load embedded contact logo {FileName}.", fileName);
            return null;
        }
    }

    private static ContactLogo LoadContactLogo(Stream stream, string fileName, float? displayHeight)
    {
        var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        var texture = Plugin.TextureProvider.CreateFromRaw(
            RawImageSpecification.Rgba32(image.Width, image.Height),
            image.Data,
            $"xivAMP contact {fileName}");
        var size = new Vector2(image.Width, image.Height);
        if (displayHeight is > 0)
            size *= displayHeight.Value / size.Y;

        return new ContactLogo(texture, size);
    }

    private IEnumerable<PenumbraMod> FilteredMods()
        => this.FilteredMods(this.modFilter);

    private IEnumerable<PenumbraMod> FilteredMods(string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
            return this.controller.Mods;

        return this.controller.Mods.Where(mod =>
            mod.Directory.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || mod.Name.Contains(filter, StringComparison.OrdinalIgnoreCase));
    }

    private void OnSkinSelected(bool success, string path)
    {
        if (!success || string.IsNullOrWhiteSpace(path))
            return;

        this.plugin.Configuration.SelectedSkinPath = path;
        this.plugin.Save();
        this.plugin.LoadConfiguredSkin();
        if (string.IsNullOrWhiteSpace(this.plugin.Configuration.SelectedSkinPath))
        {
            this.controller.SetStatus("The selected skin could not be loaded; using the built-in skin.", StatusNoticeSeverity.Warning);
        }
        else
        {
            this.controller.SetLocalStatus($"Loaded skin '{Path.GetFileNameWithoutExtension(path)}'.", StatusNoticeSeverity.Success);
        }
    }

    private enum SettingsPage
    {
        General,
        Playback,
        Sources,
        PlaylistVfx,
    }

    private enum SourceChangeKind
    {
        MusicMod,
        AnimationMod,
        DualMode,
    }

    private readonly record struct PendingSourceChange(
        SourceChangeKind Kind,
        string Directory,
        bool Enabled,
        string Description);

    private sealed class ContactLogo(IDalamudTextureWrap texture, Vector2 size) : IDisposable
    {
        public IDalamudTextureWrap Texture { get; } = texture;

        public Vector2 Size { get; } = size;

        public void Dispose()
            => this.Texture.Dispose();
    }
}
