using ECommons.Automation;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Saucy.Resources.Chat;
using System;
using System.Collections.Generic;
using System.Linq;
using static ECommons.GenericHelpers;

namespace Saucy.ChocoboBreeding;

internal static unsafe class NamingWindow
{
    private const int FirstWord = 2;
    private const int SecondWord = 3;
    private const int IsOneWord = 4;

    private const int ListCategoryCount = 1;
    private const int ListCategory = 2;
    private const int ListWordCount = 3;
    private const int ListWords = 4;
    private const int ListCategories = 105;

    private const long GiveUpAfterMs = 30000;

    private static (string First, string Second) name;
    private static long startedAt;
    private static int pickedSlot;
    private static bool hasGivenUp;

    public static List<(uint Id, string Text)> Words =>
        field ??=
        [
            .. Svc.Data.GetExcelSheet<RacingChocoboNameInfo>()
                .Where(row => row.Name[0].RowId != 0)
                .Select(row => (Id: row.RowId, Text: WordText(row.RowId)))
                .Where(word => word.Text.Length > 0)
                .OrderBy(word => word.Text, StringComparer.CurrentCultureIgnoreCase)
        ];

    public static string WordText(uint id) =>
        id == 0 ? string.Empty : Svc.Data.GetExcelSheet<RacingChocoboName>().GetRowOrDefault(id)?.Name.ToString() ?? string.Empty;

    public static void Reset()
    {
        name = (string.Empty, string.Empty);
        startedAt = 0;
        hasGivenUp = false;
    }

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

        if (startedAt == 0)
        {
            startedAt = Environment.TickCount64;
        }

        var isOneWord = Number(window, IsOneWord) != 0;
        name = (Word(window, FirstWord), isOneWord ? string.Empty : Word(window, SecondWord));
        if (!PickChosenName(window, isOneWord))
        {
            Callback.Fire(window, true, name.First.Length > 0 ? 0 : 2);
        }

        return true;
    }

    private static bool PickChosenName(AtkUnitBase* window, bool isOneWord)
    {
        var first = WordText(C.ChocoboRacing.NameFirstWord);
        var second = WordText(C.ChocoboRacing.NameSecondWord);
        var hasList = TryGetAddonByName<AtkUnitBase>("ChocoboBreedNamingList", out var list) && IsAddonReady(list);
        if (!hasGivenUp && first.Length > 0 && (name.First, name.Second) != (first, second) && Environment.TickCount64 - startedAt > GiveUpAfterMs)
        {
            hasGivenUp = true;
            Svc.Chat.PrintError(ChatStrings.CouldNotSetTheChosenChocoboName);
        }

        if (first.Length == 0 || hasGivenUp)
        {
            if (hasList)
            {
                Callback.Fire(list, true, -1);
            }

            return hasList;
        }

        if (hasList)
        {
            PickFromList(list, pickedSlot == 0 ? C.ChocoboRacing.NameFirstWord : C.ChocoboRacing.NameSecondWord,
                pickedSlot == 0 ? name.First : name.Second);
            return true;
        }

        if (name.First != first)
        {
            OpenList(window, 0);
            return true;
        }

        if (isOneWord != (second.Length == 0))
        {
            Callback.Fire(window, true, 3, isOneWord ? 0 : 1);
            return true;
        }

        if (name.Second != second)
        {
            OpenList(window, 1);
            return true;
        }

        return false;
    }

    private static void OpenList(AtkUnitBase* window, int slot)
    {
        pickedSlot = slot;
        Callback.Fire(window, true, 1, (uint)slot);
    }

    private static void PickFromList(AtkUnitBase* list, uint wantedId, string current)
    {
        var wanted = WordText(wantedId);
        var word = current == wanted ? -1 : Find(list, ListWords, Number(list, ListWordCount), wanted);
        if (word >= 0)
        {
            Callback.Fire(list, true, 2, word);
            Callback.Fire(list, true, 0);
            return;
        }

        var categoryName = Svc.Data.GetExcelSheet<RacingChocoboNameInfo>().GetRow(wantedId).RacingChocoboNameCategory.ValueNullable?.Name.ToString() ?? string.Empty;
        var category = Find(list, ListCategories, Number(list, ListCategoryCount), categoryName);
        if (current == wanted || category < 0)
        {
            Callback.Fire(list, true, -1);
        }
        else if (category != Number(list, ListCategory))
        {
            Callback.Fire(list, true, 1, category);
        }
    }

    private static int Find(AtkUnitBase* window, int start, int count, string text)
    {
        for (var i = 0; i < count; i++)
        {
            if (Word(window, start + i) == text)
            {
                return i;
            }
        }

        return -1;
    }

    private static int Number(AtkUnitBase* window, int index) =>
        index < window->AtkValuesCount ? window->AtkValues[index].Int : 0;

    private static string Word(AtkUnitBase* window, int index) =>
        index < window->AtkValuesCount ? window->AtkValues[index].GetValueAsString() : string.Empty;
}
