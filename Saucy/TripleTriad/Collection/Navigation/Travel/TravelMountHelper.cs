using Dalamud.Game.ClientState.Conditions;
using ECommons.Automation;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using Lumina.Excel.Sheets;
namespace Saucy.TripleTriad;

internal static class TravelMountHelper
{
    public static bool CanMountInCurrentTerritory() =>
        CanMountInTerritory(Svc.ClientState.TerritoryType);

    private static bool CanMountInTerritory(uint territoryId)
    {
        var row = Svc.Data.GetExcelSheet<TerritoryType>()?.GetRowOrDefault(territoryId);
        return row != null && row.Value.Mount;
    }

    public static bool TryDismount()
    {
        if (!Svc.Condition[ConditionFlag.Mounted])
        {
            return true;
        }

        if (Svc.Condition[ConditionFlag.Jumping] ||
            Svc.Condition[ConditionFlag.MountOrOrnamentTransition] ||
            Player.IsAnimationLocked ||
            !EzThrottler.Throttle("SaucyTravelDismount"))
        {
            return false;
        }

        Chat.ExecuteGeneralAction(23);
        return false;
    }
}
