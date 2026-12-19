using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using Saucy.Framework;
using Saucy.IPC;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static ECommons.GenericHelpers;
namespace Saucy;

internal static class PersonalSpace
{
    public const float WaitRange = 3f;

    private const float MinGap = 1f;
    private const float MinNpcGap = 2f;
    private const int Directions = 12;
    private static readonly float[] Radii = [2.5f, 2f, 1.5f];
    private static readonly TimeSpan StepInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(4);

    private const int CrowdedChecksBeforeStep = 3;

    private static DateTime lastMovedUtc;
    private static DateTime lastStepUtc;
    private static int crowdedChecks;

    public static void TrackMovement()
    {
        if (Player.Available && Player.IsMoving)
        {
            lastMovedUtc = DateTime.UtcNow;
            crowdedChecks = 0;
        }
    }

    public static void KeepNear(Vector3 anchor)
    {
        if (!EzThrottler.Throttle("Saucy.PersonalSpace", 1000) ||
            DateTime.UtcNow - lastMovedUtc > SettleTime ||
            DateTime.UtcNow - lastStepUtc < StepInterval ||
            !Player.Interactable || IsOccupied() ||
            !ObjectHelper.IsWithinHorizontalRange(anchor, WaitRange) ||
            !MappingTheRealm.IsInstalled || MappingTheRealm.IsPathing())
        {
            return;
        }

        var position = Player.Position;
        var others = Positions(Svc.Objects.OfType<IPlayerCharacter>().Where(other => other.Address != Svc.Objects.LocalPlayer?.Address));
        var gap = Gap(position, others);
        // Reacting to the first check made the player step aside for everyone who walked past.
        crowdedChecks = gap < MinGap ? crowdedChecks + 1 : 0;
        if (crowdedChecks < CrowdedChecksBeforeStep)
        {
            return;
        }

        crowdedChecks = 0;
        lastStepUtc = DateTime.UtcNow;
        var npcs = Positions(Svc.Objects.Where(static obj => obj.ObjectKind == ObjectKind.EventNpc && obj.IsTargetable));
        var spots = FindSpots(anchor, position.Y).Where(spot => Gap(spot, npcs) >= MinNpcGap).ToArray();
        // Two players on one spot would pick the same nearest spot again without the random choice.
        var free = spots.Where(spot => Gap(spot, others) >= MinGap).OrderBy(spot => Distance(spot, position)).Take(3).ToArray();
        if (free.Length == 0)
        {
            Svc.Log.Info($"[GateRunner] Someone is standing here, but no free spot near {anchor}.");
            return;
        }

        var destination = free[Random.Shared.Next(free.Length)];
        MappingTheRealm.MoveTo(destination);
        Svc.Log.Info($"[GateRunner] Someone is standing here, stepping aside to {destination} ({Gap(destination, others):F1} yalms from players, {Gap(destination, npcs):F1} from NPCs).");
    }

    private static IEnumerable<Vector3> FindSpots(Vector3 anchor, float playerY)
    {
        foreach (var radius in Radii)
        {
            for (var step = 0; step < Directions; step++)
            {
                var angle = MathF.Tau * step / Directions;
                // MTR prefers floor below the asked point, and its floor can lie just above the player's feet.
                var wanted = new Vector3(anchor.X + MathF.Sin(angle) * radius, playerY + 1f, anchor.Z + MathF.Cos(angle) * radius);
                if (MappingTheRealm.GetReachableFloor(wanted, 0.5f) is { } spot &&
                    MathF.Abs(spot.Y - playerY) <= 1f &&
                    Distance(spot, wanted) <= 0.5f)
                {
                    yield return spot;
                }
            }
        }
    }

    private static List<Vector3> Positions(IEnumerable<IGameObject> objects) =>
        [.. objects.Select(static obj => obj.Position).Where(static position => MathF.Abs(position.Y - Player.Position.Y) < 2f)];

    private static float Gap(Vector3 position, List<Vector3> others) =>
        others.Count == 0 ? float.MaxValue : others.Min(other => Distance(position, other));

    private static float Distance(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));
}
