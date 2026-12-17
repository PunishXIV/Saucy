using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Saucy.Resources.Dependencies;
using Saucy.Resources.Games;
using Saucy.Resources.Triad;
using System;
using System.Collections.Generic;
namespace Saucy;

public unsafe partial class PluginUI
{
    private static void DrawGateRunnerPanel()
    {
        SaucyTheme.DrawCard(GamesStrings.Options, null, DrawGateRunnerPanelBody);
        SaucyTheme.DrawCard(TriadStrings.Dependencies, null, DrawGateRunnerDependencies);
    }

    private static void DrawGateRunnerDependencies() =>
        PluginDependenciesUi.Draw(
            GamesStrings.MappingTheRealmAndVnavmeshAreRequiredBossModAndAutoRetainerAreOpt,
            [
                PluginDependenciesUi.MappingTheRealmPlugin(
                    GamesStrings.RequiredTravelsToTheGATEsAndToTheCuffACurAndOutOnALimbMachin),
                PluginDependenciesUi.Vnavmesh(
                    GamesStrings.RequiredFindsTheWalkingPathsMappingTheRealmUsesAndWalksToTheSafe),
                PluginDependenciesUi.BossModPlugin(
                    GamesStrings.OptionalDodgesTheHazardsInSliceIsRight),
                PluginDependenciesUi.AutoRetainerPlugin(
                    DependenciesStrings.CollectsAndReassignsRetainerVenturesSaucyEnablesItAtTheBellA)
            ]);

