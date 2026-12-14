using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using Lumina.Excel.Sheets;
using Saucy.Cactpot;
using Saucy.ChocoboBreeding;
using Saucy.ChocoboRacing;
using Saucy.CuffACur;
using Saucy.Framework;
using Saucy.IPC;
using Saucy.Mahjong;
using Saucy.Resources.Chat;
using Saucy.Resources.Games;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
namespace Saucy;

internal static unsafe class GoldSaucerGateRunner
{
    private const int ActivityCutoffSeconds = 120;
    private const int EntryCloseMarginSeconds = 30;
    private const int BellTripMinSeconds = 600;
    private const int StartMinutes = 4;
    private const int StallMinutes = 8;
    private const int EndMinutes = 3;
    private const int MaxFailedRoutes = 4;
    private const int DutyStallMinutes = 15;
    private const int TournamentJoinMinutes = 5;
    private const int TournamentPlayMinutes = 20;
    private const int SlotsAhead = 6;
    private const int PlayingSettleSeconds = 5;
    private const int PostConfirmWaitSeconds = 5;
    private const uint SaucerTerritoryId = 144;
    private const uint ChocoboSquareTerritoryId = 388;
    private const uint AirForceOneNpcBaseId = 1031796;
    private const uint EventSquareNpcBaseId = 1010476;
    private static readonly TimeSpan RouteRetryDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DutyTransition = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan AwayDelay = TimeSpan.FromSeconds(15);

    private static readonly Vector3 CuffPosition = new(27.477905f, -5f, -49.841244f);
    private static readonly Vector3 LimbPosition = new(26.67197f, 0.009055138f, 22.626127f);
    private static readonly Vector3 MinerPosition = new(32.80517f, 0.1999006f, 9.413593f);
    private static readonly Vector3 AirForceOneNpcPosition = new(-55.109875f, 3.2676394f, -64.57151f);
    private static readonly Vector3 EventSquareNpcPosition = new(77.432045f, -5.000001f, -66.563446f);

    private static readonly uint[] EventNpcBaseIds = [1016306, 1031796, 1010476];

    private static Phase phase;
    private static Module.GateType gate;
    private static long handledSlot = -1;
    private static long skipNoticeSlot = -1;
    private static BetweenGatesEntry? current;
    private static BetweenGatesEntry? candidate;
    private static DateTime candidateSinceUtc;
    private static DateTime lastAliveUtc;
    private static bool isEnding;
    private static DateTime endingSinceUtc;
    private static int roundsThisTurn;
    private static bool switchedOnCactpot;
    private static (TriadRunMode RunMode, bool OnlyUnobtainedCards) savedTriad;
    private static DateTime awaySinceUtc;
    private static ulong characterId;
    private static DateTime deadlineUtc;
    private static Task? route;
    private static string routeKey = string.Empty;
    private static DateTime lastRouteEndUtc;
    private static int failedRoutes;
    private static DateTime enteredGateUtc;
    private static DateTime lastConfirmUtc;
    private static DateTime lastDutyActivityUtc;
    private static long handledTournamentSlot = -1;
    private static bool isTournamentNext;
    private static bool enteredTournament;
    private static bool tournamentsOnly;

    public static bool IsRunning { get; private set; }

    public static bool IsInDutyActivity => IsRunning && current?.Game switch
    {
        BetweenGatesActivity.ChocoboRacing => ChocoboRacingSession.IsActive,
        BetweenGatesActivity.Mahjong => MahjongSession.IsActive,
        BetweenGatesActivity.MiniCactpot => MiniCactpot.MiniCactpotErrand.IsBusy,
        BetweenGatesActivity.JumboCactpot => JumboCactpot.JumboCactpotErrand.IsBusy,
        _ => false
    };

    public static bool PlaysTournamentsOnly => IsRunning && tournamentsOnly;

    public static bool IsInTournament => IsRunning && phase == Phase.Tournament;

    public static bool IsAtGate => IsRunning && phase is (Phase.Travel or Phase.Joining or Phase.Playing or Phase.Tournament);

