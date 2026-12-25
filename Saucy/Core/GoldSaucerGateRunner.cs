using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.GameHelpers;
using Saucy.ChocoboBreeding;
using Saucy.ChocoboRacing;
using Saucy.Framework;
using Saucy.JumboCactpot;
using Saucy.IPC;
using Saucy.Mahjong;
using Saucy.MiniCactpot;
using Saucy.Resources.Chat;
using Saucy.Resources.Games;
using System;
using System.Numerics;
using System.Threading.Tasks;
namespace Saucy;

internal static unsafe partial class GoldSaucerGateRunner
{
    private const int EntryCloseMarginSeconds = 30;
    private const int GateBeforeTournamentSeconds = 600; // longest GATE play time plus the walk back
    private const int BellTripMinSeconds = 600;
    private const int CardTripMinSeconds = 180;
    private const int TravelMinutes = 2;
    private const int MaxFailedRoutes = 4;
    private const int SlotsAhead = 6;
    private const int PlayingSettleSeconds = 5;
    private const int PostConfirmWaitSeconds = 5;
    private const uint SaucerTerritoryId = 144;
    private const uint AirForceOneTerritoryId = 1335;
    private const uint AirForceOneNpcBaseId = 1031796;
    private const uint EventSquareNpcBaseId = 1010476;
    private static readonly TimeSpan RouteRetryDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DutyTransition = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan AwayDelay = TimeSpan.FromSeconds(15);

    private static readonly Vector3 AirForceOneNpcPosition = new(-55.109875f, 3.2676394f, -64.57151f);
    private static readonly Vector3 EventSquareNpcPosition = new(77.432045f, -5.000001f, -66.563446f);

    private static readonly uint[] EventNpcBaseIds = [1016306, 1031796, 1010476];

    private static Phase phase;
    private static Module.GateType gate;
    private static long handledSlot = -1;
    private static long skipNoticeSlot = -1;
    private static DateTime awaySinceUtc;
    private static ulong characterId;
    private static DateTime deadlineUtc;
    private static Task? route;
    private static string routeKey = string.Empty;
    private static DateTime lastRouteEndUtc;
    private static int failedRoutes;
    private static DateTime enteredGateUtc;
    private static DateTime lastConfirmUtc;
    private static DateTime lastCommenceUtc;
    private static DateTime joinStartedUtc;
    private static DateTime lastDutyActivityUtc;

    public static bool IsRunning { get; private set; }

    public static bool IsInDutyActivity => IsRunning && current?.Game switch
    {
        BetweenGatesActivity.ChocoboRacing or BetweenGatesActivity.ChocoboBreeding => ChocoboRacingSession.IsActive,
        BetweenGatesActivity.Mahjong => MahjongSession.IsActive,
        BetweenGatesActivity.MiniCactpot => MiniCactpotErrand.IsBusy,
        BetweenGatesActivity.JumboCactpot => JumboCactpotErrand.IsBusy,
        _ => false
    };

    public static bool PlaysTournamentsOnly => IsRunning && tournamentsOnly;

    public static bool IsInTournament => IsRunning && phase == Phase.Tournament;

    public static bool StopAfterCurrent { get; set; }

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
        Phase.Cards => GamesStrings.SellingSpareTripleTriadCards,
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
        if (TriadRunSession.ModuleEnabled || TriadBattlehallCup.IsRunning || TriadCardTour.IsRunning || TriadCupPrize.IsRunning || TriadSpareCards.IsRunning || (running == null && GoldSaucerArcadeMachineHelper.AnyEnabled()))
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
        StopAfterCurrent = false;
        phase = Phase.Waiting;
        handledSlot = -1;
        handledTournamentSlot = -1;
        isTournamentNext = false;
        skipNoticeSlot = -1;
        vipCardPausedUntilUtc = default;
        BetweenGatesList.Reset();
        characterId = Svc.PlayerState.ContentId;
        awaySinceUtc = DateTime.UtcNow - AwayDelay;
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
        TriadSpareCards.Stop();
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

