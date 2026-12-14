using Dalamud.Game.ClientState.Conditions;
using ECommons.GameHelpers;
using Saucy.Framework;
using Saucy.Resources.Chat;
using System.Linq;
using static ECommons.GenericHelpers;
namespace Saucy.TripleTriad;

internal static unsafe partial class TriadBattlehallCup
{
    private const int MaxFailedNpcVisits = 2;

    private static bool isNpcVisit;
    private static bool hasOpponent;
    private static bool hasPlayedNpc;
    private static int failedNpcVisits;
    private static bool awaitsCupMatch;

    private static bool TryVisitNpc()
    {
        if (!C.TriadCupPlayNpcs || failedNpcVisits >= MaxFailedNpcVisits || !Player.Interactable || IsOccupied() || ChooseNpc() is not { } npcInfo)
        {
            return false;
        }

        if (!TriadBattlehallDoor.WalkToNpc(npcInfo))
        {
            return true;
        }

        var goal = TriadCardFarmSession.HasAllNpcRewardsOwned(npcInfo) ? TriadNavigationGoal.FarmMgp : TriadNavigationGoal.FarmCards;
        if (!TriadMapNavigation.TryTravelAndPlay(TriadNpcDB.Get().FindByID(npcInfo.npcId)!, goal))
        {
            failedNpcVisits = MaxFailedNpcVisits;
            return false;
        }

        isNpcVisit = true;
        hasOpponent = false;
        hasPlayedNpc = false;
        return true;
    }

    private static GameNpcInfo? ChooseNpc() =>
        GameNpcDB.Get().mapNpcs.Values
            .Where(info => TriadBattleHall.IsBattleHallNpc(info) && info.WorldPosition != null && TriadNpcDB.Get().FindByID(info.npcId) is { } npc && TriadNpcUnlockHelper.IsUnlocked(npc, out _))
            .OrderByDescending(TriadCardFarmSession.HasUnobtainedNpcRewards)
            .ThenByDescending(info => info.matchFee)
            .FirstOrDefault();

    private static void TickNpcVisit()
    {
        // The ending NPC run would decline the cup match like a leftover window of its own.
        if (IsCupRequestOpen())
        {
            EndNpcVisit();
            return;
        }

        TriadMatchRegistrationAutomation.TickMatching();
        hasOpponent |= Svc.Condition[ConditionFlag.WaitingForTripleTriadMatch];
        if (TriadUiState.IsBoardVisible() || TriadUiState.IsResultVisible())
        {
            hasPlayedNpc = true;
            if (hasOpponent || !IsOnMatchingList)
            {
                TriadRunSession.StopAfterCurrentMatch();
            }

            return;
        }

        if (hasOpponent || !IsOnMatchingList)
        {
            if (TryCloseNpcWindows())
            {
                EndNpcVisit();
            }
        }
        else if (!TriadRunSession.ModuleEnabled && !TriadMapNavigation.IsNavigationActive && !TriadUiState.IsAutomationFlowActive())
        {
            failedNpcVisits = hasPlayedNpc ? 0 : failedNpcVisits + 1;
            EndNpcVisit();
        }
    }

    private static bool IsCupRequestOpen() =>
        TriadOpenTournament.TryGetReadyWindow("TripleTriadRequest", out var request) &&
        request->AtkValuesCount > RequestTournamentValueIndex &&
        request->AtkValues[RequestTournamentValueIndex].Byte != 0;

    private static bool TryCloseNpcWindows()
    {
        if (TriadMapNavigation.IsNavigationActive)
        {
            TriadMapNavigation.CancelActiveNavigation();
        }

        if (TriadUiState.IsMatchRegistrationVisible())
        {
            return TriadOpenTournament.TryGetReadyWindow("TripleTriadRequest", out _) && TriadMatchRegistrationAutomation.TryDismiss();
        }

        if (SelectStringHelper.TryGetVisibleSelectString(out var menu))
        {
            menu->AtkUnitBase.FireCallbackInt(-1);
            return false;
        }

        if (SelectStringHelper.TryGetVisibleSelectIconString(out var iconMenu))
        {
            iconMenu->AtkUnitBase.FireCallbackInt(-1);
            return false;
        }

        if (SelectYesnoHelper.TryGetTriadYesno(out var yesno))
        {
            SelectYesnoHelper.PressNo(yesno);
            return false;
        }

        return !TalkHelper.TryAdvance($"{ThrottleKey}.Talk") && !TalkHelper.IsVisible();
    }

    private static void StopVisitsAfterMissedMatch()
    {
        if (!awaitsCupMatch)
        {
            return;
        }

        awaitsCupMatch = false;
        failedNpcVisits = MaxFailedNpcVisits;
        Svc.Chat.PrintError(ChatStrings.NoMoreNPCMatchesWhileWaiting);
    }

    private static void EndNpcVisit()
    {
        isNpcVisit = false;
        awaitsCupMatch = hasOpponent;
        TriadRunSession.StopAllAutomation(announce: false);
        C.TriadRunMode = TriadRunMode.None;
        isTriadOn = false;
        TurnTriadOn();
    }
}
