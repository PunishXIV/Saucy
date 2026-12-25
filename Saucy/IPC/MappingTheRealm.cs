using ECommons.EzIpcManager;
using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
namespace Saucy.IPC;

internal static class MappingTheRealm
{
    // ApiVersion is still 1 in 2.0, so it can't tell the older ones apart.
    private static readonly Version MinVersion = new(2, 0, 0, 0);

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

    [EzIPC("MoveTo")]
    private static Func<Vector3, bool, Task> MoveToRpc = null!;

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

    public static bool IsPathing() =>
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

    public static Vector3? GetReachableFloor(Vector3 position, float radius) =>
        IsInstalled && GetFloorRpc.TryInvoke(position, false, radius, out var floor) ? floor : null;

    public static Task MoveTo(Vector3 destination) =>
        StartRoute(() => MoveToRpc(destination, false));

    public static Task MoveStraightTo(Vector3 destination) =>
        StartRoute(() => MoveAlongPathRpc([destination], false));

    // Range 0 is the game's own talk range; a fixed one fails for anyone behind a counter.
    public static Task PathToInteractable(uint territoryId, Vector3 position, uint baseId) =>
        StartRoute(() => PathToInteractableRpc(territoryId, position, baseId, 0f, null));

    public static Task PathToArea(uint territoryId, Vector3 center, float radius) =>
        StartRoute(() => PathToAreaRpc(territoryId, center, radius, true, null));

    public static Task PathToNearestEobj(uint[] objectIds) =>
        StartRoute(() => PathToNearestEobjRpc(objectIds, null));

    private static Task StartRoute(Func<Task> start)
    {
        if (!IsInstalled)
        {
            return Task.FromException(new InvalidOperationException("MappingTheRealm is missing or too old."));
        }

        // MTR runs one route at a time and writes a failure report for every refused one.
        if (IsPathing())
        {
            return Task.FromException(new InvalidOperationException("MappingTheRealm is already on a route."));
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
}
