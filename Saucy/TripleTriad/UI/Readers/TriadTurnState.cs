using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
namespace Saucy.TripleTriad.UI;

internal static class TriadTurnState
{
    public const int PlayerTurnAtkValueIndex = 23;
    private const int AnimationPendingOffset = 0xF48;

    public static unsafe bool ReadIsPlayerTurn(AtkUnitBase* unit)
    {
        if (unit is null || unit->AtkValuesCount <= PlayerTurnAtkValueIndex)
        {
            return false;
        }

        ref var value = ref unit->AtkValues[PlayerTurnAtkValueIndex];
        return value.Type == AtkValueType.Int && value.Int == 1;
    }

    public static unsafe bool IsAnimationPending(AddonTripleTriad* addon) => ((byte*)addon)[AnimationPendingOffset] != 0;

    public static bool IsBoardPickPhase(byte turnState) => turnState == (byte)TurnState.NormalMove;

    public static bool IsForcedCardPickPhase(byte turnState) => turnState == (byte)TurnState.MaskedMove;

    public static bool CanBlueAct(byte turnState, bool isPlayerTurn) =>
        IsForcedCardPickPhase(turnState) ||
        (IsBoardPickPhase(turnState) && isPlayerTurn);
}
