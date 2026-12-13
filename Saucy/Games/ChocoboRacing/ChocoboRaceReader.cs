using Dalamud.Game.ClientState.Keys;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using System.Linq;

namespace Saucy.ChocoboRacing;

internal enum RaceHudState
{
    None,
    Lathered,
    Sprint,
    Tireless,
}

internal static unsafe class ChocoboRaceReader
{
    public static bool TryGetDirector(out RaceChocoboDirector* director)
    {
        var manager = RaceChocoboManager.Instance();
        director = manager != null ? manager->GetDirector() : null;
        return director != null;
    }

    public static RaceChocoboDirector.RaceState GetState() =>
        TryGetDirector(out var director) ? director->State : RaceChocoboDirector.RaceState.None;

    public static bool TryGetLocalRacer(out RaceChocoboDirector.Racer racer)
    {
        racer = default;
        if (!TryGetDirector(out var director) || !director->RacersLoaded)
        {
            return false;
        }

        var index = director->LocalRacerIndex;
        if (index < 0 || index >= director->RacerCount)
        {
            return false;
        }

        racer = director->Racers[index];
        return true;
    }

    public static float GetProgressPercent() => TryGetDirector(out var director) ? director->Progress * 100f : 0f;

    public static float GetStaminaPercent(RaceChocoboDirector.Racer racer) => racer.Stamina * 100f;

    public static int GetPlace(RaceChocoboDirector.Racer racer) => racer.CurrentPlace + 1;

    private static (int Row, uint Status)[]? raceStatuses;

    public static bool HasStatus(RaceChocoboDirector.Racer racer, uint statusId)
    {
        raceStatuses ??= [.. Svc.Data.GetExcelSheet<ChocoboRaceStatus>().Where(row => row.RowId < 32).Select(row => ((int)row.RowId, row.Status.RowId))];
        foreach (var (row, status) in raceStatuses)
        {
            if (status == statusId && racer.HasStatus(row))
            {
                return true;
            }
        }

        return false;
    }

    public static RaceHudState GetHudState()
    {
        var data = AtkStage.Instance()->GetNumberArrayData(NumberArrayType.RaceChocobo);
        return data != null && data->Size > 6 ? (RaceHudState)data->IntArray[6] : RaceHudState.None;
    }

    public static bool TryGetRacerAhead(out RaceChocoboDirector.Racer ahead)
    {
        ahead = default;
        if (!TryGetDirector(out var director) || !TryGetLocalRacer(out var local) || GetPlace(local) <= 1)
        {
            return false;
        }

        for (var i = 0; i < director->RacerCount; i++)
        {
            if (director->Racers[i].CurrentPlace == local.CurrentPlace - 1)
            {
                ahead = director->Racers[i];
                return true;
            }
        }

        return false;
    }

    public static bool TryGetKey(InputId input, out VirtualKey key)
    {
        key = VirtualKey.NO_KEY;
        var inputData = UIInputData.Instance();
        if (inputData == null)
        {
            return false;
        }

        var keybind = inputData->GetKeybind(input);
        if (keybind == null)
        {
            return false;
        }

        foreach (var setting in keybind->KeySettings)
        {
            if (setting.Key != 0 && setting.KeyModifier == 0)
            {
                key = (VirtualKey)setting.Key;
                return true;
            }
        }

        return false;
    }

    public static int GetMgp()
    {
        var inventory = InventoryManager.Instance();
        return inventory != null ? (int)inventory->GetGoldSaucerCoin() : -1;
    }

    public static bool TryGetResultLeaveButton(out AddonRaceChocoboResult* addon)
    {
        addon = (AddonRaceChocoboResult*)Svc.GameGui.GetAddonByName("RaceChocoboResult").Address;
        return addon != null && addon->AtkUnitBase.IsReady && addon->LeaveButton != null &&
               addon->LeaveButton->IsEnabled && addon->LeaveButton->AtkResNode->IsVisible();
    }
}
