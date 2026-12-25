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
    private const int AwaySeconds = 600;
    private const int TriadStartSeconds = 300;
    private const int JumboSeconds = 240;
    private const int TriadRematchSeconds = 120;
    private const int MaxFailures = 2;
    private const int RestMinutes = 15;
    private const int JapanUtcOffset = 9;

    private static readonly uint[] GoldSaucerTerritoryIds = [144, 388];
    private static readonly Dictionary<BetweenGatesEntry, State> States = [];

    private static List<BetweenGatesEntry> Entries => C.GoldSaucerGates.BetweenGatesGames;

    public static void Reset()
    {
        States.Clear();
        if (!BreedingRun.IsRunning)
        {
            BreedingRun.ForgetPayments();
        }
    }

    public static string GetName(BetweenGatesActivity game) => Loc.T(GetMachine(game) is { } machine ? GoldSaucerArcadeMachineHelper.GetDisplayName(machine) : game switch
    {
        BetweenGatesActivity.ChocoboRacing => ModuleDisplayNames.ChocoboRacing,
        BetweenGatesActivity.ChocoboBreeding => ModuleDisplayNames.ChocoboBreeding,
        BetweenGatesActivity.Mahjong => ModuleDisplayNames.Mahjong,
        BetweenGatesActivity.MiniCactpot => ModuleDisplayNames.MiniCactpot,
        BetweenGatesActivity.JumboCactpot => ModuleDisplayNames.JumboCactpot,
        BetweenGatesActivity.TripleTriad => ModuleDisplayNames.TripleTriad,
        _ => ModuleDisplayNames.Idle
    });

    public static string GetModuleName(BetweenGatesActivity game) => GetMachine(game) is { } machine ? GoldSaucerArcadeMachineHelper.GetModuleName(machine) : game switch
    {
        BetweenGatesActivity.ChocoboRacing or BetweenGatesActivity.ChocoboBreeding => ModuleNames.ChocoboRacing,
        BetweenGatesActivity.Mahjong => ModuleNames.Mahjong,
        BetweenGatesActivity.MiniCactpot => ModuleNames.MiniCactpot,
        BetweenGatesActivity.JumboCactpot => ModuleNames.JumboCactpot,
        BetweenGatesActivity.TripleTriad => ModuleNames.TripleTriad,
        _ => string.Empty
    };

    public static bool IsCactpot(BetweenGatesEntry entry) => entry.Game is BetweenGatesActivity.MiniCactpot or BetweenGatesActivity.JumboCactpot;

    public static GoldSaucerArcadeMachine? GetMachine(BetweenGatesActivity game) => game switch
    {
        BetweenGatesActivity.CuffACur => GoldSaucerArcadeMachine.Cuff,
        BetweenGatesActivity.OutOnALimb => GoldSaucerArcadeMachine.Limb,
        BetweenGatesActivity.FinerMiner => GoldSaucerArcadeMachine.Miner,
        BetweenGatesActivity.CrystalTowerStriker => GoldSaucerArcadeMachine.Striker,
        BetweenGatesActivity.MonsterToss => GoldSaucerArcadeMachine.Toss,
        BetweenGatesActivity.MooglesPaw => GoldSaucerArcadeMachine.Paw,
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
        BetweenGatesActivity.ChocoboBreeding => isCurrent && BreedingRun.IsBusy ? ArcadeSeconds
            : BreedingRun.IsStepKnown && BreedingRun.UpcomingStep?.Kind is BreedingStepKind.BuyFirstForm or BreedingStepKind.UnlockCovering or
                BreedingStepKind.Cover or BreedingStepKind.Collect ? AwaySeconds
            : RaceSeconds,
        BetweenGatesActivity.Mahjong => MahjongSeconds,
        BetweenGatesActivity.TripleTriad => isCurrent ? TriadRematchSeconds : TriadStartSeconds,
        BetweenGatesActivity.JumboCactpot => isCurrent ? ArcadeSeconds : JumboSeconds,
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
            BetweenGatesActivity.ChocoboBreeding => BreedingRun.IsStepKnown && BreedingRun.UpcomingStep == null &&
                                                    !BreedingRun.IsCleanupPending() && !BreedingRun.IsBusy,
            BetweenGatesActivity.TripleTriad => C.TriadMgpStop.IsReached() ||
                                                (entry.UntilAllCards && FindTriadNpc(entry) is { } npc && TriadCardFarmSession.HasAllNpcRewardsOwned(npc)),
            _ => false
        };
    }

    public static bool IsResting(BetweenGatesEntry entry) =>
        DateTime.UtcNow < GetState(entry).RestUntilUtc || IsCactpotDone(entry) || IsWaitingForFledgling(entry);

    private static bool IsWaitingForFledgling(BetweenGatesEntry entry) =>
        entry.Game == BetweenGatesActivity.ChocoboBreeding && BreedingRun.IsStepKnown && BreedingRun.UpcomingStep?.Kind == BreedingStepKind.Wait;

    // Automatic breeding stops itself when it sees one of these two games switched on.
    private static bool IsBlockedByBreeding(BetweenGatesEntry entry)
    {
        if (!BreedingRun.IsRunning || BreedingRun.IsOwnedByGateRunner)
        {
            return false;
        }

        if (entry.Game == BetweenGatesActivity.ChocoboBreeding)
        {
            return true;
        }

        if (entry.Game is not (BetweenGatesActivity.FinerMiner or BetweenGatesActivity.TripleTriad))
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
        else if (entry.Game == BetweenGatesActivity.ChocoboRacing)
        {
            RaceChocobo.RequestIfMissing();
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

    public static void FinishCactpot(BetweenGatesEntry entry)
    {
        CactpotDoneUntilUtc(entry)[Svc.PlayerState.ContentId] = entry.Game == BetweenGatesActivity.JumboCactpot ? GetNextJumboDrawingUtc() : GetNextDayUtc();
        C.Save();
    }

    private static bool IsCactpotDone(BetweenGatesEntry entry) =>
        IsCactpot(entry) && CactpotDoneUntilUtc(entry).TryGetValue(Svc.PlayerState.ContentId, out var until) && DateTime.UtcNow < until;

    private static Dictionary<ulong, DateTime> CactpotDoneUntilUtc(BetweenGatesEntry entry) =>
        entry.Game == BetweenGatesActivity.JumboCactpot ? C.GoldSaucerGates.JumboCactpotDoneUntilUtc : C.GoldSaucerGates.MiniCactpotDoneUntilUtc;

    private static DateTime GetNextDayUtc() => DateTime.UtcNow.AddHours(JapanUtcOffset).Date.AddDays(1).AddHours(-JapanUtcOffset);

    private static DateTime GetNextJumboDrawingUtc()
    {
        var (day, hour) = Svc.PlayerState.HomeWorld.Value.DataCenter.Value.Region.RowId switch
        {
            2 or 7 => (DayOfWeek.Sunday, 11), // North America
            3 => (DayOfWeek.Sunday, 4), // Europe
            4 => (DayOfWeek.Saturday, 18), // Oceania
            _ => (DayOfWeek.Saturday, 21) // Japan
        };
        var now = DateTime.UtcNow.AddHours(JapanUtcOffset);
        var drawing = now.Date.AddDays((day - now.DayOfWeek + 7) % 7).AddHours(hour);
        return (drawing > now ? drawing : drawing.AddDays(7)).AddHours(-JapanUtcOffset);
    }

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
        if (IsCactpot(entry))
        {
            return IsCactpotDone(entry) ? GamesStrings.Done : IsResting(entry) ? GamesStrings.TryingAgainLater : string.Empty;
        }

        if (entry.Game == BetweenGatesActivity.ChocoboBreeding)
        {
            return IsDone(entry) ? GamesStrings.Done
                : DateTime.UtcNow < GetState(entry).RestUntilUtc ? GamesStrings.TryingAgainLater
                : BreedingRun.UpcomingStep is { } step && BreedingRun.IsStepKnown ? RaceChocobo.Describe(step)
                : BreedingRun.IsStepKnown ? GamesStrings.DiscardOldFormsNow
                : string.Empty;
        }

        var progress = entry.Goal > 0 ? $"{played}/{entry.Goal}" : $"{played}";
        return IsDone(entry) ? $"{progress} {GamesStrings.Done}"
            : IsResting(entry) ? $"{progress} {GamesStrings.TryingAgainLater}"
            : progress;
    }

    private static int GetCount(BetweenGatesActivity game) => game switch
    {
        BetweenGatesActivity.CuffACur => C.Stats.CuffGamesPlayed,
        BetweenGatesActivity.OutOnALimb => C.Stats.LimbGamesPlayed,
        BetweenGatesActivity.FinerMiner => C.Stats.MinerGamesPlayed,
        BetweenGatesActivity.CrystalTowerStriker => C.Stats.StrikerGamesPlayed,
        BetweenGatesActivity.MonsterToss => C.Stats.TossGamesPlayed,
        BetweenGatesActivity.MooglesPaw => C.Stats.PawGamesPlayed,
        BetweenGatesActivity.ChocoboRacing or BetweenGatesActivity.ChocoboBreeding => C.Stats.ChocoboRacesRun,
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