    private static void DrawGateRunnerPanelBody()
    {
        ImGui.TextWrapped(GamesStrings.CyclesThroughEnabledGATEsAirForceOneSliceIsRightAndAnyWayThe);

        DrawBetweenGatesList();

        var bellTrips = C.GoldSaucerGates.RetainerBellTrips;
        if (ImGui.Checkbox($"{GamesStrings.VisitASummoningBellBetweenGATEsWhenRetainersAreReady}###SaucyGateRunnerBell", ref bellTrips))
        {
            C.GoldSaucerGates.RetainerBellTrips = bellTrips;
            C.Save();
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(GamesStrings.BellTripHelp);

        if (C.ShowDebugUi)
        {
            var sellSpare = C.SellSpareTriadCards;
            if (ImGui.Checkbox($"{TriadStrings.OpenCardPacksAndSellSpareCards}###SaucyGateRunnerSpareCards", ref sellSpare))
            {
                C.SellSpareTriadCards = sellSpare;
                C.Save();
            }

            ImGui.SameLine();
            ImGuiComponents.HelpMarker(TriadStrings.OpenCardPacksAndSellSpareCardsHelp);
        }

        var joinTournaments = C.GoldSaucerGates.JoinOpenTournaments;
        if (ImGui.Checkbox($"{GamesStrings.JoinOpenTournaments}###SaucyGateRunnerTournaments", ref joinTournaments))
        {
            C.GoldSaucerGates.JoinOpenTournaments = joinTournaments;
            C.Save();
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(GamesStrings.JoinOpenTournamentsHelp);

        if (GoldSaucerGateRunner.IsRunning)
        {
            var stopAfter = GoldSaucerGateRunner.StopAfterCurrent;
            if (ImGui.Checkbox($"{GamesStrings.StopAfterCurrentTask}###SaucyGateRunnerStopAfter", ref stopAfter))
            {
                GoldSaucerGateRunner.StopAfterCurrent = stopAfter;
            }

            ImGui.SameLine();
            ImGuiComponents.HelpMarker(GamesStrings.StopAfterCurrentTaskHelp);
        }

        ImGui.TextDisabled(GoldSaucerGateRunner.Status);
    }

    private static void DrawBetweenGatesList()
    {
        ImGui.Spacing();
        ImGui.TextUnformatted(GamesStrings.GamesBetweenGATEs);
        ImGui.SameLine();
        ImGuiComponents.HelpMarker(GamesStrings.GamesBetweenGATEsHelp);

        var entries = C.GoldSaucerGates.BetweenGatesGames;
        if (entries.Count == 0)
        {
            ImGui.TextDisabled(GamesStrings.NoGamesSaucyWaitsBetweenGATEs);
        }

        for (var i = 0; i < entries.Count; i++)
        {
            ImGui.PushID(i);
            var changed = DrawBetweenGatesEntry(entries, i);
            ImGui.PopID();
            if (changed)
            {
                C.Save();
                break;
            }
        }

        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        if (ImGui.BeginCombo("###SaucyGateRunnerAdd", GamesStrings.AddAGame))
        {
            foreach (var game in Enum.GetValues<BetweenGatesActivity>())
            {
                if (game != BetweenGatesActivity.Idle && ImGui.Selectable($"{BetweenGatesList.GetName(game)}###SaucyGateRunnerAdd{game}"))
                {
                    entries.Add(new() { Game = game });
                    C.Save();
                }
            }

            ImGui.EndCombo();
        }

        ImGui.Spacing();
    }

    private static bool DrawBetweenGatesEntry(List<BetweenGatesEntry> entries, int index)
    {
        var entry = entries[index];
        using (ImRaii.Disabled(index == 0))
        {
            if (ImGuiComponents.IconButton("Up", FontAwesomeIcon.ArrowUp))
            {
                (entries[index - 1], entries[index]) = (entry, entries[index - 1]);
                return true;
            }
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(index == entries.Count - 1))
        {
            if (ImGuiComponents.IconButton("Down", FontAwesomeIcon.ArrowDown))
            {
                (entries[index + 1], entries[index]) = (entry, entries[index + 1]);
                return true;
            }
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButton("Remove", FontAwesomeIcon.Trash))
        {
            entries.RemoveAt(index);
            return true;
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted($"{index + 1}. {BetweenGatesList.GetName(entry.Game)}");
        var help = entry.Game switch
        {
            BetweenGatesActivity.ChocoboRacing => GamesStrings.ChocoboRacingBetweenGATEsHelp,
            BetweenGatesActivity.ChocoboBreeding => GamesStrings.ChocoboBreedingBetweenGATEsHelp,
            BetweenGatesActivity.Mahjong => GamesStrings.DomanMahjongBetweenGATEsHelp,
            BetweenGatesActivity.MiniCactpot => GamesStrings.MiniCactpotBetweenGATEsHelp,
            BetweenGatesActivity.JumboCactpot => GamesStrings.JumboCactpotBetweenGATEsHelp,
            _ => null
        };
        if (help != null)
        {
            ImGui.SameLine();
            ImGuiComponents.HelpMarker(help);
        }

        if (GoldSaucerGateRunner.IsRunning)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(BetweenGatesList.Describe(entry));
        }

        if (BetweenGatesList.IsCactpot(entry) || entry.Game == BetweenGatesActivity.ChocoboBreeding)
        {
            return false;
        }

        ImGui.Indent();
        var changed = entry.Game == BetweenGatesActivity.TripleTriad && DrawTriadOpponent(entry);
        changed |= DrawGoal(GamesStrings.GoalZeroMeansNoLimit, entry.Goal, 9999, value => entry.Goal = value);
        if (entry.Game == BetweenGatesActivity.ChocoboRacing)
        {
            ImGui.SameLine();
            changed |= DrawGoal(GamesStrings.StopAtRankZeroMeansOff, entry.RankGoal, ChocoboBreeding.ChocoboBreedingPlan.MaxRank, value => entry.RankGoal = value);
        }

        ImGui.Unindent();
        return changed;
    }

    private static bool DrawGoal(string label, int value, int max, Action<int> set)
    {
        ImGui.SetNextItemWidth(GoldSaucerRunSettingsUi.CompactCountInputWidth * ImGuiHelpers.GlobalScale);
        if (!ImGui.InputInt(label, ref value))
        {
            return false;
        }

        set(Math.Clamp(value, 0, max));
        return true;
    }

    private static bool DrawTriadOpponent(BetweenGatesEntry entry)
    {
        var changed = false;
        var chosen = BetweenGatesList.FindTriadNpc(entry);
        ImGui.SetNextItemWidth(260 * ImGuiHelpers.GlobalScale);
        if (ImGui.BeginCombo("###Opponent", GetTriadNpcName(chosen) ?? GamesStrings.ChooseAnOpponent))
        {
            foreach (var npc in BetweenGatesList.GetTriadNpcs())
            {
                if (ImGui.Selectable($"{GetTriadNpcName(npc)}###{npc.triadId}", npc == chosen))
                {
                    entry.TriadId = npc.triadId;
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        var untilAllCards = entry.UntilAllCards;
        if (ImGui.Checkbox(GamesStrings.UntilIOwnAllOfTheirCards, ref untilAllCards))
        {
            entry.UntilAllCards = untilAllCards;
            changed = true;
        }

        return changed;
    }

    private static string? GetTriadNpcName(GameNpcInfo? npc) =>
        npc == null ? null : TriadNpcDB.Get().FindByID(npc.npcId)?.Name;
}
