using ECommons.GameHelpers;
using Saucy.IPC;
using System;
using System.Numerics;
namespace Saucy.OtherGames;

internal static class WindBlowsGateMovement
{
    private const float StageHeightTolerance = 0.5f;

    private static bool _ownsPath;

    public static bool TryMoveTo(Vector3 destination, float closeRange = 0.25f)
    {
        if (!Vnavmesh.IsInstalled)
        {
            return false;
        }

        if (Vnavmesh.IsWithinHorizontalRange(destination, closeRange))
        {
            ReleaseIfOwned();
            return true;
        }

        // Pathfinding to the spot routes over the stage edge, so walk straight and only while on the stage.
        if (MathF.Abs(Player.Position.Y - destination.Y) > StageHeightTolerance)
        {
            ReleaseIfOwned();
            return false;
        }

        if (Vnavmesh.IsMoving())
        {
            return _ownsPath;
        }

        if (!Vnavmesh.TryMoveStraightTo(destination))
        {
            return false;
        }

        _ownsPath = true;
        return true;
    }

    public static void ReleaseIfOwned()
    {
        if (!_ownsPath || !Vnavmesh.IsInstalled)
        {
            _ownsPath = false;
            return;
        }

        _ownsPath = false;
        Vnavmesh.StopPath();
    }
}
