using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Numerics;
namespace Saucy;

internal static class SaucyWidgets
{
    public static bool Toggle(string id, ref bool on)
    {
        var height = ImGui.GetFrameHeight() * 0.85f;
        var size = new Vector2(height * 1.8f, height);
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        if (clicked)
        {
            on = !on;
        }

        var track = on ? SaucyTheme.SectionTitle : SaucyTheme.Track;
        if (ImGui.IsItemHovered())
        {
            track = Vector4.Lerp(track, Vector4.One, 0.15f);
        }

        var radius = height / 2f;
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(pos, pos + size, ImGui.GetColorU32(track), radius);
        drawList.AddCircleFilled(
            new(on ? pos.X + size.X - radius : pos.X + radius, pos.Y + radius),
            radius - 3f * ImGuiHelpers.GlobalScale,
            ImGui.GetColorU32(on ? SaucyTheme.MenuBg : SaucyTheme.BodyText));
        return clicked;
    }

    public static void ProgressBar(float fraction)
    {
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 5f * ImGuiHelpers.GlobalScale);
        var pos = ImGui.GetCursorScreenPos();
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(pos, pos + size, ImGui.GetColorU32(SaucyTheme.Track), size.Y / 2f);
        if (fraction > 0f)
        {
            drawList.AddRectFilled(pos, pos + size with { X = size.X * Math.Min(fraction, 1f) },
                ImGui.GetColorU32(SaucyTheme.SectionTitle), size.Y / 2f);
        }

        ImGui.Dummy(size);
    }

    public static bool MenuRow(string id, FontAwesomeIcon icon, string label, bool selected, bool iconsOnly, bool running = false)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var height = 26f * scale;
        var size = new Vector2(ImGui.GetContentRegionAvail().X, height);
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var drawList = ImGui.GetWindowDrawList();

        if (selected || hovered)
        {
            drawList.AddRectFilled(pos, pos + size,
                ImGui.GetColorU32(selected ? SaucyTheme.MenuSelected : SaucyTheme.MenuHovered), 6f * scale);
        }

        if (selected)
        {
            drawList.AddRectFilled(
                pos + new Vector2(0, height * 0.25f),
                pos + new Vector2(3f * scale, height * 0.75f),
                ImGui.GetColorU32(SaucyTheme.SectionTitle), 2f * scale);
        }

        var textColor = ImGui.GetColorU32(selected || hovered ? SaucyTheme.BodyText : SaucyTheme.TextMutedColor);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var glyph = icon.ToIconString();
            drawList.AddText(pos + (new Vector2(height) - ImGui.CalcTextSize(glyph)) / 2f,
                selected ? ImGui.GetColorU32(SaucyTheme.SectionTitle) : textColor, glyph);
        }

        if (!iconsOnly)
        {
            drawList.AddText(new(pos.X + height + 4f * scale, pos.Y + (height - ImGui.GetTextLineHeight()) / 2f), textColor, label);
        }
        else if (hovered)
        {
            ImGui.SetTooltip(label);
        }

        if (running)
        {
            drawList.AddCircleFilled(
                iconsOnly ? pos + new Vector2(size.X - 5f * scale, 7f * scale) : pos + new Vector2(size.X - 10f * scale, height / 2f),
                3f * scale, ImGui.GetColorU32(SaucyTheme.RunningDot));
        }

        return clicked;
    }
}
