using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using xivAMP.Services;
using xivAMP.Skin;

namespace xivAMP.Windows;

internal sealed partial class SetEditorWindow : Window
{
    private static readonly Vector2 Minimum = new(610, 350);
    private const int UndoLimit = 50;
    private readonly Plugin plugin;
    private Vector2 editorSize = new(760, 450);
    private PlaylistPreset draft = new();
    private PlaylistPreset? savedVersion;
    private bool initialized;
    private bool dirty;
    private readonly List<SetDraftSnapshot> undoHistory = [];
    private SetDraftSnapshot? cleanDraft;
    private bool editingName;
    private string name = "";
    private string filter = "";
    private TrackLibrary? library;
    private IReadOnlyDictionary<string, PenumbraOptionGroup>? libraryGroups;
    private IReadOnlyList<LibraryTrack> matches = [];
    private readonly HashSet<PlaylistEntry> picked = [];
    private int anchor = -1;
    private PlaylistEntry? selected;
    private IReadOnlyList<PlaylistEntry> dragging = [];
    private readonly HashSet<PlaylistEntry> setSelection = [];
    private readonly HashSet<SetFolder> collapsed = new(ReferenceEqualityComparer.Instance);
    private IReadOnlyList<PlaylistEntry> moving = [];
    private SetFolder? movingFolder;
    private Action<string>? applyName;
    private bool focusName;
    private string folderName = "";
    private SetLayout? layout;
    private List<SetRow>? visible;
    private SetLayout Layout => this.layout ??= new SetLayout(this.draft.Entries, this.draft.Folders);
    private string status = "";
    private string question = "";
    private Action? confirmation;
    private Action? editAfterRows;
    private bool resetLibraryScroll;
    private bool resetSetScroll;
    private bool focusWindow;

