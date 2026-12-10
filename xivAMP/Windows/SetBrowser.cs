using System.Numerics;
using Dalamud.Bindings.ImGui;
using xivAMP.Services;
using xivAMP.Skin;

namespace xivAMP.Windows;

internal sealed partial class SetEditorWindow
{
    private const string SetBrowserPopup = "browse_saved_sets";
    private const string SavedSetPayload = "XIVAMP_SAVED_SET";
    private IReadOnlyList<PlaylistPreset> savedSets = [];
    private string setSearch = "";
    private string? browserFolder;
    private PlaylistPreset? selectedSavedSet;
    private PlaylistPreset? draggedSavedSet;
    private PlaylistPreset? newFolderSet;
    private string newFolderName = "";
    private bool focusNewFolderName;
    private bool browseOnOpen;

    internal void BrowseSets()
    {
        this.OpenEditor();
        this.browseOnOpen = true;
    }

    private void OpenSetBrowser()
    {
        this.browseOnOpen = false;
        this.savedSets = this.plugin.PlaylistPresets.LoadForMod(this.draft.SelectedModDirectory);
        this.setSearch = "";
        this.browserFolder = null;
        this.selectedSavedSet = null;
        this.draggedSavedSet = null;
        this.newFolderSet = null;
        this.status = "";
        ImGui.OpenPopup(SetBrowserPopup);
    }

    private void DrawSetBrowser()
    {
        var skin = this.plugin.CurrentSkin;
        var size = new Vector2(560, 386);
        if (!ImGui.IsPopupOpen(SetBrowserPopup) || !SkinnedPanel.BeginPopup(skin, SetBrowserPopup, size, size, false, null,
                SkinHelper.OtherWindowScale(this.plugin.Configuration)))
            return;

        SkinnedPanel.Title(skin, "BROWSE SETS");
        var scale = SkinnedPanel.Scale;
        var origin = SkinnedPanel.ContentCursorScreenPosition(skin) + new Vector2(0, 17 * scale);
        var width = SkinnedPanel.ContentWidth(skin);
        var bottom = SkinnedPanel.ContentBottomY(skin);
        ImGui.SetCursorScreenPos(origin);
        ImGui.BeginDisabled(this.newFolderSet is not null);
        ImGui.SetNextItemWidth(width);
        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        var resetScroll = ImGui.InputTextWithHint("##find_saved_sets", "Find a set or folder", ref this.setSearch, 120);

        var top = ImGui.GetItemRectMax().Y + 6 * scale;
        var bodyHeight = Math.Max(1, bottom - top - 48 * scale);
        var folderWidth = Math.Min(145 * scale, width * 0.33f);
        var folders = this.savedSets.Select(set => set.Folder).Where(folder => folder.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();

        ImGui.SetCursorScreenPos(new Vector2(origin.X, top));
        if (ImGui.BeginChild("##browse_folders", new Vector2(folderWidth, bodyHeight)))
        {
            resetScroll |= this.DrawBrowserFolder("All sets", null);
            resetScroll |= this.DrawBrowserFolder("Unfiled", "");
            foreach (var folder in folders)
                resetScroll |= this.DrawBrowserFolder(folder, folder);
        }
        ImGui.EndChild();

        var filter = this.setSearch.Trim();
        var matches = this.savedSets.Where(set =>
            (this.browserFolder is null || string.Equals(set.Folder, this.browserFolder, StringComparison.OrdinalIgnoreCase))
            && (set.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || set.Folder.Contains(filter, StringComparison.OrdinalIgnoreCase))).ToList();
        if (this.selectedSavedSet is not null && !matches.Contains(this.selectedSavedSet))
            this.selectedSavedSet = null;

        var gap = 8 * scale;
        PlaylistPreset? open = null;
        ImGui.SetCursorScreenPos(new Vector2(origin.X + folderWidth + gap, top));
        if (ImGui.BeginChild("##browse_matches", new Vector2(width - folderWidth - gap, bodyHeight)))
        {
            if (resetScroll)
                ImGui.SetScrollY(0);
            if (matches.Count == 0)
                ImGui.TextDisabled(this.savedSets.Count == 0 ? "No saved sets for this mod" : "No matching sets");
            foreach (var set in matches)
                if (this.DrawBrowserSet(set, folders))
                    open = set;
        }
        ImGui.EndChild();
        ImGui.EndDisabled();

        ImGui.SetCursorScreenPos(new Vector2(origin.X, bottom - 42 * scale));
        if (this.newFolderSet is { } folderSet)
        {
            this.DrawNewFolderName(folderSet);
        }
        else
        {
            if (this.Button("OPEN SET", 88, this.selectedSavedSet is not null))
                open = this.selectedSavedSet;
            ImGui.SameLine();
            if (this.Button("NEW FOLDER...", 116, this.selectedSavedSet is not null || this.draggedSavedSet is not null)
                && this.selectedSavedSet is not null)
                this.BeginNewFolder(this.selectedSavedSet!);
            if (this.draggedSavedSet is { } dropped && AcceptSavedSetDrop())
                this.BeginNewFolder(dropped);
        }

        if (open is not null)
        {
            this.ReplaceDraft(() => this.OpenBrowsedSet(open));
            ImGui.CloseCurrentPopup();
        }

        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            this.draggedSavedSet = null;
        ImGui.SetCursorScreenPos(new Vector2(origin.X, bottom - 18 * scale));
        ImGui.TextUnformatted(this.status.Length > 0 ? this.status : "Drag a set onto a folder to move it.");
        SkinnedPanel.EndPopup(skin);
    }

    private bool DrawBrowserFolder(string label, string? folder)
    {
        ImGui.PushID(folder is null ? "all_sets" : $"folder_{folder}");
        var clicked = ImGui.Selectable($"{label}###folder", string.Equals(this.browserFolder, folder, StringComparison.OrdinalIgnoreCase));
        if (clicked)
            this.browserFolder = folder;

        if (folder is not null && this.draggedSavedSet is { } set
            && !string.Equals(set.Folder, folder, StringComparison.OrdinalIgnoreCase) && AcceptSavedSetDrop())
            this.MoveSavedSet(set, folder);
        ImGui.PopID();
        return clicked;
    }

    private static unsafe bool AcceptSavedSetDrop()
    {
        if (!ImGui.BeginDragDropTarget())
            return false;
        var dropped = ImGui.AcceptDragDropPayload(SavedSetPayload).Handle != null;
        ImGui.EndDragDropTarget();
        return dropped;
    }

    private bool DrawBrowserSet(PlaylistPreset set, IReadOnlyList<string> folders)
    {
        ImGui.PushID(set.Name);
        var width = ImGui.GetContentRegionAvail().X;
        if (this.Row("saved_set", set.Name, set.Folder, width, this.selectedSavedSet == set))
            this.selectedSavedSet = set;
        var open = ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left);
        if (ImGui.BeginDragDropSource())
        {
            this.draggedSavedSet = set;
            ImGui.SetDragDropPayload(SavedSetPayload, new byte[] { 1 });
            ImGui.TextUnformatted(set.Name);
            ImGui.EndDragDropSource();
        }
        if (ImGui.BeginPopupContextItem("organize_set"))
        {
            ImGui.SetWindowFontScale(SkinnedPanel.Scale);
            this.selectedSavedSet = set;
            open |= ImGui.MenuItem("Open set");
            if (ImGui.BeginMenu("Move to folder"))
            {
                ImGui.SetWindowFontScale(SkinnedPanel.Scale);
                if (ImGui.MenuItem("New folder..."))
                    this.BeginNewFolder(set);
                foreach (var folder in folders)
                    if (ImGui.MenuItem($"{folder}###destination_{folder}", "", false,
                        !string.Equals(folder, set.Folder, StringComparison.OrdinalIgnoreCase)))
                        this.MoveSavedSet(set, folder);
                ImGui.EndMenu();
            }
            if (ImGui.MenuItem("Move out of folder", "", false, set.Folder.Length > 0))
                this.MoveSavedSet(set, "");
            ImGui.EndPopup();
        }
        ImGui.PopID();
        return open;
    }

