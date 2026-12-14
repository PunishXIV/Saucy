using Dalamud.Game.ClientState.Conditions;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Saucy.ChocoboBreeding;
using Saucy.ChocoboRacing;
using Saucy.Framework;
using Saucy.KeyboundBrawler;
using Saucy.Mahjong;
using System;
using System.Linq;
using ContentsNote = FFXIVClientStructs.FFXIV.Client.Game.UI.ContentsNote;

namespace Saucy.Verminion;

internal static unsafe class VerminionRun
{
    public static readonly uint[] MasterBattles = [576, 577, 578]; // Normal, Hard, Extreme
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

    private static uint dutyId;
    private static bool isResultRead;
    private static long nextJoinAt;
    private static DateTime joinDeadlineUtc;

    public static bool IsRunning { get; private set; }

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

        dutyId = duty;
        MatchesLeft = Math.Max(1, matches);
        Wins = 0;
        Played = 0;
        isResultRead = false;
        nextJoinAt = 0;
        joinDeadlineUtc = DateTime.UtcNow.AddMinutes(JoinMinutes);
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
            if (popped.ContentType == ContentsType.Regular && popped.Id == dutyId && EzThrottler.Throttle("Saucy.Verminion.Commence", 2000))
            {
                DutyConfirmHelper.TryCommence();
            }

            return;
        }

        if (Svc.Condition[ConditionFlag.InDutyQueue] || Svc.Condition[ConditionFlag.BoundByDuty56] || DutyConfirmHelper.IsQueued())
        {
            Status = "Waiting for the match";
            return;
        }

        if (isResultRead)
        {
            isResultRead = false;
            VerminionPlayer.Reset();
            LogProgress("After the match");
        }

        if (MatchesLeft <= 0 || DateTime.UtcNow > joinDeadlineUtc)
        {
            Stop();
            return;
        }

        if (Environment.TickCount64 >= nextJoinAt && Player.Interactable)
        {
            Status = "Queuing";
            DutyFinderJoin.Tick(dutyId);
        }
    }

    private static void TickResult(AtkUnitBase* window)
    {
        Status = "Reading the result";
        if (!isResultRead && window->AtkValuesCount > ResultMgpValue)
        {
            isResultRead = true;
            MatchesLeft--;
            Played++;
            var text = window->AtkValues[ResultTextValue].GetValueAsString();
            var isWin = WinRows.Any(row => IsResultText(text, row));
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
