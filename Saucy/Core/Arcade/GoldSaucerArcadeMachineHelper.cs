using Saucy.Framework;
using Saucy.Resources.Chat;
using System;
using System.Collections.Generic;
namespace Saucy;

internal static class GoldSaucerArcadeMachineHelper
{
    internal static readonly GoldSaucerArcadeMachine[] All =
        Enum.GetValues<GoldSaucerArcadeMachine>();

    public static bool IsEnabled(GoldSaucerArcadeMachine machine) =>
        C.IsModuleEnabled(GetModuleName(machine));

    public static string GetModuleName(GoldSaucerArcadeMachine machine) =>
        machine switch
        {
            GoldSaucerArcadeMachine.Cuff => ModuleNames.CuffACur,
            GoldSaucerArcadeMachine.Limb => ModuleNames.OutOnALimb,
            GoldSaucerArcadeMachine.Miner => ModuleNames.FinerMiner,
            GoldSaucerArcadeMachine.Striker => ModuleNames.CrystalTowerStriker,
            GoldSaucerArcadeMachine.Toss => ModuleNames.MonsterToss,
            GoldSaucerArcadeMachine.Paw => ModuleNames.MooglesPaw,
            var _ => throw new ArgumentOutOfRangeException(nameof(machine))
        };

    public static string GetDisplayName(GoldSaucerArcadeMachine machine) =>
        machine switch
        {
            GoldSaucerArcadeMachine.Cuff => ModuleDisplayNames.CuffACur,
            GoldSaucerArcadeMachine.Limb => ModuleDisplayNames.OutOnALimb,
            GoldSaucerArcadeMachine.Miner => ModuleDisplayNames.FinerMiner,
            GoldSaucerArcadeMachine.Striker => ModuleDisplayNames.CrystalTowerStriker,
            GoldSaucerArcadeMachine.Toss => ModuleDisplayNames.MonsterToss,
            GoldSaucerArcadeMachine.Paw => ModuleDisplayNames.MooglesPaw,
            var _ => throw new ArgumentOutOfRangeException(nameof(machine))
        };

    public static bool AnyEnabled()
    {
        foreach (var machine in All)
        {
            if (IsEnabled(machine))
            {
                return true;
            }
        }

        return false;
    }

    public static string GetScope(GoldSaucerArcadeMachine machine) =>
        machine switch
        {
            GoldSaucerArcadeMachine.Cuff => ArcadeMachineScopes.Cuff,
            GoldSaucerArcadeMachine.Limb => ArcadeMachineScopes.Limb,
            GoldSaucerArcadeMachine.Miner => ArcadeMachineScopes.Miner,
            GoldSaucerArcadeMachine.Striker => ArcadeMachineScopes.Striker,
            GoldSaucerArcadeMachine.Toss => ArcadeMachineScopes.Toss,
            GoldSaucerArcadeMachine.Paw => ArcadeMachineScopes.Paw,
            var _ => throw new ArgumentOutOfRangeException(nameof(machine))
        };

    public static string GetDeclineStartThrottleKey(GoldSaucerArcadeMachine machine) => $"Saucy.{GetModuleName(machine)}.DeclineStart";

    public static void DisableConflictingModules(GoldSaucerArcadeMachine? keeping = null)
    {
        ChocoboBreeding.StableErrand.Stop();
        var enabling = keeping is { } kept ? GetDisplayName(kept) : ModuleDisplayNames.TripleTriad;
        ChocoboRacing.ChocoboRacingSession.StopForConflict(enabling);
        Mahjong.MahjongSession.StopForConflict(enabling);
        var disabled = new List<string>();

        foreach (var machine in All)
        {
            if (machine != keeping && IsEnabled(machine))
            {
                C.SetModuleEnabled(GetModuleName(machine), false);
                disabled.Add(GetDisplayName(machine));
            }
        }

        if (keeping != null && TriadRunSession.ModuleEnabled)
        {
            TriadRunSession.ModuleEnabled = false;
            disabled.Add(ModuleDisplayNames.TripleTriad);
        }

        if (disabled.Count == 0)
        {
            return;
        }

        if (disabled.Count == 2)
        {
            DuoLog.Warning(Loc.Format(ChatStrings.DisabledXAndXToEnableX, Loc.T(disabled[0]), Loc.T(disabled[1]), Loc.T(enabling)));
            return;
        }

        foreach (var name in disabled)
        {
            DuoLog.Warning(Loc.Format(ChatStrings.DisabledXToEnableX, Loc.T(name), Loc.T(enabling)));
        }
    }
}
