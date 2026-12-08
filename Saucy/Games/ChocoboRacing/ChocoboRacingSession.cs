using Dalamud.Game.ClientState.Conditions;
using ECommons.Automation.UIInput;
using ECommons.GameHelpers;
using ECommons.PartyFunctions;
using ECommons.Throttlers;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Saucy.Framework;
using Saucy.KeyboundBrawler;
using Saucy.Resources.Chat;
using System;
using static ECommons.GenericHelpers;

namespace Saucy.ChocoboRacing;

public sealed class ChocoboRacingModule : Module
{
    public override string InternalName => ModuleNames.ChocoboRacing;
    public override string Name => "Chocobo Racing";

    public override void Enable() => Svc.Framework.Update += OnFrameworkUpdate;

    public override void Disable()
    {
        Svc.Framework.Update -= OnFrameworkUpdate;
        ChocoboRacingSession.Reset();
    }

    private static void OnFrameworkUpdate(IFramework _) => ChocoboRacingSession.Tick();
}

internal static unsafe class ChocoboRacingSession
{
    private const uint JoinButtonNodeId = 74;
    private static int racesDone;
    private static bool raceStarted;
    private static bool resultHandled;
    private static bool cooldownArmed;
    private static long nextQueueAt;
    private static long rewardUntil;
    private static int lastMgp = -1;
    private static uint lastTerritory;
    private static bool keybindWarningShown;

    public static string Status { get; private set; } = "Waiting";

    public static bool IsEnabled => C.IsModuleEnabled(ModuleNames.ChocoboRacing);

    public static bool IsActive => IsEnabled && (IsInRace || Svc.Condition[ConditionFlag.InDutyQueue] || Svc.Condition[ConditionFlag.WaitingForDutyFinder]);

    public static bool IsInRace => ChocoboRaceTrack.IsRaceTerritory(Svc.ClientState.TerritoryType);

    public static int RemainingRaces => Math.Max(0, Math.Max(1, C.ChocoboRacing.RaceCount) - racesDone);

    private static ChocoboRacingSettings Cfg => C.ChocoboRacing;

    public static void SetEnabled(bool on)
    {
        if (on)
        {
            DisableConflictingModules();
            racesDone = 0;
            nextQueueAt = 0;
            keybindWarningShown = false;
        }

        C.SetModuleEnabled(ModuleNames.ChocoboRacing, on);
        C.Save();
    }

    public static void StopForConflict(string enablingName)
    {
        if (!IsEnabled)
        {
            return;
        }

        SetEnabled(false);
        DuoLog.Warning(Loc.Format(ChatStrings.DisabledXToEnableX, Loc.T(ModuleDisplayNames.ChocoboRacing), Loc.T(enablingName)));
    }

    public static void Reset()
    {
        ChocoboRaceDriver.Release();
        raceStarted = false;
        resultHandled = false;
        rewardUntil = 0;
        lastMgp = -1;
        Status = "Waiting";
    }

    public static void Tick()
    {
        if (!Player.Available)
        {
            ChocoboRaceDriver.Release();
            return;
        }

        TrackTerritory();
        if (IsInRace)
        {
            TickRace();
        }
        else
        {
            ChocoboRaceDriver.Release();
            TickConfirm();
            TickQueue();
        }

        TickRewards();
    }

    private static void TrackTerritory()
    {
        var territory = Svc.ClientState.TerritoryType;
        if (territory == lastTerritory)
        {
            return;
        }

        lastTerritory = territory;
        raceStarted = false;
        resultHandled = false;
        if (cooldownArmed)
        {
            cooldownArmed = false;
            nextQueueAt = Environment.TickCount64 + Math.Max(1, Cfg.CooldownSeconds) * 1000L;
        }
    }

    private static void TickRace()
    {
        var state = ChocoboRaceReader.GetState();
        if (state == RaceChocoboDirector.RaceState.Racing && !raceStarted)
        {
            raceStarted = true;
            lastMgp = ChocoboRaceReader.GetMgp();
        }

        if (raceStarted)
        {
            WarnMissingKeybinds();
            ChocoboRaceDriver.Drive();
            Status = state == RaceChocoboDirector.RaceState.Racing ? "Racing" : "Waiting for the race to start";
        }
        else
        {
            ChocoboRaceDriver.Release();
            Status = "Waiting for the race to start";
        }

        TickResult();
    }

