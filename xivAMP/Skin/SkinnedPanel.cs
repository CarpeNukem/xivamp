using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace xivAMP.Skin;

public static class SkinnedPanel
{
    private const int ColorCount = 12;
    private const int VarCount = 10;
    private const float TitleHeight = 20;
    private const float LeftChrome = 11;
    private const float RightChrome = 8;
    private const float BottomChrome = 14;
    private const float ContentPaddingLeft = 34;
    private const float ContentPaddingTop = 8;
    private const float ContentPaddingRight = 12;
    private const float ContentPaddingBottom = 10;
    private const float ResizeStepX = 25;
    private const float ResizeStepY = 29;
    private const float GripSize = 14;
    private const float DefaultRowGap = 5;
    private const float DefaultSectionGap = 7;
    private static string resizingPopupId = string.Empty;
    private static string draggingWindowId = string.Empty;
    private static Vector2 windowDragOffset;
    private static readonly Stack<float> styleScales = new();

    internal static float Scale => styleScales.TryPeek(out var scale) ? scale : 1f;

    // Last-frame geometry per resizable popup, so we can decide (before ImGui.Begin)
    // whether a mouse-down lands on the resize grip and must suppress window-move.
    private static readonly Dictionary<string, Vector2> popupPositions = new();
    private static readonly Dictionary<string, Vector2> popupSizes = new();

    public static bool BeginPopup(WinampSkin skin, string id)
        => BeginPopup(skin, id, null, null, false, null);

    public static bool BeginPopup(
        WinampSkin skin,
        string id,
        Vector2? desiredSize,
        Vector2? minSize,
        bool resizable,
        Action<Vector2>? onResize,
        float sizeScale = 1f)
    {
        PushStyle(skin, sizeScale);
        var minimum = minSize ?? new Vector2(250, 120);
        var size = desiredSize ?? new Vector2(285, 110);
        ImGui.SetNextWindowSize(Vector2.Max(minimum, size) * sizeScale, ImGuiCond.Always);

        var flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;

        // Popups have no title bar, so ImGui moves them when you drag anywhere in the body -
        // including the bottom-right resize grip. Detect a mouse-down on the grip (using last
        // frame's geometry) and add NoMove for this frame so the manual resize wins instead.
        if (resizable && StartingResize(id))
            flags |= ImGuiWindowFlags.NoMove;

        if (ImGui.BeginPopup(id, flags))
        {
            ImGui.SetWindowFontScale(Scale);
            DrawChrome(skin);
            DrawCloseButton(skin, id);

            if (resizable)
            {
                HandleResize(id, minimum, onResize, sizeScale);
                popupPositions[id] = ImGui.GetWindowPos();
                popupSizes[id] = ImGui.GetWindowSize();
            }

            ImGui.SetCursorPos(ContentCursorPosition());

            return true;
        }

        PopStyle();
        return false;
    }

    public static void EndPopup(WinampSkin skin)
    {
        if (!skin.HasGenTexture)
            DrawBorder(skin);

        ImGui.EndPopup();
        PopStyle();
    }

    // Window-mode chrome (for a persistent Dalamud window rather than a popup).
    // PushWindowStyle must run in the window's PreDraw (before ImGui.Begin) and
    // PopWindowStyle in PostDraw so the style wraps the window's Begin/End.
    public static void PushWindowStyle(WinampSkin skin, float scale) => PushStyle(skin, scale);

    public static void PopWindowStyle() => PopStyle();

    internal static bool BeginCombo(string id, string? preview)
    {
        if (!ImGui.BeginCombo(id, preview))
            return false;

        ImGui.SetWindowFontScale(Scale);
        return true;
    }

    public static void BeginWindowBody(
        WinampSkin skin, string id, Vector2 minSize, bool resizable, Action<Vector2>? onResize, float sizeScale)
    {
        ImGui.SetWindowFontScale(Scale);
        HandleWindowDragStart(id);
        DrawChrome(skin);
        if (resizable)
            HandleResize(id, minSize, onResize, sizeScale);

        ImGui.SetCursorPos(ContentCursorPosition());
    }

