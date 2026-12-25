using Dalamud.Game.ClientState.Conditions;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using ECommons.UIHelpers.AtkReaderImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Saucy.ChocoboBreeding;
using Saucy.Framework;
using Saucy.IPC;
using Saucy.Resources.Chat;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using static ECommons.GenericHelpers;
namespace Saucy.TripleTriad;

internal static unsafe class TriadSpareCards
{
    private const uint GoldSaucerTerritoryId = 144;
    private const uint SellCardsTalkId = 721135; // CustomTalk "Selling Cards for MGP"
    private const uint PackUiCategory = 61;
    private const uint OpenBoxItemAction = 2120;
    private const uint MgpCap = 9_999_999;
    private const int CopiesWorthATrip = 5;
    private const int MaxTries = 3;
    private const int PackIntervalMs = 2000;
    private const int ClickMs = 1500;
    private const int SellClickMs = 500;
    private const int LimitMinutes = 5;
    private const int PrepLimitMinutes = 2;
    private const float WalkRange = 15f;
    private const string ThrottleKey = "Saucy.SpareCards";
    private const uint CardSquareTraderId = 1010478;
    private static readonly uint[] TraderIds = [CardSquareTraderId, 1016294, 1016296];
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan DialogWindow = TimeSpan.FromSeconds(3);

    private static HashSet<uint>? packIds;
    private static readonly Dictionary<uint, int> packFailures = [];
    private static readonly Dictionary<uint, DateTime> packPausedUntil = [];
    private static (uint ItemId, uint Count) lastPack;
    private static readonly Dictionary<uint, int> sellTries = [];
    private static uint pendingItemId;
    private static int pendingQuantity;
    private static DateTime pendingUntilUtc;
    private static int soldMgp;

    private static Task? route;
    private static DateTime deadlineUtc;
    private static DateTime prepUntilUtc;
    private static DateTime retryAfterUtc;
    private static bool hasTalked;
    private static DateTime closeSentUtc;

    public static bool IsRunning { get; private set; }

    public static bool ShouldVisitTrader
    {
        get
        {
            if (!C.SellSpareTriadCards || IsRunning || DateTime.UtcNow < retryAfterUtc)
            {
                return false;
            }

            if (EzThrottler.Throttle($"{ThrottleKey}.Count", 5000))
            {
                field = ReadMgp() < MgpCap && CountSpareCopies() >= CopiesWorthATrip && MappingTheRealm.IsInstalled;
            }

            return field;
        }

        private set;
    }

    public static void StartFromButton()
    {
        if (IsRunning || !MappingTheRealm.IsInstalled)
        {
            Start();
            return;
        }

        GoldSaucerGateRunner.Stop();
        if (BreedingRun.IsRunning)
        {
            BreedingRun.Stop();
        }

        TriadBattlehallCup.Stop();
        TriadCardTour.Stop();
        TriadCupPrize.Stop();
        GoldSaucerArcadeMachineHelper.DisableConflictingModules();
        TriadRunSession.StopAllAutomation(announce: false);
        Start();
    }

    public static void Start()
    {
        if (IsRunning)
        {
            return;
        }

        if (!MappingTheRealm.IsInstalled)
        {
            Svc.Chat.PrintError(ChatStrings.InstallOrUpdateMappingTheRealmToTravelToNPCsFromSaucy);
            return;
        }

        route = null;
        hasTalked = false;
        closeSentUtc = default;
        ShouldVisitTrader = false;
        soldMgp = 0;
        sellTries.Clear();
        deadlineUtc = DateTime.UtcNow.AddMinutes(LimitMinutes);
        prepUntilUtc = DateTime.UtcNow.AddMinutes(PrepLimitMinutes);
        IsRunning = true;
        Svc.Chat.Print(ChatStrings.GoingToTheTripleTriadTraderToSellSpareCards);
    }

    public static void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;
        if (route is { IsCompleted: false })
        {
            MappingTheRealm.Stop();
        }

