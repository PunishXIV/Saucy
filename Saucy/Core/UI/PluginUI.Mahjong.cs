using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;
using Saucy.Mahjong;
using Saucy.Resources.Games;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Saucy;

public partial class PluginUI
{
    private static List<(uint Id, string Name)>? mahjongSources;

    private static MahjongSettings MahjongCfg => C.Mahjong;

    private static void DrawMahjongPanel() => SaucyTheme.DrawSection(GamesStrings.Options, null, DrawMahjongOptions);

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
        Widgets.ComboRow(GamesStrings.MahjongTableOrMatch, current, () =>
        {
            foreach (var (id, name) in sources)
            {
                if (ImGui.Selectable($"{name}###SaucyMahjongSource{id}", id == MahjongCfg.Source))
                {
                    MahjongCfg.Source = id;
                    C.Save();
                }
            }
        });

        var byTime = MahjongCfg.StopByTime;
        if (Widgets.CheckRow(GamesStrings.PlayForASetTime, ref byTime, GamesStrings.PlayForASetTimeHelp))
        {
            MahjongCfg.StopByTime = byTime;
            C.Save();
        }

        DrawMahjongAmount();
        var winsOnly = MahjongCfg.WinsOnly;
        if (!byTime && Widgets.CheckRow(GamesStrings.CountWinsOnly, ref winsOnly, GamesStrings.OnlyFirstPlaceCountsTowardTheNumberOfMatches))
        {
            MahjongCfg.WinsOnly = winsOnly;
            C.Save();
        }

        var resetLow = MahjongCfg.ResetLowRating;
        if (C.ShowDebugUi && Widgets.SwitchRow(GamesStrings.ResetLowRating, ref resetLow, GamesStrings.ResetLowRatingHelp))
        {
            MahjongCfg.ResetLowRating = resetLow;
            C.Save();
        }

        if (!MahjongSession.IsEnabled)
        {
            return;
        }

        ImGui.TextDisabled(Loc.T(MahjongSession.Status));
        ImGui.TextDisabled(MahjongCfg.StopByTime
            ? Loc.Format(GamesStrings.MinutesLeftThisSessionX, MahjongSession.MinutesLeft)
            : Loc.Format(MahjongCfg.WinsOnly ? GamesStrings.WinsLeftThisSessionX : GamesStrings.MatchesLeftThisSessionX, MahjongSession.RemainingMatches));
        if (C.ShowDebugUi && MahjongAutoPlay.LastDecision.Length > 0)
        {
            SaucyTheme.TextMuted(MahjongAutoPlay.LastDecision);
        }
    }

    private static void DrawMahjongAmount()
    {
        if (MahjongCfg.StopByTime)
        {
            var minutes = Math.Max(1, MahjongCfg.MinutesToPlay);
            if (Widgets.NumberRow(GamesStrings.MinutesToPlay, ref minutes, 1, 24 * 60, 10))
            {
                MahjongCfg.MinutesToPlay = minutes;
                C.Save();
            }

            return;
        }

        var count = Math.Max(1, MahjongCfg.MatchCount);
        if (Widgets.NumberRow(GamesStrings.MatchesToPlay, ref count, 1, GoldSaucerRunSettingsUi.MaxCount))
        {
            MahjongCfg.MatchCount = count;
            C.Save();
        }
    }
}
