using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using xivAMP.Services;
using xivAMP.Skin;

namespace xivAMP.Windows;

public sealed class PlaylistWindow : Window
{
    private static readonly Vector2 MinSize = new(275, 232);
    private static readonly Vector2 RemovePopupSize = new(320, 110);
    private static readonly Vector2 ClearPopupSize = new(270, 105);
    private const float WidthStep = 25;
    private const float HeightStep = 29;
    private const float ShadeHeight = 14;
    private const float DockSnapDistance = 26;

    private readonly Plugin plugin;
    private readonly XivAmpController controller;
    private string renameBuffer = string.Empty;
    private PlaylistEntry? renameMenuEntry;
    private string addFilter = string.Empty;
    private string addGroupFilter = string.Empty;
    private string addGroup = string.Empty;
    private readonly HashSet<string> checkedAddOptions = new(StringComparer.OrdinalIgnoreCase);
    private float addScrollOffset;
    private bool draggingAddScrollbar;
    private float addScrollbarDragStartY;
    private float addScrollbarDragStartOffset;
    private float addGroupScrollOffset;
    private bool draggingAddGroupScrollbar;
    private float addGroupScrollbarDragStartY;
    private float addGroupScrollbarDragStartOffset;
    private bool remMenuOpen;
    private int remMenuOpenedFrame = -1;
    private Vector2 remMenuPosition;
    private bool miscMenuOpen;
    private int miscMenuOpenedFrame = -1;
    private Vector2 miscMenuPosition;
    private bool listMenuOpen;
    private int listMenuOpenedFrame = -1;
    private Vector2 listMenuPosition;
    private int fileInfoPopupIndex = -1;
    private bool pendingFileInfoPopup;
    private bool fileInfoPopupOpen;
    private Vector2? dockedPosition;
    private Vector2 lastViewportSize;
    private bool pendingPositionReset;
    private bool draggingTitlebar;
    private Vector2 titlebarDragOffset;
    private float scrollOffset;
    private bool draggingScrollbar;
    private float scrollbarDragStartY;
    private float scrollbarDragStartOffset;
    private bool resizing;
    private Vector2 resizeStartMouse;
    private Vector2 resizeStartSize;
    private int lastScrolledToIndex = -1;
    private float shadeScrollOffset;
    private string playlistSearch = string.Empty;
    private bool playlistSearchVisible;
    private bool focusPlaylistSearch;
    private readonly List<PlaylistEntry> selection = new();
    private int selectionAnchor = -1;
    private SelectionAction pendingSelectionAction = SelectionAction.None;
    private PlaylistSortMode? pendingSortMode;
    private bool pendingSortDescending;
    private bool pendingReverse;
    private readonly List<PlaylistEntry> pendingSelectionEntries = new();
    private readonly List<PlaylistEntry> pendingRemoveEntries = new();
    private readonly List<PlaylistEntry> pendingCropEntries = new();
    private bool pendingCropPopup;
    private int pendingRescanInfoIndex = -1;
    private bool pendingRescanAll;
    private bool pendingRemovePopup;
    private bool pendingToggleSettings;
    private bool trackContextMenuOpen;
    private bool closePlaylistSearchAfterDraw;
    private bool suppressSearchButtonRelease;

    public PlaylistWindow(Plugin plugin, XivAmpController controller)
        : base("xivAMP Playlist###xivAMPPlaylist", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoBackground)
    {
        this.plugin = plugin;
        this.controller = controller;
        this.Size = SkinHelper.Scaled(plugin.Configuration, this.BaseSize());
        this.SizeCondition = ImGuiCond.Always;
    }

    public override void PreDraw()
    {
        // Allow the shaded playlist to collapse below ImGui's default 32px minimum,
        // and zero the padding so the thin window's content area stays valid.
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);

