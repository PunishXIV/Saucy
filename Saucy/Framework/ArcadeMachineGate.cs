using Dalamud.Game.ClientState.Conditions;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI;
using System;
namespace Saucy.Framework;

internal static class ArcadeMachineScopes
{
    public const string Limb = "Arcade.Limb";
    public const string Cuff = "Arcade.Cuff";
    public const string Miner = "Arcade.Miner";
}

internal static class ArcadeMachineBaseIds
{
    internal static readonly uint[] Cuff = [2005029u, 197370u];

    internal static readonly uint[] Limb = [2005423u, 197371u];

    internal static readonly uint[] Miner = [2006037u, 197372u];

    // Not automated yet. First id is the Gold Saucer cabinet (EObj), second the housing furniture.
    internal static readonly uint[] MonsterToss = [2004804u, 197369u];

    internal static readonly uint[] MooglesPaw = [2005036u, 197368u];

    internal static readonly uint[] CrystalTowerStriker = [2005035u, 197283u];
}

public static unsafe class ArcadeMachineGate
{
    private static readonly TimedFlowWindow LimbFlow = new(TimeSpan.FromSeconds(45));
    private static readonly TimedFlowWindow CuffFlow = new(TimeSpan.FromSeconds(45));
    private static readonly TimedFlowWindow MinerFlow = new(TimeSpan.FromSeconds(45));

    public static bool IsInFlow(string scope) =>
        scope switch
        {
            ArcadeMachineScopes.Limb => LimbFlow.IsActive,
            ArcadeMachineScopes.Cuff => CuffFlow.IsActive,
            ArcadeMachineScopes.Miner => MinerFlow.IsActive,
            var _ => false
        };

    public static void MarkFlow(string scope)
    {
        switch (scope)
        {
            case ArcadeMachineScopes.Limb:
                LimbFlow.Mark();
                break;
            case ArcadeMachineScopes.Cuff:
                CuffFlow.Mark();
                break;
            case ArcadeMachineScopes.Miner:
                MinerFlow.Mark();
                break;
        }
    }

    public static void ClearFlow(string scope)
    {
        switch (scope)
        {
            case ArcadeMachineScopes.Limb:
                LimbFlow.Clear();
                break;
            case ArcadeMachineScopes.Cuff:
                CuffFlow.Clear();
                break;
            case ArcadeMachineScopes.Miner:
                MinerFlow.Clear();
                break;
        }
    }

    public static bool IsUsingMachine() =>
        ObjectHelper.GetActiveEventId(EventHandlerContent.GoldSaucerArcadeMachine) != 0;

    public static bool HasVisibleArcadeStartMenu() =>
        SelectStringHelper.TryGetArcadeMenu(out var menu) &&
        SelectStringHelper.IsArcadeYesnoMenu(menu);

    public static bool CanAutomateArcadeMenu(string scope) =>
        ObjectHelper.HasInitiatedArcadeMenu(scope) ||
        (IsInFlow(scope) && HasVisibleArcadeStartMenu());

    public static bool CanAutomateArcadeYesno(string scope) =>
        ObjectHelper.HasInitiatedArcadeMenu(scope) ||
        (IsInFlow(scope) && ObjectHelper.IsTargeting(scope));

    internal static bool TryConfirmStartMenu(
        GoldSaucerArcadeMachine machine,
        string throttleKey,
        int throttleMs = 400,
        AddonSelectString* menu = null)
    {
        if (!GoldSaucerArcadeMachineHelper.IsEnabled(machine) ||
            ArcadeMachineSession.BlocksAnotherStart(machine) ||
            !GoldSaucerArcadeRunSession.ShouldContinue(machine) ||
            GoldSaucerArcadeFakeBreak.IsActive(machine) ||
            AutoRetainerPause.IsBlocking)
        {
            return false;
        }

        var scope = GoldSaucerArcadeMachineHelper.GetScope(machine);
        if (!CanAutomateArcadeMenu(scope))
        {
            return false;
        }

        if (!EzThrottler.Throttle(throttleKey, throttleMs))
        {
            return false;
        }

        if (menu == null && !SelectStringHelper.TryGetArcadeMenu(out menu))
        {
            return false;
        }

        if (!SelectStringHelper.IsArcadeYesnoMenu(menu) ||
            !SelectStringHelper.TrySelectYesEntry(menu))
        {
            return false;
        }

        if (GoldSaucerArcadeRunSession.PlayXTimes(machine) &&
            GoldSaucerArcadeRunSession.GetRemaining(machine) == 1)
        {
            ArcadeMachineSession.MarkPlayingFinalRound(machine);
        }

        ArcadeMachineSession.ClearInteractPending(machine);
        MarkFlow(scope);
        return true;
    }

    public static void TryReclaimSession(string scope, Func<bool> hasMinigameUi, Func<bool> isNearMachine)
    {
        if (IsInFlow(scope))
        {
            return;
        }

        if (hasMinigameUi() ||
            ObjectHelper.HasInitiatedArcadeMenu(scope) ||
            ObjectHelper.IsTargeting(scope) ||
            isNearMachine())
        {
            MarkFlow(scope);
        }
    }

    public static bool IsUnrelatedQuestOccupancy(
        string scope,
        Func<bool> hasMinigameUi,
        Func<bool> isNearMachine) =>
        Svc.Condition[ConditionFlag.OccupiedInQuestEvent] &&
        !hasMinigameUi() &&
        !ObjectHelper.HasInitiatedArcadeMenu(scope) &&
        !ObjectHelper.IsTargeting(scope) &&
        !isNearMachine();

    public static void RefreshFlow(
        string scope,
        bool inTimedFlow,
        Action markFlow,
        Func<bool> hasModuleUi)
    {
        if (!ObjectHelper.IsTargeting(scope) && !inTimedFlow)
        {
            return;
        }

        if (!inTimedFlow && !ObjectHelper.HasInitiatedArcadeMenu(scope))
        {
            return;
        }

        if (hasModuleUi())
        {
            markFlow();
        }
    }
}
