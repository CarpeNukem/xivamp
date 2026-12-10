using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using xivAMP.Skin;

namespace xivAMP.Windows;

public sealed partial class PlaylistWindow
{
    private enum PlaylistView { Set, Library, Queue, History }

    private PlaylistView view;
    private readonly Dictionary<PlaylistView, PlaylistPanel> panels = [];
    private readonly Dictionary<PlaylistView, ListScroll> panelScroll = new()
    {
        [PlaylistView.Library] = new(), [PlaylistView.Queue] = new(), [PlaylistView.History] = new(),
    };
    private bool setOnly;
    private TrackLibrary? library;
    private int libraryRevision = -1;
    private string? searchQuery;
    private bool searchedSetOnly;
    private TrackNameTags searchedHiddenTags;
    private IReadOnlyList<LibraryTrack> results = [];
    private LibraryTrack? selectedResult;
    private readonly HashSet<PlaylistEntry> checkedDurations = [];
    private bool confirmNewSession;
    private PlaylistEntry? draggedRequest;
    private PlaylistEntry? menuRequest;
    private PlayedTrack? menuPlay;
    internal void RegisterPanels(WindowSystem windows)
    {
        foreach (var panelView in this.panelScroll.Keys)
        {
            var panel = new PlaylistPanel(this, panelView);
            this.panels.Add(panelView, panel);
            windows.AddWindow(panel);
        }
    }

    internal void ClosePanels()
    {
        foreach (var panel in this.panels.Values)
            panel.IsOpen = false;
    }

    internal void RefreshTabVisibility()
    {
        foreach (var (panelView, panel) in this.panels)
            if (!this.IsViewVisible(panelView))
                panel.IsOpen = false;

        if (!this.IsViewVisible(this.view))
            this.SwitchView(PlaylistView.Set);
    }

    private bool IsViewVisible(PlaylistView panelView) => panelView switch
    {
        PlaylistView.Library => this.plugin.Configuration.ShowPlaylistLibrary,
        PlaylistView.Queue => this.plugin.Configuration.ShowPlaylistQueue,
        PlaylistView.History => this.plugin.Configuration.ShowPlaylistHistory,
        _ => true,
    };

    private void SwitchView(PlaylistView next)
    {
        if (this.view != next)
        {
            if (this.panels.TryGetValue(next, out var panel))
            {
                panel.IsOpen = false;
                panel.Separate = false;
                this.panelScroll[next].Requested = this.panelScroll[next].Offset;
            }
            this.view = next;
            this.setScroll.Dragging = false;
            this.focusPlaylistSearch = next == PlaylistView.Library;
        }
        this.remMenuOpen = this.miscMenuOpen = this.listMenuOpen = false;
    }

