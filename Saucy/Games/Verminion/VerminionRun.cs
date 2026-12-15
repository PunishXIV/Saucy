using Dalamud.Game.ClientState.Conditions;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Enums;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Saucy.ChocoboBreeding;
using Saucy.ChocoboRacing;
using Saucy.Framework;
using Saucy.IPC;
using Saucy.KeyboundBrawler;
using Saucy.Mahjong;
using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using ContentsNote = FFXIVClientStructs.FFXIV.Client.Game.UI.ContentsNote;

namespace Saucy.Verminion;

internal static unsafe class VerminionRun
{
    public const uint StageLoop = uint.MaxValue;
    public static readonly uint[] Duties = [576, 577, 578, 197, 0, StageLoop]; // Master Battle Normal, Hard, Extreme, Player Battle (RP), a stage the player starts, every stage in turn
    private static readonly uint[] WinRows = [9575, 9578]; // You Win
    private const uint DrawRow = 9577; // Draw
    private static readonly int[] WeeklyNotes = [66, 47, 67]; // Play Lord of Verminion 1, 3, 5 times

    private const string ConfirmWindow = "LovmConfirm";
    private const int ConfirmTriadValue = 2;
    private const uint ConfirmRegisterButton = 35;
    private const string ResultWindow = "LovmResult";
    private const int ResultTextValue = 1;
    private const int ResultMgpValue = 18;
    private const uint ResultQuitButton = 48;
    private const int JoinMinutes = 5;
    private const int ManualStartMinutes = 15;
    private const uint StageTable = 2006529; // Lord of Verminion tables
    private const uint StageDutyBase = 551; // stage n is duty 551 + n
    private const int FirstOpenStage = 3; // 1 and 2 are tutorials
    private const int LastStage = 24;
    private const int TriesPerStage = 5;

    private static uint dutyId;
    private static bool isStageLoop;
    private static int stage;
    private static int stageFailures;
    private static Task? route;
    private static long tableMenuSeenMs;
    private static bool isMatchPlayed;
    private static bool isResultRead;
    private static bool isResultWin;
    private static long nextJoinAt;
    private static DateTime joinDeadlineUtc;

    public static bool IsRunning { get; private set; }

    public static bool IsInMatch => IsRunning && isMatchPlayed && !Svc.Condition[ConditionFlag.BetweenAreas];

    public static bool IsStartingStage => IsRunning && isStageLoop && !Svc.Condition[ConditionFlag.BetweenAreas] &&
                                          (Svc.Condition[ConditionFlag.OccupiedInQuestEvent] && Svc.Targets.Target?.BaseId == StageTable ||
                                           Svc.Condition[ConditionFlag.InDutyQueue] || DutyConfirmHelper.IsVisible());

    public static string Status { get; private set; } = "Stopped";

    public static int MatchesLeft { get; private set; }

    public static int Wins { get; private set; }

    public static int Played { get; private set; }

    public static void Start(uint duty, int matches)
    {
        if (IsRunning || !VerminionGame.EnsureFunctions())
        {
            return;
        }

        if (duty == StageLoop && PlayerState.Instance()->CompletedLoVMStages < FirstOpenStage)
        {
            Svc.Chat.PrintError("[Saucy] Play the first two Lord of Verminion stages yourself first.");
            return;
        }

        if (duty == StageLoop && !MappingTheRealm.IsInstalled)
        {
            Svc.Chat.PrintError("[Saucy] Lord of Verminion stages need MappingTheRealm to walk to the table.");
            return;
        }

        GoldSaucerGateRunner.Stop();
        TriadBattlehallCup.Stop();
        TriadCardTour.Stop();
        TriadCupPrize.Stop();
        if (BreedingRun.IsRunning)
        {
            BreedingRun.Stop();
        }

        GoldSaucerArcadeMachineHelper.DisableConflictingModules();
        TriadRunSession.StopAllAutomation(announce: false);
        KeyboundBrawlerAutomation.KeyboundBrawlerAutoQueue = false;

        isStageLoop = duty == StageLoop;
        dutyId = isStageLoop ? 0 : duty;
        stage = 0;
        stageFailures = 0;
        MatchesLeft = Math.Max(1, matches);
        Wins = 0;
        Played = 0;
        isMatchPlayed = false;
        isResultRead = false;
        nextJoinAt = 0;
        joinDeadlineUtc = DateTime.UtcNow.AddMinutes(duty is 0 or StageLoop ? ManualStartMinutes : JoinMinutes);
        VerminionPlayer.Reset();
        IsRunning = true;
        LogProgress("Start");
    }

