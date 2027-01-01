using Dalamud.Game.ClientState.Conditions;
using ECommons.EzIpcManager;
using System;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using ENpcBase = Lumina.Excel.Sheets.ENpcBase;
namespace Saucy.IPC;

internal static class MappingTheRealm
{
    // ApiVersion is still 1 in 2.0, so it can't tell the older ones apart.
    private static readonly Version MinVersion = new(2, 0, 0, 0);

    private static readonly MovementOptions Queued = new();

    private static Task npcWalk = Task.CompletedTask;
    private static CancellationTokenSource npcWalkCancel = new();

    [EzIPC("IsPathing")]
    private static Func<bool> IsPathingRpc = null!;

    [EzIPC("IsMoving")]
    private static Func<bool> IsMovingRpc = null!;

    [EzIPC("IsPathfinding")]
    private static Func<bool> IsPathfindingRpc = null!;

    [EzIPC("GetMeshStatus")]
    private static Func<(uint TerritoryId, bool GroundReady, bool FlightReady, bool JumpsReady, bool IsBuilding, float Progress)> GetMeshStatusRpc = null!;

    [EzIPC("GetNavigationStatus")]
    private static Func<string> GetNavigationStatusRpc = null!;

    [EzIPC("GetFloor")]
    private static Func<Vector3, bool, float, Vector3?> GetFloorRpc = null!;

    [EzIPC("CalculatePath")]
    private static Func<Vector3, Vector3, bool, CancellationToken, Task<Vector3[]>> CalculatePathRpc = null!;

    [EzIPC("CanFly")]
    private static Func<bool> CanFlyRpc = null!;

    [EzIPC("MoveToWithOptions")]
    private static Func<Vector3, bool, object?, Task> MoveToRpc = null!;

    [EzIPC("MoveAlongPath")]
    private static Func<Vector3[], bool, Task> MoveAlongPathRpc = null!;

    [EzIPC("PathToInteractable")]
    private static Func<uint, Vector3, uint, float, object?, Task> PathToInteractableRpc = null!;

    [EzIPC("PathToArea")]
    private static Func<uint, Vector3, float, bool, object?, Task> PathToAreaRpc = null!;

    [EzIPC("PathToNearestEobj")]
    private static Func<uint[], object?, Task> PathToNearestEobjRpc = null!;

    [EzIPC("Stop")]
    private static Action StopRpc = null!;

    public static bool IsInstalled =>
        SubscriptionManager.IsInitialized(IPCNames.MappingTheRealm) && !IsOutdated;

    public static bool IsOutdated =>
        Svc.PluginInterface.InstalledPlugins.Any(static x => x.InternalName == IPCNames.MappingTheRealm && x.IsLoaded && x.Version < MinVersion);

    public static bool IsPathing() => !npcWalk.IsCompleted || IsOnRoute();

    private static bool IsOnRoute() =>
        SubscriptionManager.IsInitialized(IPCNames.MappingTheRealm) &&
        ((IsPathingRpc.TryInvoke(out var pathing) && pathing) || IsMoving());

    // MTR waits without a limit for a zone's first map, so time limits on a trip must not run meanwhile.
    public static bool IsWaitingForMap() =>
        IsInstalled && GetNavigationStatusRpc.TryInvoke(out var status) && status == "WaitingForMesh";

    public static bool ShouldDeferHeavyWork() =>
        IsMeshBuilding() || (IsInstalled && IsPathfinding());

    public static bool ShouldDeferDeckOptimizerWork() =>
        IsMeshBuilding() || (IsInstalled && (IsPathfinding() || IsMoving()));

    // Walks other plugins start through MTR's old vnavmesh calls only show up here, and MTR refuses a route during one.
    private static bool IsMoving() => IsMovingRpc.TryInvoke(out var moving) && moving;

    private static bool IsPathfinding() => IsPathfindingRpc.TryInvoke(out var pathfinding) && pathfinding;

    private static bool IsMeshBuilding() => MapProgress != null;

    public static float? MapProgress =>
        IsInstalled && GetMeshStatusRpc.TryInvoke(out var status) && status is { IsBuilding: true, GroundReady: false } ? Math.Clamp(status.Progress, 0f, 1f) : null;

    public static Vector3[] SpotsAround(Vector3 npc, bool landing = false) =>
        Svc.Objects.LocalPlayer is { } player
            ? StandingSpot.Around(npc, player.Position, StandingSpot.Others(Svc.Objects, player.Position), GetReachableFloor, spot => StandingSpot.Sees(spot, npc), landing ? spot => StandingSpot.CanLand(spot, player.Position) : StandingSpot.IsLevel)
            : [];

    private static Vector3? GetReachableFloor(Vector3 position) =>
        IsInstalled && GetFloorRpc.TryInvoke(position, false, StandingSpot.FloorSearch, out var floor) ? floor : null;

