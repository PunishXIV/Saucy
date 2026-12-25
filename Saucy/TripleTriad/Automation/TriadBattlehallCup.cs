using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel;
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
using System.Text.RegularExpressions;
namespace Saucy.TripleTriad;

internal static unsafe partial class TriadBattlehallCup
{
    public const uint RecordkeeperBaseId = 1010479;
    public const uint AcceptPrizeRow = 49; // Accept your prize?
    private static readonly uint[] AssistantBaseIds = [1016301, 1016302, 1016303, 1016304];

    private const string CupSheet = "custom/002/CmnGscTripleTriadCup_00247";
    private const uint CupEnterRow = 4; // Enter the current tournament.
    private const uint CupRankingsRow = 6; // Ask about tournament rankings.
    private const uint CupNothingRow = 9; // Nothing.
    private const uint CupEnterQuestionRow = 11; // Enter <tournament>?
    private const uint CupUpcomingRow = 60; // Ask about the upcoming tournament.
    private const uint CupUpcomingNothingRow = 62; // Nothing.
    private const string MatchingSheet = "custom/003/CmnGscTripleTriadMatching_00370";
    private const uint MatchingTournamentRow = 3; // Sign up for tournament matching.
    private const uint MatchingQuestionRow = 10; // Sign up for tournament matching?

    private const int RequestTournamentValueIndex = 2;
    private const int RequestMatchesValueIndex = 110;
    private const int ResultPointsValueIndex = 8;
    private const int ResultMatchesValueIndex = 14;

    // shortcut: from the one cup seen (2026-12-08 to 12-15), a cup the game moves needs a new start here.
    private const long KnownStartSeconds = 1796716800;
    private const long WeekSeconds = 604800;

    private const string ThrottleKey = "Saucy.BattlehallCup";
    private const int ClickMs = 1000;
    private const int EnterMinutes = 5;
    private const int TalkMinutes = 4;
    private const int LeaveMinutes = 3;
    private const int MaxJoinAttempts = 3;
    private const int MaxReturns = 2;

    private static Step step;
    private static DateTime deadlineUtc;
    private static (TriadRunMode RunMode, bool OnlyUnobtainedCards) savedSettings;
    private static bool isTriadOn;
    private static bool wasInside;
    private static bool isSignedUp;
    private static bool isCupMatch;
    private static bool isResultRead;
    private static int joinAttempts;
    private static int returns;
    private static int? matchesLeft;
    private static int played;
    private static int won;
    private static uint points;

    public static bool IsRunning { get; private set; }

    public static bool IsTalking => IsRunning && step != Step.Waiting;

    public static string Status => !IsRunning
        ? GamesStrings.Stopped
        : step switch
        {
            Step.Entering => GamesStrings.GoingToTheBattlehall,
            Step.SigningUp or Step.Joining => GamesStrings.SigningUpForTheCup,
            Step.Leaving => GamesStrings.LeavingTheBattlehall,
            _ when isNpcVisit => GamesStrings.PlayingAnNPCWhileWaiting,
            _ when IsMatchActive() => GamesStrings.PlayingACupMatch,
            _ => GamesStrings.WaitingForAnOpponent
        };

    public static string Progress => matchesLeft is { } left
        ? Loc.Format(GamesStrings.CupProgressXPlayedXWonXPointsXLeft, played, won, points, left)
        : string.Empty;

    public static (bool IsHeld, long ChangesAt) GetSchedule(long now)
    {
        var week = (now - KnownStartSeconds) / WeekSeconds;
        return (week % 2 == 0, KnownStartSeconds + (week + 1) * WeekSeconds);
    }

    private static bool IsOnMatchingList => Svc.Condition[ConditionFlag.RegisteringForTripleTriadMatch];