    private void DrawWorkspace(Vector2 pos, Vector2 size, float scale)
    {
        var line = PlaylistRowHeight(scale);
        var queue = this.controller.UpNext;
        var interactive = !this.remMenuOpen && !this.miscMenuOpen && !this.listMenuOpen && !this.fileInfoPopupOpen;
        ImGui.BeginDisabled(!interactive);
        var draw = ImGui.GetWindowDrawList();
        var divider = ImGui.GetColorU32(this.plugin.CurrentSkin.GenColors.Divider);
        var showLibrary = this.IsViewVisible(PlaylistView.Library);
        var showQueue = this.IsViewVisible(PlaylistView.Queue);
        var showHistory = this.IsViewVisible(PlaylistView.History);
        var tabCount = 1 + (showLibrary ? 1 : 0) + (showQueue ? 1 : 0) + (showHistory ? 1 : 0);
        if (tabCount > 1)
        {
            var tabWidth = size.X / tabCount;
            if (this.WorkspaceButton("SET", pos, tabWidth, line, scale, this.view == PlaylistView.Set))
                this.SwitchView(PlaylistView.Set);
            var nextTab = 1;
            if (showLibrary)
                this.DrawPanelTab(PlaylistView.Library, "LIBRARY", pos + new Vector2(tabWidth * nextTab++, 0), tabWidth, line, scale);
            if (showQueue)
            {
                var label = queue.Pending.Count == 0 ? "QUEUE" : $"QUEUE {queue.Pending.Count}";
                this.DrawPanelTab(PlaylistView.Queue, label, pos + new Vector2(tabWidth * nextTab++, 0), tabWidth, line, scale);
            }
            if (showHistory)
                this.DrawPanelTab(PlaylistView.History, "HISTORY", pos + new Vector2(tabWidth * nextTab, 0), tabWidth, line, scale);

            for (var tab = 1; tab < tabCount; tab++)
            {
                var x = pos.X + tabWidth * tab;
                draw.AddLine(new Vector2(x, pos.Y + 3 * scale), new Vector2(x, pos.Y + line - 3 * scale), divider, scale);
            }
            draw.AddLine(pos + new Vector2(0, line), pos + new Vector2(size.X, line), divider, scale);
            pos.Y += line + 2 * scale;
            size.Y -= line + 2 * scale;
        }

        switch (this.view)
        {
            case PlaylistView.Set:
                var preset = this.plugin.Configuration.ActivePlaylistPresetName;
                var title = string.IsNullOrEmpty(preset) ? "Current set" : preset;
                if (this.plugin.Configuration.ActivePlaylistPresetModified)
                    title += " *";
                var headerHeight = line + 4 * scale;
                const string editorLabel = "SET EDITOR";
                var editorLabelSize = ImGui.CalcTextSize(editorLabel) * scale;
                var editorSize = new Vector2(Math.Min(size.X / 2, editorLabelSize.X + 14 * scale), headerHeight - 4 * scale);
                var nameWidth = size.X - editorSize.X - 3 * scale;
                var editorPos = pos + new Vector2(nameWidth, 2 * scale);
                var colors = this.plugin.CurrentSkin.PlaylistColors;
                var headerBg = Vector4.Lerp(colors.Background, colors.Text, 0.13f);
                draw.AddRectFilled(pos, pos + new Vector2(size.X, headerHeight), ImGui.GetColorU32(headerBg));
                ImGui.SetCursorScreenPos(pos);
                var openEditor = ImGui.InvisibleButton("##set_presets", new Vector2(nameWidth, headerHeight));
                this.DrawRowText(pos + new Vector2(3 * scale, 0), nameWidth - 6 * scale, headerHeight, title, "", false, false, scale);
                openEditor |= this.WorkspaceButton(editorLabel, editorPos, editorSize.X, editorSize.Y, scale,
                    active: this.plugin.SetEditor.IsOpen, background: Vector4.UnitW);
                draw.AddRect(editorPos, editorPos + editorSize, ImGui.IsItemHovered() ? ImGui.GetColorU32(colors.Text) : divider);
                if (openEditor)
                {
                    if (this.plugin.SetEditor.IsOpen)
                        this.plugin.SetEditor.IsOpen = false;
                    else
                        this.plugin.SetEditor.OpenEditor();
                }
                pos.Y += headerHeight;
                size.Y -= headerHeight;
                if (showQueue && queue.Pending.Count > 0)
                {
                    ImGui.SetCursorScreenPos(pos);
                    if (ImGui.InvisibleButton("##next_request", new Vector2(size.X, line)))
                        this.OpenPanelView(PlaylistView.Queue);
                    this.DrawRowText(pos, size.X, line, $"Up next: {queue.Pending[0].Label}", DurationLabel(queue.Pending[0]), false, false, scale);
                    pos.Y += line;
                    size.Y -= line;
                }
                draw.AddLine(pos, pos + new Vector2(size.X, 0), divider, scale);
                pos.Y += 3 * scale;
                size.Y -= 3 * scale;
                var edit = interactive && !this.trackContextMenuOpen;
                var rowCount = this.DrawRows(pos, size, scale, edit);
                this.DrawScrollbar(pos, size, scale, rowCount, edit, this.setScroll);
                break;
            default:
                this.DrawPanelContent(this.view, pos, size, line, scale, interactive);
                break;
        }
        ImGui.EndDisabled();
    }