    public static Task MoveTo(Vector3 destination) =>
        StartRoute(() => MoveToRpc(destination, false, Queued));

    public static Task MoveStraightTo(Vector3 destination) =>
        // This call can't wait its turn, and MTR writes a failure report for every refused route.
        IsPathing()
            ? Task.FromException(new InvalidOperationException("MappingTheRealm is already on a route."))
            : StartRoute(() => MoveAlongPathRpc([destination], false));

    public static Task PathToInteractable(uint territoryId, Vector3 position, uint baseId) =>
        StartRoute(() => Svc.Data.GetExcelSheet<ENpcBase>().HasRow(baseId)
            ? StartNpcWalk(territoryId, position)
            : PathToInteractableRpc(territoryId, position, baseId, 0f, Queued));

    public static Task PathToNearestEobj(uint[] objectIds) =>
        StartRoute(() => PathToNearestEobjRpc(objectIds, Queued));

    private static Task StartNpcWalk(uint territoryId, Vector3 npc)
    {
        npcWalkCancel = new();
        var token = npcWalkCancel.Token;
        return npcWalk = Svc.Framework.Run(() => StandingSpot.Walk(
            // GATE NPCs aren't loaded between GATEs, and a route to a missing NPC fails on arrival.
            () => PathToAreaRpc(territoryId, npc, StandingSpot.ApproachRange, true, Queued),
            IsMeshBuilding,
            () => CanSwitch(territoryId, npc) ? SpotsAround(npc, landing: true) : [],
            spot => LengthTo(spot, token),
            spot => PathToAreaRpc(territoryId, spot, StandingSpot.Reach, true, new MovementOptions { ReplaceOwnRoute = true, StayInZone = true, LandAndDismount = true }),
            $"No free spot near the NPC at {npc}.", token), token);
    }

    // Switching routes stops the player, and in the middle of a jump that drops them short.
    private static bool CanSwitch(uint territoryId, Vector3 npc) =>
        Svc.ClientState.TerritoryType == territoryId &&
        Svc.Objects.LocalPlayer is { } player && Vector3.Distance(player.Position, npc) <= StandingSpot.LookRange &&
        !Svc.Condition.Any(ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51, ConditionFlag.Jumping, ConditionFlag.Casting, ConditionFlag.MountOrOrnamentTransition);

    private static Task<float?> LengthTo(Vector3 spot, CancellationToken token) => Svc.Objects.LocalPlayer?.Position is { } here
        ? StandingSpot.LengthTo(fly => CalculatePathRpc(here, spot, fly, token), here, spot, CanFlyRpc.TryInvoke(out var canFly) && canFly)
        : Task.FromResult<float?>(null);

    private static Task StartRoute(Func<Task> start)
    {
        if (!IsInstalled)
        {
            return Task.FromException(new InvalidOperationException("MappingTheRealm is missing or too old."));
        }

        // Without this, a second walk goes on in between the two halves of the first one.
        if (!npcWalk.IsCompleted)
        {
            return Task.FromException(new InvalidOperationException("Saucy is still walking to an NPC."));
        }

        try
        {
            var route = start();
            route.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            return route;
        }
        catch (Exception ex)
        {
            return Task.FromException(ex);
        }
    }

    public static void Stop()
    {
        npcWalkCancel.Cancel();
        if (!SubscriptionManager.IsInitialized(IPCNames.MappingTheRealm))
        {
            return;
        }

        try
        {
            StopRpc();
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "Could not stop MappingTheRealm");
        }
    }

    internal sealed record MovementOptions
    {
        public bool? QueueIfBusy { get; init; } = true;
        public bool? ReplaceOwnRoute { get; init; }
        public bool? StayInZone { get; init; }
        public bool? LandAndDismount { get; init; }
        // MappingTheRealm's own defaults, or a player who changed one there gets no route.
        public bool? PreferCheapest { get; init; } = false;
        public bool? PreferFastest { get; init; } = false;
        public int? MinimumPaidTravelSavingsSeconds { get; init; } = 0;
        public bool? UseMount { get; init; } = true;
        public bool? UseMountRoulette { get; init; } = true;
        public uint? MountId { get; init; } = 1;
        public bool? UseFlight { get; init; } = true;
        public bool? UseJumps { get; init; } = true;
        public bool? UseSprint { get; init; } = true;
        public uint? MinMountDistance { get; init; } = 0;
        public uint? MinRunDistance { get; init; } = 30;
        public bool? UseAetherytes { get; init; } = true;
        public bool? UseAethernet { get; init; } = true;
        public bool? UseWarps { get; init; } = true;
        public bool? UseChocoboPorter { get; init; } = true;
        public bool? UseConnectionCheck { get; init; } = true;
        public int? MinimumGilReserve { get; init; } = 0;
        public uint[]? ExcludedAetheryteIds { get; init; } = [];
    }
}
