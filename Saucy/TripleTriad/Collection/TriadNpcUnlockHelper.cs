using Lumina.Excel.Sheets;
using Saucy.Resources.Chat;
using System;
using System.Collections.Generic;
using System.Linq;
using TriadNpcSheet = Lumina.Excel.Sheets.TripleTriad;

namespace Saucy.TripleTriad;

internal static class TriadNpcUnlockHelper
{
    public enum RejectMode
    {
        Silent,
        Announce
    }

    private const byte AnyQuestJoin = 2;

    private static readonly TimeSpan AnnounceThrottle = TimeSpan.FromSeconds(30);
    private static string? lastAnnouncedReason;
    private static DateTime lastAnnouncedUtc;

    public static bool IsUnlocked(TriadNpc? npc, out string reason)
    {
        reason = string.Empty;
        if (npc == null || TriadGenericOpponent.HasUnknownDeck(npc))
        {
            return true;
        }

        if (!TryResolveGameNpcInfo(npc, out var info))
        {
            reason = FormatCouldNotVerifyMessage(npc.Name);
            return false;
        }

        var missingQuests = GetMissingQuests(info, out var needsOnlyOne);
        if (missingQuests.Count > 0)
        {
            reason = FormatLockedMessage(npc.Name, missingQuests, needsOnlyOne);
            return false;
        }

        return true;
    }

    public static bool TryRejectForClick(TriadNpc? npc, out string reason) =>
        TryReject(npc, out reason, RejectMode.Announce);

    public static bool TryReject(TriadNpc? npc, out string reason, RejectMode mode = RejectMode.Silent)
    {
        if (IsUnlocked(npc, out reason))
        {
            return false;
        }

        if (mode == RejectMode.Announce)
        {
            Announce(reason);
        }

        return true;
    }

    public static void Announce(string reason)
    {
        if (string.IsNullOrEmpty(reason))
        {
            return;
        }

        if (string.Equals(reason, lastAnnouncedReason, StringComparison.Ordinal) &&
            DateTime.UtcNow - lastAnnouncedUtc < AnnounceThrottle)
        {
            return;
        }

        lastAnnouncedReason = reason;
        lastAnnouncedUtc = DateTime.UtcNow;
        Svc.Chat.PrintError(reason);
    }

    public static string? TryGetTooltipLine(TriadNpc? npc) =>
        npc == null || IsUnlocked(npc, out var reason) ? null : reason;

    public static uint GetMissingQuest(GameNpcInfo info) =>
        GetMissingQuests(info, out _).FirstOrDefault();

    public static string? GetQuestName(uint questId) =>
        Svc.Data.GetExcelSheet<Quest>().GetRowOrDefault(questId)?.Name.ToString();

    private static string FormatLockedMessage(string npcName, List<uint> missingQuests, bool needsOnlyOne)
    {
        var labels = string.Join(ChatStrings.Text, missingQuests.Select(questId => FormatQuestLabel(questId, GetQuestName(questId))));
        return Loc.Format(needsOnlyOne ? ChatStrings.XSTripleTriadIsnTUnlockedYetCompleteOneOfX : ChatStrings.XSTripleTriadIsnTUnlockedYetCompleteXFirst, npcName, labels);
    }

    private static string FormatCouldNotVerifyMessage(string npcName) =>
        Loc.Format(ChatStrings.CouldNotVerifyTripleTriadUnlockForX, npcName);

    public static string FormatNavigationInteractAbortMessage(TriadNpc? npc) =>
        Loc.Format(ChatStrings.TripleTriadIsNotAvailableWithXUnlockedYetAborting,
            npc?.Name ?? ChatStrings.ThisNPC);

    private static string FormatQuestLabel(uint questId, string? questName) =>
        string.IsNullOrEmpty(questName) ? Loc.Format(ChatStrings.QuestX, questId) : Loc.Format(ChatStrings.X, questName);

    private static bool TryResolveGameNpcInfo(TriadNpc npc, out GameNpcInfo info) =>
        GameNpcDB.Get().mapNpcs.TryGetValue(npc.Id, out info!);

    private static List<uint> GetMissingQuests(GameNpcInfo info, out bool needsOnlyOne)
    {
        needsOnlyOne = false;
        if (TriadMemoryReads.TryIsNpcBeatenOnce(info.triadId) ||
            Svc.Data.GetExcelSheet<TriadNpcSheet>().GetRowOrDefault((uint)info.triadId) is not { } row)
        {
            return [];
        }

        needsOnlyOne = row.PreviousQuestJoin == AnyQuestJoin;
        var quests = row.PreviousQuest.Select(static quest => quest.RowId).Where(static questId => questId != 0).ToList();
        var missing = quests.Where(static questId => !TriadMemoryReads.IsQuestCompleteOrUnneeded(questId)).ToList();
        return needsOnlyOne && missing.Count < quests.Count ? [] : missing;
    }
}
