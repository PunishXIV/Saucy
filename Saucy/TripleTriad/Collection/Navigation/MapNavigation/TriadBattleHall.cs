using Saucy.Resources.Chat;
using Dalamud.Game.Text.SeStringHandling.Payloads;
namespace Saucy.TripleTriad;

internal static class TriadBattleHall
{
    public const uint TerritoryId = 579;

    public static string NavigationBlockedMessage => ChatStrings.TheBattlehallIsADutyFinderInstanceSaucyCannotPathThereEnterV;

    public static bool IsBattleHallTerritory(uint territoryId) => territoryId == TerritoryId;

    public static bool IsBattleHallLocation(MapLinkPayload location) =>
        IsBattleHallTerritory(location.TerritoryType.RowId);

    public static bool TryGetNpcInfo(TriadNpc npc, out GameNpcInfo? info)
    {
        info = null;
        if (npc == null)
        {
            return false;
        }

        return GameNpcDB.Get().mapNpcs.TryGetValue(npc.Id, out info);
    }

    public static bool IsBattleHallNpc(TriadNpc npc) =>
        TryGetNpcInfo(npc, out var info) && IsBattleHallNpc(info!);

    public static bool IsBattleHallNpc(GameNpcInfo info) =>
        info?.Location != null && IsBattleHallLocation(info.Location);

    public static bool ShouldBlockMapNavigation(TriadNpc? npc, MapLinkPayload? location) =>
        (npc != null && IsBattleHallNpc(npc)) ||
        (location != null && IsBattleHallLocation(location));

    public static void PrintNavigationBlocked() => Svc.Chat.PrintError(NavigationBlockedMessage);
}