        if (TriadOpenTournament.IsInside && phase != Phase.Tournament)
        {
            AdoptTournament();
        }

        if (Svc.Condition[ConditionFlag.WaitingForDutyFinder] && phase is not (Phase.Joining or Phase.Playing or Phase.Tournament) ||
            phase == Phase.Waiting && !IsInGoldSaucer && !IsOnBreedingErrand)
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

        if (phase == Phase.Travel && MappingTheRealm.IsWaitingForMap())
        {
            deadlineUtc = now.AddMinutes(TravelMinutes);
        }

        if (now >= deadlineUtc && phase != Phase.Resume)
        {
            GiveUpPhase(now);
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
                awaySinceUtc = now - AwayDelay;
                return;

            case Phase.Cards:
                if (TriadSpareCards.IsRunning)
                {
                    return;
                }

                phase = Phase.Waiting;
                return;

            case Phase.VipCard:
                TickVipCard(now);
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
                    joinStartedUtc = now;
                    deadlineUtc = now.AddMinutes(TournamentJoinMinutes);
                    return;
                }

                deadlineUtc = now.AddMinutes(TravelMinutes);
                phase = Phase.Travel;
                goto case Phase.Travel;

            case Phase.Travel:
                if (!TravelToGateNpc(gate))
                {
                    return;
                }

                phase = Phase.Joining;
                joinStartedUtc = now;
                // A flat 30 s ran out before the GATE NPC opened entry and the slot was never retried.
                deadlineUtc = now.AddSeconds(Math.Max(30, handledSlot + GoldSaucerGateTimeline.Predict(handledSlot).EntrySeconds - GoldSaucerGateTimeline.Now));
                return;

            case Phase.Joining:
                if (GateDirector.IsPlayerOnStage() || Svc.Condition[ConditionFlag.BoundByDuty95])
                {
                    StopRoute();
                    phase = Phase.Playing;
                    enteredGateUtc = now;
                    deadlineUtc = now.AddMinutes(13);
                    return;
                }

                if (WaitForPopUp(now, gate == Module.GateType.AirForceOne ? AirForceOneTerritoryId : 0, TimeSpan.FromSeconds(30)))
                {
                    return;
                }

                var eventNpc = FindNearest(EventNpcBaseIds);
                if (eventNpc != null &&
                    (ObjectHelper.HasNamePlateIcon(eventNpc) || TalkHelper.IsVisible() || SelectYesnoHelper.IsVisible()))
                {
                    TalkTo(eventNpc, "Saucy.GateRunner.Join", now);
                }
                else
                {
                    PersonalSpace.KeepNear(GetGateNpcPosition(gate));
                }

                return;

            case Phase.Tournament:
                TickTournament(now);
                return;

            case Phase.Playing:
                if (now - enteredGateUtc > TimeSpan.FromSeconds(PlayingSettleSeconds) && HasLeftGate())
                {
                    Resume(now);
                    return;
                }

                TalkHelper.TryAdvance("Saucy.GateRunner.Talk");
                return;

            case Phase.Resume:
                // Walking off first opened tournament packs at the GATE, then the spare-card trip ran back from there.
                if (now < deadlineUtc || (TriadSpareCards.HasPackToOpen && now - deadlineUtc < TimeSpan.FromSeconds(30)))
                {
                    return;
                }

