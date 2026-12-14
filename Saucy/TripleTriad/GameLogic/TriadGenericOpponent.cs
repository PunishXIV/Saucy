using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel.Sheets;
namespace Saucy.TripleTriad.GameLogic;

internal static class TriadGenericOpponent
{
    public const int PoolSize = 10;

    public static float StrengthBias = 1.5f;

    private const int TournamentNpcId = 1_000_000;
    private const int PlayerNpcId = 1_000_001;

    private const uint TournamentAddonRow = 9204; // Tournament
    private const uint PlayerAddonRow = 9206; // Opponent
    private const int OpponentDeckCount = 8;

    public static TriadNpc Tournament => field ??=
        CreateNpc([], new Random(TournamentNpcId), TournamentNpcId, Svc.Data.GetExcelSheet<Addon>().GetRow(TournamentAddonRow).Text.ToString());

    public static TriadNpc Player => field ??=
        CreateNpc([], new Random(PlayerNpcId), PlayerNpcId, Svc.Data.GetExcelSheet<Addon>().GetRow(PlayerAddonRow).Text.ToString());

    public static bool HasUnknownDeck(TriadNpc? npc) => npc?.Id is TournamentNpcId or PlayerNpcId;

    public static TriadDeck[]? GetOpponentDecks(TriadNpc npc) =>
        HasUnknownDeck(npc) ? CreateDecks(OpponentDeckCount, new Random(TournamentNpcId)) : null;

    public static TriadNpc CreateNpc(IEnumerable<TriadCard?> excludedCards, Random random, int id = -1, string name = "Unknown opponent")
    {
        var pool = BuildPool(excludedCards, random);
        return new TriadNpc(id, 0, [], [], [.. pool.Select(card => card.Id)])
        {
            Name = name,
            ClientName = name
        };
    }

    public static int GuessesPerMove = 4;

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

    private const int HandSize = 5;

    public static bool FindMove(TriadGameSolver solver, TriadGameSimulationState state, IReadOnlyCollection<TriadCard> blueHand,
        IReadOnlyList<TriadCard> redRevealed, int redPlaced, Random random, out int cardIdx, out int boardPos, IReadOnlyList<ETriadCardRarity>? hiddenRarities = null)
    {
        var redPlayed = state.board.Where(cell => cell != null).Select(cell => cell.card).ToList();
        foreach (var card in blueHand)
        {
            var handIdx = state.deckBlue.GetCardIndex(card);
            if (handIdx < 0 || state.deckBlue.IsPlaced(handIdx))
            {
                redPlayed.Remove(card);
            }
        }

        var shown = redRevealed.Concat(redPlayed).ToList();
        var unknownLeft = HandSize - redPlaced - redRevealed.Count;

        return FindNextMoveAcrossGuesses(solver, GuessesPerMove,
            _ => WithRedView(state, redRevealed,
                hiddenRarities != null ? TriadDraft.DealCards(shown, hiddenRarities, random) :
                unknownLeft > 0 ? DealHand(shown, unknownLeft, random) : [], redPlaced),
            out cardIdx, out boardPos);
    }

    public static TriadGameSimulationState WithRedView(TriadGameSimulationState state, IReadOnlyList<TriadCard> known, List<TriadCard> pool, int placed)
    {
        // Every Sudden Death draw the search reaches would start a full set of rollouts and freeze the game.
        var view = new TriadGameSimulationState(state) { numRestarts = TriadGameModifierSuddenDeath.MaxRestarts };
        var deck = new TriadDeckInstanceManual(new TriadDeck([.. known], pool)) { numPlaced = placed, numUnknownPlaced = placed };
        if (HandSize - known.Count - placed <= 0)
        {
            deck.availableCardMask &= (1 << known.Count) - 1;
        }

        view.deckRed = deck;
        return view;
    }

    // Deck rules: at most one 5-star and at most two cards of 4 stars or more.
    public static List<TriadCard> DealHand(IReadOnlyCollection<TriadCard> fixedCards, int count, Random random)
    {
        var excluded = new HashSet<int>(fixedCards.Select(card => card.Id));
        var fiveStars = fixedCards.Count(card => card.Rarity == ETriadCardRarity.Legendary);
        var fourPlus = fixedCards.Count(card => card.Rarity >= ETriadCardRarity.Epic);
        var remaining = TriadCardDB.Get().cards
            .Where(card => card != null && card.IsValid() && card.Id > 0 && !excluded.Contains(card.Id))
            .Cast<TriadCard>()
            .Select(card => (card, weight: Math.Pow(TriadDeckOptimizer.GetCardScore(card), StrengthBias)))
            .ToList();

        var hand = new List<TriadCard>(count);
        while (hand.Count < count)
        {
            var allowed = remaining.Where(entry =>
                entry.card.Rarity < ETriadCardRarity.Epic ||
                (fourPlus < 2 && (entry.card.Rarity == ETriadCardRarity.Epic || fiveStars < 1))).ToList();
            if (allowed.Count == 0)
            {
                break;
            }

            var roll = random.NextDouble() * allowed.Sum(entry => entry.weight);
            var pick = allowed[^1];
            foreach (var entry in allowed)
            {
                roll -= entry.weight;
                if (roll <= 0)
                {
                    pick = entry;
                    break;
                }
            }

            hand.Add(pick.card);
            remaining.Remove(pick);
            fourPlus += pick.card.Rarity >= ETriadCardRarity.Epic ? 1 : 0;
            fiveStars += pick.card.Rarity == ETriadCardRarity.Legendary ? 1 : 0;
        }

        return hand;
    }

    public static TriadDeck[] CreateDecks(int count, Random random) =>
        [.. Enumerable.Range(0, count).Select(_ => new TriadDeck([], BuildPool([], random, TriadDeckInstance.maxAvailableCards)))];

    // At most one 5-star and one 4-star, or five cards drawn from the pool can form an illegal deck.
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
