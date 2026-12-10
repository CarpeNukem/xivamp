using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using xivAMP.Skin;

namespace xivAMP.Windows;

public sealed class VfxSetsWindow : Window
{
    private static readonly Vector2 MinSize = new(520, 440);
    private const float NavigationHeight = 26;

    private readonly Plugin plugin;
    private readonly SetupPopup panel;

    public VfxSetsWindow(Plugin plugin, SetupPopup panel)
        : base("xivAMP VFX Sets###xivAMPVfxSets", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBackground)
    {
        this.plugin = plugin;
        this.panel = panel;
    }

    public override void PreDraw()
    {
        SkinnedPanel.PushWindowStyle(this.plugin.CurrentSkin, SkinHelper.OtherWindowScale(this.plugin.Configuration));

        if (!this.plugin.PlayerWindow.IsOpen)
            this.IsOpen = false;

        var config = this.plugin.Configuration;
        var width = config.VfxSetsWindowWidth <= 0 ? MinSize.X : MathF.Max(MinSize.X, config.VfxSetsWindowWidth);
        var height = config.VfxSetsWindowHeight <= 0 ? MinSize.Y : MathF.Max(MinSize.Y, config.VfxSetsWindowHeight);
        this.Size = new Vector2(width, height) * SkinHelper.OtherWindowScale(config);
        this.SizeCondition = ImGuiCond.Always;

        var screenSize = new Vector2(width, height) * SkinHelper.OtherWindowScreenScale(config);
        if (SkinnedPanel.TryGetWindowDragPosition("vfx_sets", screenSize, out var draggedPosition))
        {
            this.Position = draggedPosition;
            this.PositionCondition = ImGuiCond.Always;
            return;
        }

        this.Position = null;
        if (config.HasPlayerWindowPosition)
        {
            var scale = SkinHelper.SkinScale(config);
            var initial = new Vector2(
                config.PlayerWindowX + this.plugin.PlayerWindow.CurrentSize.X * scale + 8 * scale,
                config.PlayerWindowY);
            this.Position = SkinHelper.ClampToScreen(initial, screenSize);
            this.PositionCondition = ImGuiCond.FirstUseEver;
        }
    }

    public override void PostDraw()
        => SkinnedPanel.PopWindowStyle();

    public override void Draw()
    {
        try
        {
            var scale = SkinnedPanel.Scale;
            SkinnedPanel.BeginWindowBody(this.plugin.CurrentSkin, "vfx_sets", MinSize, resizable: true, onResize: size =>
            {
                this.plugin.Configuration.VfxSetsWindowWidth = size.X;
                this.plugin.Configuration.VfxSetsWindowHeight = size.Y;
                this.plugin.Save();
            }, sizeScale: SkinHelper.OtherWindowScreenScale(this.plugin.Configuration));

            SkinnedPanel.Title(this.plugin.CurrentSkin, "VFX SETS");
            if (SkinnedPanel.WindowCloseClicked(this.plugin.CurrentSkin))
                this.IsOpen = false;

            var bodyTop = SkinnedPanel.ContentCursorScreenPosition(this.plugin.CurrentSkin) + new Vector2(0, 16 * scale);
            var availableWidth = SkinnedPanel.ContentWidth(this.plugin.CurrentSkin);
            var scrollbarGutter = MathF.Ceiling(ImGui.GetStyle().ScrollbarSize);
            var columnWidth = MathF.Min(
                SetupPopup.VfxColumnTargetWidth * scale,
                MathF.Max(1, availableWidth - scrollbarGutter));
            SkinnedPanel.CenterNextItem(this.plugin.CurrentSkin, columnWidth);
            var columnLeft = ImGui.GetCursorScreenPos().X;
            var childWidth = MathF.Min(availableWidth, columnWidth + scrollbarGutter);
            bodyTop.X = columnLeft;
            this.panel.ConfigureVfxLayout(columnLeft, columnWidth);
            var contentBottom = SkinnedPanel.ContentBottomY(this.plugin.CurrentSkin);

            ImGui.SetCursorScreenPos(bodyTop);
            if (SkinnedPanel.Button(
                    this.plugin.CurrentSkin,
                    "##back_to_settings",
                    "< SETTINGS",
                    new Vector2(96, 20) * scale))
            {
                this.plugin.SettingsWindow.IsOpen = true;
                this.IsOpen = false;
            }

            var scrollTop = bodyTop + new Vector2(0, NavigationHeight * scale);
            var bodyHeight = MathF.Max(48 * scale,
                contentBottom - scrollTop.Y - WindowStatusFooter.ReservedHeight);
            ImGui.SetCursorScreenPos(scrollTop);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            var drawBody = ImGui.BeginChild(
                "##vfx_sets_body",
                new Vector2(childWidth, bodyHeight),
                false,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
            ImGui.PopStyleVar();
            if (drawBody)
                this.panel.DrawVfxSets();
            ImGui.EndChild();
            WindowStatusFooter.Draw(
                this.plugin.CurrentSkin,
                "##vfx_sets_status",
                this.plugin.Controller.Notice,
                scrollTop + new Vector2(0, bodyHeight + WindowStatusFooter.Gap),
                columnWidth);
            SkinnedPanel.EndWindowBody(this.plugin.CurrentSkin);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "xivAMP VFX sets window draw failed.");
        }
    }
}
