using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
namespace Saucy.TripleTriad.UI;

public class UIReaderTriadResults : IUIReader
{
    private const int ExpandedRootChildCount = 10;
    private const int ResultFlagsIndex = 9;
    private const int MgpValueIndex = 7;
    private const int CardItemIdValueIndex = 9;
    private const int ResultNotifyFallbackFrames = 90;

    private UIStateTriadResults cachedState = new();
    private int framesSinceShown;

    public Action<UIStateTriadResults>? OnUpdated;

    public bool HasPendingNotify { get; private set; }

    public string GetAddonName() => "TripleTriadResult";

    public void OnAddonLost()
    {
        if (HasPendingNotify && (cachedState.isDraw || cachedState.isLose || cachedState.isWin))
        {
            PublishResult();
        }

        HasPendingNotify = false;
        framesSinceShown = 0;
        TriadMgpTracker.Reset();
        TriadRematchAutomation.ResetResultMatchRecording();
    }

    public void OnAddonShown(nint addonPtr)
    {
        HasPendingNotify = true;
        framesSinceShown = 0;
        cachedState = new();
    }

    public unsafe void OnAddonUpdate(nint addonPtr)
    {
        var addon = (AddonTripleTriadResult*)addonPtr;
        if (addon is null || !HasPendingNotify)
        {
            return;
        }

        framesSinceShown++;
        RefreshCachedState(addon);

        var ready = IsResultReadyToNotify(addon);
        if (!ready && framesSinceShown >= ResultNotifyFallbackFrames)
        {
            ready = true;
        }

        if (ready)
        {
            PublishResult();
        }
    }

    public unsafe void ForceNotifyFromFallback(nint addonPtr = default)
    {
        AddonTripleTriadResult* addon;
        if (addonPtr != nint.Zero)
        {
            addon = (AddonTripleTriadResult*)addonPtr;
        }
        else if (!TriadLocalClientStructs.TryGetResult(out addon))
        {
            return;
        }

        RefreshCachedState(addon);
        PublishResult();
    }

    private unsafe void RefreshCachedState(AddonTripleTriadResult* addon)
    {
        ReadResult(addon, cachedState);
        if (addon->AtkUnitBase.AtkValuesCount <= CardItemIdValueIndex)
        {
            return;
        }

        var values = addon->AtkUnitBase.AtkValues;
        var mgp = (int)values[MgpValueIndex].UInt;
        cachedState.numMGP = mgp > 0 ? mgp : -1;
        cachedState.cardItemId = values[CardItemIdValueIndex].UInt;
    }

    private void PublishResult()
    {
        if (cachedState.numMGP < 0 &&
            cachedState.isWin &&
            TriadMgpTracker.TryConsumeWinReward(out var inventoryMgp))
        {
            cachedState.numMGP = inventoryMgp;
        }

        if (cachedState.numMGP < 0)
        {
            cachedState.numMGP = 0;
        }

        HasPendingNotify = false;
        framesSinceShown = 0;
        OnUpdated?.Invoke(cachedState);
    }

    private unsafe bool IsResultReadyToNotify(AddonTripleTriadResult* addon)
    {
        if (!cachedState.isDraw && !cachedState.isLose && !cachedState.isWin)
        {
            return false;
        }

        if (cachedState.numMGP < 0)
        {
            return false;
        }

        return TriadRematchAutomation.IsResultReady(&addon->AtkUnitBase);
    }

    private static unsafe void ReadResult(AddonTripleTriadResult* addon, UIStateTriadResults state)
    {
        state.isDraw = false;
        state.isLose = false;
        state.isWin = false;
        state.numMGP = -1;

        var baseNode = &addon->AtkUnitBase;
        var nodeArrL0 = GUINodeUtils.GetImmediateChildNodes(baseNode->RootNode);
        if (nodeArrL0 is null)
        {
            return;
        }

        if (!TryReadResultFlags(nodeArrL0, ResultFlagsIndex, ExpandedRootChildCount, state))
        {
            foreach (var node in nodeArrL0)
            {
                if (TryReadResultFlags(GUINodeUtils.GetImmediateChildNodes(node), state))
                {
                    break;
                }
            }
        }
    }

    private static unsafe bool TryReadResultFlags(AtkResNode*[]? nodes, int nodeIdx, int expectedNumNodes, UIStateTriadResults state)
    {
        if (nodes is null)
        {
            return false;
        }

        return TryReadResultFlags(GUINodeUtils.PickNode(nodes, nodeIdx, expectedNumNodes), state);
    }

    private static unsafe bool TryReadResultFlags(AtkResNode* nodeResult, UIStateTriadResults state) =>
        nodeResult is not null && TryReadResultFlags(GUINodeUtils.GetImmediateChildNodes(nodeResult), state);

    private static unsafe bool TryReadResultFlags(AtkResNode*[]? nodeArrResult0, UIStateTriadResults state, int expectedLength = 3)
    {
        if (nodeArrResult0 is not { Length: var length } || length != expectedLength)
        {
            return false;
        }

        state.isDraw = GUINodeUtils.IsNodeVisible(nodeArrResult0[0]);
        state.isLose = GUINodeUtils.IsNodeVisible(nodeArrResult0[1]);
        state.isWin = GUINodeUtils.IsNodeVisible(nodeArrResult0[2]);
        return state.isDraw || state.isLose || state.isWin;
    }
}

public class UIStateTriadResults
{
    public uint cardItemId;
    public bool isDraw;
    public bool isLose;
    public bool isWin;
    public int numMGP;
}
