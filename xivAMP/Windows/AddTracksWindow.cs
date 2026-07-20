using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using xivAMP.Skin;

namespace xivAMP.Windows;

/// <summary>
/// Persistent, freely movable "add to playlist" window. Unlike a popup it stays open
/// while you edit the playlist and is dismissed only by its own close button or the
/// playlist's ADD button.
/// </summary>
public sealed class AddTracksWindow : Window
{
    public static readonly Vector2 MinSize = new(460, 220);
    private static readonly Vector2 DefaultSize = new(560, 330);

    private readonly Plugin plugin;
    private bool appliedInitialPosition;
    private DateTime lastPositionSave;

    public AddTracksWindow(Plugin plugin)
        : base("xivAMP Add Tracks###xivAMPAdd", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBackground)
    {
        this.plugin = plugin;
    }

    public override void PreDraw()
    {
        SkinnedPanel.PushWindowStyle(this.plugin.CurrentSkin);

        // Tie the Add panel to the main UI: if the player is closed, dismiss it too.
        if (!this.plugin.PlayerWindow.IsOpen)
            this.IsOpen = false;

        var config = this.plugin.Configuration;
        var width = config.AddPopupWidth <= 0 ? DefaultSize.X : MathF.Max(MinSize.X, config.AddPopupWidth);
        var height = config.AddPopupHeight <= 0 ? DefaultSize.Y : MathF.Max(MinSize.Y, config.AddPopupHeight);
        var windowSize = new Vector2(width, height);
        this.Size = windowSize;
        this.SizeCondition = ImGuiCond.Always;

        if (SkinnedPanel.TryGetWindowDragPosition("add_track", out var draggedPosition))
        {
            this.Position = ClampToWorkArea(draggedPosition, windowSize);
            this.PositionCondition = ImGuiCond.Always;
            return;
        }

        if (!this.appliedInitialPosition)
        {
            Vector2? initialPosition = null;
            if (config.HasAddPopupPosition)
            {
                initialPosition = new Vector2(config.AddPopupX, config.AddPopupY);
            }
            else if (config.HasPlayerWindowPosition)
            {
                var scale = SkinHelper.SkinScale(config);
                initialPosition = new Vector2(
                    config.PlayerWindowX + this.plugin.PlayerWindow.CurrentSize.X * scale + 16 * scale,
                    config.PlayerWindowY + 24 * scale);
            }

            if (initialPosition is { } position)
            {
                this.Position = ClampToWorkArea(position, windowSize);
                this.PositionCondition = ImGuiCond.Always;
            }

            this.appliedInitialPosition = true;
        }
        else
        {
            this.PositionCondition = ImGuiCond.None;
        }
    }

    public override void PostDraw()
        => SkinnedPanel.PopWindowStyle();

    public override void Draw()
    {
        // Never let an exception escape Draw: PostDraw must run to pop the window style.
        try
        {
            this.plugin.PlaylistWindow.DrawAddWindowBody();

            // A saved position may no longer fit after changing resolution, display mode,
            // UI scale, or monitor layout. Keep the complete window inside the game's
            // visible work area so its custom title bar can always be reached.
            var position = ImGui.GetWindowPos();
            var clampedPosition = ClampToWorkArea(position, ImGui.GetWindowSize());
            if (Vector2.DistanceSquared(position, clampedPosition) > 0.25f)
                ImGui.SetWindowPos(clampedPosition);

            this.ThrottledSavePosition(clampedPosition);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "xivAMP add window draw failed.");
        }
    }

    private void ThrottledSavePosition(Vector2 position)
    {
        var config = this.plugin.Configuration;
        if (config.HasAddPopupPosition
            && Math.Abs(config.AddPopupX - position.X) < 0.5f
            && Math.Abs(config.AddPopupY - position.Y) < 0.5f)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if ((now - this.lastPositionSave).TotalMilliseconds < 500 && ImGui.IsMouseDown(ImGuiMouseButton.Left))
            return;

        config.HasAddPopupPosition = true;
        config.AddPopupX = position.X;
        config.AddPopupY = position.Y;
        this.plugin.Save();
        this.lastPositionSave = now;
    }

    private static Vector2 ClampToWorkArea(Vector2 position, Vector2 windowSize)
    {
        var viewport = ImGui.GetMainViewport();
        var workPosition = viewport.WorkPos;
        var workSize = viewport.WorkSize;
        var maximum = workPosition + Vector2.Max(Vector2.Zero, workSize - windowSize);

        return Vector2.Clamp(position, workPosition, maximum);
    }
}
