using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.Automation;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Saucy.Framework;
using Saucy.IPC;
using Saucy.Resources.Chat;
using System;
using static ECommons.GenericHelpers;
using Callback = ECommons.Automation.Callback;
namespace Saucy;

internal static unsafe class AutoRetainerPause
{
    private const uint SummoningBellBaseId = 196630;

    // City summoning bells
    public static readonly uint[] CityBellBaseIds = [2000401, 2000441];
    private const float BellInteractRange = 6f;
    private const int HandlingTimeoutSeconds = 120;

    private static readonly string[] RetainerAddonsToClose =
    [
        "RetainerTaskResult",
        "RetainerTaskAsk",
        "RetainerSell",
        "RetainerItemTransferProgress",
        "RetainerItemTransferList",
        "SelectYesno",
        "SelectString",
        "RetainerList"
    ];

    private static bool bellInteracted;
    private static bool autoRetainerEnableSent;
    private static bool autoRetainerBusySeen;
    private static bool closingUi;
    private static DateTime handlingStartedUtc;

    public static bool IsHandling { get; private set; }

    public static bool IsBlocking => IsHandling || RetainerBellTrip.IsActive;

    public static bool HasBellInRange() => FindNearbySummoningBell() != null;

    public static void Tick()
    {
        if (!IsHandling)
        {
            return;
        }

        if (!AutoRetainerIpc.IsInstalled)
        {
            Reset(forceStopAutoRetainer: true);
            return;
        }

        TickHandling();
    }

    public static void BeginAtBell()
    {
        if (IsHandling || !AutoRetainerIpc.IsInstalled)
        {
            return;
        }

        BeginHandling();
    }

    public static void Stop()
    {
        if (IsHandling && Svc.Framework.IsInFrameworkUpdateThread)
        {
            Reset(forceStopAutoRetainer: true);
        }
    }

    private static void BeginHandling()
    {
        IsHandling = true;
        bellInteracted = false;
        autoRetainerEnableSent = false;
        autoRetainerBusySeen = false;
        closingUi = false;
        handlingStartedUtc = DateTime.UtcNow;
    }

    private static void TickHandling()
    {
        if (AutoRetainerIpc.IsBusyNow() && !closingUi)
        {
            handlingStartedUtc = DateTime.UtcNow;
        }

        if ((DateTime.UtcNow - handlingStartedUtc).TotalSeconds > HandlingTimeoutSeconds)
        {
            Svc.Chat.Print(ChatStrings.AutoRetainerPauseTimedOutResumingAutomation);
            if (closingUi || !bellInteracted)
            {
                Reset(forceStopAutoRetainer: true);
                return;
            }

            // Closing a retainer's menu reopens the list, so closing each window once left the player at the bell.
            autoRetainerBusySeen = true;
            handlingStartedUtc = DateTime.UtcNow;
            TickClosingUi();
            return;
        }

        if (!bellInteracted)
        {
            var bell = FindNearbySummoningBell();
            if (bell != null && ObjectHelper.TryInteractWithObject(bell, "Saucy.AutoRetainer.Bell"))
            {
                bellInteracted = true;
            }

            return;
        }

        if (!closingUi && !autoRetainerEnableSent &&
            Svc.Condition[ConditionFlag.OccupiedSummoningBell] &&
            AutoRetainerIpc.AreAnyRetainersReady())
        {
            Chat.ExecuteCommand("/autoretainer e");
            autoRetainerEnableSent = true;
            return;
        }

        if (autoRetainerEnableSent && AutoRetainerIpc.IsBusyNow())
        {
            autoRetainerBusySeen = true;
        }

        // As AutoDuty does: AutoRetainer can stop with retainers left, so it is started again instead of waiting out the timeout.
        if (autoRetainerBusySeen && !closingUi && !AutoRetainerIpc.IsBusyNow() && AutoRetainerIpc.AreAnyRetainersReady() &&
            EzThrottler.Throttle("Saucy.AutoRetainer.Restart", 5000))
        {
            Chat.ExecuteCommand("/autoretainer e");
        }

        // AutoRetainer is briefly idle between retainers; without the ready check the bell closed with retainers left.
        if (closingUi || autoRetainerBusySeen && !AutoRetainerIpc.IsBusyNow() && !AutoRetainerIpc.AreAnyRetainersReady())
        {
            TickClosingUi();
        }
    }

