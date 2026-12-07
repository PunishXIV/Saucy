using Saucy.Resources.Games;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.Automation.UIInput;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Saucy.Framework;
using Saucy.OutOnALimb;
using System;
using System.Collections.Generic;
using static ECommons.GenericHelpers;
namespace Saucy.FinerMiner;

public class FinerMinerModule : Module
{
    public override string InternalName => ModuleNames.FinerMiner;
    public override string Name => "The Finer Miner";

    public override void Enable() =>
        GoldSaucerArcadeLifecycle.OnModuleEnabled(GoldSaucerArcadeMachine.Miner);

    public override void Disable() =>
        GoldSaucerArcadeLifecycle.OnModuleDisabled(GoldSaucerArcadeMachine.Miner);
}

[Serializable]
public class MinerConfig
{
    public LimbDifficulty Difficulty = LimbDifficulty.Titan;
    public int Step = 10;

    /// <summary>Take the reward once this many rounds are won in one game. At least 1.</summary>
    public int MaxRoundsPerGame = 1;

    /// <summary>
    ///     Largest half-distance seen between two hits in one round, per difficulty. Both hits are
    ///     within the hit zone's radius of the sweet spot, so the radius is at least this.
    /// </summary>
    public Dictionary<LimbDifficulty, float> LearnedHitRadius = [];
}

public unsafe partial class MinerManager(MinerConfig cfg)
{
    private const GoldSaucerArcadeMachine Machine = GoldSaucerArcadeMachine.Miner;
    private const string MachineSanityThrottleKey = "Saucy.FinerMiner.MachineSanityCheck";
    private const uint StrongHit = 400;

    private const uint GoldSaucerTerritoryId = 144;

    private const int HitZoneOffset = 0x2B8;
    private readonly List<HitResult> Results = [];
    public MinerConfig Cfg = cfg;

    private bool DoubleDownCounted;
    private bool Exit;
    private long LastSeenTick;
    private uint LastSwingsLeft;
    private int? Next;
    private bool OldHitPending;
    private uint OldState;
    private bool OnlyRequest;
    private int? PendingCursor;
    private uint? PreviousHealth;
    private int? Request;
    private int RequestInput;
    private int RoundsWonThisGame;

    private void ToggleModule(bool enabled)
    {
        if (enabled)
        {
            GoldSaucerArcadeMachineHelper.DisableConflictingModules(Machine);
        }

        C.SetModuleEnabled(ModuleNames.FinerMiner, enabled);
    }

    private void DisableModule()
    {
        GoldSaucerArcadeRunSession.ClearStopForDutyFinder(Machine);
        GoldSaucerArcadeFakeBreak.Clear(Machine);
        C.SetModuleEnabled(ModuleNames.FinerMiner, false);
        C.Save();
    }

    private static void RegisterTrackedMachines() =>
        ObjectHelper.SetTrackedObjects(
            ArcadeMachineScopes.Miner,
            ArcadeMachineBaseIds.Miner,
            logLabel: ModuleNames.FinerMiner);

    internal static void ResetSession(bool unregisterMachines = true)
    {
        ArcadeMachineSession.ResetRunState(Machine);
        ArcadeMachineGate.ClearFlow(ArcadeMachineScopes.Miner);
        if (unregisterMachines)
        {
            ObjectHelper.ClearTrackedObjects(ArcadeMachineScopes.Miner);
        }

        EzThrottler.Throttle("Saucy.FinerMiner.Interact", 0, true);
        EzThrottler.Throttle("Saucy.FinerMiner.Interact.Target", 0, true);
        EzThrottler.Throttle("Saucy.FinerMiner.StartMenu", 0, true);
        EzThrottler.Throttle(MachineSanityThrottleKey, 0, true);
        EzThrottler.Throttle(GoldSaucerArcadeMachineHelper.GetDeclineStartThrottleKey(Machine), 0, true);
    }

    internal static void PrepareSession()
    {
        ResetSession(unregisterMachines: false);
        RegisterTrackedMachines();
        if (FindNearestMinerMachine() != null ||
            ObjectHelper.IsNearRememberedObject(
                ArcadeMachineScopes.Miner,
                ObjectHelper.GetHorizontalEdgeDistance))
        {
            ArcadeMachineGate.MarkFlow(ArcadeMachineScopes.Miner);
        }
    }

    private static IGameObject? FindNearestMinerMachine() =>
        ObjectHelper.FindNearest(
            ArcadeMachineScopes.Miner,
            ObjectHelper.GetHorizontalEdgeDistance,
            static obj => obj.BaseId == ArcadeMachineBaseIds.Miner[0] ? 2.5f : 4f);

    public static bool IsAnyMinerMachineInRange()
    {
        foreach (var obj in Svc.Objects)
        {
            if (Array.IndexOf(ArcadeMachineBaseIds.Miner, obj.BaseId) < 0)
            {
                continue;
            }

            var maxDistance = obj.BaseId == ArcadeMachineBaseIds.Miner[0] ? 2.5f : 4f;
            if (ObjectHelper.GetHorizontalEdgeDistance(obj) <= maxDistance)
            {
                return true;
            }
        }

        return false;
    }

