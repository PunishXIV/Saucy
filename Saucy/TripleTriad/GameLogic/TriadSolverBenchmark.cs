using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
namespace Saucy.TripleTriad.GameLogic;

internal static class TriadSolverBenchmark
{
    public static volatile string Status = string.Empty;
    public static volatile bool Running;
    public static volatile bool CancelRequested;

    private const int NpcCount = 5;
    private const int MaxMovesPerGame = 40;

    private enum Contender
    {
        NpcDeck,
        Guessing,
        LookAhead
    }

    private static readonly Type[] DeckReshapingRules =
    [
        typeof(TriadGameModifierOrder), typeof(TriadGameModifierChaos), typeof(TriadGameModifierSwap), typeof(TriadGameModifierRandom),
        typeof(TriadGameModifierRoulette), typeof(TriadGameModifierDraft), typeof(TriadGameModifierSuddenDeath)
    ];

    public static void Start(TriadDeck blueDeck, int games)
    {
        if (Running)
        {
            return;
        }

        Running = true;
        CancelRequested = false;
        Status = "Picking NPCs…";
        _ = Task.Run(() =>
        {
            try
            {
                var npcs = PickNpcs();
                var contenders = Enum.GetValues<Contender>();
                var totalGames = npcs.Count * contenders.Length * games;
                var lines = new List<string> { "NPCs with Order, Chaos, Swap, Random, Roulette, Draft or Sudden Death are skipped." };
                var totals = new Dictionary<Contender, (int Wins, int Draws, double Ms, int Moves)>();
                var done = 0;
                var clock = Stopwatch.StartNew();
                foreach (var npc in npcs)
                {
                    var parts = new List<string>();
                    foreach (var contender in contenders)
                    {
                        var result = Play(npc, blueDeck, games, contender, () =>
                        {
                            done++;
                            var eta = TimeSpan.FromSeconds(clock.Elapsed.TotalSeconds / done * (totalGames - done));
                            Status = $"{npc.Name}, {contender}: {done}/{totalGames} games, about {eta:hh\\:mm\\:ss} left";
                        });
                        if (CancelRequested)
                        {
                            Status = "Cancelled.";
                            return;
                        }

                        totals.TryGetValue(contender, out var sum);
                        totals[contender] = (sum.Wins + result.Wins, sum.Draws + result.Draws, sum.Ms + result.Ms, sum.Moves + result.Moves);
                        parts.Add($"{contender} {Describe(result.Wins, result.Draws, games)}");
                    }

                    var line = $"{npc.Name} [{string.Join(", ", npc.Rules.Select(rule => rule.GetCodeName()))}]: {string.Join(" | ", parts)}";
                    lines.Add(line);
                    PluginLog.Information($"[SolverBenchmark] {line}");
                }

                var allGames = npcs.Count * games;
                lines.Add("Total (score = wins + half the draws): " + string.Join(" | ", totals.Select(entry =>
                    $"{entry.Key} {Describe(entry.Value.Wins, entry.Value.Draws, allGames)}, score {100.0 * (entry.Value.Wins + entry.Value.Draws / 2.0) / allGames:0.0}, " +
                    $"{entry.Value.Ms / Math.Max(1, entry.Value.Moves):0} ms/move")));
                lines.Add($"{games} games per NPC per solver, guesses per move {TriadGenericOpponent.GuessesPerMove}, strength lean {TriadGenericOpponent.StrengthBias:0.0}; a gap under about 5 points is noise.");
                Status = string.Join("\n", lines);
                PluginLog.Information($"[SolverBenchmark] {lines[^2]}");
            }
            catch (Exception ex)
            {
                Status = "Failed: " + ex.Message;
                Svc.Log.Error(ex, "[SolverBenchmark] failed");
            }
            finally
            {
                Running = false;
            }
        });
    }

