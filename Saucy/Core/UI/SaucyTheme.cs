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
    private static readonly Vector4 TextErrorColor = new(1f, 0x4B / 255f, 0x9E / 255f, 1f);

    public static Vector4 SectionTitle => Theme.Colors.Accent.Heading;
    public static Vector4 ColumnHeader => Theme.Colors.Accent.Main;
    public static Vector4 BodyText => Theme.Colors.Text;
    public static Vector4 BodyTextAccent => Theme.Colors.Accent.Bright;
    public static Vector4 MenuSelected => Theme.Colors.Control;
    public static Vector4 MenuHovered => Theme.Colors.Panel;
    public static Vector4 MenuRunning => Theme.Colors.Accent.Main with { W = 0.25f };
    public static Vector4 TextMutedColor => Theme.Colors.Muted;

    public static void TextMuted(string text) => ImGui.TextColored(TextMutedColor, text);

    public static void TextWarning(string text) => ImGui.TextColored(BodyTextAccent, text);

    public static void TextErrorWrapped(string text)
    {
        using var color = ImRaii.PushColor(ImGuiCol.Text, TextErrorColor);
        ImGui.TextWrapped(text);
    }

    public static void TextWarningWrapped(string text)
    {
        using var color = ImRaii.PushColor(ImGuiCol.Text, BodyTextAccent);
        ImGui.TextWrapped(text);
    }

    public static void TextDisabledWrapped(string text)
    {
        using var color = ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
        ImGui.TextWrapped(text);
    }

    public static void DrawCard(string? name, string? subtitle, Action body)
    {
        using var card = Widgets.Card();
        Widgets.Fit($"###SaucyCard{name}", () =>
        {
            if (name != null)
            {
                ImGui.TextColored(SectionTitle, name);
                if (!string.IsNullOrEmpty(subtitle))
                {
                    ImGui.SameLine();
                    ImGui.TextDisabled(subtitle);
                }

                ImGui.Spacing();
            }

            body();
        });
    }
}
