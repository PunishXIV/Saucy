using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Lumina.Excel.Sheets;
using Saucy.ChocoboRacing;
using Saucy.Resources.Games;
using System;
using System.Collections.Generic;

namespace Saucy;

public partial class PluginUI
{
    private static readonly ChocoboRaceRoulette[] RaceRoulettes =
    [
        ChocoboRaceRoulette.RandomNpc,
        ChocoboRaceRoulette.SagoliiRoadNpc,
        ChocoboRaceRoulette.CostaDelSolNpc,
        ChocoboRaceRoulette.TranquilPathsNpc,
        ChocoboRaceRoulette.Random,
        ChocoboRaceRoulette.SagoliiRoad,
        ChocoboRaceRoulette.CostaDelSol,
        ChocoboRaceRoulette.TranquilPaths,
    ];

    private static readonly (uint Id, bool Header)[] RaceItemLayout =
    [
        (0, true), (1, false), (2, false), (3, false), (4, false),
        (1, true), (5, false), (6, false), (7, false), (11, false),
        (2, true), (8, false), (9, false), (10, false),
    ];

    private static ChocoboRacingSettings RaceCfg => C.ChocoboRacing;

    private static string BreedingTab => $"{GamesStrings.Breeding}###SaucyChocoboBreeding";

    private static void DrawChocoboPanel() =>
        SaucyWidgets.Tabs("###Chocobo",
            ($"{GamesStrings.Racing}###SaucyChocoboRacing", DrawChocoboRacingPanel),
            (BreedingTab, DrawChocoboBreedingPanel));

    private static void DrawChocoboRacingPanel()
    {
        SaucyTheme.DrawSection(GamesStrings.Options, null, DrawChocoboRacingOptions);
        SaucyTheme.DrawSection(GamesStrings.RaceSettings, null, DrawChocoboRaceSettings);
        SaucyTheme.DrawSection(GamesStrings.Pacing, null, DrawChocoboRacePacing);
        SaucyTheme.DrawSection(GamesStrings.Items, null, DrawChocoboRaceItems);
        SaucyTheme.DrawSection(GamesStrings.Abilities, null, DrawChocoboRaceAbilities);
        if (C.ShowDebugUi)
        {
            SaucyTheme.DrawSection("Debug", null, DrawChocoboRaceDebug);
        }
    }

    private static void DrawChocoboRaceDebug()
    {
        var overlay = RaceCfg.ShowSteeringOverlay;
        if (ImGui.Checkbox("Show steering overlay###SaucyRaceSteeringOverlay", ref overlay))
        {
            RaceCfg.ShowSteeringOverlay = overlay;
            C.Save();
        }

        ImGuiComponents.HelpMarker("Draws the lanes ahead, where the steering is heading, where the chocobo would stop if it let go now, and the panel or box it has picked. Only while the debug UI is on.");
    }

    private static string RouletteName(ChocoboRaceRoulette roulette) =>
        Svc.Data.GetExcelSheet<ContentRoulette>().GetRowOrDefault((uint)roulette)?.Name.ToString() is { Length: > 0 } name
            ? name
            : roulette.ToString();

    private static void DrawChocoboRacingOptions()
    {
        Widgets.ComboRow(GamesStrings.Track, RouletteName(RaceCfg.Roulette), static () =>
        {
            foreach (var roulette in RaceRoulettes)
            {
                if (ImGui.Selectable(RouletteName(roulette), roulette == RaceCfg.Roulette))
                {
                    RaceCfg.Roulette = roulette;
                    C.Save();
                }
            }
        });

        DrawRaceCount();
        var winsOnly = RaceCfg.WinsOnly;
        if (Widgets.CheckRow(GamesStrings.CountWinsOnly, ref winsOnly))
        {
            RaceCfg.WinsOnly = winsOnly;
            C.Save();
        }

        if (!ChocoboRacingSession.IsEnabled)
        {
            return;
        }

        ImGui.TextDisabled(Loc.T(ChocoboRacingSession.Status));
        ImGui.TextDisabled(RaceCfg.RankGoal > 0
            ? Loc.Format(GamesStrings.RaceUntilRankX, RaceCfg.RankGoal)
            : Loc.Format(RaceCfg.WinsOnly ? GamesStrings.WinsLeftThisSessionX : GamesStrings.RacesLeftThisSessionX, ChocoboRacingSession.RemainingRaces));
        if (ChocoboRaceDriver.IsPausedForManualInput)
        {
            SaucyTheme.TextWarning(Loc.Format(GamesStrings.ManualInputDetectedControlPausedX, ChocoboRaceDriver.ManualPauseSecondsLeft));
        }
    }

    private static void DrawRaceCount()
    {
        var count = Math.Max(1, RaceCfg.RaceCount);
        if (Widgets.NumberRow(GamesStrings.RacesToRun, ref count, 1, GoldSaucerRunSettingsUi.MaxCount))
        {
            RaceCfg.RaceCount = count;
            C.Save();
        }
    }

    private static void DrawChocoboRaceSettings()
    {
        var ping = RaceCfg.PingCorrection;
        var pingLabel = ping switch
        {
            0 => GamesStrings.Low,
            1 => GamesStrings.Medium,
            2 => GamesStrings.High,
            3 => "Starlink",
            4 => "ISS",
            5 => "Voyager 1",
            _ => ping.ToString()
        };
        if (Widgets.NumberRow(GamesStrings.LatencyCompensation, ref ping, 0, 5, format: pingLabel, help: GamesStrings.LatencyCompensationHelp))
        {
            RaceCfg.PingCorrection = ping;
            C.Save();
        }

        var cooldown = RaceCfg.CooldownSeconds;
        if (Widgets.NumberRow(GamesStrings.CooldownBetweenRacesSeconds, ref cooldown, 1, 60))
        {
            RaceCfg.CooldownSeconds = cooldown;
            C.Save();
        }

        var freeLane = RaceCfg.FreeLane;
        if (Widgets.CheckRow(GamesStrings.NoPreferredLane, ref freeLane))
        {
            RaceCfg.FreeLane = freeLane;
            C.Save();
        }

        if (RaceCfg.FreeLane)
        {
            return;
        }

        var min = RaceCfg.PreferredLaneMin;
        var max = RaceCfg.PreferredLaneMax;
        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderInt("###SaucyRaceLaneMin", ref min, 1, 8))
        {
            RaceCfg.PreferredLaneMin = Math.Min(min, RaceCfg.PreferredLaneMax);
            C.Save();
        }