    private static List<TriadNpc> PickNpcs()
    {
        var candidates = TriadNpcDB.Get().npcs
            .Where(npc => npc?.Deck != null && npc.Deck.knownCards.Count + npc.Deck.unknownCardPool.Count >= 5 &&
                          !npc.Rules.Any(rule => DeckReshapingRules.Contains(rule.GetType())))
            .OrderByDescending(npc => npc.Deck.knownCards.Concat(npc.Deck.unknownCardPool).Average(TriadDeckOptimizer.GetCardScore))
            .ToList();

        var picked = new List<TriadNpc>();
        if (candidates.FirstOrDefault(npc => npc.Rules.Any(IsOpenRule)) is { } open)
        {
            picked.Add(open);
        }

        var ruleSets = new HashSet<string>(picked.Select(RuleKey));
        foreach (var npc in candidates)
        {
            if (picked.Count >= NpcCount)
            {
                break;
            }

            if (ruleSets.Add(RuleKey(npc)))
            {
                picked.Add(npc);
            }
        }

        return picked;
    }

    private static bool IsOpenRule(TriadGameModifier rule) => rule is TriadGameModifierAllOpen or TriadGameModifierThreeOpen;

    private static string RuleKey(TriadNpc npc) => string.Join(",", npc.Rules.Select(rule => rule.GetCodeName()).Order());

    private static (int Wins, int Draws, double Ms, int Moves) Play(TriadNpc npc, TriadDeck blueDeck, int games, Contender contender, Action onGame)
    {
        var blueSolver = TriadGameSolver.CreateLive();
        var redSolver = TriadGameSolver.CreateLive();
        TriadNpcSimulationRules.InitializeSimulation(blueSolver, npc, []);
        TriadNpcSimulationRules.InitializeSimulation(redSolver, npc, []);
        var blueHand = blueDeck.knownCards.Take(5).ToList();
        var revealCount = npc.Rules.Any(rule => rule is TriadGameModifierAllOpen) ? 5 : npc.Rules.Any(rule => rule is TriadGameModifierThreeOpen) ? 3 : 0;
        var wins = 0;
        var draws = 0;
        var ms = 0.0;
        var moves = 0;
        for (var game = 0; game < games && !CancelRequested; game++)
        {
            // Same seed for every solver, so all of them face the same red hand, reveals and first player.
            var setup = new Random((npc.Id * 7919) + game);
            var redHand = npc.Deck.knownCards.Take(5).ToList();
            redHand.AddRange(npc.Deck.unknownCardPool.OrderBy(_ => setup.Next()).Take(5 - redHand.Count));
            var revealed = redHand.OrderBy(_ => setup.Next()).Take(revealCount).ToHashSet();
            var first = setup.Next(2) == 0 ? ETriadGameState.InProgressBlue : ETriadGameState.InProgressRed;
            var random = new Random(game);

            var state = blueSolver.StartSimulation(new TriadDeck(blueHand), new TriadDeck(redHand), first);
            var keepPlaying = true;
            for (var move = 0; keepPlaying && move < MaxMovesPerGame && state.state is ETriadGameState.InProgressBlue or ETriadGameState.InProgressRed; move++)
            {
                int cardIdx;
                int boardPos;
                if (state.state == ETriadGameState.InProgressBlue)
                {
                    var redUnplaced = Unplaced(state.deckRed);
                    var redRevealed = redUnplaced.Where(revealed.Contains).ToList();
                    var timer = Stopwatch.StartNew();
                    if (contender == Contender.NpcDeck)
                    {
                        var redPlayed = state.board.Where(cell => cell != null && !blueHand.Contains(cell.card)).Select(cell => cell.card).ToList();
                        var known = redRevealed.Union(npc.Deck.knownCards.Except(redPlayed)).ToList();
                        var pool = npc.Deck.unknownCardPool.Except(redPlayed).Except(known).ToList();
                        blueSolver.FindNextMove(TriadGenericOpponent.WithRedView(state, known, pool, state.deckRed.numPlaced), out cardIdx, out boardPos, out _);
                    }
                    else
                    {
                        TriadGenericOpponent.FindMove(blueSolver, state, blueHand, redRevealed, state.deckRed.numPlaced,
                            contender == Contender.LookAhead ? TriadUnknownOpponentSolver.LookAhead : TriadUnknownOpponentSolver.Guessing,
                            random, out cardIdx, out boardPos);
                    }

                    ms += timer.Elapsed.TotalMilliseconds;
                    moves++;
                    keepPlaying = cardIdx >= 0 && blueSolver.simulation.PlaceCard(state, cardIdx, state.deckBlue, ETriadCardOwner.Blue, boardPos);
                }
                else
                {
                    var mirror = Mirror(state);
                    keepPlaying = redSolver.FindNextMove(mirror, out cardIdx, out boardPos, out _) &&
                                  mirror.deckBlue.GetCard(cardIdx) is { } card &&
                                  blueSolver.simulation.PlaceCard(state, state.deckRed.GetCardIndex(card), state.deckRed, ETriadCardOwner.Red, boardPos);
                }
            }

            wins += state.state == ETriadGameState.BlueWins ? 1 : 0;
            draws += state.state == ETriadGameState.BlueDraw ? 1 : 0;
            onGame();
        }

        return (wins, draws, ms, moves);
    }

