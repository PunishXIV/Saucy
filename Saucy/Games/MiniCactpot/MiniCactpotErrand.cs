using Saucy.Cactpot;
using Saucy.Framework;
using System;
using System.Numerics;
using static ECommons.GenericHelpers;

namespace Saucy.MiniCactpot;

internal static class MiniCactpotErrand
{
    public static Vector3 BrokerPosition => LayoutPositions.Get(144, CactpotNpcs.MiniBrokerBaseId);

    // The broker stands behind a counter: the nearest reachable spot is 3.5 away and every closer route fails.
    public const float BrokerRange = 4.5f;

    private const int TicketsPerDay = 3;
    private const int MaxRefusals = 2;
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(2);

    private static int tickets;
    private static int refusals;
    private static bool isBoardOpen;
    private static bool sawBoard;
    private static bool hasAsked;
    private static bool sawAnswer;
    private static DateTime lastBusyUtc;

    public static int TicketsPlayed { get; private set; }

    public static bool IsBusy { get; private set; }

    public static bool IsFinished => tickets >= TicketsPerDay || refusals >= MaxRefusals;

    public static void Begin()
    {
        tickets = 0;
        refusals = 0;
        isBoardOpen = false;
        sawBoard = false;
        hasAsked = false;
        sawAnswer = false;
        IsBusy = false;
    }

    public static void OnAsked() => hasAsked = true;

    public static void Tick()
    {
        var wasBoardOpen = isBoardOpen;
        isBoardOpen = CactpotDialogueHelper.IsMiniBoardVisible();
        sawBoard |= isBoardOpen;
        sawAnswer |= hasAsked && TalkHelper.IsVisible() && ObjectHelper.IsTargeting(CactpotNpcs.MiniScope);
        if (wasBoardOpen && !isBoardOpen)
        {
            tickets++;
            TicketsPlayed++;
        }

        if (isBoardOpen || IsOccupied() || CactpotDialogueHelper.HasNpcDialogueUi())
        {
            IsBusy = true;
            lastBusyUtc = DateTime.UtcNow;
            return;
        }

        if (!IsBusy || DateTime.UtcNow - lastBusyUtc < SettleTime)
        {
            return;
        }

        // Lifts and loading screens also count as busy, so without an answer from the broker one refusal is not enough.
        if (sawBoard)
        {
            refusals = 0;
        }
        else if (hasAsked)
        {
            refusals += sawAnswer ? MaxRefusals : 1;
        }

        sawBoard = false;
        hasAsked = false;
        sawAnswer = false;
        IsBusy = false;
    }
}
