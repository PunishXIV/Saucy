using Saucy.Cactpot;
using Saucy.Framework;
using System;
using static ECommons.GenericHelpers;

namespace Saucy.JumboCactpot;

internal static class JumboCactpotErrand
{
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(5);

    private static bool sawBroker;
    private static DateTime lastActiveUtc;

    public static bool IsBusy => IsOccupied() || CactpotSessionActivity.IsJumboActive;

    public static bool IsOver => DateTime.UtcNow - lastActiveUtc > SettleTime;

    public static bool IsFinished => IsOver && sawBroker;

    public static void Begin()
    {
        sawBroker = false;
        lastActiveUtc = DateTime.UtcNow;
        JumboCactpotBrokerPath.TravelToCashier();
    }

    public static void Tick()
    {
        sawBroker |= ObjectHelper.HasInitiatedDialogue(CactpotNpcs.JumboBrokerScope);
        CactpotDialogueHelper.LeaveJumboBrokerWithoutPurchase();
        if (IsBusy || JumboCactpotBrokerPath.IsActive || JumboCactpotBrokerPath.IsGoingToCashier)
        {
            lastActiveUtc = DateTime.UtcNow;
        }
    }
}
