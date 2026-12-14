using Dalamud.Game.ClientState.Conditions;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using Saucy.ChocoboBreeding;
using Saucy.ChocoboRacing;
using Saucy.Framework;
using Saucy.IPC;
using Saucy.Mahjong;
using Saucy.Resources.Chat;
using Saucy.Resources.Games;
using System;
using System.Collections.Generic;
using System.Linq;
using static ECommons.GenericHelpers;
namespace Saucy.TripleTriad;

internal static class TriadCardTour
{
    public const int MinMatchLimit = 10;
    public const int MaxMatchLimit = 999;

    private const string ThrottleKey = "Saucy.CardTour";
    private const int StallMinutes = 15;
    private const int ReachMinutes = 5;
    private const int LeaveHallMinutes = 3;
    private const int RegisterSeconds = 30;
    private const int HandSize = 5;
    private const float HallTalkRange = 5f;

    private static TriadCardTourPlan plan = new(BuildRound);
    private static readonly HashSet<int> wonCards = [];
    private static (TriadRunMode RunMode, bool OnlyUnobtainedCards, bool UseSimmedDeck) savedSettings;
    private static GameNpcInfo? target;
    private static string? endMessage;
    private static bool isVisiting;
    private static bool isInterrupted;
    private static bool isDone;
    private static DateTime deadlineUtc;
    private static DateTime registerUntilUtc;
    private static int matches;
    private static int visitMatches;
    private static int visitWins;
    private static int matchesWithoutCard;

    public static bool IsRunning { get; private set; }

    public static bool IsAtHallDoor =>
        IsRunning && !isVisiting &&
        (endMessage != null ? TriadBattlehallDoor.IsInside : target != null && TriadBattleHall.IsBattleHallNpc(target) != TriadBattlehallDoor.IsInside);

    public static string Status
    {
        get
        {
            if (!IsRunning)
            {
                return GamesStrings.Stopped;
            }

            if (IsAtHallDoor)
            {
                return TriadBattlehallDoor.IsInside ? GamesStrings.LeavingTheBattlehall : GamesStrings.GoingToTheBattlehall;
            }

            if (!isVisiting || target == null)
            {
                return GamesStrings.ChoosingTheNextNPC;
            }

            return Loc.Format(TriadMapNavigation.IsNavigationActive ? GamesStrings.OnTheWayToX : GamesStrings.PlayingAgainstX, GetName(target));
        }
    }

    public static string Progress => Loc.Format(GamesStrings.CardTourProgressXCardsXMatchesXNPCsLeft, wonCards.Count, matches, plan.Left);

    public static bool HasWon(int cardId) => IsRunning && wonCards.Contains(cardId);

    public static void Start()
    {
        if (IsRunning)
        {
            return;
        }

        if (!MappingTheRealm.IsInstalled)
        {
            Svc.Chat.PrintError(ChatStrings.InstallOrUpdateMappingTheRealmToTravelToNPCsFromSaucy);
            return;
        }

        GameCardDB.Get().Refresh();
        wonCards.Clear();
        var missing = GameNpcDB.Get().mapNpcs.Values.Where(HasMissingCard).ToList();
        if (missing.Count == 0)
        {
            Svc.Chat.Print(ChatStrings.YouAlreadyHaveEveryCardFromNPCs);
            return;
        }

        GoldSaucerGateRunner.Stop();
        TriadBattlehallCup.Stop();
        if (BreedingRun.IsRunning)
        {
            BreedingRun.Stop();
        }

        GoldSaucerArcadeMachineHelper.DisableConflictingModules();
        TriadRunSession.StopAllAutomation(announce: false);
        savedSettings = (C.TriadRunMode, C.OnlyUnobtainedCards, C.UseSimmedDeck);
        C.UseSimmedDeck = true;

        plan = new(BuildRound);
        target = null;
        endMessage = null;
        isVisiting = false;
        isInterrupted = false;
        isDone = false;
        registerUntilUtc = default;
        matches = 0;
        IsRunning = true;
        var playable = missing.Count(IsPlayable);
        Svc.Chat.Print(Loc.Format(ChatStrings.CardTourStartedXNPCsXNotUnlocked, playable, missing.Count - playable));
    }

    public static void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;
        if (TriadBattlehallDoor.IsInside)
        {
            Vnavmesh.StopPath();
        }

