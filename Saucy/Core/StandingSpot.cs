using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using GameFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;
namespace Saucy;

// Idea from WahTools (NpcSpot).
internal static class StandingSpot
{
    public const float LookRange = 15f;
    // MappingTheRealm's floor can be up to 0.9 above the ground the player ends up on.
    public const float Reach = 1f;
    public const float FloorSearch = 0.5f;
    public const float Farthest = 4.5f;
    public const float Nearest = 1.5f;
    public const float Room = 1.5f;
    private const float CutOff = 1f;
    private const float MaxStep = 2f;
    private const float MaxGap = 0.3f;
    private const float EyeHeight = 1.5f;
    // MappingTheRealm lands this far from the spot, on the player's side.
    private const float LandsShort = 0.45f;
    // Characters stop up to this far from where MappingTheRealm lands them.
    private const float Margin = 0.25f;
    // The game's own landing test, with other numbers it refuses spots that pass here.
    private const float BallHeight = 1.009f;
    private const float BallRadius = 0.499f;
    private const float BallDrop = 0.6f;
    private const float SideRoom = 1.2476f;
    private const float Steepest = 0.572f;
    private const int NoLandingGround = 0x200000;
    private const int NoLandingWall = 0x100000;
    private static readonly Vector3[] Sides = [new(0, 0, -1), new(-0.866f, 0, 0.5f), new(0.866f, 0, 0.5f)];
    private const int Looks = 40;
    private const int AgainMs = 250;

    public static async Task Walk(Func<Task> approach, Func<bool> isBuilding, Func<IEnumerable<Vector3>> look, Func<Vector3, Task<bool>> canReach,
        Func<Vector3, Task> stand, string noSpot, CancellationToken token, int lookMs = 10_000)
    {
        await approach();
        long until = Environment.TickCount64 + lookMs;
        List<Vector3> cutOff = [];
        do
        {
            // MappingTheRealm can end a flight before it knows the floor there.
            if (isBuilding())
            {
                until = Environment.TickCount64 + lookMs;
            }

            foreach (Vector3 spot in look().Where(spot => cutOff.All(other => Vector3.Distance(other, spot) > CutOff)))
            {
                bool reachable = await canReach(spot);
                token.ThrowIfCancellationRequested();
                if (reachable)
                {
                    await stand(spot);
                    return;
                }

                cutOff.Add(spot);
                if (Environment.TickCount64 >= until)
                {
                    break;
                }
            }

            await Task.Delay(AgainMs, token);
        }
        while (Environment.TickCount64 < until);

        throw new InvalidOperationException(noSpot);
    }

    // MappingTheRealm's CanReach says yes to every spot in the zone, also to floor that is cut off.
    public static async Task<bool> HasPath(Func<bool, Task<Vector3[]>> path, Vector3 spot, bool canFly) =>
        EndsAt(await path(false), spot) || (canFly && EndsAt(await path(true), spot));

    private static bool EndsAt(Vector3[] path, Vector3 spot) => path.Length > 0 && Vector3.Distance(path[^1], spot) <= Reach;

    public static Vector3[] Around(Vector3 npc, Vector3 player, IReadOnlyCollection<Vector3> others, Func<Vector3, Vector3?> floor,
        Func<Vector3, bool> sees, Func<Vector3, bool> canLand, float farthest = Farthest, Random? random = null)
    {
        random ??= Random.Shared;
        float side = MathF.Atan2(player.X - npc.X, player.Z - npc.Z);
        List<Vector3> spots = [];
        for (int look = 0; look < Looks; look++)
        {
            float spread = MathF.PI * MathF.Min(1f, 0.4f + ((float)look / Looks));
            (float sin, float cos) = MathF.SinCos(side + (spread * ((random.NextSingle() * 2f) - 1f)));
            float away = Nearest + (random.NextSingle() * (farthest - Nearest));
            if (floor(npc + new Vector3(sin * away, MaxStep, cos * away)) is { } spot && MathF.Abs(spot.Y - npc.Y) <= MaxStep
                && Vector3.Distance(spot, npc) >= Nearest && Vector3.Distance(spot, npc) <= farthest && sees(spot))
            {
                spots.Add(spot);
            }
        }

        return [.. spots.OrderByDescending(canLand).ThenByDescending(spot => others.Select(other => Vector3.Distance(other, spot)).Append(Room).Min())];
    }

