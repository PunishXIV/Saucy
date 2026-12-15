using System;
using System.Linq;
using System.Threading.Tasks;
namespace Saucy.TripleTriad.UI;

public partial class TriadSession
{
    private const int MinThinkingMs = 3000;
    private const int MaxThinkingMs = 6000;

    public static bool ForceGenericOpponent;

    public bool LastOpponentWasUnknown { get; private set; }

    public TriadDeck? LastMatchBlueDeck;

    private TriadNpc? genericOpponent;
    private int genericLastPlaced;
    private Task<(int CardIdx, int BoardPos)>? moveCalc;

    private TriadNpc? ResolveSolverOpponent(UIStateTriadGame? stateOb)
    {
        var unknownOpponent = currentNpc == null && status is Status.NoErrors or Status.FailedToParseNpc;
        if ((!ForceGenericOpponent || currentNpc == null) && !unknownOpponent || stateOb == null)
        {
            genericOpponent = null;
            return currentNpc;
        }

        // One made-up deck per match: the screen memory treats a changed deck as a new opponent.
        var placed = stateOb.board.Count(card => card.isPresent);
        if (genericOpponent == null || placed < genericLastPlaced)
        {
            var parseCtx = new GameUIParser();
            var seen = stateOb.blueDeck.Concat(stateOb.redDeck).Select(card => card.ToTriadCard(parseCtx));
            genericOpponent = TriadGenericOpponent.CreateNpc(seen, Random.Shared);
        }

        genericLastPlaced = placed;

        return genericOpponent;
    }

    public void UpdateGame(UIStateTriadGame? stateOb)
    {
        status = Status.NoErrors;

        TriadBoardScanner.GameState? screenOb = null;
        if (stateOb != null)
        {
            var parseCtx = new GameUIParser();
            screenOb = stateOb.ToTriadScreenState(parseCtx);
            currentNpc = stateOb.ToTriadNpc(parseCtx);

            if (parseCtx.HasErrors)
            {
                currentNpc = null;
                status =
                    parseCtx.hasFailedCard ? Status.FailedToParseCards :
                    parseCtx.hasFailedModifier ? Status.FailedToParseRules :
                    parseCtx.hasFailedNpc ? Status.FailedToParseNpc :
                    Status.NoErrors;
            }
        }
        else
        {
            currentNpc = null;
        }

        if (currentNpc != null)
        {
            lastGameNpc = currentNpc;
            LastOpponentWasUnknown = false;
        }
        else if (stateOb != null && status is Status.NoErrors or Status.FailedToParseNpc)
        {
            lastGameNpc = null;
            LastOpponentWasUnknown = true;
        }

        _pauseOptimizerForActiveTriad = stateOb != null && TriadUiState.IsBoardVisible();
        if (_pauseOptimizerForActiveTriad)
        {
            if (!activeTriadBoardWorkSuspended)
            {
                activeTriadBoardWorkSuspended = true;
                SuspendBackgroundDeckWorkForActiveMatch();
            }
        }
        else
        {
            if (activeTriadBoardWorkSuspended)
            {
                activeTriadBoardWorkSuspended = false;
                FlushDeferredOptimizerProfileWrite();
            }
        }

        UpdateDeckOptimizerPause();

        if (stateOb != null && stateOb.board.All(card => !card.isPresent) && stateOb.blueDeck.All(card => card.isPresent && !card.IsHidden))
        {
            var parseCtx = new GameUIParser();
            var hand = stateOb.blueDeck.Select(card => card.ToTriadCard(parseCtx)).ToList();
            if (!parseCtx.HasErrors && hand.All(card => card != null))
            {
                LastMatchBlueDeck = new TriadDeck(hand!, []);
            }
        }

        var solverNpc = ResolveSolverOpponent(stateOb);
        if (solverNpc != null &&
            screenOb != null &&
            stateOb != null &&
            IsBlueTurnReadyForSolver(stateOb))
        {
            var updateFlags = DebugScreenMemory.OnNewScan(screenOb, solverNpc);
            if (updateFlags != TriadGameScreenMemory.EUpdateFlags.None)
            {
                if (DebugScreenMemory.deckBlue != null &&
                    DebugScreenMemory.gameState != null &&
                    DebugScreenMemory.gameSolver != null)
                {
                    StartMoveCalc(stateOb);
                }
                else
                {
                    ClearMove();
                }
            }

            CommitFinishedMove();
        }
        else if (hasMove && (stateOb == null || !TriadTurnState.CanBlueAct(stateOb.move, stateOb.isPlayerTurn)))
        {
            ClearMove();
        }
    }

    public void ResetForNewMatch() => ClearMove();

