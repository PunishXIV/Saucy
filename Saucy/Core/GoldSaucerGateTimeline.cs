using Dalamud.Game.ClientState.Conditions;
using Saucy.Framework;
using Saucy.Resources.Chat;
using Saucy.Resources.Core;
using Saucy.Resources.Games;
using System;
using System.Diagnostics;

namespace Saucy;

internal enum TimelineState
{
    Entry,
    InProgress,
    Coming
}

internal readonly record struct TimelineGate(long Slot, int Kind, LocText Name, LocText Variant, int EntrySeconds, int InProgressSeconds)
{
    public Module.GateType Type => GoldSaucerGateTimeline.GateTypes[Kind];
}

internal readonly record struct TimelinePinned(TimelineGate Gate, TimelineState State, long EndsAt);

// Based on https://github.com/rooroodev/ffxivgateschedule

internal static class GoldSaucerGateTimeline
{
    public const int SlotSeconds = 1200;
    public const int AllGateMask = 31;

    private const int NotifyWindowSeconds = 90;

    public static readonly LocText[] Names =
    [
            LocText.Of(CoreStrings.ResourceManager, nameof(CoreStrings.AirForceOne)),
            LocText.Of(GamesStrings.ResourceManager, nameof(GamesStrings.Cliffhanger)),
            LocText.Of(GamesStrings.ResourceManager, nameof(GamesStrings.LeapOfFaith)),
            LocText.Of(CoreStrings.ResourceManager, nameof(CoreStrings.AnyWayTheWindBlows)),
            LocText.Of(CoreStrings.ResourceManager, nameof(CoreStrings.SliceIsRight))
    ];

    public static readonly Module.GateType[] GateTypes =
    [
            Module.GateType.AirForceOne,
            Module.GateType.Cliffhanger,
            Module.GateType.LeapOfFaith,
            Module.GateType.AnyWayTheWindBlows,
            Module.GateType.SliceIsRight
    ];

    private static readonly LocText[] CieldalaesRoutes =
    [
            LocText.Of(GamesStrings.ResourceManager, nameof(GamesStrings.CieldalaesSeaRoute)),
            LocText.Of(GamesStrings.ResourceManager, nameof(GamesStrings.CieldalaesCaveRoute)),
            LocText.Of(GamesStrings.ResourceManager, nameof(GamesStrings.CieldalaesRiverRoute))
    ];

    private static readonly LocText[] SaucerRoutes =
    [
            LocText.Of(GamesStrings.ResourceManager, nameof(GamesStrings.EventSquareRoute)),
            LocText.Of(GamesStrings.ResourceManager, nameof(GamesStrings.WonderSquareRoute)),
            LocText.Of(GamesStrings.ResourceManager, nameof(GamesStrings.RoundSquareRoute))
    ];

    private static readonly LocText[] LeapStages =
    [
            LocText.Of(GamesStrings.ResourceManager, nameof(GamesStrings.TheFallOfBelahDia)),
            LocText.Of(GamesStrings.ResourceManager, nameof(GamesStrings.TheFallingCityOfNym)),
            LocText.Of(GamesStrings.ResourceManager, nameof(GamesStrings.Sylphstep))
    ];

    private static long lastNotifiedSlot = -1;
    private static long lastCheckedSecond = -1;

    static GoldSaucerGateTimeline()
    {
        Debug.Assert(GateTypes.Length == Names.Length);
        Debug.Assert(Predict(0) is { Kind: 0, Variant.English: "Cieldalaes: Sea Route" });
        Debug.Assert(Predict(14400) is { Kind: 1, Variant.English: "Round Square" });
        Debug.Assert(Predict(18000) is { Kind: 2, Variant.English: "The Falling City of Nym" });
        Debug.Assert(Predict(1200)
                            .Kind ==
                     3 &&
                     Predict(2400)
                            .Kind ==
                     4);
    }

    public static long Now
    {
        get
        {
            var server = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.GetServerTime();
            return server > 0 ? server : DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }
    }

