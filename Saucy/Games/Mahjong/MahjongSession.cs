using Dalamud.Game.ClientState.Conditions;
using ECommons.Automation.UIInput;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Saucy.Framework;
using Saucy.IPC;
using Saucy.KeyboundBrawler;
using Saucy.Resources.Chat;
using System;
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
    private const uint JoinButtonNodeId = 74;
    private const float TableRange = 3f;
    private const long CooldownMs = 3000;

    private static int matchesDone;
    private static long nextStartAt;
    private static long tableMoveAt;
    private static int mgpAtMatchStart = -1;
    private static long rewardUntil;
    private static Task? tablePath;

    public static string Status { get; private set; } = "Waiting";

    public static bool IsEnabled => C.IsModuleEnabled(ModuleNames.Mahjong);

    public static bool IsInMatch => MahjongGame.GetAgent() != null;

    public static bool IsActive => IsEnabled && (IsInMatch || TableFlowActive || Svc.Condition[ConditionFlag.InDutyQueue] || Svc.Condition[ConditionFlag.WaitingForDutyFinder]);

    private static bool TableFlowActive { get; set; }
    private static bool finishWhenOut;

    public static int RemainingMatches => Math.Max(0, Math.Max(1, Cfg.MatchCount) - matchesDone);

    private static MahjongSettings Cfg => C.Mahjong;

    public static void SetEnabled(bool on)
    {
        if (on)
        {
            DisableConflictingModules();
            matchesDone = 0;
            nextStartAt = 0;
        }

        C.SetModuleEnabled(ModuleNames.Mahjong, on);
        C.Save();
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
        mgpAtMatchStart = -1;
        Status = "Waiting";
    }

    public static void Tick()
    {
        TickRewards();
        if (!Player.Available)
        {
            return;
        }

        if (IsInMatch)
        {
            StopTablePath();
            if (mgpAtMatchStart < 0)
            {
                mgpAtMatchStart = GetMgp();
            }

            Status = "Playing";
            nextStartAt = Environment.TickCount64 + CooldownMs;
            return;
        }

        if (finishWhenOut && !TryGetAddonByName<AtkUnitBase>("EmjRankResult", out _))
        {
            Svc.Chat.Print(Loc.Format(ChatStrings.MahjongFinishedXMatchesTurningItOff, matchesDone));
            SetEnabled(false);
            return;
        }

        if (Environment.TickCount64 < nextStartAt || !Player.Interactable || !IsScreenReady() ||
            Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51])
        {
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
        rewardUntil = Environment.TickCount64 + 20000;
        if (!Cfg.WinsOnly || won)
        {
            matchesDone++;
        }

        C.Save();
        finishWhenOut = RemainingMatches == 0;
    }

    private static void TickRewards()
    {
        if (mgpAtMatchStart < 0 || IsInMatch || Environment.TickCount64 > rewardUntil)
        {
            return;
        }

        var mgp = GetMgp();
        if (mgp > mgpAtMatchStart)
        {
            var gained = mgp - mgpAtMatchStart;
            C.UpdateStats(stats => stats.MahjongMGP += gained);
            C.Save();
            mgpAtMatchStart = -1;
        }
    }

    private static int GetMgp()
    {
        var inventory = InventoryManager.Instance();
        return inventory != null ? (int)inventory->GetGoldSaucerCoin() : -1;
    }

    private static void TickTable()
    {
        TableFlowActive = false;
        if (Svc.ClientState.TerritoryType != MahjongSources.GoldSaucerTerritory)
        {
            Status = "Go to the Gold Saucer";
            return;
        }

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
            Status = "Go to the Mahjong tables";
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

        if (ObjectHelper.GetHorizontalEdgeDistance(table) > TableRange)
        {
            Status = "Moving to the table";
            if (!MappingTheRealm.IsInstalled || tablePath is { IsCompleted: false } || Environment.TickCount64 < tableMoveAt)
            {
                return;
            }

            tableMoveAt = Environment.TickCount64 + 4000;
            tablePath = MappingTheRealm.PathToInteractable(Svc.ClientState.TerritoryType, table.Position, table.BaseId, TableRange);
            return;
        }

        StopTablePath();
        Status = "Sitting down";
        ObjectHelper.TryInteractWithObject(table, "Saucy.Mahjong.Table");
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
                DutyConfirmHelper.TryCommence();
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
        var agent = AgentContentsFinder.Instance();
        var selected = agent->SelectedDuty;
        var isSelected = selected.ContentType == ContentsType.Regular && selected.Id == Cfg.Source;
        if (!TryGetAddonByName<AtkUnitBase>("ContentsFinder", out var finder) || !finder->IsReady() || !isSelected)
        {
            if (EzThrottler.Throttle("Saucy.Mahjong.OpenFinder", 2500))
            {
                agent->OpenRegularDuty(Cfg.Source);
            }

            return;
        }

        var join = finder->GetComponentButtonById(JoinButtonNodeId);
        if (join != null && join->IsEnabled && join->AtkResNode->IsVisible() && EzThrottler.Throttle("Saucy.Mahjong.Join", 5000))
        {
            join->ClickAddonButton(finder);
        }
    }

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
        var label = ModuleDisplayNames.Mahjong;
        void Disabled(string name) => DuoLog.Warning(Loc.Format(ChatStrings.DisabledXToEnableX, Loc.T(name), Loc.T(label)));

        foreach (var (module, name) in new[]
                 {
                     (ModuleNames.CuffACur, ModuleDisplayNames.CuffACur),
                     (ModuleNames.OutOnALimb, ModuleDisplayNames.OutOnALimb),
                     (ModuleNames.FinerMiner, ModuleDisplayNames.FinerMiner),
                     (ModuleNames.KeyboundBrawler, ModuleDisplayNames.KeyboundBrawler),
                 })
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
