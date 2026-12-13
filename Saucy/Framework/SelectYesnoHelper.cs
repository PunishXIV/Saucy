using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;
using System;
using System.Linq;
using System.Text;
using static ECommons.GenericHelpers;
using AgentId = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentId;

namespace Saucy.Framework;

public static unsafe class SelectYesnoHelper
{
    public const uint PromptTextNodeId = 2;

    private static readonly uint[] DoubleDownAddonRows = [9329, 9333]; // Double down, timed double down

    private static DateTime? armedUntilUtc;

    private static readonly string[] BlockedSystemPromptMarkers =
    [
        "aetheryte",
        "aethernet",
        "ethérite",
        "étheryte",
        "ätheryt",
        "teleport",
        "téléport",
        "teleportieren",
        "テレポ",
        "summoning bell",
        "cloche d'invocation",
        "beschwörungsglocke",
        "discard",
        "jeter",
        "wegwerfen",
        "home point",
        "point de retour",
        "heimpunkt",
        "return home",
        "retour au foyer",
        "heimkehr",
        "party invitation",
        "party invite",
        "invitation dans un groupe",
        "gruppeneinladung",
        "upon release",
        "under release",
        "libération",
        "freigabe"
    ];

    private static readonly uint[] BlockedPromptAddonRows =
    [
        108, 109, 473, 607, 2545, // abandon
        110, 153, 4357, // discard, delete
        117, 118, 194, 1800, 3217, // return, teleport
        120, 123, 134, 137, 8538, // party, linkshell, alliance
        397, 398, 399, 3407, 4477, 1839 // sell, desynthesize
    ];

    private static string[][]? blockedPromptFragments;

    private static string[][]? doubleDownFragments;

    public static bool IsArmed => armedUntilUtc != null && DateTime.UtcNow < armedUntilUtc;

    public static void ArmForYes(TimeSpan window) => armedUntilUtc = DateTime.UtcNow + window;

    public static void Disarm() => armedUntilUtc = null;

    public static bool IsVisible() => TryGetVisible(out var _);

    public static bool TryGetVisible(out AddonSelectYesno* yesno)
    {
        yesno = null;
        for (var i = 1; i < 100; i++)
        {
            var addon = (AtkUnitBase*)Svc.GameGui.GetAddonByName("SelectYesno", i).Address;
            if (addon is null)
            {
                return false;
            }

            if (!addon->IsVisible || !IsAddonReady(addon))
            {
                continue;
            }

            yesno = (AddonSelectYesno*)addon;
            return true;
        }

        return false;
    }

    public static bool PressYes(AddonSelectYesno* yesno = null)
    {
        if (!TryResolve(yesno, out yesno))
        {
            return false;
        }

        return TryClickButton(yesno, yesno->YesButton, forceEnable: true) || TryFireCallback(yesno, 0);
    }

    public static bool PressNo(AddonSelectYesno* yesno = null)
    {
        if (!TryResolve(yesno, out yesno))
        {
            return false;
        }

        return TryClickButton(yesno, yesno->NoButton, forceEnable: false) || TryFireCallback(yesno, 1);
    }

    public static bool IsBlockedSystemPrompt(AddonSelectYesno* yesno)
    {
        var prompt = GetPromptText(yesno);
        return !string.IsNullOrWhiteSpace(prompt) &&
               (PromptContainsAny(prompt, BlockedSystemPromptMarkers) || MatchesBlockedGamePrompt(prompt));
    }

    public static bool MatchesText(string prompt, ReadOnlySeString text)
    {
        var fragments = GetLiteralFragments(text);
        return fragments.Length > 0 && ContainsAllFragments(RemoveWhitespace(prompt), fragments);
    }

    private static bool MatchesBlockedGamePrompt(string prompt)
    {
        blockedPromptFragments ??= LoadBlockedPromptFragments();
        var text = RemoveWhitespace(prompt);
        return blockedPromptFragments.Any(fragments => ContainsAllFragments(text, fragments));
    }

    private static string RemoveWhitespace(string text) =>
        string.Concat(text.Where(character => !char.IsWhiteSpace(character)));

