using ECommons.Configuration;
using ECommons.GameHelpers;
using Lumina.Excel.Sheets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace Saucy.ChocoboRacing;

// Lane routes and track data from Chocoholic by kawaii.
internal static class ChocoboRaceTrack
{
    public const uint RacingChocoboDataId = 3705;

    public static readonly uint[] GroundTreasures = [2005038, 2005041];
    public static readonly uint[] FlyingTreasures = [2005025, 2005024];
    public static readonly uint[] BadTreasures = [2005039, 2005040];

    private static readonly Dictionary<uint, (Vector2 Point, float Radius)> NoSteerAreas = new()
    {
        [389] = (new(481.857f, 106.336f), 30f),
        [390] = (new(-96.814f, 695.907f), 50f),
        [391] = (new(242.191f, 31.218f), 30f),
    };

    private static Dictionary<uint, List<List<Vector3>>>? lanes;

    public static bool IsRaceTerritory(uint territory) => NoSteerAreas.ContainsKey(territory);

    public static bool IsInNoSteerArea(uint territory, Vector3 position) =>
        NoSteerAreas.TryGetValue(territory, out var area) &&
        Vector2.Distance(new(position.X, position.Z), area.Point) < area.Radius;

    public static bool TryGetLanes(uint territory, out List<List<Vector3>> trackLanes)
    {
        lanes ??= LoadLanes();
        return lanes.TryGetValue(territory, out trackLanes!) && trackLanes.Count > 0;
    }

    private static Dictionary<uint, List<List<Vector3>>> LoadLanes()
    {
        var result = new Dictionary<uint, List<List<Vector3>>>();
        var folder = Path.Combine(Svc.PluginInterface.AssemblyLocation.Directory!.FullName, "Games", "ChocoboRacing", "Routes");
        foreach (var territory in NoSteerAreas.Keys)
        {
            var trackLanes = new List<List<Vector3>>();
            for (var lane = 0; ; lane++)
            {
                var path = Path.Combine(folder, $"{territory}_{lane}.json");
                if (!File.Exists(path))
                {
                    break;
                }

                var points = EzConfig.LoadConfiguration<List<Vector3>>(path, appendConfigDirectory: false);
                if (points is not { Count: > 1 })
                {
                    break;
                }

                trackLanes.Add(points);
            }

            Svc.Log.Debug($"[ChocoboRacing] {trackLanes.Count} lanes loaded for territory {territory}");
            result[territory] = trackLanes;
        }

        return result;
    }

    public static int GetClosestLaneIndex(List<List<Vector3>> trackLanes, Vector3 position, out bool isPrecise)
    {
        var result = -1;
        var best = float.MaxValue;
        var closeLanes = 0;
        for (var i = 0; i < trackLanes.Count; i++)
        {
            var distance = DistanceToLane(trackLanes[i], position);
            if (distance < 0.5f)
            {
                closeLanes++;
            }

            if (distance < best)
            {
                best = distance;
                result = i;
            }
        }

        isPrecise = closeLanes <= 1;
        return result;
    }

    public static bool FindClosestAhead(List<List<Vector3>> trackLanes, Vector3 from, IReadOnlyList<Vector3> targets,
        out int laneIndex, out int targetIndex, out bool isInAir, out float distance)
    {
        laneIndex = -1;
        targetIndex = -1;
        isInAir = false;
        distance = float.MaxValue;
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            var lane = GetClosestLaneIndex(trackLanes, target, out _);
            if (lane < 0)
            {
                continue;
            }

            var points = trackLanes[lane];
            if (DistanceAlongLane(points, target) <= DistanceAlongLane(points, from))
            {
                continue;
            }

            var d = Vector3.Distance(from, target);
            if (d >= distance)
            {
                continue;
            }

            distance = d;
            laneIndex = lane;
            targetIndex = i;
            isInAir = IsAboveLane(points, target);
        }

        return targetIndex >= 0;
    }

    public static bool IsRacerAhead(List<Vector3> lane, Vector3 from, float range)
    {
        var self = Player.Object?.EntityId;
        var mine = -1f;
        foreach (var obj in Svc.Objects)
        {
            if (obj.BaseId != RacingChocoboDataId || obj.OwnerId == self)
            {
                continue;
            }

            if (mine < 0f)
            {
                mine = DistanceAlongLane(lane, from);
            }

            var gap = DistanceAlongLane(lane, obj.Position) - mine;
            if (gap > 0f && gap <= range && DistanceToLane(lane, obj.Position) <= 1.6f)
            {
                return true;
            }
        }

        return false;
    }

    private static HashSet<uint>? activeAbilities;

    public static bool IsActiveAbility(uint abilityId) =>
        (activeAbilities ??= [.. Svc.Data.GetExcelSheet<ChocoboRaceAbility>()
            .Where(row => row.ChocoboRaceAbilityType.ValueNullable?.IsActive == true)
            .Select(row => row.RowId)]).Contains(abilityId);

    private static float DistanceToLane(List<Vector3> lane, Vector3 position)
    {
        var best = float.MaxValue;
        for (var i = 0; i < lane.Count - 1; i++)
        {
            best = Math.Min(best, Vector3.Distance(position, ProjectOntoSegment(position, lane[i], lane[i + 1])));
        }

        return best;
    }

    private static float DistanceAlongLane(List<Vector3> lane, Vector3 position)
    {
        var best = float.MaxValue;
        var result = 0f;
        var travelled = 0f;
        for (var i = 0; i < lane.Count - 1; i++)
        {
            var a = lane[i];
            var b = lane[i + 1];
            var projected = ProjectOntoSegment(position, a, b);
            var segment = Vector3.Distance(a, b);
            var d = Vector3.DistanceSquared(position, projected);
            if (d < best)
            {
                best = d;
                result = travelled + Vector3.Distance(a, projected);
            }

            travelled += segment;
        }

        return result;
    }

    private static bool IsAboveLane(List<Vector3> lane, Vector3 position)
    {
        var best = float.MaxValue;
        var projected = Vector3.Zero;
        for (var i = 0; i < lane.Count - 1; i++)
        {
            var p = ProjectOntoSegment(position, lane[i], lane[i + 1]);
            var d = Vector3.DistanceSquared(position, p);
            if (d < best)
            {
                best = d;
                projected = p;
            }
        }

        var height = 0f;
        best = float.MaxValue;
        foreach (var point in lane)
        {
            var d = Vector2.DistanceSquared(new(projected.X, projected.Z), new(point.X, point.Z));
            if (d < best)
            {
                best = d;
                height = point.Y;
            }
        }

        return position.Y > height + 2f;
    }

    private static Vector3 ProjectOntoSegment(Vector3 point, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        var lengthSquared = ab.LengthSquared();
        if (lengthSquared == 0f)
        {
            return a;
        }

        var t = Math.Clamp(Vector3.Dot(point - a, ab) / lengthSquared, 0f, 1f);
        return a + ab * t;
    }
}
