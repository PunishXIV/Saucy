using Dalamud.Game.ClientState.Objects.SubKinds;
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
    public const float WaitRange = StandingSpot.Farthest + StandingSpot.Reach;

    private const float MinGap = StandingSpot.Room - StandingSpot.Reach;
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

        var others = OtherPlayers(anchor);
        var gap = Gap(Player.Position, others);
        // Reacting to the first check made the player step aside for everyone who walked past.
        crowdedChecks = gap < MinGap ? crowdedChecks + 1 : 0;
        if (crowdedChecks < CrowdedChecksBeforeStep)
        {
            return;
        }

        crowdedChecks = 0;
        lastStepUtc = DateTime.UtcNow;
        if (MappingTheRealm.SpotsAround(anchor) is not [var spot, ..] || Gap(spot, others) <= gap)
        {
            Svc.Log.Info($"[GateRunner] Someone is standing here, but no free spot near {anchor}.");
            return;
        }

        MappingTheRealm.MoveTo(spot);
        Svc.Log.Info($"[GateRunner] Someone is standing here, stepping aside to {spot} ({Gap(spot, others):F1} yalms from players).");
    }

    private static List<Vector3> OtherPlayers(Vector3 center) =>
        [.. Svc.Objects.OfType<IPlayerCharacter>().Where(static other => other.Address != Svc.Objects.LocalPlayer?.Address)
            .Select(static other => other.Position).Where(position => MathF.Abs(position.Y - center.Y) < 2f)];

    private static float Gap(Vector3 position, List<Vector3> others) =>
        others.Count == 0 ? float.MaxValue : others.Min(other => Distance(position, other));

    private static float Distance(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));
}
