using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.UI;
using Lumina.Excel;
using Saucy.Framework;
using System;

namespace Saucy.ChocoboBreeding;

internal static unsafe class RetireDialogue
{
    private const string TextSheet = "custom/002/CmnGscChocoboRaceRetire_00232";
    private const uint RetireQuestion = 1;
    private const uint PlainFarewell = 7;
    private const uint PraisingFarewell = 8;

    public static bool IsAskingToRetire(string question) => Matches(question, RetireQuestion);

    public static bool TrySayFarewell(AddonSelectString* menu)
    {
        var praise = RaceChocobo.HasLearnedDressage;
        var ability = RaceChocobo.AbilityName(RaceChocobo.LearnedAbility);
        var entries = new AddonMaster.SelectString(menu).Entries;
        for (var i = 0; i < entries.Length; i++)
        {
            var text = entries[i].Text;
            if (praise
                    ? Matches(text, PraisingFarewell) && text.Contains(ability, StringComparison.OrdinalIgnoreCase)
                    : Matches(text, PlainFarewell))
            {
                return SelectStringHelper.TrySelectEntry(menu, i);
            }
        }

        return false;
    }

    private static bool Matches(string text, uint row) =>
        SelectYesnoHelper.MatchesText(text, Svc.Data.GetExcelSheet<RawRow>(name: TextSheet).GetRow(row).ReadStringColumn(1));
}
