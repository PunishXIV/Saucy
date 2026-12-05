using Dalamud.Game.ClientState.Conditions;
using Saucy.CuffACur;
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
            YesAlready.SyncForGameActivity(GoldSaucerGameActivity.IsAnyGamePlaying());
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
            GoldSaucerGateRunner.Tick();
            GoldSaucerGateTimeline.Tick();

            if (C.UseSimmedDeck && TriadRun.ShouldBuildOptimizedDeck())
            {
                TriadRun.SyncDeckOptimizerBackgroundPause();
                TriadDeckOptimizerJobs.Tick();
                if (!Vnavmesh.ShouldDeferDeckOptimizerWork())
                {
                    TriadRun.TickWorldTargetDeckOptimizer();
                }
            }

            if (CuffACurAutomation.IsEnabled)
            {
                CuffACurAutomation.RunModule();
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
                        if (TriadCardFarmSession.HasPendingDrops() &&
                            (TriadCardFarmSession.IsModeActive() || TriadCardFarmSession.SessionActive))
                        {
                            return;
                        }

                        if (TriadDialogueSkip.IsBlockingTriadSessionEnd())
                        {
                            TalkHelper.TryAdvance("Saucy.TriadTalk");
                        }
                        else
                        {
                            if (C.PlaySound && TriadRunSession.ShouldPlayRunCompleteSound())
                            {
                                PlaySound();
                            }

                            TriadRunSession.ModuleEnabled = false;
                            TriadRunSession.ClearDutyFinderDefer();
                            TriadCardFarmSession.DeactivateSession();
                            TriadRunSession.MatchesCompletedThisSession = 0;
                            TriadRunSession.NumberOfTimes = TriadRunSession.SessionInitialPlayCount;
                            TriadRematchAutomation.ClearRematchPending();

                            if (C.LogOutAfterTriadRun)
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
        if (!Svc.Condition[ConditionFlag.WaitingForDutyFinder])
        {
            return;
        }

        foreach (var machine in GoldSaucerArcadeMachineHelper.All)
        {
            if (GoldSaucerArcadeMachineHelper.IsEnabled(machine))
            {
                GoldSaucerArcadeRunSession.ArmStopForDutyFinder(machine);
            }
        }

        TriadRunSession.ApplyDutyFinderDeferIfNeeded();
    }
}