    private static bool ContainsAllFragments(string prompt, string[] fragments) =>
        fragments.All(fragment => prompt.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    private static string[][] LoadBlockedPromptFragments()
    {
        var sheet = Svc.Data.GetExcelSheet<Addon>();
        return
        [
            .. BlockedPromptAddonRows
                .Select(rowId => GetLiteralFragments(sheet.GetRow(rowId).Text))
                .Where(fragments => fragments.Length > 0)
        ];
    }

    private static string[] GetLiteralFragments(ReadOnlySeString text) =>
    [
        .. text
            .Where(payload => payload.Type == ReadOnlySePayloadType.Text)
            .Select(payload => RemoveWhitespace(Encoding.UTF8.GetString(payload.Body.Span)))
            .Where(fragment => fragment.Count(char.IsLetter) >= 2)
    ];

    public static bool IsArcadeYesno(AddonSelectYesno* yesno) =>
        yesno is not null && IsArcadeAddon(&yesno->AtkUnitBase) && HasYesnoButtons(yesno);

    public static bool ShouldPressLotteryYesno(AddonSelectYesno* yesno, AgentId lotteryAgent) =>
        IsSafeMinigameYesno(yesno) &&
        (IsLotteryAgentAddon(&yesno->AtkUnitBase, lotteryAgent) ||
         IsArcadeYesno(yesno) ||
         AgentHelper.IsActive(lotteryAgent));

    private static bool IsSafeMinigameYesno(AddonSelectYesno* yesno) =>
        yesno is not null &&
        HasYesnoButtons(yesno) &&
        !IsBlockedSystemPrompt(yesno) &&
        !IsTriadYesno(yesno) &&
        !IsArcadeDoubleDownYesno(yesno);

    private static bool PromptContainsAny(string prompt, string[] markers)
    {
        foreach (var marker in markers)
        {
            if (prompt.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsTriadYesno(AddonSelectYesno* yesno) =>
        yesno is not null &&
        HasYesnoButtons(yesno) &&
        !IsBlockedSystemPrompt(yesno) &&
        !IsArcadeAddon(&yesno->AtkUnitBase) &&
        IsTriadAddon(&yesno->AtkUnitBase);

    public static bool TryGetTriadYesno(out AddonSelectYesno* yesno)
    {
        if (!TryGetVisible(out yesno) || !IsTriadYesno(yesno))
        {
            yesno = null;
            return false;
        }

        return true;
    }

    public static bool HasYesnoButtons(AddonSelectYesno* yesno) =>
        yesno is not null && IsVisibleButton(yesno->YesButton);

    public static bool IsArcadeDoubleDownYesno(AddonSelectYesno* yesno)
    {
        if (!IsArcadeYesno(yesno))
        {
            return false;
        }

        doubleDownFragments ??= [.. DoubleDownAddonRows.Select(row => GetLiteralFragments(Svc.Data.GetExcelSheet<Addon>().GetRow(row).Text))];
        var prompt = RemoveWhitespace(GetPromptText(yesno));
        return doubleDownFragments.Any(fragments => ContainsAllFragments(prompt, fragments));
    }

    public static bool IsArcadeAddon(AtkUnitBase* addon) =>
        AgentHelper.IsAddonOwnedBy(addon, AgentId.GoldSaucerMiniGame);

    public static bool IsLotteryDailyAddon(AtkUnitBase* addon) =>
        AgentHelper.IsAddonOwnedBy(addon, AgentId.LotteryDaily);

    public static bool IsLotteryWeeklyAddon(AtkUnitBase* addon) =>
        AgentHelper.IsAddonOwnedBy(addon, AgentId.LotteryWeekly);

    private static bool IsLotteryAgentAddon(AtkUnitBase* addon, AgentId lotteryAgent) =>
        lotteryAgent switch
        {
            AgentId.LotteryDaily => IsLotteryDailyAddon(addon),
            AgentId.LotteryWeekly => IsLotteryWeeklyAddon(addon),
            var _ => false
        };

    public static bool IsTriadAddon(AtkUnitBase* addon) =>
        AgentHelper.IsAddonOwnedBy(addon, AgentId.TripleTriad);

    public static bool TryPressArmedYes()
    {
        if (!IsArmed || !TryGetVisible(out var yesno) || IsBlockedSystemPrompt(yesno))
        {
            return false;
        }

        if (!PressYes(yesno))
        {
            return false;
        }

        Disarm();
        return true;
    }

    private static bool TryResolve(AddonSelectYesno* yesno, out AddonSelectYesno* resolved)
    {
        if (yesno is not null && IsAddonReady(&yesno->AtkUnitBase))
        {
            resolved = yesno;
            return true;
        }

        return TryGetVisible(out resolved);
    }

    private static string GetPromptText(AddonSelectYesno* yesno)
    {
        if (yesno->PromptText != null)
        {
            return yesno->PromptText->NodeText.GetText();
        }

        var textNode = yesno->AtkUnitBase.GetTextNodeById(PromptTextNodeId);
        if (textNode is null)
        {
            return string.Empty;
        }

        return textNode->NodeText.ToString();
    }

    // Hold-to-confirm buttons have no AtkResNode, only an owner node.
    private static bool IsVisibleButton(AtkComponentButton* button) =>
        button is not null && button->OwnerNode is not null && ((AtkResNode*)button->OwnerNode)->IsVisible();

    private static bool TryFireCallback(AddonSelectYesno* yesno, int callbackId)
    {
        if (!IsVisibleButton(callbackId == 0 ? yesno->YesButton : yesno->NoButton))
        {
            return false;
        }

        yesno->FireCallbackInt(callbackId);
        return true;
    }

    private static bool TryClickButton(AddonSelectYesno* yesno, AtkComponentButton* button, bool forceEnable)
    {
        if (!IsVisibleButton(button))
        {
            return false;
        }

        if (forceEnable && !button->IsEnabled)
        {
            TryForceEnableButton(button);
        }

        return AddonButton.TryClick(&yesno->AtkUnitBase, button, requireEnabled: !forceEnable);
    }

    private static void TryForceEnableButton(AtkComponentButton* button)
    {
        try
        {
            var flagsPtr = (ushort*)&button->AtkComponentBase.OwnerNode->AtkResNode.NodeFlags;
            *flagsPtr ^= 1 << 5;
        }
        catch (Exception ex)
        {
            Svc.Log.Verbose(ex, "[SelectYesno] Force-enable button failed");
        }
    }
}
