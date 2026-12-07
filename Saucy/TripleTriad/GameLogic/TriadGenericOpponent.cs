using System;
using System.Collections.Generic;
using System.Linq;
namespace Saucy.TripleTriad.GameLogic;

/// <summary>
/// Stands in for an opponent whose deck is unknown: a made-up pool of legal, strong-leaning cards
/// the solver treats as the opponent's possible hidden cards.
/// </summary>
internal static class TriadGenericOpponent
{
    public const int PoolSize = 10;

    // Higher means the guessed cards lean harder toward the strongest ones; 0 is any legal card equally.
    public static float StrengthBias = 1.5f;

    public static TriadNpc CreateNpc(IEnumerable<TriadCard?> excludedCards, Random random)
    {
        var pool = BuildPool(excludedCards, random);
        return new TriadNpc(-1, 0, [], [], [.. pool.Select(card => card.Id)])
        {
            Name = "Unknown opponent",
            ClientName = "Unknown opponent"
        };
    }

    /// <summary>
    /// At most one 5-star and one 4-star, so any five cards drawn from the pool form a legal deck
    /// (one 5-star, two 4-star-or-better).
    /// </summary>
    public static List<TriadCard> BuildPool(IEnumerable<TriadCard?> excludedCards, Random random)
    {
        var excluded = new HashSet<int>(excludedCards.Where(card => card != null).Select(card => card!.Id));
        var candidates = TriadCardDB.Get().cards
            .Where(card => card != null && card.IsValid() && card.Id > 0 && !excluded.Contains(card.Id))
            .Cast<TriadCard>()
            .ToList();

        var pool = new List<TriadCard>(PoolSize);
        pool.AddRange(PickWeighted(candidates.Where(card => card.Rarity == ETriadCardRarity.Legendary), 1, random));
        pool.AddRange(PickWeighted(candidates.Where(card => card.Rarity == ETriadCardRarity.Epic), 1, random));
        pool.AddRange(PickWeighted(candidates.Where(card => card.Rarity <= ETriadCardRarity.Rare), PoolSize - pool.Count, random));
        return pool;
    }

    private static List<TriadCard> PickWeighted(IEnumerable<TriadCard> source, int count, Random random)
    {
        var remaining = source.Select(card => (card, weight: Math.Pow(TriadDeckOptimizer.GetCardScore(card), StrengthBias))).ToList();
        var picked = new List<TriadCard>(count);
        while (picked.Count < count && remaining.Count > 0)
        {
            var roll = random.NextDouble() * remaining.Sum(entry => entry.weight);
            var index = 0;
            for (; index < remaining.Count - 1; index++)
            {
                roll -= remaining[index].weight;
                if (roll <= 0)
                {
                    break;
                }
            }

            picked.Add(remaining[index].card);
            remaining.RemoveAt(index);
        }

        return picked;
    }
}
