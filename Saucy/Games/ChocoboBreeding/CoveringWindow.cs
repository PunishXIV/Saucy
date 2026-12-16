using ECommons.Automation;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using static ECommons.GenericHelpers;

namespace Saucy.ChocoboBreeding;

internal static unsafe class CoveringWindow
{
    private const uint ReadyText = 9025;
    private const int FoalPedigree = 19;
    private const int Message = 20;
    private const int PickedSlot = 24;
    private const int MenuCount = 4;
    private const int MenuFirstSlot = 12;
    private const int MenuStride = 8;

    private static int picked;

    public static bool HasCommenced { get; private set; }

    public static void Reset()
    {
        picked = 0;
        HasCommenced = false;
    }

    public static bool Handle(BreedingStep cover)
    {
        if (!TryGetAddonByName<AtkUnitBase>("ChocoboBreedCoupling", out var window) || !IsAddonReady(window))
        {
            Reset();
            return false;
        }

        if (!EzThrottler.Throttle("Saucy.Stable.Cover", 1000) ||
            !RaceChocobo.TryFindSlotKey(cover.FormId, out var parent) || !RaceChocobo.TryFindSlotKey(cover.MateId, cover.MateSlot, out var mate))
        {
            return true;
        }

        if (TryGetAddonByName<AtkUnitBase>("ContextIconMenu", out var menu) && IsAddonReady(menu) && menu->IsVisible)
        {
            PickFromMenu(menu, picked == 0 ? parent : mate);
            return true;
        }

        if (window->AtkValuesCount <= PickedSlot)
        {
            return true;
        }

        var current = window->AtkValues[PickedSlot];
        if (picked < 2 && current.Type == AtkValueType.UInt && current.UInt == (picked == 0 ? parent : mate))
        {
            picked++;
        }

        if (picked < 2)
        {
            Callback.Fire(window, true, 2, RaceChocobo.IsFemaleForm(picked == 0 ? cover.FormId : cover.MateId) ? 1u : 0u);
        }
        else if (window->AtkValues[FoalPedigree].Int == cover.Number &&
                 window->AtkValues[Message].GetValueAsString() == Svc.Data.GetExcelSheet<Addon>().GetRow(ReadyText).Text.ToString())
        {
            HasCommenced = true;
            Callback.Fire(window, true, 0);
        }

        return true;
    }

    private static void PickFromMenu(AtkUnitBase* menu, uint wanted)
    {
        if (menu->AtkValuesCount <= MenuCount)
        {
            return;
        }

        var count = menu->AtkValues[MenuCount].UInt;
        for (var i = 0; i < count && MenuFirstSlot + (i * MenuStride) < menu->AtkValuesCount; i++)
        {
            if (menu->AtkValues[MenuFirstSlot + (i * MenuStride)].UInt == wanted)
            {
                Callback.Fire(menu, true, 0, i);
                return;
            }
        }
    }
}
