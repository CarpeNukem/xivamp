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

    public static float OtherWindowScale(Configuration config)
        => config.DoubleOtherWindowSizes ? 2f : 1f;

    public static float OtherWindowScreenScale(Configuration config)
        => OtherWindowScale(config) * GlobalScale();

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
    /// Keep the titlebar reachable on any monitor available to Dalamud, or inside the
    /// game viewport when multi-monitor windows are disabled.
    /// </summary>
    public static Vector2 ClampToScreen(Vector2 position, Vector2 screenSize, bool keepInsideGame = false)
    {
        if ((ImGui.GetIO().ConfigFlags & ImGuiConfigFlags.ViewportsEnable) != 0)
        {
            var monitors = ImGui.GetPlatformIO().Monitors;
            var nearest = position;
            var nearestDistance = float.PositiveInfinity;
            for (var index = 0; index < monitors.Size; index++)
            {
                var monitor = monitors[index];
                if (monitor.WorkSize.X <= 0 || monitor.WorkSize.Y <= 0)
                    continue;

                var candidate = ClampToWorkArea(position, screenSize, monitor.WorkPos, monitor.WorkSize, false);
                var distance = Vector2.DistanceSquared(position, candidate);
                if (distance == 0)
                    return position;

                if (distance < nearestDistance)
                {
                    nearest = candidate;
                    nearestDistance = distance;
                }
            }

            if (nearestDistance < float.PositiveInfinity)
                return nearest;
        }

        var viewport = ImGui.GetMainViewport();
        return ClampToWorkArea(position, screenSize, viewport.WorkPos, viewport.WorkSize, keepInsideGame);
    }

    private static Vector2 ClampToWorkArea(Vector2 position, Vector2 screenSize, Vector2 min, Vector2 workSize, bool keepInside)
    {
        if (workSize.X <= 0 || workSize.Y <= 0)
            return position;

        if (keepInside)
            return Vector2.Clamp(position, min, min + Vector2.Max(Vector2.Zero, workSize - screenSize));

        var max = min + workSize;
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
