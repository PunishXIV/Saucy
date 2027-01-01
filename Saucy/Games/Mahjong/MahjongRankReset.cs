using Dalamud.Game.ClientState.Conditions;
using ECommons.Automation.UIInput;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Saucy.Framework;
using System;
using System.Linq;
using static ECommons.GenericHelpers;

namespace Saucy.Mahjong;

internal static unsafe class MahjongRankReset
{
    private const int MinRating = 1500;
    private const int MahjongTab = 5;
    private const uint ResetButtonNodeId = 25; // ResetRankButton in ClientStructs is a text node, clicking it crashes the game
    private const uint ResetQuestion = 12427;
    private const long TimeoutMs = 20000;
    private const long SettleMs = 1500;
    private const long OwnPromptMs = 3000;

    private static bool pending;
    private static bool opened;
    private static long startedAt;
    private static long askedAt;
    private static int lastRating;
    private static long ratingSince;

    public static void Request() => pending = C.Mahjong.ResetLowRating;

    public static void Cancel()
    {
        if (opened)
        {
            AgentModule.Instance()->GetAgentByInternalId(AgentId.GoldSaucer)->Hide();
        }

        pending = opened = false;
        startedAt = askedAt = ratingSince = 0;
        lastRating = 0;
    }

    // True while the check still needs the screen, so nothing queues underneath it.
    public static bool Tick()
    {
        if (!pending || Svc.Condition[ConditionFlag.BoundByDuty56] || DutyConfirmHelper.IsQueued())
        {
            return false;
        }

        var now = Environment.TickCount64;
        startedAt = startedAt == 0 ? now : startedAt;
        if (now - startedAt > TimeoutMs)
        {
            Svc.Log.Warning($"[Mahjong] Gave up on the rating check, last rating read {lastRating}");
            Cancel();
            return false;
        }

        if (SelectYesnoHelper.TryGetVisible(out var yesno))
        {
            if (now - askedAt < OwnPromptMs &&
                SelectYesnoHelper.MatchesText(SelectYesnoHelper.GetPromptText(yesno), Svc.Data.GetExcelSheet<Addon>().GetRow(ResetQuestion).Text))
            {
                SelectYesnoHelper.PressYes(yesno);
                Svc.Log.Information($"[Mahjong] Rating {lastRating} is below {MinRating}, reset confirmed");
                Cancel();
            }

            return pending;
        }

        if (!TryGetAddonByName<AddonGoldSaucerInfo>("GoldSaucerInfo", out var window) || !window->AtkUnitBase.IsReady())
        {
            if (EzThrottler.Throttle("Saucy.Mahjong.OpenRating", 2500))
            {
                AgentModule.Instance()->GetAgentByInternalId(AgentId.GoldSaucer)->Show();
                opened = true;
            }

            return true;
        }

        if (!TryGetAddonByName<AddonGSInfoEmj>("GSInfoEmj", out var page) || !page->AtkUnitBase.IsReady() || !page->AtkUnitBase.IsVisible)
        {
            var tab = window->CategoryRadioButtons[MahjongTab].Value;
            if (tab != null && EzThrottler.Throttle("Saucy.Mahjong.RatingTab", 1500))
            {
                tab->ClickRadioButton(&window->AtkUnitBase);
            }

            return true;
        }

        var rating = ReadNumber(page->CurrentRating);
        if (rating != lastRating || ratingSince == 0)
        {
            lastRating = rating;
            ratingSince = now;
        }

        // The page opens before the server fills it in, and an empty rating would read as a low one.
        if (rating == 0 || ReadNumber(page->MatchesPlayed) == 0 || now - ratingSince < SettleMs)
        {
            return true;
        }

        if (rating >= MinRating)
        {
            Cancel();
            return false;
        }

        if (EzThrottler.Throttle("Saucy.Mahjong.ResetRating", 4000) && AddonButton.TryClick(&page->AtkUnitBase, ResetButtonNodeId))
        {
            askedAt = now;
        }

        return true;
    }

    private static int ReadNumber(AtkTextNode* node) =>
        node != null && int.TryParse(string.Concat(node->NodeText.ToString().Where(char.IsAsciiDigit)), out var number) ? number : 0;
}
