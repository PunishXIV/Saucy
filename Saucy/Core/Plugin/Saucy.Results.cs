using Saucy.Framework;
using System;
namespace Saucy;

public sealed partial class Saucy
{
    private void CheckLimbResults(UIStateLimbResults results)
    {
        if (GoldSaucerArcadeMachineHelper.IsEnabled(GoldSaucerArcadeMachine.Limb))
        {
            StatsSessionClock.MarkLimbActive();
            C.UpdateStats(stats =>
            {
                stats.LimbMGP += StatsBonusHelper.ApplyMgpBonus(results.numMGP);
                stats.LimbGamesPlayed++;
            });

            uiReaderGamesResults.SetIsResultsUI(false);
            C.Save();
            TryDismissGoldSaucerReward();
        }
    }

    private void CheckMinerResults(UIStateMinerResults results)
    {
        if (GoldSaucerArcadeMachineHelper.IsEnabled(GoldSaucerArcadeMachine.Miner))
        {
            StatsSessionClock.MarkMinerActive();
            C.UpdateStats(stats =>
            {
                stats.MinerMGP += StatsBonusHelper.ApplyMgpBonus(results.numMGP);
                stats.MinerGamesPlayed++;
            });

            uiReaderGamesResults.SetIsResultsUI(false);
            C.Save();
            TryDismissGoldSaucerReward();
        }
    }

    private void CheckCuffResults(UIStateCuffResults obj)
    {
        try
        {
            if (GoldSaucerArcadeMachineHelper.IsEnabled(GoldSaucerArcadeMachine.Cuff))
            {
                StatsSessionClock.MarkCuffActive();
                C.UpdateStats(stats =>
                {
                    stats.CuffMGP += StatsBonusHelper.ApplyMgpBonus(obj.numMGP);
                    if (obj.isPunishing)
                    {
                        stats.CuffPunishings += 1;
                    }
                    if (obj.isBrutal)
                    {
                        stats.CuffBrutals += 1;
                    }
                    if (obj.isBruising)
                    {
                        stats.CuffBruisings += 1;
                    }

                    stats.CuffGamesPlayed += 1;
                });

                uiReaderGamesResults.SetIsResultsUI(false);
                C.Save();
                TryDismissGoldSaucerReward();
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "cuff results handling failed");
        }
    }

    private static void TryDismissGoldSaucerReward() => GoldSaucerRewardHelper.TryDismiss();

    internal void DisableArcadeModule(string moduleName, bool isFinished)
    {
        if (moduleName == ModuleNames.CuffACur)
        {
            C.SetModuleEnabled(ModuleNames.CuffACur, false);
            GoldSaucerArcadeRunSession.ClearStopForDutyFinder(GoldSaucerArcadeMachine.Cuff);
            GoldSaucerArcadeFakeBreak.Clear(GoldSaucerArcadeMachine.Cuff);
        }
        else if (moduleName == ModuleNames.OutOnALimb)
        {
            C.SetModuleEnabled(ModuleNames.OutOnALimb, false);
            GoldSaucerArcadeRunSession.ClearStopForDutyFinder(GoldSaucerArcadeMachine.Limb);
            GoldSaucerArcadeFakeBreak.Clear(GoldSaucerArcadeMachine.Limb);
        }
        else if (moduleName == ModuleNames.FinerMiner)
        {
            C.SetModuleEnabled(ModuleNames.FinerMiner, false);
            GoldSaucerArcadeRunSession.ClearStopForDutyFinder(GoldSaucerArcadeMachine.Miner);
            GoldSaucerArcadeFakeBreak.Clear(GoldSaucerArcadeMachine.Miner);
        }

        C.Save();

        // A run that is only stopped, or an entry of the runner's list, must not log the player out.
        if (!isFinished || GoldSaucerGateRunner.IsRunning)
        {
            return;
        }

        if (C.PlaySound)
        {
            PlaySound();
        }

        if (C.LogOutAfterTriadRun)
        {
            ScheduleLogout();
        }
    }

    private void CheckResults(UIStateTriadResults obj)
    {
        _triadCollectionHost?.RecordMatchResult(obj);

        if (TriadRunSession.ModuleEnabled)
        {
            StatsSessionClock.MarkTriadActive();
            C.UpdateStats(stats =>
            {
                stats.GamesPlayedWithSaucy++;
                stats.MGPWon += StatsBonusHelper.ApplyMgpBonus(obj.numMGP);

                var npcName = TriadRun.lastGameNpc?.ClientName ?? "Unknown";
                if (stats.NPCsPlayed.ContainsKey(npcName))
                {
                    stats.NPCsPlayed[npcName] += 1;
                }
                else
                {
                    stats.NPCsPlayed.TryAdd(npcName, 1);
                }

                if (obj.isLose)
                {
                    stats.GamesLostWithSaucy++;
                }
                if (obj.isDraw)
                {
                    stats.GamesDrawnWithSaucy++;
                }
            });

            if (obj.isWin)
            {
                C.UpdateStats(stats => stats.GamesWonWithSaucy++);

                var cardStatsRecorded = false;
                if (TriadCardFarmSession.IsModeActive())
                {
                    TriadCardFarmSession.DetectAndProcessDrops(obj.cardItemId);
                    cardStatsRecorded = TriadCardFarmSession.IsFarmRewardItem(obj.cardItemId);
                    if (!TriadCardFarmSession.IsComplete() &&
                        TriadCardFarmSession.ShouldScheduleDropVerification(obj.cardItemId))
                    {
                        TriadCardFarmSession.ScheduleDropVerification(obj.cardItemId);
                    }
                }
                else if (TriadRunSession.PlayUntilCardDrops && obj.cardItemId > 0)
                {
                    var droppedCard = GameCardDB.Get().FindByItemId(obj.cardItemId);
                    if (droppedCard != null)
                    {
                        TriadRewardDropTracker.ProcessVerifiedCardDrop(droppedCard);
                        cardStatsRecorded = true;
                    }
                    else
                    {
                        TriadRewardDropTracker.NotifyPlayUntilAnyCardDropped();
                    }

                    if (!TriadRunSession.ShouldContinue())
                    {
                        TriadRematchAutomation.RequestSessionEndDismiss();
                    }
                }
                else if (TriadRewardDropTracker.TryGetVerifiedNpcCardDrop(out var droppedCard, obj.cardItemId) &&
                         droppedCard != null)
                {
                    TriadRewardDropTracker.ProcessVerifiedCardDrop(droppedCard);
                    cardStatsRecorded = true;
                }

                if (!cardStatsRecorded)
                {
                    TryRecordTriadCardStatsFromResult(obj.cardItemId);
                }
            }

            TriadRematchAutomation.RecordMatchResultIfNeeded();

            C.Save();
        }
    }

    private static void TryRecordTriadCardStatsFromResult(uint cardItemId)
    {
        if (cardItemId == 0)
        {
            return;
        }

        var droppedCard = GameCardDB.Get().FindByItemId(cardItemId);
        if (droppedCard == null)
        {
            return;
        }

        C.UpdateStats(stats =>
        {
            stats.CardsDroppedWithSaucy++;
            if (stats.CardsWon.TryGetValue((uint)droppedCard.CardId, out var count))
            {
                stats.CardsWon[(uint)droppedCard.CardId] = count + 1;
            }
            else
            {
                stats.CardsWon[(uint)droppedCard.CardId] = 1;
            }
        });
    }
}
