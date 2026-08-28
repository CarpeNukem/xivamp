using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace xivAMP.Skin;

public static class SkinHelper
{
    /// <summary>Titlebar width that must stay on screen for the window to be grabbable.</summary>
    private const float GrabMargin = 80;

    /// <summary>Height of the skinned titlebar strip (shade-mode height).</summary>
    private const float TitleStripHeight = 14;

    public static float SkinScale(Configuration config)
        => Math.Clamp(config.SkinScale <= 0 ? 1.0f : config.SkinScale, 1.0f, 3.0f);

    /// <summary>
    /// Window size for a skinned window. Dalamud's windowing system multiplies Window.Size by
    /// <see cref="ImGuiHelpers.GlobalScale"/> (the user's global font/UI scale), but the skin
    /// is drawn at native pixels (<see cref="SkinScale"/>). Pre-dividing by GlobalScale makes
    /// the on-screen window exactly match the painted art at any global scale - so the art is
    /// never clipped (scale &lt; 100%) nor left with an uncovered margin (scale &gt; 100%).
    /// </summary>
    public static Vector2 Scaled(Configuration config, Vector2 size)
        => size * (SkinScale(config) / GlobalScale());

    /// <summary>
    /// On-screen pixel size of a skinned window. <see cref="Scaled"/> pre-divides by the
    /// global scale because Dalamud multiplies it back; for geometry maths against screen
    /// coordinates the painted size is what matters.
    /// </summary>
    public static Vector2 ScreenSize(Configuration config, Vector2 size)
        => size * SkinScale(config);

    /// <summary>
    /// Keep a skinned window reachable. Its painted titlebar is the only drag handle, so a
    /// position that pushes the titlebar off-screen strands the window with no way to grab
    /// it back. Overhanging the right, left and bottom edges stays allowed (Winamp lets you
    /// park a window half off), but the top edge can never go above the work area and a
    /// grabbable strip of titlebar always stays horizontally on screen.
    /// </summary>
    public static Vector2 ClampToScreen(Vector2 position, Vector2 screenSize)
    {
        var viewport = ImGui.GetMainViewport();
        var min = viewport.WorkPos;
        var max = viewport.WorkPos + viewport.WorkSize;
        if (max.X <= min.X || max.Y <= min.Y)
            return position;

        // Never demand more visible width than the window actually has.
        var grab = MathF.Min(GrabMargin, MathF.Max(1, screenSize.X));
        var left = min.X - MathF.Max(0, screenSize.X - grab);
        var right = MathF.Max(left, max.X - grab);
        var bottom = MathF.Max(min.Y, max.Y - TitleStripHeight);

        return new Vector2(
            Math.Clamp(position.X, left, right),
            Math.Clamp(position.Y, min.Y, bottom));
    }

    private static float GlobalScale()
        => ImGuiHelpers.GlobalScale <= 0 ? 1.0f : ImGuiHelpers.GlobalScale;
}
