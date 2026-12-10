using Dalamud.Game.Command;
using Dalamud.Game.Config;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Interface.Windowing;
using System.Reflection;
using xivAMP.Services;
using xivAMP.Skin;
using xivAMP.Windows;

namespace xivAMP;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/xivamp";
    private const string ShortCommandName = "/xamp";
    private const ushort ChatWhite = 1;
    private const ushort ChatWinampOrange = 500;
    private const ushort ChatSuccess = 504;
    private const ushort ChatWarning = 31;
    private const ushort ChatError = 14;
    private const ushort ChatInfo = 517;
    internal const string DiscordUrl = "https://discord.gg/kxZMbP3C5B";
    internal const string KoFiUrl = "https://ko-fi.com/carpenukem";

    private readonly FileDialogManager fileDialogManager = new();
    private readonly XivAmpController controller;
    private readonly PlayerWindow playerWindow;
    private readonly SetupPopup settingsPanel;
    private readonly WinampSkinLoader skinLoader;
    private bool configDirty;
    private DateTime lastConfigSave;

    public Plugin()
    {
        this.Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        this.MigrateConfigurationLayout();
        this.Configuration.Folders ??= [];
        SetLayout.NormalizeFolders(this.Configuration.Folders, this.Configuration.Playlist.Count);

        // Mirror the display preference into PlaylistFormat before anything renders a name.
        PlaylistFormat.HiddenTrackNameTags = this.Configuration.HiddenTrackNameTags;
        var configDirectory = PluginInterface.GetPluginConfigDirectory();
        this.PlaylistPresets = new PlaylistPresetStorage(configDirectory, Log);
        this.VisualSets = new VisualSetStorage(configDirectory, Log);
        this.MigrateSavedPlaylistsToFiles();
        this.MigrateFlatPlaylistFilesToScopes();
        this.MigrateVisualSetsToFiles();
        this.MigrateFlatVisualSetFilesToScopes();
        this.Penumbra = new PenumbraService(PluginInterface, Log);
        this.Emotes = new EmoteService(Log);
        this.controller = new XivAmpController(this, Log, ObjectTable);
        this.controller.DiscardPersistedPlaybackState();
        this.skinLoader = new WinampSkinLoader(TextureProvider);
        this.CurrentSkin = this.skinLoader.CreateFallback();
        this.LoadConfiguredSkin();

        this.settingsPanel = new SetupPopup(this, this.controller, this.fileDialogManager);
        this.playerWindow = new PlayerWindow(this, this.controller);
        this.PlayerWindow = this.playerWindow;
        this.PlaylistWindow = new PlaylistWindow(this, this.controller);
        this.AddTracksWindow = new AddTracksWindow(this);
        this.SettingsWindow = new SettingsWindow(this, this.settingsPanel);
        this.SetEditor = new SetEditorWindow(this);
        this.VfxSetsWindow = new VfxSetsWindow(this, this.settingsPanel);
        this.WindowSystem.AddWindow(this.playerWindow);
        this.WindowSystem.AddWindow(this.PlaylistWindow);
        this.PlaylistWindow.RegisterPanels(this.WindowSystem);
        this.WindowSystem.AddWindow(this.AddTracksWindow);
        this.WindowSystem.AddWindow(this.SettingsWindow);
        this.WindowSystem.AddWindow(this.VfxSetsWindow);
        this.WindowSystem.AddWindow(this.SetEditor);

        CommandManager.AddHandler(CommandName, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "Toggle xivAMP. Also: /xivamp play|pause|stop|next|prev|reset.",
        });
        CommandManager.AddHandler(ShortCommandName, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "Toggle xivAMP. Also: /xamp play|pause|stop|next|prev|reset.",
        });

        PluginInterface.UiBuilder.Draw += this.DrawUi;
        PluginInterface.UiBuilder.OpenMainUi += this.ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi += this.OpenConfigUi;
        this.ApplyUiHidePreference();
        Framework.Update += this.OnFrameworkUpdate;

        this.Penumbra.PenumbraReady += this.OnPenumbraReady;
        if (!this.Penumbra.IsAvailable)
            Log.Warning("Penumbra IPC is not available. xivAMP will not be able to apply mod options.");
    }

    [PluginService]
    internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;

    [PluginService]
    internal static ICommandManager CommandManager { get; private set; } = null!;

    [PluginService]
    internal static IPlayerState PlayerState { get; private set; } = null!;

    [PluginService]
    internal static IObjectTable ObjectTable { get; private set; } = null!;

    [PluginService]
    internal static ITextureProvider TextureProvider { get; private set; } = null!;

    [PluginService]
    internal static IGameConfig GameConfig { get; private set; } = null!;

    [PluginService]
    internal static IFramework Framework { get; private set; } = null!;

    [PluginService]
    internal static IDataManager DataManager { get; private set; } = null!;

    [PluginService]
    internal static IPluginLog Log { get; private set; } = null!;

    [PluginService]
    internal static IChatGui ChatGui { get; private set; } = null!;

    internal Configuration Configuration { get; }

    internal PlaylistPresetStorage PlaylistPresets { get; }

    internal VisualSetStorage VisualSets { get; }

    internal PenumbraService Penumbra { get; }

    internal EmoteService Emotes { get; }

    internal XivAmpController Controller => this.controller;

    internal WinampSkin CurrentSkin { get; private set; }

    internal PlaylistWindow PlaylistWindow { get; }

    internal PlayerWindow PlayerWindow { get; }

    internal AddTracksWindow AddTracksWindow { get; }

    internal SettingsWindow SettingsWindow { get; }

    internal SetEditorWindow SetEditor { get; }

    internal VfxSetsWindow VfxSetsWindow { get; }

    internal WindowSystem WindowSystem { get; } = new("xivAMP");

    internal void CloseMainUi()
    {
        // Release here before closing the windows. Dalamud invokes Window.OnClose after it
        // observes IsOpen changing to false, so PlayerWindow.OnClose must not call back into
        // this method or the release status is published twice.
        try
        {
            this.controller.ReleaseControl();
        }
        catch (Exception ex)
        {
            // Closing must always succeed. A release failure cannot be allowed to leave the
            // user with a window they are unable to dismiss.
            Log.Error(ex, "Could not release mod control while closing.");
        }

        this.playerWindow.IsOpen = false;
        this.PlaylistWindow.IsOpen = false;
        this.PlaylistWindow.ClosePanels();
        this.SetEditor.IsOpen = false;
        this.AddTracksWindow.IsOpen = false;
        this.SettingsWindow.IsOpen = false;
        this.VfxSetsWindow.IsOpen = false;
    }

    public void Dispose()
    {
        try
        {
            // Release control over the music mod so no xivAMP settings linger after unload.
            this.controller.ReleaseControl();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not release mod control during dispose.");
        }

        this.Penumbra.PenumbraReady -= this.OnPenumbraReady;
        Framework.Update -= this.OnFrameworkUpdate;
        PluginInterface.UiBuilder.OpenMainUi -= this.ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi -= this.OpenConfigUi;
        PluginInterface.UiBuilder.Draw -= this.DrawUi;
        this.WindowSystem.RemoveAllWindows();
        this.settingsPanel.Dispose();
        this.CurrentSkin.Dispose();
        this.fileDialogManager.Reset();
        this.Penumbra.Dispose();
        CommandManager.RemoveHandler(ShortCommandName);
        CommandManager.RemoveHandler(CommandName);
        this.FlushConfig(force: true);
    }

    /// <summary>Mark the configuration dirty; it is flushed to disk at most once per second.</summary>
    internal void Save()
        => this.configDirty = true;

    internal void EchoStatus(string message, StatusNoticeSeverity severity)
    {
        if (!this.Configuration.ShowStatusMessagesInEchoChat)
            return;

        this.PrintToChat(message, severity);
    }

    /// <summary>
    /// Direct reply to a slash command. Always printed, unlike <see cref="EchoStatus"/>: the
    /// user typed something and is owed an answer, and the window they would otherwise read
    /// it in may well be closed. The echo toggle governs unsolicited playback updates.
    /// </summary>
    internal void EchoCommandReply(string message, StatusNoticeSeverity severity)
        => this.PrintToChat(message, severity);

    private void PrintToChat(string message, StatusNoticeSeverity severity)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        try
        {
            var messageColor = severity switch
            {
                StatusNoticeSeverity.Success => ChatSuccess,
                StatusNoticeSeverity.Warning => ChatWarning,
                StatusNoticeSeverity.Error => ChatError,
                _ => ChatInfo,
            };
            var statusMessage = new SeStringBuilder()
                .AddUiForeground(ChatWhite)
                .AddText("[xiv")
                .AddUiForegroundOff()
                .AddUiForeground(ChatWinampOrange)
                .AddText("AMP")
                .AddUiForegroundOff()
                .AddUiForeground(ChatWhite)
                .AddText("]")
                .AddUiForegroundOff()
                .AddText(" ")
                .AddUiForeground(messageColor)
                .AddText(message)
                .AddUiForegroundOff()
                .BuiltString;

            ChatGui.Print(statusMessage);
        }
        catch (Exception ex)
        {
            Log.Warning("Could not show xivAMP status in Dalamud chat: {Error}", ex.Message);
        }
    }

    /// <summary>
    /// Keep the xivAMP windows on screen when the game HUD is hidden (e.g. the "/hud" toggle
    /// or screenshot mode), per the user's setting. Otherwise Dalamud hides them with the HUD.
    /// </summary>
    internal void ApplyUiHidePreference()
        => PluginInterface.UiBuilder.DisableAutomaticUiHide = this.Configuration.KeepUiWhenHudHidden;

    private void FlushConfig(bool force = false)
    {
        if (!this.configDirty)
            return;

        var now = DateTime.UtcNow;
        if (!force && (now - this.lastConfigSave).TotalSeconds < 1)
            return;

        this.configDirty = false;
        this.lastConfigSave = now;
        PluginInterface.SavePluginConfig(this.Configuration);
    }

    internal void LoadConfiguredSkin()
    {
        // Pre-upscale the sheets to the chosen render scale (1x/2x) so they stay pixel-crisp.
        var textureScale = Math.Clamp((int)MathF.Round(SkinHelper.SkinScale(this.Configuration)), 1, 2);

        var defaultSkinPath = this.DefaultSkinPath();
        var skinPath = string.IsNullOrWhiteSpace(this.Configuration.SelectedSkinPath)
            ? defaultSkinPath
            : this.Configuration.SelectedSkinPath;
        var result = this.skinLoader.Load(skinPath, textureScale);
        if (!result.Success && !string.Equals(skinPath, defaultSkinPath, StringComparison.OrdinalIgnoreCase))
        {
            result = this.skinLoader.Load(defaultSkinPath, textureScale);
            if (result.Success)
            {
                this.Configuration.SelectedSkinPath = string.Empty;
                this.Save();
            }
        }

        if (!result.Success)
        {
            result = this.skinLoader.LoadEmbeddedDefault(textureScale);
            if (result.Success)
            {
                this.Configuration.SelectedSkinPath = string.Empty;
                this.Save();
            }
        }

        this.CurrentSkin.Dispose();
        if (result.Success && result.Value is not null)
        {
            this.CurrentSkin = result.Value;
            this.controller?.SetLocalStatus(string.IsNullOrWhiteSpace(result.Value.SourcePath)
                ? "Using built-in skin."
                : $"Loaded skin {result.Value.Name}.");
            return;
        }

        this.CurrentSkin = this.skinLoader.CreateFallback("Fallback");
        this.controller?.SetStatus(result.Error);
    }

    private string DefaultSkinPath()
    {
        var pluginDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? string.Empty;
        return Path.Combine(pluginDirectory, "Skins", "base-2.91.wsz");
    }

    private void OnPenumbraReady()
    {
        try
        {
            this.controller.ReloadPenumbraData();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not reload Penumbra data after it initialized.");
        }
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        this.controller.UpdateMovementStop();
        this.controller.UpdatePlaybackEmote();
        this.controller.UpdateModAvailability();
    }

    private void OnCommand(string command, string args)
    {
        var argument = args.Trim();
        if (argument.Length == 0)
        {
            this.ToggleMainUi();
            return;
        }

        switch (argument.ToLowerInvariant())
        {
            case "reset":
                this.ResetWindowPositions();
                return;

            case "play":
                this.RunTransport(() => this.controller.ApplyCurrent());
                return;

            case "pause":
                this.RunTransport(() => this.controller.PauseCurrent());
                return;

            case "stop":
                this.RunTransport(() => this.controller.StopCurrent());
                return;

            case "next":
                this.RunTransport(() => this.controller.ApplyRelative(1));
                return;

            case "prev":
            case "previous":
                this.RunTransport(() => this.controller.ApplyRelative(-1));
                return;

            case "help":
                this.EchoCommandReply(TransportHelp, StatusNoticeSeverity.Info);
                return;

            default:
                // Never fall through to the toggle: silently opening or closing the window
                // after a typo in a macro is worse than saying nothing happened.
                this.EchoCommandReply($"Unknown command '{argument}'. {TransportHelp}", StatusNoticeSeverity.Warning);
                return;
        }
    }

    private const string TransportHelp =
        "Usage: /xamp [play|pause|stop|next|prev|reset].";

    /// <summary>
    /// Run a transport action from a command. Playback control is UI-bound - closing the
    /// window releases the mod - so a transport command has to bring the UI back first or
    /// it would act on released control.
    /// </summary>
    private void RunTransport(Action action)
    {
        if (!this.playerWindow.IsOpen)
            this.ToggleMainUi();

        action();
    }

    /// <summary>
    /// Recentre the player and re-dock the playlist. The skinned titlebar is the only drag
    /// handle, so a window parked off-screen cannot be recovered by dragging - this is the
    /// way back.
    /// </summary>
    internal void ResetWindowPositions()
    {
        this.Configuration.PlaylistDocked = true;
        this.Configuration.HasPlaylistWindowPosition = false;
        this.Configuration.PlaylistWindowX = 0;
        this.Configuration.PlaylistWindowY = 0;
        this.Configuration.HasAddPopupPosition = false;
        this.Configuration.AddPopupX = 0;
        this.Configuration.AddPopupY = 0;
        this.Save();

        this.playerWindow.RequestPositionReset();
        this.PlaylistWindow.RequestPositionReset();

        if (!this.playerWindow.IsOpen)
            this.ToggleMainUi();

        this.controller.SetLocalStatus("Window positions reset.");
    }

    private void OpenConfigUi()
    {
        this.playerWindow.IsOpen = true;
        if (this.Configuration.PlaylistWindowVisible)
            this.PlaylistWindow.IsOpen = true;

        this.VfxSetsWindow.IsOpen = false;
        this.SettingsWindow.IsOpen = true;
    }

    private void DrawUi()
    {
        this.WindowSystem.Draw();
        this.fileDialogManager.Draw();
        this.FlushConfig();
    }

    private void ToggleMainUi()
    {
        if (this.playerWindow.IsOpen)
        {
            this.CloseMainUi();
            return;
        }

        this.playerWindow.IsOpen = true;
        if (this.Configuration.PlaylistWindowVisible)
            this.PlaylistWindow.IsOpen = true;
    }

    internal void ToggleSettingsWindow()
    {
        if (!this.playerWindow.IsOpen)
            this.playerWindow.IsOpen = true;

        var opening = !this.SettingsWindow.IsOpen;
        this.SettingsWindow.IsOpen = opening;
        if (opening)
            this.VfxSetsWindow.IsOpen = false;
    }

    internal void OpenSettingsWindow()
    {
        if (!this.playerWindow.IsOpen)
            this.playerWindow.IsOpen = true;

        this.VfxSetsWindow.IsOpen = false;
        this.SettingsWindow.IsOpen = true;
    }

    internal void OpenPlaylistSettingsWindow()
    {
        this.settingsPanel.SelectPlaylistSettings();
        this.OpenSettingsWindow();
    }

    private void MigrateConfigurationLayout()
    {
        if (this.Configuration.Version >= Configuration.CurrentVersion)
            return;

        // The former single-page settings panel encouraged tall saved window sizes. The
        // tabbed layout is intentionally compact, so trim that legacy height once while
        // continuing to respect any resizing the user does after this migration.
        this.Configuration.SetupPopupHeight = Math.Clamp(this.Configuration.SetupPopupHeight, 305, 340);
        this.Configuration.Version = Configuration.CurrentVersion;
        PluginInterface.SavePluginConfig(this.Configuration);
    }

    private void MigrateSavedPlaylistsToFiles()
    {
        if (this.Configuration.SavedPlaylists.Count == 0)
            return;

        var result = this.PlaylistPresets.MigrateFromConfig(this.Configuration.SavedPlaylists);
        if (!result.Success)
        {
            Log.Warning("Could not migrate saved playlist presets: {Error}", result.Error);
            return;
        }

        this.Configuration.SavedPlaylists.Clear();
        PluginInterface.SavePluginConfig(this.Configuration);
        Log.Information(
            "Migrated {Count} saved playlist preset(s) to {Directory}.",
            result.Value,
            this.PlaylistPresets.PlaylistsDirectory);
    }

    private void MigrateFlatPlaylistFilesToScopes()
    {
        var result = this.PlaylistPresets.MigrateFlatFilesToScopes();
        if (!result.Success)
        {
            Log.Warning("Could not migrate all flat playlist preset files: {Error}", result.Error);
            return;
        }

        if (result.Value > 0)
        {
            Log.Information(
                "Migrated {Count} flat playlist preset file(s) into mod-scoped folders.",
                result.Value);
        }
    }

    private void MigrateVisualSetsToFiles()
    {
        if (this.Configuration.VisualSets.Count == 0)
            return;

        var result = this.VisualSets.MigrateFromConfig(this.Configuration.VisualSets);
        if (!result.Success)
        {
            Log.Warning("Could not migrate visual sets: {Error}", result.Error);
            return;
        }

        this.Configuration.VisualSets.Clear();
        PluginInterface.SavePluginConfig(this.Configuration);
        Log.Information(
            "Migrated {Count} visual set(s) to {Directory}.",
            result.Value,
            this.VisualSets.VisualSetsDirectory);
    }

    private void MigrateFlatVisualSetFilesToScopes()
    {
        var result = this.VisualSets.MigrateFlatFilesToScopes();
        if (!result.Success)
        {
            Log.Warning("Could not migrate all flat visual set files: {Error}", result.Error);
            return;
        }

        if (result.Value > 0)
        {
            Log.Information(
                "Migrated {Count} flat visual set file(s) into mod-scoped folders.",
                result.Value);
        }
    }
}