    public static string Status => !IsRunning ? GamesStrings.Stopped : phase switch
    {
        Phase.Waiting when !IsInGoldSaucer && !Svc.Condition[ConditionFlag.BoundByDuty56] => GamesStrings.GoingBackToTheGoldSaucer,
        Phase.Waiting when tournamentsOnly => TriadOpenTournament.SignUpStatus,
        Phase.Waiting when current != null => $"{GamesStrings.BetweenGATEs}: {BetweenGatesList.GetName(current.Game)} ({BetweenGatesList.Describe(current)})",
        Phase.Waiting => GamesStrings.BetweenGATEs,
        Phase.Preparing => GamesStrings.FinishingTheCurrentRound,
        Phase.Travel or Phase.Joining => GamesStrings.TravellingToGATE,
        Phase.Playing => GamesStrings.PlayingGATE,
        Phase.Tournament => GamesStrings.AtTheOpenTournament,
        Phase.Resume => GamesStrings.ReturningToBetweenGATEActivity,
        Phase.Bell => GamesStrings.VisitingASummoningBell,
        _ => GamesStrings.Running
    };

    public static bool Start(bool onlyTournaments = false)
    {
        if (IsRunning)
        {
            if (tournamentsOnly == onlyTournaments)
            {
                return true;
            }

            Stop();
        }

        if (!MappingTheRealm.IsInstalled)
        {
            Svc.Chat.Print(ChatStrings.TheGATERunnerNeedsMappingTheRealm);
            return false;
        }

        ChocoboRacingSession.StopForConflict(ModuleDisplayNames.GateRunner);
        MahjongSession.StopForConflict(ModuleDisplayNames.GateRunner);
        var entries = C.GoldSaucerGates.BetweenGatesGames;
        var running = onlyTournaments ? null : entries.Find(static entry => BetweenGatesList.GetMachine(entry.Game) is { } machine && GoldSaucerArcadeMachineHelper.IsEnabled(machine));
        if (TriadRunSession.ModuleEnabled || (running == null && GoldSaucerArcadeMachineHelper.AnyEnabled()))
        {
            Svc.Chat.Print(ChatStrings.StopTheOtherGameAutomationBeforeStartingTheGATERunner);
            return false;
        }

        tournamentsOnly = onlyTournaments;
        if (!onlyTournaments &&
            !IsSupported(Module.GateType.AirForceOne) &&
            !IsSupported(Module.GateType.SliceIsRight) &&
            !IsSupported(Module.GateType.AnyWayTheWindBlows) &&
            !C.GoldSaucerGates.JoinOpenTournaments &&
            entries.Count == 0)
        {
            Svc.Chat.Print(ChatStrings.EnableAirForceOneOrAutomaticMovementForAnEnabledGATEBeforeSt);
            return false;
        }

        IsRunning = true;
        phase = Phase.Waiting;
        handledSlot = -1;
        handledTournamentSlot = -1;
        isTournamentNext = false;
        skipNoticeSlot = -1;
        BetweenGatesList.Reset();
        characterId = Svc.PlayerState.ContentId;
        awaySinceUtc = default;
        candidate = null;
        current = null;
        if (running != null)
        {
            SetCurrent(running);
        }

        Svc.Chat.Print(onlyTournaments ? ChatStrings.PlayingOpenTournamentsUntilYouStop : ChatStrings.GATERunnerStarted);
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
        TriadOpenTournament.End();
        RetainerBellTrip.Stop();
        if (current != null && BetweenGatesList.GetMachine(current.Game) is { } machine && IsArcadeMinigameActive())
        {
            ArcadeMachineSession.RequestShutdown(machine);
            current = null;
            Svc.Chat.Print(ChatStrings.GATERunnerStoppedFinishingTheCurrentRoundFirst);
            return;
        }

        StopActivity();
        Svc.Chat.Print(tournamentsOnly ? ChatStrings.StoppedPlayingOpenTournaments : ChatStrings.GATERunnerStopped);
    }

