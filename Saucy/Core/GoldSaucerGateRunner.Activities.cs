using Dalamud.Game.ClientState.Conditions;
using Saucy.Cactpot;
using Saucy.ChocoboBreeding;
using Saucy.ChocoboRacing;
using Saucy.Arcade;
using Saucy.Framework;
using Saucy.JumboCactpot;
using Saucy.IPC;
using Saucy.Mahjong;
using Saucy.MiniCactpot;
using System;
using System.Numerics;
namespace Saucy;

internal static unsafe partial class GoldSaucerGateRunner
{
    private const int StartMinutes = 4;
    private const int StallMinutes = 8;
    private const int DutyStallMinutes = 15;
    private const int EndMinutes = 3;
    private const uint ChocoboSquareTerritoryId = 388;

    private static readonly Vector3 CuffPosition = new(27.477905f, -5f, -49.841244f);
    private static readonly Vector3 LimbPosition = new(26.67197f, 0.009055138f, 22.626127f);
    private static readonly Vector3 MinerPosition = new(32.80517f, 0.1999006f, 9.413593f);
    private static readonly Vector3 StrikerPosition = new(24.34f, 4.92f, 102.54f);
    private static readonly Vector3 TossPosition = new(43.49f, 5.19f, 17.05f);
    private static readonly Vector3 PawPosition = new(112.21f, -5f, -57.23f);

    private static BetweenGatesEntry? current;
    private static BetweenGatesEntry? candidate;
    private static DateTime candidateSinceUtc;
    private static DateTime lastAliveUtc;
    private static bool isEnding;
    private static DateTime endingSinceUtc;
    private static int roundsThisTurn;
    private static bool switchedOnCactpot;
    private static (TriadRunMode RunMode, bool OnlyUnobtainedCards) savedTriad;

    private static void StartActivity(BetweenGatesEntry entry, DateTime now)
    {
        if (AutoRetainerPause.IsBlocking)
        {
            candidate = null;
            return;
        }

        if (candidate != entry)
        {
            StopRoute();
            candidate = entry;
            candidateSinceUtc = now;
            failedRoutes = 0;
        }

        if (now - candidateSinceUtc > TimeSpan.FromMinutes(StartMinutes))
        {
            StopRoute();
            candidate = null;
            BetweenGatesList.Fail(entry);
            return;
        }

        switch (entry.Game)
        {
            case BetweenGatesActivity.CuffACur:
                StartMachine(entry, ArcadeMachineBaseIds.Cuff, SaucerTerritoryId, CuffPosition);
                return;

            case BetweenGatesActivity.OutOnALimb:
                StartMachine(entry, ArcadeMachineBaseIds.Limb, ChocoboSquareTerritoryId, LimbPosition);
                return;

            case BetweenGatesActivity.FinerMiner:
                StartMachine(entry, ArcadeMachineBaseIds.Miner, ChocoboSquareTerritoryId, MinerPosition);
                return;

            case BetweenGatesActivity.CrystalTowerStriker:
                StartMachine(entry, ArcadeMachineBaseIds.CrystalTowerStriker, SaucerTerritoryId, StrikerPosition);
                return;

            case BetweenGatesActivity.MonsterToss:
                StartMachine(entry, ArcadeMachineBaseIds.MonsterToss, SaucerTerritoryId, TossPosition);
                return;

            case BetweenGatesActivity.MooglesPaw:
                StartMachine(entry, ArcadeMachineBaseIds.MooglesPaw, SaucerTerritoryId, PawPosition);
                return;

            case BetweenGatesActivity.ChocoboRacing:
                RaceChocobo.RequestIfMissing();
                if (RaceChocobo.Progress.Rank > 0)
                {
                    EnableActivity(entry);
                }
                else if (RaceChocobo.IsLoaded)
                {
                    BetweenGatesList.Fail(entry, restNow: true);
                }

                return;

            case BetweenGatesActivity.ChocoboBreeding:
                RaceChocobo.RequestIfMissing();
                if (BreedingRun.CanStart)
                {
                    SetCurrent(entry);
                    BreedingRun.Start(byGateRunner: true);
                }

                return;

            case BetweenGatesActivity.Mahjong:
                if (!MahjongSources.IsTable(C.Mahjong.Source) ||
                    (Svc.ClientState.TerritoryType == SaucerTerritoryId && ObjectHelper.FindNearestByBaseId(C.Mahjong.Source) != null))
                {
                    StopRoute();
                    if (MahjongGame.EnsureFunctions())
                    {
                        EnableActivity(entry);
                    }
                }
                else
                {
                    TravelTo(SaucerTerritoryId, LayoutPositions.Get(SaucerTerritoryId, C.Mahjong.Source), C.Mahjong.Source);
                }

                return;

            case BetweenGatesActivity.MiniCactpot:
                MiniCactpotErrand.Begin();
                switchedOnCactpot = !C.IsModuleEnabled(ModuleNames.MiniCactpot);
                EnableActivity(entry);
                return;

            case BetweenGatesActivity.JumboCactpot:
                if (MappingTheRealm.IsPathing())
                {
                    return;
                }

                switchedOnCactpot = !C.IsModuleEnabled(ModuleNames.JumboCactpot);
                EnableActivity(entry);
                JumboCactpotErrand.Begin();
                return;

            case BetweenGatesActivity.TripleTriad:
                StartTriad(entry);
                return;

            default:
                BetweenGatesList.Finish(entry);
                return;
        }
    }

