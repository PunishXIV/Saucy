using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Saucy.Framework;
using Saucy.IPC;
using System;
using System.Linq;
using System.Numerics;
using DalamudObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;

namespace Saucy.TripleTriad;

internal static unsafe partial class TriadMapNavigation
{
    private const int NpcInteractionAttemptsAbortLimit = 6;
    private static readonly TimeSpan NpcInteractionPhaseTimeout = TimeSpan.FromSeconds(10);

    private static bool IsPlayerWithinNpcInteractionRange(PendingNavigation pending)
    {
        if (!Player.Available)
        {
            return false;
        }

        if (FindTriadNpcObject(pending.Npc) is { } npc)
        {
            return HorizontalDistance(Player.Position, npc.Position) <= NpcInteractionRange;
        }

        return Svc.ClientState.TerritoryType == pending.TargetTerritoryId &&
               HorizontalDistance(Player.Position, pending.Destination) <= NpcInteractionRange;
    }

    private static Vector3 ResolveNpcPosition(PendingNavigation pending) =>
        FindTriadNpcObject(pending.Npc)?.Position ?? pending.Destination;

    private static void TickAtNpc(PendingNavigation pending)
    {
        var npcPos = ResolveNpcPosition(pending);
        var horizDistToNpc = HorizontalDistance(Player.Position, npcPos);

        if (horizDistToNpc < NpcMinStandoffDistance)
        {
            if (IsReadyForNpcInteraction())
            {
                TryBackoffFromNpc(npcPos);
            }

            return;
        }

        if (horizDistToNpc <= NpcInteractionRange)
        {
            StopVnavIfRunning();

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
                Svc.Chat.Print(Loc.T("[Saucy] Arrived at {0}. Starting Triple Triad...", pending.Npc.Name));
            }
        }

        if (pending.Phase == NavigationPhase.AtNpc &&
            DateTime.UtcNow - pending.PhaseStartedUtc > TimeSpan.FromSeconds(45))
        {
            Svc.Chat.PrintError(Loc.T("[Saucy] Could not reach the Triple Triad NPC."));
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

        var npcPos = ResolveNpcPosition(pending);
        var horizDistToNpc = HorizontalDistance(Player.Position, npcPos);
        if (horizDistToNpc is <= NpcInteractionRange and >= NpcMinStandoffDistance)
        {
            StopVnavIfRunning();
        }

        if (horizDistToNpc < NpcMinStandoffDistance)
        {
            TryBackoffFromNpc(npcPos);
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
            Svc.Chat.PrintError(Loc.T("[Saucy] Could not open Triple Triad with this NPC."));
            ClearPending();
        }
    }

    private static bool TryBackoffFromNpc(Vector3 npcPos)
    {
        if (Vnavmesh.IsMoving())
        {
            return true;
        }

        if (!EzThrottler.Throttle("SaucyNavNpcBackoff", 2000))
        {
            return false;
        }

        return Vnavmesh.TryPathfindAndMoveTo(SnapDestinationNearPlayerFloor(GetNpcBackoffPoint(npcPos)));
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

        StopVnavIfRunning();
        return TravelMountHelper.TryDismount();
    }

    private static Vector3 GetNpcBackoffPoint(Vector3 npcPos, Vector3? fromPos = null)
    {
        var reference = fromPos ?? Player.Position;
        var awayFromNpc = reference - npcPos;
        awayFromNpc.Y = 0f;

        if (awayFromNpc.LengthSquared() < 0.25f)
        {
            var facing = Player.Rotation;
            awayFromNpc = new(MathF.Sin(facing), 0f, MathF.Cos(facing));
        }

        awayFromNpc = Vector3.Normalize(awayFromNpc);
        return npcPos + awayFromNpc * NpcStopDistance;
    }

    private static Vector3 SnapDestinationNearPlayerFloor(Vector3 position)
    {
        var indoor = !TravelMountHelper.CanMountInCurrentTerritory();
        var playerFloor = Vnavmesh.TryGetPointOnFloor(Player.Position, indoor) ?? Player.Position;
        var candidate = new Vector3(position.X, playerFloor.Y, position.Z);
        var snapped = Vnavmesh.TryGetPointOnFloor(candidate, indoor, 2f);
        if (snapped != null && MathF.Abs(snapped.Value.Y - playerFloor.Y) <= 1.5f)
        {
            return snapped.Value;
        }

        return candidate;
    }

    private static void StopVnavIfRunning()
    {
        if (Vnavmesh.IsMoving())
        {
            Vnavmesh.StopPath();
        }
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
        if (target == null)
        {
            return false;
        }

        var distToTarget = HorizontalDistance(Player.Position, target.Position);
        if (distToTarget is > NpcInteractionRange or < NpcMinStandoffDistance)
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