        route = null;
        TriadBattlehallDoor.StopWalk();
    }

    public static void Tick()
    {
        if (!C.SellSpareTriadCards)
        {
            Stop();
            return;
        }

        if (Svc.Condition[ConditionFlag.BetweenAreas] || !Player.Available)
        {
            return;
        }

        if (TickSellWindow())
        {
            return;
        }

        if (IsRunning)
        {
            TickTrip();
        }
        else
        {
            TickOpenPacks();
        }
    }

    private static void TickOpenPacks()
    {
        if (!EzThrottler.Throttle($"{ThrottleKey}.Pack", PackIntervalMs) || !TriadCardAutoRegister.CanUseItemsNow())
        {
            return;
        }

        var inventory = InventoryManager.Instance();
        if (inventory == null)
        {
            return;
        }

        foreach (var itemId in GetPackIds())
        {
            var count = (uint)inventory->GetInventoryItemCount(itemId);
            if (count == 0 || packPausedUntil.GetValueOrDefault(itemId) > DateTime.UtcNow)
            {
                continue;
            }

            if (lastPack != (itemId, count))
            {
                packFailures[itemId] = 0;
            }
            else if ((packFailures[itemId] = packFailures.GetValueOrDefault(itemId) + 1) >= MaxTries)
            {
                packFailures[itemId] = 0;
                packPausedUntil[itemId] = DateTime.UtcNow + RetryDelay;
                lastPack = default;
                continue;
            }

            lastPack = (itemId, count);
            Svc.Log.Info($"[Saucy] Opening Triple Triad card pack {itemId} ({count} left).");
            AgentInventoryContext.Instance()->UseItem(itemId);
            return;
        }

        if (!TriadCardTour.IsRunning)
        {
            TriadCardAutoRegister.TryRegisterNext(all: true);
        }
    }

    public static bool HasPackToOpen
    {
        get
        {
            var inventory = InventoryManager.Instance();
            return C.SellSpareTriadCards && inventory != null &&
                   GetPackIds().Any(id => inventory->GetInventoryItemCount(id) > 0 && packPausedUntil.GetValueOrDefault(id) <= DateTime.UtcNow);
        }
    }

    private static bool HasPrepWork() => HasPackToOpen || TriadCardAutoRegister.HasCardToRegister(all: true);

    private static HashSet<uint> GetPackIds() =>
        packIds ??=
        [
            .. Svc.Data.GetExcelSheet<Item>()
                .Where(item => item.ItemUICategory.RowId == PackUiCategory &&
                               item.ItemAction.ValueNullable?.Action.RowId == OpenBoxItemAction)
                .Select(item => item.RowId)
        ];

    private static bool TickSellWindow()
    {
        if (TryGetReady("ShopCardDialog", out var dialog))
        {
            TickQuantityDialog(dialog);
            return true;
        }

        if (!TryGetReady("TripleTriadCoinExchange", out var list))
        {
            sellTries.Clear();
            return false;
        }

        if (!EzThrottler.Throttle($"{ThrottleKey}.Sell"))
        {
            return true;
        }

        var reader = new ReaderTripleTriadCoinExchange(list);
        var room = MgpCap - Math.Min(ReadMgp(), MgpCap);
        var entries = reader.Entries;
        for (var row = 0; row < entries.Count; row++)
        {
            var entry = entries[row];
            if (FindCard(entry.Id) is not { } card || !IsSpare(card) || entry.Count == 0 ||
                sellTries.GetValueOrDefault(card.ItemId) >= MaxTries)
            {
                continue;
            }

            var quantity = (int)Math.Min(entry.Count, room / (uint)card.SaleValue);
            if (quantity <= 0)
            {
                continue;
            }

            sellTries[card.ItemId] = sellTries.GetValueOrDefault(card.ItemId) + 1;
            pendingItemId = card.ItemId;
            pendingQuantity = quantity;
            pendingUntilUtc = DateTime.UtcNow + DialogWindow;
            Fire(list, (uint)row, unsigned: true);
            return true;
        }

        if (IsRunning && closeSentUtc == default)
        {
            closeSentUtc = DateTime.UtcNow;
            list->FireCallbackInt(-1);
        }
        else if (IsRunning && DateTime.UtcNow - closeSentUtc > DialogWindow)
        {
            list->Close(true);
        }

        return true;
    }

    // List rows may not match the reader order: check the dialog's own item id so an unregistered card is never sold.
    private static void TickQuantityDialog(AtkUnitBase* dialog)
    {
        if (pendingQuantity <= 0 || DateTime.UtcNow > pendingUntilUtc)
        {
            return;
        }

        var quantity = pendingQuantity;
        pendingQuantity = 0;
        var itemId = dialog->AtkValuesCount > 6 ? dialog->AtkValues[1].UInt : 0;
        var owned = dialog->AtkValuesCount > 6 ? dialog->AtkValues[6].UInt : 0;
        if (itemId != pendingItemId || FindCard(itemId) is not { } card || !IsSpare(card) || quantity > owned)
        {
            Svc.Log.Warning($"[Saucy] Card Buyer opened item {itemId} (x{owned}), expected {pendingItemId} x{quantity}; cancelling.");
            dialog->FireCallbackInt(-1);
            return;
        }

        Svc.Log.Info($"[Saucy] Selling {quantity}x Triple Triad card {card.CardId} (item {itemId}) for {quantity * card.SaleValue} MGP.");
        soldMgp += quantity * card.SaleValue;
        Fire(dialog, (uint)quantity, unsigned: false);
        EzThrottler.Throttle($"{ThrottleKey}.Sell", SellClickMs, true);
    }

    private static void TickTrip()
    {
        if (MappingTheRealm.IsWaitingForMap())
        {
            deadlineUtc = DateTime.UtcNow.AddMinutes(LimitMinutes);
        }

        if (DateTime.UtcNow > deadlineUtc)
        {
            Finish(ChatStrings.CouldNotReachTheTripleTriadTrader);
            return;
        }

        var target = Svc.Targets.Target;
        if (target != null && TraderIds.Contains(target.BaseId) && TickTalk())
        {
            return;
        }

        if (Svc.Condition[ConditionFlag.OccupiedInQuestEvent])
        {
            return;
        }

        if (hasTalked)
        {
            if (soldMgp > 0)
            {
                Svc.Chat.Print(Loc.Format(ChatStrings.SoldSpareTripleTriadCardsForXMGP, soldMgp));
            }

            retryAfterUtc = DateTime.UtcNow + RetryDelay;
            Stop();
            return;
        }

        if (route == null && DateTime.UtcNow < prepUntilUtc && HasPrepWork())
        {
            TickOpenPacks();
            return;
        }

        TickTravel();
    }

    private static bool TickTalk()
    {
        hasTalked |= Svc.Condition[ConditionFlag.OccupiedInQuestEvent];
        var sellText = Svc.Data.GetExcelSheet<CustomTalk>().GetRow(SellCardsTalkId).MainOption;
        var hasSold = closeSentUtc != default;
        if (SelectStringHelper.TryGetVisibleSelectString(out var menu))
        {
            if (EzThrottler.Throttle($"{ThrottleKey}.Menu", ClickMs) && (hasSold || !SelectStringHelper.TrySelectEntryByText(menu, sellText)))
            {
                menu->AtkUnitBase.FireCallbackInt(-1);
            }

            return true;
        }

        if (SelectStringHelper.TryGetVisibleSelectIconString(out var iconMenu))
        {
            if (EzThrottler.Throttle($"{ThrottleKey}.Menu", ClickMs) && (hasSold || !SelectStringHelper.TrySelectIconStringEntry(sellText.ExtractText())))
            {
                iconMenu->AtkUnitBase.FireCallbackInt(-1);
            }

            return true;
        }

        return TalkHelper.TryAdvance($"{ThrottleKey}.Talk") || TalkHelper.IsVisible();
    }

    private static void TickTravel()
    {
        var trader = TraderIds.Select(id => ObjectHelper.FindNearestByBaseId(id)).FirstOrDefault(npc => npc != null);
        if (route is null or { IsCompleted: true } && trader != null && Player.DistanceTo(trader) < WalkRange)
        {
            TriadBattlehallDoor.WalkAndTalk(trader);
        }
        else if (route == null && Player.Interactable && !MappingTheRealm.IsPathing())
        {
            var position = LayoutPositions.Get(GoldSaucerTerritoryId, CardSquareTraderId);
            deadlineUtc = DateTime.UtcNow.AddMinutes(LimitMinutes);
            route = position == Vector3.Zero
                ? Task.CompletedTask
                : MappingTheRealm.PathToInteractable(GoldSaucerTerritoryId, position, CardSquareTraderId);
        }
        else if (route is { IsCompleted: true })
        {
            Finish(ChatStrings.CouldNotReachTheTripleTriadTrader);
        }
    }

    private static void Finish(string error)
    {
        Svc.Chat.PrintError(error);
        retryAfterUtc = DateTime.UtcNow + RetryDelay;
        Stop();
    }

    private static int CountSpareCopies()
    {
        var inventory = InventoryManager.Instance();
        if (inventory == null)
        {
            return 0;
        }

        var cardDb = GameCardDB.Get();
        var copies = 0;
        foreach (var type in TriadCardAutoRegister.Containers)
        {
            var container = inventory->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded)
            {
                continue;
            }

            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot != null && slot->ItemId != 0 && cardDb.FindByItemId(slot->ItemId) is { } card && IsSpare(card))
                {
                    copies += slot->Quantity;
                }
            }
        }

        return copies;
    }

    private static bool IsSpare(GameCardInfo card) => card.SaleValue > 0 && TriadMemoryReads.TryIsCardOwned(card.CardId);

    private static GameCardInfo? FindCard(uint id) =>
        GameCardDB.Get().FindByItemId(id) ?? GameCardDB.Get().FindById((int)id);

    private static uint ReadMgp()
    {
        var inventory = InventoryManager.Instance();
        return inventory == null ? MgpCap : inventory->GetGoldSaucerCoin();
    }

    private static bool TryGetReady(string name, out AtkUnitBase* addon) =>
        TryGetAddonByName(name, out addon) && addon->IsVisible && IsAddonReady(addon);

    private static void Fire(AtkUnitBase* addon, uint second, bool unsigned)
    {
        var values = stackalloc AtkValue[2];
        values[0].SetInt(0);
        if (unsigned)
        {
            values[1].SetUInt(second);
        }
        else
        {
            values[1].SetInt((int)second);
        }

        addon->FireCallback(2, values, true);
    }
}