    private static List<TriadCard> Unplaced(TriadDeckInstance deck) =>
        [.. deck.deck!.knownCards.Where((_, idx) => !deck.IsPlaced(idx))];

    // shortcut: red sees blue's whole hand, so the opponent is a little stronger than a real one; same for every solver.
    private static TriadGameSimulationState Mirror(TriadGameSimulationState state)
    {
        var mirror = new TriadGameSimulationState(state)
        {
            deckBlue = new TriadDeckInstanceManual(new TriadDeck(Unplaced(state.deckRed))),
            deckRed = new TriadDeckInstanceManual(new TriadDeck(Unplaced(state.deckBlue))),
            state = ETriadGameState.InProgressBlue,
            forcedCardIdx = -1
        };

        foreach (var cell in mirror.board)
        {
            cell?.owner = cell.owner == ETriadCardOwner.Blue ? ETriadCardOwner.Red : ETriadCardOwner.Blue;
        }

        return mirror;
    }

    public static void BuildGenericDeck(TriadNpc rulesFrom, Action<TriadDeck> onBuilt)
    {
        if (Running)
        {
            return;
        }

        Running = true;
        Status = "Building a deck against the generic opponent…";
        _ = Task.Run(async () =>
        {
            try
            {
                var optimizer = new TriadDeckOptimizer();
                var estimate = 0f;
                optimizer.OnFoundDeck += (_, chance) => estimate = chance;
                // Five free slots; an empty list reads as "every card locked" and skips the search.
                List<TriadCard?> freeSlots = [null, null, null, null, null];
                optimizer.Initialize(rulesFrom, [], freeSlots, TriadGenericOpponent.CreateDecks(GenericDeckCount, Random.Shared));
                await optimizer.Process(freeSlots).ConfigureAwait(false);
                var deck = optimizer.optimizedDeck!;
                onBuilt(deck);
                Status = $"Generic deck ({estimate:P0} vs guessed opponents): {string.Join(", ", deck.knownCards.ConvertAll(card => card.Name))}. Compare now uses it.";
                PluginLog.Information($"[SolverBenchmark] {Status}");
            }
            catch (Exception ex)
            {
                Status = "Failed: " + ex.Message;
                Svc.Log.Error(ex, "[SolverBenchmark] generic deck build failed");
            }
            finally
            {
                Running = false;
            }
        });
    }

    private const int GenericDeckCount = 8;

    private static string Describe(int wins, int draws, int games) =>
        $"{100f * wins / games:0}% win, {100f * draws / games:0}% draw";
}
