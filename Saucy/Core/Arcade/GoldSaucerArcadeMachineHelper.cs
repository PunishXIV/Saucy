using Saucy.Framework;
using Saucy.Resources.Chat;
using System;
using System.Collections.Generic;
namespace Saucy;

internal static class GoldSaucerArcadeMachineHelper
{
    internal static readonly GoldSaucerArcadeMachine[] All =
        [GoldSaucerArcadeMachine.Cuff, GoldSaucerArcadeMachine.Limb, GoldSaucerArcadeMachine.Miner];

    public static bool IsEnabled(GoldSaucerArcadeMachine machine) =>
        C.IsModuleEnabled(GetModuleName(machine));

    public static string GetModuleName(GoldSaucerArcadeMachine machine) =>
        machine switch
        {
            GoldSaucerArcadeMachine.Cuff => ModuleNames.CuffACur,
            GoldSaucerArcadeMachine.Limb => ModuleNames.OutOnALimb,
            GoldSaucerArcadeMachine.Miner => ModuleNames.FinerMiner,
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
            var _ => throw new ArgumentOutOfRangeException(nameof(machine))
        };

    public static string GetDeclineStartThrottleKey(GoldSaucerArcadeMachine machine) =>
        machine switch
        {
            GoldSaucerArcadeMachine.Cuff => "Saucy.CuffACur.DeclineStart",
            GoldSaucerArcadeMachine.Limb => "Saucy.OutOnALimb.DeclineStart",
            GoldSaucerArcadeMachine.Miner => "Saucy.FinerMiner.DeclineStart",
            var _ => throw new ArgumentOutOfRangeException(nameof(machine))
        };

    public static void DisableConflictingModules(GoldSaucerArcadeMachine? keeping = null)
    {
        ChocoboBreeding.StableErrand.Stop();
        var enabling = keeping switch
        {
            GoldSaucerArcadeMachine.Cuff => ModuleDisplayNames.CuffACur,
            GoldSaucerArcadeMachine.Limb => ModuleDisplayNames.OutOnALimb,
            GoldSaucerArcadeMachine.Miner => ModuleDisplayNames.FinerMiner,
            var _ => ModuleDisplayNames.TripleTriad
        };
        ChocoboRacing.ChocoboRacingSession.StopForConflict(enabling);
        Mahjong.MahjongSession.StopForConflict(enabling);
        var disabled = new List<string>();

        if (keeping != GoldSaucerArcadeMachine.Cuff &&
            IsEnabled(GoldSaucerArcadeMachine.Cuff))
        {
            C.SetModuleEnabled(ModuleNames.CuffACur, false);
            disabled.Add(ModuleDisplayNames.CuffACur);
        }

        if (keeping != GoldSaucerArcadeMachine.Limb &&
            IsEnabled(GoldSaucerArcadeMachine.Limb))
        {
            C.SetModuleEnabled(ModuleNames.OutOnALimb, false);
            disabled.Add(ModuleDisplayNames.OutOnALimb);
        }

        if (keeping != GoldSaucerArcadeMachine.Miner &&
            IsEnabled(GoldSaucerArcadeMachine.Miner))
        {
            C.SetModuleEnabled(ModuleNames.FinerMiner, false);
            disabled.Add(ModuleDisplayNames.FinerMiner);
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

        var enabledLabel = keeping switch
        {
            GoldSaucerArcadeMachine.Cuff => ModuleDisplayNames.CuffACur,
            GoldSaucerArcadeMachine.Limb => ModuleDisplayNames.OutOnALimb,
            GoldSaucerArcadeMachine.Miner => ModuleDisplayNames.FinerMiner,
            var _ => ModuleDisplayNames.TripleTriad
        };

        if (disabled.Count == 2)
        {
            DuoLog.Warning(Loc.Format(ChatStrings.DisabledXAndXToEnableX, Loc.T(disabled[0]), Loc.T(disabled[1]), Loc.T(enabledLabel)));
            return;
        }

        foreach (var name in disabled)
        {
            DuoLog.Warning(Loc.Format(ChatStrings.DisabledXToEnableX, Loc.T(name), Loc.T(enabledLabel)));
        }
    }
}