    public SetEditorWindow(Plugin plugin)
        : base("xivAMP Set Editor###xivAMPSetEditor", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize |
            ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoBackground |
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
        => this.plugin = plugin;

    public void OpenEditor()
    {
        if (!this.initialized || (!this.dirty && !this.SameSource))
            this.FromPlayer();
        this.IsOpen = true;
        this.focusWindow = true;
    }

    private bool SameSource => StorageScope.SameMod(this.draft.SelectedModDirectory, this.plugin.Configuration.SelectedModDirectory);

    private void FromPlayer()
    {
        var copy = this.plugin.Controller.CopyPlayerSet(this.plugin.Configuration.ActivePlaylistPresetName);
        var baseline = this.plugin.PlaylistPresets.Find(copy.Name, copy.SelectedModDirectory);
        this.Edit(copy, baseline);
        if (baseline is not null)
        {
            var current = copy.CurrentIndex;
            copy.CurrentIndex = baseline.CurrentIndex;
            this.dirty = !PlaylistPresetStorage.SamePreset(copy, baseline);
            copy.CurrentIndex = current;
            if (this.dirty)
                this.cleanDraft = null;
        }
    }

    private void Edit(PlaylistPreset preset, PlaylistPreset? baseline)
    {
        this.draft = preset;
        this.savedVersion = baseline;
        this.name = preset.Name;
        this.undoHistory.Clear();
        this.cleanDraft = new SetDraftSnapshot(preset, this.name);
        this.editingName = false;
        this.dirty = false;
        this.initialized = true;
        this.status = "";
        this.selected = null;
        this.dragging = [];
        this.moving = [];
        this.movingFolder = null;
        this.collapsed.Clear();
        this.setSelection.Clear();
        this.applyName = null;
        this.layout = null;
        this.visible = null;
        this.resetSetScroll = true;
        this.library = null;
        this.RefreshLibrary();
    }

    private void RefreshLibrary()
    {
        if (this.SameSource)
            this.libraryGroups = this.plugin.Controller.Groups;
        else
            this.libraryGroups = this.plugin.Penumbra.GetAvailableSettings(this.draft.SelectedModDirectory).Value;
        var options = this.libraryGroups?.Values.Where(group => group.IsSingleSelection)
            .SelectMany(group => group.Options.Select(option => (group.Name, option))) ?? [];
        this.library = new TrackLibrary(this.draft.Entries, options);
        this.Search();
    }

    private void Search()
    {
        this.matches = this.library!.Search(this.filter, false);
        this.picked.Clear();
        this.anchor = -1;
        this.resetLibraryScroll = true;
    }

    public override void PreDraw()
    {
        SkinnedPanel.PushWindowStyle(this.plugin.CurrentSkin, SkinHelper.OtherWindowScale(this.plugin.Configuration));
        this.Size = this.editorSize * SkinHelper.OtherWindowScale(this.plugin.Configuration);
        this.SizeCondition = ImGuiCond.Always;
        var screenSize = this.editorSize * SkinHelper.OtherWindowScreenScale(this.plugin.Configuration);
        if (SkinnedPanel.TryGetWindowDragPosition("set_editor", screenSize, out var pos))
        {
            this.Position = pos;
            this.PositionCondition = ImGuiCond.Always;
        }
        else
            this.Position = null;

        if (this.focusWindow)
        {
            ImGui.SetNextWindowFocus();
            this.focusWindow = false;
        }
    }

    public override void PostDraw() => SkinnedPanel.PopWindowStyle();

    public override void Draw()
    {
        var skin = this.plugin.CurrentSkin;
        SkinnedPanel.BeginWindowBody(skin, "set_editor", Minimum, true, size => this.editorSize = size,
            SkinHelper.OtherWindowScreenScale(this.plugin.Configuration));
        SkinnedPanel.Title(skin, "SET EDITOR");
        if (SkinnedPanel.WindowCloseClicked(skin))
            this.IsOpen = false; // Keep the draft when the window is reopened.
        var scale = SkinnedPanel.Scale;
        var pos = SkinnedPanel.ContentCursorScreenPosition(skin) + new Vector2(0, 17 * scale);
        var width = SkinnedPanel.ContentWidth(skin);
        var bottom = SkinnedPanel.ContentBottomY(skin);
        ImGui.SetCursorScreenPos(pos);
        ImGui.BeginDisabled(this.confirmation is not null || this.applyName is not null);
        this.DrawToolbar();
        var columnWidth = (width - 12 * scale) / 2;
        var paneTop = ImGui.GetCursorScreenPos().Y + 4 * scale;
        var listTop = paneTop + ImGui.GetTextLineHeightWithSpacing() + ImGui.GetFrameHeightWithSpacing() + 2 * scale;
        var listHeight = Math.Max(55 * scale, bottom - listTop - 78 * scale);
        this.DrawLibraryPane(new Vector2(pos.X, paneTop), columnWidth, listTop, listHeight);
        this.DrawSetPane(new Vector2(pos.X + columnWidth + 12 * scale, paneTop), columnWidth, listTop, listHeight);
        this.editAfterRows?.Invoke();
        this.editAfterRows = null;
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            this.dragging = [];
            this.moving = [];
            this.movingFolder = null;
        }
        ImGui.SetCursorScreenPos(new Vector2(pos.X, bottom - 46 * scale));
        if (this.Button("SAVE SET", 85, !string.IsNullOrWhiteSpace(this.name) && !string.IsNullOrWhiteSpace(this.draft.SelectedModDirectory)))
            this.RequestSave();
        ImGui.SameLine();
        var canLoad = this.SameSource
            && (this.savedVersion is not null || !string.IsNullOrWhiteSpace(this.draft.SelectedModDirectory));
        if (this.Button("LOAD IN PLAYER", 125, canLoad))
            this.RequestLoad();
        ImGui.SameLine();
        var canUndo = this.undoHistory.Count > 0 && this.confirmation is null && this.applyName is null;
        var undo = this.Button("UNDO", 72, canUndo);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Undo the last draft edit (Ctrl+Z).");
        var io = ImGui.GetIO();
        if (canUndo && (undo || (ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows)
            && !ImGui.IsAnyItemActive() && !io.WantTextInput && io.KeyCtrl && !io.KeyAlt && !io.KeyShift
            && ImGui.IsKeyPressed(ImGuiKey.Z, false))))
            this.Undo();
        ImGui.EndDisabled();

