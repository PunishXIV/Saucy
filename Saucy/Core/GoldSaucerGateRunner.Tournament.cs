using ECommons.Throttlers;
using Lumina.Excel.Sheets;
using Saucy.Framework;
using Saucy.Resources.Chat;
using System;
using System.Collections.Generic;
namespace Saucy;

internal static unsafe partial class GoldSaucerGateRunner
{
    private const int TournamentJoinMinutes = 5;

    private static long handledTournamentSlot = -1;
    private static bool isTournamentNext;
    private static bool enteredTournament;
    private static bool tournamentsOnly;

    private static void TickTournament(DateTime now)
    {
        if (TriadOpenTournament.IsInside)
        {
            // A fixed time limit dropped long tournaments halfway through.
            deadlineUtc = DateTime.MaxValue;
            if (!enteredTournament)
            {
                enteredTournament = true;
                StopRoute();
                C.GoldSaucerGates.LastOpenTournamentSlot[Svc.PlayerState.ContentId] = handledTournamentSlot;
                TriadOpenTournament.Begin();
            }

            TriadOpenTournament.TickInside();
            return;
        }

        if (enteredTournament)
        {
            if (tournamentsOnly)
            {
                handledTournamentSlot = -1;
            }

            TriadOpenTournament.End();
            phase = Phase.Resume;
            deadlineUtc = now.AddSeconds(4);
            return;
        }

        // The pop-up only comes once the tournament fills up, which can take most of the sign-up time.
        if (WaitForPopUp(now, TriadBattleHall.OpenTournamentTerritoryId, TimeSpan.FromMinutes(1)))
        {
            PersonalSpace.KeepNear(TriadOpenTournament.OfficialPosition);
            return;
        }

        if (Svc.Targets.Target?.BaseId == TriadOpenTournament.OfficialBaseId && SelectStringHelper.TryGetVisibleSelectString(out var menu))
        {
            if (EzThrottler.Throttle("Saucy.GateRunner.TournamentMenu", 1000))
            {
                SelectStringHelper.TrySelectEntry(menu, 0);
            }

            return;
        }

        if (ObjectHelper.FindNearestByBaseId(TriadOpenTournament.OfficialBaseId) is { } official)
        {
            TalkTo(official, "Saucy.GateRunner.Tournament", now);
        }
        else
        {
            TravelToOfficial();
        }
    }

    // Without this a tournament the player queued for by hand is never played.
    private static void AdoptTournament()
    {
        StopRoute();
        isTournamentNext = false;
        enteredTournament = false;
        handledTournamentSlot = TriadOpenTournament.GetSlot(GoldSaucerGateTimeline.Now);
        phase = Phase.Tournament;
        deadlineUtc = DateTime.MaxValue;
    }

    private static void GiveUpTournament()
    {
        StopRoute();
        TriadOpenTournament.End();
        phase = Phase.Waiting;
        var reason = Svc.Party.Length > 1
            ? Svc.Data.GetExcelSheet<LogMessage>().GetRow(TriadOpenTournament.PartyRefusalLogMessageRow).Text.ToString()
            : string.Empty;
        Svc.Chat.Print($"{ChatStrings.CouldNotPlayTheOpenTournamentTryingTheNextOne} {reason}".TrimEnd());
    }

    private static long SecondsToTournament()
    {
        var seconds = GoldSaucerGateTimeline.Now;
        return !tournamentsOnly && !C.GoldSaucerGates.JoinOpenTournaments ? long.MaxValue
            : TriadOpenTournament.IsSignUpOpen(seconds) && !HasPlayedTournament(TriadOpenTournament.GetSlot(seconds)) ? 0
            : TriadOpenTournament.SecondsToNextSlot(seconds);
    }

    private static bool HasPlayedTournament(long slot) =>
        slot == handledTournamentSlot ||
        (!tournamentsOnly && C.GoldSaucerGates.LastOpenTournamentSlot.GetValueOrDefault(Svc.PlayerState.ContentId) == slot);

    private static bool TravelToOfficial() =>
        TravelTo(SaucerTerritoryId, TriadOpenTournament.OfficialPosition, TriadOpenTournament.OfficialBaseId, PersonalSpace.WaitRange);
}