    private void DrawPanelTab(PlaylistView panelView, string label, Vector2 pos, float width, float line, float scale)
    {
        var panel = this.panels[panelView];
        if (this.WorkspaceButton(label, pos, width, line, scale, panel.IsOpen || this.view == panelView))
        {
            if (panel.Separate)
                this.TogglePanel(panelView);
            else
                this.SwitchView(panelView);
        }
        if (ImGui.IsItemHovered() && this.plugin.Configuration.ShowHoverHints)
            ImGui.SetTooltip(panel.Separate ? "Click to toggle the separate window. Right-click to return it to the playlist."
                : "Click to view here. Right-click for window options.");
        this.PushPlaylistMenuStyle(scale);
        if (ImGui.BeginPopupContextItem($"window_{panelView}"))
        {
            if (ImGui.MenuItem(panel.IsOpen ? "Close separate window" : "Open in separate window"))
                this.TogglePanel(panelView);
            if (panel.Separate && ImGui.MenuItem("Show in playlist"))
                this.SwitchView(panelView);
            ImGui.EndPopup();
        }
        PopPlaylistMenuStyle();
    }

    private void OpenPanelView(PlaylistView panelView)
    {
        if (!this.IsViewVisible(panelView))
            return;

        var panel = this.panels[panelView];
        if (!panel.Separate)
            this.SwitchView(panelView);
        else if (!panel.IsOpen)
            this.TogglePanel(panelView);
        else
            panel.BringToFront();
    }

    private void TogglePanel(PlaylistView panelView)
    {
        if (this.view == panelView)
            this.SwitchView(PlaylistView.Set);
        var panel = this.panels[panelView];
        panel.Separate = true;
        panel.IsOpen = !panel.IsOpen;
        var scroll = this.panelScroll[panelView];
        scroll.Requested = scroll.Offset;
        scroll.Dragging = false;
        if (panel.IsOpen && panelView == PlaylistView.Library)
            this.focusPlaylistSearch = true;
    }

    private void DrawPanelContent(PlaylistView panelView, Vector2 pos, Vector2 size, float line, float scale, bool interactive)
    {
        switch (panelView)
        {
            case PlaylistView.Library:
                this.DrawLibrary(pos, size, line, scale, interactive);
                break;
            case PlaylistView.Queue:
                this.DrawRequestQueue(pos, size, line, scale, interactive);
                break;
            case PlaylistView.History:
                this.DrawHistory(pos, size, line, scale, interactive);
                break;
        }
    }

