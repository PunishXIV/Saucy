using Dalamud.Game.ClientState.Conditions;
using ECommons.Throttlers;
using Saucy.Arcade;
using Saucy.Framework;
using Saucy.IPC;
using Saucy.KeyboundBrawler;
using System;
namespace Saucy;

public sealed partial class Saucy
{
    private void RunBot(IFramework framework)
    {
        try
        {
            SubscriptionManager.Subscribe();
            PersonalSpace.TrackMovement();
            var playing = GoldSaucerGameActivity.IsAnyGamePlaying();
            YesAlready.SyncForGameActivity(playing);
            if (playing || TriadRunSession.ModuleEnabled || GoldSaucerGateRunner.IsRunning)
            {
                ResetInactivityTimers();
            }

            TriadOptimizedDeckCacheStore.TickCharacter();
            TriadMapNavigation.Tick();

            var deltaSeconds = (float)framework.UpdateDelta.TotalSeconds;
            uiReaderScheduler.Update(deltaSeconds);
            if (uiReaderPrep.HasMatchRequestUI || uiReaderPrep.HasDeckSelectionUI ||
                TriadUiState.IsMatchRegistrationVisible() || TriadUiState.IsPrepDeckSelectVisible())
            {
                TriadRunTarget.RefreshFromPrep();
            }

            if (TriadUiState.IsAutomationFlowActive() || uiReaderGame.IsVisible)
            {
                TriadRun.EnsureRunTargetNpcSynced();
            }

            UpdateTriadAutoOpen();
            UpdateKeyboundAutoOpen();
            TickDutyFinderDefer();
            AutoRetainerPause.Tick();
            RetainerBellTrip.Tick();
            TryStartArcadeBellTrip();
            GoldSaucerGateRunner.Tick();
            TriadBattlehallCup.Tick();
            TriadCardTour.Tick();
            TriadCupPrize.Tick();
            TriadSpareCards.Tick();
            Verminion.VerminionRun.Tick();
            ChocoboBreeding.BreedingRun.Tick();
            ChocoboBreeding.StableErrand.Tick();
            GoldSaucerGateTimeline.Tick();

            if (C.UseSimmedDeck && TriadRun.ShouldBuildOptimizedDeck())
            {
                TriadRun.SyncDeckOptimizerBackgroundPause();
                TriadDeckOptimizerJobs.Tick();
                if (!MappingTheRealm.ShouldDeferDeckOptimizerWork())
                {
                    TriadRun.TickWorldTargetDeckOptimizer();
                }
            }

            // Away from the machine the games' own checks would switch them off for a missing machine.
            if (RetainerBellTrip.IsAway && GoldSaucerArcadeMachineHelper.AnyEnabled())
            {
                return;
            }

            if (ArcadePlayer.FindEnabled() is { } player)
            {
                player.RunModule();
                return;
            }

            if (GoldSaucerArcadeMachineHelper.IsEnabled(GoldSaucerArcadeMachine.Limb))
            {
                P.LimbManager.RunModule();
                return;
            }

            if (GoldSaucerArcadeMachineHelper.IsEnabled(GoldSaucerArcadeMachine.Miner))
            {
                P.MinerManager.RunModule();
                return;
            }

            TriadCardAutoRegister.Tick();

            if (TriadDialogueSkip.ShouldRun())
            {
                TriadDialogueSkip.Tick();
            }

            if (TriadRunSession.ModuleEnabled || TriadUiState.IsResultVisible() ||
                TriadMapNavigation.IsNavigationActive)
            {
                if (!TriadRunSession.ShouldContinue())
                {
                    TriadAutomator.RunModule();

                    if (TriadRunSession.CanFinalize())
                    {
                        if (TriadDialogueSkip.IsBlockingTriadSessionEnd())
                        {
                            TalkHelper.TryAdvance("Saucy.TriadTalk");
                        }
                        else
                        {
                            var isFinished = !GoldSaucerGateRunner.IsRunning && !TriadCardTour.IsRunning && !TriadBattlehallCup.IsRunning && TriadRunSession.IsFinishedRun;
                            if (C.PlaySound && isFinished)
                            {
                                PlaySound();
                            }

                            TriadRunSession.ModuleEnabled = false;
                            TriadRunSession.ClearDutyFinderDefer();
                            TriadCardFarmSession.DeactivateSession();
                            TriadRunSession.MatchesCompletedThisSession = 0;
                            TriadRunSession.NumberOfTimes = TriadRunSession.SessionInitialPlayCount;
                            TriadRematchAutomation.ClearRematchPending();

                            if (C.LogOutAfterTriadRun && isFinished)
                            {
                                ScheduleLogout();
                            }
                        }
                    }

                    return;
                }

                TriadAutomator.RunModule();
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "bot update failed");
        }
    }