        // Zero the window border so its inset clip rect doesn't crop the right/bottom of the
        // playlist sprites (same fix as the player window).
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);

        this.IsOpen = this.plugin.Configuration.PlaylistWindowVisible && this.plugin.PlayerWindow.IsOpen;
        this.Size = SkinHelper.Scaled(this.plugin.Configuration, this.CurrentSize());

        // Dragging the titlebar: follow the live cursor. Snap back to docked if dragged close
        // to the docked slot (just below the main window); otherwise undock and remember pos.
        var screenSize = SkinHelper.ScreenSize(this.plugin.Configuration, this.CurrentSize());

        if (this.pendingPositionReset)
        {
            // Docked again, so the playlist simply follows the recentred player.
            this.pendingPositionReset = false;
            this.draggingTitlebar = false;
            this.lastViewportSize = ImGui.GetMainViewport().WorkSize;
        }

        // See PlayerWindow: re-clamp on a viewport resize. A docked playlist follows the
        // player and corrects itself, so only the free position needs rescuing here.
        var viewportSize = ImGui.GetMainViewport().WorkSize;
        if (viewportSize != this.lastViewportSize)
        {
            this.lastViewportSize = viewportSize;
            if (!this.plugin.Configuration.PlaylistDocked && this.plugin.Configuration.HasPlaylistWindowPosition)
            {
                var rescued = SkinHelper.ClampToScreen(
                    new Vector2(this.plugin.Configuration.PlaylistWindowX, this.plugin.Configuration.PlaylistWindowY),
                    screenSize);
                this.plugin.Configuration.PlaylistWindowX = rescued.X;
                this.plugin.Configuration.PlaylistWindowY = rescued.Y;
                this.Position = rescued;
                this.PositionCondition = ImGuiCond.Always;
                return;
            }
        }

        if (this.draggingTitlebar)
        {
            var target = SkinHelper.ClampToScreen(ImGui.GetIO().MousePos - this.titlebarDragOffset, screenSize);
            var snap = DockSnapDistance * SkinHelper.SkinScale(this.plugin.Configuration);
            if (this.dockedPosition is { } dock && Vector2.Distance(target, dock) <= snap)
            {
                this.plugin.Configuration.PlaylistDocked = true;
                this.Position = dock;
            }
            else
            {
                this.plugin.Configuration.PlaylistDocked = false;
                this.plugin.Configuration.HasPlaylistWindowPosition = true;
                this.plugin.Configuration.PlaylistWindowX = target.X;
                this.plugin.Configuration.PlaylistWindowY = target.Y;
                this.Position = target;
            }

            this.PositionCondition = ImGuiCond.Always;
            return;
        }

        if (this.plugin.Configuration.PlaylistDocked)
        {
            if (this.dockedPosition is { } position)
            {
                this.Position = position;
                this.PositionCondition = ImGuiCond.Always;
            }
        }
        else if (this.plugin.Configuration.HasPlaylistWindowPosition)
        {
            this.Position = SkinHelper.ClampToScreen(
                new Vector2(this.plugin.Configuration.PlaylistWindowX, this.plugin.Configuration.PlaylistWindowY),
                screenSize);
            this.PositionCondition = ImGuiCond.Always;
        }
    }

    public override void PostDraw()
    {
        ImGui.PopStyleVar(3);
    }

    private Vector2 CurrentSize()
    {
        var baseSize = this.BaseSize();
        return this.plugin.Configuration.PlaylistWindowShade
            ? new Vector2(baseSize.X, ShadeHeight)
            : baseSize;
    }

    public override void Draw()
    {
        var scale = SkinHelper.SkinScale(this.plugin.Configuration);
        var origin = ImGui.GetWindowPos();
        var baseSize = this.BaseSize();
        this.UpdateDocking(scale);
        var searchButtonPos = origin + new Vector2(72, baseSize.Y - 30) * scale;
        var searchButtonSize = new Vector2(22, 18) * scale;
        var searchClosePressed = this.playlistSearchVisible
            && ImGui.IsMouseClicked(ImGuiMouseButton.Left)
            && IsInRect(ImGui.GetIO().MousePos, searchButtonPos, searchButtonPos + searchButtonSize);
        if (searchClosePressed)
        {
            this.suppressSearchButtonRelease = true;
            this.ClosePlaylistSearch();
        }
        var searchCloseConsumed = this.suppressSearchButtonRelease;

        // Keep any drawing/handler exception from escaping Draw and unbalancing ImGui.
        try
        {
            this.HandlePlaylistTitlebarDrag(origin, baseSize, scale);

            if (this.plugin.Configuration.PlaylistWindowShade)
            {
                this.DrawPlaylistShade(origin, baseSize, scale);
                return;
            }

            var size = baseSize * scale;
            this.DrawChrome(origin, size, scale);

            var listOrigin = origin + new Vector2(12, 23) * scale;
            var listSize = this.ListSize(baseSize) * scale;
            var playlistInteractive = !this.playlistSearchVisible
                && !this.trackContextMenuOpen
                && !this.remMenuOpen
                && !this.miscMenuOpen
                && !this.listMenuOpen
                && !this.fileInfoPopupOpen;
            this.DrawRows(listOrigin, listSize, scale, playlistInteractive);
            this.DrawScrollbar(listOrigin, listSize, scale, this.plugin.Configuration.Playlist.Count, playlistInteractive);
            if (this.playlistSearchVisible)
                this.DrawPlaylistSearch(listOrigin, listSize, scale);

            this.DrawBottomButtons(origin, baseSize, scale, searchCloseConsumed);
            if (this.suppressSearchButtonRelease && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
                this.suppressSearchButtonRelease = false;
            this.DrawRemMenu(scale);
            this.DrawMiscMenu(scale);
            this.DrawListMenu(scale);
            this.DrawPlaylistInfo(origin, baseSize, scale);
            if (this.closePlaylistSearchAfterDraw)
            {
                this.closePlaylistSearchAfterDraw = false;
                if (this.playlistSearchVisible)
                    this.ClosePlaylistSearch();
            }

            this.DrawTitleBarButtons(origin, baseSize, scale);

            this.ProcessPendingTrackActions();
            this.HandleResize(origin, baseSize, scale);
            this.DrawRemovePopup();
            this.DrawCropPopup();
            this.DrawMiscPopup();
            this.DrawFileInfoPopup(scale);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "xivAMP playlist window draw failed.");
            this.controller.SetStatus($"Error: {ex.Message}");
        }
    }

    private void HandlePlaylistTitlebarDrag(Vector2 origin, Vector2 baseSize, float scale)
    {
        // Drag the playlist titlebar to move it. Dragging away from the docked slot undocks it;
        // PreDraw re-docks (snaps) if it's brought back near the slot. The actual positioning is
        // done in PreDraw from the live cursor (so it tracks tightly, like the main window).
        var barHeight = (this.plugin.Configuration.PlaylistWindowShade ? ShadeHeight : 20f) * scale;
        var dragWidth = MathF.Max(0, (baseSize.X - 25) * scale); // leave the collapse/close buttons clickable
        var mouse = ImGui.GetIO().MousePos;
        var hovered = mouse.X >= origin.X && mouse.X <= origin.X + dragWidth
            && mouse.Y >= origin.Y && mouse.Y <= origin.Y + barHeight;

        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            this.draggingTitlebar = true;
            this.titlebarDragOffset = mouse - origin;
        }
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            if (this.plugin.Configuration.ShowHoverHints)
                ImGui.SetTooltip("Drag to move playlist");
        }

        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            if (this.draggingTitlebar)
                this.plugin.Save();

            this.draggingTitlebar = false;
        }
    }

    private void DrawTitleBarButtons(Vector2 origin, Vector2 baseSize, float scale)
    {
        var shadeTooltip = this.plugin.Configuration.PlaylistWindowShade ? "Restore playlist" : "Minimize playlist";
        if (SkinButton.Draw(this.plugin.CurrentSkin, "shade_playlist", "PLAYLIST_COLLAPSE_SELECTED", origin + new Vector2(baseSize.X - 21, 3) * scale, new Vector2(9, 9) * scale, this.Hint(shadeTooltip)))
            this.ToggleShade();

        if (SkinButton.Draw(this.plugin.CurrentSkin, "close_playlist", "PLAYLIST_CLOSE_SELECTED", origin + new Vector2(baseSize.X - 11, 3) * scale, new Vector2(9, 9) * scale, this.Hint("Close playlist")))
        {
            this.plugin.Configuration.PlaylistWindowVisible = false;
            this.plugin.Save();
            this.IsOpen = false;
        }
    }

    private void ToggleShade()
    {
        this.plugin.Configuration.PlaylistWindowShade = !this.plugin.Configuration.PlaylistWindowShade;
        this.plugin.Save();
        this.Size = SkinHelper.Scaled(this.plugin.Configuration, this.CurrentSize());
    }

    private void DrawPlaylistShade(Vector2 origin, Vector2 baseSize, float scale)
    {
        var width = baseSize.X;
        var colors = this.plugin.CurrentSkin.PlaylistColors;

        // Dedicated windowshade title bar from PLEDIT.bmp: fixed 25px left cap,
        // stretched middle (black title display), fixed 50px right cap that bakes the
        // mini scrollbar + collapse + close buttons.
        if (this.plugin.CurrentSkin.HasPlaylistTexture)
        {
            SkinRenderer.DrawSprite(this.plugin.CurrentSkin, "PLAYLIST_SHADE_LEFT", origin, new Vector2(25, ShadeHeight) * scale);
            SkinRenderer.TileHorizontal(this.plugin.CurrentSkin, "PLAYLIST_SHADE_MIDDLE", origin + new Vector2(25, 0) * scale, Math.Max(0, width - 75) * scale, scale);
            SkinRenderer.DrawSprite(this.plugin.CurrentSkin, "PLAYLIST_SHADE_RIGHT", origin + new Vector2(width - 50, 0) * scale, new Vector2(50, ShadeHeight) * scale);
        }
        else
        {
            var dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(origin, origin + new Vector2(width, ShadeHeight) * scale, ImGui.GetColorU32(colors.Background));
            dl.AddRect(origin, origin + new Vector2(width, ShadeHeight) * scale, ImGui.GetColorU32(new Vector4(0.72f, 0.72f, 0.82f, 1.0f)));
        }

        // Running track label (with playlist position), in the "now playing" colour.
        var entry = this.controller.AppliedEntry() ?? this.controller.CurrentEntry();
        var index = this.plugin.Configuration.CurrentIndex;
        var label = entry is null
            ? "xivAMP playlist"
            : (index >= 0 ? $"{index + 1}. {entry.Label}" : entry.Label);

        // Title + time use the Winamp bitmap font (TEXT.bmp), like the main window
        // track display. The font is 5x6px, so it sits cleanly in the 14px bar.
        var barHeight = ShadeHeight * scale;
        var fontTop = origin.Y + (barHeight - 6 * scale) * 0.5f;

        // Time at the right of the black display, just before the right cap's controls.
        var timeLabel = this.ShadeTimeLabel();
        var displayRight = width - 54f;
        if (!string.IsNullOrEmpty(timeLabel))
        {
            var timeWidthPx = timeLabel.Length * 5f;
            var timeX = origin.X + (displayRight - timeWidthPx) * scale;
            if (!SkinTextRenderer.DrawText(this.plugin.CurrentSkin, timeLabel, new Vector2(timeX, fontTop), timeWidthPx * scale, scale))
            {
                var ts = ImGui.CalcTextSize(timeLabel);
                ImGui.GetWindowDrawList().AddText(new Vector2(timeX, origin.Y + (barHeight - ts.Y) * 0.5f), ImGui.GetColorU32(colors.Current), timeLabel);
            }

            displayRight -= timeWidthPx + 4;
        }

        // Scrolling track title in the bitmap font.
        var titleX = origin.X + 6 * scale;
        var titleMaxWidth = Math.Max(0, displayRight - 6) * scale;
        if (!SkinTextRenderer.DrawScrollingText(this.plugin.CurrentSkin, label, new Vector2(titleX, fontTop), titleMaxWidth, scale, ref this.shadeScrollOffset))
            this.DrawShadeScrollingText(label, new Vector2(titleX, origin.Y), titleMaxWidth, barHeight, ImGui.GetColorU32(colors.Current));

        // Collapse + close (overlaid on the right cap's baked buttons for press feedback).
        this.DrawTitleBarButtons(origin, baseSize, scale);
    }

    private void DrawShadeScrollingText(string text, Vector2 pos, float maxWidth, float height, uint color)
    {
        if (maxWidth <= 0 || string.IsNullOrEmpty(text))
            return;

        var drawList = ImGui.GetWindowDrawList();
        var textSize = ImGui.CalcTextSize(text);
        var y = pos.Y + MathF.Max(0, (height - textSize.Y) * 0.5f);
        ImGui.PushClipRect(pos, new Vector2(pos.X + maxWidth, pos.Y + height), true);

        if (textSize.X <= maxWidth)
        {
            this.shadeScrollOffset = 0;
            drawList.AddText(new Vector2(pos.X, y), color, text);
        }
        else
        {
            const string separator = "    ";
            var loop = text + separator;
            var loopWidth = ImGui.CalcTextSize(loop).X;
            this.shadeScrollOffset += ImGui.GetIO().DeltaTime * 30f;
            if (this.shadeScrollOffset >= loopWidth)
                this.shadeScrollOffset -= loopWidth;

            drawList.AddText(new Vector2(pos.X - this.shadeScrollOffset, y), color, loop);
            drawList.AddText(new Vector2(pos.X - this.shadeScrollOffset + loopWidth, y), color, loop);
        }

        ImGui.PopClipRect();
    }

    private string ShadeTimeLabel()
    {
        if (this.plugin.Configuration.IsStopped
            || string.IsNullOrWhiteSpace(this.plugin.Configuration.LastAppliedOptionName)
            || this.plugin.Configuration.LastAppliedAtUtc == default)
            return string.Empty;

        var appliedEntry = this.controller.AppliedEntry() ?? this.controller.CurrentEntry();
        var duration = appliedEntry?.DurationSeconds ?? 0;

        var elapsed = this.plugin.Configuration.EstimatedSeekOffsetSeconds
            + (DateTime.UtcNow - this.plugin.Configuration.LastAppliedAtUtc).TotalSeconds;
        if (duration > 0)
            elapsed = Math.Min(elapsed, duration);

        var time = TimeSpan.FromSeconds(Math.Max(0, elapsed));
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }

    public void DockTo(Vector2 position)
        => this.dockedPosition = position;

    private void OpenPlaylistSearch()
    {
        this.closePlaylistSearchAfterDraw = false;
        this.playlistSearchVisible = true;
        this.focusPlaylistSearch = true;
    }

    private void ClosePlaylistSearch()
    {
        this.closePlaylistSearchAfterDraw = false;
        this.playlistSearch = string.Empty;
        this.playlistSearchVisible = false;
        this.focusPlaylistSearch = false;
    }

    private void DrawPlaylistSearch(Vector2 origin, Vector2 size, float scale)
    {
        var colors = this.plugin.CurrentSkin.PlaylistColors;
        var barHeight = 22 * scale;
        var spacing = 2 * scale;
        var rowHeight = PlaylistRowHeight(scale);
        var matches = this.SearchPlaylistIndices();
        var availableRows = Math.Max(1, (int)((size.Y - barHeight - spacing) / rowHeight));
        var resultRows = string.IsNullOrWhiteSpace(this.playlistSearch)
            ? 1
            : Math.Min(matches.Count == 0 ? 1 : matches.Count, Math.Min(7, availableRows));
        var resultHeight = resultRows * rowHeight;
        var panelSize = new Vector2(size.X, barHeight + spacing + resultHeight);
        var opaqueBackground = colors.Background;
        opaqueBackground.W = 1;

        ImGui.SetNextWindowPos(origin, ImGuiCond.Always);
        ImGui.SetNextWindowSize(panelSize, ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(3, 1) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(3, 0) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(3, 1) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, opaqueBackground);
        ImGui.PushStyleColor(ImGuiCol.Text, colors.Text);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, colors.Background);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, colors.SelectedBackground);
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, colors.Background);
        ImGui.PushStyleColor(ImGuiCol.Border, colors.SelectedBackground);
        ImGui.PushStyleColor(ImGuiCol.Button, colors.Background);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, colors.SelectedBackground);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, colors.SelectedBackground);

        var visible = ImGui.Begin(
            "##xivamp_playlist_search",
            ImGuiWindowFlags.NoTitleBar
            | ImGuiWindowFlags.NoResize
            | ImGuiWindowFlags.NoMove
            | ImGuiWindowFlags.NoScrollbar
            | ImGuiWindowFlags.NoScrollWithMouse
            | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.NoNavFocus);
        var searchHovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows);

        if (visible)
        {
            ImGui.SetWindowFontScale(scale);
            if (this.focusPlaylistSearch)
            {
                ImGui.SetKeyboardFocusHere();
                this.focusPlaylistSearch = false;
            }

            var closeWidth = 18 * scale;
            var inputWidth = MathF.Max(40 * scale, ImGui.GetContentRegionAvail().X - closeWidth - 3 * scale);
            ImGui.SetNextItemWidth(inputWidth);
            ImGui.InputTextWithHint(
                "##playlist_search_input",
                "FIND TRACK IN PLAYLIST",
                ref this.playlistSearch,
                128);
            if (this.plugin.Configuration.ShowHoverHints && ImGui.IsItemHovered())
                ImGui.SetTooltip("Type a track name");

            ImGui.SameLine(0, 3 * scale);
            if (ImGui.Button("X##close_playlist_search", new Vector2(closeWidth, ImGui.GetFrameHeight())))
                this.ClosePlaylistSearch();
            if (this.plugin.Configuration.ShowHoverHints && ImGui.IsItemHovered())
                ImGui.SetTooltip("Close search");

            if (this.playlistSearchVisible)
            {
                var resultOrigin = origin + new Vector2(3 * scale, barHeight + spacing);
                var resultSize = new Vector2(size.X - 6 * scale, resultHeight);
                this.DrawPlaylistSearchResults(resultOrigin, resultSize, scale, matches);
            }
        }

        ImGui.End();
        ImGui.PopStyleColor(9);
        ImGui.PopStyleVar(7);

        if (!searchHovered
            && (ImGui.IsMouseClicked(ImGuiMouseButton.Left)
                || ImGui.IsMouseClicked(ImGuiMouseButton.Right)))
        {
            this.closePlaylistSearchAfterDraw = true;
        }
    }

    private List<int> SearchPlaylistIndices()
    {
        var search = this.playlistSearch.Trim();
        if (search.Length == 0)
            return [];

        var playlist = this.plugin.Configuration.Playlist;
        var indices = new List<int>();
        for (var i = 0; i < playlist.Count; i++)
        {
            var entry = playlist[i];
            if (entry.Label.Contains(search, StringComparison.OrdinalIgnoreCase)
                || entry.OptionName.Contains(search, StringComparison.OrdinalIgnoreCase)
                || entry.OptionGroup.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (i + 1).ToString().Equals(search, StringComparison.OrdinalIgnoreCase))
            {
                indices.Add(i);
            }
        }

        return indices;
    }

    private void DrawPlaylistSearchResults(Vector2 origin, Vector2 size, float scale, IReadOnlyList<int> matches)
    {
        var colors = this.plugin.CurrentSkin.PlaylistColors;
        var playlist = this.plugin.Configuration.Playlist;
        var rowHeight = PlaylistRowHeight(scale);

        ImGui.SetCursorScreenPos(origin);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);

        if (string.IsNullOrWhiteSpace(this.playlistSearch))
        {
            ImGui.TextDisabled("TYPE A TRACK NAME");
        }
        else if (matches.Count == 0)
        {
            ImGui.TextDisabled("NO MATCHES");
        }
        else
        {
            var visibleCount = Math.Min(matches.Count, Math.Max(1, (int)(size.Y / rowHeight)));
            for (var resultIndex = 0; resultIndex < visibleCount; resultIndex++)
            {
                var playlistIndex = matches[resultIndex];
                var entry = playlist[playlistIndex];
                var label = $"{playlistIndex + 1}. {entry.Label}";
                if (this.PlaylistUsesMultipleGroups())
                    label = $"{label} [{entry.OptionGroup}]";

                ImGui.PushID(playlistIndex);
                var rowStart = ImGui.GetCursorScreenPos();
                var rowWidth = ImGui.GetContentRegionAvail().X;
                ImGui.InvisibleButton("search_result", new Vector2(rowWidth, rowHeight));
                var hovered = ImGui.IsItemHovered();
                if (hovered)
                {
                    ImGui.GetWindowDrawList().AddRectFilled(
                        rowStart,
                        rowStart + new Vector2(rowWidth, rowHeight),
                        ImGui.GetColorU32(colors.SelectedBackground));
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                }

                this.DrawRowText(rowStart, rowWidth, rowHeight, label, DurationLabel(entry), false, scale);
                var selected = ImGui.IsItemClicked();
                if (selected)
                {
                    this.plugin.Configuration.CurrentIndex = playlistIndex;
                    this.plugin.Save();
                    this.ClosePlaylistSearch();
                    this.lastScrolledToIndex = -1;
                }

                ImGui.PopID();
                if (selected)
                    break;
            }
        }

        ImGui.PopStyleVar();
    }

    private void ProcessPendingTrackActions()
    {
        if (this.pendingSortMode is { } sortMode)
        {
            this.pendingSortMode = null;
            this.controller.SortPlaylist(sortMode, this.pendingSortDescending);

            // Selection survives (it is held by reference), but the shift-click anchor was
            // an index into the old order and no longer means anything.
            this.selectionAnchor = -1;
            this.lastScrolledToIndex = -1;
        }

        if (this.pendingReverse)
        {
            this.pendingReverse = false;
            this.controller.ReversePlaylist();
            this.selectionAnchor = -1;
            this.lastScrolledToIndex = -1;
        }

        if (this.pendingSelectionAction != SelectionAction.None)
        {
            var action = this.pendingSelectionAction;
            var entries = this.pendingSelectionEntries.ToList();
            this.pendingSelectionAction = SelectionAction.None;
            this.pendingSelectionEntries.Clear();

            switch (action)
            {
                case SelectionAction.Queue:
                    this.controller.QueuePlaylistEntriesAfterCurrent(entries);
                    break;
                case SelectionAction.MoveToTop:
                    this.controller.MovePlaylistEntriesToTop(entries);
                    break;
                case SelectionAction.MoveToEnd:
                    this.controller.MovePlaylistEntriesToEnd(entries);
                    break;
            }

            this.lastScrolledToIndex = -1;
        }

        if (this.pendingRescanInfoIndex >= 0)
        {
            var index = this.pendingRescanInfoIndex;
            this.pendingRescanInfoIndex = -1;
            this.controller.RescanPlaylistEntryMetadata(index);
        }

        if (this.pendingRescanAll)
        {
            this.pendingRescanAll = false;
            this.controller.RescanPlaylistMetadata();
        }

        if (this.pendingRemovePopup)
        {
            this.pendingRemovePopup = false;
            ImGui.OpenPopup("remove_track");
        }

        if (this.pendingCropPopup)
        {
            this.pendingCropPopup = false;
            ImGui.OpenPopup("crop_playlist");
        }

        if (this.pendingFileInfoPopup)
        {
            this.pendingFileInfoPopup = false;
            ImGui.OpenPopup("playlist_file_info");
        }

        if (this.pendingToggleSettings)
        {
            this.pendingToggleSettings = false;
            this.plugin.ToggleSettingsWindow();
        }
    }

    private void DrawRows(Vector2 listOrigin, Vector2 listSize, float scale, bool interactive)
    {
        var colors = this.plugin.CurrentSkin.PlaylistColors;
        var playlist = this.plugin.Configuration.Playlist;
        this.PruneSelection();
        var rowHeight = PlaylistRowHeight(scale);
        var totalContentHeight = playlist.Count * rowHeight;
        var maxScroll = Math.Max(0, totalContentHeight - listSize.Y);
        this.scrollOffset = Math.Clamp(this.scrollOffset, 0, maxScroll);

        // Auto-scroll to current track when it changes (e.g. shuffle, next/prev).
        var currentIndex = this.plugin.Configuration.CurrentIndex;
        if (interactive
            && currentIndex >= 0
            && currentIndex < playlist.Count
            && currentIndex != this.lastScrolledToIndex)
        {
            this.lastScrolledToIndex = currentIndex;
            var trackTop = currentIndex * rowHeight;
            var trackBottom = trackTop + rowHeight;
            if (trackTop < this.scrollOffset)
                this.scrollOffset = trackTop;
            else if (trackBottom > this.scrollOffset + listSize.Y)
                this.scrollOffset = trackBottom - listSize.Y;
            this.scrollOffset = Math.Clamp(this.scrollOffset, 0, maxScroll);
        }

        // Handle mouse wheel scrolling when hovering the list area.
        var mouse = ImGui.GetIO().MousePos;
        if (interactive
            && mouse.X >= listOrigin.X && mouse.X <= listOrigin.X + listSize.X + 20 * scale
            && mouse.Y >= listOrigin.Y && mouse.Y <= listOrigin.Y + listSize.Y)
        {
            var wheel = ImGui.GetIO().MouseWheel;
            if (wheel != 0)
                this.scrollOffset = Math.Clamp(this.scrollOffset - wheel * rowHeight * 3, 0, maxScroll);
        }

        ImGui.SetCursorScreenPos(listOrigin);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, colors.Background);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        ImGui.BeginChild("playlist_rows", listSize, false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        ImGui.SetWindowFontScale(scale);

        // Skip rows above the visible area.
        var firstVisible = Math.Max(0, (int)(this.scrollOffset / rowHeight));
        var lastVisible = Math.Min(playlist.Count - 1, (int)((this.scrollOffset + listSize.Y) / rowHeight));

        if (firstVisible > 0)
        {
            ImGui.SetCursorPosY(firstVisible * rowHeight - this.scrollOffset);
        }
        else
        {
            ImGui.SetCursorPosY(-this.scrollOffset);
        }

        var contextMenuOpenThisFrame = false;
        for (var i = firstVisible; i <= lastVisible && i < playlist.Count; i++)
        {
            var entry = playlist[i];
            var selected = this.IsSelected(entry) || i == this.plugin.Configuration.CurrentIndex;
            var nowPlaying = IsEntryIdentity(entry, this.plugin.Configuration.LastAppliedOptionGroup, this.plugin.Configuration.LastAppliedOptionName);
            var label = $"{i + 1}. {entry.Label}";
            if (this.PlaylistUsesMultipleGroups())
                label = $"{label} [{entry.OptionGroup}]";
            var durationLabel = DurationLabel(entry);

            ImGui.PushID(i);
            var rowStart = ImGui.GetCursorScreenPos();
            var rowWidth = ImGui.GetContentRegionAvail().X;
            if (interactive)
                ImGui.InvisibleButton("row", new Vector2(rowWidth, rowHeight));
            else
                ImGui.Dummy(new Vector2(rowWidth, rowHeight));

            var hovered = interactive && ImGui.IsItemHovered();
            var clicked = interactive && ImGui.IsItemClicked();
            var doubleClicked = interactive && hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left);
            var rightClicked = interactive && ImGui.IsItemClicked(ImGuiMouseButton.Right);

            if (selected)
            {
                var rowEnd = rowStart + new Vector2(rowWidth, rowHeight);
                ImGui.GetWindowDrawList().AddRectFilled(rowStart, rowEnd, ImGui.GetColorU32(colors.SelectedBackground));
            }

            this.DrawRowText(rowStart, rowWidth, rowHeight, label, durationLabel, nowPlaying, scale);
            if (clicked)
            {
                var io = ImGui.GetIO();
                if (io.KeyShift)
                    this.SelectRange(i);
                else if (io.KeyCtrl)
                    this.ToggleSelection(i);
                else
                    this.SelectSingle(i);

                this.plugin.Configuration.CurrentIndex = i;
                this.plugin.Save();
            }

            if (doubleClicked)
            {
                this.SelectSingle(i);
                this.plugin.Configuration.CurrentIndex = i;
                this.plugin.Save();
                this.controller.ApplyCurrent();
            }

            if (rightClicked)
            {
                // Right-clicking outside the selection retargets it, so the menu always
                // acts on the row being pointed at rather than a stale selection.
                if (!this.IsSelected(entry))
                {
                    this.SelectSingle(i);
                    this.plugin.Configuration.CurrentIndex = i;
                }

                ImGui.OpenPopup("track_context");
            }

            if (interactive && ImGui.BeginDragDropSource())
            {
                var payloadBytes = new byte[sizeof(int)];
                BitConverter.TryWriteBytes(payloadBytes, i);
                ImGui.SetDragDropPayload("XIVAMP_PLAYLIST", payloadBytes);
                ImGui.TextUnformatted(this.selection.Count > 1 && this.IsSelected(entry)
                    ? $"{this.selection.Count} tracks"
                    : entry.Label);
                ImGui.EndDragDropSource();
            }

            if (interactive && ImGui.BeginDragDropTarget())
            {
                // Draw insertion line indicator.
                var dropColors = this.plugin.CurrentSkin.PlaylistColors;
                var lineColor = ImGui.GetColorU32(dropColors.Current);
                var lineY = mouse.Y < rowStart.Y + rowHeight * 0.5f ? rowStart.Y : rowStart.Y + rowHeight;
                ImGui.GetWindowDrawList().AddLine(
                    new Vector2(rowStart.X, lineY),
                    new Vector2(rowStart.X + rowWidth, lineY),
                    lineColor,
                    2.0f * scale);

                var payload = ImGui.AcceptDragDropPayload("XIVAMP_PLAYLIST");
                if (TryReadPayloadIndex(payload, out var sourceIndex))
                {
                    // Dragging any row of a multi-selection moves the whole block.
                    var dragged = sourceIndex >= 0 && sourceIndex < playlist.Count
                        ? playlist[sourceIndex]
                        : null;
                    if (dragged is not null && this.selection.Count > 1 && this.IsSelected(dragged))
                        this.controller.MovePlaylistEntries(this.SelectionEntries(), i);
                    else
                        this.controller.MovePlaylistEntry(sourceIndex, i);
                }

                ImGui.EndDragDropTarget();
            }

            contextMenuOpenThisFrame |= this.DrawTrackContextMenu(i, entry, scale);
            ImGui.PopID();
        }

        this.trackContextMenuOpen = contextMenuOpenThisFrame;

        if (playlist.Count == 0)
            ImGui.TextDisabled("Empty");

        ImGui.EndChild();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
    }

    private bool DrawTrackContextMenu(int index, PlaylistEntry entry, float scale)
    {
        var colors = this.plugin.CurrentSkin.PlaylistColors;
        var open = false;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(6, 5) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4, 3) * scale);
        ImGui.PushStyleColor(ImGuiCol.PopupBg, colors.Background);
        ImGui.PushStyleColor(ImGuiCol.Text, colors.Text);
        ImGui.PushStyleColor(ImGuiCol.Header, colors.SelectedBackground);
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, colors.SelectedBackground);
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, colors.SelectedBackground);
        ImGui.PushStyleColor(ImGuiCol.Border, colors.SelectedBackground);
        ImGui.PushStyleColor(ImGuiCol.Separator, this.plugin.CurrentSkin.GenColors.Divider);

        if (ImGui.BeginPopup("track_context"))
        {
            open = true;
            ImGui.SetWindowFontScale(scale);
            var playlist = this.plugin.Configuration.Playlist;
            var targets = this.SelectionEntries();
            var targetSet = new HashSet<PlaylistEntry>(targets);
            var suffix = targets.Count > 1 ? $" ({targets.Count})" : string.Empty;
            var anchor = this.controller.AppliedEntry() ?? this.controller.CurrentEntry();
            var anchorIndex = anchor is null ? -1 : playlist.IndexOf(anchor);

            // Already-in-place checks treat the selection as one block, so a range that
            // already sits at the top reads as disabled just like a single track does.
            var atTop = targets.Count > 0 && playlist.Take(targets.Count).All(targetSet.Contains);
            var atEnd = targets.Count > 0
                && playlist.Skip(Math.Max(0, playlist.Count - targets.Count)).All(targetSet.Contains);
            var queueable = targets.Where(target => !ReferenceEquals(target, anchor)).ToList();
            var canMoveAfterCurrent = anchorIndex >= 0
                && queueable.Count > 0
                && (targets.Count > 1 || index != anchorIndex + 1);

            ImGui.BeginDisabled(!canMoveAfterCurrent);
            if (ImGui.Selectable($"PLAY NEXT{suffix}"))
                this.QueueSelectionAction(SelectionAction.Queue, targets);
            ImGui.EndDisabled();

            ImGui.BeginDisabled(atTop);
            if (ImGui.Selectable($"MOVE TO TOP{suffix}"))
                this.QueueSelectionAction(SelectionAction.MoveToTop, targets);
            ImGui.EndDisabled();

            ImGui.BeginDisabled(atEnd);
            if (ImGui.Selectable($"MOVE TO END{suffix}"))
                this.QueueSelectionAction(SelectionAction.MoveToEnd, targets);
            ImGui.EndDisabled();

            ImGui.Separator();
            if (ImGui.Selectable($"COPY TRACK NAME{suffix}"))
                this.CopyTrackNames(targets);

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Copy to the clipboard, ready to paste into chat or a set list.");

            ImGui.Separator();
            this.DrawSelectMenu();
            this.DrawSortMenu();

            ImGui.Separator();
            this.DrawTrackRenameMenu(entry, scale);
            this.DrawTrackVfxMenu(entry);

            ImGui.Separator();
            this.DrawTrackFileInfoMenu(index, entry);

            ImGui.Separator();
            if (ImGui.Selectable($"REMOVE{suffix}"))
            {
                this.pendingRemoveEntries.Clear();
                this.pendingRemoveEntries.AddRange(targets);
                this.pendingRemovePopup = true;
            }

            ImGui.BeginDisabled(targets.Count == 0 || targets.Count == playlist.Count);
            if (ImGui.Selectable($"CROP TO SELECTION{suffix}"))
            {
                this.pendingCropEntries.Clear();
                this.pendingCropEntries.AddRange(targets);
                this.pendingCropPopup = true;
            }

            ImGui.EndDisabled();

            ImGui.Separator();
            if (ImGui.Selectable("RESCAN ALL"))
                this.pendingRescanAll = true;

            if (ImGui.Selectable("SETTINGS"))
                this.pendingToggleSettings = true;

            ImGui.EndPopup();
        }

        ImGui.PopStyleColor(7);
        ImGui.PopStyleVar(2);
        return open;
    }

    /// <summary>Stop dragging and fall back to the docked slot under the player.</summary>
    internal void RequestPositionReset()
        => this.pendingPositionReset = true;

    private enum SelectionAction
    {
        None,
        Queue,
        MoveToTop,
        MoveToEnd,
    }

    /// <summary>
    /// The tracks a selection-aware action applies to: the multi-selection when there is
    /// one, otherwise the focused row - so every operation keeps its single-track behavior
    /// when nothing has been multi-selected.
    /// </summary>
    private List<PlaylistEntry> SelectionEntries()
    {
        var playlist = this.plugin.Configuration.Playlist;
        var entries = this.selection.Where(playlist.Contains).ToList();
        if (entries.Count > 0)
            return entries;

        var index = this.plugin.Configuration.CurrentIndex;
        return index >= 0 && index < playlist.Count
            ? new List<PlaylistEntry> { playlist[index] }
            : new List<PlaylistEntry>();
    }

    private bool IsSelected(PlaylistEntry entry)
        => this.selection.Any(candidate => ReferenceEquals(candidate, entry));

    /// <summary>Drop entries the playlist no longer holds (preset load, clear, remove).</summary>
    private void PruneSelection()
    {
        if (this.selection.Count == 0)
            return;

        var playlist = this.plugin.Configuration.Playlist;
        this.selection.RemoveAll(entry => !playlist.Contains(entry));
        if (this.selection.Count == 0)
            this.selectionAnchor = -1;
    }

    private void ClearSelection()
    {
        this.selection.Clear();
        this.selectionAnchor = -1;
    }

    private void SelectSingle(int index)
    {
        var playlist = this.plugin.Configuration.Playlist;
        this.selection.Clear();
        if (index >= 0 && index < playlist.Count)
            this.selection.Add(playlist[index]);

        this.selectionAnchor = index;
    }

    /// <summary>
    /// Ctrl-click. Appends rather than inserting in playlist order, so the selection keeps
    /// the order the user picked - that order is what PLAY NEXT queues by.
    /// </summary>
    private void ToggleSelection(int index)
    {
        var playlist = this.plugin.Configuration.Playlist;
        if (index < 0 || index >= playlist.Count)
            return;

        var entry = playlist[index];
        if (this.IsSelected(entry))
            this.selection.RemoveAll(candidate => ReferenceEquals(candidate, entry));
        else
            this.selection.Add(entry);

        this.selectionAnchor = index;
    }

    /// <summary>Shift-click: replace the selection with the anchored range, in list order.</summary>
    private void SelectRange(int index)
    {
        var playlist = this.plugin.Configuration.Playlist;
        if (index < 0 || index >= playlist.Count)
            return;

        if (this.selectionAnchor < 0 || this.selectionAnchor >= playlist.Count)
        {
            this.SelectSingle(index);
            return;
        }

        var from = Math.Min(this.selectionAnchor, index);
        var to = Math.Max(this.selectionAnchor, index);
        this.selection.Clear();
        for (var i = from; i <= to; i++)
            this.selection.Add(playlist[i]);
    }

    private void SelectAll()
    {
        this.selection.Clear();
        this.selection.AddRange(this.plugin.Configuration.Playlist);
        this.selectionAnchor = this.selection.Count > 0 ? 0 : -1;
    }

    private void QueueSelectionAction(SelectionAction action, IEnumerable<PlaylistEntry> entries)
    {
        this.pendingSelectionAction = action;
        this.pendingSelectionEntries.Clear();
        this.pendingSelectionEntries.AddRange(entries);
    }

    /// <summary>
    /// Winamp's SEL menu. It lives in the context menu rather than on a keyboard shortcut:
    /// the playlist window is created with NoNavFocus, so it never holds ImGui keyboard
    /// focus and a Ctrl+A would fall through to the game's binding instead.
    /// </summary>
    private void DrawSelectMenu()
    {
        if (!ImGui.BeginMenu("SELECT"))
            return;

        var playlist = this.plugin.Configuration.Playlist;

        ImGui.BeginDisabled(playlist.Count == 0 || this.selection.Count == playlist.Count);
        if (ImGui.Selectable("ALL"))
            this.SelectAll();

        ImGui.EndDisabled();

        ImGui.BeginDisabled(this.selection.Count == 0);
        if (ImGui.Selectable("NONE"))
            this.ClearSelection();

        ImGui.EndDisabled();

        ImGui.BeginDisabled(playlist.Count == 0);
        if (ImGui.Selectable("INVERT"))
            this.InvertSelection();

        ImGui.EndDisabled();

        ImGui.EndMenu();
    }

    /// <summary>
    /// One-shot reordering, mirroring Winamp's sort menu. Sorting mutates the playlist, so
    /// the choice is deferred out of the row loop that is drawing this menu.
    /// </summary>
    private void DrawSortMenu()
    {
        if (!ImGui.BeginMenu("SORT"))
            return;

        ImGui.BeginDisabled(this.plugin.Configuration.Playlist.Count < 2);

        if (ImGui.Selectable("BY TITLE"))
            this.QueueSort(PlaylistSortMode.Title, false);

        if (ImGui.Selectable("BY DURATION"))
            this.QueueSort(PlaylistSortMode.Duration, false);

        if (ImGui.Selectable("BY BPM"))
            this.QueueSort(PlaylistSortMode.Bpm, false);

        ImGui.Separator();
        if (ImGui.Selectable("REVERSE"))
        {
            this.pendingReverse = true;
            this.pendingSortMode = null;
        }

        ImGui.EndDisabled();
        ImGui.EndMenu();
    }

    private void QueueSort(PlaylistSortMode mode, bool descending)
    {
        this.pendingSortMode = mode;
        this.pendingSortDescending = descending;
        this.pendingReverse = false;
    }

    /// <summary>
    /// Copy the selected track names, one per line. Names are copied as displayed, so the
    /// hide-metadata preference decides whether tempo/key/length tags come along.
    /// </summary>
    private void CopyTrackNames(IReadOnlyList<PlaylistEntry> entries)
    {
        if (entries.Count == 0)
            return;

        ImGui.SetClipboardText(string.Join(Environment.NewLine, entries.Select(entry => entry.Label)));
        this.controller.SetLocalStatus(entries.Count == 1
            ? $"Copied {entries[0].Label}."
            : $"Copied {entries.Count} track names.");
    }

    private void InvertSelection()
    {
        var playlist = this.plugin.Configuration.Playlist;
        var previous = new HashSet<PlaylistEntry>(this.selection);
        this.selection.Clear();
        foreach (var candidate in playlist)
        {
            if (!previous.Contains(candidate))
                this.selection.Add(candidate);
        }

        this.selectionAnchor = this.selection.Count > 0 ? playlist.IndexOf(this.selection[0]) : -1;
    }

    private void DrawTrackRenameMenu(PlaylistEntry entry, float scale)
    {
        if (!ImGui.BeginMenu("RENAME"))
            return;

        if (!ReferenceEquals(this.renameMenuEntry, entry))
        {
            this.renameMenuEntry = entry;
            this.renameBuffer = entry.Label;
        }

        ImGui.SetNextItemWidth(190 * scale);
        var save = ImGui.InputTextWithHint(
            "##track_name",
            entry.OptionName,
            ref this.renameBuffer,
            96,
            ImGuiInputTextFlags.EnterReturnsTrue);

        var saveClicked = ImGui.Selectable("SAVE NAME");
        if (save || saveClicked)
            this.SetTrackDisplayName(entry, this.renameBuffer);

        ImGui.BeginDisabled(string.IsNullOrWhiteSpace(entry.DisplayName));
        if (ImGui.Selectable("USE ORIGINAL NAME"))
        {
            this.renameBuffer = entry.OptionName;
            this.SetTrackDisplayName(entry, string.Empty);
        }
        ImGui.EndDisabled();

        ImGui.EndMenu();
    }

    private void DrawTrackFileInfoMenu(int index, PlaylistEntry entry)
    {
        if (!ImGui.BeginMenu("FILE INFO"))
            return;

        this.DrawTrackFileInfoContents(index, entry);
        ImGui.EndMenu();
    }

    private void DrawTrackFileInfoContents(int index, PlaylistEntry entry)
    {
        this.DrawTrackInfoValue("TRACK", entry.Label);

        var musicModDirectory = this.plugin.Configuration.SelectedModDirectory;
        if (this.plugin.Configuration.DualSourceMode)
        {
            this.DrawTrackInfoValue("MUSIC MOD", this.ModName(musicModDirectory), musicModDirectory);
            var vfxModDirectory = this.controller.EmoteSourceModDirectory;
            this.DrawTrackInfoValue("VFX MOD", this.ModName(vfxModDirectory), vfxModDirectory);
        }
        else
        {
            this.DrawTrackInfoValue("MOD", this.ModName(musicModDirectory), musicModDirectory);
        }

        this.DrawTrackInfoValue("GROUP", entry.OptionGroup);
        this.DrawTrackInfoValue("OPTION", entry.OptionName);
        this.DrawTrackInfoValue("AUDIO", AudioInfoLabel(entry));
        this.DrawTrackInfoValue("VFX", this.EffectiveTrackVfxLabel(entry));

        var filePath = entry.ScdPath;
        this.DrawTrackInfoValue(
            "FILE PATH",
            string.IsNullOrWhiteSpace(filePath) ? "NOT FOUND" : CompactPath(filePath, 64),
            filePath,
            alwaysShowTooltip: true);

        ImGui.Separator();
        ImGui.BeginDisabled(string.IsNullOrWhiteSpace(filePath));
        if (ImGui.Selectable("COPY FILE PATH"))
        {
            ImGui.SetClipboardText(filePath);
            this.controller.SetLocalStatus("Copied audio file path.");
        }
        ImGui.EndDisabled();

        if (ImGui.Selectable("RESCAN INFO"))
            this.pendingRescanInfoIndex = index;
    }

    private void DrawFileInfoPopup(float scale)
    {
        var colors = this.plugin.CurrentSkin.PlaylistColors;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(6, 5) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4, 3) * scale);
        ImGui.PushStyleColor(ImGuiCol.PopupBg, colors.Background);
        ImGui.PushStyleColor(ImGuiCol.Text, colors.Text);
        ImGui.PushStyleColor(ImGuiCol.Header, colors.SelectedBackground);
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, colors.SelectedBackground);
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, colors.SelectedBackground);
        ImGui.PushStyleColor(ImGuiCol.Border, colors.SelectedBackground);

        var open = false;
        if (ImGui.BeginPopup("playlist_file_info"))
        {
            open = true;
            ImGui.SetWindowFontScale(scale);
            var index = this.fileInfoPopupIndex;
            if (index >= 0 && index < this.plugin.Configuration.Playlist.Count)
                this.DrawTrackFileInfoContents(index, this.plugin.Configuration.Playlist[index]);
            else
                ImGui.TextDisabled("NO TRACK SELECTED");

            ImGui.EndPopup();
        }

        this.fileInfoPopupOpen = open;
        ImGui.PopStyleColor(6);
        ImGui.PopStyleVar(2);
    }

    private void DrawTrackInfoValue(string label, string value, string tooltip = "", bool alwaysShowTooltip = false)
    {
        ImGui.TextDisabled(label);
        ImGui.TextUnformatted(string.IsNullOrWhiteSpace(value) ? "NONE" : value);
        if ((alwaysShowTooltip || this.plugin.Configuration.ShowHoverHints)
            && ImGui.IsItemHovered()
            && !string.IsNullOrWhiteSpace(tooltip))
            ImGui.SetTooltip(tooltip);
    }

    private string ModName(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return "NOT SELECTED";

        var mod = this.controller.Mods.FirstOrDefault(candidate =>
            string.Equals(candidate.Directory, directory, StringComparison.OrdinalIgnoreCase));
        return string.IsNullOrWhiteSpace(mod.Name) ? directory : mod.Name;
    }

    private string EffectiveTrackVfxLabel(PlaylistEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.VisualSetName))
            return this.controller.VisualSetLabel(entry.VisualSetName);

        var playlistSet = this.plugin.Configuration.DefaultVisualSetName;
        return string.IsNullOrWhiteSpace(playlistSet)
            ? "MOD DEFAULTS"
            : this.controller.VisualSetLabel(playlistSet);
    }

    private static string AudioInfoLabel(PlaylistEntry entry)
    {
        var parts = new List<string>();
        if (entry.DurationSeconds > 0)
            parts.Add(FormatDuration(entry.DurationSeconds));
        else if (!string.IsNullOrWhiteSpace(entry.Duration))
            parts.Add(entry.Duration.Trim());

        if (entry.BitrateKbps > 0)
            parts.Add($"{entry.BitrateKbps} kbps");
        if (entry.SampleRate > 0)
            parts.Add($"{entry.SampleRate / 1000.0:0.#} kHz");

        return parts.Count == 0 ? "NOT SCANNED" : string.Join(" · ", parts);
    }

    private static string CompactPath(string path, int maxLength)
        => path.Length <= maxLength
            ? path
            : $"...{path[(path.Length - maxLength + 3)..]}";

    private void SetTrackDisplayName(PlaylistEntry entry, string displayName)
    {
        displayName = displayName.Trim();
        if (string.Equals(displayName, entry.OptionName, StringComparison.Ordinal))
            displayName = string.Empty;

        if (string.Equals(entry.DisplayName, displayName, StringComparison.Ordinal))
            return;

        entry.DisplayName = displayName;
        this.plugin.Save();
        this.controller.MarkActivePlaylistModified();
    }

    private void DrawTrackVfxMenu(PlaylistEntry entry)
    {
        if (!ImGui.BeginMenu("VFX SET"))
            return;

        if (ImGui.Selectable("PLAYLIST DEFAULT", string.IsNullOrWhiteSpace(entry.VisualSetName)))
            this.SetTrackVisualSet(entry, string.Empty);

        if (ImGui.Selectable("USE MOD DEFAULTS", XivAmpController.IsVisualSetDisabled(entry.VisualSetName)))
            this.SetTrackVisualSet(entry, VisualSet.DisabledName);

        var sets = this.controller.VisualSetsForMod(this.controller.EmoteSourceModDirectory).ToList();
        if (sets.Count > 0)
        {
            ImGui.Separator();
            foreach (var set in sets)
            {
                var selected = string.Equals(entry.VisualSetName, set.Name, StringComparison.OrdinalIgnoreCase);
                if (ImGui.Selectable(set.Name, selected))
                    this.SetTrackVisualSet(entry, set.Name);
            }
        }

        ImGui.EndMenu();
    }

    private void SetTrackVisualSet(PlaylistEntry entry, string visualSetName)
    {
        if (string.Equals(entry.VisualSetName, visualSetName, StringComparison.Ordinal))
            return;

        entry.VisualSetName = visualSetName;
        this.plugin.Save();
        this.controller.MarkActivePlaylistModified();
    }

    private void DrawScrollbar(Vector2 listOrigin, Vector2 listSize, float scale, int visibleCount, bool interactive = true)
    {
        var rowHeight = PlaylistRowHeight(scale);
        var totalContentHeight = visibleCount * rowHeight;
        if (totalContentHeight <= listSize.Y)
            return;

        var maxScroll = totalContentHeight - listSize.Y;
        var trackTop = listOrigin.Y;
        var trackHeight = listSize.Y;
        var scrollbarX = listOrigin.X + listSize.X + 5 * scale; // Centered within right tile
        var handleWidth = 8 * scale;
        var handleHeight = Math.Min(18 * scale, trackHeight);
        var trackUsable = Math.Max(1, trackHeight - handleHeight);
        var handleY = trackTop + (maxScroll > 0 ? (this.scrollOffset / maxScroll) * trackUsable : 0);

        // Handle mouse interaction.
        var mouse = ImGui.GetIO().MousePos;
        var handleRect = new Vector2(scrollbarX, handleY);
        var handleSize = new Vector2(handleWidth, handleHeight);
        var overHandle = mouse.X >= handleRect.X && mouse.X <= handleRect.X + handleSize.X
            && mouse.Y >= handleRect.Y && mouse.Y <= handleRect.Y + handleSize.Y;
        var overTrack = mouse.X >= scrollbarX && mouse.X <= scrollbarX + handleWidth
            && mouse.Y >= trackTop && mouse.Y <= trackTop + trackHeight;
        if (interactive && overTrack)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (this.plugin.Configuration.ShowHoverHints)
                ImGui.SetTooltip("Scroll playlist");
        }

        if (interactive && overHandle && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            this.draggingScrollbar = true;
            this.scrollbarDragStartY = mouse.Y;
            this.scrollbarDragStartOffset = this.scrollOffset;
        }
        else if (interactive && overTrack && !overHandle && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            // Click on track — jump to that position.
            var clickRatio = Math.Clamp((mouse.Y - trackTop - handleHeight * 0.5f) / trackUsable, 0, 1);
            this.scrollOffset = clickRatio * maxScroll;
        }

        if (!interactive || !ImGui.IsMouseDown(ImGuiMouseButton.Left))
            this.draggingScrollbar = false;

        if (interactive && this.draggingScrollbar)
        {
            var delta = mouse.Y - this.scrollbarDragStartY;
            var scrollDelta = trackUsable > 0 ? (delta / trackUsable) * maxScroll : 0;
            this.scrollOffset = Math.Clamp(this.scrollbarDragStartOffset + scrollDelta, 0, maxScroll);
            handleY = trackTop + (this.scrollOffset / maxScroll) * trackUsable;
        }

        // Draw handle.
        var spriteName = this.draggingScrollbar ? "PLAYLIST_SCROLLBAR_HANDLE_ACTIVE" : "PLAYLIST_SCROLLBAR_HANDLE";
        if (!SkinRenderer.DrawSprite(this.plugin.CurrentSkin, spriteName, new Vector2(scrollbarX, handleY), handleSize))
        {
            // Fallback: draw a simple colored rectangle.
            var colors = this.plugin.CurrentSkin.PlaylistColors;
            ImGui.GetWindowDrawList().AddRectFilled(
                new Vector2(scrollbarX, handleY),
                new Vector2(scrollbarX + handleWidth, handleY + handleHeight),
                ImGui.GetColorU32(this.draggingScrollbar ? colors.Current : colors.Text));
        }
    }

    private static float PlaylistRowHeight(float scale)
        => MathF.Max(15 * scale, (ImGui.GetTextLineHeight() + 2) * scale);

    private void DrawRowText(Vector2 rowStart, float rowWidth, float rowHeight, string label, string durationLabel, bool nowPlaying, float scale)
    {
        var colors = this.plugin.CurrentSkin.PlaylistColors;
        var drawList = ImGui.GetWindowDrawList();
        var textOffset = MathF.Max(0, (rowHeight - ImGui.GetTextLineHeight()) * 0.5f);
        var textColor = nowPlaying
            ? ImGui.GetColorU32(colors.Current)
            : ImGui.GetColorU32(colors.Text);
        var padding = 2 * scale;
        var durationWidth = string.IsNullOrWhiteSpace(durationLabel)
            ? 0
            : ImGui.CalcTextSize(durationLabel).X + 6 * scale;
        var titleMax = rowStart + new Vector2(Math.Max(0, rowWidth - durationWidth), rowHeight);

        ImGui.PushClipRect(rowStart, titleMax, true);
        drawList.AddText(rowStart + new Vector2(padding, textOffset), textColor, label);
        ImGui.PopClipRect();

        if (string.IsNullOrWhiteSpace(durationLabel))
            return;

        var durationSize = ImGui.CalcTextSize(durationLabel);
        var durationPos = rowStart + new Vector2(rowWidth - durationSize.X - padding, textOffset);
        ImGui.PushClipRect(rowStart, rowStart + new Vector2(rowWidth, rowHeight), true);
        drawList.AddText(durationPos, textColor, durationLabel);
        ImGui.PopClipRect();
    }

    private void DrawBottomButtons(Vector2 origin, Vector2 baseSize, float scale, bool searchCloseConsumed)
    {
        // Buttons in PLEDIT bottom corners are 22x18, 12px above the window bottom
        // (graphic row at baseSize.Y - 30), spaced 29px apart starting at x=14.
        var buttonY = baseSize.Y - 30;
        if (this.BottomButton("add", origin + new Vector2(14, buttonY) * scale, new Vector2(22, 18) * scale, "Add tracks"))
            this.plugin.AddTracksWindow.IsOpen = !this.plugin.AddTracksWindow.IsOpen;

        if (this.BottomButton("rem", origin + new Vector2(43, buttonY) * scale, new Vector2(22, 18) * scale, "Remove options")
            && !this.remMenuOpen)
        {
            this.remMenuOpen = true;
            this.miscMenuOpen = false;
            this.listMenuOpen = false;
            this.remMenuOpenedFrame = ImGui.GetFrameCount();
            this.remMenuPosition = origin + new Vector2(43, buttonY) * scale;
        }

        var searchTooltip = this.playlistSearchVisible ? "Close track search" : "Find track in playlist";
        var searchPos = origin + new Vector2(72, buttonY) * scale;
        var searchSize = new Vector2(22, 18) * scale;
        var searchClicked = this.BottomButton("sel", searchPos, searchSize, searchTooltip);
        if (searchClicked && !searchCloseConsumed)
        {
            this.remMenuOpen = false;
            this.miscMenuOpen = false;
            this.listMenuOpen = false;
            if (this.playlistSearchVisible)
                this.ClosePlaylistSearch();
            else
                this.OpenPlaylistSearch();
        }

        if (this.BottomButton("misc", origin + new Vector2(101, buttonY) * scale, new Vector2(22, 18) * scale, "Misc options")
            && !this.miscMenuOpen)
        {
            this.miscMenuOpen = true;
            this.remMenuOpen = false;
            this.listMenuOpen = false;
            this.miscMenuOpenedFrame = ImGui.GetFrameCount();
            this.miscMenuPosition = origin + new Vector2(101, buttonY) * scale;
        }

        if (this.BottomButton("list_opts", origin + new Vector2(baseSize.X - 45, buttonY) * scale, new Vector2(25, 18) * scale, "Playlist options")
            && !this.listMenuOpen)
        {
            this.listMenuOpen = true;
            this.remMenuOpen = false;
            this.miscMenuOpen = false;
            this.listMenuOpenedFrame = ImGui.GetFrameCount();
            this.listMenuPosition = origin + new Vector2(baseSize.X - 44, buttonY) * scale;
        }

        // Mini transport controls baked into the bottom-right corner. Webamp layout:
        // action buttons at top:22, left:3 within the 150px corner, 10x10 each.
        var transportY = baseSize.Y - 16;
        var corner = baseSize.X - 150;
        if (this.BottomButton("pl_prev", origin + new Vector2(corner + 3, transportY) * scale, new Vector2(10, 10) * scale, "Previous track"))
            this.controller.ApplyRelative(-1);
        if (this.BottomButton("pl_play", origin + new Vector2(corner + 13, transportY) * scale, new Vector2(10, 10) * scale, "Play selected track"))
            this.controller.ApplyCurrent();
        if (this.BottomButton("pl_pause", origin + new Vector2(corner + 23, transportY) * scale, new Vector2(10, 10) * scale, "Pause"))
            this.controller.PauseCurrent();
        if (this.BottomButton("pl_stop", origin + new Vector2(corner + 33, transportY) * scale, new Vector2(10, 10) * scale, "Stop"))
            this.controller.StopCurrent();
        if (this.BottomButton("pl_next", origin + new Vector2(corner + 43, transportY) * scale, new Vector2(10, 10) * scale, "Next track"))
            this.controller.ApplyRelative(1);
        if (this.BottomButton("pl_eject", origin + new Vector2(corner + 53, transportY) * scale, new Vector2(10, 10) * scale, "Add tracks"))
            this.plugin.AddTracksWindow.IsOpen = !this.plugin.AddTracksWindow.IsOpen;
    }

    private void DrawRemMenu(float scale)
    {
        if (!this.remMenuOpen)
            return;

        // Winamp layout: menu items share the button's x and stack upward, with the
        // bottom item covering the button itself; the sidebar bar sits 3px to the
        // left, bottom-aligned with the button. Top→bottom: REM ALL, CROP, REM SEL.
        var sidebarSize = new Vector2(3, 54) * scale;
        var itemSize = new Vector2(22, 18) * scale;
        var buttonPos = this.remMenuPosition;
        var selPos = buttonPos;
        var cropPos = selPos - new Vector2(0, itemSize.Y);
        var allPos = cropPos - new Vector2(0, itemSize.Y);
        var barPos = new Vector2(buttonPos.X - sidebarSize.X, buttonPos.Y + itemSize.Y - sidebarSize.Y);
        var mouse = ImGui.GetIO().MousePos;
        var menuHovered = IsInRect(mouse, barPos, buttonPos + itemSize);

        this.DrawPlaylistMenuSidebar("PLAYLIST_REM_SIDEBAR", barPos, sidebarSize);
        var clickedAll = this.DrawRemMenuItem("rem_all", allPos, itemSize, "PLAYLIST_REM_ALL", "PLAYLIST_REM_ALL_PRESSED", "REM ALL", "Clear the playlist");
        var clickedCrop = this.DrawRemMenuItem("rem_crop", cropPos, itemSize, "PLAYLIST_REM_CROP", "PLAYLIST_REM_CROP_PRESSED", "CROP", "Keep only the selected tracks");
        var clickedSel = this.DrawRemMenuItem("rem_sel", selPos, itemSize, "PLAYLIST_REM_SEL", "PLAYLIST_REM_SEL_PRESSED", "REM SEL", "Remove the selected tracks");
        var menuReady = ImGui.GetFrameCount() > this.remMenuOpenedFrame;

        if (menuReady && clickedSel)
        {
            this.remMenuOpen = false;
            var targets = this.SelectionEntries();
            this.pendingRemoveEntries.Clear();
            this.pendingRemoveEntries.AddRange(targets);
            if (targets.Count > 0)
                ImGui.OpenPopup("remove_track");
            else
                this.controller.SetStatus("Select a playlist entry first.");
        }

        if (menuReady && clickedCrop)
        {
            this.remMenuOpen = false;
            var targets = this.SelectionEntries();
            this.pendingCropEntries.Clear();
            this.pendingCropEntries.AddRange(targets);
            if (targets.Count > 0)
                ImGui.OpenPopup("crop_playlist");
            else
                this.controller.SetStatus("Select a playlist entry first.");
        }

        if (menuReady && clickedAll)
        {
            this.remMenuOpen = false;
            ImGui.OpenPopup("clear_playlist");
        }

        if (ImGui.GetFrameCount() > this.remMenuOpenedFrame
            && !menuHovered
            && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            this.remMenuOpen = false;
        }
    }

    private void DrawMiscMenu(float scale)
    {
        if (!this.miscMenuOpen)
            return;

        var sidebarSize = new Vector2(3, 36) * scale;
        var itemSize = new Vector2(22, 18) * scale;
        var optionsPos = this.miscMenuPosition;
        var fileInfoPos = optionsPos - new Vector2(0, itemSize.Y);
        var barPos = new Vector2(
            this.miscMenuPosition.X - sidebarSize.X,
            this.miscMenuPosition.Y + itemSize.Y - sidebarSize.Y);
        var mouse = ImGui.GetIO().MousePos;
        var menuHovered = IsInRect(mouse, barPos, this.miscMenuPosition + itemSize);

        this.DrawPlaylistMenuSidebar("PLAYLIST_MISC_SIDEBAR", barPos, sidebarSize);
        var clickedFileInfo = this.DrawRemMenuItem(
            "misc_file_info",
            fileInfoPos,
            itemSize,
            "PLAYLIST_MISC_FILE_INFO",
            "PLAYLIST_MISC_FILE_INFO_PRESSED",
            "FILE INFO",
            "Show selected track details");
        var clickedOptions = this.DrawRemMenuItem(
            "misc_options",
            optionsPos,
            itemSize,
            "PLAYLIST_MISC_OPTIONS",
            "PLAYLIST_MISC_OPTIONS_PRESSED",
            "OPTIONS",
            "Open or close settings");
        var menuReady = ImGui.GetFrameCount() > this.miscMenuOpenedFrame;

        if (menuReady && clickedFileInfo)
        {
            this.miscMenuOpen = false;
            var index = this.plugin.Configuration.CurrentIndex;
            if (index >= 0 && index < this.plugin.Configuration.Playlist.Count)
            {
                this.fileInfoPopupIndex = index;
                this.pendingFileInfoPopup = true;
            }
            else
            {
                this.controller.SetStatus("Select a playlist entry first.");
            }
        }

        if (menuReady && clickedOptions)
        {
            this.miscMenuOpen = false;
            this.plugin.ToggleSettingsWindow();
        }

        if (ImGui.GetFrameCount() > this.miscMenuOpenedFrame
            && !menuHovered
            && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            this.miscMenuOpen = false;
        }
    }

    private void DrawListMenu(float scale)
    {
        if (!this.listMenuOpen)
            return;

        var sidebarSize = new Vector2(3, 54) * scale;
        var itemSize = new Vector2(22, 18) * scale;
        var loadPos = this.listMenuPosition;
        var savePos = loadPos - new Vector2(0, itemSize.Y);
        var newPos = savePos - new Vector2(0, itemSize.Y);
        var barPos = new Vector2(
            this.listMenuPosition.X - sidebarSize.X,
            this.listMenuPosition.Y + itemSize.Y - sidebarSize.Y);
        var mouse = ImGui.GetIO().MousePos;
        var menuHovered = IsInRect(mouse, barPos, this.listMenuPosition + new Vector2(25, 18) * scale);

        this.DrawPlaylistMenuSidebar("PLAYLIST_LIST_SIDEBAR", barPos, sidebarSize);
        var clickedNew = this.DrawRemMenuItem(
            "list_new",
            newPos,
            itemSize,
            "PLAYLIST_LIST_NEW",
            "PLAYLIST_LIST_NEW_PRESSED",
            "NEW LIST",
            "Clear the current playlist");
        var clickedSave = this.DrawRemMenuItem(
            "list_save",
            savePos,
            itemSize,
            "PLAYLIST_LIST_SAVE",
            "PLAYLIST_LIST_SAVE_PRESSED",
            "SAVE LIST",
            "Save the current playlist");
        var clickedLoad = this.DrawRemMenuItem(
            "list_load",
            loadPos,
            itemSize,
            "PLAYLIST_LIST_LOAD",
            "PLAYLIST_LIST_LOAD_PRESSED",
            "LOAD LIST",
            "Open saved playlists");
        var menuReady = ImGui.GetFrameCount() > this.listMenuOpenedFrame;

        if (menuReady && clickedNew)
        {
            this.listMenuOpen = false;
            ImGui.OpenPopup("clear_playlist");
        }

        if (menuReady && clickedSave)
        {
            this.listMenuOpen = false;
            var activeName = this.plugin.Configuration.ActivePlaylistPresetName;
            if (string.IsNullOrWhiteSpace(activeName))
            {
                this.controller.SetStatus("Enter a name to save this playlist.");
                this.plugin.OpenPlaylistSettingsWindow();
            }
            else
            {
                this.controller.SaveCurrentPlaylistAs(activeName);
            }
        }

        if (menuReady && clickedLoad)
        {
            this.listMenuOpen = false;
            this.plugin.OpenPlaylistSettingsWindow();
        }

        if (ImGui.GetFrameCount() > this.listMenuOpenedFrame
            && !menuHovered
            && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            this.listMenuOpen = false;
        }
    }

    private bool DrawRemMenuItem(
        string id,
        Vector2 pos,
        Vector2 size,
        string sprite,
        string pressedSprite,
        string fallbackLabel,
        string tooltip)
    {
        var mouse = ImGui.GetIO().MousePos;
        var hovered = IsInRect(mouse, pos, pos + size);
        var clicked = hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left);
        var active = hovered && ImGui.IsMouseDown(ImGuiMouseButton.Left);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (this.plugin.Configuration.ShowHoverHints)
                ImGui.SetTooltip(tooltip);
        }

        var spriteName = active ? pressedSprite : sprite;
        if (!this.DrawSpriteForeground(spriteName, pos, size))
        {
            var colors = this.plugin.CurrentSkin.GenColors;
            var drawList = ImGui.GetForegroundDrawList();
            drawList.AddRectFilled(pos, pos + size, ImGui.GetColorU32(active ? colors.Selection : colors.ItemBackground));
            drawList.AddRect(pos, pos + size, ImGui.GetColorU32(colors.Divider));
            var textSize = ImGui.CalcTextSize(fallbackLabel);
            drawList.AddText(pos + (size - textSize) * 0.5f, ImGui.GetColorU32(colors.ButtonText), fallbackLabel);
        }

        return clicked;
    }

    private void DrawPlaylistMenuSidebar(string spriteName, Vector2 pos, Vector2 size)
    {
        if (this.DrawNarrowSpriteForeground(spriteName, pos, size))
            return;

        var colors = this.plugin.CurrentSkin.PlaylistColors;
        var drawList = ImGui.GetForegroundDrawList();
        drawList.AddRectFilled(pos, pos + size, ImGui.GetColorU32(colors.SelectedBackground));
        drawList.AddLine(pos, pos + new Vector2(0, size.Y), ImGui.GetColorU32(colors.Text));
    }

    private bool DrawNarrowSpriteForeground(string spriteName, Vector2 position, Vector2 size)
    {
        if (!WinampSprites.TryGet(spriteName, out var sprite)
            || !this.plugin.CurrentSkin.TryGetTexture(sprite.Sheet, out var texture)
            || sprite.Width <= 0)
        {
            return false;
        }

        position = Snap(position);
        size = Snap(size);
        var ts = this.plugin.CurrentSkin.TextureScale;
        var columnWidth = size.X / sprite.Width;
        var v0 = ((sprite.Y * ts) + 0.5f) / texture.Height;
        var v1 = (((sprite.Y + sprite.Height) * ts) - 0.5f) / texture.Height;
        var drawList = ImGui.GetForegroundDrawList();

        // Draw each native column from its pixel centres. The sidebar is only 3px wide
        // and sits between cyan atlas separators, so a regular bilinear crop leaks cyan.
        for (var column = 0; column < sprite.Width; column++)
        {
            var sourceX = (sprite.X + column) * ts;
            var u0 = (sourceX + 0.5f) / texture.Width;
            var u1 = (sourceX + ts - 0.5f) / texture.Width;
            var x0 = position.X + column * columnWidth;
            var x1 = column == sprite.Width - 1 ? position.X + size.X : x0 + columnWidth;
            drawList.AddImage(
                texture.Handle,
                new Vector2(x0, position.Y),
                new Vector2(x1, position.Y + size.Y),
                new Vector2(u0, v0),
                new Vector2(u1, v1));
        }

        return true;
    }

    private bool DrawSpriteForeground(string spriteName, Vector2 position, Vector2 size)
    {
        if (!WinampSprites.TryGet(spriteName, out var sprite)
            || !this.plugin.CurrentSkin.TryGetTexture(sprite.Sheet, out var texture))
            return false;

        position = Snap(position);
        size = Snap(size);

        // Match SkinRenderer: sprite coords are native, the texture may be pre-upscaled by
        // TextureScale (2x mode), so scale the source coords before forming UVs.
        var ts = this.plugin.CurrentSkin.TextureScale;
        var uv0 = new Vector2(sprite.X * ts / texture.Width, sprite.Y * ts / texture.Height);
        var uv1 = new Vector2((sprite.X + sprite.Width) * ts / texture.Width, (sprite.Y + sprite.Height) * ts / texture.Height);
        ImGui.GetForegroundDrawList().AddImage(texture.Handle, position, position + size, uv0, uv1);
        return true;
    }

    private static Vector2 Snap(Vector2 value)
        => new(MathF.Floor(value.X + 0.001f), MathF.Floor(value.Y + 0.001f));

    private string Hint(string text)
        => this.plugin.Configuration.ShowHoverHints ? text : string.Empty;

    private void DrawPlaylistInfo(Vector2 origin, Vector2 baseSize, float scale)
    {
        var playlist = this.plugin.Configuration.Playlist;

        // Calculate total playlist time.
        var totalSeconds = 0.0;
        foreach (var entry in playlist)
        {
            if (entry.DurationSeconds > 0)
                totalSeconds += entry.DurationSeconds;
        }

        // Track count + total time label.
        var totalLabel = totalSeconds > 0
            ? $"{playlist.Count} tracks/{FormatDuration(totalSeconds)}"
            : $"{playlist.Count} tracks";

        // Top field: centered between list bottom and buttons.
        SkinTextRenderer.DrawText(this.plugin.CurrentSkin, totalLabel, origin + new Vector2(baseSize.X - 140, baseSize.Y - 28) * scale, 90 * scale, scale);

        // Elapsed timer in bottom field (y≈218, at button row level).
        if (!this.plugin.Configuration.IsStopped
            && !string.IsNullOrWhiteSpace(this.plugin.Configuration.LastAppliedOptionName)
            && this.plugin.Configuration.LastAppliedAtUtc != default)
        {
            var appliedEntry = this.controller.AppliedEntry() ?? this.controller.CurrentEntry();
            var duration = appliedEntry?.DurationSeconds ?? 0;

            // Keep in sync with PlayerWindow.EstimatedElapsedSeconds: include the seek
            // offset and clamp at the current track end until the controller advances.
            var elapsed = this.plugin.Configuration.EstimatedSeekOffsetSeconds
                + (DateTime.UtcNow - this.plugin.Configuration.LastAppliedAtUtc).TotalSeconds;
            if (duration > 0)
                elapsed = Math.Min(elapsed, duration);

            var time = TimeSpan.FromSeconds(Math.Max(0, elapsed));
            var timerLabel = time.TotalHours >= 1
                ? time.ToString(@"h\:mm\:ss")
                : time.ToString(@"mm\:ss");

            var timerX = baseSize.X - 53 - timerLabel.Length * 5;

            // Clear pre-drawn colon from bottom sprite.
            var colors = this.plugin.CurrentSkin.PlaylistColors;
            var clearPos = origin + new Vector2(timerX, baseSize.Y - 15) * scale;
            var clearSize = new Vector2(timerLabel.Length * 5, 6) * scale;
            ImGui.GetWindowDrawList().AddRectFilled(clearPos, clearPos + clearSize, ImGui.GetColorU32(colors.Background));

            SkinTextRenderer.DrawText(this.plugin.CurrentSkin, timerLabel, origin + new Vector2(timerX, baseSize.Y - 15) * scale, 40 * scale, scale);
        }
    }

    private bool BottomButton(string id, Vector2 pos, Vector2 size, string tooltip)
    {
        ImGui.SetCursorScreenPos(pos);
        var clicked = ImGui.InvisibleButton($"##playlist_{id}", size);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (this.plugin.Configuration.ShowHoverHints)
                ImGui.SetTooltip(tooltip);
        }
        return clicked;
    }

    public void DrawAddWindowBody()
    {
        var skin = this.plugin.CurrentSkin;
        SkinnedPanel.BeginWindowBody(skin, "add_track", AddTracksWindow.MinSize, resizable: true, onResize: size =>
        {
            this.plugin.Configuration.AddPopupWidth = size.X;
            this.plugin.Configuration.AddPopupHeight = size.Y;
            this.plugin.Save();
        });

        SkinnedPanel.Title(skin, "ADD TO PLAYLIST");
        if (SkinnedPanel.WindowCloseClicked(skin))
            this.plugin.AddTracksWindow.IsOpen = false;

        // Drop the column headers below the title bar so they don't collide with the title.
        var contentStart = SkinnedPanel.ContentCursorScreenPosition(this.plugin.CurrentSkin) + new Vector2(0, 16);
        var contentWidth = SkinnedPanel.ContentWidth(this.plugin.CurrentSkin);
        var contentBottom = SkinnedPanel.ContentBottomY(this.plugin.CurrentSkin);
        var gap = 8.0f;
        var groupWidth = MathF.Max(145, MathF.Min(190, contentWidth * 0.36f));
        var trackWidth = MathF.Max(220, contentWidth - groupWidth - gap);
        var rightX = contentStart.X + groupWidth + gap;
        var rowHeight = MathF.Max(18, ImGui.GetTextLineHeight() + 3);

        if (ImGui.IsWindowAppearing())
        {
            this.controller.RefreshGroups();
            this.addFilter = string.Empty;
            this.addGroupFilter = string.Empty;
            this.checkedAddOptions.Clear();
            this.addScrollOffset = 0;
            this.addGroupScrollOffset = 0;
            this.SelectDefaultAddGroup(preserveCurrent: false);
        }

        this.DrawColumnHeader(contentStart, groupWidth, "groups");
        this.DrawColumnHeader(new Vector2(rightX, contentStart.Y), trackWidth, "tracks");

        var filterY = contentStart.Y + ImGui.GetTextLineHeight() + 7;
        ImGui.SetCursorScreenPos(new Vector2(contentStart.X, filterY));
        ImGui.SetNextItemWidth(groupWidth);
        ImGui.InputTextWithHint("##addgroupfilter", "filter groups", ref this.addGroupFilter, 128);

        ImGui.SetCursorScreenPos(new Vector2(rightX, filterY));
        ImGui.SetNextItemWidth(trackWidth);
        ImGui.InputTextWithHint("##addfilter", "filter options", ref this.addFilter, 128);

        var listTop = filterY + ImGui.GetFrameHeight() + 6;
        var buttonRowY = contentBottom - 17;
        var listHeight = MathF.Max(60, buttonRowY - listTop - 8);
        var groups = this.controller.Groups.Values
            .Where(group => group.IsSingleSelection && this.MatchesGroupFilter(group.Name))
            .Select(group => group.Name)
            .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        this.DrawAddGroupList(contentStart + new Vector2(0, listTop - contentStart.Y), new Vector2(groupWidth, listHeight), groups, rowHeight);

        // The options actually listed right now. The add button acts on exactly this, so a
        // filtered list adds what you can see rather than the whole group behind it.
        var filteredOptions = new List<string>();
        if (string.IsNullOrWhiteSpace(this.addGroup)
            || !this.controller.Groups.TryGetValue(this.addGroup, out var optionGroup)
            || !optionGroup.IsSingleSelection)
        {
            ImGui.SetCursorScreenPos(new Vector2(rightX, listTop));
            ImGui.TextDisabled("Choose a single-selection music group first.");
        }
        else
        {
            filteredOptions = optionGroup.Options.Where(this.MatchesAddFilter).ToList();
            this.DrawAddOptionsList(
                new Vector2(rightX, listTop),
                new Vector2(trackWidth, listHeight),
                filteredOptions,
                rowHeight);
        }

        var buttonTotal = 80 + gap + 96 + gap + 112 + gap + 64;
        ImGui.SetCursorScreenPos(new Vector2(contentStart.X + MathF.Max(0, (contentWidth - buttonTotal) * 0.5f), buttonRowY));
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##refresh_tracks", "REFRESH", new Vector2(80, 15)))
        {
            this.controller.RefreshGroups();
            this.checkedAddOptions.Clear();
            this.SelectDefaultAddGroup(preserveCurrent: true);
        }

        // With a filter active the button adds the visible matches instead of the whole
        // group, and says so - filtering to a handful and silently adding two hundred is
        // the opposite of what the list is showing.
        // Keyed on the filter being active, not on it matching anything: a filter that
        // matches nothing must not quietly fall back to adding the whole group behind it.
        var addFiltered = !string.IsNullOrWhiteSpace(this.addFilter);
        SkinnedPanel.SameRow(gap);
        ImGui.BeginDisabled(addFiltered && filteredOptions.Count == 0);
        if (SkinnedPanel.Button(
                this.plugin.CurrentSkin,
                "##add_group",
                addFiltered ? "ADD FILTERED" : "ADD GROUP",
                new Vector2(96, 15)))
        {
            if (addFiltered)
                this.controller.AddPlaylistEntries(this.addGroup, filteredOptions);
            else
                this.controller.AddPlaylistGroup(this.addGroup);
        }

        ImGui.EndDisabled();

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(addFiltered
                ? $"Add the {filteredOptions.Count} listed tracks to the playlist"
                : "Add every track in this group to the playlist");
        }

        SkinnedPanel.SameRow(gap);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##add_checked", "ADD CHECKED", new Vector2(112, 15)))
        {
            this.controller.AddPlaylistEntries(this.addGroup, this.checkedAddOptions);
            this.checkedAddOptions.Clear();
        }

        SkinnedPanel.SameRow(gap);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##close_add", "CLOSE", new Vector2(64, 15)))
            this.plugin.AddTracksWindow.IsOpen = false;

        SkinnedPanel.EndWindowBody(this.plugin.CurrentSkin);
    }

    private void SelectDefaultAddGroup(bool preserveCurrent)
    {
        if (preserveCurrent
            && !string.IsNullOrWhiteSpace(this.addGroup)
            && this.controller.IsSupportedMusicGroup(this.addGroup))
        {
            return;
        }

        var selectedGroup = this.plugin.Configuration.SelectedOptionGroup;
        this.addGroup = !string.IsNullOrWhiteSpace(selectedGroup) && this.controller.IsSupportedMusicGroup(selectedGroup)
            ? selectedGroup
            : this.controller.Groups.Values
                .Where(group => group.IsSingleSelection)
                .Select(group => group.Name)
                .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault() ?? string.Empty;
    }

    private void DrawColumnHeader(Vector2 pos, float width, string label)
    {
        var drawList = ImGui.GetWindowDrawList();
        var dividerColor = ImGui.GetColorU32(this.plugin.CurrentSkin.GenColors.Divider);

        // Prefer the GEN.bmp active-letter font (the generic-window titlebar font);
        // fall back to plain ImGui text if the skin has no GEN sheet. The header sits
        // above a clean full-width underline that separates it from the list below.
        if (GenTextRenderer.DrawText(this.plugin.CurrentSkin, label, pos + new Vector2(1, 1), 1f, active: true))
        {
            var underlineY = pos.Y + 11;
            drawList.AddLine(new Vector2(pos.X, underlineY), new Vector2(pos.X + width, underlineY), dividerColor);
            return;
        }

        var text = label.ToUpperInvariant();
        var size = ImGui.CalcTextSize(text);
        drawList.AddText(pos, ImGui.GetColorU32(this.plugin.CurrentSkin.GenColors.WindowText), text);
        var lineY = pos.Y + size.Y + 2;
        drawList.AddLine(new Vector2(pos.X, lineY), new Vector2(pos.X + width, lineY), dividerColor);
    }

    private void DrawAddGroupList(Vector2 listOrigin, Vector2 listSize, IReadOnlyList<string> groups, float rowHeight)
    {
        var colors = this.plugin.CurrentSkin.GenColors;
        var scrollbarWidth = 14.0f;
        var contentHeight = groups.Count * rowHeight;
        var needsScrollbar = contentHeight > listSize.Y;
        var childWidth = MathF.Max(20, listSize.X - (needsScrollbar ? scrollbarWidth + 2 : 0));
        var maxScroll = Math.Max(0, contentHeight - listSize.Y);
        this.addGroupScrollOffset = Math.Clamp(this.addGroupScrollOffset, 0, maxScroll);

        var wheel = ImGui.GetIO().MouseWheel;
        if (ImGui.IsMouseHoveringRect(listOrigin, listOrigin + listSize) && wheel != 0)
            this.addGroupScrollOffset = Math.Clamp(this.addGroupScrollOffset - wheel * rowHeight * 3, 0, maxScroll);

        ImGui.GetWindowDrawList().AddRectFilled(listOrigin, listOrigin + listSize, ImGui.GetColorU32(colors.ItemBackground));
        ImGui.SetCursorScreenPos(listOrigin);

        // Zero child padding + item spacing so the rendered row pitch is exactly rowHeight,
        // matching contentHeight/maxScroll; otherwise the GEN style's padding/spacing makes
        // the list taller than computed and the last rows become unreachable.
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        ImGui.BeginChild("add_groups", new Vector2(childWidth, listSize.Y), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        ImGui.SetCursorPosY(-this.addGroupScrollOffset);

        foreach (var group in groups)
        {
            var selected = string.Equals(group, this.addGroup, StringComparison.OrdinalIgnoreCase);
            var rowStart = ImGui.GetCursorScreenPos();
            ImGui.PushID(group);
            ImGui.InvisibleButton("##group", new Vector2(childWidth, rowHeight));
            if (selected)
                ImGui.GetWindowDrawList().AddRectFilled(rowStart, rowStart + new Vector2(childWidth, rowHeight), ImGui.GetColorU32(colors.Selection));

            var textColor = selected ? colors.ButtonText : colors.ItemForeground;
            ImGui.PushClipRect(rowStart, rowStart + new Vector2(childWidth, rowHeight), true);
            ImGui.GetWindowDrawList().AddText(rowStart + new Vector2(3, MathF.Max(0, (rowHeight - ImGui.GetTextLineHeight()) * 0.5f)), ImGui.GetColorU32(textColor), group);
            ImGui.PopClipRect();

            if (ImGui.IsItemClicked())
            {
                this.addGroup = group;
                this.addFilter = string.Empty;
                this.checkedAddOptions.Clear();
                this.addScrollOffset = 0;
            }

            ImGui.PopID();
        }

        if (groups.Count == 0)
            ImGui.TextDisabled("No groups");

        ImGui.EndChild();
        ImGui.PopStyleVar(2);

        if (needsScrollbar)
        {
            this.DrawAddScrollbar(
                "add_group",
                listOrigin + new Vector2(listSize.X - scrollbarWidth, 0),
                new Vector2(scrollbarWidth, listSize.Y),
                contentHeight,
                listSize.Y,
                rowHeight,
                ref this.addGroupScrollOffset,
                ref this.draggingAddGroupScrollbar,
                ref this.addGroupScrollbarDragStartY,
                ref this.addGroupScrollbarDragStartOffset);
        }
    }

    private void DrawAddOptionsList(Vector2 listOrigin, Vector2 listSize, IReadOnlyList<string> options, float rowHeight)
    {
        var listHeight = listSize.Y;
        var listWidth = listSize.X;
        var scrollbarWidth = 14.0f;
        var contentHeight = options.Count * rowHeight;
        var needsScrollbar = contentHeight > listHeight;
        var childWidth = MathF.Max(20, listWidth - (needsScrollbar ? scrollbarWidth + 2 : 0));
        var maxScroll = Math.Max(0, contentHeight - listHeight);
        this.addScrollOffset = Math.Clamp(this.addScrollOffset, 0, maxScroll);

        var wheel = ImGui.GetIO().MouseWheel;
        if (ImGui.IsMouseHoveringRect(listOrigin, listOrigin + new Vector2(listWidth, listHeight)) && wheel != 0)
            this.addScrollOffset = Math.Clamp(this.addScrollOffset - wheel * rowHeight * 3, 0, maxScroll);

        ImGui.SetCursorScreenPos(listOrigin);
        ImGui.GetWindowDrawList().AddRectFilled(listOrigin, listOrigin + listSize, ImGui.GetColorU32(this.plugin.CurrentSkin.GenColors.ItemBackground));

        // Zero child padding + item spacing so the row pitch matches contentHeight/maxScroll
        // (same fix as the groups list - otherwise the bottom options can't be scrolled to).
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        ImGui.BeginChild("add_options", new Vector2(childWidth, listHeight), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        ImGui.SetCursorPosY(-this.addScrollOffset);
        for (var index = 0; index < options.Count; index++)
        {
            var option = options[index];
            var exists = this.plugin.Configuration.Playlist.Any(entry => IsEntryIdentity(entry, this.addGroup, option));
            ImGui.PushID(option);
            var selected = this.checkedAddOptions.Contains(option);
            if (exists)
                this.checkedAddOptions.Remove(option);

            var rowStart = ImGui.GetCursorScreenPos();
            if (ImGui.IsMouseHoveringRect(rowStart, rowStart + new Vector2(childWidth, rowHeight)))
            {
                var hoverColor = exists
                    ? this.plugin.CurrentSkin.GenColors.ItemBackground
                    : this.plugin.CurrentSkin.GenColors.Selection;
                ImGui.GetWindowDrawList().AddRectFilled(
                    rowStart,
                    rowStart + new Vector2(childWidth, rowHeight),
                    ImGui.GetColorU32(hoverColor));
            }

            ImGui.SetCursorScreenPos(rowStart + new Vector2(2, MathF.Max(0, (rowHeight - 14) * 0.5f)));
            if (exists)
                ImGui.BeginDisabled();
            if (SkinnedPanel.ToggleButton(this.plugin.CurrentSkin, "##check", "+", selected, new Vector2(14, 14)))
            {
                if (selected)
                    this.checkedAddOptions.Remove(option);
                else
                    this.checkedAddOptions.Add(option);
            }
            if (exists)
                ImGui.EndDisabled();

            var label = exists ? $"{option} (added)" : option;
            var labelX = 22.0f;
            var labelPos = rowStart + new Vector2(labelX, MathF.Max(0, (rowHeight - ImGui.GetTextLineHeight()) * 0.5f));
            var labelSize = new Vector2(MathF.Max(1, childWidth - labelX), rowHeight);
            ImGui.SetCursorScreenPos(rowStart + new Vector2(labelX, 0));
            ImGui.InvisibleButton("##option", labelSize);
            if (!exists && ImGui.IsItemClicked())
            {
                this.controller.AddPlaylistEntry(this.addGroup, option);
                this.checkedAddOptions.Remove(option);
            }

            var textColor = exists
                ? this.plugin.CurrentSkin.GenColors.Divider
                : this.plugin.CurrentSkin.GenColors.ItemForeground;
            ImGui.PushClipRect(rowStart, rowStart + new Vector2(childWidth, rowHeight), true);
            ImGui.GetWindowDrawList().AddText(labelPos, ImGui.GetColorU32(textColor), label);
            ImGui.PopClipRect();

            ImGui.SetCursorScreenPos(rowStart + new Vector2(0, rowHeight));
            ImGui.PopID();
        }

        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        if (needsScrollbar)
        {
            this.DrawAddScrollbar(
                "add_track",
                listOrigin + new Vector2(listWidth - scrollbarWidth, 0),
                new Vector2(scrollbarWidth, listHeight),
                contentHeight,
                listHeight,
                rowHeight,
                ref this.addScrollOffset,
                ref this.draggingAddScrollbar,
                ref this.addScrollbarDragStartY,
                ref this.addScrollbarDragStartOffset);
        }
    }

    private void DrawAddScrollbar(
        string id,
        Vector2 pos,
        Vector2 size,
        float contentHeight,
        float viewHeight,
        float rowHeight,
        ref float scrollOffset,
        ref bool dragging,
        ref float scrollbarDragStartY,
        ref float scrollbarDragStartOffset)
    {
        var maxScroll = Math.Max(0, contentHeight - viewHeight);
        const float ArrowSize = 14.0f;
        const float ThumbHeight = 28.0f;
        var arrowSize = ArrowSize;
        ImGui.SetCursorScreenPos(pos);
        ImGui.InvisibleButton($"##{id}_scrollbar_capture", size);
        var upRect = new Vector2(pos.X, pos.Y);
        var downRect = new Vector2(pos.X, pos.Y + size.Y - arrowSize);
        var trackTop = pos.Y + arrowSize;
        var trackHeight = Math.Max(1, size.Y - arrowSize * 2);
        var mouse = ImGui.GetIO().MousePos;
        var upHovered = IsInRect(mouse, upRect, upRect + new Vector2(size.X, arrowSize));
        var downHovered = IsInRect(mouse, downRect, downRect + new Vector2(size.X, arrowSize));
        var upPressed = upHovered && ImGui.IsMouseDown(ImGuiMouseButton.Left);
        var downPressed = downHovered && ImGui.IsMouseDown(ImGuiMouseButton.Left);
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(pos, pos + size, ImGui.GetColorU32(this.plugin.CurrentSkin.GenColors.ItemBackground));
        SkinRenderer.DrawSprite(this.plugin.CurrentSkin, upPressed ? "GENEX_SCROLL_UP_PRESSED" : "GENEX_SCROLL_UP", upRect, new Vector2(size.X, arrowSize));
        SkinRenderer.DrawSprite(this.plugin.CurrentSkin, downPressed ? "GENEX_SCROLL_DOWN_PRESSED" : "GENEX_SCROLL_DOWN", downRect, new Vector2(size.X, arrowSize));
        drawList.AddRectFilled(
            new Vector2(pos.X, trackTop),
            new Vector2(pos.X + size.X, trackTop + trackHeight),
            ImGui.GetColorU32(this.plugin.CurrentSkin.GenColors.ItemBackground));
        if (upHovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            scrollOffset = Math.Clamp(scrollOffset - rowHeight * 3, 0, maxScroll);
        if (downHovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            scrollOffset = Math.Clamp(scrollOffset + rowHeight * 3, 0, maxScroll);

        if (maxScroll <= 0)
            return;

        var handleHeight = Math.Min(ThumbHeight, trackHeight);
        var track = Math.Max(1, trackHeight - handleHeight);
        var handleY = trackTop + (scrollOffset / maxScroll) * track;
        var handlePos = new Vector2(pos.X, handleY);
        var handleSize = new Vector2(size.X, handleHeight);
        var overHandle = mouse.X >= handlePos.X && mouse.X <= handlePos.X + handleSize.X
            && mouse.Y >= handlePos.Y && mouse.Y <= handlePos.Y + handleSize.Y;
        var overTrack = mouse.X >= pos.X && mouse.X <= pos.X + size.X && mouse.Y >= trackTop && mouse.Y <= trackTop + trackHeight;

        if (overHandle && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            dragging = true;
            scrollbarDragStartY = mouse.Y;
            scrollbarDragStartOffset = scrollOffset;
        }
        else if (overTrack && !overHandle && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            scrollOffset = Math.Clamp(((mouse.Y - trackTop - handleHeight * 0.5f) / track) * maxScroll, 0, maxScroll);
        }

        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            dragging = false;

        if (dragging)
            scrollOffset = Math.Clamp(scrollbarDragStartOffset + ((mouse.Y - scrollbarDragStartY) / track) * maxScroll, 0, maxScroll);

        handleY = trackTop + (scrollOffset / maxScroll) * track;
        handlePos = new Vector2(pos.X, handleY);
        SkinRenderer.DrawSprite(this.plugin.CurrentSkin, dragging ? "GENEX_SCROLL_VERTICAL_THUMB_PRESSED" : "GENEX_SCROLL_VERTICAL_THUMB", handlePos, handleSize);
    }

    private void DrawRemovePopup()
    {
        if (!SkinnedPanel.BeginPopup(this.plugin.CurrentSkin, "remove_track", RemovePopupSize, RemovePopupSize, false, null))
            return;

        this.CenterCompactPopupContent(58);
        var entries = this.pendingRemoveEntries;
        SkinnedPanel.Title(
            this.plugin.CurrentSkin,
            entries.Count > 1 ? "Remove selected tracks" : "Remove selected track");
        if (entries.Count > 0)
        {
            SkinnedPanel.TextCentered(
                this.plugin.CurrentSkin,
                entries.Count == 1 ? entries[0].Label : $"{entries.Count} tracks");
        }

        this.ConfirmButtonRow(80 + 5 + 80);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##confirm_remove", "REMOVE", new Vector2(80, 15)))
        {
            this.controller.RemovePlaylistEntries(entries.ToList());
            this.pendingRemoveEntries.Clear();
            this.ClearSelection();
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine(0, 5);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##cancel_remove", "CANCEL", new Vector2(80, 15)))
        {
            this.pendingRemoveEntries.Clear();
            ImGui.CloseCurrentPopup();
        }

        SkinnedPanel.EndPopup(this.plugin.CurrentSkin);
    }

    private void DrawCropPopup()
    {
        if (!SkinnedPanel.BeginPopup(this.plugin.CurrentSkin, "crop_playlist", ClearPopupSize, ClearPopupSize, false, null))
            return;

        this.CenterCompactPopupContent(58);
        var keep = this.pendingCropEntries;
        SkinnedPanel.Title(
            this.plugin.CurrentSkin,
            keep.Count > 1 ? "Remove all except selection" : "Remove all except this");
        if (keep.Count > 0)
        {
            SkinnedPanel.TextCentered(
                this.plugin.CurrentSkin,
                keep.Count == 1 ? keep[0].Label : $"{keep.Count} tracks");
        }

        this.ConfirmButtonRow(80 + 5 + 80);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##confirm_crop", "CROP", new Vector2(80, 15)))
        {
            this.controller.CropToEntries(keep.ToList());
            this.pendingCropEntries.Clear();
            this.ClearSelection();
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine(0, 5);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##cancel_crop", "CANCEL", new Vector2(80, 15)))
        {
            this.pendingCropEntries.Clear();
            ImGui.CloseCurrentPopup();
        }

        SkinnedPanel.EndPopup(this.plugin.CurrentSkin);
    }

    private void DrawMiscPopup()
    {
        if (!SkinnedPanel.BeginPopup(this.plugin.CurrentSkin, "clear_playlist", ClearPopupSize, ClearPopupSize, false, null))
            return;

        this.CenterCompactPopupContent(58);
        SkinnedPanel.Title(this.plugin.CurrentSkin, "Clear active playlist");
        SkinnedPanel.TextCentered(this.plugin.CurrentSkin, "Saved playlist presets are not deleted.", true);
        this.ConfirmButtonRow(80 + 5 + 80);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##confirm_clear", "CLEAR", new Vector2(80, 15)))
        {
            this.controller.ClearPlaylist();
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine(0, 5);
        if (SkinnedPanel.Button(this.plugin.CurrentSkin, "##cancel_clear", "CANCEL", new Vector2(80, 15)))
            ImGui.CloseCurrentPopup();

        SkinnedPanel.EndPopup(this.plugin.CurrentSkin);
    }

    private bool MatchesAddFilter(string option)
        => string.IsNullOrWhiteSpace(this.addFilter) || option.Contains(this.addFilter, StringComparison.OrdinalIgnoreCase);

    private bool MatchesGroupFilter(string group)
        => string.IsNullOrWhiteSpace(this.addGroupFilter) || group.Contains(this.addGroupFilter, StringComparison.OrdinalIgnoreCase);

    private bool PlaylistUsesMultipleGroups()
        => this.plugin.Configuration.Playlist
            .Select(entry => entry.OptionGroup)
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Skip(1)
            .Any();

    private static bool IsEntryIdentity(PlaylistEntry entry, string optionGroup, string optionName)
        => PlaylistFormat.IsEntryIdentity(entry, optionGroup, optionName);

    private static bool IsInRect(Vector2 point, Vector2 min, Vector2 max)
        => point.X >= min.X && point.X <= max.X && point.Y >= min.Y && point.Y <= max.Y;

    private static string DurationLabel(PlaylistEntry entry)
        => entry.DurationSeconds > 0
            ? FormatDuration(entry.DurationSeconds)
            : PlaylistFormat.TryParseDuration(entry.Duration, out var seconds)
                ? FormatDuration(seconds)
                : "--:--";

    private static string FormatDuration(double seconds)
        => PlaylistFormat.FormatDuration(seconds);

    private void DrawChrome(Vector2 origin, Vector2 size, float scale)
    {
        var baseSize = size / scale;
        if (this.plugin.CurrentSkin.HasPlaylistTexture)
        {
            // Fill the whole window with the playlist background first, so no strip between
            // the frame sprites (e.g. just under the title bar) is left transparent now that
            // the window itself has no ImGui background.
            ImGui.GetWindowDrawList().AddRectFilled(origin, origin + size, ImGui.GetColorU32(this.plugin.CurrentSkin.PlaylistColors.Background));

            var selectedSuffix = string.Empty;
            SkinRenderer.DrawSprite(this.plugin.CurrentSkin, $"PLAYLIST_TOP_LEFT_CORNER{selectedSuffix}", origin, new Vector2(25, 20) * scale);
            var titleX = MathF.Max(25, MathF.Floor((baseSize.X - 100) * 0.5f));
            SkinRenderer.TileHorizontal(this.plugin.CurrentSkin, $"PLAYLIST_TOP_TILE{selectedSuffix}", origin + new Vector2(25, 0) * scale, (titleX - 25) * scale, scale);
            SkinRenderer.DrawSprite(this.plugin.CurrentSkin, $"PLAYLIST_TITLE_BAR{selectedSuffix}", origin + new Vector2(titleX, 0) * scale, new Vector2(100, 20) * scale);
            SkinRenderer.TileHorizontal(this.plugin.CurrentSkin, $"PLAYLIST_TOP_TILE{selectedSuffix}", origin + new Vector2(titleX + 100, 0) * scale, (baseSize.X - titleX - 125) * scale, scale);
            SkinRenderer.DrawSprite(this.plugin.CurrentSkin, $"PLAYLIST_TOP_RIGHT_CORNER{selectedSuffix}", origin + new Vector2(baseSize.X - 25, 0) * scale, new Vector2(25, 20) * scale);

            SkinRenderer.TileVertical(this.plugin.CurrentSkin, "PLAYLIST_LEFT_TILE", origin + new Vector2(0, 20) * scale, (baseSize.Y - 58) * scale, scale);
            SkinRenderer.TileVertical(this.plugin.CurrentSkin, "PLAYLIST_RIGHT_TILE", origin + new Vector2(baseSize.X - 20, 20) * scale, (baseSize.Y - 58) * scale, scale);
            SkinRenderer.DrawSprite(this.plugin.CurrentSkin, "PLAYLIST_BOTTOM_LEFT_CORNER", origin + new Vector2(0, baseSize.Y - 38) * scale, new Vector2(125, 38) * scale);
            SkinRenderer.TileHorizontal(this.plugin.CurrentSkin, "PLAYLIST_BOTTOM_TILE", origin + new Vector2(125, baseSize.Y - 38) * scale, Math.Max(0, baseSize.X - 275) * scale, scale);
            SkinRenderer.DrawSprite(this.plugin.CurrentSkin, "PLAYLIST_BOTTOM_RIGHT_CORNER", origin + new Vector2(baseSize.X - 150, baseSize.Y - 38) * scale, new Vector2(150, 38) * scale);
            return;
        }

        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(origin, origin + size, ImGui.GetColorU32(new Vector4(0.11f, 0.11f, 0.16f, 1.0f)));
        drawList.AddRectFilled(origin + new Vector2(8, 20) * scale, origin + new Vector2(baseSize.X - 8, baseSize.Y - 26) * scale, ImGui.GetColorU32(new Vector4(0.0f, 0.0f, 0.0f, 1.0f)));
        drawList.AddRect(origin, origin + size, ImGui.GetColorU32(new Vector4(0.72f, 0.72f, 0.82f, 1.0f)));
    }

    private void UpdateDocking(float scale)
    {
        // The playlist is always docked directly below the player window, taking the
        // player's current (full or shaded) height into account.
        if (!this.plugin.Configuration.HasPlayerWindowPosition)
            return;

        // Prefer the player's actual rendered height so the playlist sits flush against its
        // real bottom edge at any UI scale; fall back to the computed height if not drawn yet.
        var mainHeight = this.plugin.PlayerWindow.RenderedHeight > 0
            ? this.plugin.PlayerWindow.RenderedHeight
            : this.plugin.PlayerWindow.CurrentSize.Y * scale;
        this.DockTo(new Vector2(this.plugin.Configuration.PlayerWindowX, this.plugin.Configuration.PlayerWindowY + mainHeight));
    }

    private void HandleResize(Vector2 origin, Vector2 baseSize, float scale)
    {
        var mouse = ImGui.GetIO().MousePos;
        var gripSize = new Vector2(18, 18) * scale;
        var gripMin = origin + baseSize * scale - gripSize;
        var gripMax = origin + baseSize * scale;
        var hovered = mouse.X >= gripMin.X && mouse.X <= gripMax.X && mouse.Y >= gripMin.Y && mouse.Y <= gripMax.Y;
        if (hovered || this.resizing)
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
        if (hovered && this.plugin.Configuration.ShowHoverHints)
            ImGui.SetTooltip("Drag to resize playlist");

        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            this.resizing = true;
            this.resizeStartMouse = mouse;
            this.resizeStartSize = baseSize;
        }

        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            if (this.resizing)
                this.plugin.Save();

            this.resizing = false;
        }

        if (!this.resizing)
            return;

        var delta = (mouse - this.resizeStartMouse) / scale;
        var next = this.SnapSize(this.resizeStartSize + delta);
        this.plugin.Configuration.PlaylistWidth = next.X;
        this.plugin.Configuration.PlaylistHeight = next.Y;
        this.Size = next * scale;
        this.SizeCondition = ImGuiCond.Always;
    }

    private Vector2 BaseSize()
        => this.SnapSize(new Vector2(
            this.plugin.Configuration.PlaylistWidth <= 0 ? MinSize.X : this.plugin.Configuration.PlaylistWidth,
            this.plugin.Configuration.PlaylistHeight <= 0 ? MinSize.Y : this.plugin.Configuration.PlaylistHeight));

    private Vector2 ListSize(Vector2 baseSize)
        => new(Math.Max(1, baseSize.X - 32), Math.Max(1, baseSize.Y - 61));

    private Vector2 SnapSize(Vector2 size)
    {
        var width = MinSize.X + MathF.Round(MathF.Max(0, size.X - MinSize.X) / WidthStep) * WidthStep;
        var height = MinSize.Y + MathF.Round(MathF.Max(0, size.Y - MinSize.Y) / HeightStep) * HeightStep;
        return new Vector2(Math.Max(MinSize.X, width), Math.Max(MinSize.Y, height));
    }

    private static unsafe bool TryReadPayloadIndex(ImGuiPayloadPtr payload, out int index)
    {
        index = -1;
        if (payload.Handle == null)
            return false;

        var bytes = new ReadOnlySpan<byte>(payload.Data, payload.DataSize);
        if (bytes.Length < sizeof(int))
            return false;

        index = MemoryMarshal.Read<int>(bytes);
        return true;
    }

    private void CenterCompactPopupContent(float blockHeight)
    {
        var content = SkinnedPanel.ContentCursorScreenPosition(this.plugin.CurrentSkin);
        var bodyTop = ImGui.GetWindowPos().Y + 20;
        var bodyBottom = SkinnedPanel.ContentBottomY(this.plugin.CurrentSkin);
        var y = bodyTop + MathF.Max(0, (bodyBottom - bodyTop - blockHeight) * 0.5f);
        ImGui.SetCursorScreenPos(new Vector2(content.X, y));
    }

    /// <summary>Place the next (centered) button row just above the window's bottom border.</summary>
    private void ConfirmButtonRow(float buttonsWidth)
    {
        var content = SkinnedPanel.ContentCursorScreenPosition(this.plugin.CurrentSkin);
        var y = SkinnedPanel.ContentBottomY(this.plugin.CurrentSkin) - 16;
        ImGui.SetCursorScreenPos(new Vector2(content.X, y));
        SkinnedPanel.CenterNextItem(this.plugin.CurrentSkin, buttonsWidth);
    }

}
