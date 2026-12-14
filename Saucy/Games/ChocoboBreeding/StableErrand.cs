using Dalamud.Game.ClientState.Conditions;
using ECommons.Automation;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Saucy.ChocoboRacing;
using Saucy.Framework;
using Saucy.IPC;
using Saucy.Resources.Chat;
using Saucy.Resources.Games;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using static ECommons.GenericHelpers;

namespace Saucy.ChocoboBreeding;

internal enum ErrandResult
{
    Stopped,
    Done,
    Failed,
}

internal static unsafe class StableErrand
{
    private const ushort ChocoboSquare = 388;
    private const ushort CentralShroud = 148;
    private const uint Trader = 1010488;
    private const uint Trainer = 1010465;
    private const uint Katering = 1010472;
    private const uint Feathertrader = 1011585;
    private const uint FormShop = 262491;
    private const uint TrainTalk = 721123;
    private const uint TeachTalk = 721124;
    private const uint UnlearnTalk = 721125;
    private const uint RetireTalk = 721128;
    private const uint RegisterTalk = 721126;
    private const uint CoverTalk = 721131;
    private const uint CollectTalk = 721132;
    private const uint CommenceTrainingText = 9038;
    private const uint SelectFeedText = 9042;
    private const uint SelectManualText = 9045;
    private const uint SelectChocoboText = 9074;
    private const uint AbilityWindowConfirmButton = 10;
    private const int MaxFeedPerPurchase = 99;
    private const int ShopRows = 40;
    private const int ShopCosts = 456;
    private const int ShopItemIds = 1066;
    private const int ShopRowIndexes = 1310;
    private const long StuckAfterMs = 60000;
    private const long PurchaseTimeoutMs = 15000;
    private const long PlayerDoneAfterMs = 2000;

    private static readonly Vector3 TraderPosition = new(-7.6f, 0f, -68.6f);
    private static readonly Vector3 TrainerPosition = new(-2.6f, 0f, -68.2f);
    private static readonly Vector3 KateringPosition = new(-53.2f, 0.3f, 69.4f);
    private static readonly Vector3 FeathertraderPosition = new(-53.2f, 0f, 66.1f);
    private static readonly uint[] RaceShops = [1769546, 1769547, 1769548];

    private static uint wantedItem;
    private static int wantedCount;
    private static int buyAmount;
    private static BreedingStep errand = new(BreedingStepKind.Done);
    private static bool playersTurn;
    private static bool retireAutomatically;
    private static int budget;
    private static int startBudget;
    private static long progressAt;
    private static long purchaseAt;
    private static uint purchaseItem;
    private static int purchasePrice;
    private static int purchaseCount;
    private static bool refreshWhenFree;
    private static bool picking;
    private static StableAction lastAction;
    private static Task? route;

    private static Dictionary<uint, (uint Shop, int Price)> Offers =>
        field ??= RaceShops
            .SelectMany(id => Svc.Data.GetExcelSheet<SpecialShop>().GetRow(id).Item
                .Where(offer => offer.ReceiveItems[0].Item.RowId != 0)
                .Select(offer => (Item: offer.ReceiveItems[0].Item.RowId, Shop: id, Price: (int)offer.ItemCosts[0].CurrencyCost)))
            .Append((Item: RaceChocobo.FirstForm, Shop: FormShop, Price: (int)Svc.Data.GetExcelSheet<Item>().GetRow(RaceChocobo.FirstForm).PriceMid))
            .ToDictionary(offer => offer.Item, offer => (offer.Shop, offer.Price));

    public static bool IsRunning { get; private set; }

    public static string Status { get; private set; } = string.Empty;

    public static ErrandResult Result { get; private set; }

    public static int Spent => startBudget - budget;

    public static bool IsAtTrainer =>
        Svc.ClientState.TerritoryType == ChocoboSquare && ObjectHelper.FindNearestByBaseId(Trainer) is { } npc && ObjectHelper.IsInInteractRange(npc);

