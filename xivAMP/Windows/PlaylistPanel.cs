using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using xivAMP.Skin;

namespace xivAMP.Windows;

public sealed partial class PlaylistWindow
{
    private sealed class PlaylistPanel(PlaylistWindow owner, PlaylistView panelView)
        : Window($"xivAMP {panelView}###xivAMPPanel{panelView}", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoBackground |
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        private static readonly Vector2 Minimum = new(280, 180);

        public bool Separate { get; set; }

        private readonly string id = $"playlist_panel_{panelView}";
        private Vector2 panelSize = new(420, 290);

        public override void PreDraw()
        {
            SkinnedPanel.PushWindowStyle(owner.plugin.CurrentSkin, SkinHelper.OtherWindowScale(owner.plugin.Configuration));
            this.Size = this.panelSize * SkinHelper.OtherWindowScale(owner.plugin.Configuration);
            this.SizeCondition = ImGuiCond.Always;
            var screenSize = this.panelSize * SkinHelper.OtherWindowScreenScale(owner.plugin.Configuration);
            if (SkinnedPanel.TryGetWindowDragPosition(this.id, screenSize, out var pos))
            {
                this.Position = pos;
                this.PositionCondition = ImGuiCond.Always;
            }
            else
                this.Position = null;
        }

        public override void PostDraw() => SkinnedPanel.PopWindowStyle();

        public override void Draw()
        {
            var skin = owner.plugin.CurrentSkin;
            var scale = SkinnedPanel.Scale;
            SkinnedPanel.BeginWindowBody(skin, this.id, Minimum, true, size => this.panelSize = size,
                SkinHelper.OtherWindowScreenScale(owner.plugin.Configuration));
            var rowHeight = MathF.Max(15 * scale, ImGui.GetTextLineHeight() + 2 * scale);
            SkinnedPanel.Title(skin, panelView.ToString().ToUpperInvariant());
            if (SkinnedPanel.WindowCloseClicked(skin) && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows))
                this.IsOpen = false;
            var pos = SkinnedPanel.ContentCursorScreenPosition(skin) + new Vector2(0, 17 * scale);
            var size = new Vector2(SkinnedPanel.ContentWidth(skin) - 13 * scale, SkinnedPanel.ContentBottomY(skin) - pos.Y);
            owner.DrawPanelContent(panelView, pos, size, rowHeight, scale, true);
            SkinnedPanel.EndWindowBody(skin);
        }
    }
}
