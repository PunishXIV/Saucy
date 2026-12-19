using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Saucy.Framework;
using Saucy.Resources.Chat;
using System;
using System.Linq;
using System.Numerics;
using DalamudObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;

namespace Saucy.TripleTriad;

internal static unsafe partial class TriadMapNavigation
{
    private const int NpcInteractionAttemptsAbortLimit = 6;
    private static readonly TimeSpan NpcInteractionPhaseTimeout = TimeSpan.FromSeconds(10);

    private static bool IsPlayerWithinNpcInteractionRange(PendingNavigation pending) =>
        Player.Available && FindTriadNpcObject(pending.Npc) is { } npc && ObjectHelper.IsInInteractRange(npc);

    private static void TickAtNpc(PendingNavigation pending)
    {
        if (IsPlayerWithinNpcInteractionRange(pending))
        {
            if (SelectStringHelper.IsNpcListMenuVisible() && SelectStringHelper.TrySelectTriadEntry())
            {
                TriadNpcGate.MarkDialogueFlow();
                return;
            }

            if (!IsReadyForNpcInteraction())
            {
                return;
            }

            if (TryBeginTriadMatchAfterDeckOptimizer(pending) && !pending.AnnouncedTriadStart)
            {
                pending.AnnouncedTriadStart = true;
                Svc.Chat.Print(Loc.Format(ChatStrings.ArrivedAtXStartingTripleTriad, pending.Npc.Name));
            }
        }

        if (pending.Phase == NavigationPhase.AtNpc &&
            DateTime.UtcNow - pending.PhaseStartedUtc > TimeSpan.FromSeconds(45))
        {
            Svc.Chat.PrintError(ChatStrings.CouldNotReachTheTripleTriadNPC);
            ClearPending();
        }
    }

    private static bool TryBeginTriadMatchAfterDeckOptimizer(PendingNavigation pending)
    {
        if (!IsStableForNpcCommands())
        {
            return false;
        }

        if (TriadRun.IsNavigationBlockedWaitingForOptimizer(pending.Npc))
        {
            pending.PhaseStartedUtc = DateTime.UtcNow;
            return false;
        }

        pending.Phase = NavigationPhase.StartingTriadMatch;
        pending.PhaseStartedUtc = DateTime.UtcNow;
        TriadRunSession.EnableFromNavigation();
        return true;
    }

    private static void TickStartingTriadMatch(PendingNavigation pending)
    {
        if (TriadUiState.IsBoardVisible() || TriadUiState.IsResultVisible())
        {
            ClearPending();
            return;
        }

        if (TriadRun.IsNavigationBlockedWaitingForOptimizer(pending.Npc))
        {
            return;
        }

        if (IsBetweenAreas())
        {
            return;
        }

        if (TriadUiState.IsMatchRegistrationVisible() || TriadUiState.IsPrepDeckSelectVisible())
        {
            ClearPending();
            return;
        }

        if (SelectStringHelper.IsNpcListMenuVisible() ||
            SelectYesnoHelper.TryGetTriadYesno(out var _) ||
            TalkHelper.IsVisible())
        {
            if (TryAdvanceTriadStartDialog())
            {
                return;
            }
        }

        if (!IsReadyForNpcInteraction())
        {
            return;
        }

        if (TryAdvanceTriadStartDialog())
        {
            return;
        }

        if (TryInteractWithTriadNpc(pending.Npc))
        {
            pending.NpcInteractionAttempts++;

            if (pending.NpcInteractionAttempts >= NpcInteractionAttemptsAbortLimit)
            {
                TriadNpcUnlockHelper.Announce(TriadNpcUnlockHelper.FormatNavigationInteractAbortMessage(pending.Npc));
                ClearPending();
            }

            return;
        }

        if (DateTime.UtcNow - pending.PhaseStartedUtc > NpcInteractionPhaseTimeout)
        {
            Svc.Chat.PrintError(ChatStrings.CouldNotOpenTripleTriadWithThisNPC);
            ClearPending();
        }
    }

    private static bool EnsureDismountedForNpcInteraction()
    {
        if (Svc.Condition[ConditionFlag.Jumping] || Svc.Condition[ConditionFlag.MountOrOrnamentTransition])
        {
            return false;
        }

        if (!Svc.Condition[ConditionFlag.Mounted])
        {
            return true;
        }

        return TravelMountHelper.TryDismount();
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b) =>
        Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));

    private static bool TryInteractWithTriadNpc(TriadNpc? npc)
    {
        if (npc == null)
        {
            return false;
        }

        if (!IsReadyForNpcInteraction())
        {
            return false;
        }

        if (SelectStringHelper.IsNpcListMenuVisible())
        {
            return false;
        }

        var target = FindTriadNpcObject(npc);
        if (target == null || !ObjectHelper.IsInInteractRange(target))
        {
            return false;
        }

        if (Svc.Targets.Target?.GameObjectId != target.GameObjectId)
        {
            if (!EzThrottler.Throttle("SaucyNavTargetNpc", 400))
            {
                return false;
            }

            Svc.Targets.Target = target;
            return true;
        }

        if (!EzThrottler.Throttle("SaucyNavInteractNpc", 1000))
        {
            return false;
        }

        TargetSystem.Instance()->InteractWithObject((GameObject*)target.Address, false);
        return true;
    }

    private static IGameObject? FindTriadNpcObject(TriadNpc npc)
    {
        if (GameNpcDB.Get().mapNpcs.TryGetValue(npc.Id, out var npcInfo) && npcInfo.ENpcBaseId != 0)
        {
            if (FindWorldObjectByBaseId(npcInfo.ENpcBaseId, NpcInteractionRange + 5f) is { } byBaseId)
            {
                return byBaseId;
            }
        }

        return TriadNpcProximity.FindNearbyObject(npc, NpcInteractionRange + 2f) ??
               FindTriadNpcObjectByScan(npc);
    }

    private static IGameObject? FindWorldObjectByBaseId(uint baseId, float maxDistance = float.MaxValue)
    {
        IGameObject? closest = null;
        var closestDist = float.MaxValue;

        foreach (var obj in Svc.Objects)
        {
            if (obj.BaseId != baseId)
            {
                continue;
            }

            var dist = HorizontalDistance(Player.Position, obj.Position);
            if (dist <= maxDistance && dist < closestDist)
            {
                closestDist = dist;
                closest = obj;
            }
        }

        return closest;
    }

    private static IGameObject? FindTriadNpcObjectByScan(TriadNpc npc)
    {
        if (GameNpcDB.Get().mapNpcs.TryGetValue(npc.Id, out var npcInfo) && npcInfo.ENpcBaseId != 0)
        {
            if (FindWorldObjectByBaseId(npcInfo.ENpcBaseId) is { } byBaseId)
            {
                return byBaseId;
            }
        }

        return Svc.Objects
            .Where(obj => obj.ObjectKind == DalamudObjectKind.EventNpc && npc.IsMatchingObject(obj))
            .OrderBy(obj => HorizontalDistance(Player.Position, obj.Position))
            .FirstOrDefault();
    }
}
