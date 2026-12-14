using Dalamud.Memory;
using ECommons.GameHelpers;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
using System.Collections.Generic;
using System.Linq;
namespace Saucy.TripleTriad.UI;

public class UIReaderTriadGame : IUIReader
{
    public enum Status
    {
        NoErrors,
        AddonNotFound,
        AddonNotVisible,
        FailedToReadMove,
        FailedToReadRules,
        FailedToReadRedPlayer,
        FailedToReadCards
    }

    public UIStateTriadGame? currentState;
    public Status status = Status.AddonNotFound;
    public bool HasErrors => status >= Status.FailedToReadMove;
    public bool IsVisible => status is not Status.AddonNotFound and not Status.AddonNotVisible;

    public string GetAddonName() => "TripleTriad";

    public void OnAddonLost()
    {
        SetStatus(Status.AddonNotFound);
        SetCurrentState(null);
    }

    public void OnAddonShown(nint addonPtr)
    {
        TriadMgpTracker.SnapshotAtMatchStart();
    }

    public unsafe void OnAddonUpdate(nint addonPtr)
    {
        var addon = (AddonTripleTriad*)addonPtr;
        if (addon is null)
        {
            return;
        }

        var newState = BuildState(addon);
        SetCurrentState(newState);
    }

    public unsafe void SyncCurrentFromAddon(nint addonPtr)
    {
        var addon = (AddonTripleTriad*)addonPtr;
        if (addon is null)
        {
            return;
        }

        status = Status.NoErrors;
        currentState = BuildState(addon);
    }

    public unsafe void RefreshFromVisibleAddon()
    {
        if (!TriadLocalClientStructs.TryGetBoard(out var addon))
        {
            return;
        }

        SyncCurrentFromAddon((nint)addon);
    }

    private unsafe UIStateTriadGame BuildState(AddonTripleTriad* addon)
    {
        status = Status.NoErrors;
        var newState = new UIStateTriadGame
        {
            isPlayerTurn = TriadTurnState.ReadIsPlayerTurn(&addon->AtkUnitBase), move = (byte)addon->TurnState, animationPending = TriadTurnState.IsAnimationPending(addon)
        };

        var blueName = ReadText(&addon->AtkUnitBase, BlueNameAtkValueIndex);
        var redName = ReadText(&addon->AtkUnitBase, RedNameAtkValueIndex);
        // Whoever accepts a player's challenge sits red; without the swap the solver plays the opponent's hand.
        var playsRed = redName == Player.Name && blueName != Player.Name;
        var opponentName = playsRed ? blueName : redName;
        newState.redPlayerDesc = string.IsNullOrEmpty(opponentName) ? [] : [opponentName];
        newState.rules = ReadRules(&addon->AtkUnitBase);

        for (var idx = 0; idx < 5; idx++)
        {
            newState.blueDeck[idx] = GetCardData(addon->BlueDeck[idx]);
            newState.redDeck[idx] = GetCardData(addon->RedDeck[idx]);
        }

        for (var idx = 0; idx < 9; idx++)
        {
            newState.board[idx] = GetCardData(addon->Board[idx]);
        }

        ReadCardIds(newState);
#if DEBUG
        LogSeats(&addon->AtkUnitBase, newState);
#endif
        if (playsRed)
        {
            newState.SwapSides();
        }

        newState.forcedSlot = TriadTurnState.ReadForcedSlot(&addon->AtkUnitBase);
        return newState;
    }

    private const int BlueNameAtkValueIndex = 1;
    private const int RedNameAtkValueIndex = 4;
#if DEBUG
    private const int AgentBlueSeatOffset = 64;
    private const int AgentRedSeatOffset = 96;
    private static string lastSeatsLog = string.Empty;

    // shortcut: log-only look at how the game marks NPC vs player seats (title style, seat data), until tournament and challenge matches show it.
    private static unsafe void LogSeats(AtkUnitBase* unit, UIStateTriadGame state)
    {
        var agent = (byte*)AgentModule.Instance()->GetAgentByInternalId(AgentId.TripleTriad);
        if (agent == null || unit->AtkValuesCount < 13)
        {
            return;
        }

        static string Seat(byte* seat) =>
            $"id={*(short*)seat} b16={seat[16]} b17={seat[17]} title={*(int*)(seat + 20)} " +
            $"titleText={(seat[17] != 0 && *(nint*)(seat + 24) != 0 ? MemoryHelper.ReadStringNullTerminated(*(nint*)(seat + 24)) : "-")}";

        var line = $"blue[style={unit->AtkValues[0].Int} {ReadText(unit, 1)} | {Seat(agent + AgentBlueSeatOffset)}] " +
                   $"red[style={unit->AtkValues[3].Int} {ReadText(unit, 4)} | {Seat(agent + AgentRedSeatOffset)}] " +
                   $"director={unit->AtkValues[12].Byte != 0} eventNpc={TriadTargetNpc.FromActiveMatch()?.Name ?? "none"} " +
                   $"blueHand=[{string.Join(",", state.blueDeck.Select(card => card.cardId))}] redHand=[{string.Join(",", state.redDeck.Select(card => card.cardId))}] " +
                   $"boardOwners=[{string.Join(",", state.board.Select(card => card.owner))}] forced={state.forcedSlot}";
        if (line == lastSeatsLog)
        {
            return;
        }

        lastSeatsLog = line;
        PluginLog.Debug($"[TriadSeats] {line}");
    }
#endif