                phase = Phase.Waiting;
                return;
        }
    }

    private static void GiveUpPhase(DateTime now)
    {
        switch (phase)
        {
            case Phase.Bell:
                RetainerBellTrip.Stop();
                phase = Phase.Waiting;
                return;

            case Phase.Cards:
                TriadSpareCards.Stop();
                phase = Phase.Waiting;
                return;

            case Phase.VipCard:
                GiveUpVipCard(now);
                return;

            case Phase.Tournament:
                GiveUpTournament();
                return;

            case Phase.Preparing when isTournamentNext:
                isTournamentNext = false;
                GiveUpTournament();
                return;

            case Phase.Playing:
                Resume(now);
                return;

            default:
                Svc.Chat.Print(ChatStrings.CouldNotEnterThisGATEWaitingForTheNextOne);
                StopRoute();
                phase = Phase.Waiting;
                return;
        }
    }

    private static void Resume(DateTime now)
    {
        StopRoute();
        phase = Phase.Resume;
        deadlineUtc = now.AddSeconds(4);
    }

    private static void TickWaiting(DateTime now)
    {
        if (StopAfterCurrent)
        {
            if (TryEndActivity())
            {
                Stop();
            }

            return;
        }

        var seconds = GoldSaucerGateTimeline.Now;
        var slot = seconds / GoldSaucerGateTimeline.SlotSeconds * GoldSaucerGateTimeline.SlotSeconds;
        var open = GoldSaucerGateTimeline.Predict(slot);
        var liveGate = GateDirector.GetCurrentGate();
        var isGateOpen = slot != handledSlot && IsSupported(open.Type) &&
                         (liveGate == Module.GateType.None || liveGate == open.Type) &&
                         seconds - slot < open.EntrySeconds - EntryCloseMarginSeconds;
        // Sign-up stays open about 28 minutes, so an open GATE no longer gets skipped for the tournament.
        var isGateFirst = isGateOpen && TriadOpenTournament.SecondsToSignUpEnd(seconds) > slot + open.EntrySeconds - seconds + GateBeforeTournamentSeconds;
        if (SecondsToTournament() == 0 && !isGateFirst)
        {
            handledTournamentSlot = TriadOpenTournament.GetSlot(seconds);
            isTournamentNext = true;
            phase = Phase.Preparing;
            deadlineUtc = now.AddSeconds(TriadOpenTournament.SecondsToSignUpEnd(seconds));
            Svc.Chat.Print(ChatStrings.OpenTournamentSignUpIsOpenGoingThereAfterTheCurrentRound);
            return;
        }

        if (isGateOpen)
        {
            handledSlot = slot;
            gate = open.Type;
            isTournamentNext = false;
            phase = Phase.Preparing;
            deadlineUtc = now.AddSeconds(slot + open.EntrySeconds - EntryCloseMarginSeconds - seconds);
            Svc.Chat.Print(Loc.Format(ChatStrings.XGATEIsStartingTravellingThereAfterTheCurrentRound, open.Name.Localized));
            return;
        }

        if (!tournamentsOnly && slot != skipNoticeSlot && seconds - slot < open.EntrySeconds && SkipReason(open.Type) is { } reason)
        {
            skipNoticeSlot = slot;
            Svc.Chat.Print(Loc.Format(ChatStrings.SkippingTheXGATEX, open.Name.Localized, reason));
        }

        if (ShouldUseVipCard())
        {
            if (!TryEndActivity())
            {
                return;
            }

            StopRoute();
            phase = Phase.VipCard;
            vipCardSinceUtc = now;
            vipCardsBefore = CountVipCards();
            deadlineUtc = now.AddSeconds(VipCardSeconds);
            return;
        }

        if (SecondsToNextSlot() >= CardTripMinSeconds && TriadSpareCards.ShouldVisitTrader)
        {
            if (!TryEndActivity())
            {
                return;
            }

            StopRoute();
            TriadSpareCards.Start();
            phase = Phase.Cards;
            deadlineUtc = now.AddMinutes(10);
            return;
        }

        if (ShouldVisitBell())
        {
            if (!TryEndActivity())
            {
                return;
            }

            StopRoute();
            RetainerBellTrip.Start(null, IsRoundRunning);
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
            TickCurrent(current, chosen);
            return;
        }

        if (chosen != null)
        {
            StartActivity(chosen, now);
            return;
        }

        candidate = null;
        var (nextGate, secondsToGate) = FindNextGate();
        if (tournamentsOnly || (C.GoldSaucerGates.JoinOpenTournaments && SecondsToTournament() <= secondsToGate))
        {
            if (TravelToOfficial())
            {
                PersonalSpace.KeepNear(TriadOpenTournament.OfficialPosition);
            }
        }
        else
        {
            if (TravelToGateNpc(nextGate))
            {
                PersonalSpace.KeepNear(GetGateNpcPosition(nextGate));
            }
        }
    }

    public static bool MayQueue(string moduleName) =>
        !Owns(moduleName) ||
        (phase == Phase.Waiting &&
         !StopAfterCurrent &&
         !AutoRetainerPause.IsBlocking &&
         !ShouldVisitBell() &&
         !ShouldUseVipCard() &&
         !BetweenGatesList.IsWaitingForRank(current!) &&
         BetweenGatesList.Choose(SecondsToNextEvent(), current) == current);

    public static bool Owns(string moduleName) => IsRunning && current != null && BetweenGatesList.GetModuleName(current.Game) == moduleName;

    private static bool OwnsBreeding => IsRunning && current?.Game == BetweenGatesActivity.ChocoboBreeding;

    private static bool IsOnBreedingErrand => OwnsBreeding && (BreedingRun.IsBusy || BreedingRun.IsRetrying);

    private static bool OwnsDutyActivity =>
        current?.Game is BetweenGatesActivity.ChocoboRacing or BetweenGatesActivity.ChocoboBreeding or BetweenGatesActivity.Mahjong;

    private static bool IsInGoldSaucer => GateDirector.InSaucer || GateDirector.InChocoboSquare;

    private static long SecondsToNextSlot() =>
        GoldSaucerGateTimeline.SlotSeconds - (GoldSaucerGateTimeline.Now % GoldSaucerGateTimeline.SlotSeconds);

    private static long SecondsToNextEvent() => Math.Min(FindNextGate().Seconds, SecondsToTournament());

    private static (Module.GateType Type, long Seconds) FindNextGate()
    {
        var seconds = GoldSaucerGateTimeline.Now;
        var slot = seconds / GoldSaucerGateTimeline.SlotSeconds * GoldSaucerGateTimeline.SlotSeconds;
        var open = GoldSaucerGateTimeline.Predict(slot);
        if (slot != handledSlot && IsSupported(open.Type) && seconds - slot < open.EntrySeconds - EntryCloseMarginSeconds)
        {
            return (open.Type, 0);
        }

        for (var i = 1; i <= SlotsAhead; i++)
        {
            var next = slot + (i * GoldSaucerGateTimeline.SlotSeconds);
            var type = GoldSaucerGateTimeline.Predict(next).Type;
            if (IsSupported(type))
            {
                return (type, next - seconds);
            }
        }

        return (Module.GateType.None, long.MaxValue);
    }

    private static void TickAway(DateTime now)
    {
        if (phase == Phase.Bell)
        {
            RetainerBellTrip.Stop();
        }

        TriadSpareCards.Stop();

        phase = Phase.Waiting;
        candidate = null;
        if (OwnsBreeding && !BreedingRun.IsRunning)
        {
            LeaveSwitchedOffActivity(current!);
        }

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

        if (now - awaySinceUtc <= AwayDelay)
        {
            return;
        }

        if (tournamentsOnly || SecondsToTournament() == 0)
        {
            TravelToOfficial();
        }
        else
        {
            TravelToEventSquare();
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

    public static bool CanEverPlay(Module.GateType type) =>
        type is Module.GateType.AirForceOne or Module.GateType.SliceIsRight or Module.GateType.AnyWayTheWindBlows;

    private static bool IsSupported(Module.GateType type) => !tournamentsOnly && IsChosen(type);

    public static bool IsChosen(Module.GateType type) => type switch
    {
        Module.GateType.AirForceOne => C.IsModuleEnabled(ModuleNames.AirForceOne),
        Module.GateType.SliceIsRight => C.IsModuleEnabled(ModuleNames.SliceIsRight) && BossMod.IsInstalled &&
                                        C.GoldSaucerGates.SliceIsRightAutoMovement,
        Module.GateType.AnyWayTheWindBlows => C.IsModuleEnabled(ModuleNames.AnyWayTheWindBlows) &&
                                              C.GoldSaucerGates.WindBlowsAutoMovement,
        _ => false
    };

    private static bool ShouldVisitBell() =>
        !tournamentsOnly &&
        C.GoldSaucerGates.RetainerBellTrips &&
        SecondsToNextSlot() >= BellTripMinSeconds &&
        RetainerBellTrip.CanStart;

    // A GATE the player switched on but that cannot be joined used to be skipped silently.
    private static string? SkipReason(Module.GateType type) => type switch
    {
        Module.GateType.SliceIsRight when C.IsModuleEnabled(ModuleNames.SliceIsRight) && !BossMod.IsInstalled => ChatStrings.GateSkipBossModNotLoaded,
        Module.GateType.SliceIsRight when C.IsModuleEnabled(ModuleNames.SliceIsRight) && !C.GoldSaucerGates.SliceIsRightAutoMovement => ChatStrings.GateSkipAutoMovementOff,
        Module.GateType.AnyWayTheWindBlows when C.IsModuleEnabled(ModuleNames.AnyWayTheWindBlows) && !C.GoldSaucerGates.WindBlowsAutoMovement => ChatStrings.GateSkipAutoMovementOff,
        _ => null
    };

    // Without the two ownership checks the runner accepts the player's own duty, or waits out their queue.
    private static bool WaitForPopUp(DateTime now, uint dutyTerritoryId, TimeSpan patience)
    {
        var isPopped = DutyConfirmHelper.IsVisible();
        if (!isPopped && !DutyConfirmHelper.IsQueued())
        {
            return false;
        }

        var isOurs = isPopped ? DutyConfirmHelper.IsFor(dutyTerritoryId) : lastConfirmUtc >= joinStartedUtc;
        if (isOurs)
        {
            deadlineUtc = now + patience;
        }

        if (isOurs && isPopped && now - lastCommenceUtc > TimeSpan.FromSeconds(2) && DutyConfirmHelper.TryCommence())
        {
            lastCommenceUtc = now;
            lastConfirmUtc = now;
        }

        return true;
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
            TravelTo(SaucerTerritoryId, npc.Position, npc.BaseId);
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
            ? TravelTo(SaucerTerritoryId, AirForceOneNpcPosition, AirForceOneNpcBaseId, PersonalSpace.WaitRange)
            : TravelToEventSquare();

    private static Vector3 GetGateNpcPosition(Module.GateType type) =>
        type == Module.GateType.AirForceOne ? AirForceOneNpcPosition : EventSquareNpcPosition;

    private static bool TravelToEventSquare() =>
        TravelTo(SaucerTerritoryId, EventSquareNpcPosition, EventSquareNpcBaseId, PersonalSpace.WaitRange);

    private static bool TravelTo(uint territoryId, Vector3 position, uint baseId, float range = 0f)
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
        var isNewTarget = routeKey != key;
        if (isNewTarget)
        {
            failedRoutes = 0;
        }

        if (Svc.ClientState.TerritoryType == territoryId && ObjectHelper.IsWithinHorizontalRange(position, range))
        {
            return true;
        }

        if (MappingTheRealm.IsPathing() || (!isNewTarget && DateTime.UtcNow - lastRouteEndUtc < RouteRetryDelay))
        {
            return false;
        }

        routeKey = key;
        // GATE NPCs aren't loaded between GATEs, and a route to a missing NPC fails on arrival.
        route = range > 0f
            ? MappingTheRealm.PathToArea(territoryId, position, range)
            : MappingTheRealm.PathToInteractable(territoryId, position, baseId);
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
        Cards,
        VipCard,
        Preparing,
        Travel,
        Joining,
        Playing,
        Tournament,
        Resume
    }
}