    private bool WorkspaceButton(string text, Vector2 pos, float width, float height, float scale,
        bool active = false, bool enabled = true, Vector4? background = null)
    {
        var colors = this.plugin.CurrentSkin.PlaylistColors;
        ImGui.SetCursorScreenPos(pos);
        ImGui.BeginDisabled(!enabled);
        var clicked = ImGui.InvisibleButton($"##workspace_{text}", new Vector2(width, height));
        var draw = ImGui.GetWindowDrawList();
        if (background.HasValue || active || ImGui.IsItemHovered())
            draw.AddRectFilled(pos, pos + new Vector2(width, height), ImGui.GetColorU32(background ?? colors.SelectedBackground));
        if (active)
            draw.AddLine(pos + new Vector2(0, height - scale), pos + new Vector2(width, height - scale), ImGui.GetColorU32(colors.Current), scale);
        var labelWidth = Math.Min(width, text.Length * 5 * scale);
        var labelPos = pos + new Vector2((width - labelWidth) * 0.5f, (height - 6 * scale) * 0.5f);
        if (!SkinTextRenderer.DrawText(this.plugin.CurrentSkin, text, labelPos, labelWidth + scale, scale, ImGui.GetColorU32(Vector4.One)))
        {
            var fontSize = Math.Min(ImGui.GetFontSize() * scale, height - 2 * scale);
            var extent = ImGui.CalcTextSize(text) * (fontSize / ImGui.GetFontSize());
            ImGui.PushClipRect(pos, pos + new Vector2(width, height), true);
            draw.AddText(ImGui.GetFont(), fontSize, pos + new Vector2((width - extent.X) * 0.5f, (height - extent.Y) * 0.5f), ImGui.GetColorU32(colors.Text), text);
            ImGui.PopClipRect();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        ImGui.EndDisabled();
        return clicked;
    }

    private void DrawLibrary(Vector2 pos, Vector2 size, float line, float scale, bool interactive)
    {
        var colors = this.plugin.CurrentSkin.PlaylistColors;
        var scopeWidth = 72 * scale;
        ImGui.SetCursorScreenPos(pos);
        ImGui.SetNextItemWidth(size.X - scopeWidth - 3 * scale);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, colors.SelectedBackground);
        ImGui.PushStyleColor(ImGuiCol.Text, colors.Text);
        ImGui.PushStyleColor(ImGuiCol.TextSelectedBg, colors.Current with { W = 0.35f });
        if (this.focusPlaylistSearch)
        {
            ImGui.SetKeyboardFocusHere();
            this.focusPlaylistSearch = false;
        }
        ImGui.InputTextWithHint("##library_find", "Find track or group", ref this.playlistSearch, 160);
        var inputHeight = ImGui.GetItemRectSize().Y;
        ImGui.PopStyleColor(3);
        if (this.WorkspaceButton(this.setOnly ? "THIS SET" : "ALL GROUPS", pos + new Vector2(size.X - scopeWidth, 0), scopeWidth, inputHeight, scale))
            this.setOnly = !this.setOnly;
        if (ImGui.IsItemHovered() && this.plugin.Configuration.ShowHoverHints)
            ImGui.SetTooltip("Switch between this playlist and all music groups");

        this.UpdateLibraryResults();
        pos.Y += inputHeight + 2 * scale;
        size.Y -= inputHeight + 2 * scale;
        var body = size - new Vector2(0, line + 2 * scale);
        var scanned = false;
        var openMenu = false;
        this.DrawWorkspaceRows(PlaylistView.Library, pos, body, line, scale, this.results.Count, "No matching tracks", interactive, (i, row, width) =>
        {
            var result = this.results[i];
            var entry = result.Entry;
            if (!scanned && entry.DurationSeconds <= 0 && this.checkedDurations.Add(entry))
            {
                scanned = true;
                this.controller.AudioMetadata.Populate(entry, this.plugin.Configuration.SelectedModDirectory, this.plugin.Penumbra);
            }
            ImGui.PushID(i);
            if (ImGui.InvisibleButton("library_track", new Vector2(width, line)))
                this.selectedResult = result;
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                this.selectedResult = result;
                openMenu = true;
            }
            ImGui.PopID();
            this.HighlightRow(row, width, line, this.selectedResult == result);
            this.DrawRowText(row, width, line, entry.Label, DurationLabel(entry), false, !this.controller.IsEntryAvailable(entry), scale);
            if (ImGui.IsItemHovered() && this.plugin.Configuration.ShowHoverHints)
            {
                var played = this.PlayedLabel(entry);
                ImGui.SetTooltip(played.Length == 0
                    ? $"{entry.Label}\n{entry.OptionGroup}"
                    : $"{entry.Label}\n{entry.OptionGroup}\n{played}");
            }
        });
        var footer = pos + new Vector2(0, size.Y - line);
        var third = size.X / 3;
        var selected = this.selectedResult;
        var canQueue = selected is not null && this.controller.IsEntryAvailable(selected.Entry)
            && !PlaylistFormat.IsEntryIdentity(selected.Entry, this.plugin.Configuration.LastAppliedOptionGroup, this.plugin.Configuration.LastAppliedOptionName);
        var showInSet = selected?.SetIndex >= 0;
        var queueNext = this.WorkspaceButton("QUEUE NEXT", footer, third, line, scale, enabled: canQueue);
        var append = this.WorkspaceButton("ADD TO END", footer + new Vector2(third, 0), third, line, scale, enabled: canQueue);
        var jump = this.WorkspaceButton("SHOW IN SET", footer + new Vector2(2 * third, 0), third, line, scale, enabled: showInSet);
        if (this.BeginRowMenu("library_actions", openMenu, scale))
        {
            ImGui.BeginDisabled(!canQueue);
            queueNext |= ImGui.Selectable("QUEUE NEXT");
            append |= ImGui.Selectable("ADD TO END");
            ImGui.EndDisabled();
            ImGui.BeginDisabled(!showInSet);
            jump |= ImGui.Selectable("SHOW IN SET");
            ImGui.EndDisabled();
            if (ImGui.Selectable("COPY TRACK NAME") && selected is not null)
                ImGui.SetClipboardText(selected.Entry.Label);
            ImGui.EndPopup();
            PopPlaylistMenuStyle();
        }
        if (selected is null)
            return;
        if (queueNext || append)
            this.controller.QueuePlaylistEntries([selected.Entry], queueNext);
        if (jump)
        {
            this.SwitchView(PlaylistView.Set);
            this.collapsedFolders.RemoveWhere(folder => selected.SetIndex >= folder.Start && selected.SetIndex - folder.Start < folder.Count);
            this.folderRows = null;
            this.IsOpen = this.plugin.Configuration.PlaylistWindowVisible = true;
            this.plugin.Configuration.PlaylistWindowShade = false;
            this.SelectSingle(selected.SetIndex);
            this.plugin.Configuration.CurrentIndex = selected.SetIndex;
            this.lastScrolledToIndex = -1;
            this.plugin.Save();
        }
    }

    // Open and draw at the parent window ID, independent of which virtual rows are visible.
    private bool BeginRowMenu(string id, bool open, float scale)
    {
        if (open)
            ImGui.OpenPopup(id);
        if (!ImGui.IsPopupOpen(id))
            return false;

        this.PushPlaylistMenuStyle(scale);
        if (ImGui.BeginPopup(id))
        {
            ImGui.SetWindowFontScale(scale);
            return true;
        }

        PopPlaylistMenuStyle();
        return false;
    }

    private void UpdateLibraryResults()
    {
        var groups = this.controller.Groups;
        if (this.library is null || this.libraryRevision != this.controller.LibraryRevision)
        {
            var options = groups.Values.Where(group => group.IsSingleSelection)
                .SelectMany(group => group.Options.Select(option => (group.Name, option)));
            this.library = new TrackLibrary(this.plugin.Configuration.Playlist, options);
            this.libraryRevision = this.controller.LibraryRevision;
            this.checkedDurations.Clear();
            this.searchQuery = null;
        }
        if (this.playlistSearch == this.searchQuery && this.setOnly == this.searchedSetOnly
            && this.searchedHiddenTags == this.plugin.Configuration.HiddenTrackNameTags)
            return;

        this.results = this.library.Search(this.playlistSearch, this.setOnly);
        this.searchQuery = this.playlistSearch;
        this.searchedSetOnly = this.setOnly;
        this.searchedHiddenTags = this.plugin.Configuration.HiddenTrackNameTags;
        this.selectedResult = this.results.FirstOrDefault();
        this.panelScroll[PlaylistView.Library].Requested = 0;
    }

    private void DrawRequestQueue(Vector2 pos, Vector2 size, float line, float scale, bool interactive)
    {
        var queue = this.controller.UpNext;
        var playing = this.controller.AppliedEntry();
        var paused = this.plugin.Configuration.IsPaused;
        var playingLabel = playing is not null
            ? $"{(paused ? "Paused" : "Now playing")}: {playing.Label}"
            : "Nothing playing";
        this.DrawQueueCue(pos, size.X, line, scale, playingLabel, playing is not null && !paused);
        pos.Y += line + 2 * scale;
        size.Y -= line + 2 * scale;

        var queueVfx = queue.VisualSetFor(this.controller.EmoteSourceModDirectory);
        var vfxLabel = queueVfx?.Name ?? "Track defaults";
        var vfxButtonWidth = Math.Min(64 * scale, size.X * 0.4f);
        if (this.WorkspaceButton("QUEUE VFX", pos, vfxButtonWidth, line, scale, queueVfx is not null))
            this.OpenQueueVfxEditor();
        var vfxStatusPos = pos + new Vector2(vfxButtonWidth + 4 * scale, 0);
        var vfxStatusSize = new Vector2(size.X - vfxButtonWidth - 4 * scale, line);
        ImGui.SetCursorScreenPos(vfxStatusPos);
        ImGui.Dummy(vfxStatusSize);
        this.DrawRowText(vfxStatusPos, vfxStatusSize.X, line, vfxLabel, "", false, false, scale);
        if (ImGui.IsItemHovered() && this.plugin.Configuration.ShowHoverHints)
            ImGui.SetTooltip($"VFX for upcoming requests: {vfxLabel}");
        pos.Y += line + 2 * scale;
        size.Y -= line + 2 * scale;
        if (this.selectedRequest is null || !queue.Pending.Contains(this.selectedRequest))
            this.selectedRequest = queue.Pending.FirstOrDefault();
        PlaylistEntry? target = null;
        PlaylistEntry? playNow = null;
        var openMenu = false;
        var after = false;
        var upNext = queue.Pending.FirstOrDefault(this.controller.IsEntryAvailable);
        var showResume = upNext is not null || queue.ActiveRequest is not null;
        var footerHeight = line + 2 * scale;
        var body = new Vector2(size.X, Math.Max(1f, size.Y - (showResume ? 2 * footerHeight : footerHeight)));
        this.DrawWorkspaceRows(PlaylistView.Queue, pos, body, line, scale, queue.Pending.Count, "Queue requests from Library or Set", interactive, (i, row, width) =>
        {
            var entry = queue.Pending[i];
            // Use track identity for drag ownership while playback consumes earlier requests.
            ImGui.PushID(PlaylistFormat.EntryKey(entry.OptionGroup, entry.OptionName));
            if (ImGui.InvisibleButton("request", new Vector2(width, line)))
                this.selectedRequest = entry;
            if (interactive && ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                playNow = entry;
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                this.menuRequest = this.selectedRequest = entry;
                openMenu = true;
            }
            this.HighlightRow(row, width, line, this.selectedRequest == entry);
            var label = entry == upNext ? $"Up next: {entry.Label}" : $"{i + 1}. {entry.Label}";
            this.DrawRowText(row, width, line, label, DurationLabel(entry), false, !this.controller.IsEntryAvailable(entry), scale);
            if (ImGui.BeginDragDropSource())
            {
                this.draggedRequest = entry;
                ImGui.SetDragDropPayload("XIVAMP_REQUEST", new byte[] { 1 });
                ImGui.TextUnformatted(entry.Label);
                ImGui.EndDragDropSource();
            }
            if (ImGui.BeginDragDropTarget())
            {
                after = ImGui.GetIO().MousePos.Y >= row.Y + line / 2;
                var y = after ? row.Y + line : row.Y;
                ImGui.GetWindowDrawList().AddLine(new Vector2(row.X, y), new Vector2(row.X + width, y),
                    ImGui.GetColorU32(this.plugin.CurrentSkin.PlaylistColors.Current), 2 * scale);
                unsafe
                {
                    if (ImGui.AcceptDragDropPayload("XIVAMP_REQUEST").Handle != null)
                        target = entry;
                }
                ImGui.EndDragDropTarget();
            }
            ImGui.PopID();
        });
        if (target is not null && this.draggedRequest is not null)
            queue.Move(this.draggedRequest, target, after);
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            this.draggedRequest = null;
        var footer = pos + new Vector2(0, size.Y - line);
        if (showResume)
        {
            var (resumeTrack, shuffle) = this.controller.PreviewQueueResume(playing);
            var resumeLabel = resumeTrack is not null ? $"Then resume: {resumeTrack.Label}"
                : shuffle ? "Then resume: Shuffle"
                : this.plugin.Configuration.Playlist.Count == 0 ? "After queue: End of queue" : "After queue: End of set";
            this.DrawQueueCue(footer - new Vector2(0, footerHeight), size.X, line, scale, resumeLabel, false);
        }
        var half = size.X / 2;
        if (this.WorkspaceButton("MOVE TO TOP", footer, half, line, scale, enabled: this.selectedRequest is not null && this.selectedRequest != queue.Pending.FirstOrDefault()))
            queue.Enqueue([this.selectedRequest!], true);
        if (this.WorkspaceButton("REMOVE REQUEST", footer + new Vector2(half, 0), half, line, scale, enabled: this.selectedRequest is not null))
            queue.Remove(this.selectedRequest!);
        if (this.BeginRowMenu("request_actions", openMenu, scale))
        {
            var request = this.menuRequest;
            var pending = request is not null && queue.Pending.Contains(request);
            ImGui.BeginDisabled(!pending || !this.controller.IsEntryAvailable(request!));
            if (ImGui.Selectable("PLAY NOW"))
                playNow = request;
            ImGui.EndDisabled();
            ImGui.BeginDisabled(!pending || request == queue.Pending.FirstOrDefault());
            if (ImGui.Selectable("MOVE TO TOP"))
                queue.Enqueue([request!], true);
            ImGui.EndDisabled();
            ImGui.BeginDisabled(!pending);
            if (ImGui.Selectable("REMOVE FROM QUEUE"))
                queue.Remove(request!);
            ImGui.EndDisabled();
            ImGui.EndPopup();
            PopPlaylistMenuStyle();
        }
        if (playNow is not null)
            this.controller.PlayQueuedTrackNow(playNow);
        this.DrawQueueVfxEditor();
    }

    private void DrawQueueCue(Vector2 pos, float width, float line, float scale, string label, bool active)
    {
        var colors = this.plugin.CurrentSkin.PlaylistColors;
        var background = Vector4.Lerp(colors.Background, colors.Text, 0.13f);
        ImGui.GetWindowDrawList().AddRectFilled(pos, pos + new Vector2(width, line), ImGui.GetColorU32(background));
        ImGui.SetCursorScreenPos(pos);
        ImGui.Dummy(new Vector2(width, line));
        this.DrawRowText(pos, width, line, label, "", active, false, scale);
        if (ImGui.IsItemHovered() && this.plugin.Configuration.ShowHoverHints)
            ImGui.SetTooltip(label);
    }

    private void DrawHistory(Vector2 pos, Vector2 size, float line, float scale, bool interactive)
    {
        var history = this.controller.History;
        var openMenu = false;
        var body = size - new Vector2(0, line + 2 * scale);
        this.DrawWorkspaceRows(PlaylistView.History, pos, body, line, scale, history.Entries.Count, "Played tracks appear here", interactive, (i, row, width) =>
        {
            var track = history.Entries[history.Entries.Count - i - 1];
            ImGui.PushID(history.Entries.Count - i - 1);
            ImGui.InvisibleButton("history_track", new Vector2(width, line));
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                this.menuPlay = track;
                openMenu = true;
            }
            ImGui.PopID();
            this.DrawRowText(row, width, line, track.Title, $"{track.StartedUtc:HH:mm} ST", false, false, scale);
            if (ImGui.IsItemHovered() && this.plugin.Configuration.ShowHoverHints)
                ImGui.SetTooltip($"{track.Title}\n{track.Group} · {track.StartedUtc:yyyy-MM-dd HH:mm:ss} ST");
        });
        if (this.BeginRowMenu("history_actions", openMenu, scale))
        {
            if (ImGui.Selectable("COPY TRACK NAME") && this.menuPlay is not null)
                ImGui.SetClipboardText(this.menuPlay.Title);
            if (ImGui.Selectable("COPY SETLIST"))
                ImGui.SetClipboardText(history.Setlist());
            ImGui.EndPopup();
            PopPlaylistMenuStyle();
        }
        var footer = pos + new Vector2(0, size.Y - line);
        var half = size.X / 2;
        if (this.confirmNewSession)
        {
            if (this.WorkspaceButton("CLEAR HISTORY", footer, half, line, scale))
            {
                history.Clear();
                this.plugin.Save();
                this.confirmNewSession = false;
            }
            if (this.WorkspaceButton("CANCEL", footer + new Vector2(half, 0), half, line, scale))
                this.confirmNewSession = false;
        }
        else
        {
            if (this.WorkspaceButton("COPY SETLIST", footer, half, line, scale, enabled: history.Entries.Count > 0))
            {
                ImGui.SetClipboardText(history.Setlist());
                this.controller.SetLocalStatus($"Copied {history.Entries.Count} played tracks.");
            }
            if (this.WorkspaceButton("NEW SESSION", footer + new Vector2(half, 0), half, line, scale, enabled: history.Entries.Count > 0))
                this.confirmNewSession = true;
        }
    }

    private void DrawWorkspaceRows(PlaylistView panelView, Vector2 pos, Vector2 size, float rowHeight, float scale,
        int count, string empty, bool interactive, Action<int, Vector2, float> drawRow)
    {
        var scroll = this.panelScroll[panelView];
        var contentHeight = count * rowHeight;
        var maxScroll = Math.Max(0, contentHeight - size.Y);
        ImGui.SetCursorScreenPos(pos);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, this.plugin.CurrentSkin.PlaylistColors.Background);
        // Declare the full scroll range even though only visible rows are submitted.
        // NoScrollbar hides the standard bar while native wheel input stays enabled.
        ImGui.SetNextWindowContentSize(new Vector2(0, contentHeight));
        ImGui.BeginChild(panelView.ToString(), size, false, ImGuiWindowFlags.NoScrollbar);
        ImGui.SetWindowFontScale(scale / SkinnedPanel.Scale);
        scroll.Offset = Math.Clamp(ImGui.GetScrollY(), 0, maxScroll);
        if (scroll.Requested is { } requested)
        {
            scroll.Offset = Math.Clamp(requested, 0, maxScroll);
            ImGui.SetScrollY(scroll.Offset);
            scroll.Requested = null;
        }
        var first = (int)(scroll.Offset / rowHeight);
        var end = Math.Min(count, (int)Math.Ceiling((scroll.Offset + size.Y) / rowHeight));
        for (var i = first; i < end; i++)
        {
            ImGui.SetCursorScreenPos(pos + new Vector2(0, i * rowHeight - scroll.Offset));
            drawRow(i, ImGui.GetCursorScreenPos(), size.X);
        }
        if (count == 0)
            this.DrawRowText(pos, size.X, rowHeight, empty, "", false, false, scale);
        ImGui.EndChild();
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(2);
        // The skin's scrollbar and drag-edge scrolling feed the same child scroll position.
        var displayed = scroll.Offset;
        interactive &= ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows) || scroll.Dragging;
        if (panelView == PlaylistView.Queue && interactive && this.draggedRequest is not null && ImGui.IsMouseDragging(ImGuiMouseButton.Left)
            && ImGui.IsMouseHoveringRect(pos, pos + size))
        {
            var mouseY = ImGui.GetIO().MousePos.Y;
            var speed = rowHeight * 8 * ImGui.GetIO().DeltaTime;
            if (mouseY < pos.Y + rowHeight / 2)
                scroll.Offset -= speed;
            else if (mouseY > pos.Y + size.Y - rowHeight / 2)
                scroll.Offset += speed;
        }
        this.DrawScrollbar(pos, size, scale, count, interactive, scroll, rowHeight);
        scroll.Offset = Math.Clamp(scroll.Offset, 0, maxScroll);
        if (displayed != scroll.Offset)
            scroll.Requested = scroll.Offset;
    }

    private void HighlightRow(Vector2 pos, float width, float height, bool selected)
    {
        if (selected || ImGui.IsItemHovered())
            ImGui.GetWindowDrawList().AddRectFilled(pos, pos + new Vector2(width, height), ImGui.GetColorU32(this.plugin.CurrentSkin.PlaylistColors.SelectedBackground));
    }

    private string PlayedLabel(PlaylistEntry entry)
    {
        var last = this.controller.History.LastPlayed(this.plugin.Configuration.SelectedModDirectory, entry);
        if (last is null)
            return string.Empty;
        var age = DateTime.UtcNow - last.Value;
        if (age.TotalMinutes < 1)
            return "Just played";
        return age.TotalHours < 1 ? $"Played {(int)age.TotalMinutes}m ago" : $"Played {(int)age.TotalHours}h ago";
    }

    private string PlayedAndDuration(PlaylistEntry entry)
    {
        var played = this.PlayedLabel(entry);
        return played.Length == 0 ? DurationLabel(entry) : $"{played}  {DurationLabel(entry)}";
    }
}
