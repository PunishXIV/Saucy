using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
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

    public static readonly uint[] GroundTreasures = [2005038, 2005041]; // blue panel, green panel
    public static readonly uint[] FlyingTreasures = [2005025, 2005024]; // silver treasure box, gold treasure box
    public static readonly uint[] BadTreasures = [2005039, 2005040]; // purple panel, red panel

    // Track NPCs such as the Costa del Sol shore jellyfish (BNpcName 6287).
    public static bool IsHazard(IGameObject obj) =>
        obj.ObjectKind == ObjectKind.BattleNpc && obj.BaseId != RacingChocoboDataId;

    private const float OutsideSectionPreference = 3f;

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

                // An old 391_7.json duplicating 391_1.json can still be in the output folder.
                if (trackLanes.Any(existing => existing.SequenceEqual(points)))
                {
                    Svc.Log.Warning($"[ChocoboRacing] Skipped {Path.GetFileName(path)}: it repeats an earlier lane");
                    continue;
                }

                trackLanes.Add(points);
            }

            Svc.Log.Debug($"[ChocoboRacing] {trackLanes.Count} lanes loaded for territory {territory}");
            result[territory] = trackLanes;
        }

        return result;
    }

    // Position across the track in lanes, measured between the two outer lanes.
    public static bool TryGetLateral(List<List<Vector3>> trackLanes, Vector3 position, out float lateral)
    {
        lateral = 0f;
        if (trackLanes.Count < 2)
        {
            return false;
        }

        var first = Project(trackLanes[0], position, float.MinValue).Point;
        var last = Project(trackLanes[^1], position, float.MinValue).Point;
        var across = new Vector2(last.X - first.X, last.Z - first.Z);
        var width = across.LengthSquared();
        if (width < 1f)
        {
            return false;
        }

        lateral = Vector2.Dot(new Vector2(position.X - first.X, position.Z - first.Z), across) / width * (trackLanes.Count - 1);
        return true;
    }

    // Average lane spacing in yalms at this point of the track, on the same scale as TryGetLateral.
    public static float GetLaneWidth(List<List<Vector3>> trackLanes, Vector3 position)
    {
        if (trackLanes.Count < 2)
        {
            return 0f;
        }

        var first = Project(trackLanes[0], position, float.MinValue).Point;
        var last = Project(trackLanes[^1], position, float.MinValue).Point;
        return new Vector2(last.X - first.X, last.Z - first.Z).Length() / (trackLanes.Count - 1);
    }

    public static float GetLaneLateral(List<List<Vector3>> trackLanes, int lane, Vector3 position) =>
        TryGetLateral(trackLanes, Project(trackLanes[lane], position, float.MinValue).Point, out var lateral) ? lateral : lane;

    // How far each lane runs from beside `position` to `ahead` yalms further on (measured along the middle lane). The
    // shortest is the inside of the corners in that stretch.
    public static float[] GetLaneLengthsAhead(List<List<Vector3>> trackLanes, Vector3 position, float ahead)
    {
        var middle = trackLanes[trackLanes.Count / 2];
        var end = GetPointAlong(middle, DistanceAlongLane(middle, position) + ahead);
        var lengths = new float[trackLanes.Count];
        for (var i = 0; i < trackLanes.Count; i++)
        {
            var from = DistanceAlongLane(trackLanes[i], position);
            lengths[i] = DistanceAlongLaneFrom(trackLanes[i], end, from) - from;
        }

        return lengths;
    }

    public static Vector3 GetPointAhead(List<List<Vector3>> trackLanes, Vector3 position, float lateral, float ahead)
    {
        var first = GetPointAlong(trackLanes[0], Project(trackLanes[0], position, float.MinValue).Along + ahead);
        var last = GetPointAlong(trackLanes[^1], Project(trackLanes[^1], position, float.MinValue).Along + ahead);
        return trackLanes.Count < 2 ? first : Vector3.Lerp(first, last, lateral / (trackLanes.Count - 1));
    }

    public static Vector3 GetPointAlong(List<Vector3> lane, float along)
    {
        var cumulative = GetCumulative(lane);
        if (along <= 0f)
        {
            return lane[0];
        }

        var index = Array.BinarySearch(cumulative, along);
        if (index >= 0)
        {
            return lane[index];
        }

        index = ~index;
        if (index >= lane.Count)
        {
            return lane[^1];
        }

        var segment = cumulative[index] - cumulative[index - 1];
        return segment > 0f ? Vector3.Lerp(lane[index - 1], lane[index], (along - cumulative[index - 1]) / segment) : lane[index];
    }

    public static float GetDistanceAlong(List<Vector3> lane, Vector3 position) => DistanceAlongLane(lane, position);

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

    public static List<(int Index, int Lane, float Gap, float Distance, bool InAir)> GetTargetsAhead(
        List<List<Vector3>> trackLanes, Vector3 from, IReadOnlyList<Vector3> targets)
    {
        var result = new List<(int Index, int Lane, float Gap, float Distance, bool InAir)>();
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            var lane = GetClosestLaneIndex(trackLanes, target, out _);
            if (lane < 0)
            {
                continue;
            }

            var points = trackLanes[lane];
            var gap = DistanceAlongLane(points, target) - DistanceAlongLane(points, from);
            if (gap > 0f)
            {
                result.Add((i, lane, gap, Vector3.Distance(from, target), IsAboveLane(points, target)));
            }
        }

        result.Sort((a, b) => a.Gap.CompareTo(b.Gap));
        return result;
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

    private static float DistanceToLane(List<Vector3> lane, Vector3 position) => Project(lane, position, float.MinValue).Distance;

    private static float DistanceAlongLane(List<Vector3> lane, Vector3 position) => Project(lane, position, float.MinValue).Along;

    public static float DistanceAlongLaneFrom(List<Vector3> lane, Vector3 position, float minAlong) =>
        Project(lane, position, minAlong, useSection: false).Along;

    private static bool IsAboveLane(List<Vector3> lane, Vector3 position) => position.Y > Project(lane, position, float.MinValue).Point.Y + 2f;

    // Prefers the current course section, so nearby parts of the course (the Costa del Sol bridge) are not picked.
    private static (Vector3 Point, float Distance, float Along) Project(List<Vector3> lane, Vector3 position, float minAlong, bool useSection = true)
    {
        var cumulative = GetCumulative(lane);
        var sectionMin = float.MinValue;
        var sectionMax = float.MaxValue;
        var hasSection = useSection && ChocoboRaceCourse.TryGetWindow(lane, out sectionMin, out sectionMax);
        (Vector3 Point, float Distance, float Along) best = (lane[0], float.MaxValue, 0f);
        var bestInSection = best;
        for (var i = 0; i < lane.Count - 1; i++)
        {
            if (cumulative[i + 1] < minAlong)
            {
                continue;
            }

            var point = ProjectOntoSegment(position, lane[i], lane[i + 1]);
            var distance = Vector3.Distance(position, point);
            if (distance >= best.Distance && (!hasSection || distance >= bestInSection.Distance))
            {
                continue;
            }

            var candidate = (point, distance, cumulative[i] + Vector3.Distance(lane[i], point));
            if (distance < best.Distance)
            {
                best = candidate;
            }

            if (hasSection && distance < bestInSection.Distance && cumulative[i + 1] >= sectionMin && cumulative[i] <= sectionMax)
            {
                bestInSection = candidate;
            }
        }

        return hasSection && bestInSection.Distance < float.MaxValue && best.Distance + OutsideSectionPreference >= bestInSection.Distance
            ? bestInSection
            : best;
    }

    private static readonly Dictionary<List<Vector3>, float[]> Cumulative = [];

    public static float GetLaneLength(List<Vector3> lane) => GetCumulative(lane)[^1];

    private static float[] GetCumulative(List<Vector3> lane)
    {
        if (!Cumulative.TryGetValue(lane, out var cumulative))
        {
            cumulative = new float[lane.Count];
            for (var i = 1; i < lane.Count; i++)
            {
                cumulative[i] = cumulative[i - 1] + Vector3.Distance(lane[i - 1], lane[i]);
            }

            Cumulative[lane] = cumulative;
        }

        return cumulative;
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