    public static void Start()
    {
        if (IsRunning)
        {
            return;
        }

        if (Svc.PlayerState.CurrentWorld.RowId != Svc.PlayerState.HomeWorld.RowId)
        {
            Svc.Chat.PrintError(ChatStrings.TheBattlehallCupOnlyWorksOnYourHomeWorld);
            return;
        }

        if (!MappingTheRealm.IsInstalled)
        {
            Svc.Chat.PrintError(ChatStrings.InstallOrUpdateMappingTheRealmToTravelToNPCsFromSaucy);
            return;
        }

        GoldSaucerGateRunner.Stop();
        TriadCardTour.Stop();
        TriadCupPrize.Stop();
        if (BreedingRun.IsRunning)
        {
            BreedingRun.Stop();
        }

        GoldSaucerArcadeMachineHelper.DisableConflictingModules();
        TriadRunSession.StopAllAutomation(announce: false);
        savedSettings = (C.TriadRunMode, C.OnlyUnobtainedCards);
        C.TriadRunMode = TriadRunMode.None;

        isTriadOn = false;
        isNpcVisit = false;
        failedNpcVisits = 0;
        awaitsCupMatch = false;
        wasInside = false;
        isSignedUp = false;
        isCupMatch = false;
        isResultRead = false;
        joinAttempts = 0;
        returns = 0;
        matchesLeft = null;
        played = 0;
        won = 0;
        points = 0;
        SetStep(Step.Entering, EnterMinutes);
        IsRunning = true;
        Svc.Chat.Print(ChatStrings.PlayingTheBattlehallCup);
    }