    public static void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;
        Status = "Stopped";
        StopRoute();
        LeaveQueue();
        LogProgress("Stop");
    }

    public static void Tick()
    {
        if (!IsRunning || Svc.Condition[ConditionFlag.BetweenAreas] || !Player.Available)
        {
            return;
        }

        if (MahjongSession.IsEnabled || ChocoboRacingSession.IsEnabled || GoldSaucerGateRunner.IsRunning || BreedingRun.IsRunning ||
            TriadBattlehallCup.IsRunning || TriadCardTour.IsRunning || TriadCupPrize.IsRunning || TriadRunSession.ModuleEnabled)
        {
            Stop();
            return;
        }

        if (TriadOpenTournament.TryGetReadyWindow(ResultWindow, out var result))
        {
            TickResult(result);
            return;
        }

        if (VerminionGame.TryGet(out var director))
        {
            Status = "Playing";
            joinDeadlineUtc = DateTime.UtcNow.AddMinutes(JoinMinutes);
            nextJoinAt = Environment.TickCount64 + 5000;
            isMatchPlayed |= VerminionGame.GetPhase(director) is VerminionPhase.Battle or VerminionPhase.Over;
            VerminionPlayer.Tick(director);
            return;
        }

        TickJoin();
    }

    private static void TickJoin()
    {
        if (TriadOpenTournament.TryGetReadyWindow(ConfirmWindow, out var confirm) && confirm->AtkValuesCount > 0 &&
            confirm->AtkValues[0].Int != ConfirmTriadValue)
        {
            if (EzThrottler.Throttle("Saucy.Verminion.Confirm", 1000))
            {
                AddonButton.TryClick(confirm, ConfirmRegisterButton);
            }

            return;
        }

        if (DutyConfirmHelper.IsVisible())
        {
            var popped = ContentsFinder.Instance()->QueueInfo.PoppedQueueEntry;
            if (EzThrottler.Throttle("Saucy.Verminion.PopLog", 10000))
            {
                Svc.Log.Information($"[Verminion] Queue popped: {popped.ContentType} {popped.Id}, expected {dutyId}");
            }

            if (popped.ContentType == ContentsType.Regular && popped.Id == dutyId && EzThrottler.Throttle("Saucy.Verminion.Commence", 2000))
            {
                DutyConfirmHelper.TryCommence();
            }

            return;
        }

        if (Svc.Condition[ConditionFlag.InDutyQueue] || Svc.Condition[ConditionFlag.BoundByDuty56] || DutyConfirmHelper.IsQueued())
        {
            Status = "Waiting for the match";
            joinDeadlineUtc = DateTime.UtcNow.AddMinutes(JoinMinutes);
            return;
        }

        if (isMatchPlayed)
        {
            var isWin = isResultRead ? isResultWin : VerminionPlayer.AreEnemyStonesDown;
            Wins += !isResultRead && isWin ? 1 : 0;
            isMatchPlayed = false;
            isResultRead = false;
            MatchesLeft--;
            Played++;
            VerminionPlayer.Reset();
            LogProgress("After the match");
            if (isStageLoop && !AfterStage(isWin))
            {
                Stop();
                return;
            }
        }

        if ((!isStageLoop && MatchesLeft <= 0) || DateTime.UtcNow > joinDeadlineUtc)
        {
            if (isStageLoop)
            {
                Svc.Chat.PrintError($"[Saucy] Lord of Verminion stopped: stage {stage} did not start in time.");
            }

            Stop();
            return;
        }

        if (isStageLoop)
        {
            TickStageStart();
            return;
        }

        if (dutyId == 0)
        {
            Status = "Start a challenge stage at the minion master";
            return;
        }

        if (Environment.TickCount64 >= nextJoinAt && Player.Interactable)
        {
            Status = "Queuing";
            DutyFinderJoin.Tick(dutyId);
        }
    }

    private static bool AfterStage(bool isWin)
    {
        if (isWin)
        {
            stageFailures = 0;
            if (stage < LastStage)
            {
                return true;
            }

            Svc.Chat.Print("[Saucy] Every Lord of Verminion stage is cleared.");
            return false;
        }

        if (++stageFailures < TriesPerStage)
        {
            return true;
        }

        Svc.Chat.PrintError($"[Saucy] Lord of Verminion stopped: stage {stage} was lost {TriesPerStage} times.");
        return false;
    }

    private static void TickStageStart()
    {
        int unlocked = PlayerState.Instance()->CompletedLoVMStages;
        if (unlocked > LastStage)
        {
            Svc.Chat.Print("[Saucy] Every Lord of Verminion stage is cleared.");
            Stop();
            return;
        }

        if (unlocked != stage)
        {
            stage = unlocked;
            stageFailures = 0;
        }

        dutyId = StageDutyBase + (uint)stage;
        Status = $"Starting stage {stage} (try {stageFailures + 1} of {TriesPerStage})";
        var isAtTable = Svc.Targets.Target?.BaseId == StageTable;
        if (isAtTable && SelectYesnoHelper.TryGetVisible(out var ready) && !SelectYesnoHelper.IsBlockedSystemPrompt(ready))
        {
            tableMenuSeenMs = Environment.TickCount64;
            if (EzThrottler.Throttle("Saucy.Verminion.Ready", 1000))
            {
                SelectYesnoHelper.PressYes(ready);
            }

            return;
        }

        if (isAtTable && SelectStringHelper.TryGetVisibleSelectString(out var menu))
        {
            tableMenuSeenMs = Environment.TickCount64;
            if (!EzThrottler.Throttle("Saucy.Verminion.Menu", 1000))
            {
                return;
            }

            var stages = Svc.Data.GetExcelSheet<MinionStage>();
            if (SelectStringHelper.TrySelectEntryByText(menu, stages.GetRow((uint)stage).Unknown0))
            {
                return;
            }

            if (SelectStringHelper.HasEntry(menu, stages.GetRow(1).Unknown0))
            {
                Svc.Chat.PrintError($"[Saucy] Lord of Verminion stopped: stage {stage} is not in the stage list.");
                Stop();
                return;
            }

            SelectStringHelper.TrySelectEntry(menu, 0);
            return;
        }

        // Without the hold Saucy reopens the menu in the gap between "Yes" and the queue starting.
        if (Environment.TickCount64 - tableMenuSeenMs < 3000)
        {
            return;
        }

        var table = Svc.Objects.Where(obj => obj.BaseId == StageTable).MinBy(obj => Vector3.Distance(obj.Position, Player.Position));
        if (table != null && ObjectHelper.IsInInteractRange(table) && route is not { IsCompleted: false })
        {
            route = null;
            ObjectHelper.TryInteractWithObject(table, "Saucy.Verminion.Table");
            return;
        }

        if (route is not { IsCompleted: false } && !MappingTheRealm.IsPathing() && Player.Interactable &&
            EzThrottler.Throttle("Saucy.Verminion.Walk", 5000))
        {
            Status = $"Walking to the table for stage {stage}";
            route = MappingTheRealm.PathToNearestEobj([StageTable]);
        }
    }

    private static void StopRoute()
    {
        if (route is { IsCompleted: false })
        {
            MappingTheRealm.Stop();
        }

        route = null;
    }

    private static void LeaveQueue()
    {
        var queue = ContentsFinder.Instance()->GetQueueInfo();
        if (queue->QueueState is not (ContentsFinderQueueState.Pending or ContentsFinderQueueState.Queued))
        {
            return;
        }

        foreach (var entry in queue->QueuedEntries)
        {
            if (entry.ContentType == ContentsType.Regular && entry.Id == dutyId)
            {
                queue->CancelQueue();
                return;
            }
        }
    }

    private static void TickResult(AtkUnitBase* window)
    {
        Status = "Reading the result";
        if (!isResultRead && window->AtkValuesCount > ResultMgpValue)
        {
            isResultRead = true;
            var text = window->AtkValues[ResultTextValue].GetValueAsString();
            var isWin = WinRows.Any(row => IsResultText(text, row));
            isResultWin = isWin;
            Wins += isWin ? 1 : 0;
            Svc.Log.Information($"[Verminion] Result \"{text}\" (win {isWin}, draw {IsResultText(text, DrawRow)}), MGP {window->AtkValues[ResultMgpValue].UInt}, values " +
                                string.Join(" | ", Enumerable.Range(0, window->AtkValuesCount).Select(i => $"{i}={window->AtkValues[i].GetValueAsString()}")));
        }

        if (EzThrottler.Throttle("Saucy.Verminion.Result", 3000))
        {
            AddonButton.TryClick(window, ResultQuitButton);
        }
    }

    private static bool IsResultText(string text, uint row) =>
        text.Equals(Svc.Data.GetExcelSheet<Addon>().GetRow(row).Text.ExtractText(), StringComparison.Ordinal);

    private static void LogProgress(string moment)
    {
        var notes = ContentsNote.Instance();
        var weekly = notes == null ? "?" : string.Join(", ", WeeklyNotes.Select(note => $"{note}={notes->IsContentNoteComplete(note)}")) + $" ({notes->State})";
        Svc.Log.Information($"[Verminion] {moment}: duty {dutyId}, played {Played}, won {Wins}, left {MatchesLeft}, weekly {weekly}, stages done {PlayerState.Instance()->CompletedLoVMStages}");
    }
}
