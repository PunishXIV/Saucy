using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.GameHelpers;
using Saucy.ChocoboBreeding;
using Saucy.ChocoboRacing;
using Saucy.CuffACur;
using Saucy.Framework;
using Saucy.IPC;
using Saucy.Mahjong;
using Saucy.Resources.Chat;
using Saucy.Resources.Games;
using System;
using System.Numerics;
using System.Threading.Tasks;
namespace Saucy;

internal static unsafe class GoldSaucerGateRunner
{
    private const int ActivityCutoffSeconds = 120;
    private const int EntryCloseMarginSeconds = 30;
    private const int BellTripMinSeconds = 600;
    private const int RaceSeconds = 300;
    private const int MahjongSeconds = 600;
    private const int SlotsAhead = 6;
    private const int PlayingSettleSeconds = 5;
    private const int PostConfirmWaitSeconds = 5;
    private const uint SaucerTerritoryId = 144;
    private const uint ChocoboSquareTerritoryId = 388;
    private const uint AirForceOneNpcBaseId = 1031796;
    private const uint EventSquareNpcBaseId = 1010476;
    private static readonly TimeSpan RouteRetryDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DutyTransition = TimeSpan.FromSeconds(5);

    private static readonly Vector3 CuffPosition = new(27.477905f, -5f, -49.841244f);
    private static readonly Vector3 LimbPosition = new(26.67197f, 0.009055138f, 22.626127f);
    private static readonly Vector3 AirForceOneNpcPosition = new(-55.109875f, 3.2676394f, -64.57151f);
    private static readonly Vector3 EventSquareNpcPosition = new(77.432045f, -5.000001f, -66.563446f);

    private static readonly uint[] EventNpcBaseIds = [1016306, 1031796, 1010476];

    private static Phase phase;
    private static Module.GateType gate;
    private static long handledSlot = -1;
    private static long skipNoticeSlot = -1;
    private static string? ownedModule;
    private static DateTime deadlineUtc;
    private static Task? route;
    private static string routeKey = string.Empty;
    private static DateTime lastRouteEndUtc;
    private static DateTime enteredGateUtc;
    private static DateTime lastConfirmUtc;
    private static DateTime lastDutyActivityUtc;
    private static bool dutyActivityTurnedOff;

    public static bool IsRunning { get; private set; }

    public static bool IsInDutyActivity => IsRunning && ownedModule switch
    {
        ModuleNames.ChocoboRacing => ChocoboRacingSession.IsActive,
        ModuleNames.Mahjong => MahjongSession.IsActive,
        _ => false
    };

    public static bool IsAtGate => IsRunning && phase is (Phase.Travel or Phase.Joining or Phase.Playing);

    public static string Status => !IsRunning ? GamesStrings.Stopped : phase switch
    {
        Phase.Waiting => GamesStrings.BetweenGATEs,
        Phase.Preparing => GamesStrings.FinishingTheCurrentRound,
        Phase.Travel or Phase.Joining => GamesStrings.TravellingToGATE,
        Phase.Playing => GamesStrings.PlayingGATE,
        Phase.Resume => GamesStrings.ReturningToBetweenGATEActivity,
        Phase.Bell => GamesStrings.VisitingASummoningBell,
        _ => GamesStrings.Running
    };

