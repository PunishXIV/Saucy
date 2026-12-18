using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Saucy.Resources.Core;
using System.Linq;
namespace Saucy;

public partial class PluginUI
{
    private void DrawHomePanel()
    {
        SaucyTheme.DrawCard(CoreStrings.Status, null, () =>
        {
            ImGui.SetWindowFontScale(1.4f);
            ImGui.TextColored(SaucyTheme.SectionTitle, $"{_banner.Mgp:N0} MGP");
            ImGui.SetWindowFontScale(1f);
            if (_banner.SessionDelta > 0)
            {
                SaucyTheme.TextMuted(Loc.Format(CoreStrings.XThisSession, _banner.SessionDelta.ToString("N0")));
            }

            ImGui.TextWrapped(FormatStatus(_banner));
            if (ImGui.Button($"{CoreStrings.StopAllAutomation}###SaucyStopAll"))
            {
                StopEverything();
            }
        });

        DrawGateCard();
        SaucyTheme.DrawCard(CoreStrings.Minigames, null, DrawGameSwitches);
    }

    private void DrawGameSwitches()
    {
        var columns = ImGui.GetContentRegionAvail().X >= 340f * ImGuiHelpers.GlobalScale ? 2 : 1;
        using var table = ImRaii.Table("##SaucyGames", columns, ImGuiTableFlags.SizingStretchSame);
        if (!table)
        {
            return;
        }

        foreach (var page in Pages.Where(static page => page.Switch != null && IsVisible(page)))
        {
            ImGui.TableNextColumn();
            var on = page.Switch!.IsOn();
            if (Widgets.Switch($"##SaucyHome{page.Item}", ref on))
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
            : Loc.Format(CoreStrings.EnabledX, Loc.T(info.ModuleStatus));

    private static void DrawSettingsPanel()
    {
        SaucyTheme.DrawCard(CoreStrings.Language, null, DrawLanguageSelector);
        SaucyTheme.DrawCard(null, null, () =>
        {
            var dalamudTheme = C.UseDalamudTheme;
            if (Widgets.SwitchRow(CoreStrings.UseDalamudTheme, ref dalamudTheme))
            {
                Theme.UseDalamudTheme = C.UseDalamudTheme = dalamudTheme;
                C.Save();
            }

            ImGui.TextDisabled(CoreStrings.DesignedByWah);
        });
    }
}
