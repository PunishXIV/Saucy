using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Numerics;
namespace Saucy;

internal static class SaucyWidgets
{
    public static bool MenuRow(string id, FontAwesomeIcon icon, string label, bool selected, bool iconsOnly, float height, bool running = false)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var iconBox = new Vector2(26f * scale, height);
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
                ImGui.GetColorU32(SaucyTheme.BodyTextAccent), 2f * scale);
        }

        if (running)
        {
            var inset = new Vector2(2f * scale);
            drawList.AddRectFilled(pos + inset, pos + iconBox - inset,
                ImGui.GetColorU32(SaucyTheme.MenuRunning), 5f * scale);
        }

        var textColor = ImGui.GetColorU32(selected || hovered ? SaucyTheme.BodyText : SaucyTheme.TextMutedColor);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var glyph = icon.ToIconString();
            drawList.AddText(pos + (iconBox - ImGui.CalcTextSize(glyph)) / 2f,
                selected || running ? ImGui.GetColorU32(SaucyTheme.BodyTextAccent) : textColor, glyph);
        }

        if (!iconsOnly)
        {
            drawList.AddText(new(pos.X + iconBox.X + 4f * scale, pos.Y + (height - ImGui.GetTextLineHeight()) / 2f), textColor, label);
        }
        else if (hovered)
        {
            ImGui.SetTooltip(label);
        }

        return clicked;
    }

    public static string? TabToOpen { get; set; }

    public static void Tabs(string id, params (string Label, Action Draw)[] tabs)
    {
        using var bar = ImRaii.TabBar(id);
        if (!bar)
        {
            return;
        }

        foreach (var (label, draw) in tabs)
        {
            var open = label == TabToOpen;
            using var tab = ImRaii.TabItem(label, open ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None);
            if (open)
            {
                TabToOpen = null;
            }

            if (tab)
            {
                Widgets.TabUnderline();
                draw();
            }
        }
    }

    public static bool RunButton(string label, bool isRunning) =>
        isRunning ? Widgets.DangerButton(label) : ImGui.Button(label);
}
