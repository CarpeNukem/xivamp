using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using xivAMP.Skin;

namespace xivAMP.Windows;

public sealed class SettingsWindow : Window
{
    private static readonly Vector2 MinSize = new(405, 305);
    private const float NavigationHeight = 26;

    private readonly Plugin plugin;
    private readonly SetupPopup panel;

    public SettingsWindow(Plugin plugin, SetupPopup panel)
        : base("xivAMP Settings###xivAMPSettings", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBackground)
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
        var width = config.SetupPopupWidth <= 0 ? MinSize.X : MathF.Max(MinSize.X, config.SetupPopupWidth);
        var height = config.SetupPopupHeight <= 0 ? MinSize.Y : MathF.Max(MinSize.Y, config.SetupPopupHeight);
        this.Size = new Vector2(width, height) * SkinHelper.OtherWindowScale(config);
        this.SizeCondition = ImGuiCond.Always;

        var screenSize = new Vector2(width, height) * SkinHelper.OtherWindowScreenScale(config);
        if (SkinnedPanel.TryGetWindowDragPosition("settings", screenSize, out var draggedPosition))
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
            SkinnedPanel.BeginWindowBody(this.plugin.CurrentSkin, "settings", MinSize, resizable: true, onResize: size =>
            {
                this.plugin.Configuration.SetupPopupWidth = size.X;
                this.plugin.Configuration.SetupPopupHeight = size.Y;
                this.plugin.Save();
            }, sizeScale: SkinHelper.OtherWindowScreenScale(this.plugin.Configuration));

            SkinnedPanel.Title(this.plugin.CurrentSkin, "SETTINGS");
            if (SkinnedPanel.WindowCloseClicked(this.plugin.CurrentSkin))
                this.IsOpen = false;

            var bodyTop = SkinnedPanel.ContentCursorScreenPosition(this.plugin.CurrentSkin) + new Vector2(0, 16 * scale);
            var availableWidth = SkinnedPanel.ContentWidth(this.plugin.CurrentSkin);
            var scrollbarGutter = MathF.Ceiling(ImGui.GetStyle().ScrollbarSize);
            var columnWidth = MathF.Min(
                SetupPopup.SetupColumnTargetWidth * scale,
                MathF.Max(1, availableWidth - scrollbarGutter));
            SkinnedPanel.CenterNextItem(this.plugin.CurrentSkin, columnWidth);
            var columnLeft = ImGui.GetCursorScreenPos().X;
            var childWidth = MathF.Min(availableWidth, columnWidth + scrollbarGutter);
            bodyTop.X = columnLeft;
            this.panel.ConfigureSettingsLayout(columnLeft, columnWidth);
            var contentBottom = SkinnedPanel.ContentBottomY(this.plugin.CurrentSkin);
            ImGui.SetCursorScreenPos(bodyTop);
            this.panel.DrawSettingsNavigation();

            var scrollTop = bodyTop + new Vector2(0, NavigationHeight * scale);
            var bodyHeight = MathF.Max(48 * scale,
                contentBottom - scrollTop.Y - WindowStatusFooter.ReservedHeight);
            ImGui.SetCursorScreenPos(scrollTop);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            var drawBody = ImGui.BeginChild(this.panel.SettingsScrollId, new Vector2(childWidth, bodyHeight));
            ImGui.PopStyleVar();
            if (drawBody)
                this.panel.DrawSettings();
            ImGui.EndChild();
            this.panel.DrawSettingsFooter(
                scrollTop + new Vector2(0, bodyHeight + WindowStatusFooter.Gap),
                columnWidth);
            SkinnedPanel.EndWindowBody(this.plugin.CurrentSkin);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "xivAMP settings window draw failed.");
        }
    }
}
