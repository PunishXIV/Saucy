using Saucy.ChocoboBreeding;
using Saucy.Resources.Chat;
using Saucy.Resources.Games;
using System;
using System.Collections.Generic;
using System.Linq;
namespace Saucy;

internal static class BetweenGatesList
{
    private const int ArcadeSeconds = 120;
    private const int RaceSeconds = 300;
    private const int MahjongSeconds = 600;
    private const int TriadStartSeconds = 300;
    private const int TriadRematchSeconds = 120;
    private const int MaxFailures = 2;
    private const int RestMinutes = 15;
    private const int CactpotRestHours = 6;

    private static readonly uint[] GoldSaucerTerritoryIds = [144, 388];
    private static readonly Dictionary<BetweenGatesEntry, State> States = [];

    private static List<BetweenGatesEntry> Entries => C.GoldSaucerGates.BetweenGatesGames;

    public static void Reset() => States.Clear();

    public static string GetName(BetweenGatesActivity game) => Loc.T(game switch
    {
        BetweenGatesActivity.CuffACur => ModuleDisplayNames.CuffACur,
        BetweenGatesActivity.OutOnALimb => ModuleDisplayNames.OutOnALimb,
        BetweenGatesActivity.FinerMiner => ModuleDisplayNames.FinerMiner,
        BetweenGatesActivity.ChocoboRacing => ModuleDisplayNames.ChocoboRacing,
        BetweenGatesActivity.Mahjong => ModuleDisplayNames.Mahjong,
        BetweenGatesActivity.MiniCactpot => ModuleDisplayNames.MiniCactpot,
        BetweenGatesActivity.TripleTriad => ModuleDisplayNames.TripleTriad,
        _ => ModuleDisplayNames.Idle
    });

    public static string GetModuleName(BetweenGatesActivity game) => game switch
    {
        BetweenGatesActivity.CuffACur => ModuleNames.CuffACur,
        BetweenGatesActivity.OutOnALimb => ModuleNames.OutOnALimb,
        BetweenGatesActivity.FinerMiner => ModuleNames.FinerMiner,
        BetweenGatesActivity.ChocoboRacing => ModuleNames.ChocoboRacing,
        BetweenGatesActivity.Mahjong => ModuleNames.Mahjong,
        BetweenGatesActivity.MiniCactpot => ModuleNames.MiniCactpot,
        BetweenGatesActivity.TripleTriad => ModuleNames.TripleTriad,
        _ => string.Empty
    };

    public static GoldSaucerArcadeMachine? GetMachine(BetweenGatesActivity game) => game switch
    {
        BetweenGatesActivity.CuffACur => GoldSaucerArcadeMachine.Cuff,
        BetweenGatesActivity.OutOnALimb => GoldSaucerArcadeMachine.Limb,
        BetweenGatesActivity.FinerMiner => GoldSaucerArcadeMachine.Miner,
        _ => null
    };

    public static IEnumerable<GameNpcInfo> GetTriadNpcs() =>
        GameNpcDB.Get().mapNpcs.Values.Where(npc => Array.IndexOf(GoldSaucerTerritoryIds, npc.TerritoryId) >= 0);

    public static GameNpcInfo? FindTriadNpc(BetweenGatesEntry entry) =>
        GetTriadNpcs().FirstOrDefault(npc => npc.triadId == entry.TriadId);

    public static BetweenGatesEntry? Choose(long secondsToNextEvent, BetweenGatesEntry? current) =>
        Entries.FirstOrDefault(entry =>
            secondsToNextEvent >= SecondsNeeded(entry, entry == current) &&
            !IsResting(entry) &&
            !IsDone(entry) &&
            !IsBlockedByBreeding(entry));

    private static int SecondsNeeded(BetweenGatesEntry entry, bool isCurrent) => entry.Game switch
    {
        BetweenGatesActivity.ChocoboRacing => RaceSeconds,
        BetweenGatesActivity.Mahjong => MahjongSeconds,
        BetweenGatesActivity.TripleTriad => isCurrent ? TriadRematchSeconds : TriadStartSeconds,
        _ => ArcadeSeconds
    };

    public static bool IsDone(BetweenGatesEntry entry)
    {
        var state = GetState(entry);
        if (state.Finished || (entry.Goal > 0 && state.Played >= entry.Goal))
        {
            return true;
        }

        if (GetMachine(entry.Game) is { } machine)
        {
            return GoldSaucerArcadeRunSession.GetSettings(machine).MgpStop.IsReached();
        }

        return entry.Game switch
        {
            BetweenGatesActivity.ChocoboRacing => entry.RankGoal > 0 && RaceChocobo.Progress.Rank >= entry.RankGoal,
            BetweenGatesActivity.TripleTriad => C.TriadMgpStop.IsReached() ||
                                                (entry.UntilAllCards && FindTriadNpc(entry) is { } npc && TriadCardFarmSession.HasAllNpcRewardsOwned(npc)),
            _ => false
        };
    }

