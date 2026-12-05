using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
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
    private const float WindowRound = 8f;
    private const float ChildRound = 8f;
    private const float FrameRound = 5f;
    private const float PopupRound = 6f;
    private const float ScrollbarRound = 8f;
    private const float GrabRound = 5f;
    private const float TabRound = 5f;
    private const float BorderSize = 1f;

    private const float CardPad = 10f;
    private const float CardRound = 8f;

    private static readonly Vector4 BgDarkest = Rgb(0x1A, 0x0B, 0x2E);
    private static readonly Vector4 BgPanel = Rgb(0x2A, 0x11, 0x45);
    private static readonly Vector4 BgInput = Rgb(0x3D, 0x1B, 0x5C);
    private static readonly Vector4 BgInputHover = Rgb(0x4D, 0x24, 0x70);
    private static readonly Vector4 BgInputActive = Rgb(0x5D, 0x2D, 0x85);

    private static readonly Vector4 Highlight = Rgb(0x7B, 0x2D, 0x8E);
    private static readonly Vector4 HighlightHover = Rgb(0x9B, 0x3F, 0xB0);
    private static readonly Vector4 HighlightActive = Rgb(0xB8, 0x5C, 0xCC);

    private static readonly Vector4 Accent = Rgb(0xE5, 0xB8, 0x4B);
    private static readonly Vector4 AccentSoft = Rgb(0xE5, 0xB8, 0x4B, 0.5f);
    private static readonly Vector4 AccentBright = Rgb(0xFF, 0xD9, 0x68);

    private static readonly Vector4 Signal = Rgb(0xFF, 0x4B, 0x9E);

    private static readonly Vector4 TextPrimary = Rgb(0xF4, 0xE4, 0xBC);
    private static readonly Vector4 TextDim = Rgb(0xB8, 0xA5, 0x80);
    private static readonly Vector4 None = new(0, 0, 0, 0);

#pragma warning disable IDE0028 // Capacity hint; collection-expression with() is C# 15 preview (Rider does not resolve it)
    private static readonly List<IDisposable> _themeScope = new(64);
