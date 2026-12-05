using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
using static ECommons.GenericHelpers;

namespace Saucy.Framework;

internal static unsafe class GoldSaucerRewardHelper
{
    private const uint CloseButtonNodeId = 6;

    public static bool IsVisible() => TryGetAddonByName<AtkUnitBase>("GoldSaucerReward", out var addon) && addon->IsVisible;

    public static bool TryDismiss()
    {
        if (!TryGetAddonByName<AtkUnitBase>("GoldSaucerReward", out var addon) || !addon->IsVisible)
        {
            return false;
        }

        return TryHideViaUiModule() ||
               (AddonButton.TryClick(addon, CloseButtonNodeId) && !addon->IsVisible);
    }

    private static bool TryHideViaUiModule()
    {
        try
        {
            var uiModule = (UIModule*)Svc.GameGui.GetUIModule().Address;
            if (uiModule is null)
            {
                return false;
            }

            uiModule->HideGoldSaucerReward();
            return !IsVisible();
        }
        catch (Exception ex)
        {
            Svc.Log.Verbose(ex, "[GoldSaucerReward] HideGoldSaucerReward failed");
            return false;
        }
    }
}
