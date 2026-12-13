using ECommons.EzIpcManager;
using System;
using System.Numerics;
using System.Threading.Tasks;
namespace Saucy.IPC;

internal static class MappingTheRealm
{
    private const int MinApiVersion = 6;

    [EzIPC("ApiVersion")]
    private static Func<int> ApiVersionRpc = null!;

    [EzIPC("IsPathing")]
    private static Func<bool> IsPathingRpc = null!;

    [EzIPC("PathToInteractable")]
    private static Func<uint, Vector3, uint, float, object?, Task> PathToInteractableRpc = null!;

    [EzIPC("PathToNearestEobj")]
    private static Func<uint[], object?, Task> PathToNearestEobjRpc = null!;

    [EzIPC("Stop")]
    private static Action StopRpc = null!;

    public static bool IsInstalled =>
        SubscriptionManager.IsInitialized(IPCNames.MappingTheRealm) &&
        ApiVersionRpc.TryInvoke(out var version) &&
        version >= MinApiVersion;

    public static bool IsPathing() =>
        SubscriptionManager.IsInitialized(IPCNames.MappingTheRealm) &&
        IsPathingRpc.TryInvoke(out var pathing) &&
        pathing;

    public static Task PathToInteractable(uint territoryId, Vector3 position, uint baseId, float range = 0f)
    {
        try
        {
            var route = PathToInteractableRpc(territoryId, position, baseId, range, null);
            route.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            return route;
        }
        catch (Exception ex)
        {
            return Task.FromException(ex);
        }
    }

    public static Task PathToNearestEobj(uint[] objectIds)
    {
        try
        {
            var route = PathToNearestEobjRpc(objectIds, null);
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
