using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
namespace Saucy.TripleTriad.UI;

public class UIReaderTriadResults : IUIReader
{
    private const int OutcomeValueIndex = 1;
    private const int MgpValueIndex = 7;
    private const int CardItemIdValueIndex = 9;
    private const int ResultNotifyFallbackFrames = 90;

    private UIStateTriadResults cachedState = new();
    private int framesSinceShown;

    public Action<UIStateTriadResults>? OnUpdated;

    public bool HasPendingNotify { get; private set; }

    public string GetAddonName() => "TripleTriadResult";

    public static unsafe bool IsWin(AtkUnitBase* result) =>
        result->AtkValuesCount > OutcomeValueIndex && result->AtkValues[OutcomeValueIndex].Int == 0;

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
        if (addon->AtkUnitBase.AtkValuesCount <= CardItemIdValueIndex)
        {
            return;
        }

        var values = addon->AtkUnitBase.AtkValues;
        var outcome = values[OutcomeValueIndex].Int;
        cachedState.isWin = outcome == 0;
        cachedState.isLose = outcome == 1;
        cachedState.isDraw = outcome == 2;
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

        if (cachedState.numMGP < 0 && cachedState.isWin)
        {
            return false;
        }

        return TriadRematchAutomation.IsResultReady(&addon->AtkUnitBase);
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
