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

    // How many different guesses of the opponent's hand each move is checked against.
    public static int GuessesPerMove = 4;

    /// <summary>
    /// Picks the move that does best across several guesses of the opponent's hand, adding up the simulated
    /// games of each move rather than trusting one guess.
    /// </summary>
    public static bool FindNextMoveAcrossGuesses(TriadGameSolver solver, int guesses, Func<int, TriadGameSimulationState> viewForGuess, out int cardIdx, out int boardPos)
    {
        cardIdx = -1;
        boardPos = -1;
        if (solver.agent is not TriadGameAgentGraphExplorer explorer)
        {
            return solver.FindNextMove(viewForGuess(0), out cardIdx, out boardPos, out _);
        }

        var totals = new Dictionary<(int, int), (float Wins, float Draws, long Games)>();
        try
        {
            for (var guess = 0; guess < Math.Max(1, guesses); guess++)
            {
                explorer.RootActions = [];
                solver.FindNextMove(viewForGuess(guess), out _, out _, out _);
                foreach (var (card, pos, result) in explorer.RootActions)
                {
                    totals.TryGetValue((card, pos), out var sum);
                    totals[(card, pos)] = (sum.Wins + result.numWins, sum.Draws + result.numDraws, sum.Games + result.numGames);
                }
            }
        }
        finally
        {
            explorer.RootActions = null;
        }

        var best = SolverResult.Zero;
        foreach (var ((card, pos), sum) in totals)
        {
            var combined = new SolverResult(sum.Wins, sum.Draws, sum.Games);
            if (cardIdx < 0 || combined.IsBetterThan(best))
            {
                best = combined;
                cardIdx = card;
                boardPos = pos;
            }
        }

        return cardIdx >= 0;
    }

    /// <summary>The same game with red's hand replaced by a fresh guess of the same size, cards already seen excluded.</summary>
    public static TriadGameSimulationState WithFreshGuess(TriadGameSimulationState state, IEnumerable<TriadCard?> seen, Random random)
    {
        var view = new TriadGameSimulationState(state);
        if (view.deckRed.deck is { } guessed)
        {
            var pool = BuildPool(seen, random, guessed.unknownCardPool.Count);
            view.deckRed.deck = new TriadDeck([], pool);
        }

        return view;
    }

    /// <summary>Several guessed decks for the deck builder, so a deck is not tuned to one guess. 15 is the solver's card-slot limit.</summary>
    public static TriadDeck[] CreateDecks(int count, Random random) =>
        [.. Enumerable.Range(0, count).Select(_ => new TriadDeck([], BuildPool([], random, TriadDeckInstance.maxAvailableCards)))];

    /// <summary>
    /// At most one 5-star and one 4-star, so any five cards drawn from the pool form a legal deck
    /// (one 5-star, two 4-star-or-better).
    /// </summary>
    public static List<TriadCard> BuildPool(IEnumerable<TriadCard?> excludedCards, Random random, int poolSize = PoolSize)
    {
        var excluded = new HashSet<int>(excludedCards.Where(card => card != null).Select(card => card!.Id));
        var candidates = TriadCardDB.Get().cards
            .Where(card => card != null && card.IsValid() && card.Id > 0 && !excluded.Contains(card.Id))
            .Cast<TriadCard>()
            .ToList();

        var pool = new List<TriadCard>(poolSize);
        pool.AddRange(PickWeighted(candidates.Where(card => card.Rarity == ETriadCardRarity.Legendary), 1, random));
        pool.AddRange(PickWeighted(candidates.Where(card => card.Rarity == ETriadCardRarity.Epic), 1, random));
        pool.AddRange(PickWeighted(candidates.Where(card => card.Rarity <= ETriadCardRarity.Rare), poolSize - pool.Count, random));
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