    private static void StartMachine(BetweenGatesEntry entry, uint[] baseIds, uint territoryId, Vector3 position)
    {
        if (!IsMachineUsable(baseIds))
        {
            TravelTo(territoryId, position, baseIds[0]);
            return;
        }

        StopRoute();
        EnableActivity(entry);
    }

    private static void StartTriad(BetweenGatesEntry entry)
    {
        var npc = BetweenGatesList.FindTriadNpc(entry) is { } info ? TriadNpcDB.Get().FindByID(info.npcId) : null;
        if (npc == null || !TriadNpcUnlockHelper.IsUnlocked(npc, out _))
        {
            BetweenGatesList.Fail(entry, restNow: true);
            return;
        }

        if (MappingTheRealm.IsPathing())
        {
            return;
        }

        savedTriad = (C.TriadRunMode, C.OnlyUnobtainedCards);
        C.TriadRunMode = TriadRunMode.None;
        SetCurrent(entry);
        TriadMapNavigation.TryTravelAndPlay(npc, entry.UntilAllCards ? TriadNavigationGoal.FarmCards : TriadNavigationGoal.FarmMgp);
    }

    private static void TickCurrent(BetweenGatesEntry entry, BetweenGatesEntry? chosen)
    {
        if (chosen != entry || isEnding)
        {
            TryEndActivity();
        }
        else if (!IsActivityOn())
        {
            LeaveSwitchedOffActivity(entry);
        }
        else if (IsStalled())
        {
            BetweenGatesList.Fail(entry);
            StopActivity();
        }
        else if (entry.Game == BetweenGatesActivity.MiniCactpot)
        {
            TickCactpot(entry);
        }
        else if (entry.Game == BetweenGatesActivity.JumboCactpot)
        {
            TickJumbo(entry);
        }
    }

    private static void TickCactpot(BetweenGatesEntry entry)
    {
        if (MiniCactpotErrand.IsBusy)
        {
            return;
        }

        if (MiniCactpotErrand.IsFinished)
        {
            BetweenGatesList.FinishCactpot(entry);
            StopActivity();
            return;
        }

        if (route is not { IsCompleted: false } &&
            ObjectHelper.FindNearestByBaseId(CactpotNpcs.MiniBrokerBaseId) is { } broker && ObjectHelper.IsInInteractRange(broker))
        {
            StopRoute();
            if (ObjectHelper.TryInteractWithObject(broker, "Saucy.GateRunner.Cactpot"))
            {
                MiniCactpotErrand.OnAsked();
            }
        }
        else
        {
            TravelTo(SaucerTerritoryId, MiniCactpotErrand.BrokerPosition, CactpotNpcs.MiniBrokerBaseId);
        }
    }

    private static void TickJumbo(BetweenGatesEntry entry)
    {
        if (!JumboCactpotErrand.IsOver)
        {
            return;
        }

        if (JumboCactpotErrand.IsFinished)
        {
            BetweenGatesList.FinishCactpot(entry);
        }
        else
        {
            BetweenGatesList.Fail(entry);
        }

        StopActivity();
    }

    private static void TrackActivity()
    {
        if (current == null)
        {
            return;
        }

        if (current.Game == BetweenGatesActivity.MiniCactpot)
        {
            MiniCactpotErrand.Tick();
        }
        else if (current.Game == BetweenGatesActivity.JumboCactpot)
        {
            JumboCactpotErrand.Tick();
        }

        if (BetweenGatesList.CountRounds(current))
        {
            roundsThisTurn++;
            lastAliveUtc = DateTime.UtcNow;
        }
        else if (Svc.Condition[ConditionFlag.InDutyQueue] || Svc.Condition[ConditionFlag.WaitingForDutyFinder] ||
                 ChocoboRacingSession.IsInRace || MahjongSession.IsInMatch || TriadUiState.IsBoardVisible() ||
                 (!isEnding && ((OwnsBreeding && StableErrand.IsRunning) || MappingTheRealm.IsWaitingForMap())) ||
                 (BetweenGatesList.GetMachine(current.Game) is { } machine && GoldSaucerArcadeFakeBreak.IsActive(machine)))
        {
            lastAliveUtc = DateTime.UtcNow;
        }

        BetweenGatesList.RefreshRank(current);
    }

    private static bool IsStalled() =>
        DateTime.UtcNow - lastAliveUtc > TimeSpan.FromMinutes(OwnsDutyActivity ? DutyStallMinutes : StallMinutes);

