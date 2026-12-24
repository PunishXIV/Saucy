using Dalamud.Game.ClientState.Conditions;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Saucy.Framework;
using Saucy.IPC;
using Saucy.KeyboundBrawler;
using Saucy.Resources.Chat;
using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using static ECommons.GenericHelpers;

namespace Saucy.Mahjong;

public sealed class MahjongModule : Module
{
    public override string InternalName => ModuleNames.Mahjong;
    public override string Name => "Doman Mahjong";

    public override void Enable()
    {
        Svc.Framework.Update += OnFrameworkUpdate;
        MahjongAutoPlay.MatchFinished += MahjongSession.OnMatchFinished;
        MahjongAutoPlay.Enabled = true;
    }

    public override void Disable()
    {
        Svc.Framework.Update -= OnFrameworkUpdate;
        MahjongAutoPlay.MatchFinished -= MahjongSession.OnMatchFinished;
        MahjongAutoPlay.Enabled = false;
        MahjongSession.Reset();
    }

    private static void OnFrameworkUpdate(IFramework _) => MahjongSession.Tick();
}

internal static unsafe class MahjongSession
{
    private const long CooldownMs = 3000;

    private static int matchesDone;
    private static long startedAt;
    private static long nextStartAt;
    private static long tableMoveAt;
    private static Task? tablePath;
    private static bool tripPending;

    public static string Status { get; private set; } = "Waiting";

    public static bool IsEnabled => C.IsModuleEnabled(ModuleNames.Mahjong);

    public static bool IsInMatch => MahjongGame.GetAgent() != null;

    public static bool IsActive => IsEnabled && (IsInMatch || Svc.ClientState.TerritoryType == MahjongSources.DutyTerritory || TableFlowActive || Svc.Condition[ConditionFlag.InDutyQueue] || Svc.Condition[ConditionFlag.WaitingForDutyFinder]);

    private static bool TableFlowActive { get; set; }
    private static bool finishWhenOut;

    public static int RemainingMatches => Math.Max(0, Math.Max(1, Cfg.MatchCount) - matchesDone);

    public static int MinutesLeft =>
        (int)Math.Ceiling(Math.Max(0, (Math.Max(1, Cfg.MinutesToPlay) * 60000L) - (Environment.TickCount64 - startedAt)) / 60000.0);

    private static bool IsDone =>
        !GoldSaucerGateRunner.Owns(ModuleNames.Mahjong) && (Cfg.StopByTime ? MinutesLeft == 0 : RemainingMatches == 0);

    private static MahjongSettings Cfg => C.Mahjong;

    public static void SetEnabled(bool on)
    {
        if (on && !MahjongGame.EnsureFunctions())
        {
            StopForError();
            return;
        }

        if (on)
        {
            DisableConflictingModules();
            matchesDone = 0;
            startedAt = Environment.TickCount64;
            nextStartAt = 0;
            StopTablePath();
            tableMoveAt = 0;
            tripPending = true;
            MahjongRankReset.Request();
        }

        C.SetModuleEnabled(ModuleNames.Mahjong, on);
        C.Save();
    }

    public static void StopForError()
    {
        SetEnabled(false);
        Svc.Chat.PrintError(ChatStrings.MahjongHitAnErrorAndIsTurnedOff);
    }

    public static void StopForConflict(string enablingName)
    {
        if (!IsEnabled)
        {
            return;
        }

        SetEnabled(false);
        DuoLog.Warning(Loc.Format(ChatStrings.DisabledXToEnableX, Loc.T(ModuleDisplayNames.Mahjong), Loc.T(enablingName)));
    }

    public static void Reset()
    {
        StopTablePath();
        TableFlowActive = false;
        finishWhenOut = false;
        tripPending = false;
        MahjongRankReset.Cancel();
        Status = "Waiting";
    }

