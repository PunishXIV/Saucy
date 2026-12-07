using Saucy.Resources.Optimizer;
using ECommons.Automation.UIInput;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
namespace Saucy.TripleTriad;

internal static unsafe partial class TriadDeckSelectAutomation
{
    private static bool TryClickSelectButton(AtkUnitBase* addon, uint buttonId)
    {
        var button = addon->GetComponentButtonById(buttonId);
        if (button is null || !button->IsEnabled || button->AtkResNode is null || !button->AtkResNode->IsVisible())
        {
            return false;
        }

        try
        {
            button->ClickAddonButton(addon);
            addon->Update(0);
            return true;
        }
        catch (Exception ex)
        {
            Svc.Log.Verbose(ex, "[TriadAutomator] Deck select button {0} click failed", buttonId);
            return false;
        }
    }

    private static bool TrySelectPreferredProfileDeck(AtkUnitBase* addon)
    {
        if (!C.UseSimmedDeck || !TriadRun.TryResolveAutoPickProfileDeckId(out var profileDeckId))
        {
            return false;
        }

        if (!TriadRun.TryResolveDeckListIndex(profileDeckId, out var listIndex))
        {
            return false;
        }

        PrintAttemptMessage(profileDeckId, listIndex);
        pendingProfileDeckId = profileDeckId;
        pendingDeckIndex = listIndex;
        pendingSelectMethod = 0;
        awaitingConfirm = true;
        TryApplyDeckSelection(addon, profileDeckId, listIndex, 0);
        return true;
    }

    private static bool TrySelectVisibleSaucyDeck(AtkUnitBase* addon)
    {
        var expectedName = TriadRun.GetExpectedSaucyDeckName();
        var npcName = TriadRun.preGameNpc?.Name ?? string.Empty;
        for (var idx = 0; idx < uiReaderPrep.cachedState.decks.Count; idx++)
        {
            var deck = uiReaderPrep.cachedState.decks[idx];
            if (string.IsNullOrWhiteSpace(deck.name))
            {
                continue;
            }

            var isSaucyDeck = deck.name.Contains("(Sa", StringComparison.OrdinalIgnoreCase);
            if (!isSaucyDeck)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(expectedName) &&
                !TriadDeckNameHelper.RowMatchesNpc(deck.name, expectedName, npcName))
            {
                continue;
            }

            TriadDeckLog.Print(LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.SelectingX), deck.name));
            var profileDeckId = TriadRun.HasOptimizedDeckApplied
                ? TriadRun.OptimizedDeckSlotId
                : deck.id;
            pendingProfileDeckId = profileDeckId;
            pendingDeckIndex = idx;
            pendingSelectMethod = 0;
            awaitingConfirm = true;
            TryApplyDeckSelection(addon, profileDeckId, idx, 0);
            return true;
        }

        return false;
    }

    private static void TryApplyDeckSelection(AtkUnitBase* addon, int profileDeckId, int listIndex, int method)
    {
        var selectionClosed = false;
        switch (method)
        {
            case 0:
                selectionClosed = TryFireDeckSelectConfirmCallback(addon, profileDeckId);
                break;
            case 1:
            case 2:
            case 3:
                TryFireDeckCallback(addon, profileDeckId);
                break;
            case 4:
                selectionClosed = TryClickConfirmButton(addon);
                break;
        }

        addon->Update(0);

        if (!selectionClosed && method < 4)
        {
            TryClickConfirmButton(addon);
            addon->Update(0);
        }

        if (IsSelectionComplete())
        {
            confirmedThisScreen = true;
            if (!TriadUiState.IsBoardVisible() || IsBoardHandsPopulated())
            {
                ClearPending();
            }
        }
    }

    private static void ClearPending()
    {
        pendingDeckIndex = -1;
        pendingProfileDeckId = -1;
        pendingSelectMethod = 0;
        awaitingConfirm = false;
    }

    private static bool TryClickConfirmButton(AtkUnitBase* addon)
    {
        foreach (var buttonId in DeckSelectConfirmButtonIds)
        {
            if (TryClickSelectButton(addon, buttonId))
            {
                return true;
            }
        }

        var deckValue = pendingProfileDeckId >= 0 ? pendingProfileDeckId : pendingDeckIndex;
        return deckValue >= 0 && TryFireDeckSelectConfirmCallback(addon, deckValue);
    }

    private static void PrintAttemptMessage(int deck, int listIndex)
    {
        LocText message;
        if (attemptCount > 0 || AttemptedDeckIndices.Count > 0)
        {
            message = LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.RetryingWithDeckX), deck + 1);
        }
        else if (C.UseSimmedDeck && TriadRun.HasOptimizedDeckApplied)
        {
            var deckName = TriadRun.GetProfileDeckName(deck);
            if (string.IsNullOrWhiteSpace(deckName))
            {
                deckName = TriadRun.GetExpectedSaucyDeckName();
            }

            message = !string.IsNullOrWhiteSpace(deckName)
                ? LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.SelectingXSlotX), deckName, deck + 1)
                : LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.SelectingOptimizedDeckX), deck + 1);
        }
        else
        {
            var deckName = TriadRun.GetProfileDeckName(deck);
            if (string.IsNullOrWhiteSpace(deckName) &&
                listIndex >= 0 && listIndex < uiReaderPrep.cachedState.decks.Count)
            {
                deckName = uiReaderPrep.cachedState.decks[listIndex].name;
            }

            message = !string.IsNullOrWhiteSpace(deckName)
                ? LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.SelectingX), deckName)
                : LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.SelectingDeckX), deck + 1);
        }

        if (C.UseSimmedDeck)
        {
            TriadDeckLog.Print(message);
        }
        else
        {
            Svc.Log.Verbose(message.English);
        }
    }
}
