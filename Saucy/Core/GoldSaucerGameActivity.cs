using Dalamud.Game.ClientState.Conditions;
using Saucy.Cactpot;
using Saucy.Framework;
using Saucy.KeyboundBrawler;
using Saucy.OtherGames;

namespace Saucy;

internal static class GoldSaucerGameActivity
{
    public static bool IsAnyGamePlaying()
    {
        if (IsCuffSessionActive() ||
            IsLimbSessionActive() ||
            IsMinerSessionActive() ||
            IsTriadSessionActive() ||
            IsMiniCactpotSessionActive() ||
            IsJumboCactpotSessionActive() ||
            IsAirForceSessionActive() ||
            IsBrawlerSessionActive() ||
            ChocoboRacing.ChocoboRacingSession.IsActive ||
            ChocoboBreeding.StableErrand.IsRunning ||
            Mahjong.MahjongSession.IsActive ||
            GoldSaucerGateRunner.IsAtGate ||
            TriadBattlehallCup.IsTalking ||
            TriadCardTour.IsAtHallDoor ||
            TriadCupPrize.IsRunning ||
            IsGateAutoMovementActive())
        {
            return true;
        }

        return false;
    }

    private static bool IsArcadeMachineSessionActive(GoldSaucerArcadeMachine machine) =>
        GoldSaucerArcadeMachineHelper.IsEnabled(machine) &&
        (ArcadeMachineSession.IsInteractPending(machine) ||
         Svc.Condition[ConditionFlag.OccupiedInQuestEvent] ||
         GoldSaucerRewardHelper.IsVisible());

    private static bool IsCuffSessionActive() =>
        IsArcadeMachineSessionActive(GoldSaucerArcadeMachine.Cuff);

    private static bool IsLimbSessionActive() =>
        IsArcadeMachineSessionActive(GoldSaucerArcadeMachine.Limb);

    private static bool IsMinerSessionActive() =>
        IsArcadeMachineSessionActive(GoldSaucerArcadeMachine.Miner);

    private static bool IsTriadSessionActive() =>
        TriadRunSession.ModuleEnabled &&
        (TriadUiState.IsAutomationFlowActive() ||
         uiReaderGame.IsVisible ||
         TriadMapNavigation.IsNavigationActive ||
         TriadCardFarmSession.SessionActive);

    private static bool IsMiniCactpotSessionActive() =>
        C.IsModuleEnabled(ModuleNames.MiniCactpot) && CactpotSessionActivity.IsMiniActive;

    private static bool IsJumboCactpotSessionActive() =>
        C.IsModuleEnabled(ModuleNames.JumboCactpot) && CactpotSessionActivity.IsJumboActive;

    private static bool IsAirForceSessionActive() =>
        C.IsModuleEnabled(ModuleNames.AirForceOne) &&
        Svc.Condition[ConditionFlag.BoundByDuty95];

    internal static bool IsBrawlerSessionActive() =>
        C.IsModuleEnabled(ModuleNames.KeyboundBrawler) &&
        (KeyboundBrawlerAutomation.IsInActiveMinigame ||
         KeyboundBrawlerAutomation.KeyboundBrawlerAutoQueue && KeyboundBrawlerAutomation.IsAutoQueueFlowActive);

    private static bool IsGateAutoMovementActive()
    {
        if (GateDirector.IsInGate(Module.GateType.SliceIsRight) &&
            C.IsModuleEnabled(ModuleNames.SliceIsRight) &&
            C.GoldSaucerGates.SliceIsRightAutoMovement)
        {
            return true;
        }

        if (GateDirector.IsInGate(Module.GateType.AnyWayTheWindBlows) &&
            C.IsModuleEnabled(ModuleNames.AnyWayTheWindBlows) &&
            C.GoldSaucerGates.WindBlowsAutoMovement &&
            !AnyWayTheWindBlows.Stage.SafeSpot.On)
        {
            return true;
        }

        return false;
    }
}
