using ECommons.GameHelpers;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Saucy.Framework;
using Saucy.Resources.Chat;
using Saucy.Resources.Games;
using System;
using System.Numerics;
using static ECommons.GenericHelpers;
namespace Saucy.TripleTriad;

internal static unsafe class TriadOpenTournament
{
    public const uint OfficialBaseId = 1011061;
    public const uint PartyRefusalLogMessageRow = 4908; // You must leave your party first.
    public static readonly Vector3 OfficialPosition = new(-79.2615f, 0.0543141f, 66.7463f);

    private const long FirstSlotSeconds = 54000;
    private const long SlotSeconds = 7200;
    private const long SignUpSeconds = 1800;
    private const long SignUpMarginSeconds = 120;

    private const string ThrottleKey = "Saucy.TriadOpenTournament";
    private const int ClickCooldownMs = 1000;
    private const uint CloseResultButtonId = 44;
    private const uint LeaveButtonId = 20;
    private const int PlayerCount = 8;
    private const int FirstPlaceValueIndex = 2;
    private const int ValuesPerPlayer = 11;
    private const int RewardMgpValueIndex = 5;

    private static TriadRunMode? savedRunMode;
    private static string? result;
    private static uint place;
    private static uint mgp;

    public static bool IsInside => TriadBattleHall.IsOpenTournamentTerritory(Svc.ClientState.TerritoryType);

    public static long GetSlot(long now) => now - ((now - FirstSlotSeconds) % SlotSeconds);

    public static bool IsSignUpOpen(long now) => SecondsToSignUpEnd(now) > 0;

    public static long SecondsToSignUpEnd(long now) => GetSlot(now) + SignUpSeconds - SignUpMarginSeconds - now;

    public static long SecondsToNextSlot(long now) => GetSlot(now) + SlotSeconds - now;

    public static string SignUpStatus
    {
        get
        {
            var now = GoldSaucerGateTimeline.Now;
            return IsSignUpOpen(now)
                ? GamesStrings.SignUpIsOpenNow
                : Loc.Format(GamesStrings.NextSignUpAtX, DateTimeOffset.FromUnixTimeSeconds(GetSlot(now) + SlotSeconds).LocalDateTime.ToShortTimeString());
        }
    }

    public static void Begin()
    {
        savedRunMode = C.TriadRunMode;
        result = null;
        place = 0;
        mgp = 0;
        C.TriadRunMode = TriadRunMode.None;
        TriadRunSession.ClearDutyFinderDefer();
        TriadRunSession.ModuleEnabled = true;
    }

    public static void End()
    {
        if (savedRunMode is not { } runMode)
        {
            return;
        }

        TriadRunSession.StopAllAutomation(announce: false);
        C.TriadRunMode = runMode;
        savedRunMode = null;
        if (result == null)
        {
            return;
        }

        Svc.Chat.Print(result);
        C.UpdateStats(static stats =>
        {
            stats.TournamentsPlayed++;
            stats.TournamentFirstPlaces += place == 1 ? 1 : 0;
            stats.TournamentTopThrees += place <= 3 ? 1 : 0;
            stats.TournamentMGP += (int)mgp;
        });
        C.Save();
    }

    public static void TickInside()
    {
        if (SelectStringHelper.TryGetVisibleSelectString(out var cutsceneMenu))
        {
            if (EzThrottler.Throttle(ThrottleKey, ClickCooldownMs))
            {
                SelectStringHelper.TrySelectEntry(cutsceneMenu, 0);
            }

            return;
        }

        if (TryGetReadyWindow("TripleTriadTournamentReward", out var window))
        {
            if (window->AtkValuesCount > RewardMgpValueIndex)
            {
                mgp = window->AtkValues[RewardMgpValueIndex].UInt;
            }

            Click(window, LeaveButtonId);
        }
        else if (TryGetReadyWindow("TripleTriadTournamentResult", out window))
        {
            ReadResult(window);
            Click(window, CloseResultButtonId);
        }
    }

    private static void ReadResult(AtkUnitBase* window)
    {
        for (var player = 0; player < PlayerCount; player++)
        {
            var idx = FirstPlaceValueIndex + (player * ValuesPerPlayer);
            if (idx + 2 < window->AtkValuesCount && window->AtkValues[idx + 1].GetValueAsString() == Player.Name)
            {
                place = window->AtkValues[idx].UInt;
                result = Loc.Format(ChatStrings.OpenTournamentFinishedInPlaceXWithXPoints, place, window->AtkValues[idx + 2].UInt);
                return;
            }
        }
    }

    private static void Click(AtkUnitBase* window, uint buttonId)
    {
        if (EzThrottler.Throttle(ThrottleKey, ClickCooldownMs))
        {
            AddonButton.TryClick(window, buttonId);
        }
    }

    public static bool TryGetReadyWindow(string name, out AtkUnitBase* window) =>
        TryGetAddonByName(name, out window) && window->IsVisible && IsAddonReady(window);
}
