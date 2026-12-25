using Saucy.IPC;
using Saucy.Resources.Chat;
using System;
using System.Numerics;
using System.Threading.Tasks;
namespace Saucy;

internal static class RetainerBellTrip
{
    private const int TravelMinutes = 5;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(10);

    private static Step step;
    private static DateTime deadlineUtc;
    private static DateTime retryAfterUtc;
    private static Task? route;
    private static Func<bool> isRoundRunning = static () => false;
    private static (uint Territory, Vector3 Position, uint BaseId)? returnTo;

    public static bool IsActive => step != Step.None;

    public static bool IsAway => step is Step.ToBell or Step.AtBell or Step.Returning;

    public static bool CanStart =>
        step == Step.None &&
        DateTime.UtcNow >= retryAfterUtc &&
        MappingTheRealm.IsInstalled &&
        AutoRetainerIpc.IsInstalled &&
        !AutoRetainerPause.IsHandling &&
        AutoRetainerIpc.AreAnyRetainersReady() &&
        !AutoRetainerIpc.IsBusyNow();

    public static void Start((uint Territory, Vector3 Position, uint BaseId)? returnTarget, Func<bool> roundRunning)
    {
        if (!CanStart)
        {
            return;
        }

        returnTo = returnTarget;
        isRoundRunning = roundRunning;
        route = null;
        step = Step.Finishing;
        deadlineUtc = DateTime.UtcNow.AddMinutes(3);
        Svc.Chat.Print(ChatStrings.RetainersReadyGoingToBellAfterThisRound);
    }

    public static void Stop()
    {
        StopRoute();
        AutoRetainerPause.Stop();
        step = Step.None;
    }

    public static void Tick()
    {
        if (step == Step.None || Svc.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas])
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (step is Step.ToBell or Step.Returning && MappingTheRealm.IsWaitingForMap())
        {
            deadlineUtc = now.AddMinutes(TravelMinutes);
        }

        switch (step)
        {
            case Step.Finishing:
                if (isRoundRunning())
                {
                    if (now >= deadlineUtc)
                    {
                        Finish();
                    }

                    return;
                }

                step = Step.ToBell;
                deadlineUtc = now.AddMinutes(TravelMinutes);
                return;

            case Step.ToBell:
                if (AutoRetainerPause.HasBellInRange() && route is not { IsCompleted: false })
                {
                    route = null;
                    AutoRetainerPause.BeginAtBell();
                    step = Step.AtBell;
                    deadlineUtc = now.AddMinutes(15);
                    return;
                }

                if (route == null && now < deadlineUtc)
                {
                    if (!MappingTheRealm.IsPathing())
                    {
                        route = MappingTheRealm.PathToNearestEobj(AutoRetainerPause.CityBellBaseIds);
                    }

                    return;
                }

                if (route is { IsCompleted: true } && !AutoRetainerPause.HasBellInRange() || now >= deadlineUtc)
                {
                    Svc.Chat.Print(ChatStrings.CouldNotReachASummoningBellHeadingBack);
                    BeginReturn(now);
                }

                return;

            case Step.AtBell:
                if (AutoRetainerPause.IsHandling && now < deadlineUtc)
                {
                    return;
                }

                AutoRetainerPause.Stop();
                BeginReturn(now);
                return;

            case Step.Returning:
                if (returnTo is not { } target)
                {
                    Finish();
                    return;
                }

                if (route == null && !MappingTheRealm.IsPathing())
                {
                    route = MappingTheRealm.PathToInteractable(target.Territory, target.Position, target.BaseId);
                }

                if (route is { IsCompleted: true } || now >= deadlineUtc)
                {
                    Finish();
                }

                return;
        }
    }

    private static void BeginReturn(DateTime now)
    {
        StopRoute();
        step = Step.Returning;
        deadlineUtc = now.AddMinutes(TravelMinutes);
    }

    private static void Finish()
    {
        StopRoute();
        step = Step.None;
        retryAfterUtc = DateTime.UtcNow + RetryDelay;
    }

    private static void StopRoute()
    {
        if (route is { IsCompleted: false })
        {
            MappingTheRealm.Stop();
        }

        route = null;
    }

    private enum Step
    {
        None,
        Finishing,
        ToBell,
        AtBell,
        Returning
    }
}
