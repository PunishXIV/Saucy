using Saucy.Resources.Optimizer;
namespace Saucy.TripleTriad.UI;

public partial class TriadSession
{
    public bool CanRequestPremadeDeckOptimizer(TriadNpc? npc, out string? blockReason)
    {
        blockReason = null;

        if (npc is null)
        {
            blockReason = OptimizerStrings.NoNPCSelected;
            return false;
        }

        if (!dataLoader.IsDataReady)
        {
            blockReason = OptimizerStrings.CardDataIsStillLoading;
            return false;
        }

        if (!C.UseSimmedDeck)
        {
            blockReason = OptimizerStrings.TurnOnAutoPickBestDeckInTriadSettings;
            return false;
        }

        GameCardDB.Get().Refresh();

        if (PlayerSettingsDB.Get().ownedCards.Count == 0)
        {
            blockReason = OptimizerStrings.NoOwnedCardsFoundInTheCollectionCache;
            return false;
        }

        if (OptimizerInProgress && !IsPremadeOptimizerForNpc(npc))
        {
            blockReason = OptimizerStrings.AnotherDeckOptimizationIsAlreadyRunning;
            return false;
        }

        return true;
    }

    public void RequestPremadeDeckOptimizer(TriadNpc? npc, bool forceRebuild = false)
    {
        if (!CanRequestPremadeDeckOptimizer(npc, out var blockReason))
        {
            if (!string.IsNullOrEmpty(blockReason))
            {
                // The argument is deliberately pre-localized: blockReason is a runtime key, so
                // LocText cannot defer it. Safe because this value is printed immediately and
                // its English form is never read.
                TriadDeckLog.Print(LocText.Of(OptimizerStrings.ResourceManager, nameof(OptimizerStrings.X), Loc.T(blockReason)));
            }

            return;
        }

        preGameNpc = npc;
        lastGameNpc = npc;
        preGameMods = [];

        if (OptimizerInProgress && IsPremadeOptimizerForNpc(npc))
        {
            return;
        }

        StartDeckOptimizer(npc, preGameMods, true, forceRebuild);
    }

    public string DescribePremadeDeckOptimizerStatus(TriadNpc? npc)
    {
        if (npc is null)
        {
            return string.Empty;
        }

        if (!C.UseSimmedDeck)
        {
            return OptimizerStrings.EnableAutoPickBestDeckInTriadSettings;
        }

        if (OptimizerInProgress && IsPremadeOptimizerForNpc(npc) &&
            TriadDeckOptimizerJobs.TryGetActive(out var job))
        {
            var best = job.FormatBestWinChance();
            if (string.IsNullOrEmpty(best) || best == TriadDeckOptimizerJobSnapshot.PendingWinChance)
            {
                return Loc.Format(OptimizerStrings.BuildingDeckX, job.ProgressPercent);
            }

            return Loc.Format(OptimizerStrings.BuildingDeckXX, job.ProgressPercent, best);
        }

        if (HasPremadeDeckReadyForNpc(npc))
        {
            return Loc.Format(OptimizerStrings.ReadyInProfileSlotX, SaucyProfileDeckSlotIndex + 1);
        }

        if (_optimizerTimedOut && preGameNpc?.Id == npc.Id)
        {
            return OptimizerStrings.LastBuildTimedOutTryAgain;
        }

        return string.Empty;
    }

    public bool IsPremadeOptimizerForNpc(TriadNpc? npc) =>
        npc is not null &&
        preGameNpc?.Id == npc.Id &&
        TriadDeckOptimizerJobs.IsRunningForSessionKey(BuildOptimizerSessionKey(npc, []));

    public bool HasPremadeDeckReadyForNpc(TriadNpc? npc)
    {
        if (npc is null || !HasOptimizedDeckApplied)
        {
            return false;
        }

        var sessionKey = BuildOptimizerSessionKey(npc, []);
        if (_optimizerSessionKey != sessionKey)
        {
            return false;
        }

        if (profileGS == null || profileGS.HasErrors)
        {
            return preGameNpc?.Id == npc.Id;
        }

        return TryFindSaucyDeckProfileSlot(npc, out var _);
    }
}
