using System.Numerics;
using Dalamud.Bindings.ImGui;
using xivAMP.Services;
using xivAMP.Skin;

namespace xivAMP.Windows;

/// <summary>
/// A fixed, single-line notice area shared by the editor windows. The footer stays outside
/// their scrolling children so save failures and confirmations remain visible while editing.
/// </summary>
internal static class WindowStatusFooter
{
    internal static float Height => 22 * SkinnedPanel.Scale;
    internal static float Gap => 5 * SkinnedPanel.Scale;
    internal static float ReservedHeight => Height + Gap;

    private static readonly TimeSpan TransientLifetime = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan WarningLifetime = TimeSpan.FromSeconds(12);

    internal static void Draw(WinampSkin skin, string id, StatusNotice notice, Vector2 position, float width)
    {
        if (width <= 1 || !IsVisible(notice))
            return;

        ImGui.SetCursorScreenPos(position);
        ImGui.InvisibleButton(id, new Vector2(width, Height));

        var drawList = ImGui.GetWindowDrawList();
        var min = position;
        var max = position + new Vector2(width, Height);
        var colors = skin.GenColors;

        var accent = NoticeColor(colors.WindowText, colors.Divider, notice.Severity);
        drawList.AddRectFilled(min, max, ImGui.GetColorU32(colors.ItemBackground));
        drawList.AddRect(min, max, ImGui.GetColorU32(colors.Divider));
        var scale = SkinnedPanel.Scale;
        drawList.AddRectFilled(min + new Vector2(scale), new Vector2(min.X + 4 * scale, max.Y - scale), ImGui.GetColorU32(accent));

        var label = $"{Prefix(notice.Severity)}  {notice.Message}";
        var availableWidth = MathF.Max(1, width - 14 * scale);
        var shown = Ellipsize(label, availableWidth);
        var textPosition = min + new Vector2(9 * scale, MathF.Max(scale, (Height - ImGui.GetTextLineHeight()) * 0.5f - scale));
        drawList.AddText(textPosition, ImGui.GetColorU32(colors.WindowText), shown);

        if (ImGui.IsItemHovered() && !string.Equals(shown, label, StringComparison.Ordinal))
            ImGui.SetTooltip(notice.Message);
    }

    internal static bool IsVisible(StatusNotice notice)
    {
        if (string.IsNullOrWhiteSpace(notice.Message))
            return false;

        var age = DateTimeOffset.UtcNow - notice.ChangedAtUtc;
        return notice.Severity == StatusNoticeSeverity.Error
            || (notice.Severity == StatusNoticeSeverity.Warning && age <= WarningLifetime)
            || (notice.Severity is StatusNoticeSeverity.Info or StatusNoticeSeverity.Success && age <= TransientLifetime);
    }

    private static string Prefix(StatusNoticeSeverity severity)
        => severity switch
        {
            StatusNoticeSeverity.Success => "OK",
            StatusNoticeSeverity.Warning => "WARNING",
            StatusNoticeSeverity.Error => "ERROR",
            _ => "INFO",
        };

    private static Vector4 NoticeColor(Vector4 skinText, Vector4 skinDivider, StatusNoticeSeverity severity)
    {
        var hint = severity switch
        {
            StatusNoticeSeverity.Success => new Vector4(0.25f, 0.90f, 0.38f, 1),
            StatusNoticeSeverity.Warning => new Vector4(1.00f, 0.70f, 0.18f, 1),
            StatusNoticeSeverity.Error => new Vector4(1.00f, 0.28f, 0.28f, 1),
            _ => skinDivider,
        };

        // Retain enough of the active skin color that the marker belongs with the window,
        // while the semantic hue still makes warnings and failures distinguishable.
        return Vector4.Lerp(skinText, hint, severity == StatusNoticeSeverity.Info ? 0.35f : 0.58f);
    }

    private static string Ellipsize(string value, float width)
    {
        if (ImGui.CalcTextSize(value).X <= width)
            return value;

        const string ellipsis = "...";
        var low = 0;
        var high = value.Length;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (ImGui.CalcTextSize(value[..middle] + ellipsis).X <= width)
                low = middle;
            else
                high = middle - 1;
        }

        return value[..low].TrimEnd() + ellipsis;
    }
}