        TriadRunSession.StopAllAutomation(announce: false);
        (C.TriadRunMode, C.OnlyUnobtainedCards, C.UseSimmedDeck) = savedSettings;
        C.Save();
        Svc.Chat.Print(Loc.Format(ChatStrings.CardTourOverXNewCardsXMatches, wonCards.Count, matches));
    }

    public static void OnMatchResult(bool isWin)
    {
        if (!IsRunning || !isVisiting || target == null)
        {
            return;
        }

        matches++;
        visitMatches++;
        visitWins += isWin ? 1 : 0;
        matchesWithoutCard++;
        foreach (var (cardId, drops) in TriadCardFarmSession.TempCardsWonList)
        {
            if (drops > 0 && wonCards.Add((int)cardId))
            {
                matchesWithoutCard = 0;
            }
        }

        SetDeadline(StallMinutes);
        if (TriadCardTourPlan.ShouldMoveOn(visitMatches, visitWins, matchesWithoutCard, C.TriadCardTourMatchLimit))
        {
            isDone = true;
            TriadRunSession.StopAfterCurrentMatch();
        }
    }

    public static void Tick()
    {
        if (!IsRunning || Svc.Condition[ConditionFlag.BetweenAreas] || !Player.Available)
        {
            return;
        }

        if (MahjongSession.IsEnabled || ChocoboRacingSession.IsEnabled || GoldSaucerGateRunner.IsRunning || BreedingRun.IsRunning || TriadBattlehallCup.IsRunning)
        {
            Stop();
            return;
        }

        if (isVisiting)
        {
            TickVisit();
            return;
        }

        if (DateTime.UtcNow < registerUntilUtc && TriadCardAutoRegister.HasCardToRegister())
        {
            return;
        }

        if (endMessage != null)
        {
            TickEnd(endMessage);
            return;
        }

        if (target == null && !ChooseTarget())
        {
            return;
        }

        TickReach(target!);
    }

    private static bool ChooseTarget()
    {
        target = plan.Next(static npcId => GameNpcDB.Get().mapNpcs.TryGetValue(npcId, out var info) && HasMissingCard(info)) is { } next
            ? GameNpcDB.Get().mapNpcs[next]
            : null;
        if (target == null)
        {
            End(GameNpcDB.Get().mapNpcs.Values.Any(HasMissingCard)
                ? ChatStrings.CardTourCannotPlayTheRemainingNPCs
                : ChatStrings.YouAlreadyHaveEveryCardFromNPCs);
            return false;
        }

        if (ChocoboRaceReader.GetMgp() is >= 0 and var mgp && mgp < target.matchFee)
        {
            target = null;
            End(ChatStrings.CardTourOutOfMGP);
            return false;
        }

        ResetVisit();
        SetDeadline(ReachMinutes);
        return true;
    }

    private static void TickReach(GameNpcInfo npcInfo)
    {
        var isHallNpc = TriadBattleHall.IsBattleHallNpc(npcInfo);
        if ((Svc.Condition[ConditionFlag.BoundByDuty56] && !TriadBattlehallDoor.IsInside) || (!isHallNpc && DutyConfirmHelper.IsQueued()))
        {
            SetDeadline(ReachMinutes);
            return;
        }

        if (DateTime.UtcNow > deadlineUtc)
        {
            SkipTarget(npcInfo, isHallNpc);
            return;
        }

        if (isHallNpc != TriadBattlehallDoor.IsInside)
        {
            if (isHallNpc)
            {
                TriadBattlehallDoor.TickEnter();
            }
            else
            {
                TriadBattlehallDoor.TickLeave();
            }

            return;
        }

        if (!Player.Interactable || IsOccupied() || MappingTheRealm.IsPathing() || (isHallNpc && !WalkToHallNpc(npcInfo)))
        {
            return;
        }

        var npc = TriadNpcDB.Get().FindByID(npcInfo.npcId);
        if (npc == null || !TriadMapNavigation.TryTravelAndPlay(npc, TriadNavigationGoal.FarmCards))
        {
            SkipTarget(npcInfo, isHallNpc: false);
            return;
        }

        isVisiting = true;
        isInterrupted = false;
        isDone = false;
        SetDeadline(StallMinutes);
    }

    private static bool WalkToHallNpc(GameNpcInfo npcInfo)
    {
        var position = ObjectHelper.FindNearestByBaseId(npcInfo.ENpcBaseId)?.Position ?? npcInfo.WorldPosition!.Value;
        if (Vnavmesh.IsWithinHorizontalRange(position, HallTalkRange))
        {
            Vnavmesh.StopPath();
            return true;
        }

        if (!Vnavmesh.IsMoving() && EzThrottler.Throttle($"{ThrottleKey}.Walk", 1000))
        {
            Vnavmesh.TryPathfindAndMoveCloseTo(position, false, HallTalkRange - 1f);
        }

        return false;
    }

    private static void TickVisit()
    {
        if (DutyConfirmHelper.IsQueued() || (Svc.Condition[ConditionFlag.BoundByDuty56] && !TriadBattlehallDoor.IsInside))
        {
            isInterrupted = true;
        }

        if (TriadRunSession.ModuleEnabled || TriadMapNavigation.IsNavigationActive)
        {
            if (TriadUiState.IsBoardVisible() || TriadRun.OptimizerInProgress)
            {
                SetDeadline(StallMinutes);
            }

            if (DateTime.UtcNow <= deadlineUtc)
            {
                return;
            }

            isDone = true;
        }

        EndVisit(target!);
    }

    private static void EndVisit(GameNpcInfo npcInfo)
    {
        isVisiting = false;
        TriadRunSession.StopAllAutomation(announce: false);
        registerUntilUtc = DateTime.UtcNow.AddSeconds(RegisterSeconds);
        if (isInterrupted && !isDone && HasMissingCard(npcInfo))
        {
            SetDeadline(ReachMinutes);
            return;
        }

        Svc.Log.Info($"[CardTour] {GetName(npcInfo)}: {visitMatches} matches, {visitWins} won, {wonCards.Count} new cards so far.");
        if (HasMissingCard(npcInfo))
        {
            Svc.Chat.Print(Loc.Format(ChatStrings.CardTourLeavesXForNowAfterXMatches, GetName(npcInfo), visitMatches));
        }

        plan.Leave(npcInfo.npcId, visitMatches);
        target = null;
    }

    private static void SkipTarget(GameNpcInfo npcInfo, bool isHallNpc)
    {
        target = null;
        if (!isHallNpc)
        {
            Svc.Chat.PrintError(Loc.Format(ChatStrings.CardTourLeavesXForNowAfterXMatches, GetName(npcInfo), visitMatches));
            plan.Leave(npcInfo.npcId, visitMatches);
            return;
        }

        Svc.Chat.PrintError(ChatStrings.CardTourSkipsTheBattlehallForNow);
        foreach (var hallNpc in GameNpcDB.Get().mapNpcs.Values.Where(TriadBattleHall.IsBattleHallNpc))
        {
            plan.Leave(hallNpc.npcId, 0);
        }
    }

    private static void End(string message)
    {
        endMessage = message;
        SetDeadline(LeaveHallMinutes);
    }

    private static void TickEnd(string message)
    {
        if (TriadBattlehallDoor.IsInside && DateTime.UtcNow <= deadlineUtc)
        {
            TriadBattlehallDoor.TickLeave();
            return;
        }

        Svc.Chat.Print(message);
        Stop();
        P.AnnounceFinishedRun();
    }

    private static IEnumerable<int> BuildRound() =>
        GameNpcDB.Get().mapNpcs.Values
            .Where(info => HasMissingCard(info) && IsPlayable(info))
            .Select(info => (Info: info, Strength: GetDeckStrength(TriadNpcDB.Get().FindByID(info.npcId)!.Deck)))
            .GroupBy(entry => entry.Info.TerritoryId)
            .OrderBy(zone => TriadBattleHall.IsBattleHallNpc(zone.First().Info))
            .ThenBy(zone => zone.Min(entry => entry.Strength))
            .SelectMany(zone => zone.OrderBy(entry => entry.Strength))
            .Select(entry => entry.Info.npcId);

    private static float GetDeckStrength(TriadDeck deck)
    {
        var pool = deck.unknownCardPool.Count > 0 ? deck.unknownCardPool.Average(TriadDeckOptimizer.GetCardScore) : 0f;
        return deck.knownCards.Sum(TriadDeckOptimizer.GetCardScore) + ((HandSize - deck.knownCards.Count) * pool);
    }

    private static bool HasMissingCard(GameNpcInfo info) =>
        info.rewardCards.Any(static cardId =>
            GameCardDB.Get().FindById(cardId) != null && !wonCards.Contains(cardId) && !TriadMemoryReads.TryIsCardOwned(cardId));

    private static bool IsPlayable(GameNpcInfo info) =>
        info.TerritoryId != 0 && info.WorldPosition != null &&
        TriadNpcDB.Get().FindByID(info.npcId) is { } npc && TriadNpcUnlockHelper.IsUnlocked(npc, out _);

    private static string GetName(GameNpcInfo info) => TriadNpcDB.Get().FindByID(info.npcId)?.Name ?? "?";

    private static void ResetVisit()
    {
        visitMatches = 0;
        visitWins = 0;
        matchesWithoutCard = 0;
    }

    private static void SetDeadline(int minutes) => deadlineUtc = DateTime.UtcNow.AddMinutes(minutes);
}
