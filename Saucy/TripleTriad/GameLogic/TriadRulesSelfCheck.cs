#if DEBUG
namespace Saucy.TripleTriad.GameLogic;

internal static class TriadRulesSelfCheck
{
    public static bool Passes() =>
        Flips([], up: 5, down: 1, redTop: 3, redBottom: 4) is (true, false, false) &&
        Flips([new TriadGameModifierReverse()], up: 5, down: 1, redTop: 3, redBottom: 4) is (false, true, false) &&
        Flips([], up: 3, down: 4, redTop: 3, redBottom: 4) is (false, false, false) &&
        Flips([new TriadGameModifierSame()], up: 3, down: 4, redTop: 3, redBottom: 4) is (true, true, true) &&
        Flips([new TriadGameModifierPlus()], up: 2, down: 3, redTop: 5, redBottom: 4) is (true, true, true) &&
        Flips([new TriadGameModifierFallenAce()], up: 1, down: 1, redTop: 10, redBottom: 4) is (true, false, false);

    private static (bool Top, bool Bottom, bool Combo) Flips(TriadGameModifier[] rules, int up, int down, int redTop, int redBottom)
    {
        var simulation = new TriadGameSimulation();
        simulation.modifiers.AddRange(rules);
        simulation.UpdateSpecialRules();

        var state = simulation.StartGame(
            new TriadDeck([Card(1, up, down, 1)]),
            new TriadDeck([Card(2, 1, 1, 1)]),
            ETriadGameState.InProgressBlue);
        state.board[0] = new(Card(3, 1, 1, 1), ETriadCardOwner.Red);
        state.board[1] = new(Card(4, 1, redTop, 9), ETriadCardOwner.Red);
        state.board[7] = new(Card(5, redBottom, 1, 1), ETriadCardOwner.Red);

        simulation.PlaceCard(state, 0, state.deckBlue, ETriadCardOwner.Blue, 4);
        return (IsBlue(1), IsBlue(7), IsBlue(0));

        bool IsBlue(int pos) => state.board[pos].owner == ETriadCardOwner.Blue;
    }

    private static TriadCard Card(int id, int up, int down, int sides) =>
        new(id, ETriadCardRarity.Common, ETriadCardType.None, up, down, sides, sides, 0, 0);
}
#endif
