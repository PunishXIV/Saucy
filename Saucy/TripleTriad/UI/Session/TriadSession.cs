using Saucy.IPC;
using Saucy.Resources.Optimizer;
using Saucy.Resources.Triad;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
namespace Saucy.TripleTriad.UI;

public partial class TriadSession
{
    public enum Status
    {
        NoErrors,
        FailedToParseCards,
        FailedToParseRules,
        FailedToParseNpc
    }

    private const int SaucyProfileDeckSlotIndex = 4;
    private const int MaxNavigationOptimizerRetries = 2;

    public const int DeckSelectPostProfileWriteFrames = 45;
    private static readonly TimeSpan OptimizedDeckRebuildCooldown = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan OptimizerStartFailureCooldown = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan MoveHighlightGracePeriod = TimeSpan.FromMilliseconds(800);
    private static readonly List<TriadCard?> UnlockedDeckSlots = [null, null, null, null, null];

    private readonly Lock _preGameLock = new();
    private readonly HashSet<string> _previewEvalInFlight = [];

    private readonly Dictionary<int, List<TriadGameModifier>> _rememberedRegionalModsByNpcId = [];
    private string _cachedDeckSlottedSessionKey = string.Empty;

    public TriadNpc? currentNpc;

    private int _deckSelectPostWriteCooldownFrames;
    private float? _deferredPostMatchEstWinChance;
    private TriadDeck? _deferredPostMatchOptimizedDeck;
    public bool hasMove;

    private int _lastAppliedRunTargetNpcId = -1;

    public TriadNpc? lastGameNpc;
    private string _lastOptimizerSkipKey = string.Empty;
    public int moveBoardIdx;
    public int moveCardIdx;
    private DateTime? _moveReadyUtc;
    private int _navigationOptimizerRetryCount;
    private string _navigationOptimizerRetrySessionKey = string.Empty;

    public Dictionary<string, Dictionary<int, DeckData>> npcEvalSnapshots = [];
    private int _optimizerPassId;
    private string _optimizerSessionKey = string.Empty;
    private string _optimizerStartBlockedSessionKey = string.Empty;
    private DateTime _optimizerStartBlockedUntilUtc = DateTime.MinValue;
    private int _optimizerTargetDeckId = -1;
    private bool _optimizerTimedOut;
    private bool _pauseOptimizerForActiveTriad;
    private bool _pauseOptimizerForNavmesh;
    private bool _pauseOptimizerForQuestionable;
    private bool _pauseOptimizerForSolver;

    public int preGameBestId = -1;
    public Dictionary<int, DeckData> preGameDecks = [];
    public List<TriadGameModifier> preGameMods = [];

    public TriadNpc? preGameNpc;
    private int _previewEvalGeneration;

    public TriadProfileDeckReader? profileGS;

    public Status status;

    public TriadSession() => TriadGameSimulation.StaticInitialize();

    public bool OptimizerInProgress => TriadDeckOptimizerJobs.InProgressAny;

    public TriadGameScreenMemory DebugScreenMemory { get; } = new();
    public bool HasOptimizedDeckApplied { get; private set; }

    public int OptimizedDeckSlotId => HasOptimizedDeckApplied ? _optimizerTargetDeckId : -1;
    public bool HasErrors => status != Status.NoErrors;

    public string GetExpectedSaucyDeckName() =>
        preGameNpc != null ? $"{preGameNpc.Name} (Saucy)" : string.Empty;

    public string? GetProfileDeckName(int deckId)
    {
        if (profileGS == null || profileGS.HasErrors)
        {
            return null;
        }

        var profileDecks = profileGS.GetPlayerDecks();
        if (profileDecks == null || deckId < 0 || deckId >= profileDecks.Length)
        {
            return null;
        }

        return profileDecks[deckId]?.name;
    }

    public bool ShouldBuildOptimizedDeck() =>
        C.UseSimmedDeck &&
        (C.AlwaysBuildOptimizedDeck || TriadRunSession.NavigationRequiresOptimizedDeckBuild);

    public bool ShouldUseCachedOptimizedDeckIfAvailable() =>
        C.UseSimmedDeck &&
        C.UseCachedOptimizedDeckIfAvailable &&
        !ShouldBuildOptimizedDeck();

