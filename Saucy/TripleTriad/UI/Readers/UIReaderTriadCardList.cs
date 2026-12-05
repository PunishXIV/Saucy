using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Saucy.Framework;
using System;
namespace Saucy.TripleTriad.UI;

public unsafe class UIReaderTriadCardList : IUIReader
{
    public enum Status
    {
        NoErrors,
        AddonNotFound,
        AddonNotVisible,
        NodesNotReady
    }

    // ClientStructs' SelectedCardIndex is a different field; using it always selects the first card.
    private const int SelectedCellOffset = 0x534;
    private const int FirstCardIdValueIndex = 14;
    private const int CardCellValueCount = 17;

    private nint cachedAddonAgentPtr;
    private bool inAddonUpdate;

    public UIStateTriadCardList cachedState = new();
    public Action<UIStateTriadCardList>? OnUIStateChanged;
    public Action<bool>? OnVisibilityChanged;
    private int pendingNavAttempts;
    private int pendingNavCardId;
    private int pendingNavCell = -1;
    private int pendingNavClickCooldown;
    private int pendingNavGraceFrames;
    private int pendingNavPage = -1;
    private bool pendingNavSawTargetPage;
    private int pendingNavSourceCardId = -1;

    public Status status = Status.AddonNotFound;
    public bool IsVisible => status is not Status.AddonNotFound and not Status.AddonNotVisible;
    public bool IsPendingCardNavigation => pendingNavPage >= 0;

    public string GetAddonName() => "GSInfoCardList";

    public void OnAddonLost()
    {
        cachedAddonAgentPtr = nint.Zero;
        ClearPendingNavigation();
        SetStatus(Status.AddonNotFound);
    }

    public void OnAddonShown(nint addonPtr)
    {
        cachedAddonAgentPtr = (addonPtr != nint.Zero) ? Svc.GameGui.FindAgentInterface(addonPtr) : nint.Zero;

        if (cachedAddonAgentPtr == nint.Zero)
        {
            cachedAddonAgentPtr = LoadFailsafeAgent();
#if DEBUG
            Svc.Log.Info($"using agentPtr from failsafe: {(ulong)cachedAddonAgentPtr:X}");
#endif
        }

        if (addonPtr != nint.Zero)
        {
            var addon = (AddonGSInfoCardList*)addonPtr;
            if (addon->AtkUnitBase.RootNode != null)
            {
                (cachedState.screenPos, cachedState.screenSize) =
                    GUINodeUtils.GetNodePosAndSize(addon->AtkUnitBase.RootNode);
            }

            SetStatus(Status.NodesNotReady);
        }
    }

    public void OnAddonUpdate(nint addonPtr)
    {
        if (inAddonUpdate)
        {
            return;
        }

        inAddonUpdate = true;
        try
        {
            OnAddonUpdateCore(addonPtr);
        }
        finally
        {
            inAddonUpdate = false;
        }
    }