    /// <summary>
    /// Resolve the live position for a custom-titlebar drag. Window owners call this from
    /// PreDraw so ImGui.Begin sees the new position before laying out any child panels.
    /// </summary>
    public static bool TryGetWindowDragPosition(string id, Vector2 screenSize, out Vector2 position, bool keepInsideGame = false)
    {
        position = default;
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            draggingWindowId = string.Empty;
            return false;
        }

        if (!string.Equals(draggingWindowId, id, StringComparison.Ordinal) || !ImGui.IsMousePosValid())
            return false;

        position = SkinHelper.ClampToScreen(ImGui.GetIO().MousePos - windowDragOffset, screenSize, keepInsideGame);
        return true;
    }

    public static void EndWindowBody(WinampSkin skin)
    {
        if (!skin.HasGenTexture)
            DrawBorder(skin);
    }

    public static bool WindowCloseClicked(WinampSkin skin)
    {
        var pos = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var closePos = pos + new Vector2(size.X - 11 * Scale, 4 * Scale);
        var closeSize = new Vector2(9 * Scale);
        var hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows) && IsInRect(ImGui.GetIO().MousePos, closePos, closePos + closeSize);

        PushFullWindowClip(pos, size);
        if (!SkinRenderer.DrawSprite(skin, "GEN_CLOSE_SELECTED", closePos, closeSize))
        {
            var drawList = ImGui.GetWindowDrawList();
            drawList.AddRectFilled(closePos, closePos + closeSize, ImGui.GetColorU32(skin.GenColors.ItemBackground));
            drawList.AddRect(closePos, closePos + closeSize, ImGui.GetColorU32(skin.GenColors.Divider));
        }
        ImGui.PopClipRect();

        if (hovered)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);

        return hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left);
    }

    public static bool Button(WinampSkin skin, string id, string label, Vector2 size)
        => Button(skin, id, label, size, false);

    public static bool Button(WinampSkin skin, string id, string label, Vector2 size, bool pressed)
    {
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var active = ImGui.IsItemActive();
        var hovered = ImGui.IsItemHovered();
        var visuallyPressed = pressed || active || clicked;
        var buttonHeight = 15 * Scale;
        var buttonSize = new Vector2(size.X, Math.Min(buttonHeight, size.Y <= 0 ? buttonHeight : size.Y));
        var buttonPos = pos + new Vector2(0, MathF.Max(0, (size.Y - buttonSize.Y) * 0.5f));
        if (!DrawGenExButton(skin, buttonPos, buttonSize, visuallyPressed))
        {
            ImGui.GetWindowDrawList().AddRectFilled(
                buttonPos,
                buttonPos + buttonSize,
                ImGui.GetColorU32(visuallyPressed || hovered ? skin.GenColors.Divider : skin.GenColors.ItemBackground));
            ImGui.GetWindowDrawList().AddRect(buttonPos, buttonPos + buttonSize, ImGui.GetColorU32(skin.GenColors.Divider));
        }

        var textSize = ImGui.CalcTextSize(label);
        var textPos = buttonPos + (buttonSize - textSize) * 0.5f - new Vector2(0, visuallyPressed ? 0 : 2 * Scale);
        ImGui.GetWindowDrawList().AddText(textPos, ImGui.GetColorU32(skin.GenColors.ButtonText), label);
        return clicked;
    }

    public static bool ToggleButton(WinampSkin skin, string id, string marker, bool selected, Vector2 size)
    {
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var active = ImGui.IsItemActive();
        var hovered = ImGui.IsItemHovered();
        var pressed = selected || active || clicked;
        if (!DrawGenExButton(skin, pos, size, pressed))
        {
            ImGui.GetWindowDrawList().AddRectFilled(
                pos,
                pos + size,
                ImGui.GetColorU32(pressed ? skin.GenColors.Selection : skin.GenColors.ItemBackground));
            ImGui.GetWindowDrawList().AddRect(pos, pos + size, ImGui.GetColorU32(skin.GenColors.Divider));
        }

        if (hovered)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);

        if (selected || clicked)
        {
            var textSize = ImGui.CalcTextSize(marker);
            var textPos = pos + (size - textSize) * 0.5f - new Vector2(0, 1) + new Vector2(0, pressed ? 2 : 0);
            ImGui.GetWindowDrawList().AddText(textPos, ImGui.GetColorU32(skin.GenColors.ButtonText), marker);
        }

        return clicked;
    }

    public static float ContentWidth(WinampSkin skin)
    {
        var width = ImGui.GetWindowSize().X;
        return MathF.Max(1, width - (LeftChrome + RightChrome + ContentPaddingLeft + ContentPaddingRight) * Scale);
    }

    public static float ContentBottomY(WinampSkin skin)
    {
        var windowPos = ImGui.GetWindowPos();
        var windowSize = ImGui.GetWindowSize();

        return windowPos.Y + windowSize.Y - (BottomChrome + ContentPaddingBottom) * Scale;
    }

    public static Vector2 ContentCursorScreenPosition(WinampSkin skin)
    {
        var windowPos = ImGui.GetWindowPos();
        return windowPos + ContentCursorPosition();
    }

    public static void CenterNextItem(WinampSkin skin, float itemWidth)
    {
        // Center symmetrically about the window's mid-line so centered text/buttons line
        // up with the (window-centered) title. The content area itself is asymmetric
        // (wider left chrome/padding than right), so centering within it skews right.
        var cursor = ImGui.GetCursorScreenPos();
        var windowPos = ImGui.GetWindowPos();
        var windowWidth = ImGui.GetWindowSize().X;
        var centeredX = windowPos.X + MathF.Max((LeftChrome + 2) * Scale, (windowWidth - itemWidth) * 0.5f);
        ImGui.SetCursorScreenPos(new Vector2(centeredX, cursor.Y));
    }

    public static float CenterContentColumn(WinampSkin skin, float requestedWidth)
    {
        var width = MathF.Min(requestedWidth, ContentWidth(skin));
        CenterNextItem(skin, width);
        return width;
    }

    public static void TextCentered(WinampSkin skin, string text, bool disabled = false)
    {
        var width = ContentWidth(skin);
        var size = ImGui.CalcTextSize(text);
        if (size.X > width)
        {
            if (disabled)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, Lerp(skin.GenColors.WindowText, skin.GenColors.Divider, 0.62f));
                ImGui.TextWrapped(text);
                ImGui.PopStyleColor();
            }
            else
            {
                ImGui.TextWrapped(text);
            }

            return;
        }

        CenterNextItem(skin, size.X);
        if (disabled)
            ImGui.TextDisabled(text);
        else
            ImGui.TextUnformatted(text);
    }

    public static void Title(WinampSkin skin, string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return;

        var pos = ImGui.GetWindowPos();
        var width = ImGui.GetWindowSize().X;

        var text = title.ToUpperInvariant();
        if (skin.HasGenTexture && GenTextRenderer.CanRender(text))
        {
            var measure = GenTextRenderer.Measure(text, Scale);
            var glyphX = pos.X + MathF.Max(28 * Scale, (width - measure.X) * 0.5f);
            GenTextRenderer.DrawText(skin, text, new Vector2(glyphX, pos.Y + 4 * Scale), Scale, active: true);
            return;
        }

        var size = ImGui.CalcTextSize(text);
        var y = pos.Y + (skin.HasGenTexture ? 4 : -2) * Scale;
        var textPos = new Vector2(pos.X + MathF.Max(28 * Scale, (width - size.X) * 0.5f), y);
        ImGui.GetWindowDrawList().AddText(textPos, ImGui.GetColorU32(skin.GenColors.WindowText), text);
    }

    public static void Section(WinampSkin skin, string label)
        => Section(skin, label, ContentWidth(skin));

    public static void Section(WinampSkin skin, string label, float width)
    {
        var sectionWidth = MathF.Min(width, ContentWidth(skin));
        ImGui.Dummy(new Vector2(1, DefaultSectionGap * Scale));
        CenterNextItem(skin, sectionWidth);

        var start = ImGui.GetCursorScreenPos();
        var drawList = ImGui.GetWindowDrawList();
        var dividerColor = ImGui.GetColorU32(skin.GenColors.Divider);

        var text = label.ToUpperInvariant();
        if (skin.HasGenTexture && GenTextRenderer.CanRender(text))
        {
            GenTextRenderer.DrawText(skin, text, start + new Vector2(Scale), Scale, active: true);
            var dividerY = start.Y + 11 * Scale;
            drawList.AddLine(new Vector2(start.X, dividerY), new Vector2(start.X + sectionWidth, dividerY), dividerColor, Scale);
            ImGui.Dummy(new Vector2(sectionWidth, 13 * Scale));
        }
        else
        {
            var size = ImGui.CalcTextSize(text);
            drawList.AddText(start, ImGui.GetColorU32(skin.GenColors.WindowText), text);
            var height = size.Y + 2 * Scale;
            drawList.AddLine(new Vector2(start.X, start.Y + height), new Vector2(start.X + sectionWidth, start.Y + height), dividerColor, Scale);
            ImGui.Dummy(new Vector2(sectionWidth, height));
        }

        CenterNextItem(skin, sectionWidth);
    }

    /// <summary>
    /// Draw a section heading at the caller's current X coordinate. Use this inside child
    /// regions that have already resolved their own column bounds; applying the outer window
    /// chrome offsets again would make the divider narrower and shift it out of alignment.
    /// </summary>
    public static void SectionInCurrentRegion(WinampSkin skin, string label, float width)
    {
        var cursor = ImGui.GetCursorScreenPos();
        var start = new Vector2(cursor.X, cursor.Y + DefaultSectionGap * Scale);
        ImGui.SetCursorScreenPos(start);

        var drawList = ImGui.GetWindowDrawList();
        var dividerColor = ImGui.GetColorU32(skin.GenColors.Divider);
        var text = label.ToUpperInvariant();
        if (skin.HasGenTexture && GenTextRenderer.CanRender(text))
        {
            GenTextRenderer.DrawText(skin, text, start + new Vector2(Scale), Scale, active: true);
            var dividerY = start.Y + 11 * Scale;
            drawList.AddLine(new Vector2(start.X, dividerY), new Vector2(start.X + width, dividerY), dividerColor, Scale);
            ImGui.Dummy(new Vector2(width, 13 * Scale));
        }
        else
        {
            var size = ImGui.CalcTextSize(text);
            drawList.AddText(start, ImGui.GetColorU32(skin.GenColors.WindowText), text);
            var height = size.Y + 2 * Scale;
            drawList.AddLine(new Vector2(start.X, start.Y + height), new Vector2(start.X + width, start.Y + height), dividerColor, Scale);
            ImGui.Dummy(new Vector2(width, height));
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, ImGui.GetCursorScreenPos().Y));
    }

    public static void SameRow(float spacing = DefaultRowGap)
        => ImGui.SameLine(0, spacing);

    public static void ButtonRow(WinampSkin skin, float totalWidth)
        => CenterNextItem(skin, totalWidth);

    /// <summary>Move the cursor just below the title bar (for centered confirm-dialog text).</summary>
    public static void BodyTopCursor(WinampSkin skin, float offset = 6)
    {
        var x = ContentCursorScreenPosition(skin).X;
        ImGui.SetCursorScreenPos(new Vector2(x, ImGui.GetWindowPos().Y + (TitleHeight + offset) * Scale));
    }

    /// <summary>Place the next centered button row just above the window's bottom border.</summary>
    public static void BottomButtonRow(WinampSkin skin, float totalWidth, float rowHeight = 16)
    {
        var x = ContentCursorScreenPosition(skin).X;
        ImGui.SetCursorScreenPos(new Vector2(x, ContentBottomY(skin) - rowHeight));
        CenterNextItem(skin, totalWidth);
    }

    public static void BeginClippedBody(WinampSkin skin)
    {
        if (!skin.HasGenTexture)
            return;

        var min = ContentCursorScreenPosition(skin) - new Vector2(8, 6) * Scale;
        var max = new Vector2(min.X + ContentWidth(skin) + 16 * Scale, ContentBottomY(skin));
        ImGui.PushClipRect(min, max, true);
    }

    public static void EndClippedBody(WinampSkin skin)
    {
        if (skin.HasGenTexture)
            ImGui.PopClipRect();
    }

    private static void PushStyle(WinampSkin skin, float scale)
    {
        var relativeScale = scale / Scale;
        styleScales.Push(scale);
        var colors = skin.GenColors;
        var panelBg = colors.WindowBackground;
        var frameBg = colors.ItemBackground;
        var buttonBg = Lerp(colors.ItemBackground, colors.Divider, 0.45f);
        var buttonHovered = Lerp(buttonBg, colors.ButtonText, 0.16f);
        var buttonActive = Lerp(buttonBg, colors.Selection, 0.32f);

        ImGui.PushStyleColor(ImGuiCol.PopupBg, panelBg);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, panelBg);
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.Text, colors.WindowText);
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, Lerp(colors.WindowText, colors.Divider, 0.62f));
        ImGui.PushStyleColor(ImGuiCol.Separator, colors.Divider);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, frameBg);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, Lerp(frameBg, colors.ItemForeground, 0.10f));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, Lerp(frameBg, colors.Selection, 0.20f));
        ImGui.PushStyleColor(ImGuiCol.Button, buttonBg);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, buttonHovered);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, buttonActive);

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8, 8) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(5, 3) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(5, 4) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, ImGui.GetStyle().ScrollbarSize * relativeScale);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabMinSize, ImGui.GetStyle().GrabMinSize * relativeScale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupBorderSize, 0);
    }

    private static void PopStyle()
    {
        ImGui.PopStyleVar(VarCount);
        ImGui.PopStyleColor(ColorCount);
        styleScales.Pop();
    }

    private static void DrawBorder(WinampSkin skin)
    {
        var pos = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var drawList = ImGui.GetWindowDrawList();
        var min = pos;
        var max = pos + size;
        PushFullWindowClip(pos, size);
        drawList.AddRect(min, max, ImGui.GetColorU32(new Vector4(0.64f, 0.64f, 0.78f, 1.0f)));
        drawList.AddRect(min + Vector2.One, max - Vector2.One, ImGui.GetColorU32(new Vector4(0.04f, 0.04f, 0.07f, 1.0f)));
        drawList.AddLine(min + new Vector2(2, 2), new Vector2(max.X - 2, min.Y + 2), ImGui.GetColorU32(new Vector4(0.28f, 0.28f, 0.42f, 1.0f)));
        drawList.AddLine(min + new Vector2(2, 2), new Vector2(min.X + 2, max.Y - 2), ImGui.GetColorU32(new Vector4(0.28f, 0.28f, 0.42f, 1.0f)));
        ImGui.PopClipRect();
    }

    private static void DrawChrome(WinampSkin skin)
    {
        var pos = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var drawList = ImGui.GetWindowDrawList();
        PushFullWindowClip(pos, size);
        drawList.AddRectFilled(pos, pos + size, ImGui.GetColorU32(skin.GenColors.WindowBackground));

        if (skin.HasGenTexture && size.X >= 154 * Scale && size.Y >= 58 * Scale)
        {
            DrawGenChrome(skin, pos, size);
            ImGui.PopClipRect();
            return;
        }

        var outerLight = new Vector4(0.63f, 0.63f, 0.77f, 1.0f);
        var mid = new Vector4(0.24f, 0.24f, 0.36f, 1.0f);
        var dark = new Vector4(0.05f, 0.05f, 0.08f, 1.0f);
        var shadow = new Vector4(0.0f, 0.0f, 0.0f, 1.0f);

        drawList.AddRect(pos, pos + size, ImGui.GetColorU32(outerLight));
        drawList.AddRect(pos + Vector2.One, pos + size - Vector2.One, ImGui.GetColorU32(shadow));
        drawList.AddLine(pos + new Vector2(2, 2), pos + new Vector2(size.X - 3, 2), ImGui.GetColorU32(mid));
        drawList.AddLine(pos + new Vector2(2, 2), pos + new Vector2(2, size.Y - 3), ImGui.GetColorU32(mid));
        drawList.AddLine(pos + new Vector2(2, size.Y - 3), pos + new Vector2(size.X - 3, size.Y - 3), ImGui.GetColorU32(dark));
        drawList.AddLine(pos + new Vector2(size.X - 3, 2), pos + new Vector2(size.X - 3, size.Y - 3), ImGui.GetColorU32(dark));
        drawList.AddRectFilled(pos + new Vector2(4, 4), pos + size - new Vector2(4, 4), ImGui.GetColorU32(skin.GenColors.WindowBackground));
        ImGui.PopClipRect();
    }

    private static void DrawGenChrome(WinampSkin skin, Vector2 pos, Vector2 size)
    {
        const float bottomCornerWidth = 125;
        var scale = Scale;
        var drawList = ImGui.GetWindowDrawList();
        var width = MathF.Floor(size.X) / scale;
        var height = MathF.Floor(size.Y) / scale;

        // Six-piece titlebar: left, fixed, title tile, fixed, stretch tile, right.
        SkinRenderer.DrawSprite(skin, "GEN_TOP_LEFT_SELECTED", pos, scale);
        SkinRenderer.DrawSprite(skin, "GEN_TOP_LEFT_END_SELECTED", pos + new Vector2(25 * scale, 0), scale);
        var rightStart = width - 25;
        SkinRenderer.DrawSprite(skin, "GEN_TOP_RIGHT_SELECTED", pos + new Vector2(rightStart * scale, 0), scale);
        SkinRenderer.DrawSprite(skin, "GEN_TOP_RIGHT_END_SELECTED", pos + new Vector2(Math.Max(50, rightStart - 25) * scale, 0), scale);
        var fillStart = 50;
        var fillEnd = Math.Max(fillStart, rightStart - 25);
        SkinRenderer.TileHorizontal(skin, "GEN_TOP_CENTER_FILL_SELECTED", pos + new Vector2(fillStart * scale, 0), (fillEnd - fillStart) * scale, scale);

        var sideHeight = Math.Max(0, height - TitleHeight - BottomChrome) * scale;
        SkinRenderer.TileVertical(skin, "GEN_MIDDLE_LEFT", pos + new Vector2(0, TitleHeight * scale), sideHeight, scale);
        SkinRenderer.TileVertical(skin, "GEN_MIDDLE_RIGHT", pos + new Vector2(width - RightChrome, TitleHeight) * scale, sideHeight, scale);

        var bottom = height - BottomChrome;
        SkinRenderer.DrawSprite(skin, "GEN_BOTTOM_LEFT", pos + new Vector2(0, bottom * scale), scale);
        SkinRenderer.DrawSprite(skin, "GEN_BOTTOM_RIGHT", pos + new Vector2(width - bottomCornerWidth, bottom) * scale, scale);
        SkinRenderer.TileHorizontal(skin, "GEN_BOTTOM_FILL", pos + new Vector2(bottomCornerWidth, bottom) * scale,
            Math.Max(0, width - bottomCornerWidth * 2) * scale, scale);

        var bodyMin = pos + new Vector2(LeftChrome, TitleHeight) * scale;
        var bodyMax = pos + new Vector2(width - RightChrome, bottom) * scale;
        drawList.AddRectFilled(bodyMin, bodyMax, ImGui.GetColorU32(skin.GenColors.WindowBackground));
    }

    private static bool DrawGenExButton(WinampSkin skin, Vector2 pos, Vector2 size, bool pressed)
    {
        if (!skin.TryGetTexture("GENEX", out _))
            return false;

        var prefix = pressed ? "GENEX_BUTTON_PRESSED" : "GENEX_BUTTON_ACTIVE";
        var width = MathF.Floor(size.X);
        var height = MathF.Floor(size.Y);
        var capWidth = 3 * Scale;
        SkinRenderer.DrawSprite(skin, $"{prefix}_LEFT", pos, new Vector2(capWidth, height));
        SkinRenderer.DrawSprite(skin, $"{prefix}_CENTER", pos + new Vector2(capWidth, 0), new Vector2(Math.Max(0, width - 2 * capWidth), height));
        SkinRenderer.DrawSprite(skin, $"{prefix}_RIGHT", pos + new Vector2(width - capWidth, 0), new Vector2(capWidth, height));
        return true;
    }

    private static Vector4 Lerp(Vector4 left, Vector4 right, float amount)
        => left + (right - left) * amount;

    private static Vector2 ContentCursorPosition()
        => new Vector2(LeftChrome + ContentPaddingLeft, ContentPaddingTop) * Scale;

    private static void DrawCloseButton(WinampSkin skin, string id)
    {
        if (!skin.HasGenTexture)
            return;

        var pos = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var closePos = pos + new Vector2(size.X - 11 * Scale, 4 * Scale);
        var closeSize = new Vector2(9 * Scale);
        var mouse = ImGui.GetIO().MousePos;
        var hovered = IsInRect(mouse, closePos, closePos + closeSize);
        PushFullWindowClip(pos, size);
        SkinRenderer.DrawSprite(skin, "GEN_CLOSE_SELECTED", closePos, closeSize);
        ImGui.PopClipRect();

        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            if (string.Equals(resizingPopupId, id, StringComparison.Ordinal))
                resizingPopupId = string.Empty;

            ImGui.CloseCurrentPopup();
        }

        if (hovered)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
    }

    private static void PushFullWindowClip(Vector2 position, Vector2 size)
        => ImGui.PushClipRect(position, position + size, false);

    // True when the user has just pressed (or is holding) the left button over the resize
    // grip, judged from last frame's geometry - used to set NoMove before ImGui.Begin.
    private static bool StartingResize(string id)
    {
        if (string.Equals(resizingPopupId, id, StringComparison.Ordinal))
            return true;

        if (!popupPositions.TryGetValue(id, out var pos) || !popupSizes.TryGetValue(id, out var size))
            return false;

        var gripSize = new Vector2(GripSize * Scale);
        var gripPos = pos + size - gripSize;
        var mouse = ImGui.GetIO().MousePos;
        return IsInRect(mouse, gripPos, gripPos + gripSize)
            && ImGui.IsMouseClicked(ImGuiMouseButton.Left);
    }

    private static void HandleResize(string id, Vector2 minSize, Action<Vector2>? onResize, float sizeScale)
    {
        var pos = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var gripSize = new Vector2(GripSize * Scale);
        var gripPos = pos + size - gripSize;

        var previousCursor = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(gripPos);
        ImGui.InvisibleButton($"##resize_{id}", gripSize);
        var hovered = ImGui.IsItemHovered();
        var active = ImGui.IsItemActive();
        ImGui.SetCursorScreenPos(previousCursor);

        if (hovered || active)
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);

        if (active)
            resizingPopupId = id;

        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) && string.Equals(resizingPopupId, id, StringComparison.Ordinal))
            resizingPopupId = string.Empty;

        if (!string.Equals(resizingPopupId, id, StringComparison.Ordinal))
            return;

        var target = (ImGui.GetIO().MousePos - pos) / sizeScale;
        var next = new Vector2(
            MathF.Max(minSize.X, SnapToStep(target.X, ResizeStepX)),
            MathF.Max(minSize.Y, SnapToStep(target.Y, ResizeStepY)));

        var screenSize = next * sizeScale;
        if (Vector2.DistanceSquared(screenSize, size) < 0.25f)
            return;

        ImGui.SetWindowSize(screenSize);
        onResize?.Invoke(next);
    }

    private static void HandleWindowDragStart(string id)
    {
        var mouseDown = ImGui.IsMouseDown(ImGuiMouseButton.Left);
        if (!mouseDown)
        {
            if (string.Equals(draggingWindowId, id, StringComparison.Ordinal))
                draggingWindowId = string.Empty;

            return;
        }

        var position = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var mouse = ImGui.GetIO().MousePos;

        if (!string.IsNullOrEmpty(draggingWindowId) || !ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            return;

        // These windows draw their own Winamp chrome and intentionally hide ImGui's title
        // bar, so provide an explicit drag target. Leave the close-button area untouched.
        var titleEnd = position + new Vector2(MathF.Max(0, size.X - 16 * Scale), TitleHeight * Scale);
        if (!ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows) || !IsInRect(mouse, position, titleEnd))
            return;

        draggingWindowId = id;
        windowDragOffset = mouse - position;
    }

    private static float SnapToStep(float value, float step)
        => MathF.Round(value / step) * step;

    private static bool IsInRect(Vector2 point, Vector2 min, Vector2 max)
        => point.X >= min.X && point.X <= max.X && point.Y >= min.Y && point.Y <= max.Y;
}