    private void OpenBrowsedSet(PlaylistPreset selection)
    {
        var preset = this.plugin.PlaylistPresets.Find(selection.Name, selection.SelectedModDirectory);
        if (preset is null)
        {
            this.status = $"Saved set '{selection.Name}' no longer exists.";
            return;
        }
        this.Edit(PlaylistPresetStorage.ClonePreset(preset), preset);
    }

    private void BeginNewFolder(PlaylistPreset set)
    {
        this.newFolderSet = set;
        this.newFolderName = "";
        this.focusNewFolderName = true;
    }

    private void DrawNewFolderName(PlaylistPreset set)
    {
        if (this.focusNewFolderName)
            ImGui.SetKeyboardFocusHere();
        this.focusNewFolderName = false;
        ImGui.SetNextItemWidth(210);
        var enter = ImGui.InputTextWithHint("##browse_folder_name", "New folder name", ref this.newFolderName, 64, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        var name = this.newFolderName.Trim();
        if ((this.Button("MOVE SET", 87, name.Length > 0) || enter) && name.Length > 0)
        {
            this.MoveSavedSet(set, name);
            this.newFolderSet = null;
        }
        ImGui.SameLine();
        if (this.Button("CANCEL", 62))
            this.newFolderSet = null;
    }

    private void MoveSavedSet(PlaylistPreset set, string folder)
    {
        try
        {
            this.plugin.PlaylistPresets.MoveToFolder(set.Name, set.SelectedModDirectory, folder);
            this.savedSets = this.plugin.PlaylistPresets.LoadForMod(set.SelectedModDirectory);
            this.selectedSavedSet = this.savedSets.FirstOrDefault(preset =>
                string.Equals(preset.Name, set.Name, StringComparison.OrdinalIgnoreCase));
            if (this.browserFolder is { Length: > 0 } current && !this.savedSets.Any(preset =>
                string.Equals(preset.Folder, current, StringComparison.OrdinalIgnoreCase)))
                this.browserFolder = null;
            this.status = folder.Length == 0 ? $"Moved {set.Name} out of its folder." : $"Moved {set.Name} to {folder}.";
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Could not move saved set {Name}", set.Name);
            this.status = $"Could not move {set.Name}. {ex.Message}";
        }
    }
}