#pragma warning restore IDE0028
    private static int _themeDepth;

    public static Vector4 SectionTitle { get; } = AccentBright;
    public static Vector4 ColumnHeader { get; } = Accent;
    public static Vector4 BodyText { get; } = TextPrimary;
    public static Vector4 BodyTextAccent { get; } = AccentBright;
    public static Vector4 MenuBg { get; } = Rgb(0x13, 0x07, 0x22);
    public static Vector4 MenuSelected { get; } = BgInput;
    public static Vector4 MenuHovered { get; } = BgPanel;
    public static Vector4 Track { get; } = BgInputActive;
    public static Vector4 RunningDot { get; } = Signal;

    public static Vector4 TextMutedColor => TextDim;
    private static Vector4 TextWarningColor => AccentBright;
    private static Vector4 TextErrorColor => Signal;

    private static Vector4 Rgb(byte r, byte g, byte b, float a = 1f) =>
        new(r / 255f, g / 255f, b / 255f, a);

    private static void PushColor(ImGuiCol c, Vector4 v) => _themeScope.Add(ImRaii.PushColor(c, v));

    private static void PushVar(ImGuiStyleVar v, float x) => _themeScope.Add(ImRaii.PushStyle(v, x));

    public static ThemeScope PushScope()
    {
        if (_themeDepth == 0)
        {
            PushInternal();
        }

        _themeDepth++;
        return new();
    }

    private static void PushInternal()
    {
        PushColor(ImGuiCol.Text, TextPrimary);
        PushColor(ImGuiCol.TextDisabled, TextDim);
        PushColor(ImGuiCol.TextSelectedBg, Signal);

        PushColor(ImGuiCol.WindowBg, BgDarkest);
        PushColor(ImGuiCol.ChildBg, None);
        PushColor(ImGuiCol.PopupBg, BgDarkest);
        PushColor(ImGuiCol.Border, AccentSoft);
        PushColor(ImGuiCol.BorderShadow, None);

        PushColor(ImGuiCol.FrameBg, BgInput);
        PushColor(ImGuiCol.FrameBgHovered, BgInputHover);
        PushColor(ImGuiCol.FrameBgActive, BgInputActive);
        PushColor(ImGuiCol.CheckMark, AccentBright);
        PushColor(ImGuiCol.SliderGrab, Accent);
        PushColor(ImGuiCol.SliderGrabActive, AccentBright);

        PushColor(ImGuiCol.TitleBg, MenuBg);
        PushColor(ImGuiCol.TitleBgActive, MenuBg);
        PushColor(ImGuiCol.TitleBgCollapsed, MenuBg);
        PushColor(ImGuiCol.MenuBarBg, BgPanel);

        PushColor(ImGuiCol.ScrollbarBg, None);
        PushColor(ImGuiCol.ScrollbarGrab, Highlight);
        PushColor(ImGuiCol.ScrollbarGrabHovered, HighlightHover);
        PushColor(ImGuiCol.ScrollbarGrabActive, HighlightActive);

        PushColor(ImGuiCol.Button, BgInput);
        PushColor(ImGuiCol.ButtonHovered, Highlight);
        PushColor(ImGuiCol.ButtonActive, HighlightHover);

        PushColor(ImGuiCol.Header, Highlight);
        PushColor(ImGuiCol.HeaderHovered, HighlightHover);
        PushColor(ImGuiCol.HeaderActive, HighlightActive);

        PushColor(ImGuiCol.Separator, AccentSoft);
        PushColor(ImGuiCol.SeparatorHovered, Accent);
        PushColor(ImGuiCol.SeparatorActive, AccentBright);

        PushColor(ImGuiCol.ResizeGrip, Highlight);
        PushColor(ImGuiCol.ResizeGripHovered, HighlightHover);
        PushColor(ImGuiCol.ResizeGripActive, HighlightActive);

        PushColor(ImGuiCol.Tab, BgPanel);
        PushColor(ImGuiCol.TabHovered, Highlight);
        PushColor(ImGuiCol.TabActive, Highlight);
        PushColor(ImGuiCol.TabUnfocused, BgPanel);
        PushColor(ImGuiCol.TabUnfocusedActive, BgInput);

        PushVar(ImGuiStyleVar.WindowRounding, WindowRound);
        PushVar(ImGuiStyleVar.ChildRounding, ChildRound);
        PushVar(ImGuiStyleVar.FrameRounding, FrameRound);
        PushVar(ImGuiStyleVar.PopupRounding, PopupRound);
        PushVar(ImGuiStyleVar.ScrollbarRounding, ScrollbarRound);
        PushVar(ImGuiStyleVar.ScrollbarSize, 10f * ImGuiHelpers.GlobalScale);
        PushVar(ImGuiStyleVar.GrabRounding, GrabRound);
        PushVar(ImGuiStyleVar.TabRounding, TabRound);
        PushVar(ImGuiStyleVar.WindowBorderSize, BorderSize);
        PushVar(ImGuiStyleVar.FrameBorderSize, BorderSize);
    }

    private static void PopInternal()
    {
        for (var i = _themeScope.Count - 1; i >= 0; i--)
        {
            _themeScope[i].Dispose();
        }

        _themeScope.Clear();
    }

    public static void TextMuted(string text) => ImGui.TextColored(TextMutedColor, text);

    public static void TextWarning(string text) => ImGui.TextColored(TextWarningColor, text);

    public static void TextErrorWrapped(string text)
    {
        using var color = ImRaii.PushColor(ImGuiCol.Text, TextErrorColor);
        ImGui.TextWrapped(text);
    }

    public static void TextWarningWrapped(string text)
    {
        using var color = ImRaii.PushColor(ImGuiCol.Text, TextWarningColor);
        ImGui.TextWrapped(text);
    }

    /// <summary>Greyed description text that wraps at the edge of the card or window.</summary>
    public static void TextDisabledWrapped(string text)
    {
        using var color = ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
        ImGui.TextWrapped(text);
    }

    public static void DrawCard(string name, string? subtitle, Action body)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var drawList = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        drawList.ChannelsSplit(2);
        drawList.ChannelsSetCurrent(1);
        try
        {
            // Only a table keeps full-width controls inside the card's right edge.
            var padding = ImRaii.PushStyle(ImGuiStyleVar.CellPadding, new Vector2(CardPad * scale));
            using var table = ImRaii.Table($"###SaucyCard{name}", 1, ImGuiTableFlags.PadOuterX | ImGuiTableFlags.NoSavedSettings);
            padding.Dispose();
            if (table)
            {
                ImGui.TableNextColumn();
                ImGui.TextColored(SectionTitle, name);
                if (!string.IsNullOrEmpty(subtitle))
                {
                    ImGui.SameLine();
                    ImGui.TextDisabled(subtitle);
                }

                ImGui.Spacing();
                body();
            }
        }
        finally
        {
            var end = new Vector2(start.X + width, ImGui.GetCursorScreenPos().Y - ImGui.GetStyle().ItemSpacing.Y);
            drawList.ChannelsSetCurrent(0);
            drawList.AddRectFilled(start, end, ImGui.GetColorU32(BgPanel), CardRound * scale);
            drawList.AddRect(start, end, ImGui.GetColorU32(AccentSoft), CardRound * scale);
            drawList.ChannelsMerge();
        }

        ImGui.Dummy(new(0, 4f * scale));
    }

    public readonly struct ThemeScope : IDisposable
    {
        public void Dispose()
        {
            _themeDepth--;
            if (_themeDepth == 0)
            {
                PopInternal();
            }
        }
    }
}