    // Saucy plays through game data, not input, so duties (Open Tournament) would expel the player as inactive.
    private static unsafe void ResetInactivityTimers()
    {
        var module = FFXIVClientStructs.FFXIV.Client.UI.Misc.InputTimerModule.Instance();
        if (module == null)
        {
            return;
        }

        module->AfkTimer = 0;
        module->ContentInputTimer = 0;
        module->InputTimer = 0;
    }

    private void OnTriadPrepUiChanged(bool isActive)
    {
        if (isActive)
        {
            _autoOpenedForTriadFlow = false;
            UpdateTriadAutoOpen();
        }
    }

    private void UpdateTriadAutoOpen()
    {
        if (!C.OpenAutomatically)
        {
            _autoOpenedForTriadFlow = false;
            return;
        }

        if (!IsTriadFlowActive())
        {
            _autoOpenedForTriadFlow = false;
            return;
        }

        if (_autoOpenedForTriadFlow)
        {
            return;
        }

        _pluginUi.OpenForTriad();
        _autoOpenedForTriadFlow = true;
    }

    private void UpdateKeyboundAutoOpen()
    {
        if (!C.KeyboundBrawlerOpenAutomatically || !C.IsModuleEnabled(ModuleNames.KeyboundBrawler))
        {
            _autoOpenedForKeyboundFlow = false;
            return;
        }

        if (!KeyboundBrawlerAutomation.IsInActiveMinigame)
        {
            _autoOpenedForKeyboundFlow = false;
            return;
        }

        if (_autoOpenedForKeyboundFlow)
        {
            return;
        }

        _pluginUi.OpenForKeybound();
        _autoOpenedForKeyboundFlow = true;
    }

    private static unsafe bool IsTriadFlowActive()
    {
        if (uiReaderPrep.HasMatchRequestUI ||
            uiReaderPrep.HasDeckSelectionUI ||
            uiReaderGame.IsVisible)
        {
            return true;
        }

        return TriadLocalClientStructs.TryGetRequest(out var _) ||
               TriadLocalClientStructs.TryGetSelDeck(out var _) ||
               TriadLocalClientStructs.TryGetBoard(out var _);
    }

    private static void TickDutyFinderDefer()
    {
        var isPopped = Svc.Condition[ConditionFlag.WaitingForDutyFinder];
        foreach (var machine in GoldSaucerArcadeMachineHelper.All)
        {
            if (!isPopped)
            {
                GoldSaucerArcadeRunSession.ClearStopForDutyFinder(machine);
            }
            else if (GoldSaucerArcadeMachineHelper.IsEnabled(machine))
            {
                GoldSaucerArcadeRunSession.ArmStopForDutyFinder(machine);
            }
        }

        if (!isPopped)
        {
            return;
        }

        TriadRunSession.ApplyDutyFinderDeferIfNeeded();
    }

    private static void TryStartArcadeBellTrip()
    {
        if (GoldSaucerGateRunner.IsRunning || RetainerBellTrip.IsActive || !EzThrottler.Throttle("Saucy.BellTrip.Check", 1000))
        {
            return;
        }

        var (machine, inMinigame) =
            ArcadePlayer.FindEnabled() is { } player ? (player.Machine, (Func<bool>)(() => player.IsInActiveMinigame)) :
            GoldSaucerArcadeMachineHelper.IsEnabled(GoldSaucerArcadeMachine.Limb) ? (GoldSaucerArcadeMachine.Limb, () => P.LimbManager.IsInActiveMinigame) :
            GoldSaucerArcadeMachineHelper.IsEnabled(GoldSaucerArcadeMachine.Miner) ? (GoldSaucerArcadeMachine.Miner, () => P.MinerManager.IsInActiveMinigame) :
            default;
        if (inMinigame == null ||
            !GoldSaucerArcadeRunSession.GetSettings(machine).RetainerBellTrips ||
            !RetainerBellTrip.CanStart ||
            !ObjectHelper.TryGetRememberedTarget(GoldSaucerArcadeMachineHelper.GetScope(machine), out var baseId, out var position))
        {
            return;
        }

        RetainerBellTrip.Start(
            (Svc.ClientState.TerritoryType, position, baseId),
            () => inMinigame() || GoldSaucerRewardHelper.IsVisible() || uiReaderGamesResults.HasResultsUI);
    }
}