    public static bool IsResting(BetweenGatesEntry entry) => DateTime.UtcNow < GetState(entry).RestUntilUtc;

    // Automatic breeding stops itself when it sees one of these two games switched on.
    private static bool IsBlockedByBreeding(BetweenGatesEntry entry)
    {
        if (!BreedingRun.IsRunning || entry.Game is not (BetweenGatesActivity.FinerMiner or BetweenGatesActivity.TripleTriad))
        {
            return false;
        }

        var state = GetState(entry);
        if (!state.ToldAboutBreeding)
        {
            state.ToldAboutBreeding = true;
            Svc.Chat.Print(Loc.Format(ChatStrings.XIsSkippedWhileAutomaticBreedingRuns, GetName(entry.Game)));
        }

        return true;
    }

    public static bool IsWaitingForRank(BetweenGatesEntry entry) =>
        entry.Game == BetweenGatesActivity.ChocoboRacing && entry.RankGoal > 0 && (GetState(entry).IsRankOutdated || !RaceChocobo.IsLoaded);

    public static void RefreshRank(BetweenGatesEntry entry)
    {
        var state = GetState(entry);
        if (entry.Game == BetweenGatesActivity.ChocoboRacing && state.IsRankOutdated && RaceChocobo.CanRequest)
        {
            state.IsRankOutdated = false;
            RaceChocobo.Request();
        }
    }

    public static void Begin(BetweenGatesEntry entry) => GetState(entry).LastCount = GetCount(entry.Game);

    public static bool CountRounds(BetweenGatesEntry entry)
    {
        var state = GetState(entry);
        var count = GetCount(entry.Game);
        var finished = count - state.LastCount;
        state.LastCount = count;
        if (finished <= 0)
        {
            return false;
        }

        state.Played += finished;
        state.Failures = 0;
        state.IsRankOutdated = true;
        return true;
    }

    public static void Finish(BetweenGatesEntry entry) => GetState(entry).Finished = true;

    public static void FinishCactpot(BetweenGatesEntry entry) => GetState(entry).RestUntilUtc = DateTime.UtcNow.AddHours(CactpotRestHours);

    public static void Fail(BetweenGatesEntry entry, bool restNow = false)
    {
        var state = GetState(entry);
        Svc.Log.Information($"[GateRunner] {entry.Game} failed, {state.Failures} failures before this");
        if (++state.Failures < MaxFailures && !restNow)
        {
            return;
        }

        state.Failures = 0;
        state.RestUntilUtc = DateTime.UtcNow.AddMinutes(RestMinutes);
        if (!state.ToldAboutRest)
        {
            state.ToldAboutRest = true;
            Svc.Chat.Print(Loc.Format(ChatStrings.XDoesNotWorkRightNowTryingItAgainInYMinutes, GetName(entry.Game), RestMinutes));
        }
    }

    public static string Describe(BetweenGatesEntry entry)
    {
        var played = GetState(entry).Played;
        var progress = entry.Goal > 0 ? $"{played}/{entry.Goal}" : $"{played}";
        return IsDone(entry) || (entry.Game == BetweenGatesActivity.MiniCactpot && IsResting(entry)) ? $"{progress} {GamesStrings.Done}"
            : IsResting(entry) ? $"{progress} {GamesStrings.TryingAgainLater}"
            : progress;
    }

    private static int GetCount(BetweenGatesActivity game) => game switch
    {
        BetweenGatesActivity.CuffACur => C.Stats.CuffGamesPlayed,
        BetweenGatesActivity.OutOnALimb => C.Stats.LimbGamesPlayed,
        BetweenGatesActivity.FinerMiner => C.Stats.MinerGamesPlayed,
        BetweenGatesActivity.ChocoboRacing => C.Stats.ChocoboRacesRun,
        BetweenGatesActivity.Mahjong => C.Stats.MahjongMatches,
        BetweenGatesActivity.MiniCactpot => MiniCactpot.MiniCactpotErrand.TicketsPlayed,
        BetweenGatesActivity.TripleTriad => C.Stats.GamesPlayedWithSaucy,
        _ => 0
    };

    private static State GetState(BetweenGatesEntry entry)
    {
        if (!States.TryGetValue(entry, out var state))
        {
            States[entry] = state = new();
        }

        return state;
    }

    private sealed class State
    {
        public int Failures;
        public bool Finished;
        public bool IsRankOutdated = true;
        public int LastCount;
        public int Played;
        public DateTime RestUntilUtc;
        public bool ToldAboutBreeding;
        public bool ToldAboutRest;
    }
}