    public static void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;
        TriadBattlehallDoor.StopWalk();
        TriadRunSession.StopAllAutomation(announce: false);
        (C.TriadRunMode, C.OnlyUnobtainedCards) = savedSettings;
        Svc.Chat.Print(Loc.Format(ChatStrings.BattlehallCupStoppedXPlayedXWonXPoints, played, won, points));
        if (TriadBattlehallDoor.IsInside && IsOnMatchingList)
        {
            Svc.Chat.PrintError(ChatStrings.YouAreStillOnTheMatchingList);
        }
    }

    public static void Tick()
    {
        if (!IsRunning || Svc.Condition[ConditionFlag.BetweenAreas] || !Player.Available)
        {
            return;
        }

        if (MahjongSession.IsEnabled || ChocoboRacingSession.IsEnabled || GoldSaucerGateRunner.IsRunning || BreedingRun.IsRunning ||
            TriadCupPrize.IsRunning || (isTriadOn && !isNpcVisit && !TriadRunSession.ModuleEnabled))
        {
            Stop();
            return;
        }

        ReadMatchWindows();
        if (TriadBattlehallDoor.IsInside)
        {
            wasInside = true;
            TickInside();
        }
        else
        {
            TickOutside();
        }

        if (step == Step.Entering && MappingTheRealm.IsWaitingForMap())
        {
            SetStep(Step.Entering, EnterMinutes);
        }

        if (IsRunning && DateTime.UtcNow > deadlineUtc)
        {
            GiveUp();
        }
    }

    private static void TickOutside()
    {
        if (wasInside)
        {
            wasInside = false;
            isTriadOn = false;
            isNpcVisit = false;
            TriadRunSession.ModuleEnabled = false;
            if (step == Step.Leaving || matchesLeft == 0 || ++returns > MaxReturns)
            {
                Stop();
                return;
            }

            SetStep(Step.Entering, EnterMinutes);
        }

        TriadBattlehallDoor.TickEnter();
    }

    private static void TickInside()
    {
        if (isNpcVisit)
        {
            TickNpcVisit();
            return;
        }

        // An opponent can be found while the assistant is still talking.
        if (IsOnMatchingList && TalkHelper.IsVisible())
        {
            TalkHelper.TryAdvance($"{ThrottleKey}.Talk");
            return;
        }

        if (IsMatchActive())
        {
            SetStep(Step.Waiting);
            TurnTriadOn();
            KeepDeckReady();
            return;
        }

        if (matchesLeft == 0 && step != Step.Leaving)
        {
            SetStep(Step.Leaving, LeaveMinutes);
        }

        if (step == Step.Leaving)
        {
            TriadBattlehallDoor.TickLeave();
            return;
        }

        var assistant = FindNearestAssistant();
        if (IsOnMatchingList)
        {
            SetStep(Step.Waiting);
            joinAttempts = 0;
            TurnTriadOn();
            StopVisitsAfterMissedMatch();
            if (TryVisitNpc())
            {
                return;
            }

            KeepDeckReady();
            if (assistant != null)
            {
                PersonalSpace.KeepNear(assistant.Position);
            }

            return;
        }

        if (step is Step.Entering or Step.Waiting)
        {
            SetStep(isSignedUp ? Step.Joining : Step.SigningUp, TalkMinutes);
        }

        if (step == Step.SigningUp)
        {
            TickSignUp();
        }
        else
        {
            TickJoining(assistant);
        }
    }

    private static void TickSignUp()
    {
        if (Svc.Targets.Target?.BaseId == RecordkeeperBaseId)
        {
            if (SelectYesnoHelper.TryGetVisible(out var yesno))
            {
                if (!SelectYesnoHelper.IsBlockedSystemPrompt(yesno) && EzThrottler.Throttle($"{ThrottleKey}.Yesno", ClickMs))
                {
                    _ = IsCupQuestion(yesno, CupEnterQuestionRow) || IsCupQuestion(yesno, AcceptPrizeRow)
                        ? SelectYesnoHelper.PressYes(yesno)
                        : SelectYesnoHelper.PressNo(yesno);
                }

                return;
            }

            if (SelectStringHelper.TryGetVisibleSelectString(out var menu))
            {
                if (EzThrottler.Throttle(ThrottleKey, ClickMs))
                {
                    AnswerRecordkeeper(menu);
                }

                return;
            }

            if (TalkHelper.TryAdvance($"{ThrottleKey}.Talk") || TalkHelper.IsVisible())
            {
                return;
            }
        }

        if (isSignedUp)
        {
            SetStep(Step.Joining, TalkMinutes);
            return;
        }

        TriadBattlehallDoor.WalkAndTalk(ObjectHelper.FindNearestByBaseId(RecordkeeperBaseId));
    }

    private static void AnswerRecordkeeper(AddonSelectString* menu)
    {
        if (SelectStringHelper.TrySelectEntryByText(menu, GetText(CupSheet, CupEnterRow)))
        {
            return;
        }

        if (SelectStringHelper.HasEntry(menu, GetText(CupSheet, CupRankingsRow)))
        {
            isSignedUp = true;
            SelectStringHelper.TrySelectEntryByText(menu, GetText(CupSheet, CupNothingRow));
        }
        else if (SelectStringHelper.HasEntry(menu, GetText(CupSheet, CupUpcomingRow)))
        {
            SelectStringHelper.TrySelectEntryByText(menu, GetText(CupSheet, CupUpcomingNothingRow));
            Svc.Chat.PrintError(ChatStrings.ThereIsNoBattlehallCupRightNow);
            SetStep(Step.Leaving, LeaveMinutes);
        }
    }

    private static void TickJoining(IGameObject? assistant)
    {
        if (Array.IndexOf(AssistantBaseIds, Svc.Targets.Target?.BaseId ?? 0) >= 0)
        {
            if (SelectYesnoHelper.TryGetVisible(out var yesno))
            {
                if (IsQuestion(yesno, MatchingSheet, MatchingQuestionRow) && EzThrottler.Throttle($"{ThrottleKey}.Yesno", ClickMs))
                {
                    SelectYesnoHelper.PressYes(yesno);
                }

                return;
            }

            if (SelectStringHelper.TryGetVisibleSelectString(out var menu))
            {
                if (EzThrottler.Throttle(ThrottleKey, ClickMs))
                {
                    if (++joinAttempts > MaxJoinAttempts)
                    {
                        Svc.Chat.PrintError(ChatStrings.CouldNotGetAnyFurtherInTheBattlehall);
                        SetStep(Step.Leaving, LeaveMinutes);
                        menu->AtkUnitBase.FireCallbackInt(-1);
                        return;
                    }

                    SelectStringHelper.TrySelectEntryByText(menu, GetText(MatchingSheet, MatchingTournamentRow));
                }

                return;
            }

            if (TalkHelper.TryAdvance($"{ThrottleKey}.Talk") || TalkHelper.IsVisible())
            {
                return;
            }
        }

        TriadBattlehallDoor.WalkAndTalk(assistant);
    }

    private static void KeepDeckReady()
    {
        if (!C.UseSimmedDeck || TriadUiState.IsAutomationFlowActive() || TriadRun.OptimizerInProgress ||
            (TriadRun.HasOptimizedDeckApplied && TriadRun.preGameNpc?.Id == TriadGenericOpponent.Tournament.Id) ||
            !EzThrottler.Throttle($"{ThrottleKey}.Deck", 3000))
        {
            return;
        }

        // Building for Roulette between matches meant the deck for the cup's own rules was never ready in time.
        var rules = TriadRun.GetRulesSeenInMatch(TriadGenericOpponent.Tournament) is { Count: > 0 } seen && !seen.Exists(rule => rule is TriadGameModifierDraft)
            ? [.. seen]
            : new List<TriadGameModifier> { new TriadGameModifierRoulette() };
        TriadRun.OnNpcSelected(TriadGenericOpponent.Tournament, rules, startOptimizer: true);
    }

    private static void TurnTriadOn()
    {
        if (isTriadOn)
        {
            return;
        }

        isTriadOn = true;
        TriadRunSession.ClearDutyFinderDefer();
        TriadRunSession.ModuleEnabled = true;
    }

    private static bool IsMatchActive() =>
        Svc.Condition[ConditionFlag.PlayingMiniGame] ||
        Svc.Condition[ConditionFlag.WaitingForTripleTriadMatch] ||
        TriadUiState.IsAutomationFlowActive();

    private static void ReadMatchWindows()
    {
        if (TriadOpenTournament.TryGetReadyWindow("TripleTriadRequest", out var request) && request->AtkValuesCount > RequestMatchesValueIndex)
        {
            isCupMatch = request->AtkValues[RequestTournamentValueIndex].Byte != 0;
            if (isCupMatch)
            {
                awaitsCupMatch = false;
                matchesLeft = ReadMatchesLeft(request, RequestMatchesValueIndex) ?? matchesLeft;
            }
        }

        if (!TriadOpenTournament.TryGetReadyWindow("TripleTriadResult", out var result))
        {
            isResultRead = false;
        }
        else if (isCupMatch && !isResultRead && result->AtkValuesCount > ResultMatchesValueIndex)
        {
            isResultRead = true;
            matchesLeft = ReadMatchesLeft(result, ResultMatchesValueIndex) ?? matchesLeft;
            played++;
            won += UIReaderTriadResults.IsWin(result) ? 1 : 0;
            var matchPoints = result->AtkValues[ResultPointsValueIndex].UInt;
            points += matchPoints;
            var isWin = UIReaderTriadResults.IsWin(result);
            C.UpdateStats(stats =>
            {
                stats.CupMatches++;
                stats.CupWins += isWin ? 1 : 0;
                stats.CupPoints += (int)matchPoints;
            });
            C.Save();
            Svc.Log.Info($"[BattlehallCup] Match over: {played} played, {won} won, {points} points, {matchesLeft} matches left.");
        }
    }

    private static int? ReadMatchesLeft(AtkUnitBase* window, int index) =>
        MatchesLeftPattern().Match(window->AtkValues[index].GetValueAsString()) is { Success: true } match &&
        int.TryParse(match.Groups[1].Value, out var left)
            ? left
            : null;

    private static IGameObject? FindNearestAssistant() =>
        AssistantBaseIds.Select(id => ObjectHelper.FindNearestByBaseId(id)).OfType<IGameObject>().MinBy(Player.DistanceTo);

    public static bool IsCupQuestion(AddonSelectYesno* yesno, uint row) => IsQuestion(yesno, CupSheet, row);

    public static Lumina.Text.ReadOnly.ReadOnlySeString GetCupText(uint row) => GetText(CupSheet, row);

    private static bool IsQuestion(AddonSelectYesno* yesno, string sheet, uint row) =>
        SelectYesnoHelper.MatchesText(SelectYesnoHelper.GetPromptText(yesno), GetText(sheet, row));

    private static Lumina.Text.ReadOnly.ReadOnlySeString GetText(string sheet, uint row) =>
        Svc.Data.GetExcelSheet<RawRow>(name: sheet).GetRow(row).ReadStringColumn(1);

    private static void SetStep(Step next, int? minutes = null)
    {
        if (step != next)
        {
            Svc.Log.Info($"[BattlehallCup] {step} -> {next}");
        }

        step = next;
        deadlineUtc = minutes is { } limit ? DateTime.UtcNow.AddMinutes(limit) : DateTime.MaxValue;
    }

    private static void GiveUp()
    {
        Svc.Chat.PrintError(ChatStrings.CouldNotGetAnyFurtherInTheBattlehall);
        if (TriadBattlehallDoor.IsInside && step != Step.Leaving)
        {
            SetStep(Step.Leaving, LeaveMinutes);
            return;
        }

        Stop();
    }

    [GeneratedRegex("([0-9]+)[^0-9]+[0-9]+")]
    private static partial Regex MatchesLeftPattern();

    private enum Step
    {
        Entering,
        SigningUp,
        Joining,
        Waiting,
        Leaving
    }
}
