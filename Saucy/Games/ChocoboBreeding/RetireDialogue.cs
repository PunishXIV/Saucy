using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.UI;
using Lumina.Excel;
using Saucy.Framework;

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
        var plain = -1;
        var praise = -1;
        var entries = new AddonMaster.SelectString(menu).Entries;
        for (var i = 0; i < entries.Length; i++)
        {
            if (Matches(entries[i].Text, PraisingFarewell))
            {
                praise = i;
            }
            else if (Matches(entries[i].Text, PlainFarewell))
            {
                plain = i;
            }
        }

        // Any learned ability replaces the plain farewell with the praising one, so it can be the only way to retire.
        var pick = RaceChocobo.HasLearnedDressage || plain < 0 ? praise : plain;
        return pick >= 0 && SelectStringHelper.TrySelectEntry(menu, pick);
    }

    private static bool Matches(string text, uint row) =>
        SelectYesnoHelper.MatchesText(text, Svc.Data.GetExcelSheet<RawRow>(name: TextSheet).GetRow(row).ReadStringColumn(1));
}