    private static bool IsActivityOn() =>
        current!.Game switch
        {
            BetweenGatesActivity.TripleTriad => TriadRunSession.ModuleEnabled || TriadMapNavigation.IsNavigationActive,
            BetweenGatesActivity.ChocoboBreeding => BreedingRun.IsRunning,
            _ => C.IsModuleEnabled(BetweenGatesList.GetModuleName(current.Game))
        };

    private static void LeaveSwitchedOffActivity(BetweenGatesEntry entry)
    {
        // The card run also counts cards that dropped but are not registered yet, which the owned list misses.
        if (entry.Game == BetweenGatesActivity.TripleTriad && entry.UntilAllCards && roundsThisTurn > 0)
        {
            BetweenGatesList.Finish(entry);
        }
        else
        {
            BetweenGatesList.Fail(entry, restNow: entry.Game == BetweenGatesActivity.ChocoboBreeding);
        }

        StopActivity();
    }

    private static bool TryEndActivity()
    {
        if (current == null)
        {
            return true;
        }

        if (!isEnding)
        {
            isEnding = true;
            endingSinceUtc = DateTime.UtcNow;
            // Without it a machine like Out on a Limb starts round after round and the runner never leaves for the GATE.
            if (BetweenGatesList.GetMachine(current.Game) is { } machine && IsRoundRunning())
            {
                ArcadeMachineSession.RequestShutdown(machine);
            }
        }

        var waitingSinceUtc = endingSinceUtc > lastAliveUtc ? endingSinceUtc : lastAliveUtc;
        if (DateTime.UtcNow - waitingSinceUtc > TimeSpan.FromMinutes(EndMinutes))
        {
            StopActivity();
            return true;
        }

        if (current.Game == BetweenGatesActivity.TripleTriad && IsActivityOn())
        {
            TriadRunSession.StopAfterCurrentMatch();
            return false;
        }

        var isBusy = current.Game switch
        {
            BetweenGatesActivity.MiniCactpot => MiniCactpotErrand.IsBusy,
            BetweenGatesActivity.JumboCactpot => JumboCactpotErrand.IsBusy,
            BetweenGatesActivity.ChocoboBreeding => BreedingRun.IsBusy,
            _ => IsRoundRunning()
        };
        if (isBusy)
        {
            return false;
        }

        StopActivity();
        return true;
    }

    // The games' own range checks are looser than the game's, so stopping MTR on them left you too far away.
    private static bool IsMachineUsable(uint[] baseIds)
    {
        foreach (var obj in Svc.Objects)
        {
            if (Array.IndexOf(baseIds, obj.BaseId) >= 0 && ObjectHelper.IsInInteractRange(obj))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsArcadeMinigameActive() =>
        Array.Exists(ArcadePlayer.All, static player => player.IsInActiveMinigame) || P.LimbManager.IsInActiveMinigame || P.MinerManager.IsInActiveMinigame ||
        ArcadeMachineGate.IsUsingMachine();

    private static bool IsRoundRunning() =>
        IsArcadeMinigameActive() || GoldSaucerRewardHelper.IsVisible() || uiReaderGamesResults.HasResultsUI;

    private static void EnableActivity(BetweenGatesEntry entry)
    {
        SetCurrent(entry);
        C.ChocoboRacing.StartedByGateRunner = entry.Game == BetweenGatesActivity.ChocoboRacing;
        C.SetModuleEnabled(BetweenGatesList.GetModuleName(entry.Game), true);
    }

    private static void SetCurrent(BetweenGatesEntry entry)
    {
        current = entry;
        candidate = null;
        failedRoutes = 0;
        isEnding = false;
        roundsThisTurn = 0;
        lastAliveUtc = DateTime.UtcNow;
        lastDutyActivityUtc = default;
        BetweenGatesList.Begin(entry);
    }

    private static void StopActivity()
    {
        if (current is not { } entry)
        {
            return;
        }

        current = null;
        StopRoute();
        if (entry.Game == BetweenGatesActivity.JumboCactpot)
        {
            JumboCactpotBrokerPath.Abort();
        }

        if (entry.Game == BetweenGatesActivity.TripleTriad)
        {
            TriadRunSession.StopAllAutomation(announce: false);
            (C.TriadRunMode, C.OnlyUnobtainedCards) = savedTriad;
        }
        else if (entry.Game == BetweenGatesActivity.ChocoboBreeding)
        {
            BreedingRun.Stop();
        }
        else if (!BetweenGatesList.IsCactpot(entry) || switchedOnCactpot)
        {
            C.SetModuleEnabled(BetweenGatesList.GetModuleName(entry.Game), false);
        }

        if (BetweenGatesList.GetMachine(entry.Game) is { } machine)
        {
            GoldSaucerArcadeRunSession.ClearStopForDutyFinder(machine);
        }

        C.ChocoboRacing.StartedByGateRunner = false;
        C.Save();
    }
}
