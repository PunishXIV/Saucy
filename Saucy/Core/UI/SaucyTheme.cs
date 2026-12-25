using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Numerics;
namespace Saucy;

public struct BannerInfo
{
    public int Mgp;
    public int SessionDelta;
    public string ModuleStatus;
}

internal static class SaucyTheme
{
    public static Vector4 SectionTitle => Theme.Colors.Accent.Heading;
    public static Vector4 BodyText => Theme.Colors.Text;
    public static Vector4 BodyTextAccent => Theme.Colors.Accent.Bright;
    public static Vector4 TextMutedColor => Theme.Colors.Muted;

    public static void TextMuted(string text) => ImGui.TextColored(TextMutedColor, text);

    public static void TextWarning(string text) => ImGui.TextColored(Theme.Warning, text);

    public static void TextWarningWrapped(string text)
    {
        using var color = ImRaii.PushColor(ImGuiCol.Text, Theme.Warning);
        ImGui.TextWrapped(text);
    }

    public static void TextDisabledWrapped(string text)
    {
        using var color = ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
        ImGui.TextWrapped(text);
    }

    public static void DrawSection(string name, string? subtitle, Action body)
    {
        using var id = ImRaii.PushId(name);
        using var wrap = ImRaii.TextWrapPos(ImGui.GetCursorPosX() + Widgets.Available);
        Widgets.Section(name);
        if (!string.IsNullOrEmpty(subtitle))
        {
            ImGui.TextDisabled(subtitle);
        }

        body();
    }
}