    public static Vector3[] Others(IEnumerable<IGameObject> objects, Vector3 player) =>
        [.. objects.Where(thing => thing is IPlayerCharacter || thing.ObjectKind == ObjectKind.EventNpc).Select(thing => thing.Position).Where(at => at != player)];

    // MappingTheRealm drops a landing that ends more than 0.5 below the floor it knows.
    public static bool IsLevel(Vector3 spot) =>
        BGCollisionModule.RaycastMaterialFilter(spot + (Vector3.UnitY * EyeHeight), -Vector3.UnitY, out RaycastHit hit, EyeHeight + MaxStep) &&
        MathF.Abs(hit.Point.Y - spot.Y) <= MaxGap;

    public static bool CanLand(Vector3 spot, Vector3 player)
    {
        Vector3 feet = LandsAt(spot, player);
        if (!IsLevel(spot) || !BGCollisionModule.RaycastMaterialFilter(feet + Vector3.UnitY, -Vector3.UnitY, out RaycastHit hit, 2))
        {
            return false;
        }

        feet.Y = hit.Point.Y;
        return AllowsLanding(feet) &&
            AllowsLanding(feet + (Vector3.UnitX * Margin)) && AllowsLanding(feet - (Vector3.UnitX * Margin)) &&
            AllowsLanding(feet + (Vector3.UnitZ * Margin)) && AllowsLanding(feet - (Vector3.UnitZ * Margin));
    }

    internal static Vector3 LandsAt(Vector3 spot, Vector3 player)
    {
        Vector3 back = (player - spot) with { Y = 0 };
        return back.Length() <= LandsShort ? spot + back : spot + (Vector3.Normalize(back) * LandsShort);
    }

    private static unsafe bool AllowsLanding(Vector3 feet)
    {
        BGCollisionModule* collision = GameFramework.Instance()->BGCollisionModule;
        int* solid = stackalloc int[] { 0x4000, 0, 0x4000, 0 };
        int* walls = stackalloc int[] { NoLandingWall, 0, NoLandingWall, 0 };
        Vector3 centre = feet + (Vector3.UnitY * BallHeight);
        Vector3 down = -Vector3.UnitY;
        RaycastHit hit = default;
        if (!collision->RaycastMaterialFilter(&hit, &centre, &down, BallHeight + Margin, 1, solid) || (hit.Material & NoLandingGround) != 0)
        {
            return false;
        }

        Vector3 normal = Vector3.Cross(hit.V2 - hit.V1, hit.V3 - hit.V1);
        if (MathF.Abs(normal.Y) < Steepest * normal.Length())
        {
            return false;
        }

        // The game reads the ball's radius from a fourth float behind the origin.
        Vector4 ball = new(centre + (Vector3.UnitY * BallDrop), BallRadius);
        if (collision->SweepSphereMaterialFilter(&hit, (Vector3*)&ball, &down, BallDrop, 1, solid))
        {
            return false;
        }

        foreach (Vector3 side in Sides)
        {
            ball = new(centre + (side * SideRoom), BallRadius);
            Vector3 inwards = -side;
            if (collision->SweepSphereMaterialFilter(&hit, (Vector3*)&ball, &inwards, SideRoom, 1, walls))
            {
                return false;
            }
        }

        return true;
    }

    public static bool Sees(Vector3 from, Vector3 to)
    {
        Vector3 line = to - from;
        return !BGCollisionModule.RaycastMaterialFilter(from + (Vector3.UnitY * EyeHeight), Vector3.Normalize(line), out _, line.Length());
    }
}
