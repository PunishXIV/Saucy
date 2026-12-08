namespace Saucy.TripleTriad.GameLogic;

internal static class TriadLookAhead
{
    public static bool FindMove(TriadGameSolver solver, TriadGameSimulationState view, out int cardIdx, out int boardPos)
    {
        cardIdx = -1;
        boardPos = -1;
        var best = int.MinValue;
        solver.FindAvailableActions(view, out var boardMask, out var cardMask);
        for (var card = 0; card < TriadDeckInstance.maxAvailableCards; card++)
        {
            if ((cardMask & (1 << card)) == 0)
            {
                continue;
            }

            for (var pos = 0; pos < view.board.Length; pos++)
            {
                if ((boardMask & (1 << pos)) == 0)
                {
                    continue;
                }

                var next = new TriadGameSimulationState(view);
                if (!solver.simulation.PlaceCard(next, card, next.deckBlue, ETriadCardOwner.Blue, pos))
                {
                    continue;
                }

                next.forcedCardIdx = -1;
                var score = WorstReply(solver, next);
                if (score > best)
                {
                    best = score;
                    cardIdx = card;
                    boardPos = pos;
                }
            }
        }

        return cardIdx >= 0;
    }

    private static int WorstReply(TriadGameSolver solver, TriadGameSimulationState state)
    {
        if (state.state != ETriadGameState.InProgressRed)
        {
            return Score(state);
        }

        var worst = int.MaxValue;
        solver.FindAvailableActions(state, out var boardMask, out var cardMask);
        for (var card = 0; card < TriadDeckInstance.maxAvailableCards; card++)
        {
            if ((cardMask & (1 << card)) == 0)
            {
                continue;
            }

            for (var pos = 0; pos < state.board.Length; pos++)
            {
                if ((boardMask & (1 << pos)) == 0)
                {
                    continue;
                }

                var next = new TriadGameSimulationState(state);
                if (solver.simulation.PlaceCard(next, card, next.deckRed, ETriadCardOwner.Red, pos))
                {
                    worst = System.Math.Min(worst, Score(next));
                }
            }
        }

        return worst == int.MaxValue ? Score(state) : worst;
    }

    private static int Score(TriadGameSimulationState state)
    {
        switch (state.state)
        {
            case ETriadGameState.BlueWins:
                return 100;
            case ETriadGameState.BlueDraw:
                return 0;
            case ETriadGameState.BlueLost:
                return -100;
        }

        var score = 0;
        foreach (var cell in state.board)
        {
            score += cell == null ? 0 : cell.owner == ETriadCardOwner.Blue ? 1 : -1;
        }

        return score;
    }
}
