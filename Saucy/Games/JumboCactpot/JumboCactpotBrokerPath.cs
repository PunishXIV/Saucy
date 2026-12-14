using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using Saucy.Cactpot;
using Saucy.Framework;
using Saucy.IPC;
using System;

namespace Saucy.JumboCactpot;

internal static class JumboCactpotBrokerPath
{
    private const string BrokerInteractKey = "Saucy.JumboCactpot.BrokerInteract";
    private const string CashierInteractKey = "Saucy.JumboCactpot.CashierInteract";

    // The broker stands behind a counter: at 2 there is no reachable spot and every route fails.
    private const float BrokerInteractRange = 3f;

    private static bool requested;
    private static System.Threading.Tasks.Task? path;
    private const string BrokerPathThrottleKey = "Saucy.JumboCactpot.BrokerPath";

    internal static bool IsComplete { get; private set; }

    internal static bool IsActive => requested && !IsComplete;

    internal static void Reset()
    {
        requested = false;
        IsComplete = false;
        ReleasePath();
    }

    internal static void Request()
    {
        if (IsComplete)
        {
            return;
        }

        requested = true;
    }

    internal static void Tick()
    {
        if (IsComplete || !requested)
        {
            return;
        }

        if (!Vnavmesh.IsInstalled)
        {
            Reset();
            return;
        }

        if (Svc.Condition[ConditionFlag.BetweenAreas])
        {
            Reset();
            return;
        }

        if (!Player.Interactable)
        {
            return;
        }

        if (IsBrokerFlowActive())
        {
            Finish();
            return;
        }

        if (IsMovementPaused())
        {
            return;
        }

        var npc = ObjectHelper.FindNearestByBaseId(CactpotNpcs.JumboBrokerBaseId);
        if (npc == null)
        {
            return;
        }

        if (CanInteract(npc))
        {
            ReleasePath();

            if (!TravelMountHelper.TryDismount())
            {
                return;
            }

            ObjectHelper.TryInteractWithObject(npc, BrokerInteractKey);
            return;
        }

        if (path is { IsCompleted: false } || !MappingTheRealm.IsInstalled || !EzThrottler.Throttle(BrokerPathThrottleKey, 4000))
        {
            return;
        }

        path = MappingTheRealm.PathToInteractable(Svc.ClientState.TerritoryType, npc.Position, npc.BaseId, BrokerInteractRange);
    }

    private static bool CanInteract(IGameObject npc) =>
        Vnavmesh.IsWithinHorizontalRange(npc.Position, BrokerInteractRange) ||
        ObjectHelper.GetHorizontalEdgeDistance(npc) <= 2.25f;

    private static void Finish()
    {
        requested = false;
        IsComplete = true;
        ReleasePath();
    }

    private static void ReleasePath()
    {
        if (path is { IsCompleted: false })
        {
            MappingTheRealm.Stop();
        }

        path = null;
    }

    private static readonly System.Numerics.Vector3 CashierPosition = new(126.421f, 12.955f, -20.249f);

    private static System.Threading.Tasks.Task? cashierRoute;
    private static DateTime? cashierTalkDeadlineUtc;

    internal static System.Threading.Tasks.Task TravelToCashier()
    {
        cashierTalkDeadlineUtc = null;
        cashierRoute = MappingTheRealm.PathToInteractable(144, CashierPosition, CactpotNpcs.CashierBaseId, BrokerInteractRange);
        return cashierRoute;
    }

    internal static void CancelCashierTalk()
    {
        cashierRoute = null;
        cashierTalkDeadlineUtc = null;
    }

    internal static bool IsGoingToCashier => cashierRoute != null;

    internal static void Abort()
    {
        if (cashierRoute is { IsCompleted: false })
        {
            MappingTheRealm.Stop();
        }

        CancelCashierTalk();
        Reset();
    }

    internal static bool TryStartCashierTalk()
    {
        if (cashierRoute is not { IsCompleted: true } || MappingTheRealm.IsPathing())
        {
            return false;
        }

        cashierTalkDeadlineUtc ??= DateTime.UtcNow.AddSeconds(10);
        if (!cashierRoute.IsCompletedSuccessfully || DateTime.UtcNow > cashierTalkDeadlineUtc)
        {
            CancelCashierTalk();
            return false;
        }

        if (GenericHelpers.IsOccupied())
        {
            if (!CactpotDialogueHelper.IsTargetingCashier())
            {
                return false;
            }

            CancelCashierTalk();
            return true;
        }

        var npc = ObjectHelper.FindNearestByBaseId(CactpotNpcs.CashierBaseId);
        if (npc != null && CanInteract(npc))
        {
            ObjectHelper.TryInteractWithObject(npc, CashierInteractKey);
        }

        return false;
    }

    private static bool IsBrokerFlowActive() =>
        ObjectHelper.HasInitiatedDialogue(CactpotNpcs.JumboBrokerScope) ||
        CactpotDialogueHelper.IsJumboInputVisible();

    private static bool IsMovementPaused() =>
        TalkHelper.IsVisible() ||
        SelectStringHelper.IsNpcListMenuVisible() ||
        SelectYesnoHelper.IsVisible();
}
