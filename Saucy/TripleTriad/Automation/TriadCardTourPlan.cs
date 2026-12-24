using System;
using System.Collections.Generic;
using System.Linq;
namespace Saucy.TripleTriad;

internal sealed class TriadCardTourPlan(Func<IEnumerable<int>> buildRound)
{
    private const int LosingMatches = 10;
    private const int LosingWins = 3;
    private const int MaxFailedVisits = 2;
    private const int MaxLosingVisits = 3;

    private readonly Dictionary<int, int> failedVisits = [];
    private readonly Dictionary<int, int> losingVisits = [];
    private List<int>? round;
    private int roundMatches;

    public int Left => round?.Count ?? 0;

    public static bool ShouldMoveOn(int matches, int wins, int matchesWithoutCard, int limit) =>
        matchesWithoutCard >= limit || IsLosing(matches, wins);

    private static bool IsLosing(int matches, int wins) => matches >= LosingMatches && wins < LosingWins;

    public int? Next(Func<int, bool> hasMissingCard)
    {
        round?.RemoveAll(npcId => !hasMissingCard(npcId));
        if (round is { Count: > 0 })
        {
            return round[0];
        }

        if (round != null && roundMatches == 0)
        {
            return null;
        }

        roundMatches = 0;
        round =
        [
            .. buildRound().Where(npcId => hasMissingCard(npcId) &&
                                           failedVisits.GetValueOrDefault(npcId) < MaxFailedVisits &&
                                           losingVisits.GetValueOrDefault(npcId) < MaxLosingVisits)
        ];
        return round.Count > 0 ? round[0] : null;
    }

    public void Leave(int npcId, int matches, int wins)
    {
        round?.Remove(npcId);
        roundMatches += matches;
        failedVisits[npcId] = matches > 0 ? 0 : failedVisits.GetValueOrDefault(npcId) + 1;
        if (matches > 0)
        {
            losingVisits[npcId] = IsLosing(matches, wins) ? losingVisits.GetValueOrDefault(npcId) + 1 : 0;
        }
    }
}