        ImGui.SameLine();
        ImGui.TextUnformatted("-");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderInt($"{GamesStrings.PreferredLanes}###SaucyRaceLaneMax", ref max, 1, 8))
        {
            RaceCfg.PreferredLaneMax = Math.Max(max, RaceCfg.PreferredLaneMin);
            C.Save();
        }

        Widgets.HelpMarker(GamesStrings.SaucyTriesToStayInOrBetweenTheseLanes);

    }

    private static void DrawChocoboRacePacing()
    {
        var finalSprint = RaceCfg.FinalSprintPercent;
        if (Widgets.NumberRow(GamesStrings.FinalSprintFrom, ref finalSprint, 0, 100, format: "%d%%", help: GamesStrings.FinalSprintFromHelp))
        {
            RaceCfg.FinalSprintPercent = finalSprint;
            C.Save();
        }
    }

    private static void DrawChocoboRaceAbilities()
    {
        var useAbilities = RaceCfg.UseAbilities;
        if (Widgets.SwitchRow(GamesStrings.UseAbilities, ref useAbilities, GamesStrings.SaucyUsesTheEnabledAbilitiesWhenTheyHelp))
        {
            RaceCfg.UseAbilities = useAbilities;
            C.Save();
        }

        if (!RaceCfg.UseAbilities)
        {
            return;
        }

        using (ImRaii.Disabled(RaceCfg.ExcludedAbilities.Contains(ChocoboRaceDriver.SuperSprintAbility)))
        {
            var sprintAtStart = RaceCfg.SuperSprintAtStart;
            var superSprint = Svc.Data.GetExcelSheet<ChocoboRaceAbility>().GetRow(ChocoboRaceDriver.SuperSprintAbility).Name.ToString();
            if (Widgets.CheckRow(Loc.Format(GamesStrings.UseXAtTheStart, superSprint), ref sprintAtStart, GamesStrings.UseXAtTheStartHelp))
            {
                RaceCfg.SuperSprintAtStart = sprintAtStart;
                C.Save();
            }
        }

        using var table = ImRaii.Table("###SaucyRaceAbilities", 3);
        if (!table)
        {
            return;
        }

        foreach (var (name, ids, description) in abilityFamilies ??= BuildAbilityFamilies())
        {
            ImGui.TableNextColumn();
            using var id = ImRaii.PushId((int)ids[0]);
            var enabled = !ids.Exists(RaceCfg.ExcludedAbilities.Contains);
            if (Widgets.Check(name, ref enabled))
            {
                RaceCfg.ExcludedAbilities.RemoveAll(ids.Contains);
                if (!enabled)
                {
                    RaceCfg.ExcludedAbilities.AddRange(ids);
                }

                C.Save();
            }

            if (description.Length > 0 && ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(description);
            }
        }
    }

    private static List<(string Name, List<uint> Ids, string Description)>? abilityFamilies;

    private static List<(string Name, List<uint> Ids, string Description)> BuildAbilityFamilies()
    {
        var families = new List<(string Name, List<uint> Ids, string Description)>();
        foreach (var row in Svc.Data.GetExcelSheet<ChocoboRaceAbility>())
        {
            var name = row.Name.ToString();
            if (name.Length == 0 || !ChocoboRaceTrack.IsActiveAbility(row.RowId))
            {
                continue;
            }

            if (families.Count > 0 && name.StartsWith(families[^1].Name, StringComparison.Ordinal))
            {
                families[^1].Ids.Add(row.RowId);
            }
            else
            {
                families.Add((name, [row.RowId], row.Description.ToString()));
            }
        }

        return families;
    }

    private static void DrawChocoboRaceItems()
    {
        SaucyTheme.TextDisabledWrapped(GamesStrings.SaucyUsesTheEnabledItemsWhenTheyHelp);
        var sheet = Svc.Data.GetExcelSheet<ChocoboRaceItem>();
        using var table = ImRaii.Table("###SaucyRaceItems", 3);
        if (!table)
        {
            return;
        }

        foreach (var (id, header) in RaceItemLayout)
        {
            if (header)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.Spacing();
                ImGui.TextColored(SaucyTheme.SectionTitle, id switch
                {
                    0 => GamesStrings.SelfBuffs,
                    1 => GamesStrings.OffensiveItems,
                    _ => GamesStrings.RareItems
                });
                ImGui.TableNextRow();
                continue;
            }

            ImGui.TableNextColumn();
            var row = sheet.GetRowOrDefault(id);
            var name = row?.Name.ToString() is { Length: > 0 } n ? n : id.ToString();
            using var itemId = ImRaii.PushId((int)id);
            var enabled = !RaceCfg.ExcludedItems.Contains(id);
            if (Widgets.Check(name, ref enabled))
            {
                if (enabled)
                {
                    RaceCfg.ExcludedItems.Remove(id);
                }
                else
                {
                    RaceCfg.ExcludedItems.Add(id);
                }

                C.Save();
            }

            if (row?.Description.ToString() is { Length: > 0 } description && ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(description);
            }
        }
    }
}
