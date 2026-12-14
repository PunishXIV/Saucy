using System;
using System.Linq;
namespace Saucy.TripleTriad.UI;

public partial class TriadSession
{
    private const int MinThinkingMs = 1500;
    private const int MaxThinkingMs = 4500;

    public static bool ForceGenericOpponent;

    public bool LastOpponentWasUnknown { get; private set; }

    public TriadDeck? LastMatchBlueDeck;

    private TriadNpc? genericOpponent;
    private int genericLastPlaced;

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
                    RunSolverAndCommit(stateOb);
                }
                else
                {
                    ClearMove();
                }
            }
        }
        else if (hasMove && (stateOb == null || !TriadTurnState.CanBlueAct(stateOb.move, stateOb.isPlayerTurn)))
        {
            ClearMove();
        }
    }

    public void ResetForNewMatch() => ClearMove();

    private void RunSolverAndCommit(UIStateTriadGame stateOb)
    {
        _pauseOptimizerForSolver = true;
        UpdateDeckOptimizerPause();

        try
        {
            int bestCardIdx;
            int bestBoardPos;
            var state = DebugScreenMemory.gameState;
            if (genericOpponent != null)
            {
                var parseCtx = new GameUIParser();
                var redRevealed = stateOb.redDeck
                    .Where(card => card.isPresent && !card.IsHidden)
                    .Select(card => card.ToTriadCard(parseCtx))
                    .OfType<TriadCard>()
                    .ToList();
                var blueHand = LastMatchBlueDeck?.knownCards ?? [.. DebugScreenMemory.deckBlue.cards.Where(card => card != null)];
                TriadGenericOpponent.FindMove(DebugScreenMemory.gameSolver, state, blueHand, redRevealed, stateOb.redDeck.Count(card => !card.isPresent),
                    Random.Shared, out bestCardIdx, out bestBoardPos,
                    stateOb.IsDraft ? [.. TriadDraft.SlotRarities.Where((_, slot) => stateOb.redDeck[slot].IsHidden)] : null);
            }
            else
            {
                DebugScreenMemory.gameSolver.FindNextMove(state, out bestCardIdx, out bestBoardPos, out _);
            }

            var hadMove = hasMove;
            var newCardIdx = bestCardIdx;
            var newBoardIdx = newCardIdx < 0 ? -1 : bestBoardPos;

            var forcedCardIdx = DebugScreenMemory.gameState.forcedCardIdx;
            if (forcedCardIdx >= 0 && newCardIdx != forcedCardIdx)
            {
                newCardIdx = forcedCardIdx;
            }

            moveCardIdx = newCardIdx;
            moveBoardIdx = newBoardIdx;
            hasMove = moveCardIdx >= 0 && moveBoardIdx >= 0;
            if (hasMove && !hadMove)
            {
                _moveReadyUtc = DateTime.UtcNow;
                _thinkingPause = TimeSpan.FromMilliseconds(Random.Shared.Next(MinThinkingMs, MaxThinkingMs));
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "[Saucy] Live move solver failed");
            ClearMove();
        }
        finally
        {
            _pauseOptimizerForSolver = false;
            UpdateDeckOptimizerPause();
        }
    }

    private static bool IsBlueTurnReadyForSolver(UIStateTriadGame? stateOb) =>
        stateOb != null &&
        TriadTurnState.CanBlueAct(stateOb.move, stateOb.isPlayerTurn) &&
        !(TriadTurnState.IsBoardPickPhase(stateOb.move) && stateOb.animationPending);

    private void ClearMove()
    {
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
