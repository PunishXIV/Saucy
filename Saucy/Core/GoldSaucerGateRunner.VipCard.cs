using ECommons.GameHelpers;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Saucy.Resources.Chat;
using System;
using System.Linq;
namespace Saucy;

internal static unsafe partial class GoldSaucerGateRunner
{
    private const uint VipCardItemId = 14947;
    private const int VipCardSettleSeconds = 2;
    private const int VipCardRetryMs = 6000;
    private const int VipCardSeconds = 20;
    private static readonly TimeSpan VipCardPause = TimeSpan.FromHours(2);

    private static DateTime vipCardSinceUtc;
    private static DateTime vipCardPausedUntilUtc;
    private static int vipCardsBefore;

    // shortcut: ShowDebugUi keeps this hidden until a card was seen working in game.
    private static bool ShouldUseVipCard() =>
        C.ShowDebugUi &&
        C.GoldSaucerGates.UseVipCards &&
        !tournamentsOnly &&
        IsInGoldSaucer &&
        DateTime.UtcNow >= vipCardPausedUntilUtc &&
        !HasMgpBonus() &&
        CountVipCards() > 0;

    private static int CountVipCards()
    {
        var inventory = InventoryManager.Instance();
        return inventory == null ? 0 : inventory->GetInventoryItemCount(VipCardItemId);
    }

    // A card replaces the free company's Jackpot, so that one counts as a bonus too.
    private static bool HasMgpBonus() =>
        Svc.Objects.LocalPlayer is not { } player ||
        player.StatusList.Any(static status => status.StatusId is
            902 or // Jackpot
            1079); // Gold Saucer VIP Card

    private static void TickVipCard(DateTime now)
    {
        // Without the pause a card whose bonus is not seen would be followed by the next one, until all are gone.
        if (CountVipCards() < vipCardsBefore)
        {
            vipCardPausedUntilUtc = now + VipCardPause;
            phase = Phase.Waiting;
            return;
        }

        if (!ShouldUseVipCard())
        {
            phase = Phase.Waiting;
            return;
        }

        if (now - vipCardSinceUtc < TimeSpan.FromSeconds(VipCardSettleSeconds) || Player.IsMoving || !TriadCardAutoRegister.CanUseItemsNow())
        {
            return;
        }

        if (EzThrottler.Throttle("Saucy.GateRunner.VipCard", VipCardRetryMs))
        {
            Svc.Log.Info("[GateRunner] Using a Gold Saucer VIP Card.");
            AgentInventoryContext.Instance()->UseItem(VipCardItemId);
        }
    }

    private static void GiveUpVipCard(DateTime now)
    {
        vipCardPausedUntilUtc = now + VipCardPause;
        phase = Phase.Waiting;
        Svc.Chat.Print(ChatStrings.CouldNotUseAVipCard);
    }
}
