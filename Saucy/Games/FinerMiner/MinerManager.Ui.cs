using Saucy.Resources.Games;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using ECommons.Automation.UIInput;
using ECommons.ImGuiMethods;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Saucy.Framework;
using Saucy.OutOnALimb;
using System;
using System.Linq;
using static ECommons.GenericHelpers;
namespace Saucy.FinerMiner;

public unsafe partial class MinerManager
{
    public void SetEnabled(bool enabled)
    {
        if (enabled && !IsAnyMinerMachineInRange())
        {
            DuoLog.Warning(GamesStrings.NoFinerMinerMachineNearbyMoveCloserToTheMachine);
            return;
        }

        RoundsWonThisGame = 0;
        ToggleModule(enabled);
        C.Save();
    }

    public void DrawSettings()
    {
        var save = false;

        GoldSaucerRunSettingsUi.Draw(
            GoldSaucerArcadeMachine.Miner,
            GamesStrings.RunsAutomaticallyWhenEnabledAtTheFinerMinerMachine);

        SaucyTheme.DrawCard(GamesStrings.Options, null, () =>
        {
            ImGui.Checkbox(GamesStrings.StopAtNextDoubleDown, ref Exit);
            SaucyTheme.TextDisabledWrapped(GamesStrings.CashesOutAtTheNextDoubleDownAndDisablesAutomationAfterTheRew);
            SaucyTheme.TextDisabledWrapped(GamesStrings.DutyFinderReadyAlsoCashesOutButLeavesAutomationEnabled);
        });

        SaucyTheme.DrawCard(GamesStrings.Tuning, null, () =>
        {
            ImGui.SetNextItemWidth(120f);
            save |= DrawDifficultyCombo();
            SaucyTheme.TextWarningWrapped(
                GamesStrings.ThisGameIsHarderThanOutOnALimbSoFailingIsMoreLikelyItRunsUnt);

            ImGui.SetNextItemWidth(120f);
            save |= ImGui.DragInt(GamesStrings.Step, ref Cfg.Step, 0.05f);
            ImGui.SameLine();
            if (ImGui.Button($"{GamesStrings.Default}###SaucyMinerStepDefault"))
            {
                Cfg.Step = new MinerConfig().Step;
                save = true;
            }

            ImGui.SameLine();
            ImGuiComponents.HelpMarker(
                GamesStrings.HowWideTheHitZoneIsAssumedToBeAMissRulesOutHalfThisMuchOnEac);

            ImGui.SetNextItemWidth(120f);
            Cfg.MaxRoundsPerGame = Math.Max(1, Cfg.MaxRoundsPerGame);
            if (ImGui.DragInt(GamesStrings.CashOutAfterRounds, ref Cfg.MaxRoundsPerGame, 0.05f, 1, 99))
            {
                Cfg.MaxRoundsPerGame = Math.Max(1, Cfg.MaxRoundsPerGame);
                save = true;
            }

            ImGui.SameLine();
            ImGuiComponents.HelpMarker(
                GamesStrings.DoublesDownUntilThisManyRoundsHaveBeenWonInOneGameThenTakesT);
        });

        if (save)
        {
            C.Save();
        }
    }

    private static string DifficultyLabel(LimbDifficulty difficulty) =>
        difficulty switch
        {
            LimbDifficulty.Titan => GamesStrings.Titan,
            LimbDifficulty.Morbol => GamesStrings.Morbol,
            LimbDifficulty.Cactuar => GamesStrings.Cactuar,
            var _ => difficulty.ToString()
        };

    private bool DrawDifficultyCombo()
    {
        using var combo = ImRaii.Combo(
            $"{GamesStrings.Difficulty}###SaucyMinerDifficulty",
            DifficultyLabel(Cfg.Difficulty));
        if (!combo)
        {
            return false;
        }

        var changed = false;
        foreach (var difficulty in Enum.GetValues<LimbDifficulty>())
        {
            if (ImGui.Selectable(
                    $"{DifficultyLabel(difficulty)}###SaucyMinerDifficulty{difficulty}",
                    Cfg.Difficulty == difficulty))
            {
                Cfg.Difficulty = difficulty;
                changed = true;
            }
        }

        return changed;
    }

