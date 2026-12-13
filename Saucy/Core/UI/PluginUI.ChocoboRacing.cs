using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using ECommons.ImGuiMethods;
using Lumina.Excel.Sheets;
using Saucy.ChocoboRacing;
using Saucy.Resources.Games;
using System;
using System.Collections.Generic;

namespace Saucy;

public unsafe partial class PluginUI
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

    private static void DrawChocoboPanel()
    {
        if (C.ShowDebugUi)
        {
            ImGuiEx.EzTabBar("###Chocobo",
                ($"{GamesStrings.Racing}###SaucyChocoboRacing", DrawChocoboRacingPanel, null, false),
                ($"{GamesStrings.Breeding}###SaucyChocoboBreeding", DrawChocoboBreedingPanel, null, false));
        }
        else
        {
            DrawChocoboRacingPanel();
        }
    }

    private static void DrawChocoboRacingPanel()
    {
        SaucyTheme.DrawCard(GamesStrings.Options, null, DrawChocoboRacingOptions);
        SaucyTheme.DrawCard(GamesStrings.RaceSettings, null, DrawChocoboRaceSettings);
        SaucyTheme.DrawCard(GamesStrings.Pacing, null, DrawChocoboRacePacing);
        SaucyTheme.DrawCard(GamesStrings.Items, null, DrawChocoboRaceItems);
        SaucyTheme.DrawCard(GamesStrings.Abilities, null, DrawChocoboRaceAbilities);
        if (C.ShowDebugUi)
        {
            SaucyTheme.DrawCard("Debug", null, DrawChocoboRaceDebug);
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
        ImGui.SetNextItemWidth(250 * ImGuiHelpers.GlobalScale);
        using (var combo = ImRaii.Combo($"{GamesStrings.Track}###SaucyRaceTrack", RouletteName(RaceCfg.Roulette)))
        {
            if (combo)
            {
                foreach (var roulette in RaceRoulettes)
                {
                    if (ImGui.Selectable(RouletteName(roulette), roulette == RaceCfg.Roulette))
                    {
                        RaceCfg.Roulette = roulette;
                        C.Save();
                    }
                }
            }
        }

        var count = Math.Max(1, RaceCfg.RaceCount);
        ImGui.SetNextItemWidth(120 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt($"{GamesStrings.RacesToRun}###SaucyRaceCount", ref count, 1, 10))
        {
            RaceCfg.RaceCount = Math.Max(1, count);
            C.Save();
        }

        ImGui.SameLine();
        var winsOnly = RaceCfg.WinsOnly;
        if (ImGui.Checkbox($"{GamesStrings.CountWinsOnly}###SaucyRaceWinsOnly", ref winsOnly))
        {
            RaceCfg.WinsOnly = winsOnly;
            C.Save();
        }

        ImGuiComponents.HelpMarker(GamesStrings.OnlyWinsCountTowardTheNumberOfRaces);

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
            ImGui.TextColored(ImGuiColors.DalamudYellow, Loc.Format(GamesStrings.ManualInputDetectedControlPausedX, ChocoboRaceDriver.ManualPauseSecondsLeft));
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
        ImGui.SetNextItemWidth(150 * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderInt($"{GamesStrings.LatencyCompensation}###SaucyRacePing", ref ping, 0, 5, pingLabel))
        {
            RaceCfg.PingCorrection = ping;
            C.Save();
        }

        ImGuiComponents.HelpMarker(GamesStrings.LatencyCompensationHelp);

        var cooldown = RaceCfg.CooldownSeconds;
        ImGui.SetNextItemWidth(150 * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderInt($"{GamesStrings.CooldownBetweenRacesSeconds}###SaucyRaceCooldown", ref cooldown, 1, 60))
        {
            RaceCfg.CooldownSeconds = cooldown;
            C.Save();
        }

        var freeLane = RaceCfg.FreeLane;
        if (ImGui.Checkbox($"{GamesStrings.NoPreferredLane}###SaucyRaceFreeLane", ref freeLane))
        {
            RaceCfg.FreeLane = freeLane;
            C.Save();
        }

        ImGuiComponents.HelpMarker(GamesStrings.SaucyWontTryToKeepAnyParticularLane);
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

        ImGuiComponents.HelpMarker(GamesStrings.SaucyTriesToStayInOrBetweenTheseLanes);

    }

    private static void DrawChocoboRacePacing()
    {
        var finalSprint = RaceCfg.FinalSprintPercent;
        ImGui.SetNextItemWidth(150 * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderInt($"{GamesStrings.FinalSprintFrom}###SaucyRaceFinalSprint", ref finalSprint, 0, 100, "%d%%"))
        {
            RaceCfg.FinalSprintPercent = finalSprint;
            C.Save();
        }

        ImGuiComponents.HelpMarker(GamesStrings.FinalSprintFromHelp);

        var lathered = RaceCfg.EaseWhenLathered;
        if (ImGui.Checkbox($"{GamesStrings.EaseOffWhenLathered}###SaucyRaceLathered", ref lathered))
        {
            RaceCfg.EaseWhenLathered = lathered;
            C.Save();
        }

        ImGuiComponents.HelpMarker(GamesStrings.EaseOffWhenLatheredHelp);
    }

    private static void DrawChocoboRaceAbilities()
    {
        var useAbilities = RaceCfg.UseAbilities;
        if (ImGui.Checkbox($"{GamesStrings.UseAbilities}###SaucyRaceUseAbilities", ref useAbilities))
        {
            RaceCfg.UseAbilities = useAbilities;
            C.Save();
        }

        ImGuiComponents.HelpMarker(GamesStrings.SaucyUsesTheEnabledAbilitiesWhenTheyHelp);
        if (!RaceCfg.UseAbilities)
        {
            return;
        }

        using var table = ImRaii.Table("###SaucyRaceAbilities", 3);
        if (!table)
        {
            return;
        }

        foreach (var (name, ids, description) in abilityFamilies ??= BuildAbilityFamilies())
        {
            ImGui.TableNextColumn();
            var enabled = !ids.Exists(RaceCfg.ExcludedAbilities.Contains);
            if (ImGui.Checkbox($"{name}###SaucyRaceAbility{ids[0]}", ref enabled))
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
            var enabled = !RaceCfg.ExcludedItems.Contains(id);
            if (ImGui.Checkbox($"{name}###SaucyRaceItem{id}", ref enabled))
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