    public bool ShouldSkipBackgroundOptimizedDeckBuild(TriadNpc npc)
    {
        if (TriadUiState.IsPrepDeckSelectVisible() || TriadUiState.IsMatchRegistrationVisible())
        {
            return false;
        }

        if (TriadRunSession.NavigationRequiresOptimizedDeckBuild || TriadMapNavigation.IsNavigationActive)
        {
            return false;
        }

        if (C.PauseOptimizedDeckBuildWhileQuestionable && Questionable.IsQuestingNow())
        {
            return true;
        }

        return C.SkipOptimizedDeckForBeatenOrCompletedNpcs && IsNpcBeatenOrAllCardsOwned(npc);
    }

    public static bool IsNpcBeatenOrAllCardsOwned(TriadNpc npc)
    {
        if (!GameNpcDB.Get().mapNpcs.TryGetValue(npc.Id, out var info))
        {
            return false;
        }

        if (TriadMemoryReads.IsAvailable && TriadMemoryReads.TryIsNpcBeatenOnce(info.triadId))
        {
            return true;
        }

        return info.rewardCards.Count > 0 && TriadCardFarmSession.HasAllNpcRewardsOwned(info);
    }

    public string? GetAutoPickDeckSummary(TriadNpc? npc)
    {
        if (!C.UseSimmedDeck || npc is null)
        {
            return null;
        }

        RefreshPrepRulesFromLive();
        var previewRules = ResolvePreviewRulesForNpc(npc);
        if (TriadUiState.IsBoardVisible())
        {
            if (OptimizerInProgress || IsPreviewEvalPendingForNpc(npc, previewRules))
            {
                return TriadStrings.InMatch;
            }
        }
        else if (TriadUiState.IsAutomationFlowActive())
        {
            if (OptimizerInProgress || IsPreviewEvalPendingForNpc(npc, previewRules))
            {
                return OptimizerInProgress && TriadDeckOptimizerJobs.TryGetActive(out var activeJob)
                    ? Loc.Format(OptimizerStrings.BuildingDeckX, activeJob.ProgressPercent)
                    : TriadStrings.Calculating;
            }
        }

        if (!dataLoader.IsDataReady)
        {
            return TriadStrings.LoadingCardData;
        }

        if (CountSimmableProfileDecks() == 0)
        {
            var missing = DescribeMissingSimmableDecks();
            lock (_preGameLock)
            {
                if (ResolveSelectableDeckIndexLocked(-1, true) >= 0)
                {
                    return missing;
                }
            }

            return Loc.Format(TriadStrings.XUsingGameRecommended, missing);
        }

        if (ShouldBuildOptimizedDeck())
        {
            var buildStatus = DescribeOptimizedDeckBuildStatus(npc);
            if (!string.IsNullOrEmpty(buildStatus))
            {
                return buildStatus;
            }
        }

        if (IsPreviewEvalPendingForNpc(npc, previewRules))
        {
            return TriadStrings.Calculating;
        }

        int deckId;
        string? deckName;
        DeckData? deckData;
        lock (_preGameLock)
        {
            if (ShouldBuildOptimizedDeck() && HasOptimizedDeckApplied && _optimizerTargetDeckId >= 0)
            {
                deckId = _optimizerTargetDeckId;
            }
            else
            {
                deckId = ResolveAutoPickDeckIdLocked(npc);
            }

            if (deckId < 0)
            {
                return null;
            }

            deckData = TryGetDeckPreviewDataLocked(npc, deckId, previewRules);
            deckName = deckData?.name;
            if (string.IsNullOrWhiteSpace(deckName) && profileGS?.GetPlayerDecks() is { } profileDecks &&
                deckId >= 0 && deckId < profileDecks.Length)
            {
                deckName = profileDecks[deckId]?.name;
            }
        }

        var winLabel = deckData != null ? TriadDeckEvalDisplay.FormatWinChanceLabel(deckData) : null;
        if (winLabel == null)
        {
            return null;
        }

        // Both halves are already localized (or numeric), and " · " reads the same in CJK,
        // so a key here would be punctuation a translator cannot act on.
        return string.IsNullOrWhiteSpace(deckName) ? winLabel : $"{winLabel} · {deckName}";
    }

