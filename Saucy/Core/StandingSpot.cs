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
namespace Saucy;

// Idea from WahTools (NpcSpot).
internal static class StandingSpot
{
    public const float LookRange = 15f;
    public const float Reach = 0.5f;
    public const float Farthest = 4.5f;
    public const float Nearest = 2f;
    public const float Room = 1.5f;
    private const float MaxStep = 1.5f;
    private const float EyeHeight = 1.5f;
    private const int Looks = 40;
    private const int Checks = 5;
    private const int AgainMs = 250;

    public static async Task Walk(Func<Task> approach, Func<IEnumerable<Vector3>> look, Func<Vector3, Task<bool>> canReach,
        Func<Vector3, Task> stand, string noSpot, CancellationToken token, int lookMs = 5_000)
    {
        await approach();
        long until = Environment.TickCount64 + lookMs;
        // MappingTheRealm can end a flight before it knows the floor there.
        do
        {
            foreach (Vector3 spot in look().Take(Checks))
            {
                if (await canReach(spot))
                {
                    token.ThrowIfCancellationRequested();
                    await stand(spot);
                    return;
                }
            }

            await Task.Delay(AgainMs, token);
        }
        while (Environment.TickCount64 < until);

        throw new InvalidOperationException(noSpot);
    }

    public static Vector3[] Around(Vector3 npc, Vector3 player, IReadOnlyCollection<Vector3> others, Func<Vector3, Vector3?> floor,
        Func<Vector3, bool> sees, float farthest = Farthest, Random? random = null)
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

        return [.. spots.OrderByDescending(spot => others.Select(other => Vector3.Distance(other, spot)).Append(Room).Min())];
    }

    public static Vector3[] Others(IEnumerable<IGameObject> objects, Vector3 player) =>
        [.. objects.Where(thing => thing is IPlayerCharacter || thing.ObjectKind == ObjectKind.EventNpc).Select(thing => thing.Position).Where(at => at != player)];

    public static bool Sees(Vector3 from, Vector3 to)
    {
        Vector3 line = to - from;
        return !BGCollisionModule.RaycastMaterialFilter(from + (Vector3.UnitY * EyeHeight), Vector3.Normalize(line), out _, line.Length());
    }
}
