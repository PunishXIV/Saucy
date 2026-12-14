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
using System.Linq;
using System.Text.RegularExpressions;
namespace Saucy.TripleTriad;

internal static unsafe partial class TriadBattlehallCup
{
    private const uint DutyId = 195;
    private const uint RecordkeeperBaseId = 1010479;
    private const uint ExitBaseId = 2007526;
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

    private const string ThrottleKey = "Saucy.BattlehallCup";
    private const int ClickMs = 1000;
    private const int EnterMinutes = 5;
    private const int TalkMinutes = 4;
    private const int LeaveMinutes = 3;
    private const int MaxJoinAttempts = 3;
    private const int MaxReturns = 2;

    private static Step step;
    private static DateTime deadlineUtc;
    private static TriadRunMode savedRunMode;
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
            _ when IsMatchActive() => GamesStrings.PlayingACupMatch,
            _ => GamesStrings.WaitingForAnOpponent
        };

    public static string Progress => matchesLeft is { } left
        ? Loc.Format(GamesStrings.CupProgressXPlayedXWonXPointsXLeft, played, won, points, left)
        : string.Empty;

    private static bool IsInHall => TriadBattleHall.IsBattleHallTerritory(Svc.ClientState.TerritoryType);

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

        GoldSaucerGateRunner.Stop();
        if (BreedingRun.IsRunning)
        {
            BreedingRun.Stop();
        }

        GoldSaucerArcadeMachineHelper.DisableConflictingModules();
        TriadRunSession.StopAllAutomation(announce: false);
        savedRunMode = C.TriadRunMode;
        C.TriadRunMode = TriadRunMode.None;

        isTriadOn = false;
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
        if (IsInHall)
        {
            Vnavmesh.StopPath();
        }

        TriadRunSession.StopAllAutomation(announce: false);
        C.TriadRunMode = savedRunMode;
        Svc.Chat.Print(Loc.Format(ChatStrings.BattlehallCupStoppedXPlayedXWonXPoints, played, won, points));
        if (IsInHall && IsOnMatchingList)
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
            (isTriadOn && !TriadRunSession.ModuleEnabled))
        {
            Stop();
            return;
        }

        ReadMatchWindows();
        if (IsInHall)
        {
            wasInside = true;
            TickInside();
        }
        else
        {
            TickOutside();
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
            TriadRunSession.ModuleEnabled = false;
            if (step == Step.Leaving || matchesLeft == 0 || ++returns > MaxReturns)
            {
                Stop();
                return;
            }

            SetStep(Step.Entering, EnterMinutes);
        }

        if (DutyConfirmHelper.IsVisible())
        {
            if (DutyConfirmHelper.IsFor(TriadBattleHall.TerritoryId) && EzThrottler.Throttle($"{ThrottleKey}.Commence", 2000))
            {
                DutyConfirmHelper.TryCommence();
            }

            return;
        }

        if (!DutyConfirmHelper.IsQueued() && !Svc.Condition[ConditionFlag.BoundByDuty56] && Player.Interactable)
        {
            DutyFinderJoin.Tick(DutyId);
        }
    }

    private static void TickInside()
    {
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
            return;
        }

        if (matchesLeft == 0 && step != Step.Leaving)
        {
            SetStep(Step.Leaving, LeaveMinutes);
        }

        if (step == Step.Leaving)
        {
            TickLeaving();
            return;
        }

        var assistant = FindNearestAssistant();
        if (IsOnMatchingList)
        {
            SetStep(Step.Waiting);
            joinAttempts = 0;
            TurnTriadOn();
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
                // Besides signing up, the recordkeeper can also ask to hand out the prize of the last cup.
                if (!SelectYesnoHelper.IsBlockedSystemPrompt(yesno) && EzThrottler.Throttle(ThrottleKey, ClickMs))
                {
                    _ = IsQuestion(yesno, CupSheet, CupEnterQuestionRow) ? SelectYesnoHelper.PressYes(yesno) : SelectYesnoHelper.PressNo(yesno);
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

        WalkAndTalk(ObjectHelper.FindNearestByBaseId(RecordkeeperBaseId));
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
                if (IsQuestion(yesno, MatchingSheet, MatchingQuestionRow) && EzThrottler.Throttle(ThrottleKey, ClickMs))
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

        WalkAndTalk(assistant);
    }

    private static void TickLeaving()
    {
        if (Svc.Targets.Target?.BaseId == ExitBaseId && SelectYesnoHelper.TryGetVisible(out var yesno))
        {
            if (!SelectYesnoHelper.IsBlockedSystemPrompt(yesno) && EzThrottler.Throttle(ThrottleKey, ClickMs))
            {
                SelectYesnoHelper.PressYes(yesno);
            }

            return;
        }

        if (!TalkHelper.TryAdvance($"{ThrottleKey}.Talk"))
        {
            WalkAndTalk(ObjectHelper.FindNearestByBaseId(ExitBaseId));
        }
    }

    private static void WalkAndTalk(IGameObject? target)
    {
        if (target == null || !Player.Interactable || Svc.Condition[ConditionFlag.OccupiedInQuestEvent])
        {
            return;
        }

        if (ObjectHelper.IsInInteractRange(target))
        {
            Vnavmesh.StopPath();
            ObjectHelper.TryInteractWithObject(target, $"{ThrottleKey}.Interact");
        }
        else if (!Vnavmesh.IsMoving() && EzThrottler.Throttle($"{ThrottleKey}.Walk", ClickMs))
        {
            Vnavmesh.TryPathfindAndMoveCloseTo(target.Position, false, 2f);
        }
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
            points += result->AtkValues[ResultPointsValueIndex].UInt;
            Svc.Log.Info($"[BattlehallCup] Match over: {played} played, {won} won, {points} points, {matchesLeft} matches left.");
        }
    }

    private static int? ReadMatchesLeft(AtkUnitBase* window, int index) =>
        MatchesLeftPattern().Match(window->AtkValues[index].GetValueAsString()) is { Success: true } match &&
        int.TryParse(match.Groups[1].Value, out var left)
            ? left
            : null;

    private static IGameObject? FindNearestAssistant() =>
        AssistantBaseIds.Select(id => ObjectHelper.FindNearestByBaseId(id)).OfType<IGameObject>().MinBy(assistant => Player.DistanceTo(assistant));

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
        if (IsInHall && step != Step.Leaving)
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