    private static bool ShouldSkipMachineSanityCheck()
    {
        if (!Svc.ClientState.IsLoggedIn || !Player.Available)
        {
            return true;
        }

        if (Svc.Condition[ConditionFlag.BetweenAreas])
        {
            return true;
        }

        return false;
    }

    private void TryDisableForMissingMachine()
    {
        var throttleMs = Svc.ClientState.TerritoryType == GoldSaucerTerritoryId ? 5000 : 1000;
        if (!EzThrottler.Throttle(MachineSanityThrottleKey, throttleMs))
        {
            return;
        }

        DuoLog.Warning(GamesStrings.NoFinerMinerMachineNearbyMoveCloserToTheMachine);
        DisableModule();
    }

    private void InteractWithMinerMachine(IGameObject miner)
    {
        ObjectHelper.RememberObject(ArcadeMachineScopes.Miner, miner);

        if (!ObjectHelper.TryInteractWithObject(miner, "Saucy.FinerMiner.Interact"))
        {
            return;
        }

        ArcadeMachineSession.SetInteractPending(Machine, true);
        ArcadeMachineGate.MarkFlow(ArcadeMachineScopes.Miner);
    }

    private void Reset()
    {
        Results.Clear();
        Next = null;
        OldHitPending = false;
        PendingCursor = null;
        PreviousHealth = null;
    }

    private static int GetCursor() => FinerMinerInfo.GetDrawnCursorPercent() ?? 0;

    private bool SafeClickButtonAimg()
    {
        var ret = false;
        if (TryGetAddonByName<AtkUnitBase>("MiniGameAimg", out var addon) && IsAddonReady(addon))
        {
            // The aim addon has two layouts with different button ids (9 when AtkValues[1] == 4,
            // otherwise 37, which is the one Out on a Limb gets). Both store the button here.
            var button = *(AtkComponentButton**)((byte*)addon + FinerMinerInfo.AimButtonOffset);
            if (button != null && button->IsEnabled)
            {
                if (EzThrottler.Throttle("Saucy.FinerMiner.ClickAimg"))
                {
                    ret = true;
                    button->ClickAddonButton(addon);
                }
            }
        }

        return ret;
    }

    private bool SafeClickButtonMiner(int cursor)
    {
        var ret = false;
        if (TryGetAddonByName<AtkUnitBase>(FinerMinerInfo.AddonName, out var addon) && IsAddonReady(addon))
        {
            var reader = new ReaderMiniGameMiner(addon);
            var button = addon->GetComponentButtonById(FinerMinerInfo.NodeIds.SwingButton);
            if (button->IsEnabled && reader.State == TurnReady)
            {
                if (EzThrottler.Throttle("Saucy.FinerMiner.ClickSwing", 2000))
                {
                    PendingCursor = cursor;
                    PreviousHealth = GetHealth(addon);
                    ret = true;
                    button->ClickAddonButton(addon);
                }
            }
        }

        return ret;
    }

    public void RunModule()
    {
        try
        {
            if (!GoldSaucerArcadeMachineHelper.IsEnabled(Machine))
            {
                return;
            }

            if (!Player.Available)
            {
                return;
            }

            if (!IsScreenReady())
            {
                return;
            }

            if (ArcadeMachineSession.TickPendingShutdown(Machine))
            {
                return;
            }

            ArcadeMachineGate.TryReclaimSession(
                ArcadeMachineScopes.Miner,
                HasMinerSessionUi,
                () => FindNearestMinerMachine() != null);

            if (HasMinerSessionUi())
            {
                RunMinerMinigame();
                return;
            }

            if (Svc.Condition[ConditionFlag.OccupiedInQuestEvent] &&
                ArcadeMachineGate.IsUnrelatedQuestOccupancy(
                    ArcadeMachineScopes.Miner,
                    HasMinerSessionUi,
                    () => FindNearestMinerMachine() != null))
            {
                TryDisableForMissingMachine();
                return;
            }

            if (ArcadeMachineSession.BlocksRewardHandling(Machine) ||
                ArcadeMachineSession.IsPlayingFinalRound(Machine))
            {
                return;
            }

            if (!GoldSaucerArcadeRunSession.ShouldContinue(Machine))
            {
                if (GoldSaucerArcadeRunSession.HasStopCondition(Machine))
                {
                    ArcadeMachineSession.RequestShutdown(Machine);
                }

                return;
            }

            if (ShouldSkipMachineSanityCheck())
            {
                return;
            }

            if (GoldSaucerArcadeFakeBreak.IsActive(Machine) ||
                AutoRetainerPause.IsBlocking)
            {
                ArcadeMachineSession.ClearInteractPending(Machine);
                return;
            }

            var miner = FindNearestMinerMachine();
            if (miner == null)
            {
                TryDisableForMissingMachine();
                return;
            }

            if (ArcadeMachineSession.IsInteractPending(Machine))
            {
                if (!ArcadeMachineSession.TryClearStaleInteractPending(Machine, HasMinerSessionUi))
                {
                    return;
                }
            }

            InteractWithMinerMachine(miner);
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "[MinerManager] RunModule failed");
        }
    }
}
