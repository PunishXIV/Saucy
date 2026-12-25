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
        SaucyTheme.DrawSection(GamesStrings.Options, null, DrawGateRunnerPanelBody);
        SaucyTheme.DrawSection(TriadStrings.Dependencies, null, DrawGateRunnerDependencies);
    }

    private static void DrawGateRunnerDependencies() =>
        PluginDependenciesUi.Draw(
            GamesStrings.MappingTheRealmIsRequiredBossModAndAutoRetainerAreOptional,
            [
                PluginDependenciesUi.MappingTheRealmPlugin(
                    GamesStrings.RequiredTravelsToTheGATEsAndToTheCuffACurAndOutOnALimbMachin),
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
        if (Widgets.SwitchRow(GamesStrings.VisitASummoningBellBetweenGATEsWhenRetainersAreReady, ref bellTrips, GamesStrings.BellTripHelp))
        {
            C.GoldSaucerGates.RetainerBellTrips = bellTrips;
            C.Save();
        }

        var sellSpare = C.SellSpareTriadCards;
        if (Widgets.SwitchRow(TriadStrings.OpenCardPacksAndSellSpareCards, ref sellSpare, TriadStrings.OpenCardPacksAndSellSpareCardsHelp))
        {
            C.SellSpareTriadCards = sellSpare;
            C.Save();
        }

        var joinTournaments = C.GoldSaucerGates.JoinOpenTournaments;
        if (Widgets.SwitchRow(GamesStrings.JoinOpenTournaments, ref joinTournaments, GamesStrings.JoinOpenTournamentsHelp))
        {
            C.GoldSaucerGates.JoinOpenTournaments = joinTournaments;
            C.Save();
        }

        if (C.ShowDebugUi)
        {
            var useVipCards = C.GoldSaucerGates.UseVipCards;
            if (Widgets.SwitchRow(GamesStrings.UseVipCards, ref useVipCards, GamesStrings.UseVipCardsHelp))
            {
                C.GoldSaucerGates.UseVipCards = useVipCards;
                C.Save();
            }
        }

        if (GoldSaucerGateRunner.IsRunning)
        {
            var stopAfter = GoldSaucerGateRunner.StopAfterCurrent;
            if (Widgets.CheckRow(GamesStrings.StopAfterCurrentTask, ref stopAfter, GamesStrings.StopAfterCurrentTaskHelp))
            {
                GoldSaucerGateRunner.StopAfterCurrent = stopAfter;
            }
        }

        ImGui.TextDisabled(GoldSaucerGateRunner.Status);
    }

    private static void DrawBetweenGatesList()
    {
        ImGui.Spacing();
        ImGui.TextUnformatted(GamesStrings.GamesBetweenGATEs);
        Widgets.HelpMarker(GamesStrings.GamesBetweenGATEsHelp);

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
            Widgets.HelpMarker(help);
        }

        if (GoldSaucerGateRunner.IsRunning)
        {
            ImGui.SameLine();
            ImGui.PushTextWrapPos(0f);
            ImGui.TextDisabled(BetweenGatesList.Describe(entry));
            ImGui.PopTextWrapPos();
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
        if (Widgets.CheckRow(GamesStrings.UntilIOwnAllOfTheirCards, ref untilAllCards))
        {
            entry.UntilAllCards = untilAllCards;
            changed = true;
        }

        return changed;
    }

    private static string? GetTriadNpcName(GameNpcInfo? npc) =>
        npc == null ? null : TriadNpcDB.Get().FindByID(npc.npcId)?.Name;
}
