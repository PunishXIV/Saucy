using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
namespace Saucy.Framework.UI;

public class UIStateCuffResults
{
    public bool isBruising;
    public bool isBrutal;
    public bool isPunishing;
    public int numMGP = -1;
}

public class UIStateLimbResults
{
    public int numMGP = -1;
}

public class UIStateMinerResults
{
    public int numMGP = -1;
}

public class UIReaderGamesResults : IUIReader
{
    private const int MgpValueIndex = 1;

    private bool needsNotify;
    public Action<UIStateCuffResults>? OnCuffUpdated;
    public Action<UIStateLimbResults>? OnLimbUpdated;
    public Action<UIStateMinerResults>? OnMinerUpdated;
    internal Action<GoldSaucerArcadeMachine, int>? OnMachineUpdated;

    public bool HasResultsUI { get; private set; }

    public string GetAddonName() => "GoldSaucerReward";

    public void OnAddonLost()
    {
        foreach (var machine in GoldSaucerArcadeMachineHelper.All)
        {
            ArcadeMachineSession.OnRewardScreenClosed(machine);
        }

        SetIsResultsUI(false);
    }

    public void OnAddonShown(nint addonPtr)
    {
        needsNotify = true;
        if (GoldSaucerArcadeMachineHelper.AnyEnabled())
        {
            SetIsResultsUI(true);
        }

        foreach (var machine in GoldSaucerArcadeMachineHelper.All)
        {
            if (GoldSaucerArcadeMachineHelper.IsEnabled(machine))
            {
                ArcadeMachineSession.OnRewardScreenOpened(machine);
            }
        }
    }

    public unsafe void OnAddonUpdate(nint addonPtr)
    {
        var baseNode = (AtkUnitBase*)addonPtr;
        if (baseNode == null || !needsNotify || baseNode->AtkValuesCount <= MgpValueIndex)
        {
            return;
        }

        if (!GoldSaucerArcadeMachineHelper.AnyEnabled())
        {
            needsNotify = false;
            return;
        }

        needsNotify = false;
        var mgp = baseNode->AtkValues[MgpValueIndex].Int;

        if (GoldSaucerArcadeMachineHelper.IsEnabled(GoldSaucerArcadeMachine.Cuff))
        {
            OnCuffUpdated?.Invoke(new()
            {
                numMGP = mgp,
                isBruising = mgp == 10,
                isPunishing = mgp == 15,
                isBrutal = mgp == 25
            });
        }

        if (GoldSaucerArcadeMachineHelper.IsEnabled(GoldSaucerArcadeMachine.Limb))
        {
            OnLimbUpdated?.Invoke(new() { numMGP = mgp });
        }

        if (GoldSaucerArcadeMachineHelper.IsEnabled(GoldSaucerArcadeMachine.Miner))
        {
            OnMinerUpdated?.Invoke(new() { numMGP = mgp });
        }

        foreach (var machine in new[] { GoldSaucerArcadeMachine.Striker, GoldSaucerArcadeMachine.Toss, GoldSaucerArcadeMachine.Paw })
        {
            if (GoldSaucerArcadeMachineHelper.IsEnabled(machine))
            {
                OnMachineUpdated?.Invoke(machine, mgp);
            }
        }
    }

    public void SetIsResultsUI(bool value)
    {
        HasResultsUI = value;
        if (value)
        {
            return;
        }

        foreach (var machine in GoldSaucerArcadeMachineHelper.All)
        {
            ArcadeMachineSession.OnRewardScreenClosed(machine);
            if (GoldSaucerArcadeMachineHelper.IsEnabled(machine))
            {
                ArcadeMachineSession.ClearInteractPending(machine);
            }
        }
    }
}