        ImGui.SetCursorScreenPos(new Vector2(pos.X, bottom - 22 * scale));
        if (this.confirmation is { } confirm)
        {
            if (this.Button("CONFIRM", 72))
            {
                this.confirmation = null;
                confirm();
            }
            ImGui.SameLine();
            if (this.Button("CANCEL", 62))
                this.confirmation = null;
            ImGui.SameLine();
            ImGui.TextUnformatted(this.question);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(this.question);
        }
        else if (this.applyName is { } apply)
        {
            if (this.focusName) ImGui.SetKeyboardFocusHere();
            this.focusName = false;
            ImGui.SetNextItemWidth(Math.Min(240 * scale, width / 2));
            var enter = ImGui.InputTextWithHint("##folder_name", "Folder name", ref this.folderName, 64, ImGuiInputTextFlags.EnterReturnsTrue);
            ImGui.SameLine();
            var valid = !string.IsNullOrWhiteSpace(this.folderName);
            if ((this.Button("OK", 44, valid) || enter) && valid)
            {
                this.applyName = null;
                apply(this.folderName.Trim());
            }
            ImGui.SameLine();
            if (this.Button("CANCEL", 62) || ImGui.IsKeyPressed(ImGuiKey.Escape))
                this.applyName = null;
        }
        else
            ImGui.TextUnformatted(this.status.Length > 0 ? this.status : this.dirty ? "Unsaved draft" : this.draft.SelectedModDirectory);
        SkinnedPanel.EndWindowBody(skin);
    }

    private void DrawToolbar()
    {
        if (this.Button("NEW SET", 75))
            this.ReplaceDraft(() =>
            {
                var preset = this.plugin.Controller.CopyPlayerSet("");
                preset.Entries.Clear();
                preset.Folders.Clear();
                preset.CurrentIndex = -1;
                this.Edit(preset, null);
            });
        ImGui.SameLine();
        if (this.Button("FROM PLAYER", 102))
            this.ReplaceDraft(this.FromPlayer);
        ImGui.SameLine();
        var browse = this.Button("BROWSE SETS", 111);
        if ((browse || this.browseOnOpen) && this.confirmation is null && this.applyName is null)
            this.OpenSetBrowser();
        this.DrawSetBrowser();
    }

    private void DrawLibraryPane(Vector2 pos, float width, float top, float height)
    {
        if (this.SameSource && !ReferenceEquals(this.libraryGroups, this.plugin.Controller.Groups))
            this.RefreshLibrary();

        ImGui.SetCursorScreenPos(pos);
        ImGui.TextUnformatted("MUSIC LIBRARY");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(this.draft.SelectedModDirectory);
        ImGui.SetCursorScreenPos(pos + new Vector2(0, ImGui.GetTextLineHeightWithSpacing()));
        ImGui.SetNextItemWidth(width);
        if (ImGui.InputTextWithHint("##set_library_search", "Find a track or group", ref this.filter, 160))
            this.Search();
        this.Rows("editor_library", new Vector2(pos.X, top), width, height, this.matches.Count,
            ref this.resetLibraryScroll, (i, rowWidth) =>
        {
            var entry = this.matches[i].Entry;
            var clicked = this.Row("track", entry.Label, entry.OptionGroup, rowWidth, this.picked.Contains(entry));
            if (clicked || ImGui.IsItemClicked(ImGuiMouseButton.Right))
                this.Pick(i, clicked);
            if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                this.Add([entry]);
            if (ImGui.BeginDragDropSource())
            {
                this.dragging = this.picked.Contains(entry) ? this.Picks() : [entry];
                ImGui.SetDragDropPayload("XIVAMP_SET_ADD", new byte[] { 1 });
                ImGui.TextUnformatted(this.dragging.Count == 1 ? entry.Label : $"{this.dragging.Count} tracks");
                ImGui.EndDragDropSource();
            }
            if (ImGui.BeginPopupContextItem("library_menu"))
            {
                if (ImGui.Selectable("ADD TO SET"))
                    this.Add(this.Picks());
                ImGui.EndPopup();
            }
        });
        ImGui.SetCursorScreenPos(new Vector2(pos.X, top + height + 4 * SkinnedPanel.Scale));
        if (this.Button("ADD SELECTED >", 134, this.picked.Count > 0))
            this.Add(this.Picks());
    }

    private void DrawSetPane(Vector2 pos, float width, float top, float height)
    {
        ImGui.SetCursorScreenPos(pos);
        ImGui.TextUnformatted($"SET ORDER  |  {this.draft.Entries.Count} tracks{(this.dirty ? "  *" : "")}");
        ImGui.SetCursorScreenPos(pos + new Vector2(0, ImGui.GetTextLineHeightWithSpacing()));
        ImGui.SetNextItemWidth(width);
        var previousName = this.name;
        if (ImGui.InputTextWithHint("##set_name", "Set name", ref this.name, 64))
        {
            if (!this.editingName)
                this.RememberEdit(new SetDraftSnapshot(this.draft, previousName));
            this.editingName = true;
            this.Changed();
        }
        if (!ImGui.IsItemActive())
            this.editingName = false;
        var rows = this.visible ??= this.Layout.Visible(this.collapsed);
        this.Rows("editor_order", new Vector2(pos.X, top), width, height, rows.Count,
            ref this.resetSetScroll, (i, rowWidth) =>
        {
            var row = rows[i];
            if (row.Header)
            {
                this.DrawFolder(row, rowWidth);
                return;
            }
            var entry = row.Track!;
            var duration = entry.DurationSeconds > 0 ? PlaylistFormat.FormatDuration(entry.DurationSeconds) : entry.Duration;
            var clicked = this.Row("entry", $"{(row.Folder is null ? "" : "    ")}{row.TrackIndex + 1}. {entry.Label}", duration, rowWidth, this.setSelection.Contains(entry));
            if (clicked || ImGui.IsItemClicked(ImGuiMouseButton.Right))
                this.SelectSetRow(rows, i, clicked);
            if (ImGui.BeginDragDropSource())
            {
                this.moving = this.setSelection.Contains(entry) ? this.SetPicks() : [entry];
                ImGui.SetDragDropPayload("XIVAMP_SET_MOVE", new byte[] { 1 });
                ImGui.TextUnformatted(this.moving.Count == 1 ? entry.Label : $"{this.moving.Count} tracks");
                ImGui.EndDragDropSource();
            }
            this.DropTarget(row);
            if (ImGui.BeginPopupContextItem("order_menu"))
            {
                ImGui.SetWindowFontScale(SkinnedPanel.Scale);
                if (this.draft.Folders.Count > 0 && ImGui.BeginMenu("Move to section"))
                {
                    ImGui.SetWindowFontScale(SkinnedPanel.Scale);
                    foreach (var dest in this.draft.Folders)
                    {
                        ImGui.PushID(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(dest));
                        if (ImGui.MenuItem(dest.Name))
                            this.editAfterRows = () => this.EditLayout(model => model.Place(this.SetPicks(), dest));
                        ImGui.PopID();
                    }
                    ImGui.EndMenu();
                }
                if (row.Folder is not null && ImGui.MenuItem("Move to end as loose tracks"))
                    this.editAfterRows = () => this.EditLayout(model => model.Place(this.SetPicks(), null));
                if (ImGui.MenuItem("Remove from set"))
                    this.editAfterRows = this.RemoveSelected;
                ImGui.EndPopup();
            }
        }, appendTarget: true);
        ImGui.SetCursorScreenPos(new Vector2(pos.X, top + height + 4 * SkinnedPanel.Scale));
        var index = this.selected is null ? -1 : rows.FindIndex(r => r.Track == this.selected);
        if (this.Button("UP", 32, this.setSelection.Count == 1 && index > 0))
            this.Nudge(rows[index - 1], false);
        ImGui.SameLine();
        if (this.Button("DOWN", 50, this.setSelection.Count == 1 && index >= 0 && index < rows.Count - 1))
            this.Nudge(rows[index + 1], true);
        ImGui.SameLine();
        if (this.Button("REMOVE", 62, this.setSelection.Count > 0))
            this.RemoveSelected();
    }

    private void DrawFolder(SetRow row, float width)
    {
        var folder = row.Folder!;
        if (this.Row("folder", $"{(this.collapsed.Contains(folder) ? "[+]" : "[-]")} {folder.Name}",
            this.Layout.Summary(folder), width, false, 0.6f))
        {
            if (!this.collapsed.Remove(folder))
                this.collapsed.Add(folder);
            this.visible = null;
        }
        if (ImGui.BeginDragDropSource())
        {
            this.movingFolder = folder;
            ImGui.SetDragDropPayload("XIVAMP_SET_FOLDER", new byte[] { 1 });
            ImGui.TextUnformatted(folder.Name);
            ImGui.EndDragDropSource();
        }
        this.DropTarget(row);
        if (ImGui.BeginPopupContextItem("folder_menu"))
        {
            ImGui.SetWindowFontScale(SkinnedPanel.Scale);
            if (ImGui.MenuItem("Rename..."))
                this.NameFolder(folder.Name, name => this.EditLayout(_ => folder.Name = name));
            if (ImGui.MenuItem("Queue only", "", folder.QueueOnly))
                this.EditLayout(_ => folder.QueueOnly = !folder.QueueOnly);
            if (ImGui.MenuItem("Remove folder and keep tracks"))
                this.editAfterRows = () =>
                {
                    this.collapsed.Remove(folder);
                    this.EditLayout(model => model.Ungroup(folder));
                };
            ImGui.EndPopup();
        }
    }

    private void NameFolder(string initial, Action<string> apply)
    {
        this.folderName = initial;
        this.applyName = apply;
        this.focusName = true;
    }

    private List<PlaylistEntry> SetPicks() => this.draft.Entries.Where(this.setSelection.Contains).ToList();

    private void SelectSetRow(List<SetRow> rows, int index, bool leftClick)
    {
        var entry = rows[index].Track!;
        if (!leftClick && this.setSelection.Contains(entry))
            return;
        var io = ImGui.GetIO();
        if (!io.KeyCtrl)
            this.setSelection.Clear();
        var anchorIndex = leftClick && io.KeyShift && this.selected is not null ? rows.FindIndex(row => row.Track == this.selected) : -1;
        if (anchorIndex >= 0)
        {
            for (var i = Math.Min(anchorIndex, index); i <= Math.Max(anchorIndex, index); i++)
                if (rows[i].Track is { } track)
                    this.setSelection.Add(track);
        }
        else
        {
            if (!leftClick || !io.KeyCtrl || !this.setSelection.Remove(entry))
                this.setSelection.Add(entry);
            this.selected = entry;
        }
    }

    private void Nudge(SetRow target, bool after)
    {
        var tracks = this.SetPicks();
        this.EditLayout(model =>
        {
            if (target.Header && !after)
                model.PlaceBeforeFolder(tracks, target.Folder!);
            else
                model.Place(tracks, target.Folder, target.Track, after);
        });
    }

    private void Rows(string id, Vector2 pos, float width, float height, int count, ref bool reset,
        Action<int, float> draw, bool appendTarget = false)
    {
        var colors = this.plugin.CurrentSkin.PlaylistColors;
        var pitch = ImGui.GetTextLineHeight() + 5 * SkinnedPanel.Scale;
        ImGui.SetCursorScreenPos(pos);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, colors.Background);
        ImGui.PushStyleColor(ImGuiCol.Text, colors.Text);
        ImGui.PushStyleColor(ImGuiCol.Header, colors.SelectedBackground);
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, colors.SelectedBackground);
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, colors.SelectedBackground);
        ImGui.PushStyleColor(ImGuiCol.PopupBg, colors.Background);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        ImGui.SetNextWindowContentSize(new Vector2(0, (count + (appendTarget ? 1 : 0)) * pitch));
        ImGui.BeginChild(id, new Vector2(width, height), false);
        if (reset)
        {
            ImGui.SetScrollY(0);
            reset = false;
        }
        var scroll = ImGui.GetScrollY();
        var first = Math.Min(count, (int)(scroll / pitch));
        var last = Math.Min(count, (int)Math.Ceiling((scroll + height) / pitch));
        var rowWidth = ImGui.GetContentRegionAvail().X;
        for (var i = first; i < last; i++)
        {
            ImGui.SetCursorPosY(i * pitch);
            ImGui.PushID(i);
            draw(i, rowWidth);
            ImGui.PopID();
        }
        if (appendTarget && count * pitch < scroll + height)
        {
            ImGui.SetCursorPosY(count * pitch);
            var row = ImGui.GetCursorScreenPos();
            ImGui.InvisibleButton("##drop_end", new Vector2(rowWidth, Math.Max(pitch, height - count * pitch)));
            if (count == 0)
                ImGui.GetWindowDrawList().AddText(row + new Vector2(5, 4) * SkinnedPanel.Scale, ImGui.GetColorU32(colors.Text), "Drop tracks here");
            this.DropTarget(null);
        }
        else if (count == 0)
            ImGui.TextDisabled("No tracks found");
        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(6);
    }

    private bool Row(string id, string label, string detail, float width, bool selectedRow, float detailFraction = 0.35f)
    {
        var row = ImGui.GetCursorScreenPos();
        var height = ImGui.GetTextLineHeight() + 5 * SkinnedPanel.Scale;
        var clicked = ImGui.Selectable($"##{id}", selectedRow, ImGuiSelectableFlags.None, new Vector2(width, height));
        var draw = ImGui.GetWindowDrawList();
        var color = ImGui.GetColorU32(this.plugin.CurrentSkin.PlaylistColors.Text);
        var padding = 4 * SkinnedPanel.Scale;
        var right = row.X + width - padding;
        var detailWidth = Math.Min(width * detailFraction, ImGui.CalcTextSize(detail).X);
        ImGui.PushClipRect(row, new Vector2(right - detailWidth - padding, row.Y + height), true);
        draw.AddText(row + new Vector2(3, 2) * SkinnedPanel.Scale, color, label);
        ImGui.PopClipRect();
        ImGui.PushClipRect(new Vector2(right - detailWidth, row.Y), row + new Vector2(width, height), true);
        draw.AddText(new Vector2(right - detailWidth, row.Y + 2 * SkinnedPanel.Scale), color, detail);
        ImGui.PopClipRect();
        if (ImGui.IsItemHovered() && this.plugin.Configuration.ShowHoverHints)
            ImGui.SetTooltip($"{label}\n{detail}");
        return clicked;
    }

    private unsafe void DropTarget(SetRow? target)
    {
        if (!ImGui.BeginDragDropTarget())
            return;
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var below = target.HasValue && ImGui.GetIO().MousePos.Y >= (min.Y + max.Y) / 2;
        var y = below ? max.Y : min.Y;
        ImGui.GetWindowDrawList().AddLine(new Vector2(min.X, y), new Vector2(max.X, y),
            ImGui.GetColorU32(this.plugin.CurrentSkin.PlaylistColors.Current), 2 * SkinnedPanel.Scale);
        if (ImGui.AcceptDragDropPayload("XIVAMP_SET_ADD").Handle != null)
            this.editAfterRows = () => this.Add(this.dragging, target, below);
        if (ImGui.AcceptDragDropPayload("XIVAMP_SET_MOVE").Handle != null)
            this.editAfterRows = () => this.EditLayout(model => model.Place(this.moving, target?.Folder, target?.Track, below));
        if (ImGui.AcceptDragDropPayload("XIVAMP_SET_FOLDER").Handle != null && this.movingFolder is { } folder)
            this.editAfterRows = () => this.EditLayout(model => model.MoveFolder(folder, target, below));
        ImGui.EndDragDropTarget();
    }

    private void Pick(int index, bool leftClick)
    {
        var entry = this.matches[index].Entry;
        if (!leftClick && this.picked.Contains(entry))
            return;
        var io = ImGui.GetIO();
        if (!io.KeyCtrl)
            this.picked.Clear();
        if (leftClick && io.KeyShift && this.anchor >= 0)
        {
            for (var i = Math.Min(index, this.anchor); i <= Math.Max(index, this.anchor); i++)
                this.picked.Add(this.matches[i].Entry);
        }
        else
        {
            if (!leftClick || !io.KeyCtrl || !this.picked.Remove(entry))
                this.picked.Add(entry);
            this.anchor = index;
        }
    }

    private List<PlaylistEntry> Picks() => this.matches.Where(track => this.picked.Contains(track.Entry)).Select(track => track.Entry).ToList();

    private void Add(IEnumerable<PlaylistEntry> tracks, SetRow? target = null, bool after = false)
    {
        var entries = this.draft.Entries;
        var known = entries.Select(entry => PlaylistFormat.EntryKey(entry.OptionGroup, entry.OptionName)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = tracks.Where(entry => known.Add(PlaylistFormat.EntryKey(entry.OptionGroup, entry.OptionName)))
            .Select(XivAmpController.CloneEntry).ToList();
        if (added.Count == 0)
        {
            this.status = "Already in this set.";
            return;
        }
        this.EditLayout(model => model.Place(added, target?.Folder, target?.Track, after));
        this.setSelection.Clear();
        this.setSelection.UnionWith(added);
        this.selected = added[^1];
    }

    private void RemoveSelected()
    {
        this.EditLayout(model => model.Remove(this.setSelection.Contains));
        this.selected = null;
        this.setSelection.Clear();
    }

    private void EditLayout(Action<SetLayout> change)
    {
        var before = new SetDraftSnapshot(this.draft, this.name);
        var entries = this.draft.Entries;
        var current = entries.ElementAtOrDefault(this.draft.CurrentIndex);
        change(this.Layout);
        var index = current is null ? -1 : entries.IndexOf(current);
        this.draft.CurrentIndex = index >= 0 ? index : entries.Count == 0 ? -1 : Math.Clamp(this.draft.CurrentIndex, 0, entries.Count - 1);
        if (!before.Matches(this.draft, this.name))
        {
            this.RememberEdit(before);
            this.Changed();
        }
    }

    private void RememberEdit(SetDraftSnapshot before)
    {
        if (this.undoHistory.Count == UndoLimit)
            this.undoHistory.RemoveAt(0);
        this.undoHistory.Add(before);
    }

    private void Undo()
    {
        while (this.undoHistory.Count > 0)
        {
            var before = this.undoHistory[^1];
            this.undoHistory.RemoveAt(this.undoHistory.Count - 1);
            if (before.Matches(this.draft, this.name))
                continue;

            before.Restore(this.draft);
            this.name = before.Name;
            this.editingName = false;
            this.layout = null;
            this.collapsed.Clear();
            this.setSelection.IntersectWith(this.draft.Entries);
            if (this.selected is not null && !this.setSelection.Contains(this.selected))
                this.selected = null;
            this.moving = [];
            this.movingFolder = null;
            this.Changed();
            this.status = "Undid the last draft edit.";
            return;
        }
    }

    private void Changed()
    {
        this.dirty = this.cleanDraft?.Matches(this.draft, this.name) != true;
        this.visible = null;
        this.status = "";
    }

    private void ReplaceDraft(Action replace)
    {
        if (this.dirty)
            this.Ask("Discard draft changes?", replace);
        else
            replace();
    }

    private void Ask(string message, Action action)
    {
        this.question = message;
        this.confirmation = action;
    }

    private void RequestLoad()
    {
        var name = this.name.Trim();
        var label = name.Length == 0 ? "this draft" : $"'{name}'";
        this.Ask($"Load {label}? This replaces the player's set and clears its queue.", () =>
        {
            if (!this.SameSource)
            {
                this.status = "Select the draft's Penumbra mod before loading.";
                return;
            }

            var controller = this.plugin.Controller;
            if (!this.dirty && this.savedVersion is not null)
                controller.LoadPlaylistPreset(name);
            else
                controller.LoadPlaylistDraft(this.draft, name, this.savedVersion?.Name);
            this.status = controller.Status;
        });
    }

    private void RequestSave()
    {
        var target = this.name.Trim();
        if (string.IsNullOrEmpty(target))
            return;
        var existing = this.plugin.PlaylistPresets.Find(target, this.draft.SelectedModDirectory);
        if (existing is not null && (this.savedVersion is null || !PlaylistPresetStorage.SamePreset(this.savedVersion, existing)))
            this.Ask($"Overwrite saved set '{target}'?", () => this.Save(target));
        else
            this.Save(target);
    }

    private void Save(string target)
    {
        try
        {
            this.draft.Name = target;
            this.plugin.PlaylistPresets.Save(this.draft);
            this.savedVersion = this.plugin.PlaylistPresets.Find(target, this.draft.SelectedModDirectory);
            this.name = target;
            this.cleanDraft = new SetDraftSnapshot(this.draft, this.name);
            this.dirty = false;
            this.status = $"Saved {target}.";
            if (this.SameSource && string.Equals(target, this.plugin.Configuration.ActivePlaylistPresetName, StringComparison.OrdinalIgnoreCase))
            {
                var live = this.plugin.Controller.CopyPlayerSet(target);
                live.CurrentIndex = this.draft.CurrentIndex;
                this.plugin.Configuration.ActivePlaylistPresetModified = !PlaylistPresetStorage.SamePreset(live, this.draft);
                this.plugin.Save();
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Could not save edited set {Name}", target);
            this.status = $"Save failed: {ex.Message}";
            this.dirty = true;
        }
    }

    private bool Button(string label, float width, bool enabled = true)
    {
        ImGui.BeginDisabled(!enabled);
        var clicked = SkinnedPanel.Button(this.plugin.CurrentSkin, $"##editor_{label}", label, new Vector2(width, 20) * SkinnedPanel.Scale);
        ImGui.EndDisabled();
        return clicked;
    }
}
