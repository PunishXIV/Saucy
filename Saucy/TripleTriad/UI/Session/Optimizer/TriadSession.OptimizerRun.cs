using Saucy.IPC;
using Saucy.Resources.Chat;
using Saucy.Resources.Optimizer;
using System;
using System.Collections.Generic;
using System.Linq;
namespace Saucy.TripleTriad.UI;

public partial class TriadSession
{
    private static LocText FormatOptimizerTimedOutFallbackMessage() =>
        LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.DeckOptimizerTimedOutAfterXMinUsingBestDeckFoundSoFar),
            Math.Clamp(C.DeckOptimizerTimeoutMinutes, 1, 15));

    private static LocText FormatOptimizerAbortedFallbackMessage() =>
        LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.DeckOptimizerAbortedUsingBestDeckFoundSoFar));

    public void CancelDeckOptimizerJob(bool userCancelled = true, bool markTimedOut = false) =>
        TriadDeckOptimizerJobs.CancelActive(userCancelled, markTimedOut || userCancelled);

    private void StartDeckOptimizer(
        TriadNpc? npc,
        List<TriadGameModifier> regionMods,
        bool premadeRequest = false,
        bool forceRebuild = false,
        bool navigationRequest = false)
    {
        if (npc is null)
        {
            return;
        }

        if (!premadeRequest &&
            !forceRebuild &&
            IsOptimizedDeckAppliedForSession(npc, regionMods) &&
            (TriadUiState.IsPrepDeckSelectVisible() || TriadUiState.IsMatchRegistrationVisible()))
        {
            return;
        }

        // Random tournament rules only show once the match starts, too late to choose a deck for them.
        if (TriadGenericOpponent.HasUnknownDeck(npc) &&
            regionMods.Any(static mod => mod is TriadGameModifierRoulette roulette && roulette.GetResolvedRule() == null))
        {
            return;
        }

        if (!premadeRequest && TriadMapNavigation.TryRejectLockedNpcDuringNavigation(npc))
        {
            return;
        }

        if (!premadeRequest && !ShouldBuildOptimizedDeck())
        {
            return;
        }

        if (!premadeRequest &&
            !forceRebuild &&
            !navigationRequest &&
            ShouldSkipBackgroundOptimizedDeckBuild(npc))
        {
            return;
        }

        if (!premadeRequest &&
            !forceRebuild &&
            !TriadRunSession.NavigationRequiresOptimizedDeckBuild &&
            TriadCardFarmSession.IsModeActive() &&
            C.OnlyUnobtainedCards &&
            GameNpcDB.Get().mapNpcs.TryGetValue(npc.Id, out var farmNpcInfo) &&
            TriadCardFarmSession.HasAllNpcRewardsOwned(farmNpcInfo))
        {
            return;
        }

        var optimizerKey = BuildOptimizerSessionKey(npc, regionMods);

        if (!premadeRequest &&
            !forceRebuild &&
            TriadDeckOptimizerJobs.TryGetActiveForNpc(npc.Id, out var activeJob) &&
            !string.Equals(activeJob.SessionKey, optimizerKey, StringComparison.Ordinal))
        {
            CancelDeckOptimizerJob(userCancelled: true);
        }
        else if (!premadeRequest &&
                 !forceRebuild &&
                 TriadDeckOptimizerJobs.IsRunningForSessionKey(optimizerKey) &&
                 TriadDeckOptimizerJobs.TryGetActivePassIdForNpc(npc.Id, out var activePassId))
        {
            _optimizerPassId = activePassId;
            return;
        }

        if (!premadeRequest &&
            HasOptimizedDeckApplied &&
            optimizerKey == _optimizerSessionKey &&
            !TriadOptimizedDeckCacheValidator.ShouldRebuildDeckForNewCards(optimizerKey, npc.Id))
        {
            return;
        }

        lock (_preGameLock)
        {
            if (forceRebuild)
            {
                PrepareStaleDeckRebuildLocked(npc, optimizerKey);
            }
            else if (!premadeRequest && TrySkipOptimizedDeckRebuildLocked(npc, regionMods))
            {
                return;
            }
            else if (premadeRequest && TrySkipPremadeDeckLocked(npc, regionMods))
            {
                return;
            }
        }

        if (TriadDeckOptimizerJobs.IsRunningForSessionKey(optimizerKey))
        {
            AnnounceOptimizerSkipOnce(
                $"{optimizerKey}:running",
                LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.StillOptimizingDeckForX), npc.Name));
            return;
        }

        if (profileGS == null || profileGS.HasErrors)
        {
            AnnounceOptimizerSkipOnce(
                $"{optimizerKey}:profile",
                LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.ProfileReaderUnavailableOptimizingDeckForXCannotSaveToProfil),
                    npc.Name));
        }

        GameCardDB.Get().Refresh();

        if (PlayerSettingsDB.Get().ownedCards.Count == 0)
        {
            AnnounceOptimizerSkipOnce($"{optimizerKey}:no_cards",
                LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.DeckOptimizerSkippedNoOwnedCardsInCollectionCache)));
            return;
        }

        if (Vnavmesh.ShouldDeferDeckOptimizerWork())
        {
            AnnounceOptimizerSkipOnce($"{optimizerKey}:vnav",
                LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.WaitingForVnavmeshBeforeBuildingDeck)));
            return;
        }

        if (TriadMapNavigation.IsTravelingToNpcTerritory)
        {
            AnnounceOptimizerSkipOnce($"{optimizerKey}:route",
                LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.WaitingForZoneRouteBeforeBuildingDeck)));
            return;
        }

        _lastOptimizerSkipKey = string.Empty;

        PrintOptimizerChat(LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.OptimizingDeckForX), npc.Name));

        var regionModsForOptimizer = BuildRegionModsForOptimizer(npc, regionMods);
        var request = new TriadDeckOptimizerStartRequest(
            optimizerKey,
            npc,
            regionModsForOptimizer,
            UnlockedDeckSlots,
            navigationRequest,
            C.DeckOptimizerTimeoutMinutes);

        if (!TriadDeckOptimizerJobs.TryStart(request, out var passId, out var _))
        {
            return;
        }

        _optimizerTimedOut = false;
        HasOptimizedDeckApplied = false;
        _optimizerTargetDeckId = -1;
        _optimizerSessionKey = optimizerKey;
        _optimizerPassId = passId;
    }

    internal void OnDeckOptimizerJobFinished(TriadDeckOptimizerResult result)
    {
        if (result.PassId != _optimizerPassId)
        {
            return;
        }

        lock (_preGameLock)
        {
            if (result.PassId != _optimizerPassId)
            {
                return;
            }

            if (result.UserCancelled)
            {
                MarkOptimizerPassFailedLocked(result);
                PrintOptimizerChat(LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.DeckOptimizationCancelledForX),
                    result.Npc?.Name ?? ChatStrings.ThisNPC));
                return;
            }

            if (result.Deck != null)
            {
                if (result.TimedOut || result.Aborted)
                {
                    PrintOptimizerChat(result.TimedOut && !TriadGenericOpponent.HasUnknownDeck(result.Npc)
                        ? FormatOptimizerTimedOutFallbackMessage()
                        : FormatOptimizerAbortedFallbackMessage(), true);
                }

                if (result.Npc != null)
                {
                    preGameNpc = result.Npc;
                    lastGameNpc = result.Npc;
                }

                if (TriadUiState.IsBoardVisible() && !result.NavigationRequest)
                {
                    _deferredPostMatchOptimizedDeck = result.Deck;
                    _deferredPostMatchEstWinChance = result.BestEstWinChance;
                    return;
                }

                ApplyOptimizedDeckToProfileLocked(result.Deck, result.BestEstWinChance);
                return;
            }

            if (result.TimedOut || result.Aborted || result.Deck == null)
            {
                if (TryRestartNavigationDeckOptimizer(result))
                {
                    return;
                }

                MarkOptimizerPassFailedLocked(result);
                PrintOptimizerChat(result.TimedOut
                    ? FormatOptimizerTimedOutFallbackMessage()
                    : FormatOptimizerAbortedFallbackMessage(), true);
            }
        }
    }

    private static string BuildOptimizerSessionKey(TriadNpc? npc, List<TriadGameModifier> regionMods) =>
        TriadOptimizerSessionKey.Build(npc, regionMods);

    private static TriadGameModifier[] BuildRegionModsForOptimizer(TriadNpc? npc, List<TriadGameModifier> regionMods) =>
        TriadNpcSimulationRules.BuildRegionMods(npc, regionMods);

    private bool TrySkipOptimizedDeckRebuildLocked(TriadNpc? npc, List<TriadGameModifier> regionMods)
    {
        if (npc is null)
        {
            return false;
        }

        var sessionKey = BuildOptimizerSessionKey(npc, regionMods);
        if (TriadOptimizedDeckCacheValidator.ShouldRebuildDeckForNewCards(sessionKey, npc.Id))
        {
            var newCards = TriadOptimizedDeckCacheValidator.CountNewOwnedCardsSinceBuild(sessionKey, npc.Id);
            PrepareStaleDeckRebuildLocked(npc, sessionKey);
            AnnounceOptimizerSkipOnce(
                $"{sessionKey}:new_cards",
                LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.RebuildingDeckForXXNewCardsSinceLastBuild),
                    npc.Name,
                    newCards));
            return false;
        }

        if (TryAdoptCachedDeckLocked(npc, regionMods, out var cachedMessage) && cachedMessage is not null)
        {
            CancelOptimizerIfRunningAfterSkip();
            var cacheSkipKey = $"{BuildOptimizerSessionKey(npc, regionMods)}:cache";
            AnnounceOptimizerSkipOnce(cacheSkipKey, cachedMessage.Value);
            return true;
        }

        if (TryAdoptExistingSaucyDeckLocked(npc, regionMods))
        {
            CancelOptimizerIfRunningAfterSkip();
            var skipKey = $"{BuildOptimizerSessionKey(npc, regionMods)}:profile";
            AnnounceOptimizerSkipOnce(skipKey, BuildExistingOptimizedDeckMessage(npc));
            return true;
        }

        return false;
    }

    private void CancelOptimizerIfRunningAfterSkip()
    {
        if (!OptimizerInProgress)
        {
            return;
        }

        CancelDeckOptimizerJob(userCancelled: true);
        _optimizerTimedOut = false;
    }

    private bool TrySkipPremadeDeckLocked(TriadNpc npc, List<TriadGameModifier> regionMods)
    {
        var sessionKey = BuildOptimizerSessionKey(npc, regionMods);
        if (TriadOptimizedDeckCacheValidator.ShouldRebuildDeckForNewCards(sessionKey, npc.Id))
        {
            PrepareStaleDeckRebuildLocked(npc, sessionKey);
            return false;
        }

        if (TryAdoptCachedDeckLocked(npc, regionMods, out var cachedMessage) && cachedMessage is not null)
        {
            TriadDeckLog.Print(cachedMessage.Value);
            return true;
        }

        if (!TryAdoptExistingSaucyDeckLocked(npc, regionMods))
        {
            return false;
        }

        TriadDeckLog.Print(BuildExistingOptimizedDeckMessage(npc));
        return true;
    }

    private LocText BuildExistingOptimizedDeckMessage(TriadNpc npc) =>
        LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.UsingExistingOptimizedDeckForXInProfileSlotX),
            npc.Name,
            _optimizerTargetDeckId + 1);

    private bool TrySlotCachedDeckIntoProfileLocked(
        TriadNpc npc,
        List<TriadGameModifier> regionMods,
        out LocText? message)
    {
        message = null;
        if (npc is null)
        {
            return false;
        }

        var sessionKey = BuildOptimizerSessionKey(npc, regionMods);
        if (string.Equals(_cachedDeckSlottedSessionKey, sessionKey, StringComparison.Ordinal))
        {
            return true;
        }

        if (TriadOptimizerSessionKey.ShouldSkipDeckCache(npc, regionMods))
        {
            return false;
        }

        if (TriadOptimizedDeckCacheValidator.ShouldRebuildDeckForNewCards(sessionKey, npc.Id))
        {
            PrepareStaleDeckRebuildLocked(npc, sessionKey);
            return false;
        }

        if (!TriadOptimizedDeckCacheValidator.TryGetUsableEntry(sessionKey, out var entry) || entry is null)
        {
            return false;
        }

        if (!TryApplyOptimizedDeckFromCardsLocked(
            npc,
            regionMods,
            entry.CardIds,
            out var solverDeck,
            out var targetDeckId,
            false) ||
            solverDeck is null)
        {
            TriadOptimizedDeckCacheStore.Remove(sessionKey);
            return false;
        }

        _cachedDeckSlottedSessionKey = sessionKey;
        preGameNpc = npc;
        lastGameNpc = npc;

        var deckName = GetSaucyDeckName(npc);
        preGameDecks[targetDeckId] = new()
        {
            id = targetDeckId, name = deckName, solverDeck = solverDeck
        };
        DebugScreenMemory.UpdatePlayerDeck(solverDeck);

        message = LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.LoadedCachedDeckIntoProfileSlotXForX),
            targetDeckId + 1,
            npc.Name);
        Svc.Log.Info(message.Value.English);
        return true;
    }

    private bool TryAdoptCachedDeckLocked(
        TriadNpc npc,
        List<TriadGameModifier> regionMods,
        out LocText? message)
    {
        message = null;
        if (npc is null || !TrySlotCachedDeckIntoProfileLocked(npc, regionMods, out message))
        {
            return false;
        }

        var sessionKey = BuildOptimizerSessionKey(npc, regionMods);
        var targetDeckId = ResolveOptimizedDeckTargetSlotLocked();
        if (!preGameDecks.TryGetValue(targetDeckId, out var deckData) || deckData?.solverDeck is null)
        {
            return false;
        }

        _optimizerTargetDeckId = targetDeckId;
        HasOptimizedDeckApplied = true;
        preGameBestId = targetDeckId;
        _optimizerSessionKey = sessionKey;
        _optimizerTimedOut = false;
        ClearOptimizerStartBlockLocked();
        ScheduleOptimizedDeckPreviewEval(targetDeckId, deckData.solverDeck, npc, regionMods);

        message ??= LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.UsingCachedDeckForXInProfileSlotX),
            npc.Name,
            targetDeckId + 1);
        Svc.Log.Info(message.Value.English);

        return true;
    }

    private void MarkOptimizerPassFailedLocked(TriadDeckOptimizerResult result)
    {
        _optimizerTimedOut = true;
        var npc = result.Npc ?? preGameNpc;
        if (npc is null)
        {
            return;
        }

        BlockOptimizerStartForSessionLocked(
            BuildOptimizerSessionKey(npc, preGameMods),
            OptimizerStartFailureCooldown);
    }

    private void RecordOptimizedDeckBuiltUtc(TriadNpc npc)
    {
        C.TriadOptimizedDeckBuiltUtcTicksByNpcId[npc.Id] = DateTime.UtcNow.Ticks;
        PruneLegacyOptimizedDeckBuildTimestamps();
        C.Save();
    }

    private static void PruneLegacyOptimizedDeckBuildTimestamps()
    {
        if (C.TriadOptimizedDeckBuiltUtcTicksByNpcId.Count == 0)
        {
            return;
        }

        var cutoffTicks = DateTime.UtcNow.Subtract(OptimizedDeckRebuildCooldown).Ticks;
        var staleNpcIds = C.TriadOptimizedDeckBuiltUtcTicksByNpcId
            .Where(kvp => kvp.Value < cutoffTicks)
            .Select(kvp => kvp.Key)
            .ToList();

        if (staleNpcIds.Count == 0)
        {
            return;
        }

        foreach (var npcId in staleNpcIds)
        {
            C.TriadOptimizedDeckBuiltUtcTicksByNpcId.Remove(npcId);
        }

        C.Save();
    }

    private bool TryAdoptExistingSaucyDeckLocked(TriadNpc npc, List<TriadGameModifier> regionMods)
    {
        // A saved deck for an unknown opponent can be from an earlier match with other rules.
        if (profileGS == null || profileGS.HasErrors || TriadGenericOpponent.HasUnknownDeck(npc))
        {
            return false;
        }

        if (!TryFindSaucyDeckProfileSlot(npc, out var deckIdx))
        {
            return false;
        }

        var profileDeck = GetProfileDeck(deckIdx);
        if (profileDeck == null)
        {
            return false;
        }

        var parseCtx = new GameUIParser();
        var deckData = ParseDeckDataFromProfile(profileDeck, parseCtx);
        if (deckData?.solverDeck == null || deckData.solverDeck.GetDeckState() != ETriadDeckState.Valid)
        {
            return false;
        }

        _optimizerTargetDeckId = deckIdx;
        HasOptimizedDeckApplied = true;
        preGameBestId = deckIdx;
        _optimizerSessionKey = BuildOptimizerSessionKey(npc, regionMods);
        preGameDecks[deckIdx] = deckData;

        DebugScreenMemory.UpdatePlayerDeck(deckData.solverDeck);
        Svc.Log.Info($"[Saucy] Using existing profile deck \"{profileDeck.name}\" in slot {deckIdx + 1}.");
        if (TryExtractCardIdsFromProfileDeck(profileDeck, out var cardIds))
        {
            PersistGeneratedDeckCache(
                npc,
                regionMods,
                cardIds,
                TryGetEstWinChanceForDeck(npc, regionMods, deckIdx));
        }

        ScheduleOptimizedDeckPreviewEval(deckIdx, deckData.solverDeck, npc, regionMods);
        return true;
    }

    private bool TryFindSaucyDeckProfileSlot(TriadNpc npc, out int deckIdx)
    {
        deckIdx = -1;

        var expectedName = GetSaucyDeckName(npc);
        var profileDecks = profileGS?.GetPlayerDecks();
        if (profileDecks == null)
        {
            return false;
        }

        if (SaucyProfileDeckSlotIndex >= 0 &&
            SaucyProfileDeckSlotIndex < profileDecks.Length &&
            MatchesSaucyDeckName(profileDecks[SaucyProfileDeckSlotIndex], expectedName))
        {
            deckIdx = SaucyProfileDeckSlotIndex;
            return true;
        }

        for (var idx = 0; idx < profileDecks.Length; idx++)
        {
            if (idx == SaucyProfileDeckSlotIndex)
            {
                continue;
            }

            if (MatchesSaucyDeckName(profileDecks[idx], expectedName))
            {
                deckIdx = idx;
                return true;
            }
        }

        return false;
    }

    private static bool MatchesSaucyDeckName(TriadProfileDeckReader.PlayerDeck? deck, string expectedName) =>
        deck != null &&
        !string.IsNullOrWhiteSpace(deck.name) &&
        deck.name.Equals(expectedName, StringComparison.OrdinalIgnoreCase);

    private void ApplyOptimizedDeckToProfileLocked(TriadDeck optimizedDeck, float? estWinChance = null)
    {
        if (preGameNpc is not { } npc)
        {
            return;
        }

        if (!TryExtractOptimizedCardIds(optimizedDeck, out var cardIds))
        {
            return;
        }

        if (!TryApplyOptimizedDeckFromCardsLocked(
            npc,
            preGameMods,
            cardIds,
            out var appliedDeck,
            out var targetDeckId,
            estWinChance: estWinChance) ||
            appliedDeck is null)
        {
            PrintOptimizerChat(
                LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.FailedToWriteOptimizedDeckToProfile)),
                true);
            return;
        }

        _optimizerTargetDeckId = targetDeckId;
        HasOptimizedDeckApplied = true;
        preGameBestId = targetDeckId;
        _optimizerSessionKey = BuildOptimizerSessionKey(npc, preGameMods);
        _optimizerTimedOut = false;
        ClearOptimizerStartBlockLocked();
        _navigationOptimizerRetryCount = 0;
        _navigationOptimizerRetrySessionKey = string.Empty;
        RecordOptimizedDeckBuiltUtc(npc);

        var deckName = GetSaucyDeckName(npc);
        var deckData = new DeckData
        {
            id = targetDeckId, name = deckName, solverDeck = appliedDeck
        };
        preGameDecks[targetDeckId] = deckData;
        DebugScreenMemory.UpdatePlayerDeck(appliedDeck);

        PrintOptimizerChat(LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.OptimizedDeckWrittenToSlotXForX),
            targetDeckId + 1,
            npc.Name));

        ScheduleOptimizedDeckPreviewEval(targetDeckId, appliedDeck, npc, preGameMods);
        BeginDeckSelectPostWriteCooldown();
        Svc.Framework.Run(TriadDeckSelectAutomation.PrepareRetryWithOptimizedDeck);
    }

    private static bool TryExtractCardIdsFromProfileDeck(TriadProfileDeckReader.PlayerDeck deck, out ushort[] cardIds)
    {
        cardIds = new ushort[TriadOptimizedDeckCacheEntry.DeckSize];
        if (deck?.cardIds == null || deck.cardIds.Length != TriadOptimizedDeckCacheEntry.DeckSize)
        {
            return false;
        }

        for (var idx = 0; idx < TriadOptimizedDeckCacheEntry.DeckSize; idx++)
        {
            if (deck.cardIds[idx] <= 0)
            {
                return false;
            }

            cardIds[idx] = deck.cardIds[idx];
        }

        return true;
    }

    private float? TryGetEstWinChanceForDeck(TriadNpc npc, List<TriadGameModifier> regionMods, int deckId)
    {
        var cacheKey = TriadEvalCacheKey.Build(npc, regionMods);
        if (string.IsNullOrEmpty(cacheKey) ||
            !npcEvalSnapshots.TryGetValue(cacheKey, out var deckMap) ||
            !deckMap.TryGetValue(deckId, out var deckData) ||
            deckData.chance.numGames <= 0)
        {
            return null;
        }

        return deckData.chance.winChance;
    }

    private static bool HasValidGeneratedDeckCardIds(ushort[]? cardIds) =>
        cardIds is { Length: TriadOptimizedDeckCacheEntry.DeckSize } &&
        cardIds.All(id => id > 0);

    private bool TryExtractOptimizedCardIds(TriadDeck optimizedDeck, out ushort[] cardIds)
    {
        cardIds = new ushort[TriadOptimizedDeckCacheEntry.DeckSize];
        for (var idx = 0; idx < TriadOptimizedDeckCacheEntry.DeckSize; idx++)
        {
            var card = optimizedDeck?.knownCards?[idx];
            if (card == null || card.Id <= 0)
            {
                PrintOptimizerChat(
                    LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.DeckOptimizerDeckHasInvalidCardAtSlotX), idx + 1),
                    true);
                return false;
            }

            cardIds[idx] = (ushort)card.Id;
        }

        return true;
    }

    private bool TryApplyOptimizedDeckFromCardsLocked(
        TriadNpc npc,
        List<TriadGameModifier> regionMods,
        ushort[] cardIds,
        out TriadDeck? solverDeck,
        out int targetDeckId,
        bool persistGeneratedDeckToCache = true,
        float? estWinChance = null)
    {
        solverDeck = null;
        targetDeckId = -1;

        if (npc is null || !TriadOptimizedDeckCacheValidator.TryBuildSolverDeck(cardIds, out solverDeck))
        {
            return false;
        }

        targetDeckId = ResolveOptimizedDeckTargetSlotLocked();
        if (targetDeckId < 0)
        {
            return false;
        }

        var deckName = GetSaucyDeckName(npc);
        if (profileGS == null || profileGS.HasErrors)
        {
            Svc.Log.Warning("[Saucy] Profile reader unavailable; using optimized deck in memory only.");
            if (persistGeneratedDeckToCache)
            {
                PersistGeneratedDeckCache(npc, regionMods, cardIds, estWinChance);
            }

            return true;
        }

        if (!profileGS.TryWritePlayerDeck(targetDeckId, cardIds, deckName))
        {
            if (persistGeneratedDeckToCache)
            {
                PersistGeneratedDeckCache(npc, regionMods, cardIds, estWinChance);
            }

            solverDeck = null;
            targetDeckId = -1;
            return false;
        }

        if (persistGeneratedDeckToCache)
        {
            PersistGeneratedDeckCache(npc, regionMods, cardIds, estWinChance);
        }

        return true;
    }

    private void TryRefreshGeneratedDeckCacheEntryLocked(
        TriadNpc npc,
        List<TriadGameModifier> regionMods,
        int deckId,
        TriadDeck deck,
        float winChance)
    {
        if (npc is null || deck is null || winChance <= 0f)
        {
            return;
        }

        lock (_preGameLock)
        {
            if (!HasOptimizedDeckApplied ||
                _optimizerTargetDeckId != deckId ||
                preGameNpc?.Id != npc.Id)
            {
                return;
            }
        }

        var sessionKey = BuildOptimizerSessionKey(npc, regionMods);
        if (TriadOptimizedDeckCacheStore.TryUpdateEstWinChance(sessionKey, winChance))
        {
            return;
        }

        if (!TryExtractOptimizedCardIds(deck, out var cardIds))
        {
            return;
        }

        PersistGeneratedDeckCache(npc, regionMods, cardIds, winChance);
    }

    private static void PersistGeneratedDeckCache(
        TriadNpc npc,
        List<TriadGameModifier> regionMods,
        ushort[] cardIds,
        float? estWinChance = null)
    {
        if (npc is null || !HasValidGeneratedDeckCardIds(cardIds))
        {
            return;
        }

        TriadOptimizedDeckCacheStore.Upsert(new()
        {
            SessionKey = BuildOptimizerSessionKey(npc, regionMods),
            NpcId = npc.Id,
            NpcName = npc.Name ?? string.Empty,
            CardIds = cardIds,
            BuiltUtcTicks = DateTime.UtcNow.Ticks,
            OwnedCardIdsAtBuild = TriadOptimizedDeckCacheValidator.CaptureOwnedCardSnapshot(),
            EstWinChance = estWinChance ?? 0f
        });
    }

    private void ScheduleOptimizedDeckPreviewEval(
        int deckId,
        TriadDeck deck,
        TriadNpc npc,
        List<TriadGameModifier> regionMods,
        bool forceResim = true)
    {
        if (deck is null || npc is null || deckId < 0)
        {
            return;
        }

        var cacheKey = TriadEvalCacheKey.Build(npc, regionMods);
        if (string.IsNullOrEmpty(cacheKey))
        {
            return;
        }

        DeckData? deckData;
        lock (_preGameLock)
        {
            if (!preGameDecks.TryGetValue(deckId, out deckData) || deckData is null)
            {
                deckData = new()
                {
                    id = deckId, name = GetSaucyDeckName(npc), solverDeck = deck
                };
                preGameDecks[deckId] = deckData;
            }
            else
            {
                deckData.solverDeck = deck;
            }
        }

        SchedulePreviewEvalForDeck(cacheKey, deckData, npc, regionMods, true, forceResim);
    }
}
