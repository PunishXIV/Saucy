using Dalamud.Game.ClientState.Conditions;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using Saucy.ChocoboBreeding;
using Saucy.ChocoboRacing;
using Saucy.Framework;
using Saucy.IPC;
using Saucy.Mahjong;
using Saucy.Resources.Chat;
using System;
using System.Numerics;
using System.Threading.Tasks;
namespace Saucy.TripleTriad;

internal static unsafe class TriadCupPrize
{
    private const uint CardSquareTerritoryId = 144;
    private const uint NothingRow = 9; // Nothing.
    private const uint UpcomingNothingRow = 62; // Nothing.
    private const string ThrottleKey = "Saucy.CupPrize";
    private const int ClickMs = 1000;
    private const int LimitMinutes = 5;
    private const float WalkRange = 15f;
    private static readonly Vector3 CardSquarePosition = new(-93.749f, 0.046f, 47.257f);

    private static Task? route;
    private static DateTime deadlineUtc;
    private static bool hasTalked;
    private static bool hasAccepted;

    public static bool IsRunning { get; private set; }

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

        GoldSaucerGateRunner.Stop();
        if (BreedingRun.IsRunning)
        {
            BreedingRun.Stop();
        }

        TriadBattlehallCup.Stop();
        TriadCardTour.Stop();
        GoldSaucerArcadeMachineHelper.DisableConflictingModules();
        TriadRunSession.StopAllAutomation(announce: false);
        route = null;
        hasTalked = false;
        hasAccepted = false;
        deadlineUtc = DateTime.UtcNow.AddMinutes(LimitMinutes);
        IsRunning = true;
    }

    public static void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;
        if (route is { IsCompleted: false })
        {
            MappingTheRealm.Stop();
        }

        route = null;
        TriadBattlehallDoor.StopWalk();
    }

    public static void Tick()
    {
        if (!IsRunning || Svc.Condition[ConditionFlag.BetweenAreas] || !Player.Available)
        {
            return;
        }

        if (MahjongSession.IsEnabled || ChocoboRacingSession.IsEnabled || GoldSaucerGateRunner.IsRunning || BreedingRun.IsRunning)
        {
            Stop();
            return;
        }

        if (MappingTheRealm.IsWaitingForMap())
        {
            deadlineUtc = DateTime.UtcNow.AddMinutes(LimitMinutes);
        }

        if (DateTime.UtcNow > deadlineUtc)
        {
            Finish(ChatStrings.CouldNotReachTheTournamentRecordkeeper);
            return;
        }

        if (Svc.Targets.Target?.BaseId == TriadBattlehallCup.RecordkeeperBaseId && TickTalk())
        {
            return;
        }

        if (Svc.Condition[ConditionFlag.OccupiedInQuestEvent])
        {
            return;
        }

        if (hasTalked)
        {
            if (hasAccepted)
            {
                Svc.Chat.Print(ChatStrings.CollectedTheBattlehallCupPrize);
                Stop();
            }
            else
            {
                Finish(ChatStrings.NoBattlehallCupPrizeToCollect);
            }

            return;
        }

        TickTravel();
    }

    private static bool TickTalk()
    {
        hasTalked |= Svc.Condition[ConditionFlag.OccupiedInQuestEvent];
        if (SelectYesnoHelper.TryGetVisible(out var yesno))
        {
            if (!SelectYesnoHelper.IsBlockedSystemPrompt(yesno) && EzThrottler.Throttle($"{ThrottleKey}.Yesno", ClickMs))
            {
                if (TriadBattlehallCup.IsCupQuestion(yesno, TriadBattlehallCup.AcceptPrizeRow))
                {
                    hasAccepted |= SelectYesnoHelper.PressYes(yesno);
                }
                else
                {
                    SelectYesnoHelper.PressNo(yesno);
                }
            }

            return true;
        }

        if (SelectStringHelper.TryGetVisibleSelectString(out var menu))
        {
            if (EzThrottler.Throttle(ThrottleKey, ClickMs) &&
                !SelectStringHelper.TrySelectEntryByText(menu, TriadBattlehallCup.GetCupText(NothingRow)))
            {
                SelectStringHelper.TrySelectEntryByText(menu, TriadBattlehallCup.GetCupText(UpcomingNothingRow));
            }

            return true;
        }

        return TalkHelper.TryAdvance($"{ThrottleKey}.Talk") || TalkHelper.IsVisible();
    }

    private static void TickTravel()
    {
        var recordkeeper = ObjectHelper.FindNearestByBaseId(TriadBattlehallCup.RecordkeeperBaseId);
        if (route is null or { IsCompleted: true } && recordkeeper != null && (TriadBattlehallDoor.IsInside || Player.DistanceTo(recordkeeper) < WalkRange))
        {
            TriadBattlehallDoor.WalkAndTalk(recordkeeper);
        }
        else if (route == null && Player.Interactable && !MappingTheRealm.IsPathing())
        {
            route = MappingTheRealm.PathToInteractable(CardSquareTerritoryId, CardSquarePosition, TriadBattlehallCup.RecordkeeperBaseId);
        }
        else if (route is { IsCompleted: true })
        {
            Finish(ChatStrings.CouldNotReachTheTournamentRecordkeeper);
        }
    }

    private static void Finish(string error)
    {
        Svc.Chat.PrintError(error);
        Stop();
    }
}
