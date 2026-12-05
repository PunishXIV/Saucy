using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using System.Linq;
namespace Saucy;

public unsafe partial class PluginUI
{
    private void DrawHomePanel()
    {
        SaucyTheme.DrawCard(Loc.T("Status"), null, () =>
        {
            ImGui.SetWindowFontScale(1.4f);
            ImGui.TextColored(SaucyTheme.SectionTitle, $"{_banner.Mgp:N0} MGP");
            ImGui.SetWindowFontScale(1f);
            if (_banner.SessionDelta > 0)
            {
                SaucyTheme.TextMuted(Loc.T("+{0} this session", _banner.SessionDelta.ToString("N0")));
            }

            ImGui.TextWrapped(FormatStatus(_banner));
            if (ImGui.Button($"{Loc.T("Stop all automation")}###SaucyStopAll"))
            {
                Saucy.StopEverything();
            }
        });

        DrawGateCard();
        SaucyTheme.DrawCard(Loc.T("Minigames"), null, DrawGameSwitches);
    }

    private void DrawGameSwitches()
    {
        var columns = ImGui.GetContentRegionAvail().X >= 340f * ImGuiHelpers.GlobalScale ? 2 : 1;
        using var table = ImRaii.Table("##SaucyGames", columns, ImGuiTableFlags.SizingStretchSame);
        if (!table)
        {
            return;
        }

        foreach (var page in Pages.Where(static page => page.Switch != null))
        {
            ImGui.TableNextColumn();
            var on = page.Switch!.IsOn();
            if (SaucyWidgets.Toggle($"##SaucyHome{page.Item}", ref on))
            {
                page.Switch.Set(on);
            }

            ImGui.SameLine();
            if (ImGui.Selectable($"{Loc.T(page.Label)}###SaucyHomeOpen{page.Item}"))
            {
                _selectedNav = page.Item;
            }
        }
    }

    private static string FormatStatus(BannerInfo info) =>
        info.ModuleStatus == ModuleDisplayNames.Idle
            ? Loc.T(ModuleDisplayNames.Idle)
            : Loc.T("Enabled: {0}", Loc.T(info.ModuleStatus));

    private static void DrawSettingsPanel() =>
        SaucyTheme.DrawCard(Loc.T("Language"), null, () =>
        {
            DrawLanguageSelector();
            ImGui.TextDisabled(Loc.T("Designed by Wah"));
        });
}