    private static void TickClosingUi()
    {
        if (!closingUi)
        {
            closingUi = true;
            DisableAutoRetainer();
        }

        Svc.Targets.Target = null;

        if (TryCloseRetainerUiStep())
        {
            return;
        }

        if (!AnyRetainerAddonVisible() &&
            Player.Interactable &&
            !Svc.Condition[ConditionFlag.OccupiedSummoningBell])
        {
            Svc.Chat.Print(ChatStrings.AutoRetainerFinishedResumingAutomation);
            Reset(forceStopAutoRetainer: true);
        }
    }

    private static bool TryCloseRetainerUiStep()
    {
        foreach (var name in RetainerAddonsToClose)
        {
            if (!TryGetAddonByName<AtkUnitBase>(name, out var addon) || !addon->IsVisible)
            {
                continue;
            }

            TryDismissAddon(addon, name);
            return true;
        }

        return false;
    }

    private static bool AnyRetainerAddonVisible()
    {
        foreach (var name in RetainerAddonsToClose)
        {
            if (TryGetAddonByName<AtkUnitBase>(name, out var addon) && addon->IsVisible)
            {
                return true;
            }
        }

        return false;
    }

    private static void TryDismissAddon(AtkUnitBase* addon, string name)
    {
        if (name == "SelectYesno" && TryGetAddonMaster<AddonMaster.SelectYesno>(out var yesno))
        {
            yesno.No();
            return;
        }

        if (addon->IsReady())
        {
            addon->FireCallbackInt(-1);
            return;
        }

        if (IsAddonReady(addon))
        {
            addon->FireCallbackInt(-1);
            return;
        }

        try
        {
            Callback.Fire(addon, true, 0);
            addon->Update(0);
            if (!addon->IsVisible)
            {
                return;
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Verbose(ex, $"[AutoRetainerPause] Callback.Fire failed for {name}");
        }

        try
        {
            addon->Close(true);
            addon->Update(0);
        }
        catch (Exception ex)
        {
            Svc.Log.Verbose(ex, $"[AutoRetainerPause] Close(true) failed for {name}");
        }
    }

    private static void DisableAutoRetainer()
    {
        if (!autoRetainerEnableSent)
        {
            return;
        }

        if (AutoRetainerIpc.IsBusyNow())
        {
            AutoRetainerIpc.AbortAllTasks();
        }

        Chat.ExecuteCommand("/autoretainer d");
    }

    private static void Reset(bool forceStopAutoRetainer = false)
    {
        if (forceStopAutoRetainer)
        {
            Svc.Targets.Target = null;
            foreach (var name in RetainerAddonsToClose)
            {
                if (TryGetAddonByName<AtkUnitBase>(name, out var addon) && addon->IsVisible)
                {
                    TryDismissAddon(addon, name);
                }
            }

            DisableAutoRetainer();
        }

        IsHandling = false;
        bellInteracted = false;
        autoRetainerEnableSent = false;
        autoRetainerBusySeen = false;
        closingUi = false;
    }

    private static IGameObject? FindNearbySummoningBell()
    {
        IGameObject? nearest = null;
        var nearestDistance = float.MaxValue;

        foreach (var obj in Svc.Objects)
        {
            if (!IsSummoningBell(obj))
            {
                continue;
            }

            var distance = Player.DistanceTo(obj);
            if (distance > BellInteractRange || distance >= nearestDistance)
            {
                continue;
            }

            nearestDistance = distance;
            nearest = obj;
        }

        return nearest;
    }

    private static bool IsSummoningBell(IGameObject obj) =>
        (obj.ObjectKind == ObjectKind.HousingEventObject && obj.BaseId == SummoningBellBaseId) ||
        (obj.ObjectKind == ObjectKind.EventObj && Array.IndexOf(CityBellBaseIds, obj.BaseId) >= 0);
}
