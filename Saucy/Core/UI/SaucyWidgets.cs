using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Numerics;
namespace Saucy;

internal static class SaucyWidgets
{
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
