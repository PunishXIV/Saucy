using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Lumina.Excel.Sheets;
using Saucy.Mahjong;
using Saucy.Resources.Games;
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;

namespace Saucy;

public partial class PluginUI
{
    private static List<(uint Id, string Name)>? mahjongSources;

    private static MahjongSettings MahjongCfg => C.Mahjong;

    private static void DrawMahjongPanel() => SaucyTheme.DrawCard(GamesStrings.Options, null, DrawMahjongOptions);

    private static List<(uint Id, string Name)> MahjongSourceList()
    {
        var names = Svc.Data.GetExcelSheet<EObjName>();
        List<(uint Id, string Name)> list =
        [
            .. new[] { MahjongSources.NoviceTable, MahjongSources.IntermediateTable, MahjongSources.AdvancedTable }
                .Select(id => (id, Capitalize(names.GetRowOrDefault(id)?.Singular.ToString() ?? id.ToString())))
        ];
        list.AddRange(Svc.Data.GetExcelSheet<ContentFinderCondition>()
            .Where(row => row.TerritoryType.RowId == MahjongSources.DutyTerritory && row.Name.ToString().Length > 0)
            .Select(row => (row.RowId, Capitalize(row.Name.ToString()))));
        return list;
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];

    private static void DrawMahjongOptions()
    {
        var sources = mahjongSources ??= MahjongSourceList();
        var current = sources.FirstOrDefault(s => s.Id == MahjongCfg.Source).Name ?? MahjongCfg.Source.ToString();
        ImGui.SetNextItemWidth(320 * ImGuiHelpers.GlobalScale);
        using (var combo = ImRaii.Combo($"{GamesStrings.MahjongTableOrMatch}###SaucyMahjongSource", current))
        {
            if (combo)
            {
                foreach (var (id, name) in sources)
                {
                    if (ImGui.Selectable($"{name}###SaucyMahjongSource{id}", id == MahjongCfg.Source))
                    {
                        MahjongCfg.Source = id;
                        C.Save();
                    }
                }
            }
        }

        var count = Math.Max(1, MahjongCfg.MatchCount);
        ImGui.SetNextItemWidth(120 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt($"{GamesStrings.MatchesToPlay}###SaucyMahjongCount", ref count, 1, 10))
        {
            MahjongCfg.MatchCount = Math.Max(1, count);
            C.Save();
        }

        ImGui.SameLine();
        var winsOnly = MahjongCfg.WinsOnly;
        if (ImGui.Checkbox($"{GamesStrings.CountWinsOnly}###SaucyMahjongWinsOnly", ref winsOnly))
        {
            MahjongCfg.WinsOnly = winsOnly;
            C.Save();
        }

        ImGuiComponents.HelpMarker(GamesStrings.OnlyFirstPlaceCountsTowardTheNumberOfMatches);

        if (!MahjongSession.IsEnabled)
        {
            return;
        }

        ImGui.TextDisabled(Loc.T(MahjongSession.Status));
        ImGui.TextDisabled(Loc.Format(MahjongCfg.WinsOnly ? GamesStrings.WinsLeftThisSessionX : GamesStrings.MatchesLeftThisSessionX,
            MahjongSession.RemainingMatches));
        if (C.ShowDebugUi && MahjongAutoPlay.LastDecision.Length > 0)
        {
            ImGui.TextColored(ImGuiColors.DalamudGrey, MahjongAutoPlay.LastDecision);
        }
    }
}
