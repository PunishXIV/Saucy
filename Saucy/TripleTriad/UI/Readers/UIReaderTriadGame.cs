using FFXIVClientStructs.FFXIV.Client.UI;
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
        newState.rules = GetUIDescriptionRules(nodeArrL0);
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

        LogClientCards(newState);
        return newState;
    }

    private const int TripleTriadNumberArray = 79;
    private static string lastClientCardsLog = string.Empty;

    // shortcut: log-only comparison of NumberArray 79 card ids with the texture-path parse, until a live match shows they agree.
    private static unsafe void LogClientCards(UIStateTriadGame state)
    {
        var data = AtkStage.Instance()->GetNumberArrayData((NumberArrayType)TripleTriadNumberArray);
        if (data == null || data->AtkArrayData.Size < 1 + 6 * 19)
        {
            return;
        }

        var parts = new List<string>();
        for (var slot = 0; slot < 19; slot++)
        {
            var card = slot < 5 ? state.blueDeck[slot] : slot < 10 ? state.redDeck[slot - 5] : state.board[slot - 10];
            var values = data->IntArray + 1 + 6 * slot;
            var sides = (uint)values[3];
            var parsedId = card.isPresent ? TriadCardDB.Get().FindByTexture(card.texturePath ?? string.Empty)?.Id ?? -1 : -2;
            var clientId = values[1] & 0xFFFF;
            var mismatch = card.isPresent && !card.IsHidden && parsedId != clientId ? " MISMATCH" : string.Empty;
            parts.Add($"{(slot < 5 ? "b" : slot < 10 ? "r" : "x")}{(slot < 10 ? slot % 5 : slot - 10)}: " +
                      $"client id={clientId} own={values[0]} rar={values[2]} type={values[4]} " +
                      $"sides={sides & 0xFF}-{(sides >> 24) & 0xFF}-{(sides >> 8) & 0xFF}-{(sides >> 16) & 0xFF} mod={values[5]} | " +
                      $"saucy id={parsedId} own={card.owner} rar={card.rarity} type={card.type} sides={card.numU}-{card.numL}-{card.numD}-{card.numR} hidden={card.IsHidden}{mismatch}");
        }

        var line = string.Join("\n  ", parts);
        if (line == lastClientCardsLog)
        {
            return;
        }

        lastClientCardsLog = line;
        PluginLog.Debug($"[TriadCards]\n  {line}");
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

    private unsafe List<string> GetUIDescriptionRules(AtkResNode*[]? level0)
    {
        var listRuleDesc = new List<string>();

        var nodeRule0 = GUINodeUtils.PickNode(level0, 4, 12);
        var nodeArrRule = GUINodeUtils.GetImmediateChildNodes(nodeRule0);
        if (nodeArrRule is { Length: 5 })
        {
            for (var idx = 0; idx < 4; idx++)
            {
                var text = GUINodeUtils.GetNodeText(nodeArrRule[4 - idx]);
                if (!string.IsNullOrEmpty(text))
                {
                    listRuleDesc.Add(text);
                }
            }
        }
        else if (nodeArrRule is not null)
        {
            foreach (var node in nodeArrRule)
            {
                var text = GUINodeUtils.GetNodeText(node);
                if (!string.IsNullOrEmpty(text))
                {
                    listRuleDesc.Add(text);
                }
            }
        }

        return listRuleDesc;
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