    private void StartMoveCalc(UIStateTriadGame stateOb)
    {
        hasMove = false;

        // The board scan keeps changing the shared solver and state while the search runs.
        var state = new TriadGameSimulationState(DebugScreenMemory.gameState);
        var solver = TriadGameSolver.CreateLive();
        solver.simulation.DeepCopyModifiersFrom(DebugScreenMemory.gameSolver.simulation);
        ((TriadGameAgentDerpyCarlo)solver.agent).RolloutOptions = SaucyParallelism.RolloutParallelOptions;

        if (genericOpponent == null)
        {
            moveCalc = Task.Run(() =>
            {
                solver.FindNextMove(state, out var cardIdx, out var boardPos, out _);
                return ApplyForcedCard(state, cardIdx, boardPos);
            });
            return;
        }

        ((TriadGameAgentGraphExplorer)solver.agent).AdversarialOpponent = true;
        var parseCtx = new GameUIParser();
        var redRevealed = stateOb.redDeck
            .Where(card => card.isPresent && !card.IsHidden)
            .Select(card => card.ToTriadCard(parseCtx))
            .OfType<TriadCard>()
            .ToList();
        var redPlaced = stateOb.redDeck.Count(card => !card.isPresent);
        var blueHand = LastMatchBlueDeck?.knownCards ?? [.. DebugScreenMemory.deckBlue.cards.Where(card => card != null)];
        ETriadCardRarity[]? hiddenRarities = stateOb.IsDraft ? [.. TriadDraft.SlotRarities.Where((_, slot) => stateOb.redDeck[slot].IsHidden)] : null;
        moveCalc = Task.Run(() =>
        {
            TriadGenericOpponent.FindMove(solver, state, blueHand, redRevealed, redPlaced, Random.Shared, out var cardIdx, out var boardPos, hiddenRarities);
            return ApplyForcedCard(state, cardIdx, boardPos);
        });
    }

    private static (int CardIdx, int BoardPos) ApplyForcedCard(TriadGameSimulationState state, int cardIdx, int boardPos) =>
        (state.forcedCardIdx >= 0 ? state.forcedCardIdx : cardIdx, cardIdx < 0 ? -1 : boardPos);

    private void CommitFinishedMove()
    {
        if (moveCalc is not { IsCompleted: true } finished)
        {
            return;
        }

        moveCalc = null;
        if (!finished.IsCompletedSuccessfully)
        {
            Svc.Log.Error(finished.Exception, "[Saucy] Live move solver failed");
            ClearMove();
            return;
        }

        (moveCardIdx, moveBoardIdx) = finished.Result;
        hasMove = moveCardIdx >= 0 && moveBoardIdx >= 0;
        if (!hasMove)
        {
            _moveReadyUtc = null;
        }
        else if (_moveReadyUtc == null)
        {
            _moveReadyUtc = DateTime.UtcNow;
            _thinkingPause = TimeSpan.FromMilliseconds(Random.Shared.Next(MinThinkingMs, MaxThinkingMs));
        }
    }

    private static bool IsBlueTurnReadyForSolver(UIStateTriadGame? stateOb) =>
        stateOb != null &&
        TriadTurnState.CanBlueAct(stateOb.move, stateOb.isPlayerTurn) &&
        !(TriadTurnState.IsBoardPickPhase(stateOb.move) && stateOb.animationPending);

    private void ClearMove()
    {
        moveCalc = null;
        hasMove = false;
        moveCardIdx = -1;
        moveBoardIdx = -1;
        _moveReadyUtc = null;
    }

    internal void InvalidatePendingMoveCalc() => ClearMove();

    internal TriadNpc? ResolveNpcForGame(UIStateTriadGame? stateOb)
    {
        if (currentNpc != null)
        {
            lastGameNpc = currentNpc;
            return currentNpc;
        }

        if (stateOb != null)
        {
            var ctx = new GameUIParser();
            var fromGame = stateOb.ToTriadNpc(ctx);
            if (fromGame != null)
            {
                lastGameNpc = fromGame;
                currentNpc = fromGame;
                return fromGame;
            }
        }

        if (!string.IsNullOrEmpty(uiReaderPrep.cachedState.npc))
        {
            var ctx = new GameUIParser();
            var fromPrep = ctx.ParseNpc(uiReaderPrep.cachedState.npc, false) ??
                           ctx.ParseNpcNameStart(uiReaderPrep.cachedState.npc, false);
            if (fromPrep != null)
            {
                lastGameNpc = fromPrep;
                preGameNpc ??= fromPrep;
                return fromPrep;
            }
        }

        return null;
    }
}