    public static bool Start()
    {
        if (IsRunning)
        {
            return true;
        }

        if ((!GateDirector.InSaucer && !GateDirector.InChocoboSquare) || !MappingTheRealm.IsInstalled)
        {
            Svc.Chat.Print(ChatStrings.StartTheGATERunnerInTheGoldSaucerWithMappingTheRealmInstalle);
            return false;
        }

        ChocoboRacingSession.StopForConflict(ModuleDisplayNames.GateRunner);
        MahjongSession.StopForConflict(ModuleDisplayNames.GateRunner);
        var activity = C.GoldSaucerGates.BetweenGates;
        if (TriadRunSession.ModuleEnabled ||
            activity != BetweenGatesActivity.OutOnALimb && GoldSaucerArcadeMachineHelper.IsEnabled(GoldSaucerArcadeMachine.Limb) ||
            activity != BetweenGatesActivity.CuffACur && CuffACurAutomation.IsEnabled ||
            GoldSaucerArcadeMachineHelper.IsEnabled(GoldSaucerArcadeMachine.Miner))
        {
            Svc.Chat.Print(ChatStrings.StopTheOtherGameAutomationBeforeStartingTheGATERunner);
            return false;
        }

        if (!IsSupported(Module.GateType.AirForceOne) &&
            !IsSupported(Module.GateType.SliceIsRight) &&
            !IsSupported(Module.GateType.AnyWayTheWindBlows))
        {
            Svc.Chat.Print(ChatStrings.EnableAirForceOneOrAutomaticMovementForAnEnabledGATEBeforeSt);
            return false;
        }

        IsRunning = true;
        phase = Phase.Waiting;
        handledSlot = -1;
        skipNoticeSlot = -1;
        ownedModule = CuffACurAutomation.IsEnabled ? ModuleNames.CuffACur
            : GoldSaucerArcadeMachineHelper.IsEnabled(GoldSaucerArcadeMachine.Limb) ? ModuleNames.OutOnALimb
            : null;
        dutyActivityTurnedOff = false;
        Svc.Chat.Print(ChatStrings.GATERunnerStarted);
        return true;
    }

    public static void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;
        StopRoute();
        RetainerBellTrip.Stop();
        if (ownedModule != null && IsArcadeMinigameActive())
        {
            ArcadeMachineSession.RequestShutdown(ownedModule == ModuleNames.CuffACur ? GoldSaucerArcadeMachine.Cuff : GoldSaucerArcadeMachine.Limb);
            ownedModule = null;
            Svc.Chat.Print(ChatStrings.GATERunnerStoppedFinishingTheCurrentRoundFirst);
            return;
        }