    public static TimelineGate Predict(long slot)
    {
        var x = unchecked((uint)slot);
        uint y = 0, z = 0, w = 0;
        var gateDraw = Next(ref x, ref y, ref z, ref w) % 100;
        var variantDraw = Next(ref x, ref y, ref z, ref w);
        var minute = slot / SlotSeconds % 3;

        var kind = minute switch
        {
            0 => gateDraw < 32 ? 0 : gateDraw < 65 ? 1 : 2,
            1 => gateDraw < 45 ? 3 : gateDraw < 78 ? 4 : 0,
            _ => gateDraw < 12 ? 4 : gateDraw < 25 ? 2 : 0
        };

        var variant = kind switch
        {
            0 when minute == 1 => SaucerRoutes[variantDraw % 3],
            0 => CieldalaesRoutes[variantDraw % 3],
            1 => variantDraw % 14 < 7
                         ? LocText.Of(GamesStrings.ResourceManager, nameof(GamesStrings.RoundSquare))
                         : LocText.Of(GamesStrings.ResourceManager, nameof(GamesStrings.WonderSquareEast)),
            2 => LeapStages[variantDraw % 27 / 9],
            _ => LocText.Of(GamesStrings.ResourceManager, nameof(GamesStrings.EventSquare))
        };

        var entry = kind switch
        {
            2 => 480,
            3 or 4 => 120,
            _ => 600
        };

        var progress = kind switch
        {
            3 => 75,
            4 => 270,
            _ => 0
        };

        return new TimelineGate(slot, kind, Names[kind], variant, entry, progress);
    }

    public static TimelinePinned Current(long now)
    {
        var slot = now / SlotSeconds * SlotSeconds;
        var gate = Predict(slot);
        var elapsed = now - slot;
        if (elapsed < gate.EntrySeconds)
        {
            return new TimelinePinned(gate, TimelineState.Entry, slot + gate.EntrySeconds);
        }

        if (elapsed < gate.EntrySeconds + gate.InProgressSeconds)
        {
            return new TimelinePinned(gate, TimelineState.InProgress, slot + gate.EntrySeconds + gate.InProgressSeconds);
        }

        var next = slot + SlotSeconds;
        return new TimelinePinned(Predict(next), TimelineState.Coming, next);
    }

    public static bool IsShown(int filter, TimelineGate gate) => (filter & (1 << gate.Kind)) != 0;

    public static void Tick()
    {
        if (!C.GoldSaucerGates.TimelineNotifyOnEntry ||
            (C.GoldSaucerGates.TimelineQuietInDuty && (Svc.Condition[ConditionFlag.BoundByDuty] || Svc.Condition[ConditionFlag.BoundByDuty56])))
        {
            return;
        }

        var now = Now;
        if (now == lastCheckedSecond)
        {
            return;
        }

        lastCheckedSecond = now;
        var pinned = Current(now);
        if (pinned.State != TimelineState.Entry ||
            pinned.Gate.Slot == lastNotifiedSlot ||
            now - pinned.Gate.Slot > NotifyWindowSeconds ||
            !IsShown(C.GoldSaucerGates.TimelineGateFilter, pinned.Gate))
        {
            return;
        }

        lastNotifiedSlot = pinned.Gate.Slot;
        Svc.Chat.Print(Loc.Format(ChatStrings.XEntryIsOpenForXMinutesX,
                             pinned.Gate.Name.Localized, pinned.Gate.EntrySeconds / 60, pinned.Gate.Variant.Localized));
        if (C.GoldSaucerGates.TimelineNotifySound)
        {
            P.PlaySound();
        }
    }

    private static uint Next(ref uint x, ref uint y, ref uint z, ref uint w)
    {
        unchecked
        {
            var t = x ^ (x << 11);
            x = y;
            y = z;
            z = w;
            w = w ^ (w >> 19) ^ t ^ (t >> 8);
            return w;
        }
    }
}
