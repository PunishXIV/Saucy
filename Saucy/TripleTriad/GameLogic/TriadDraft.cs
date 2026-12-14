using System;
using System.Collections.Generic;
using System.Linq;
namespace Saucy.TripleTriad.GameLogic;

internal static class TriadDraft
{
    private const int OpponentCount = 1000;

    // Draft decks always hold one card per star count, in this hand order.
    public static readonly ETriadCardRarity[] SlotRarities =
        [ETriadCardRarity.Uncommon, ETriadCardRarity.Common, ETriadCardRarity.Rare, ETriadCardRarity.Epic, ETriadCardRarity.Legendary];

    public static List<TriadCard> DealCards(IReadOnlyCollection<TriadCard> shownCards, IEnumerable<ETriadCardRarity> rarities, Random random)
    {
        var hand = new List<TriadCard>();
        foreach (var rarity in rarities)
        {
            var cards = TriadCardDB.Get().cards
                .OfType<TriadCard>()
                .Where(card => card.IsValid() && card.Id > 0 && card.Rarity == rarity && !shownCards.Contains(card) && !hand.Contains(card))
                .ToList();
            hand.Add(cards[random.Next(cards.Count)]);
        }

        return hand;
    }

    public static int[] PickOptions(TriadCard[][][] sets, List<TriadGameModifier> mods)
    {
        var random = new Random(sets.Sum(set => set.Sum(option => option.Sum(card => card.Id))));
        var opponents = Enumerable.Range(0, OpponentCount).Select(_ => new TriadDeck(DealCards([], SlotRarities, random))).ToArray();
        var choices =
            (from first in Enumerable.Range(0, sets[0].Length)
             from second in Enumerable.Range(0, sets[1].Length)
             from third in Enumerable.Range(0, sets[2].Length)
             select new[] { first, second, third }).ToList();
        var decks = choices.ConvertAll(choice => new TriadDeck(choice.SelectMany((option, set) => sets[set][option])));
        return choices[TriadDeckOptimizer.FindBestDeck(decks, mods, opponents)];
    }
}