    public void DrawDebug()
    {
        {
            if (TryGetAddonByName<AtkUnitBase>("MiniGameAimg", out var addon) && IsAddonReady(addon))
            {
                if (IsInTargetZone(addon))
                {
                    ImGuiEx.Text("Cursor in target zone");
                }
            }
        }
        {
            if (TryGetAddonByName<AtkUnitBase>(FinerMinerInfo.AddonName, out var addon) && IsAddonReady(addon))
            {
                var button = addon->GetComponentButtonById(FinerMinerInfo.NodeIds.SwingButton);
                var cursor = GetCursor();
                ImGuiEx.Text($"Cursor: {cursor}");
                ImGui.Checkbox("Only request", ref OnlyRequest);
                ImGui.SetNextItemWidth(100f);
                ImGui.InputInt("Request input", ref RequestInput);
                ImGui.SameLine();
                if (ImGui.Button("Request"))
                {
                    Request = RequestInput;
                }

                ImGui.SameLine();
                if (ImGui.Button("Reset"))
                {
                    Request = null;
                }

                ImGuiEx.Text($"Button enabled: {button->IsEnabled}");
                {
                    var na = AtkStage.Instance()->GetNumberArrayData(NumberArrayType.GoldSaucerArcadeMachine);
                    if (na != null)
                    {
                        var parts = new string[8];
                        for (var i = 0; i < 8; i++)
                        {
                            parts[i] = $"[{i}]={na->IntArray[i]}";
                        }
                        ImGuiEx.Text($"NumberArray.GoldSaucerArcadeMachine: {string.Join(", ", parts)}");
                    }
                }
                ImGuiEx.Text($"Health: {GetHealth(addon)}");
                ImGuiEx.Text($"Hit pending: {GetHitPending(addon)}");
                ImGuiEx.Text($"Pending: {PendingCursor}, previous health: {PreviousHealth}");
                if (ImGui.Button("Click"))
                {
                    if (button->IsEnabled)
                    {
                        PendingCursor = cursor;
                        PreviousHealth = GetHealth(addon);
                        button->ClickAddonButton(addon);
                    }
                }

                ImGuiEx.Text($"Next: {Next}, miss radius: {MissRadius:F1}");
                ImGuiEx.Text($"Positions left: {GetCandidates(MissRadius).Count(x => x)}");
                ImGuiEx.Text($"Results:\n{Results.Select(x => $"{x.Position}={x.Power}").Print("\n")}");
            }
        }
        {
            if (SelectStringHelper.TryGetArcadeMenu(out var startMenu))
            {
                var entryCount = SelectStringHelper.TryGetArcadeMenuEntryCount(startMenu, out var count) ? count : -1;
                ImGuiEx.Text(
                    $"SelectString arcade yes/no={SelectStringHelper.IsArcadeYesnoMenu(startMenu)} entries={entryCount}");
            }

            ImGuiEx.Text($"Play X: {GoldSaucerArcadeRunSession.PlayXTimes(Machine)}");
            ImGuiEx.Text($"Interact pending: {ArcadeMachineSession.IsInteractPending(Machine)}");
            if (ArcadeMachineSession.GetInteractPendingAge(Machine) is { } interactAge)
            {
                ImGuiEx.Text($"Interact pending age: {interactAge.TotalSeconds:F1}s");
            }
            ImGuiEx.Text($"Pending shutdown: {ArcadeMachineSession.IsPendingShutdown(Machine)}");
            ImGuiEx.Text($"Playing final round: {ArcadeMachineSession.IsPlayingFinalRound(Machine)}");
            ImGuiEx.Text($"Remaining: {GoldSaucerArcadeRunSession.GetRemaining(Machine)}");
            ImGuiEx.Text($"Stop at double down (Exit): {Exit}");
            ImGuiEx.Text($"Rounds won this game: {RoundsWonThisGame} / limit {Cfg.MaxRoundsPerGame}");
            ImGuiEx.Text($"Can automate yesno: {CanAutomateMinerYesno()}");
            ImGuiEx.Text($"Duty finder defer: {GoldSaucerArcadeRunSession.IsStopForDutyFinder(Machine)}");
            if (SelectYesnoHelper.TryGetVisible(out var yesno))
            {
                var isDoubleDown = SelectYesnoHelper.IsArcadeDoubleDownYesno(yesno);
                ImGuiEx.Text($"SelectYesno visible — double-down={isDoubleDown}");
            }
            else
            {
                ImGuiEx.Text("SelectYesno: not visible");
            }
        }
    }
}