    public static void Tick()
    {
        if (!Player.Available)
        {
            return;
        }

        if (IsInMatch)
        {
            StopTablePath();
            Status = "Playing";
            nextStartAt = Environment.TickCount64 + CooldownMs;
            return;
        }

        if (Environment.TickCount64 < nextStartAt || !Player.Interactable || !IsScreenReady() ||
            Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51])
        {
            Status = "Waiting";
            return;
        }

        if (!TryGetAddonByName<AtkUnitBase>("EmjRankResult", out _) && MahjongRankReset.Tick())
        {
            Status = "Checking your rating";
            return;
        }

        if (finishWhenOut)
        {
            if (!TryGetAddonByName<AtkUnitBase>("EmjRankResult", out _))
            {
                Svc.Chat.Print(Loc.Format(ChatStrings.MahjongFinishedXMatchesTurningItOff, matchesDone));
                SetEnabled(false);
            }

            return;
        }

        if (Cfg.StopByTime && IsDone && Svc.ClientState.TerritoryType != MahjongSources.DutyTerritory && !DutyConfirmHelper.IsVisible())
        {
            if (DutyFinderJoin.TryLeaveQueue(Cfg.Source))
            {
                nextStartAt = Environment.TickCount64 + CooldownMs;
                return;
            }

            if (!DutyConfirmHelper.IsQueued())
            {
                finishWhenOut = true;
                return;
            }
        }

        if (!DutyConfirmHelper.IsVisible() && !Svc.Condition[ConditionFlag.InDutyQueue] && !Svc.Condition[ConditionFlag.WaitingForDutyFinder] &&
            !GoldSaucerGateRunner.MayQueue(ModuleNames.Mahjong))
        {
            TableFlowActive = false;
            Status = "Waiting";
            return;
        }

