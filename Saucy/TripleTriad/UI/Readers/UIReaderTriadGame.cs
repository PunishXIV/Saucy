using Dalamud.Memory;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
using System.Collections.Generic;
namespace Saucy.TripleTriad.UI;

public class UIReaderTriadGame : IUIReader
{
    public enum Status
    {
        NoErrors,
        AddonNotFound,
        AddonNotVisible,
        PvPMatch,
        FailedToReadMove,
        FailedToReadRules,
        FailedToReadRedPlayer,
        FailedToReadCards
    }

    private nint addonPtr;

    public UIStateTriadGame? currentState;
    public Status status = Status.AddonNotFound;
    public bool HasErrors => status >= Status.FailedToReadMove;
    public bool IsVisible => status is not Status.AddonNotFound and not Status.AddonNotVisible;

    public string GetAddonName() => "TripleTriad";

    public void OnAddonLost()
    {
        SetStatus(Status.AddonNotFound);
        SetCurrentState(null);
        addonPtr = nint.Zero;
    }

    public void OnAddonShown(nint addonPtr)
    {
        this.addonPtr = addonPtr;
        TriadMgpTracker.SnapshotAtMatchStart();
    }

    public unsafe void OnAddonUpdate(nint addonPtr)
    {
        this.addonPtr = addonPtr;
        var addon = (AddonTripleTriad*)addonPtr;
        if (addon is null)
        {
            return;
        }

        var newState = BuildState(addon);
        SetCurrentState(newState);

        if (newState.isPvP)
        {
            SetStatus(Status.PvPMatch);
        }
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

        addonPtr = (nint)addon;
        SyncCurrentFromAddon((nint)addon);
    }

    private unsafe UIStateTriadGame BuildState(AddonTripleTriad* addon)
    {
        status = Status.NoErrors;
        var newState = new UIStateTriadGame
        {
            isPlayerTurn = TriadTurnState.ReadIsPlayerTurn(&addon->AtkUnitBase), move = (byte)addon->TurnState, animationPending = TriadTurnState.IsAnimationPending(addon)
        };

        var nodeArrL0 = GUINodeUtils.GetImmediateChildNodes(addon->AtkUnitBase.RootNode);
        newState.redPlayerDesc = GetUIDescriptionRedPlayer(nodeArrL0);
        if (newState.redPlayerDesc.Count == 0)
        {
            newState.redPlayerDesc = CollectVisibleNpcCandidateText(addon->AtkUnitBase.RootNode);
        }
        newState.rules = ReadRules(&addon->AtkUnitBase);
        newState.isPvP = GetUIStatePvP(nodeArrL0) && newState.redPlayerDesc.Count == 0;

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
        newState.forcedSlot = TriadTurnState.ReadForcedSlot(&addon->AtkUnitBase);
        return newState;
    }

    private const int FirstRuleAtkValueIndex = 6;

    private const int AgentRuleIdsOffset = 128;

    private static unsafe List<string> ReadRules(AtkUnitBase* unit)
    {
        var rules = new List<string>();
        var agent = AgentModule.Instance()->GetAgentByInternalId(AgentId.TripleTriad);
        if (agent != null)
        {
            for (var idx = 0; idx < 4; idx++)
            {
                if (Data.GameDataLoader.FindRuleByRowId(((byte*)agent)[AgentRuleIdsOffset + idx]) is { } rule)
                {
                    rules.Add(rule.GetCodeName());
                }
            }

            return rules;
        }

        for (var idx = 0; idx < 4 && FirstRuleAtkValueIndex + idx < unit->AtkValuesCount; idx++)
        {
            var value = unit->AtkValues[FirstRuleAtkValueIndex + idx];
            if (value.Type is AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString && value.String.Value != null)
            {
                var rule = MemoryHelper.ReadSeStringNullTerminated((nint)value.String.Value).TextValue;
                if (!string.IsNullOrEmpty(rule))
                {
                    rules.Add(rule);
                }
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

    private unsafe List<string> GetUIDescriptionRedPlayer(AtkResNode*[]? level0)
    {
        var listRedDesc = new List<string>();

        var nodeName0 = GUINodeUtils.PickNode(level0, 6, 12);
        var nodeArrNameL1 = GUINodeUtils.GetImmediateChildNodes(nodeName0);
        var nodeNameL1 = GUINodeUtils.PickNode(nodeArrNameL1, 0, 5);
        var nodeArrNameL2 = GUINodeUtils.GetAllChildNodes(nodeNameL1);
        var numParsed = 0;
        if (nodeArrNameL2 is not null)
        {
            foreach (var testNode in nodeArrNameL2)
            {
                if (!GUINodeUtils.IsNodeVisible(testNode))
                {
                    continue;
                }

                numParsed++;
                var text = GUINodeUtils.GetNodeText(testNode);
                if (!string.IsNullOrEmpty(text))
                {
                    listRedDesc.Add(text);
                }
            }
        }

        return listRedDesc;
    }

    private unsafe List<string> CollectVisibleNpcCandidateText(AtkResNode* rootNode)
    {
        var candidates = new List<string>();
        CollectVisibleTextNodes(rootNode, candidates);
        return candidates;
    }

    private static unsafe void CollectVisibleTextNodes(AtkResNode* node, List<string> output, int depth = 0)
    {
        if (node is null || depth > 24 || !node->IsVisible())
        {
            return;
        }

        if ((int)node->Type == (int)NodeType.Text)
        {
            var text = GUINodeUtils.GetNodeText(node)?.Trim();
            if (!string.IsNullOrEmpty(text) && text.Length >= 3)
            {
                output.Add(text);
            }
        }

        foreach (var child in GUINodeUtils.GetImmediateChildNodes(node) ?? [])
        {
            CollectVisibleTextNodes(child, output, depth + 1);
        }
    }

    private unsafe bool GetUIStatePvP(AtkResNode*[]? level0)
    {
        var nodePvPButton = GUINodeUtils.PickNode(level0, 11, 12);
        return GUINodeUtils.IsNodeVisible(nodePvPButton);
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
