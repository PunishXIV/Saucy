using ECommons.Automation;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
using static ECommons.GenericHelpers;

namespace Saucy.ChocoboBreeding;

internal static unsafe class NamingWindow
{
    private const int FirstWord = 2;
    private const int SecondWord = 3;

    private static (string First, string Second) name;

    public static void Reset() => name = (string.Empty, string.Empty);

    public static bool IsAskingAbout(string question) =>
        name.First.Length > 0 &&
        question.Contains(name.First, StringComparison.Ordinal) && question.Contains(name.Second, StringComparison.Ordinal);

    public static bool Handle()
    {
        if (!TryGetAddonByName<AtkUnitBase>("ChocoboBreedNaming", out var window) || !IsAddonReady(window))
        {
            Reset();
            return false;
        }

        if (!EzThrottler.Throttle("Saucy.Stable.Naming", 1000))
        {
            return true;
        }

        name = (Word(window, FirstWord), Word(window, SecondWord));
        Callback.Fire(window, true, name.First.Length > 0 ? 0 : 2);
        return true;
    }

    private static string Word(AtkUnitBase* window, int index) =>
        index < window->AtkValuesCount ? window->AtkValues[index].GetValueAsString() : string.Empty;
}
