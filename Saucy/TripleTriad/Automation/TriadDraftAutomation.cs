using ECommons.Automation.UIInput;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Saucy.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
namespace Saucy.TripleTriad;

internal static unsafe class TriadDraftAutomation
{
    private const string ThrottleKey = "Saucy.TriadDraft";
    private const int ClickCooldownMs = 500;
    private const int PickDelayMs = 10000;
    private const int PickJitterMs = 10000;

    private const int RulesValueIndex = 1;
    private const int FirstIconValueIndex = 3;
    private const int ValuesPerCard = 5;
    private const int CardIconBase = 87000;

    private const uint RecommendedButtonId = 49;
    private const uint ConfirmButtonId = 48;
    private const uint ConfirmDeckButtonId = 14;
    private const uint RoundReportOkButtonId = 7;
    private const uint ReadyPromptAddonRow = 9845; // Ready to begin match?

    private static readonly uint[] FirstOptionButtonIds = [11, 25, 39];

    private static Task<int[]>? pick;
    private static int pickedSets;
    private static long pickAt;

    public static bool Tick()
    {
        if (!TriadBattleHall.IsDraftTournamentTerritory(Svc.ClientState.TerritoryType))
        {
            pick = null;
            return false;
        }

        if (TriadOpenTournament.TryGetReadyWindow("TripleTriadDeckConfirmation", out var window))
        {
            TryClick(window, ConfirmDeckButtonId);
            return true;
        }

        if (TriadOpenTournament.TryGetReadyWindow("TripleTriadPickUpDeckSelect", out window))
        {
            TickDraft(window);
            return true;
        }

        pick = null;
        pickedSets = 0;
        if (TriadOpenTournament.TryGetReadyWindow("TripleTriadTournamentMLReport", out window))
        {
            TryClick(window, RoundReportOkButtonId);
            return true;
        }

        if (SelectYesnoHelper.TryGetVisible(out var yesno) &&
            SelectYesnoHelper.MatchesText(SelectYesnoHelper.GetPromptText(yesno), Svc.Data.GetExcelSheet<Addon>().GetRow(ReadyPromptAddonRow).Text))
        {
            if (EzThrottler.Throttle(ThrottleKey, ClickCooldownMs))
            {
                SelectYesnoHelper.PressYes(yesno);
            }

            return true;
        }

        return false;
    }

    private static void TickDraft(AtkUnitBase* window)
    {
        if (pick == null)
        {
            var sets = ReadSets(window);
            var rules = ReadRules(window);
            pick = sets == null ? Task.FromResult<int[]>([]) : Task.Run(() => TriadDraft.PickOptions(sets, rules));
            // Every player sees who has drafted; an instant pick stood out, so wait 11-20 s like a person reading the cards.
            pickAt = Environment.TickCount64 + PickDelayMs + Random.Shared.Next(1000, PickJitterMs + 1);
        }

        if (!pick.IsCompleted || Environment.TickCount64 < pickAt)
        {
            return;
        }

        // A click sent by code counts but never marks the button as checked, so checking for that repeats it forever.
        var options = pick.IsCompletedSuccessfully ? pick.Result : [];
        if (pickedSets < options.Length)
        {
            if (TryClick(window, FirstOptionButtonIds[pickedSets] + (uint)options[pickedSets]))
            {
                pickedSets++;
            }

            return;
        }

        var confirm = window->GetComponentButtonById(ConfirmButtonId);
        TryClick(window, confirm != null && confirm->IsEnabled ? ConfirmButtonId : RecommendedButtonId);
    }

    private static TriadCard[][][]? ReadSets(AtkUnitBase* window)
    {
        int[] cardsPerOption = [2, 2, 1];
        var valueIdx = FirstIconValueIndex;
        var sets = new List<TriadCard[][]>();
        foreach (var count in cardsPerOption)
        {
            var options = new List<TriadCard[]>();
            for (var option = 0; option < 3; option++)
            {
                var cards = new List<TriadCard>();
                for (var idx = 0; idx < count; idx++, valueIdx += ValuesPerCard)
                {
                    if (valueIdx >= window->AtkValuesCount || TriadCardDB.Get().FindById(window->AtkValues[valueIdx].Int - CardIconBase) is not { } card)
                    {
                        Svc.Log.Warning($"[TriadDraft] Unknown card in value {valueIdx}, using the game's recommended deck");
                        return null;
                    }

                    cards.Add(card);
                }

                options.Add([.. cards]);
            }

            sets.Add([.. options]);
        }

        return [.. sets];
    }

    private static List<TriadGameModifier> ReadRules(AtkUnitBase* window)
    {
        var text = window->AtkValues[RulesValueIndex].GetValueAsString();
        return
        [
            .. Svc.Data.GetExcelSheet<TripleTriadRule>()
                .Where(rule => !rule.Name.IsEmpty && text.Contains(rule.Name.ToString()))
                .Select(rule => GameDataLoader.FindRuleByRowId(rule.RowId)?.Clone())
                .OfType<TriadGameModifier>()
        ];
    }

    private static bool TryClick(AtkUnitBase* window, uint buttonId)
    {
        var button = window->GetComponentButtonById(buttonId);
        if (button == null || !button->IsEnabled || !EzThrottler.Throttle(ThrottleKey, ClickCooldownMs))
        {
            return false;
        }

        Svc.Log.Debug($"[TriadDraft] Clicking button {buttonId}");
        button->ClickAddonButton(window);
        return true;
    }
}
