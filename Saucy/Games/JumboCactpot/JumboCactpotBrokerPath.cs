using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using Saucy.Cactpot;
using Saucy.Framework;
using Saucy.IPC;

namespace Saucy.JumboCactpot;

internal static class JumboCactpotBrokerPath
{
    private const string BrokerInteractKey = "Saucy.JumboCactpot.BrokerInteract";

    private const float BrokerPathCloseRange = 2f;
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

        if (CanInteractWithBroker(npc))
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

        path = MappingTheRealm.PathToInteractable(Svc.ClientState.TerritoryType, npc.Position, npc.BaseId, BrokerPathCloseRange);
    }

    private static bool CanInteractWithBroker(IGameObject npc) =>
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

    private static readonly System.Numerics.Vector3 BrokerPosition = new(122.855f, 12.985f, -9.366f);

    /// <summary>For /saucy jumbo go: travel to the Jumbo Cactpot broker from anywhere.</summary>
    internal static System.Threading.Tasks.Task TravelToBroker() =>
        MappingTheRealm.PathToInteractable(144, BrokerPosition, CactpotNpcs.JumboBrokerBaseId, BrokerInteractRange);

    private static bool IsBrokerFlowActive() =>
        ObjectHelper.HasInitiatedDialogue(CactpotNpcs.JumboBrokerScope) ||
        CactpotDialogueHelper.IsJumboInputVisible();

    private static bool IsMovementPaused() =>
        TalkHelper.IsVisible() ||
        SelectStringHelper.IsNpcListMenuVisible() ||
        SelectYesnoHelper.IsVisible();
}