    private string? DescribeOptimizedDeckBuildStatus(TriadNpc npc)
    {
        var regionMods = ResolveRegionModsForNpc(npc);
        var sessionKey = BuildOptimizerSessionKey(npc, regionMods);
        var skipCache = TriadOptimizerSessionKey.ShouldSkipDeckCache(npc, regionMods);
        var hasUsableCache = !skipCache &&
                             TriadOptimizedDeckCacheValidator.TryGetUsableEntry(sessionKey, out var _);
        var hasAnyCache = TriadOptimizedDeckCacheStore.HasAnyEntryForNpc(npc.Id);
        var rebuildingForNewCards = hasUsableCache &&
                                    TriadOptimizedDeckCacheValidator.ShouldRebuildDeckForNewCards(sessionKey, npc.Id);

        bool hasProfileSaucyDeck;
        lock (_preGameLock)
        {
            hasProfileSaucyDeck = TryFindSaucyDeckProfileSlot(npc, out var _);
        }

        var hasFallbackDeck = hasUsableCache || hasAnyCache || hasProfileSaucyDeck;
        string WithFallbackNote(string message) =>
            hasFallbackDeck ? Loc.Format(TriadStrings.XCachedDeckExists, message) : message;

        if (ShouldSkipBackgroundOptimizedDeckBuild(npc))
        {
            if (C.PauseOptimizedDeckBuildWhileQuestionable && Questionable.IsQuestingNow())
            {
                return WithFallbackNote(TriadStrings.PausedQuestionableIsRunning);
            }

            return TriadStrings.SkippedNPCBeatenOrAllCardsOwned;
        }

        if (OptimizerInProgress && TriadDeckOptimizerJobs.TryGetActive(out var job))
        {
            // Same two shapes as TriadSession.PremadeOptimizer: one sentence key per shape
            // beats composing a translated fragment into a punctuation-only hull.
            var best = job.FormatBestWinChance();
            var progress = string.IsNullOrEmpty(best) || best == TriadDeckOptimizerJobSnapshot.PendingWinChance
                ? Loc.Format(OptimizerStrings.BuildingDeckX, job.ProgressPercent)
                : Loc.Format(OptimizerStrings.BuildingDeckXX, job.ProgressPercent, best);

            if (rebuildingForNewCards)
            {
                return Loc.Format(TriadStrings.XRebuildingAfterNewCards, progress);
            }

            if (hasFallbackDeck)
            {
                return Loc.Format(TriadStrings.XGeneratingNewCachedDeckExists, progress);
            }

            return progress;
        }

        if (Vnavmesh.ShouldDeferDeckOptimizerWork())
        {
            return WithFallbackNote(TriadStrings.WaitingForVnavmesh);
        }

        if (!_optimizerTimedOut && !OptimizerInProgress && !HasOptimizedDeckApplied)
        {
            lock (_preGameLock)
            {
                if (IsOptimizerStartBlockedForSessionLocked(sessionKey))
                {
                    return WithFallbackNote(TriadStrings.OptimizerCoolingDownStillGeneratingNew);
                }
            }

            if (rebuildingForNewCards)
            {
                return TriadStrings.CachedDeckOutdatedGeneratingNew;
            }

            if (hasUsableCache || hasAnyCache)
            {
                return TriadStrings.CachedDeckExistsStillGeneratingNew;
            }

            if (hasProfileSaucyDeck)
            {
                return Loc.Format(TriadStrings.ProfileDeckInSlotXStillGeneratingNew, SaucyProfileDeckSlotIndex + 1);
            }

            return TriadStrings.WaitingForOptimizedDeck;
        }

        if (_optimizerTimedOut && !HasOptimizedDeckApplied)
        {
            return WithFallbackNote(TriadStrings.LastBuildTimedOutStillGeneratingNew);
        }

        return null;
    }

    public bool IsMoveReadyForPlacement() =>
        !hasMove ||
        (TriadRunSession.ModuleEnabled && !IsTriadBuddyLoaded()) ||
        TriadCardFarmSession.IsModeActive() ||
        (_moveReadyUtc.HasValue && DateTime.UtcNow - _moveReadyUtc.Value >= MoveHighlightGracePeriod);

    private static bool IsTriadBuddyLoaded() =>
        Svc.PluginInterface.InstalledPlugins.Any(p => p.InternalName == "TriadBuddy" && p.IsLoaded);

    public class DeckData
    {
        public SolverResult chance;
        public int id;
        public string? name;
        public TriadDeck? solverDeck;
    }
}
