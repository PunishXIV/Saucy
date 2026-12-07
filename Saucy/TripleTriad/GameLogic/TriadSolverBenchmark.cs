using System.Collections.Generic;
using System;
using System.Linq;
using System.Threading.Tasks;
namespace Saucy.TripleTriad.GameLogic;

/// <summary>
/// Debug: plays simulated games against an NPC's real deck twice, once with the solver knowing the NPC's
/// deck and once with it only guessing (generic opponent), so the two can be compared.
/// </summary>
internal static class TriadSolverBenchmark
{
    public static volatile string Status = string.Empty;
    public static volatile bool Running;

    public static void Start(TriadNpc npc, TriadDeck blueDeck, int games)
    {
        if (Running)
        {
            return;
        }

        Running = true;
        Status = "Starting…";
        _ = Task.Run(() =>
        {
            try
            {
                var known = Play(npc, blueDeck, games, false, done => Status = $"Known deck: {done}/{games}");
                var generic = Play(npc, blueDeck, games, true, done => Status = $"Known deck done, generic: {done}/{games}");
                Status = $"{npc.Name}, {games} games each | known deck: {Describe(known, games)} | generic: {Describe(generic, games)}";
                PluginLog.Information($"[SolverBenchmark] {Status}");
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

    /// <summary>Builds a deck against guessed opponents (with the NPC's rules) and hands it to the comparison.</summary>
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
                List<TriadCard> freeSlots = [null!, null!, null!, null!, null!];
                optimizer.Initialize(rulesFrom, [], freeSlots, TriadGenericOpponent.CreateDecks(GenericDeckCount, Random.Shared));
                await optimizer.Process(freeSlots).ConfigureAwait(false);
                var deck = optimizer.optimizedDeck;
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

    private static string Describe((int Wins, int Draws) result, int games) =>
        $"{100f * result.Wins / games:0}% win, {100f * result.Draws / games:0}% draw";

    private static (int Wins, int Draws) Play(TriadNpc npc, TriadDeck blueDeck, int games, bool generic, Action<int> progress)
    {
        var solver = TriadGameSolver.CreateLive();
        TriadNpcSimulationRules.InitializeSimulation(solver, npc, []);
        var wins = 0;
        var draws = 0;
        for (var game = 0; game < games; game++)
        {
            // Same seed per game in both runs, so both solvers face the same hands and the same NPC moves.
            var random = new Random(game);
            var redAgent = new TriadGameAgentRandom(solver, game);
            var state = solver.StartSimulation(blueDeck, npc.Deck, random.Next(2) == 0 ? ETriadGameState.InProgressBlue : ETriadGameState.InProgressRed);
            var guessedDeck = generic ? TriadGenericOpponent.CreateNpc(blueDeck.knownCards, random).Deck : null;

            var keepPlaying = true;
            while (keepPlaying && state.state is ETriadGameState.InProgressBlue or ETriadGameState.InProgressRed)
            {
                if (state.state == ETriadGameState.InProgressBlue)
                {
                    int cardIdx;
                    int boardPos;
                    if (guessedDeck == null)
                    {
                        solver.FindNextMove(state, out cardIdx, out boardPos, out _);
                    }
                    else
                    {
                        var seen = state.board.Select(cell => cell?.card).Concat(blueDeck.knownCards).ToList();
                        TriadGenericOpponent.FindNextMoveAcrossGuesses(solver, TriadGenericOpponent.GuessesPerMove,
                            guess => WithGuessedRedDeck(state, guess == 0 ? guessedDeck : new TriadDeck([], TriadGenericOpponent.BuildPool(seen, random))),
                            out cardIdx, out boardPos);
                    }

                    keepPlaying = cardIdx >= 0 && solver.simulation.PlaceCard(state, cardIdx, state.deckBlue, ETriadCardOwner.Blue, boardPos);
                }
                else
                {
                    keepPlaying = redAgent.FindNextMove(solver, state, out var cardIdx, out var boardPos, out _) &&
                                  solver.simulation.PlaceCard(state, cardIdx, state.deckRed, ETriadCardOwner.Red, boardPos);
                }
            }

            wins += state.state == ETriadGameState.BlueWins ? 1 : 0;
            draws += state.state == ETriadGameState.BlueDraw ? 1 : 0;
            progress(game + 1);
        }

        return (wins, draws);
    }

    /// <summary>The real game as the solver would see it without knowing the NPC: red's hand replaced by the guessed pool.</summary>
    private static TriadGameSimulationState WithGuessedRedDeck(TriadGameSimulationState state, TriadDeck guessedDeck)
    {
        var view = new TriadGameSimulationState(state);
        var guessed = new TriadDeckInstanceManual(guessedDeck)
        {
            numPlaced = state.deckRed.numPlaced,
            numUnknownPlaced = state.deckRed.numPlaced
        };

        if (guessed.numUnknownPlaced >= 5)
        {
            guessed.availableCardMask = 0;
        }

        view.deckRed = guessed;
        return view;
    }
}
