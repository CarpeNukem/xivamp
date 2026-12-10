using System.Numerics;
using Dalamud.Bindings.ImGui;
using xivAMP.Services;
using xivAMP.Skin;

namespace xivAMP.Windows;

public sealed partial class PlaylistWindow
{
    private VisualSet queueVfxDraft = new();
    private IReadOnlyList<VisualSet> queueVfxPresets = [];
    private IReadOnlyList<PenumbraOptionGroup> queueVfxGroups = [];
    private IReadOnlyList<ChangedItem> queueVfxEmotes = [];
    private string queueVfxError = "";
    private string queueVfxFilter = "";

    private void OpenQueueVfxEditor()
    {
        var source = this.controller.EmoteSourceModDirectory;
        var startingSet = this.controller.UpNext.VisualSetFor(source);
        this.queueVfxPresets = this.controller.VisualSetsForMod(source).ToList();
        if (startingSet is null)
            startingSet = this.queueVfxPresets.FirstOrDefault(set => string.Equals(set.Name,
                this.plugin.Configuration.DefaultVisualSetName, StringComparison.OrdinalIgnoreCase));
        this.CopyQueueVfxDraft(source, startingSet);
        var settings = this.plugin.Penumbra.GetAvailableSettings(source);
        this.queueVfxGroups = settings.Value?.Values.Where(group => group.Options.Length > 0)
            .OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase).ToList() ?? [];
        this.queueVfxEmotes = this.plugin.Penumbra.GetChangedItemsList(source).Value?
            .Where(item => item.IsEmote).DistinctBy(item => item.RowId)
            .OrderBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase).ToList() ?? [];
        this.queueVfxError = string.IsNullOrWhiteSpace(source) ? "Choose a VFX mod in Settings." : settings.Error;
        this.queueVfxFilter = "";
        ImGui.OpenPopup("queue_vfx");
    }

    private void CopyQueueVfxDraft(string source, VisualSet? preset)
    {
        this.queueVfxDraft = preset is null ? new VisualSet() : VisualSetStorage.CloneSet(preset);
        this.queueVfxDraft.ModDirectory = source;
        this.queueVfxDraft.OptionSelections = new(this.queueVfxDraft.OptionSelections, StringComparer.OrdinalIgnoreCase);
    }

    private void DrawQueueVfxEditor()
    {
        const string id = "queue_vfx";
        if (!ImGui.IsPopupOpen(id))
            return;

        var skin = this.plugin.CurrentSkin;
        var popupSize = new Vector2(454, 408);
        if (!SkinnedPanel.BeginPopup(skin, id, popupSize, popupSize, false, null,
                SkinHelper.OtherWindowScale(this.plugin.Configuration)))
            return;

        SkinnedPanel.Title(skin, "QUEUE VFX");
        var source = this.controller.EmoteSourceModDirectory;
        if (!StorageScope.SameMod(this.queueVfxDraft.ModDirectory, source))
        {
            ImGui.CloseCurrentPopup();
            SkinnedPanel.EndPopup(skin);
            return;
        }

        var scale = SkinnedPanel.Scale;
        var origin = SkinnedPanel.ContentCursorScreenPosition(skin) + new Vector2(0, 17 * scale);
        var width = SkinnedPanel.ContentWidth(skin);
        ImGui.SetCursorScreenPos(origin);
        ImGui.SetNextItemWidth(width);
        if (SkinnedPanel.BeginCombo("##queue_vfx_template", "Copy a saved VFX set..."))
        {
            if (ImGui.Selectable("Start empty"))
                this.CopyQueueVfxDraft(source, null);
            foreach (var preset in this.queueVfxPresets)
                if (ImGui.Selectable(preset.Name))
                    this.CopyQueueVfxDraft(source, preset);
            ImGui.EndCombo();
        }

        var next = new Vector2(0, ImGui.GetFrameHeightWithSpacing());
        ImGui.SetCursorScreenPos(origin + next);
        ImGui.SetNextItemWidth(width);
        this.DrawQueueEmoteCombo();
        ImGui.SetCursorScreenPos(origin + 2 * next);
        ImGui.SetNextItemWidth(width);
        ImGui.InputTextWithHint("##queue_vfx_find", "Find effect or option", ref this.queueVfxFilter, 100);

        var bottom = SkinnedPanel.ContentBottomY(skin);
        var top = origin + 3 * next + new Vector2(0, 3 * scale);
        ImGui.SetCursorScreenPos(top);
        if (ImGui.BeginChild("##queue_vfx_options", new Vector2(width, Math.Max(1, bottom - top.Y - 27 * scale)), false))
        {
            if (this.queueVfxError.Length > 0)
                ImGui.TextWrapped(this.queueVfxError);
            else
                this.DrawQueueVisualOptions();
        }
        ImGui.EndChild();

        ImGui.SetCursorScreenPos(new Vector2(origin.X, bottom - 20 * scale));
        ImGui.BeginDisabled(this.queueVfxError.Length > 0);
        if (SkinnedPanel.Button(skin, "##apply_queue_vfx", "USE FOR QUEUE", new Vector2(122, 20) * scale))
        {
            if (string.IsNullOrWhiteSpace(this.queueVfxDraft.Name))
                this.queueVfxDraft.Name = "Custom override";
            this.controller.UpNext.SetVisualSet(this.queueVfxDraft);
            this.controller.SetLocalStatus($"Queue VFX set to {this.queueVfxDraft.Name}. Applies starting with the next request.");
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndDisabled();
        SkinnedPanel.SameRow(6 * scale);
        ImGui.BeginDisabled(this.controller.UpNext.VisualSetFor(source) is null);
        if (SkinnedPanel.Button(skin, "##clear_queue_vfx", "CLEAR OVERRIDE", new Vector2(126, 20) * scale))
        {
            this.controller.UpNext.SetVisualSet(null);
            this.controller.SetLocalStatus("Queued tracks will use their normal VFX.");
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndDisabled();
        SkinnedPanel.EndPopup(skin);
    }

    private void DrawQueueEmoteCombo()
    {
        var draft = this.queueVfxDraft;
        var current = draft.Emotes.FirstOrDefault();
        var label = current?.Name ?? (draft.SuppressFallbackEmote ? "Emote off" : "Inherit fallback emote");
        if (!SkinnedPanel.BeginCombo("##queue_vfx_emote", label))
            return;

        if (ImGui.Selectable("Inherit fallback emote", current is null && !draft.SuppressFallbackEmote))
        {
            draft.Emotes.Clear();
            draft.SuppressFallbackEmote = false;
        }
        if (ImGui.Selectable("Emote off", current is null && draft.SuppressFallbackEmote))
        {
            draft.Emotes.Clear();
            draft.SuppressFallbackEmote = true;
        }
        foreach (var emote in this.queueVfxEmotes)
        {
            ImGui.PushID((int)emote.RowId);
            if (ImGui.Selectable(emote.DisplayName, emote.RowId == current?.EmoteId))
            {
                draft.Emotes = [new ModEmoteTrigger { EmoteId = emote.RowId, Name = emote.DisplayName }];
                draft.SuppressFallbackEmote = false;
            }
            ImGui.PopID();
        }
        ImGui.EndCombo();
    }

    private void DrawQueueVisualOptions()
    {
        var draft = this.queueVfxDraft;
        var source = this.plugin.Configuration;
        var musicGroups = StorageScope.SameMod(draft.ModDirectory, source.SelectedModDirectory)
            ? source.Playlist.Select(track => track.OptionGroup).Concat(this.controller.UpNext.Pending.Select(track => track.OptionGroup))
                .Append(source.SelectedOptionGroup).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;
        var filter = this.queueVfxFilter.Trim();
        foreach (var group in this.queueVfxGroups)
        {
            if (musicGroups?.Contains(group.Name) == true
                || (!group.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    && !group.Options.Any(option => option.Contains(filter, StringComparison.OrdinalIgnoreCase))))
                continue;

            ImGui.PushID(group.Name);
            var pos = ImGui.GetCursorScreenPos();
            ImGui.TextUnformatted(group.Name);
            ImGui.SetCursorScreenPos(pos + new Vector2(0, ImGui.GetTextLineHeightWithSpacing()));
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
            draft.OptionSelections.TryGetValue(group.Name, out var selected);
            if (SkinnedPanel.BeginCombo("##effect", selected ?? "(unchanged)"))
            {
                if (ImGui.Selectable("(unchanged)", selected is null))
                    draft.OptionSelections.Remove(group.Name);
                foreach (var option in group.Options)
                    if (ImGui.Selectable(option, string.Equals(option, selected, StringComparison.OrdinalIgnoreCase)))
                        draft.OptionSelections[group.Name] = option;
                ImGui.EndCombo();
            }
            ImGui.PopID();
        }
    }
}
