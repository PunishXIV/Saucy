using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using ECommons.Automation.UIInput;
using ECommons.ImGuiMethods;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Saucy.Framework;
using Saucy.Resources.Games;
using System;
using System.Linq;
using static ECommons.GenericHelpers;
namespace Saucy.OutOnALimb;

public unsafe partial class LimbManager
{
    public void SetEnabled(bool enabled)
    {
        if (enabled && !IsAnyLimbMachineInRange())
        {
            DuoLog.Warning(GamesStrings.NoOutOnALimbMachineNearbyMoveCloserToTheMachine);
            return;
        }

        ToggleModule(enabled);
        C.Save();
    }

    public void DrawSettings()
    {
        var save = false;

        GoldSaucerRunSettingsUi.Draw(
            GoldSaucerArcadeMachine.Limb,
            GamesStrings.RunsAutomaticallyWhenEnabledAtTheOutOnALimbMachine);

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

            ImGui.SetNextItemWidth(120f);
            save |= ImGui.DragInt(GamesStrings.Step, ref Cfg.Step, 0.05f, 1, 100);
            ImGui.SameLine();
            if (ImGui.Button($"{GamesStrings.Default}###SaucyLimbStepDefault"))
            {
                Cfg.Step = new LimbConfig().Step;
                save = true;
            }

            ImGui.SameLine();
            ImGuiComponents.HelpMarker(
                GamesStrings.SpacingOfTheFirstSwingsWhenSearchingForTheSweetSpotAfterAClo);

            ImGui.SetNextItemWidth(120f);
            save |= ImGui.DragInt(GamesStrings.MinSecondsForAnotherRound, ref Cfg.MinSecondsForAnotherRound, 0.5f);
            ImGui.SameLine();
            ImGuiComponents.HelpMarker(
                GamesStrings.AlwaysDoubleDownWhileTheMinigameTimerIsAboveThisCashOutWhenT);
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
            $"{GamesStrings.Difficulty}###SaucyLimbDifficulty",
            DifficultyLabel(Cfg.LimbDifficulty));
        if (!combo)
        {
            return false;
        }

        var changed = false;
        foreach (var difficulty in Enum.GetValues<LimbDifficulty>())
        {
            if (ImGui.Selectable(
                    $"{DifficultyLabel(difficulty)}###SaucyLimbDifficulty{difficulty}",
                    Cfg.LimbDifficulty == difficulty))
            {
                Cfg.LimbDifficulty = difficulty;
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
            if (TryGetAddonByName<AtkUnitBase>("MiniGameBotanist", out var addon) && IsAddonReady(addon))
            {
                var button = addon->GetComponentButtonById(24);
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
                ImGuiEx.Text($"Seconds remaining: {TryGetArcadeSecondsRemaining()?.ToString() ?? "n/a"}");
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

                ImGuiEx.Text($"Next: {Next}, MinIndex: {MinIndex}, rec={RecordMinIndex}");
                ImGuiEx.Text($"Starting points:\n{StartingPoints.Print()}");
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
            ImGuiEx.Text($"Can automate yesno: {CanAutomateLimbYesno()}");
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
