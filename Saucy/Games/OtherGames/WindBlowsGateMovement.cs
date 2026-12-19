using ECommons.GameHelpers;
using ECommons.Throttlers;
using Saucy.Framework;
using Saucy.IPC;
using System;
using System.Numerics;
using System.Threading.Tasks;
namespace Saucy.OtherGames;

internal static class WindBlowsGateMovement
{
    private const float StageHeightTolerance = 0.5f;
    private const float CloseRange = 0.25f;

    private static Task? route;

    public static void MoveTo(Vector3 destination)
    {
        // Pathfinding to the spot routes over the stage edge, so walk straight and only while on the stage.
        if (ObjectHelper.IsWithinHorizontalRange(destination, CloseRange) ||
            MathF.Abs(Player.Position.Y - destination.Y) > StageHeightTolerance)
        {
            Stop();
            return;
        }

        if (route is not { IsCompleted: false } && MappingTheRealm.IsInstalled &&
            EzThrottler.Throttle("Saucy.WindBlows.Walk", route is { IsFaulted: true } ? 3000 : 500))
        {
            route = MappingTheRealm.MoveStraightTo(destination);
        }
    }

    public static void Stop()
    {
        if (route is { IsCompleted: false })
        {
            MappingTheRealm.Stop();
        }

        route = null;
    }
}