        if (MahjongSources.IsTable(Cfg.Source))
        {
            TickTable();
        }
        else
        {
            TickDutyFinder();
        }
    }

    public static void OnMatchFinished(int place)
    {
        var won = place == 1;
        StatsSessionClock.MarkMahjongActive();
        C.UpdateStats(stats =>
        {
            stats.MahjongMatches++;
            if (won)
            {
                stats.MahjongWins++;
            }
        });
        if (!Cfg.WinsOnly || won)
        {
            matchesDone++;
        }

        C.Save();
        MahjongRankReset.Request();
        finishWhenOut = IsDone;
    }

    private static void TickTable()
    {
        TableFlowActive = false;
        if (Svc.ClientState.TerritoryType != MahjongSources.GoldSaucerTerritory)
        {
            TickTrip();
            return;
        }

        tripPending = false;
        if (SelectYesnoHelper.TryGetVisible(out var yesno) &&
            Svc.Targets.Target?.BaseId == Cfg.Source &&
            !SelectYesnoHelper.IsBlockedSystemPrompt(yesno) &&
            SelectYesnoHelper.HasYesnoButtons(yesno))
        {
            Status = "Accepting the challenge";
            if (EzThrottler.Throttle("Saucy.Mahjong.Yes", 1000))
            {
                SelectYesnoHelper.PressYes(yesno);
            }

            return;
        }

        var table = ObjectHelper.FindNearestByBaseId(Cfg.Source);
        if (table == null)
        {
            WalkToTable(LayoutPositions.Get(MahjongSources.GoldSaucerTerritory, Cfg.Source));
            return;
        }

        TableFlowActive = true;

        if (Svc.Targets.Target?.Address != table.Address)
        {
            if (EzThrottler.Throttle("Saucy.Mahjong.Target", 400))
            {
                Svc.Targets.Target = table;
            }

            Status = "Moving to the table";
            return;
        }

        if (!ObjectHelper.IsInInteractRange(table))
        {
            WalkToTable(table.Position);
            return;
        }

        StopTablePath();
        Status = "Sitting down";
        ObjectHelper.TryInteractWithObject(table, "Saucy.Mahjong.Table");
    }

    private static void TickTrip()
    {
        if (Svc.Condition[ConditionFlag.BoundByDuty56])
        {
            StopTablePath();
            Status = "Waiting";
            return;
        }

        if (!tripPending || tablePath is { IsCompleted: true })
        {
            StopTablePath();
            tripPending = false;
            Status = "Go to the Gold Saucer";
            return;
        }

        if (tablePath == null && Svc.Condition[ConditionFlag.InCombat])
        {
            Status = "Waiting";
            return;
        }

        WalkToTable(LayoutPositions.Get(MahjongSources.GoldSaucerTerritory, Cfg.Source));
    }

    private static void WalkToTable(Vector3 position)
    {
        if (!MappingTheRealm.IsInstalled)
        {
            Status = "Go to the Mahjong tables";
            return;
        }

        TableFlowActive = true;
        Status = "Moving to the table";
        if (tablePath is { IsCompleted: false } || MappingTheRealm.IsPathing() || Environment.TickCount64 < tableMoveAt)
        {
            return;
        }

        tableMoveAt = Environment.TickCount64 + 4000;
        tablePath = MappingTheRealm.PathToInteractable(MahjongSources.GoldSaucerTerritory, position, Cfg.Source);
    }

    private static void TickDutyFinder()
    {
        if (Svc.ClientState.TerritoryType == MahjongSources.DutyTerritory)
        {
            Status = "Playing";
            return;
        }

        if (DutyConfirmHelper.IsVisible())
        {
            Status = "In queue";
            if (EzThrottler.Throttle("Saucy.Mahjong.Commence", 2000))
            {
                var popped = ContentsFinder.Instance()->QueueInfo.PoppedQueueEntry;
                var isMahjong = IsMahjongDuty(popped);
                Svc.Log.Information($"[Mahjong] Pop-up: {popped.ContentType} {popped.Id}, accepting: {isMahjong}");
                if (isMahjong)
                {
                    DutyConfirmHelper.TryCommence();
                }
            }

            return;
        }

        if (Svc.Condition[ConditionFlag.InDutyQueue] || Svc.Condition[ConditionFlag.WaitingForDutyFinder] ||
            Svc.Condition[ConditionFlag.BoundByDuty56] || Svc.Condition[ConditionFlag.WaitingForDuty])
        {
            Status = "In queue";
            return;
        }

        Status = "Queuing";
        DutyFinderJoin.Tick(Cfg.Source);
    }

    private static bool IsMahjongDuty(ContentsId duty) =>
        duty.ContentType == ContentsType.Regular &&
        Svc.Data.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault(duty.Id)?.TerritoryType.RowId == MahjongSources.DutyTerritory;

    private static void StopTablePath()
    {
        if (tablePath is { IsCompleted: false })
        {
            MappingTheRealm.Stop();
        }

        tablePath = null;
    }

    private static void DisableConflictingModules()
    {
        ChocoboBreeding.StableErrand.Stop();
        var label = ModuleDisplayNames.Mahjong;
        void Disabled(string name) => DuoLog.Warning(Loc.Format(ChatStrings.DisabledXToEnableX, Loc.T(name), Loc.T(label)));

        foreach (var (module, name) in GoldSaucerArcadeMachineHelper.All
                     .Select(static machine => (GoldSaucerArcadeMachineHelper.GetModuleName(machine), GoldSaucerArcadeMachineHelper.GetDisplayName(machine)))
                     .Append((ModuleNames.KeyboundBrawler, ModuleDisplayNames.KeyboundBrawler)))
        {
            if (C.IsModuleEnabled(module))
            {
                C.SetModuleEnabled(module, false);
                Disabled(name);
            }
        }

        KeyboundBrawlerAutomation.KeyboundBrawlerAutoQueue = false;
        ChocoboRacing.ChocoboRacingSession.StopForConflict(label);
        if (TriadRunSession.ModuleEnabled)
        {
            TriadRunSession.ModuleEnabled = false;
            Disabled(ModuleDisplayNames.TripleTriad);
        }

        if (GoldSaucerGateRunner.IsRunning)
        {
            GoldSaucerGateRunner.Stop();
            Disabled(ModuleDisplayNames.GateRunner);
        }
    }
}