    public static int PriceOf(uint item) => Offers[item].Price;

    public static bool CanStart =>
        !IsRunning && RaceChocobo.IsLoaded && RaceChocobo.CanRequest && Player.Interactable && !ChocoboRacingSession.IsActive;

    public static bool TryGetCost(BreedingStep step, out int cost)
    {
        cost = 0;
        switch (step.Kind)
        {
            case BreedingStepKind.UnlearnAbility:
            case BreedingStepKind.TeachDressage:
                cost = MissingPrice(RaceChocobo.DressageManual) +
                       (step.Kind == BreedingStepKind.UnlearnAbility ? MissingPrice(RaceChocobo.LetheWater) : 0);
                return true;
            case BreedingStepKind.Train:
                cost = RaceChocobo.TrainingPlan.Select((count, stat) => Math.Max(0, count - Count(RaceChocobo.FeedId(stat))) * PriceOf(RaceChocobo.FeedId(stat))).Sum();
                return RaceChocobo.TrainingPlan.Sum() > 0;
            case BreedingStepKind.BuyPermission:
                cost = Offers[RaceChocobo.PermissionId(step.Number, step.Female)].Price;
                return true;
            case BreedingStepKind.BuyFirstForm:
                cost = Offers[RaceChocobo.FirstForm].Price;
                return true;
            case BreedingStepKind.Cover:
                cost = RaceChocobo.CoveringFee(step.FormId, step.MateId);
                return true;
            case BreedingStepKind.Retire:
            case BreedingStepKind.Collect:
            case BreedingStepKind.Register:
                return true;
            default:
                return false;
        }
    }

    public static bool IsPaidInGil(BreedingStep step) => step.Kind is BreedingStepKind.Cover or BreedingStepKind.BuyFirstForm;

    public static bool CanAfford(BreedingStep step, int cost) =>
        (IsPaidInGil(step) ? InventoryManager.Instance()->GetGil() : ChocoboRaceReader.GetMgp()) >= cost;

    public static void Start(BreedingStep step) => Start(step, C.ChocoboRacing.RetireAutomatically);

    public static void Start(BreedingStep step, bool retire)
    {
        if (CanStart && TryGetCost(step, out var cost) && CanAfford(step, cost))
        {
            Begin(step, cost, retire);
        }
    }

    public static void GoToTrainer(BreedingStep wait)
    {
        if (CanStart)
        {
            Begin(wait, 0, false);
        }
    }

    private static void Begin(BreedingStep step, int cost, bool retire)
    {
        if (ChocoboRacingSession.IsEnabled)
        {
            ChocoboRacingSession.SetEnabled(false);
        }

        ChocoboRacingSession.DisableConflictingModules("Breeding", BreedingRun.IsOwnedByGateRunner && BreedingRun.IsBusy);

        errand = step;
        playersTurn = false;
        retireAutomatically = retire;
        Result = ErrandResult.Stopped;
        wantedItem = step.Kind switch
        {
            BreedingStepKind.BuyFirstForm => RaceChocobo.FirstForm,
            BreedingStepKind.BuyPermission => RaceChocobo.PermissionId(step.Number, step.Female),
            BreedingStepKind.Register => step.FormId,
            _ => RaceChocobo.DressageManual
        };
        wantedCount = Count(wantedItem) + 1;
        buyAmount = 1;
        budget = cost;
        startBudget = cost;
        purchaseAt = 0;
        refreshWhenFree = false;
        picking = false;
        CoveringWindow.Reset();
        NamingWindow.Reset();
        lastAction = StableAction.Done;
        progressAt = Environment.TickCount64;
        Status = string.Empty;
        IsRunning = true;
    }