    private void OnAddonUpdateCore(nint addonPtr)
    {
        var addon = (AddonGSInfoCardList*)addonPtr;
        (cachedState.screenPos, cachedState.screenSize) = GUINodeUtils.GetNodePosAndSize(addon->AtkUnitBase.RootNode);

        var descNode = addon->SelectedCardDescription;
        if (descNode == null)
        {
            SetStatus(Status.NodesNotReady);
            return;
        }

        (cachedState.descriptionPos, cachedState.descriptionSize) =
            GUINodeUtils.GetNodePosAndSize(&descNode->AtkResNode);

        var newPageIndex = (byte)addon->SelectedPage;
        var newCardIndex = (byte)ReadSelectedCell(addon);
        var newFilterMode = ToCollectionFilter(CardListFilterMode.All);

        AgentGoldSaucer* agent = null;
        if (cachedAddonAgentPtr != nint.Zero)
        {
            agent = (AgentGoldSaucer*)cachedAddonAgentPtr;
            newFilterMode = ToCollectionFilter(agent->CardListFilterMode);
        }

        var gameSelectedCardId = ReadSelectedCardId(addon);
        var selectedCardId = gameSelectedCardId;

        if (pendingNavPage >= 0 && pendingNavCardId > 0)
        {
            if (pendingNavGraceFrames > 0)
            {
                pendingNavGraceFrames--;
            }

            var atPendingCell = newPageIndex == pendingNavPage && newCardIndex == pendingNavCell;

            if (newPageIndex == pendingNavPage && gameSelectedCardId == pendingNavCardId)
            {
                ClearPendingNavigation();
            }
            else if (gameSelectedCardId == pendingNavSourceCardId && !atPendingCell)
            {
                selectedCardId = pendingNavCardId;
            }
        }

        var selectionChanged = cachedState.pageIndex != newPageIndex ||
                               cachedState.cardIndex != newCardIndex ||
                               cachedState.filterMode != newFilterMode ||
                               cachedState.selectedCardId != selectedCardId;

        cachedState.pageIndex = newPageIndex;
        cachedState.cardIndex = newCardIndex;
        cachedState.filterMode = newFilterMode;
        cachedState.isDeckEditMode = IsDeckEditScreenOpen();
        cachedState.selectedCardId = selectedCardId;

        if (selectionChanged)
        {
            OnUIStateChanged?.Invoke(cachedState);
        }

        TickPendingCardNavigation(addonPtr);

        SetStatus(Status.NoErrors);
    }

    public void RefreshLiveSelectionState()
    {
        var addonPtr = ResolveAddonPtr();
        if (addonPtr != nint.Zero)
        {
            OnAddonUpdate(addonPtr);
        }
    }

    public TriadCard? ResolveSelectedCard() =>
        cachedState.selectedCardId > 0 ? TriadCardDB.Get().FindById(cachedState.selectedCardId) : null;

    public bool SetPageAndGridView(int pageIndex, int cellIndex, int cardId = 0)
    {
        var addonPtr = ResolveAddonPtr();
        OnAddonShown(addonPtr);

        if (addonPtr == nint.Zero || cachedAddonAgentPtr == nint.Zero)
        {
            return false;
        }

        var addon = (AddonGSInfoCardList*)addonPtr;
        var agent = (AgentGoldSaucer*)cachedAddonAgentPtr;
        pendingNavSourceCardId = ReadSelectedCardId(addon);

        pendingNavCardId = cardId;
        pendingNavAttempts = 180;
        pendingNavClickCooldown = 0;
        pendingNavGraceFrames = 5;

        if (pageIndex < 0 || pageIndex >= GameCardDB.MaxGridPages || cellIndex < 0 || cellIndex >= GameCardDB.MaxGridCells)
        {
            pendingNavPage = -1;
            pendingNavCell = -1;
            if (cardId > 0)
            {
                cachedState.selectedCardId = cardId;
                OnUIStateChanged?.Invoke(cachedState);
            }

            return false;
        }

        pendingNavPage = pageIndex;
        pendingNavCell = cellIndex;
        pendingNavSawTargetPage = false;
        agent->EditDeckSelectedPage = pageIndex;
        addon->RequestedPage = pageIndex;

        if (cardId > 0)
        {
            cachedState.selectedCardId = cardId;
        }

        OnUIStateChanged?.Invoke(cachedState);

        TickPendingCardNavigation(addonPtr);
        return true;
    }

    private void ClearPendingNavigation()
    {
        pendingNavPage = -1;
        pendingNavCell = -1;
        pendingNavCardId = 0;
        pendingNavAttempts = 0;
        pendingNavClickCooldown = 0;
        pendingNavGraceFrames = 0;
        pendingNavSawTargetPage = false;
        pendingNavSourceCardId = -1;
    }