    private static void WarnMissingKeybinds()
    {
        if (keybindWarningShown || ChocoboRaceDriver.MissingKeybinds.Count == 0)
        {
            return;
        }

        keybindWarningShown = true;
        DuoLog.Warning(Loc.Format(ChatStrings.ChocoboRacingNeedsTheseKeybindsWithoutAModifierKeyX, string.Join(", ", ChocoboRaceDriver.MissingKeybinds)));
    }

    private static void TickResult()
    {
        if (resultHandled || !ChocoboRaceReader.TryGetResultLeaveButton(out var addon) || !EzThrottler.Throttle("Saucy.ChocoboRacing.Leave", 1000))
        {
            return;
        }

        var won = ChocoboRaceReader.TryGetLocalRacer(out var racer) && racer.CurrentPlace == 1;
        Svc.Log.Information($"[ChocoboRacing] Result: place {racer.CurrentPlace}, finished {racer.HasFinished}");
        if (raceStarted)
        {
            rewardUntil = Environment.TickCount64 + 15000;
            StatsSessionClock.MarkChocoboRacingActive();
            C.UpdateStats(stats =>
            {
                stats.ChocoboRacesRun++;
                if (won)
                {
                    stats.ChocoboRaceWins++;
                }
            });
            if (!Cfg.WinsOnly || won)
            {
                racesDone++;
            }

            C.Save();
        }

        resultHandled = true;
        addon->LeaveButton->ClickAddonButton(&addon->AtkUnitBase);
        cooldownArmed = true;
        if (RemainingRaces == 0)
        {
            Svc.Chat.Print(Loc.Format(ChatStrings.ChocoboRacingFinishedXRacesTurningItOff, racesDone));
            SetEnabled(false);
        }
    }

    private static void TickRewards()
    {
        if (Environment.TickCount64 > rewardUntil || lastMgp < 0)
        {
            return;
        }

        var mgp = ChocoboRaceReader.GetMgp();
        if (mgp > lastMgp)
        {
            var gained = mgp - lastMgp;
            C.UpdateStats(stats => stats.ChocoboRaceMGP += gained);
            C.Save();
        }

        lastMgp = mgp;
    }

    private static void TickConfirm()
    {
        if (!TryGetAddonMaster<AddonMaster.ContentsFinderConfirm>(out var confirm) || !confirm.IsAddonReady)
        {
            return;
        }

        var popped = ContentsFinder.Instance()->QueueInfo.PoppedQueueEntry;
        if (popped.ContentType == ContentsType.Roulette && popped.Id == (uint)Cfg.Roulette &&
            EzThrottler.Throttle("Saucy.ChocoboRacing.Commence", 2000))
        {
            confirm.Commence();
        }
    }

    private static void TickQueue()
    {
        if (Svc.Condition[ConditionFlag.InDutyQueue] || Svc.Condition[ConditionFlag.WaitingForDutyFinder])
        {
            Status = "In queue";
            return;
        }

        if (!Player.Interactable || !IsScreenReady() ||
            Svc.Condition[ConditionFlag.BoundByDuty56] ||
            Svc.Condition[ConditionFlag.BetweenAreas] ||
            Svc.Condition[ConditionFlag.BetweenAreas51] ||
            Svc.Condition[ConditionFlag.WaitingForDuty] ||
            UniversalParty.Members.Count > 1 ||
            Environment.TickCount64 < nextQueueAt)
        {
            Status = "Waiting";
            return;
        }

        Status = "Queuing";
        var agent = AgentContentsFinder.Instance();
        var selected = agent->SelectedDuty;
        var isSelected = selected.ContentType == ContentsType.Roulette && selected.Id == (uint)Cfg.Roulette;
        if (!TryGetAddonByName<AtkUnitBase>("ContentsFinder", out var finder) || !finder->IsReady() || !isSelected)
        {
            if (EzThrottler.Throttle("Saucy.ChocoboRacing.OpenFinder", 2500))
            {
                agent->OpenRouletteDuty((byte)Cfg.Roulette);
            }

            return;
        }

        var join = finder->GetComponentButtonById(JoinButtonNodeId);
        if (join != null && join->IsEnabled && join->AtkResNode->IsVisible() && EzThrottler.Throttle("Saucy.ChocoboRacing.Join", 5000))
        {
            join->ClickAddonButton(finder);
        }
    }

    private static void DisableConflictingModules()
    {
        var label = ModuleDisplayNames.ChocoboRacing;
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