    private const int FirstRuleAtkValueIndex = 6;

    private const int AgentRuleIdsOffset = 128;

    private static unsafe string ReadText(AtkUnitBase* unit, int index)
    {
        if (index >= unit->AtkValuesCount)
        {
            return string.Empty;
        }

        var value = unit->AtkValues[index];
        return value.Type is AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString && value.String.Value != null
            ? MemoryHelper.ReadSeStringNullTerminated((nint)value.String.Value).TextValue
            : string.Empty;
    }

    private static unsafe List<string> ReadRules(AtkUnitBase* unit)
    {
        var rules = new List<string>();
        var agent = AgentModule.Instance()->GetAgentByInternalId(AgentId.TripleTriad);
        if (agent != null)
        {
            for (var idx = 0; idx < 4; idx++)
            {
                if (GameDataLoader.FindRuleByRowId(((byte*)agent)[AgentRuleIdsOffset + idx]) is { } rule)
                {
                    rules.Add(rule.GetCodeName());
                }
            }

            return rules;
        }

        for (var idx = 0; idx < 4 && FirstRuleAtkValueIndex + idx < unit->AtkValuesCount; idx++)
        {
            var rule = ReadText(unit, FirstRuleAtkValueIndex + idx);
            if (!string.IsNullOrEmpty(rule))
            {
                rules.Add(rule);
            }
        }

        return rules;
    }

    private const int TripleTriadNumberArray = 79;

    private static unsafe void ReadCardIds(UIStateTriadGame state)
    {
        var data = AtkStage.Instance()->GetNumberArrayData((NumberArrayType)TripleTriadNumberArray);
        if (data == null || data->AtkArrayData.Size < 1 + 6 * 19)
        {
            return;
        }

        for (var slot = 0; slot < 19; slot++)
        {
            var card = slot < 5 ? state.blueDeck[slot] : slot < 10 ? state.redDeck[slot - 5] : state.board[slot - 10];
            var id = data->IntArray[2 + 6 * slot] & 0xFFFF;
            card.cardId = card.isPresent && !card.IsHidden && id != 0xFFFF ? id : 0;
        }
    }

    public event Action<UIStateTriadGame?>? OnUIStateChanged;

    private void SetStatus(Status newStatus)
    {
        if (status != newStatus)
        {
            status = newStatus;
            if (HasErrors)
            {
                Svc.Log.Error("ui reader error: " + newStatus);
            }
        }
    }

    private void SetCurrentState(UIStateTriadGame? newState)
    {
        var isEmpty = newState == null;
        var wasEmpty = currentState == null;

        if (isEmpty && wasEmpty)
        {
            return;
        }

        var changed = (isEmpty != wasEmpty);
        if (!changed && newState != null && currentState != null)
        {
            changed = !currentState.Equals(newState);
        }

        if (changed)
        {
            currentState = newState;
            OnUIStateChanged?.Invoke(newState);
        }
    }

    private unsafe (string, bool) GetCardTextureData(AddonTripleTriad.TripleTriadCard addonCard)
    {
        var nodeA = GUINodeUtils.PickChildNode(addonCard.CardDropControl, 1, 3);
        var nodeB = GUINodeUtils.PickChildNode(nodeA, 0, 2);
        var nodeC = GUINodeUtils.PickChildNode(nodeB, 3, 21);
        var texPath = GUINodeUtils.GetNodeTexturePath(nodeC);

        var isLocked = nodeB is not null && nodeB->MultiplyRed < 100;
        return (texPath ?? "", isLocked);
    }

    private UIStateTriadCard GetCardData(AddonTripleTriad.TripleTriadCard addonCard)
    {
        var resultOb = new UIStateTriadCard();
        if (addonCard.HasCard)
        {
            resultOb.isPresent = true;
            resultOb.owner = (byte)addonCard.CardOwner;

            var isKnown = (addonCard.NumSideU != 0);
            if (isKnown)
            {
                resultOb.numU = addonCard.NumSideU;
                resultOb.numL = addonCard.NumSideL;
                resultOb.numD = addonCard.NumSideD;
                resultOb.numR = addonCard.NumSideR;
                resultOb.rarity = addonCard.CardRarity;
                resultOb.type = (byte)addonCard.CardType;

                (resultOb.texturePath, resultOb.isLocked) = GetCardTextureData(addonCard);
            }
        }

        return resultOb;
    }
}
