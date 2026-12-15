using System;
using System.Collections.Generic;
using System.Linq;

namespace Saucy.Verminion;

internal static class VerminionPlan
{
    public const int StrongStoneRate = 30; // HP per second of one minion, whatever its attack
    public const int StoneRate = 10;
    private const double DefendMarginSeconds = 10;
    private const float SlowestSpeed = 1; // Yalms per second

    public static VerminionStructure? ChooseStone(IEnumerable<VerminionStructure> stones, IReadOnlyDictionary<int, int> minionsPerStone, IReadOnlyDictionary<int, int> enemiesPerStone, Func<VerminionStructure, float> getDistance) =>
        stones.Where(stone => stone.IsAlive)
            .OrderByDescending(stone => IsStillStandingOnArrival(stone, minionsPerStone.GetValueOrDefault(stone.Index), getDistance(stone)))
            .ThenBy(stone => enemiesPerStone.GetValueOrDefault(stone.Index) > minionsPerStone.GetValueOrDefault(stone.Index) + 1)
            .ThenByDescending(stone => stone.Hp / (double)(minionsPerStone.GetValueOrDefault(stone.Index) + 1))
            .ThenByDescending(stone => MathF.Abs(stone.Position.X))
            .FirstOrDefault();

    public static bool IsLosingTheRace(IReadOnlyCollection<VerminionStructure> myStones, IReadOnlyCollection<VerminionStructure> enemyStones, int myRate, int enemyRate)
    {
        if (myStones.Count(stone => stone.IsAlive) != 1 || enemyRate == 0)
        {
            return false;
        }

        return GetSeconds(myStones, enemyRate) < GetSeconds(enemyStones, myRate) + DefendMarginSeconds;
    }

    private static bool IsStillStandingOnArrival(VerminionStructure stone, int minions, float distance) =>
        stone.Hp > minions * StrongStoneRate * distance / SlowestSpeed;

    private static double GetSeconds(IEnumerable<VerminionStructure> stones, int rate) =>
        rate == 0 ? double.MaxValue : stones.Where(stone => stone.IsAlive).Sum(stone => stone.Hp) / (double)rate;
}