    public static void Tick()
    {
        if (!IsRunning)
        {
            return;
        }

        TrackActivity();
        if (OwnsDutyActivity)
        {
            if (IsInDutyActivity)
            {
                lastDutyActivityUtc = DateTime.UtcNow;
            }

            if (IsActivityOn() && IsStalled())
            {
                BetweenGatesList.Fail(current!);
                StopActivity();
            }
            else if (IsActivityOn() && DateTime.UtcNow - lastDutyActivityUtc < DutyTransition)
            {
                return;
            }
        }

        if (Svc.Condition[ConditionFlag.BetweenAreas])
        {
            return;
        }

        if (Svc.Condition[ConditionFlag.WaitingForDutyFinder] && phase is not (Phase.Joining or Phase.Playing or Phase.Tournament) ||
            phase == Phase.Waiting && !IsInGoldSaucer)
        {
            TickAway(DateTime.UtcNow);
            return;
        }

        awaySinceUtc = default;
        if (phase != Phase.Waiting)
        {
            candidate = null;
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

        if (now >= deadlineUtc && phase == Phase.Tournament)
        {
            GiveUpTournament();
            return;
        }

        if (now >= deadlineUtc && phase != Phase.Resume)
        {
            if (phase == Phase.Playing)
            {
                StopRoute();
                phase = Phase.Resume;
                deadlineUtc = now.AddSeconds(4);
            }
            else if (phase == Phase.Preparing && isTournamentNext)
            {
                isTournamentNext = false;
                GiveUpTournament();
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
                if (RetainerBellTrip.IsActive)
                {
                    return;
                }

                phase = Phase.Waiting;
                return;

            case Phase.Preparing:
                if (!TryEndActivity())
                {
                    return;
                }

                if (isTournamentNext)
                {
                    isTournamentNext = false;
                    enteredTournament = false;
                    phase = Phase.Tournament;
                    deadlineUtc = now.AddMinutes(TournamentJoinMinutes);
                    return;
                }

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

            case Phase.Tournament:
                TickTournament(now);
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

                phase = Phase.Waiting;
                return;
        }
    }

    private static void TickTournament(DateTime now)
    {
        if (TriadOpenTournament.IsInside)
        {
            if (!enteredTournament)
            {
                enteredTournament = true;
                deadlineUtc = now.AddMinutes(TournamentPlayMinutes);
                StopRoute();
                C.GoldSaucerGates.LastOpenTournamentSlot[Svc.PlayerState.ContentId] = handledTournamentSlot;
                TriadOpenTournament.Begin();
            }

            TriadOpenTournament.TickInside();
            return;
        }

        if (enteredTournament)
        {
            if (tournamentsOnly)
            {
                handledTournamentSlot = -1;
            }

            TriadOpenTournament.End();
            phase = Phase.Resume;
            deadlineUtc = now.AddSeconds(4);
            return;
        }

        if (DutyConfirmHelper.IsVisible() || DutyConfirmHelper.IsQueued())
        {
            if (now - lastConfirmUtc > TimeSpan.FromSeconds(2) && DutyConfirmHelper.TryCommence())
            {
                lastConfirmUtc = now;
            }

            // The pop-up only comes once the tournament fills up, which can take most of the sign-up time.
            deadlineUtc = now.AddMinutes(1);
            return;
        }

        if (Svc.Targets.Target?.BaseId == TriadOpenTournament.OfficialBaseId && SelectStringHelper.TryGetVisibleSelectString(out var menu))
        {
            if (EzThrottler.Throttle("Saucy.GateRunner.TournamentMenu", 1000))
            {
                SelectStringHelper.TrySelectEntry(menu, 0);
            }

            return;
        }

        if (ObjectHelper.FindNearestByBaseId(TriadOpenTournament.OfficialBaseId) is { } official)
        {
            TalkTo(official, "Saucy.GateRunner.Tournament", now);
        }
        else
        {
            TravelTo(SaucerTerritoryId, TriadOpenTournament.OfficialPosition, TriadOpenTournament.OfficialBaseId, 3f);
        }
    }

    private static void GiveUpTournament()
    {
        StopRoute();
        TriadOpenTournament.End();
        phase = Phase.Waiting;
        var reason = Svc.Party.Length > 1
            ? Svc.Data.GetExcelSheet<LogMessage>().GetRow(TriadOpenTournament.PartyRefusalLogMessageRow).Text.ToString()
            : string.Empty;
        Svc.Chat.Print($"{ChatStrings.CouldNotPlayTheOpenTournamentTryingTheNextOne} {reason}".TrimEnd());
    }

    private static long SecondsToTournament()
    {
        var seconds = GoldSaucerGateTimeline.Now;
        return !tournamentsOnly && !C.GoldSaucerGates.JoinOpenTournaments ? long.MaxValue
            : TriadOpenTournament.IsSignUpOpen(seconds) && !HasPlayedTournament(TriadOpenTournament.GetSlot(seconds)) ? 0
            : TriadOpenTournament.SecondsToNextSlot(seconds);
    }

    private static bool HasPlayedTournament(long slot) =>
        slot == handledTournamentSlot ||
        (!tournamentsOnly && C.GoldSaucerGates.LastOpenTournamentSlot.GetValueOrDefault(Svc.PlayerState.ContentId) == slot);

    private static void TickWaiting(DateTime now)
    {
        var seconds = GoldSaucerGateTimeline.Now;
        if (SecondsToTournament() == 0)
        {
            handledTournamentSlot = TriadOpenTournament.GetSlot(seconds);
            isTournamentNext = true;
            phase = Phase.Preparing;
            deadlineUtc = now.AddSeconds(TriadOpenTournament.SecondsToSignUpEnd(seconds));
            StopRoute();
            Svc.Chat.Print(ChatStrings.OpenTournamentSignUpIsOpenGoingThereAfterTheCurrentRound);
            return;
        }

        var slot = seconds / GoldSaucerGateTimeline.SlotSeconds * GoldSaucerGateTimeline.SlotSeconds;
        var open = GoldSaucerGateTimeline.Predict(slot);
        var liveGate = GateDirector.GetCurrentGate();
        if (slot != handledSlot && IsSupported(open.Type) &&
            (liveGate == Module.GateType.None || liveGate == open.Type) &&
            seconds - slot < open.EntrySeconds - EntryCloseMarginSeconds)
        {
            handledSlot = slot;
            gate = open.Type;
            isTournamentNext = false;
            phase = Phase.Preparing;
            deadlineUtc = now.AddSeconds(slot + open.EntrySeconds - EntryCloseMarginSeconds - seconds);
            StopRoute();
            Svc.Chat.Print(Loc.Format(ChatStrings.XGATEIsStartingTravellingThereAfterTheCurrentRound, open.Name.Localized));
            return;
        }

        if (!tournamentsOnly && slot != skipNoticeSlot && seconds - slot < open.EntrySeconds && SkipReason(open.Type) is { } reason)
        {
            skipNoticeSlot = slot;
            Svc.Chat.Print(Loc.Format(ChatStrings.SkippingTheXGATEX, open.Name.Localized, reason));
        }

        var next = GoldSaucerGateTimeline.Predict(slot + GoldSaucerGateTimeline.SlotSeconds);
        var nextIsSupported = IsSupported(next.Type);
        var nextIsClose = slot + GoldSaucerGateTimeline.SlotSeconds - seconds <= ActivityCutoffSeconds;
        if (ShouldVisitBell(SecondsToNextSlot()))
        {
            if (!TryEndActivity())
            {
                return;
            }

            StopRoute();
            RetainerBellTrip.Start((SaucerTerritoryId, EventSquareNpcPosition, EventSquareNpcBaseId), IsRoundRunning);
            if (RetainerBellTrip.IsActive)
            {
                phase = Phase.Bell;
                deadlineUtc = now.AddMinutes(20);
            }

            return;
        }

        if (failedRoutes >= MaxFailedRoutes && (current ?? candidate) is { } unreachable)
        {
            failedRoutes = 0;
            candidate = null;
            BetweenGatesList.Fail(unreachable, restNow: true);
            StopActivity();
            return;
        }

        var chosen = tournamentsOnly ? null : BetweenGatesList.Choose(SecondsToNextEvent(), current);
        if (current != null)
        {
            if (chosen != current)
            {
                TryEndActivity();
            }
            else if (!isEnding && !IsActivityOn())
            {
                LeaveSwitchedOffActivity(current);
            }
            else if (isEnding)
            {
                TryEndActivity();
            }
            else if (IsStalled())
            {
                BetweenGatesList.Fail(current);
                StopActivity();
            }
            else if (current.Game == BetweenGatesActivity.MiniCactpot)
            {
                TickCactpot(current);
            }
            else if (current.Game == BetweenGatesActivity.JumboCactpot)
            {
                TickJumbo(current);
            }

            return;
        }

        if (chosen != null)
        {
            StartActivity(chosen, now);
            return;
        }

        candidate = null;
        if (tournamentsOnly || SecondsToTournament() <= ActivityCutoffSeconds)
        {
            TravelTo(SaucerTerritoryId, TriadOpenTournament.OfficialPosition, TriadOpenTournament.OfficialBaseId, 3f);
        }
        else
        {
            TravelToGateNpc(nextIsSupported && nextIsClose ? next.Type : Module.GateType.SliceIsRight);
        }
    }

    public static bool MayQueue(string moduleName) =>
        !Owns(moduleName) ||
        (phase == Phase.Waiting &&
         !AutoRetainerPause.IsBlocking &&
         !ShouldVisitBell(SecondsToNextSlot()) &&
         !BetweenGatesList.IsWaitingForRank(current!) &&
         BetweenGatesList.Choose(SecondsToNextEvent(), current) == current);

    public static bool Owns(string moduleName) => IsRunning && current != null && BetweenGatesList.GetModuleName(current.Game) == moduleName;

    private static bool OwnsDutyActivity => current?.Game is BetweenGatesActivity.ChocoboRacing or BetweenGatesActivity.Mahjong;

    private static bool IsInGoldSaucer => GateDirector.InSaucer || GateDirector.InChocoboSquare;

    private static long SecondsToNextSlot() =>
        GoldSaucerGateTimeline.SlotSeconds - (GoldSaucerGateTimeline.Now % GoldSaucerGateTimeline.SlotSeconds);

    private static long SecondsToNextEvent() => Math.Min(SecondsToNextSupportedGate(), SecondsToTournament());

    private static long SecondsToNextSupportedGate()
    {
        var seconds = GoldSaucerGateTimeline.Now;
        var slot = seconds / GoldSaucerGateTimeline.SlotSeconds * GoldSaucerGateTimeline.SlotSeconds;
        var open = GoldSaucerGateTimeline.Predict(slot);
        if (slot != handledSlot && IsSupported(open.Type) && seconds - slot < open.EntrySeconds - EntryCloseMarginSeconds)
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

    private static void TickAway(DateTime now)
    {
        if (phase == Phase.Bell)
        {
            RetainerBellTrip.Stop();
        }

        phase = Phase.Waiting;
        candidate = null;
        if (!TryEndActivity())
        {
            return;
        }

        // A route that is already under way changes areas and casts, so only a duty may end it.
        if (Svc.Condition[ConditionFlag.WaitingForDutyFinder] || Svc.Condition[ConditionFlag.BoundByDuty56] ||
            (route == null && !IsFreeToTravel()) || awaySinceUtc == default)
        {
            StopRoute();
            awaySinceUtc = now;
            return;
        }

        if (now - awaySinceUtc > AwayDelay)
        {
            TravelTo(SaucerTerritoryId, EventSquareNpcPosition, EventSquareNpcBaseId, 3f);
        }
    }

    // After a character change the runner would pull the other character to the Gold Saucer.
    private static bool IsFreeToTravel() =>
        Svc.PlayerState.ContentId == characterId &&
        Player.Interactable &&
        !Svc.Condition[ConditionFlag.InDutyQueue] &&
        !Svc.Condition[ConditionFlag.InCombat] &&
        !Svc.Condition[ConditionFlag.BetweenAreas] &&
        !ECommons.GenericHelpers.IsOccupied();

    private static bool HasLeftGate() =>
        gate == Module.GateType.AirForceOne
            ? !Svc.Condition[ConditionFlag.BoundByDuty95]
            : !GateDirector.IsPlayerOnStage();

    private static bool IsSupported(Module.GateType type) => !tournamentsOnly && type switch
    {
        Module.GateType.AirForceOne => C.IsModuleEnabled(ModuleNames.AirForceOne),
        Module.GateType.SliceIsRight => C.IsModuleEnabled(ModuleNames.SliceIsRight) && BossMod.IsInstalled &&
                                        C.GoldSaucerGates.SliceIsRightAutoMovement,
        Module.GateType.AnyWayTheWindBlows => C.IsModuleEnabled(ModuleNames.AnyWayTheWindBlows) &&
                                              C.GoldSaucerGates.WindBlowsAutoMovement,
        _ => false
    };

    private static bool ShouldVisitBell(long secondsToNextGate) =>
        !tournamentsOnly &&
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

    private static bool IsRoundRunning() =>
        IsArcadeMinigameActive() || GoldSaucerRewardHelper.IsVisible() || uiReaderGamesResults.HasResultsUI;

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

            case BetweenGatesActivity.ChocoboRacing:
                RaceChocobo.RequestOnce();
                if (RaceChocobo.Progress.Rank > 0)
                {
                    EnableActivity(entry);
                }
                else if (RaceChocobo.IsLoaded)
                {
                    BetweenGatesList.Fail(entry, restNow: true);
                }

                return;

            case BetweenGatesActivity.Mahjong:
                if (!MahjongSources.TablePositions.TryGetValue(C.Mahjong.Source, out var table) ||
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
                    TravelTo(SaucerTerritoryId, table, C.Mahjong.Source, 3f);
                }

                return;

            case BetweenGatesActivity.MiniCactpot:
                MiniCactpot.MiniCactpotErrand.Begin();
                switchedOnCactpot = !C.IsModuleEnabled(ModuleNames.MiniCactpot);
                EnableActivity(entry);
                return;

            case BetweenGatesActivity.JumboCactpot when !MappingTheRealm.IsPathing():
                switchedOnCactpot = !C.IsModuleEnabled(ModuleNames.JumboCactpot);
                EnableActivity(entry);
                JumboCactpot.JumboCactpotErrand.Begin();
                return;

            case BetweenGatesActivity.JumboCactpot:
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
            TravelTo(territoryId, position, baseIds[0], 1f);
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

    private static void TickCactpot(BetweenGatesEntry entry)
    {
        if (MiniCactpot.MiniCactpotErrand.IsBusy)
        {
            return;
        }

        if (MiniCactpot.MiniCactpotErrand.IsFinished)
        {
            BetweenGatesList.FinishCactpot(entry);
            StopActivity();
            return;
        }

        if (ObjectHelper.FindNearestByBaseId(CactpotNpcs.MiniBrokerBaseId) is { } broker && ObjectHelper.IsInInteractRange(broker))
        {
            StopRoute();
            if (ObjectHelper.TryInteractWithObject(broker, "Saucy.GateRunner.Cactpot"))
            {
                MiniCactpot.MiniCactpotErrand.OnAsked();
            }
        }
        else
        {
            TravelTo(SaucerTerritoryId, MiniCactpot.MiniCactpotErrand.BrokerPosition, CactpotNpcs.MiniBrokerBaseId,
                MiniCactpot.MiniCactpotErrand.BrokerRange);
        }
    }

    private static void TickJumbo(BetweenGatesEntry entry)
    {
        if (!JumboCactpot.JumboCactpotErrand.IsOver)
        {
            return;
        }

        if (JumboCactpot.JumboCactpotErrand.IsFinished)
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
            MiniCactpot.MiniCactpotErrand.Tick();
        }
        else if (current.Game == BetweenGatesActivity.JumboCactpot)
        {
            JumboCactpot.JumboCactpotErrand.Tick();
        }

        if (BetweenGatesList.CountRounds(current))
        {
            roundsThisTurn++;
            lastAliveUtc = DateTime.UtcNow;
        }
        else if (Svc.Condition[ConditionFlag.InDutyQueue] || Svc.Condition[ConditionFlag.WaitingForDutyFinder] ||
                 ChocoboRacingSession.IsInRace || MahjongSession.IsInMatch || TriadUiState.IsBoardVisible() ||
                 (BetweenGatesList.GetMachine(current.Game) is { } machine && GoldSaucerArcadeFakeBreak.IsActive(machine)))
        {
            lastAliveUtc = DateTime.UtcNow;
        }

        BetweenGatesList.RefreshRank(current);
    }

    private static bool IsStalled() =>
        DateTime.UtcNow - lastAliveUtc > TimeSpan.FromMinutes(OwnsDutyActivity ? DutyStallMinutes : StallMinutes);

    private static bool IsActivityOn() =>
        current!.Game == BetweenGatesActivity.TripleTriad
            ? TriadRunSession.ModuleEnabled || TriadMapNavigation.IsNavigationActive
            : C.IsModuleEnabled(BetweenGatesList.GetModuleName(current.Game));

    private static void LeaveSwitchedOffActivity(BetweenGatesEntry entry)
    {
        // The card run also counts cards that dropped but are not registered yet, which the owned list misses.
        if (entry.Game == BetweenGatesActivity.TripleTriad && entry.UntilAllCards && roundsThisTurn > 0)
        {
            BetweenGatesList.Finish(entry);
        }
        else
        {
            BetweenGatesList.Fail(entry);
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
            BetweenGatesActivity.MiniCactpot => MiniCactpot.MiniCactpotErrand.IsBusy,
            BetweenGatesActivity.JumboCactpot => JumboCactpot.JumboCactpotErrand.IsBusy,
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
            JumboCactpot.JumboCactpotBrokerPath.Abort();
        }

        if (entry.Game == BetweenGatesActivity.TripleTriad)
        {
            TriadRunSession.StopAllAutomation(announce: false);
            (C.TriadRunMode, C.OnlyUnobtainedCards) = savedTriad;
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
            failedRoutes = arrived ? 0 : failedRoutes + 1;
            route = null;
            lastRouteEndUtc = DateTime.UtcNow;
            return arrived;
        }

        StopRoute();
        if (routeKey != key)
        {
            failedRoutes = 0;
        }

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
        Tournament,
        Resume
    }
}
