using ECommons.Automation;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
namespace Saucy.TripleTriad;

internal static unsafe class TriadBoardAutomation
{
    private const int RedStyleValueIndex = 3;
    private const int PlayerStyle = 3;

    private static bool boardActiveForSnapshot;
    private static bool placingCard;

    public static bool Tick()
    {
        if (!TriadUiState.IsBoardVisible())
        {
            boardActiveForSnapshot = false;
            placingCard = false;
            return false;
        }

        if (!TriadLocalClientStructs.TryGetBoard(out var triadAddon, false))
        {
            return false;
        }

        if (!boardActiveForSnapshot)
        {
            boardActiveForSnapshot = true;
            TriadRun.ResetForNewMatch();
            TriadRewardDropTracker.SnapshotAtMatchStart();
        }

        uiReaderGame.SyncCurrentFromAddon((nint)triadAddon);

        var state = uiReaderGame.currentState;
        var turnState = (byte)triadAddon->TurnState;
        TriadRun.UpdateGame(state);

        var canPlace = state != null &&
                       TriadTurnState.CanBlueAct(turnState, state.isPlayerTurn) &&
                       !(TriadTurnState.IsBoardPickPhase(turnState) && state.animationPending);

        if (canPlace &&
            TriadRun.hasMove &&
            TriadRun.IsMoveReadyForPlacement(IsAgainstPlayer(&triadAddon->AtkUnitBase)) &&
            TriadRun.moveCardIdx >= 0 &&
            TriadRun.moveBoardIdx >= 0)
        {
            PlaceCard(TriadRun.moveCardIdx, TriadRun.moveBoardIdx);
            return true;
        }

        return false;
    }

    private static bool IsAgainstPlayer(AtkUnitBase* board) =>
        board->AtkValuesCount > RedStyleValueIndex && board->AtkValues[RedStyleValueIndex].Int == PlayerStyle;

    private static void PlaceCard(int which, int slot)
    {
        if (placingCard)
        {
            return;
        }

        placingCard = true;
        try
        {
            if (!TriadLocalClientStructs.TryGetBoard(out var addon, false))
            {
                return;
            }

            Callback.Fire(&addon->AtkUnitBase, true, 14, (uint)slot + ((uint)which << 16));
            addon->AtkUnitBase.Update(0);
            addon->TurnState = 0;
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "[TriadBoardAutomation] PlaceCard failed");
        }
        finally
        {
            placingCard = false;
        }
    }
}