    public static void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;
        Status = string.Empty;
        StopRoute();
    }

    public static void Tick()
    {
        if (!Svc.ClientState.IsLoggedIn)
        {
            Stop();
            return;
        }

        if (!IsRunning || !Player.Available || Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51])
        {
            return;
        }

        // Only advance text here: answering a question can retire the chocobo for good.
        if (playersTurn)
        {
            if (IsBusy())
            {
                progressAt = Environment.TickCount64;
                if (!IsQuestionVisible())
                {
                    TalkHelper.TryAdvance("Saucy.Stable.Talk");
                }
            }
            else if (Environment.TickCount64 - progressAt > PlayerDoneAfterMs)
            {
                RaceChocobo.Request();
                Stop();
            }

            return;
        }

        if (Svc.Condition[ConditionFlag.BoundByDuty56] || Environment.TickCount64 - progressAt > StuckAfterMs)
        {
            Fail(Svc.Condition[ConditionFlag.BoundByDuty56] ? "entered a duty" : $"no progress while: {lastAction}");
            return;
        }

        if (purchaseAt != 0 && !FinishPurchase())
        {
            return;
        }

        if (!RaceChocobo.IsLoaded)
        {
            return;
        }

        if (refreshWhenFree && !IsBusy())
        {
            refreshWhenFree = false;
            RaceChocobo.Request();
            return;
        }

        var action = NextAction();
        if (action != lastAction)
        {
            Svc.Log.Information($"[ChocoboBreeding] Errand: {action}");
            lastAction = action;
            progressAt = Environment.TickCount64;
        }

        if (action == StableAction.Done)
        {
            if (!IsBusy())
            {
                RaceChocobo.RefreshForms();
                Result = ErrandResult.Done;
                if (!BreedingRun.IsRunning)
                {
                    Svc.Chat.Print($"[Saucy] {GamesStrings.NextStep}: {RaceChocobo.Describe(RaceChocobo.GetSteps()[0])}");
                }

                Stop();
            }
            else
            {
                LeaveNpc();
            }

            return;
        }

        if (!HandleWindows(action) && !IsBusy())
        {
            GoToNpc(action);
        }
    }

    private static StableAction NextAction()
    {
        return errand.Kind switch
        {
            BreedingStepKind.Retire when !retireAutomatically => StableAction.OpenRetiring,
            BreedingStepKind.Retire => RaceChocobo.Progress.Rank == 0 ? StableAction.Done : StableAction.Retire,
            BreedingStepKind.Train => NextTrainingAction(),
            BreedingStepKind.Wait => IsAtTrainer ? StableAction.Done : StableAction.GoToTrainer,
            BreedingStepKind.BuyPermission => Count(wantedItem) >= wantedCount ? StableAction.Done : StableAction.BuyPermission,
            BreedingStepKind.BuyFirstForm => Count(wantedItem) >= wantedCount ? StableAction.Done : StableAction.BuyForm,
            BreedingStepKind.Register => RaceChocobo.Progress.Rank > 0 ? StableAction.Done : StableAction.Register,
            BreedingStepKind.Cover => HasForm(FormKind.Proof) ? StableAction.Done : StableAction.Cover,
            BreedingStepKind.Collect => HasForm(FormKind.Proof) ? StableAction.Collect : StableAction.Done,
            _ => ChocoboBreedingPlan.NextStableAction(RaceChocobo.LearnedAbility != 0, RaceChocobo.HasLearnedDressage,
                Count(RaceChocobo.LetheWater) > 0, Count(RaceChocobo.DressageManual) > 0)
        };
    }

    private static StableAction NextTrainingAction()
    {
        var plan = RaceChocobo.TrainingPlan;
        for (var stat = 0; stat < plan.Length; stat++)
        {
            wantedItem = RaceChocobo.FeedId(stat);
            buyAmount = Math.Min(plan[stat] - Count(wantedItem), MaxFeedPerPurchase);
            if (buyAmount > 0)
            {
                return StableAction.BuyFeed;
            }
        }

        var next = RaceChocobo.NextTrainedStat;
        if (next < 0)
        {
            return StableAction.Done;
        }

        wantedItem = RaceChocobo.FeedId(next);
        return StableAction.Train;
    }

    private static bool HasForm(FormKind kind) => RaceChocobo.GetForms().Any(form => form.Kind == kind);

    private static bool IsBuying(StableAction action) =>
        action is StableAction.BuyLethe or StableAction.BuyManual or StableAction.BuyPermission or StableAction.BuyForm or StableAction.BuyFeed;

    private static uint ItemToBuy(StableAction action) =>
        action == StableAction.BuyLethe ? RaceChocobo.LetheWater : wantedItem;

    private static bool HandleWindows(StableAction action)
    {
        if ((action is StableAction.Unlearn or StableAction.Teach or StableAction.Cover or StableAction.Register or StableAction.Retire or
                 StableAction.Train ||
             purchaseAt != 0) && IsBusy() && Svc.Targets.Target?.BaseId == NpcFor(action) &&
            SelectYesnoHelper.TryGetVisible(out var yesno))
        {
            if (EzThrottler.Throttle("Saucy.Stable.Yesno", 800))
            {
                AnswerQuestion(action, yesno);
            }

            return true;
        }

        if (TalkHelper.IsVisible())
        {
            TalkHelper.TryAdvance("Saucy.Stable.Talk");
            return true;
        }

        if (TryGetShop(out var shop))
        {
            if (purchaseAt == 0 && EzThrottler.Throttle("Saucy.Stable.Shop", 1000) && (!IsBuying(action) || !TryBuy(shop, ItemToBuy(action))))
            {
                shop->Close(true);
            }

            return true;
        }

        if (SelectStringHelper.TryGetVisibleSelectIconString(out var menu))
        {
            if (EzThrottler.Throttle("Saucy.Stable.Menu", 1000))
            {
                if (Svc.Targets.Target?.BaseId == NpcFor(action) && SelectStringHelper.TrySelectIconStringEntry(MenuEntry(action)))
                {
                    picking = action is StableAction.Teach or StableAction.Register or StableAction.Train;
                    refreshWhenFree = !IsBuying(action);
                    if (action == StableAction.OpenRetiring)
                    {
                        HandOver();
                    }
                }
                else
                {
                    Callback.Fire(&menu->AtkUnitBase, true, -1);
                }
            }

            return true;
        }

        return action switch
        {
            StableAction.Cover => CoveringWindow.Handle(errand),
            StableAction.Register => NamingWindow.Handle() || (picking && IsBusy() && PickFromBags(SelectChocoboText)),
            StableAction.Teach => picking && IsBusy() && HandleTeaching(),
            StableAction.Retire => IsBusy() && Svc.Targets.Target?.BaseId == Trainer && HandleFarewell(),
            StableAction.Train => picking && IsBusy() && HandleTraining(),
            _ => false
        };
    }

    private static bool HandleTraining()
    {
        if (!TryGetAddonByName<AtkUnitBase>("ChocoboBreedTraining", out var window) || !IsAddonReady(window))
        {
            return PickFromBags(SelectFeedText);
        }

        if (EzThrottler.Throttle("Saucy.Stable.Training", 1500))
        {
            Callback.Fire(window, true, 0);
        }

        return true;
    }

    private static bool HandleFarewell()
    {
        if (!SelectStringHelper.TryGetVisibleSelectString(out var menu))
        {
            return false;
        }

        if (EzThrottler.Throttle("Saucy.Stable.Farewell", 1000))
        {
            if (RetireDialogue.TrySayFarewell(menu))
            {
                refreshWhenFree = true;
                progressAt = Environment.TickCount64;
            }
            else
            {
                Svc.Log.Warning("[ChocoboBreeding] No matching farewell in the trainer's menu");
            }
        }

        return true;
    }

    private static bool IsQuestionVisible() =>
        SelectYesnoHelper.IsVisible() || SelectStringHelper.TryGetVisibleSelectString(out _) ||
        SelectStringHelper.TryGetVisibleSelectIconString(out _);

    private static void HandOver()
    {
        playersTurn = true;
        progressAt = Environment.TickCount64;
        Status = "Your turn: answer the trainer";
        Svc.Chat.Print(RaceChocobo.HasLearnedDressage
            ? $"{ChatStrings.ChocoboRetireYourTurn} {GamesStrings.PraiseDressageWhenYouRetireIt}"
            : ChatStrings.ChocoboRetireYourTurn);
    }

    private static void AnswerQuestion(StableAction action, AddonSelectYesno* yesno)
    {
        var prompt = new AddonMaster.SelectYesno(yesno).Text;
        var isExpected = action switch
        {
            StableAction.Cover => CoveringWindow.HasCommenced && Digits(prompt) == $"{budget}",
            StableAction.Register => NamingWindow.IsAskingAbout(prompt),
            StableAction.Retire => RaceChocobo.Progress.Rank >= ChocoboBreedingPlan.RetireRank && RetireDialogue.IsAskingToRetire(prompt),
            StableAction.Unlearn => NamesAbility(prompt, RaceChocobo.AbilityName(RaceChocobo.LearnedAbility)),
            StableAction.Teach => NamesAbility(prompt, RaceChocobo.ManualAbilityName(wantedItem)),
            StableAction.Train => SelectYesnoHelper.MatchesText(prompt, Svc.Data.GetExcelSheet<Addon>().GetRow(CommenceTrainingText).Text),
            _ => Numbers(prompt).Contains($"{purchasePrice}")
        };
        // Discarding the manual asks with the same ability name in the question.
        if (SelectYesnoHelper.IsBlockedSystemPrompt(yesno) || !isExpected)
        {
            Svc.Log.Warning($"[ChocoboBreeding] Left a question unanswered: {prompt}");
            return;
        }

        SelectYesnoHelper.PressYes(yesno);
        if (action == StableAction.Cover)
        {
            budget = 0;
        }

        refreshWhenFree = true;
        picking = false;
        progressAt = Environment.TickCount64;
    }

    private static string Digits(string text) => string.Concat(text.Where(char.IsAsciiDigit));

    private static IEnumerable<string> Numbers(string text) =>
        Regex.Matches(Regex.Replace(text, @"(?<=\d)[.,\u00A0\u202F ](?=\d{3})", string.Empty), @"\d+").Select(match => match.Value);

    private static bool NamesAbility(string prompt, string ability) =>
        ability.Length >= 3 && WithoutSpaces(prompt).Contains(WithoutSpaces(ability), StringComparison.OrdinalIgnoreCase);

    private static string WithoutSpaces(string text) => string.Concat(text.Where(character => !char.IsWhiteSpace(character)));

    private static bool HandleTeaching()
    {
        if (TryGetAddonByName<AtkUnitBase>("ChocoboBreedAbility", out var window) && IsAddonReady(window))
        {
            if (EzThrottler.Throttle("Saucy.Stable.Ability", 1500))
            {
                AddonButton.TryClick(window, AbilityWindowConfirmButton);
            }

            return true;
        }

        return PickFromBags(SelectManualText);
    }

    private static bool PickFromBags(uint entryText)
    {
        var context = AgentInventoryContext.Instance();
        if (TryGetAddonByName<AtkUnitBase>("ContextMenu", out var menu) && IsAddonReady(menu) && menu->IsVisible)
        {
            if (EzThrottler.Throttle("Saucy.Stable.ContextEntry", 800))
            {
                SelectEntry(context, menu, Svc.Data.GetExcelSheet<Addon>().GetRow(entryText).Text.ToString());
            }

            return true;
        }

        if (EzThrottler.Throttle("Saucy.Stable.ContextOpen", 1500) && RaceChocobo.TryFindSlot(wantedItem, out var bag, out var slot))
        {
            context->OpenForItemSlot(bag, slot, 0, AgentModule.Instance()->GetAgentByInternalId(AgentId.Inventory)->GetAddonId());
        }

        return true;
    }

    private static void SelectEntry(AgentInventoryContext* context, AtkUnitBase* menu, string wanted)
    {
        var index = 0;
        foreach (var param in context->EventParams)
        {
            if (param.Type is not (AtkValueType.String or AtkValueType.ManagedString))
            {
                continue;
            }

            if (param.GetValueAsString() == wanted)
            {
                Callback.Fire(menu, true, 0, index, 0, 0, 0);
                return;
            }

            index++;
        }

        menu->Close(true);
    }

    private static bool TryBuy(AtkUnitBase* shop, uint item)
    {
        var price = Offers[item].Price;
        var total = price * buyAmount;
        if (total > budget)
        {
            return false;
        }

        if (item == RaceChocobo.FirstForm)
        {
            return TryBuyForm(price);
        }

        for (var row = 0; row < ShopRows && ShopRowIndexes + row < shop->AtkValuesCount; row++)
        {
            if (shop->AtkValues[ShopItemIds + row].UInt != item)
            {
                continue;
            }

            if (shop->AtkValues[ShopCosts + row].UInt != price)
            {
                Fail($"the shop shows another price than {price}");
                return true;
            }

            budget -= total;
            purchasePrice = total;
            purchaseItem = item;
            purchaseCount = Count(item);
            purchaseAt = Environment.TickCount64;
            Callback.Fire(shop, true, 0, (int)shop->AtkValues[ShopRowIndexes + row].UInt, buyAmount);
            return true;
        }

        return false;
    }

    private static bool TryBuyForm(int price)
    {
        var shop = (ShopEventHandler*)EventFramework.Instance()->GetEventHandlerById(FormShop);
        for (var i = 0; shop != null && i < shop->VisibleItemsCount; i++)
        {
            var index = shop->VisibleItems[i];
            if (shop->Items[index].ItemId != RaceChocobo.FirstForm || shop->Items[index].PriceBuy != price)
            {
                continue;
            }

            budget -= price;
            purchasePrice = price;
            purchaseItem = RaceChocobo.FirstForm;
            purchaseCount = Count(RaceChocobo.FirstForm);
            purchaseAt = Environment.TickCount64;
            shop->BuyItemIndex = index;
            shop->ExecuteBuy(1);
            return true;
        }

        return false;
    }

    private static bool FinishPurchase()
    {
        if (Count(purchaseItem) > purchaseCount)
        {
            purchaseAt = 0;
            progressAt = Environment.TickCount64;
            return true;
        }

        if (Environment.TickCount64 - purchaseAt > PurchaseTimeoutMs)
        {
            Fail("the purchase did not arrive");
            return false;
        }

        HandleWindows(lastAction);
        return false;
    }

    private static uint NpcFor(StableAction action) => action switch
    {
        StableAction.BuyForm => Feathertrader,
        StableAction.Cover or StableAction.Collect => Katering,
        _ => IsBuying(action) ? Trader : Trainer
    };

    private static void GoToNpc(StableAction action)
    {
        var npcId = NpcFor(action);
        var (territory, position, travelling, arrived) = npcId switch
        {
            Katering => (CentralShroud, KateringPosition, "Travelling to Katering", "Talking to Katering"),
            Feathertrader => (CentralShroud, FeathertraderPosition, "Travelling to the feathertrader", "Buying at the feathertrader"),
            Trader => (ChocoboSquare, TraderPosition, "Travelling to Chocobo Square", "Buying at the tack & feed trader"),
            _ => (ChocoboSquare, TrainerPosition, "Travelling to Chocobo Square", "At the race chocobo trainer")
        };
        var npc = Svc.ClientState.TerritoryType == territory ? ObjectHelper.FindNearestByBaseId(npcId) : null;
        if (npc != null && ObjectHelper.IsInInteractRange(npc))
        {
            StopRoute();
            Status = arrived;
            ObjectHelper.TryInteractWithObject(npc, "Saucy.Stable.Npc");
            return;
        }

        Status = travelling;
        if (!MappingTheRealm.IsInstalled)
        {
            Fail("MappingTheRealm is missing");
            return;
        }

        if (Player.IsMoving)
        {
            progressAt = Environment.TickCount64;
        }

        if (route is { IsCompleted: false } || MappingTheRealm.IsPathing())
        {
            return;
        }

        if (EzThrottler.Throttle("Saucy.Stable.Route", 5000))
        {
            route = MappingTheRealm.PathToInteractable(territory, position, npcId);
        }
    }

    private static void LeaveNpc()
    {
        if (TalkHelper.IsVisible())
        {
            TalkHelper.TryAdvance("Saucy.Stable.Talk");
        }
        else if (TryGetShop(out var shop) && EzThrottler.Throttle("Saucy.Stable.Shop", 1000))
        {
            shop->Close(true);
        }
        else if (SelectStringHelper.TryGetVisibleSelectIconString(out var menu) && EzThrottler.Throttle("Saucy.Stable.Menu", 1000))
        {
            Callback.Fire(&menu->AtkUnitBase, true, -1);
        }
    }

    private static void Fail(string reason)
    {
        Svc.Log.Warning($"[ChocoboBreeding] Errand stopped: {reason}");
        if (!BreedingRun.IsRunning)
        {
            Svc.Chat.PrintError(ChatStrings.ChocoboErrandStopped);
        }

        Stop();
        Result = ErrandResult.Failed;
    }

    private static void StopRoute()
    {
        if (route is { IsCompleted: false })
        {
            MappingTheRealm.Stop();
        }

        route = null;
    }

    private static bool IsBusy() =>
        Svc.Condition[ConditionFlag.OccupiedInQuestEvent] || Svc.Condition[ConditionFlag.OccupiedInEvent] || !Player.Interactable;

    private static string MenuEntry(StableAction action) => action switch
    {
        StableAction.Train => Svc.Data.GetExcelSheet<CustomTalk>().GetRow(TrainTalk).MainOption.ToString(),
        StableAction.Unlearn => Svc.Data.GetExcelSheet<CustomTalk>().GetRow(UnlearnTalk).MainOption.ToString(),
        StableAction.Teach => Svc.Data.GetExcelSheet<CustomTalk>().GetRow(TeachTalk).MainOption.ToString(),
        StableAction.BuyForm => Svc.Data.GetExcelSheet<GilShop>().GetRow(FormShop).Name.ToString(),
        StableAction.Register => Svc.Data.GetExcelSheet<CustomTalk>().GetRow(RegisterTalk).MainOption.ToString(),
        StableAction.Cover => Svc.Data.GetExcelSheet<CustomTalk>().GetRow(CoverTalk).MainOption.ToString(),
        StableAction.Collect => Svc.Data.GetExcelSheet<CustomTalk>().GetRow(CollectTalk).MainOption.ToString(),
        StableAction.OpenRetiring or StableAction.Retire => Svc.Data.GetExcelSheet<CustomTalk>().GetRow(RetireTalk).MainOption.ToString(),
        _ => Svc.Data.GetExcelSheet<SpecialShop>().GetRow(Offers[ItemToBuy(action)].Shop).Name.ToString()
    };

    private static bool TryGetShop(out AtkUnitBase* shop) =>
        (TryGetAddonByName("ShopExchangeCurrency", out shop) && IsAddonReady(shop)) ||
        (TryGetAddonByName("Shop", out shop) && IsAddonReady(shop));

    private static int Count(uint item) => InventoryManager.Instance()->GetInventoryItemCount(item);

    private static int MissingPrice(uint item) => Count(item) > 0 ? 0 : Offers[item].Price;
}
