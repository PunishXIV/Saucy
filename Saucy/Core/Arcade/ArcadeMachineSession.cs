using Dalamud.Game.ClientState.Conditions;
using ECommons.Throttlers;
using Saucy.Framework;
using System;
namespace Saucy;

internal static unsafe class ArcadeMachineSession
{
    private static readonly TimeSpan StaleInteractPendingTimeout = TimeSpan.FromSeconds(10);
    private static readonly RunState[] States = [new(), new(), new()];

    public static void WireCompleteShutdown(GoldSaucerArcadeMachine machine, Action<bool> callback) =>
        GetState(machine).CompleteShutdown = callback;

    public static void ResetRunState(GoldSaucerArcadeMachine machine)
    {
        var state = GetState(machine);
        state.PendingShutdown = false;
        state.ShutdownArmedUtc = null;
        state.DeclinedStartMenu = false;
        state.PlayingFinalRound = false;
        state.InteractPending = false;
        state.InteractPendingUtc = null;
        state.CountedCurrentReward = false;
        state.GoalReached = false;
        state.HasPlayed = false;
    }

    public static void OnRewardScreenOpened(GoldSaucerArcadeMachine machine)
    {
        var state = GetState(machine);
        state.PlayingFinalRound = false;
        state.HasPlayed = true;
        if (!GoldSaucerArcadeRunSession.PlayXTimes(machine) || state.CountedCurrentReward)
        {
            return;
        }

        state.CountedCurrentReward = true;
        if (GoldSaucerArcadeRunSession.TryCompleteGame(machine))
        {
            RequestShutdown(machine, goalReached: true);
        }
    }

    public static void OnRewardScreenClosed(GoldSaucerArcadeMachine machine) =>
        GetState(machine).CountedCurrentReward = false;

    public static bool BlocksRewardHandling(GoldSaucerArcadeMachine machine)
    {
        var state = GetState(machine);
        return state.PendingShutdown ||
               uiReaderGamesResults.HasResultsUI ||
               GoldSaucerRewardHelper.IsVisible();
    }

    public static bool BlocksAnotherStart(GoldSaucerArcadeMachine machine) =>
        BlocksRewardHandling(machine) || GetState(machine).PlayingFinalRound;

    public static void RequestShutdown(GoldSaucerArcadeMachine machine, bool goalReached = false)
    {
        var state = GetState(machine);
        state.PendingShutdown = true;
        state.GoalReached = goalReached;
        state.ShutdownArmedUtc = DateTime.UtcNow;
        state.DeclinedStartMenu = false;
    }

    public static bool TickPendingShutdown(GoldSaucerArcadeMachine machine, bool isPlaying)
    {
        var state = GetState(machine);
        if (!state.PendingShutdown)
        {
            return false;
        }

        if (uiReaderGamesResults.HasResultsUI || GoldSaucerRewardHelper.IsVisible())
        {
            state.DeclinedStartMenu = false;
            return true;
        }

        if (isPlaying)
        {
            state.ShutdownArmedUtc = DateTime.UtcNow;
            return false;
        }

        if (SelectStringHelper.TryGetArcadeMenu(out var menu) &&
            SelectStringHelper.IsArcadeYesnoMenu(menu))
        {
            if (!state.DeclinedStartMenu &&
                EzThrottler.Throttle(GoldSaucerArcadeMachineHelper.GetDeclineStartThrottleKey(machine), 400) &&
                SelectStringHelper.TrySelectNoEntry(menu))
            {
                state.DeclinedStartMenu = true;
            }

            return true;
        }

        if (!state.DeclinedStartMenu &&
            state.ShutdownArmedUtc != null &&
            DateTime.UtcNow - state.ShutdownArmedUtc.Value < TimeSpan.FromSeconds(3) &&
            Svc.Condition[ConditionFlag.OccupiedInQuestEvent])
        {
            return true;
        }

        state.PendingShutdown = false;
        state.ShutdownArmedUtc = null;
        state.DeclinedStartMenu = false;
        state.CompleteShutdown?.Invoke(state.GoalReached && state.HasPlayed);
        return true;
    }

    public static void ClearInteractPending(GoldSaucerArcadeMachine machine)
    {
        var state = GetState(machine);
        state.InteractPending = false;
        state.InteractPendingUtc = null;
    }

    public static bool IsInteractPending(GoldSaucerArcadeMachine machine) =>
        GetState(machine).InteractPending;

    public static TimeSpan? GetInteractPendingAge(GoldSaucerArcadeMachine machine)
    {
        var state = GetState(machine);
        return state.InteractPendingUtc == null ? null : DateTime.UtcNow - state.InteractPendingUtc.Value;
    }

    public static void SetInteractPending(GoldSaucerArcadeMachine machine, bool value)
    {
        var state = GetState(machine);
        state.InteractPending = value;
        state.InteractPendingUtc = value ? DateTime.UtcNow : null;
    }

    public static bool TryClearStaleInteractPending(GoldSaucerArcadeMachine machine, Func<bool> hasSessionUi)
    {
        var state = GetState(machine);
        if (!state.InteractPending ||
            state.InteractPendingUtc == null ||
            hasSessionUi() ||
            BlocksRewardHandling(machine) ||
            DateTime.UtcNow - state.InteractPendingUtc.Value < StaleInteractPendingTimeout)
        {
            return false;
        }

        ClearInteractPending(machine);
        return true;
    }

    public static void MarkPlayingFinalRound(GoldSaucerArcadeMachine machine) =>
        GetState(machine).PlayingFinalRound = true;

    public static bool IsPlayingFinalRound(GoldSaucerArcadeMachine machine) =>
        GetState(machine).PlayingFinalRound;

    public static bool IsPendingShutdown(GoldSaucerArcadeMachine machine) =>
        GetState(machine).PendingShutdown;

    private static RunState GetState(GoldSaucerArcadeMachine machine) =>
        machine switch
        {
            GoldSaucerArcadeMachine.Cuff => States[0],
            GoldSaucerArcadeMachine.Limb => States[1],
            GoldSaucerArcadeMachine.Miner => States[2],
            var _ => throw new ArgumentOutOfRangeException(nameof(machine))
        };

    private sealed class RunState
    {
        public Action<bool>? CompleteShutdown;
        public bool CountedCurrentReward;
        public bool DeclinedStartMenu;
        public bool GoalReached;
        public bool HasPlayed;
        public bool InteractPending;
        public DateTime? InteractPendingUtc;
        public bool PendingShutdown;
        public bool PlayingFinalRound;
        public DateTime? ShutdownArmedUtc;
    }
}