        StopActivity();
        Svc.Chat.Print(ChatStrings.GATERunnerStopped);
    }

    public static void Tick()
    {
        if (!IsRunning)
        {
            return;
        }

        if (OwnsDutyActivity)
        {
            if (!C.IsModuleEnabled(ownedModule!))
            {
                ownedModule = null;
                dutyActivityTurnedOff = true;
            }
            else if (IsInDutyActivity)
            {
                lastDutyActivityUtc = DateTime.UtcNow;
            }

            if (DateTime.UtcNow - lastDutyActivityUtc < DutyTransition)
            {
                return;
            }
        }

        if (Svc.Condition[ConditionFlag.WaitingForDutyFinder] && phase is not (Phase.Joining or Phase.Playing) ||
            phase == Phase.Waiting && !GateDirector.InSaucer && !GateDirector.InChocoboSquare)
        {
            PauseWhileAway();
            return;
        }

        if (Svc.Condition[ConditionFlag.BetweenAreas])
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (phase == Phase.Waiting)
        {
            TickWaiting(now);
            return;
        }

        if (now >= deadlineUtc && phase == Phase.Bell)
        {
            RetainerBellTrip.Stop();
            phase = Phase.Waiting;
            return;
        }

        if (now >= deadlineUtc && phase != Phase.Resume)
        {
            if (phase is Phase.Preparing or Phase.Playing)
            {
                Svc.Chat.Print(ChatStrings.GATERunnerTimedOutDuringAGameStopping);
                Stop();
            }
            else
            {
                Svc.Chat.Print(ChatStrings.CouldNotEnterThisGATEWaitingForTheNextOne);
                StopRoute();
                phase = Phase.Waiting;
            }

            return;
        }

        switch (phase)
        {
            case Phase.Bell:
                if (RetainerBellTrip.IsAway && ownedModule != null)
                {
                    StopActivity();
                }

                if (RetainerBellTrip.IsActive)
                {
                    return;
                }

                phase = Phase.Waiting;
                return;

            case Phase.Preparing:
                if (IsArcadeMinigameActive() ||
                    GoldSaucerRewardHelper.IsVisible() ||
                    uiReaderGamesResults.HasResultsUI)
                {
                    return;
                }

                StopActivity();
                deadlineUtc = now.AddMinutes(2);
                phase = Phase.Travel;
                goto case Phase.Travel;

            case Phase.Travel:
                if (!TravelToGateNpc(gate))
                {
                    return;
                }

                phase = Phase.Joining;
                // A flat 30 s ran out before the GATE NPC opened entry and the slot was never retried.
                deadlineUtc = now.AddSeconds(Math.Max(30, handledSlot + GoldSaucerGateTimeline.Predict(handledSlot).EntrySeconds - GoldSaucerGateTimeline.Now));
                return;

            case Phase.Joining:
                if (GateDirector.IsPlayerOnStage() || Svc.Condition[ConditionFlag.BoundByDuty95])
                {
                    phase = Phase.Playing;
                    enteredGateUtc = now;
                    deadlineUtc = now.AddMinutes(13);
                    return;
                }

                if (DutyConfirmHelper.IsVisible() || DutyConfirmHelper.IsQueued())
                {
                    if (now - lastConfirmUtc > TimeSpan.FromSeconds(2) && DutyConfirmHelper.TryCommence())
                    {
                        lastConfirmUtc = now;
                    }

                    deadlineUtc = now.AddSeconds(30);
                    return;
                }

                var eventNpc = FindNearest(EventNpcBaseIds);
                if (eventNpc != null &&
                    (ObjectHelper.HasNamePlateIcon(eventNpc) || TalkHelper.IsVisible() || SelectYesnoHelper.IsVisible()))
                {
                    TalkTo(eventNpc, "Saucy.GateRunner.Join", now);
                }

                return;

            case Phase.Playing:
                if (now - enteredGateUtc > TimeSpan.FromSeconds(PlayingSettleSeconds) && HasLeftGate())
                {
                    phase = Phase.Resume;
                    deadlineUtc = now.AddSeconds(4);
                    StopRoute();
                    return;
                }

                TalkHelper.TryAdvance("Saucy.GateRunner.Talk");
                return;

            case Phase.Resume:
                if (now < deadlineUtc)
                {
                    return;
                }

                if (!GateDirector.InSaucer)
                {
                    if (now - deadlineUtc > TimeSpan.FromMinutes(2))
                    {
                        Stop();
                    }

                    return;
                }

                phase = Phase.Waiting;
                return;
        }
    }

    private static void TickWaiting(DateTime now)
    {
        var seconds = GoldSaucerGateTimeline.Now;
        var slot = seconds / GoldSaucerGateTimeline.SlotSeconds * GoldSaucerGateTimeline.SlotSeconds;
        var current = GoldSaucerGateTimeline.Predict(slot);
        var liveGate = GateDirector.GetCurrentGate();
        if (slot != handledSlot && IsSupported(current.Type) &&
            (liveGate == Module.GateType.None || liveGate == current.Type) &&
            seconds - slot < current.EntrySeconds - EntryCloseMarginSeconds)
        {
            handledSlot = slot;
            gate = current.Type;
            phase = Phase.Preparing;
            deadlineUtc = now.AddMinutes(2);
            StopRoute();
            Svc.Chat.Print(Loc.Format(ChatStrings.XGATEIsStartingTravellingThereAfterTheCurrentRound, current.Name.Localized));
            return;
        }

        if (slot != skipNoticeSlot && seconds - slot < current.EntrySeconds && SkipReason(current.Type) is { } reason)
        {
            skipNoticeSlot = slot;
            Svc.Chat.Print(Loc.Format(ChatStrings.SkippingTheXGATEX, current.Name.Localized, reason));
        }

        var next = GoldSaucerGateTimeline.Predict(slot + GoldSaucerGateTimeline.SlotSeconds);
        var nextIsSupported = IsSupported(next.Type);
        var nextIsClose = slot + GoldSaucerGateTimeline.SlotSeconds - seconds <= ActivityCutoffSeconds;
        var isTooLate = DutyActivitySeconds is > 0 and var needed && SecondsToNextSupportedGate() < needed;
        if (ShouldVisitBell(slot + GoldSaucerGateTimeline.SlotSeconds - seconds))
        {
            StopRoute();
            RetainerBellTrip.Start(
                (SaucerTerritoryId, EventSquareNpcPosition, EventSquareNpcBaseId),
                static () => IsArcadeMinigameActive() || GoldSaucerRewardHelper.IsVisible() || uiReaderGamesResults.HasResultsUI);
            if (RetainerBellTrip.IsActive)
            {
                phase = Phase.Bell;
                deadlineUtc = now.AddMinutes(20);
            }

            return;
        }

        if (C.GoldSaucerGates.BetweenGates == BetweenGatesActivity.Idle || isTooLate || nextIsSupported && nextIsClose)
        {
            if (ownedModule != null && !IsArcadeMinigameActive())
            {
                StopActivity();
            }

            if (ownedModule != null)
            {
                return;
            }

            if (nextIsSupported && nextIsClose)
            {
                TravelToGateNpc(next.Type);
            }

            return;
        }

        if (ownedModule != null && ownedModule != ChosenModule && !IsArcadeMinigameActive())
        {
            StopActivity();
        }

        StartActivity();
    }

    public static bool MayQueue(string moduleName) =>
        !IsRunning || ownedModule != moduleName ||
        (phase == Phase.Waiting && ownedModule == ChosenModule && !AutoRetainerPause.IsBlocking && SecondsToNextSupportedGate() >= DutyActivitySeconds);

    public static bool Owns(string moduleName) => IsRunning && ownedModule == moduleName;

    private static bool OwnsDutyActivity => ownedModule is ModuleNames.ChocoboRacing or ModuleNames.Mahjong;

    private static string? ChosenModule => C.GoldSaucerGates.BetweenGates switch
    {
        BetweenGatesActivity.CuffACur => ModuleNames.CuffACur,
        BetweenGatesActivity.OutOnALimb => ModuleNames.OutOnALimb,
        BetweenGatesActivity.ChocoboRacing => ModuleNames.ChocoboRacing,
        BetweenGatesActivity.Mahjong => ModuleNames.Mahjong,
        _ => null
    };

    private static int DutyActivitySeconds => C.GoldSaucerGates.BetweenGates switch
    {
        BetweenGatesActivity.ChocoboRacing => RaceSeconds,
        BetweenGatesActivity.Mahjong => MahjongSeconds,
        _ => 0
    };

    private static long SecondsToNextSupportedGate()
    {
        var seconds = GoldSaucerGateTimeline.Now;
        var slot = seconds / GoldSaucerGateTimeline.SlotSeconds * GoldSaucerGateTimeline.SlotSeconds;
        var current = GoldSaucerGateTimeline.Predict(slot);
        if (slot != handledSlot && IsSupported(current.Type) && seconds - slot < current.EntrySeconds - EntryCloseMarginSeconds)
        {
            return 0;
        }

        for (var i = 1; i <= SlotsAhead; i++)
        {
            var next = slot + (i * GoldSaucerGateTimeline.SlotSeconds);
            if (IsSupported(GoldSaucerGateTimeline.Predict(next).Type))
            {
                return next - seconds;
            }
        }

        return long.MaxValue;
    }

    private static void PauseWhileAway()
    {
        StopRoute();
        if (phase == Phase.Bell)
        {
            RetainerBellTrip.Stop();
        }

        phase = Phase.Waiting;
        if (!IsArcadeMinigameActive())
        {
            StopActivity();
        }
    }

    private static bool HasLeftGate() =>
        gate == Module.GateType.AirForceOne
            ? !Svc.Condition[ConditionFlag.BoundByDuty95]
            : !GateDirector.IsPlayerOnStage();

    private static bool IsSupported(Module.GateType type) => type switch
    {
        Module.GateType.AirForceOne => C.IsModuleEnabled(ModuleNames.AirForceOne),
        Module.GateType.SliceIsRight => C.IsModuleEnabled(ModuleNames.SliceIsRight) && BossMod.IsInstalled &&
                                        C.GoldSaucerGates.SliceIsRightAutoMovement,
        Module.GateType.AnyWayTheWindBlows => C.IsModuleEnabled(ModuleNames.AnyWayTheWindBlows) &&
                                              C.GoldSaucerGates.WindBlowsAutoMovement,
        _ => false
    };

    private static bool ShouldVisitBell(long secondsToNextGate) =>
        C.GoldSaucerGates.RetainerBellTrips &&
        secondsToNextGate >= BellTripMinSeconds &&
        RetainerBellTrip.CanStart;

    // A GATE the player switched on but that cannot be joined used to be skipped silently.
    private static string? SkipReason(Module.GateType type) => type switch
    {
        Module.GateType.SliceIsRight when C.IsModuleEnabled(ModuleNames.SliceIsRight) && !BossMod.IsInstalled => ChatStrings.GateSkipBossModNotLoaded,
        Module.GateType.SliceIsRight when C.IsModuleEnabled(ModuleNames.SliceIsRight) && !C.GoldSaucerGates.SliceIsRightAutoMovement => ChatStrings.GateSkipAutoMovementOff,
        Module.GateType.AnyWayTheWindBlows when C.IsModuleEnabled(ModuleNames.AnyWayTheWindBlows) && !C.GoldSaucerGates.WindBlowsAutoMovement => ChatStrings.GateSkipAutoMovementOff,
        _ => null
    };

    private static bool IsArcadeMinigameActive() =>
        CuffACurAutomation.IsInActiveMinigame || P.LimbManager.IsInActiveMinigame || P.MinerManager.IsInActiveMinigame ||
        ArcadeMachineGate.IsUsingMachine();

    private static void StartActivity()
    {
        if (ownedModule != null || AutoRetainerPause.IsBlocking)
        {
            return;
        }

        switch (C.GoldSaucerGates.BetweenGates)
        {
            case BetweenGatesActivity.CuffACur:
                if (IsMachineUsable(ArcadeMachineBaseIds.Cuff))
                {
                    StopRoute();
                    EnableActivity(ModuleNames.CuffACur);
                }
                else
                {
                    TravelTo(SaucerTerritoryId, CuffPosition, ArcadeMachineBaseIds.Cuff[0], 1f);
                }

                return;

            case BetweenGatesActivity.OutOnALimb:
                if (IsMachineUsable(ArcadeMachineBaseIds.Limb))
                {
                    StopRoute();
                    EnableActivity(ModuleNames.OutOnALimb);
                }
                else
                {
                    TravelTo(ChocoboSquareTerritoryId, LimbPosition, ArcadeMachineBaseIds.Limb[0], 1f);
                }

                return;

            case BetweenGatesActivity.ChocoboRacing when !dutyActivityTurnedOff:
                RaceChocobo.RequestOnce();
                if (RaceChocobo.Progress.Rank > 0)
                {
                    EnableActivity(ModuleNames.ChocoboRacing);
                }

                return;

            case BetweenGatesActivity.Mahjong when !dutyActivityTurnedOff:
                if (!MahjongSources.TablePositions.TryGetValue(C.Mahjong.Source, out var table) ||
                    (Svc.ClientState.TerritoryType == SaucerTerritoryId && ObjectHelper.FindNearestByBaseId(C.Mahjong.Source) != null))
                {
                    StopRoute();
                    if (MahjongGame.EnsureFunctions())
                    {
                        EnableActivity(ModuleNames.Mahjong);
                    }
                }
                else
                {
                    TravelTo(SaucerTerritoryId, table, C.Mahjong.Source, 3f);
                }

                return;
        }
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

    private static void EnableActivity(string moduleName)
    {
        C.ChocoboRacing.StartedByGateRunner = moduleName == ModuleNames.ChocoboRacing;
        C.SetModuleEnabled(moduleName, true);
        ownedModule = moduleName;
    }

    private static void StopActivity()
    {
        if (ownedModule == null)
        {
            return;
        }

        C.SetModuleEnabled(ownedModule, false);
        C.ChocoboRacing.StartedByGateRunner = false;
        C.Save();
        ownedModule = null;
    }

    private static void TalkTo(IGameObject npc, string interactKey, DateTime now)
    {
        if (TryConfirmYesno(npc, now) ||
            TalkHelper.TryAdvance("Saucy.GateRunner.Talk") ||
            TalkHelper.IsVisible() ||
            Svc.Condition[ConditionFlag.OccupiedInQuestEvent] ||
            now - lastConfirmUtc < TimeSpan.FromSeconds(PostConfirmWaitSeconds))
        {
            return;
        }

        if (!ObjectHelper.IsInInteractRange(npc))
        {
            TravelTo(SaucerTerritoryId, npc.Position, npc.BaseId, 3f);
            return;
        }

        StopRoute();
        ObjectHelper.TryInteractWithObject(npc, interactKey);
    }

    private static bool TryConfirmYesno(IGameObject npc, DateTime now)
    {
        if (!SelectYesnoHelper.TryGetVisible(out var yesno) ||
            Svc.Targets.Target?.GameObjectId != npc.GameObjectId ||
            SelectYesnoHelper.IsBlockedSystemPrompt(yesno) ||
            !SelectYesnoHelper.HasYesnoButtons(yesno))
        {
            return false;
        }

        if (now - lastConfirmUtc > TimeSpan.FromSeconds(2) && SelectYesnoHelper.PressYes(yesno))
        {
            lastConfirmUtc = now;
        }

        return true;
    }

    private static bool TravelToGateNpc(Module.GateType type) =>
        type == Module.GateType.AirForceOne
            ? TravelTo(SaucerTerritoryId, AirForceOneNpcPosition, AirForceOneNpcBaseId, 3f)
            : TravelTo(SaucerTerritoryId, EventSquareNpcPosition, EventSquareNpcBaseId, 3f);

    private static bool TravelTo(uint territoryId, Vector3 position, uint baseId, float range)
    {
        var key = $"{territoryId}:{baseId}";
        if (route != null && routeKey == key)
        {
            if (!route.IsCompleted)
            {
                return false;
            }

            var arrived = route.IsCompletedSuccessfully;
            route = null;
            lastRouteEndUtc = DateTime.UtcNow;
            return arrived;
        }

        StopRoute();
        if (Svc.ClientState.TerritoryType == territoryId && Vnavmesh.IsWithinHorizontalRange(position, range))
        {
            return true;
        }

        if (MappingTheRealm.IsPathing() || DateTime.UtcNow - lastRouteEndUtc < RouteRetryDelay)
        {
            return false;
        }

        routeKey = key;
        route = MappingTheRealm.PathToInteractable(territoryId, position, baseId, range);
        return false;
    }

    private static void StopRoute()
    {
        if (route is { IsCompleted: false })
        {
            MappingTheRealm.Stop();
            lastRouteEndUtc = DateTime.UtcNow;
        }

        route = null;
    }

    private static IGameObject? FindNearest(uint[] baseIds)
    {
        IGameObject? nearest = null;
        foreach (var baseId in baseIds)
        {
            var obj = ObjectHelper.FindNearestByBaseId(baseId);
            if (obj != null && (nearest == null || Player.DistanceTo(obj) < Player.DistanceTo(nearest)))
            {
                nearest = obj;
            }
        }

        return nearest;
    }

    private enum Phase
    {
        Waiting,
        Bell,
        Preparing,
        Travel,
        Joining,
        Playing,
        Resume
    }
}