    private void TickPendingCardNavigation(nint addonPtr)
    {
        if (pendingNavPage < 0 || addonPtr == nint.Zero)
        {
            return;
        }

        var addon = (AddonGSInfoCardList*)addonPtr;
        if (--pendingNavAttempts <= 0)
        {
            ClearPendingNavigation();
            return;
        }

        if (cachedAddonAgentPtr != nint.Zero)
        {
            var agent = (AgentGoldSaucer*)cachedAddonAgentPtr;
            agent->EditDeckSelectedPage = pendingNavPage;
            if (cachedState.isDeckEditMode)
            {
                agent->EditDeckSelectedCardIndex = pendingNavCell;
            }
        }

        addon->RequestedPage = pendingNavPage;

        if (addon->SelectedPage != pendingNavPage)
        {
            pendingNavSawTargetPage = false;
            return;
        }

        if (!pendingNavSawTargetPage)
        {
            pendingNavSawTargetPage = true;
            pendingNavGraceFrames = 2;
            return;
        }

        if (pendingNavGraceFrames > 0)
        {
            return;
        }

        if (pendingNavClickCooldown > 0)
        {
            pendingNavClickCooldown--;
            return;
        }

        if (!TryClickCardCell(addonPtr, pendingNavCell))
        {
            return;
        }

        pendingNavClickCooldown = 6;

        if (IsPendingNavigationComplete(addon))
        {
            ClearPendingNavigation();
        }
    }

    private bool IsPendingNavigationComplete(AddonGSInfoCardList* addon)
    {
        if (addon->SelectedPage != pendingNavPage || ReadSelectedCell(addon) != pendingNavCell)
        {
            return false;
        }

        return pendingNavCardId <= 0 || ReadSelectedCardId(addon) == pendingNavCardId;
    }

    private static int ReadSelectedCell(AddonGSInfoCardList* addon) =>
        SanitizeCellIndex(*(int*)((byte*)addon + SelectedCellOffset));

    private static int ReadSelectedCardId(AddonGSInfoCardList* addon)
    {
        var valueIndex = (CardCellValueCount * ReadSelectedCell(addon)) + FirstCardIdValueIndex;
        return valueIndex < addon->AtkUnitBase.AtkValuesCount ? addon->AtkUnitBase.AtkValues[valueIndex].Int : -1;
    }

    private static nint ResolveAddonPtr()
    {
        for (var i = 0; i < 8; i++)
        {
            var handle = Svc.GameGui.GetAddonByName("GSInfoCardList", i);
            if (handle.Address != nint.Zero)
            {
                return handle.Address;
            }
        }

        return nint.Zero;
    }

    public static nint LoadFailsafeAgent()
    {
        var uiModule = (UIModule*)Svc.GameGui.GetUIModule().Address;
        if (uiModule != null)
        {
            var agentModule = uiModule->GetAgentModule();
            if (agentModule != null)
            {
                var agentPtr = agentModule->GetAgentByInternalId(AgentId.GoldSaucer);
                if (agentPtr != null)
                {
                    return new(agentPtr);
                }
            }
        }

        return nint.Zero;
    }

    private void SetStatus(Status newStatus)
    {
        if (status != newStatus)
        {
            var wasVisible = IsVisible;
            status = newStatus;

            if (wasVisible != IsVisible)
            {
                OnVisibilityChanged?.Invoke(IsVisible);
            }
        }
    }

    private static byte ToCollectionFilter(CardListFilterMode mode) =>
        mode switch
        {
            CardListFilterMode.OwnedOnly => (byte)GameCardCollectionFilter.OnlyOwned,
            CardListFilterMode.MissingOnly => (byte)GameCardCollectionFilter.OnlyMissing,
            var _ => (byte)GameCardCollectionFilter.All
        };

    private static bool IsDeckEditScreenOpen()
    {
        for (var idx = 0; idx < 8; idx++)
        {
            if (Svc.GameGui.GetAddonByName("GSInfoCardDeck", idx) != nint.Zero)
            {
                return true;
            }
        }

        return false;
    }

    private static int SanitizeCellIndex(int cellIndex) =>
        cellIndex is >= 0 and < 30 ? cellIndex : 0;

    private static bool TryClickCardCell(nint addonPtr, int cellIndex)
    {
        if (addonPtr == nint.Zero || cellIndex < 0 || cellIndex >= 30)
        {
            return false;
        }

        var addon = (AddonGSInfoCardList*)addonPtr;
        return AddonButton.TryClick(&addon->AtkUnitBase, addon->CardButtons[cellIndex], false);
    }
}
