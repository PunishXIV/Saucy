using System.Collections.Generic;

namespace Saucy.Localization;

/// <summary>Simplified Chinese entries for chat and toast messages.</summary>
internal static class ChatZh
{
    public static readonly Dictionary<string, string> Entries = new()
    {
        // Saucy.cs — commands
        ["[Saucy] Triple Triad automation enabled."] = "[Saucy] 九宫幻卡自动化已启用。",
        ["[Saucy] Fixed match count enabled: {0} matches."] = "[Saucy] 已启用固定对局次数：{0} 场。",
        ["[Saucy] Usage: /saucy tt play <number of matches>"] = "[Saucy] 用法：/saucy tt play <对局次数>",
        ["[Saucy] Stopping after the first card drop."] = "[Saucy] 将在首次掉落卡牌后停止。",
        ["[Saucy] Farming all NPC cards once."] = "[Saucy] 将收集所有 NPC 卡牌各一张。",
        ["[Saucy] Unknown command. Available: /saucy, /saucy stop, /saucy d, /saucy tt go | stop | play <n> | cards any | cards all"] =
            "[Saucy] 未知命令。可用命令：/saucy、/saucy stop、/saucy d、/saucy tt go | stop | play <n> | cards any | cards all",

        // AutoRetainerPause.cs
        ["[Saucy] Pausing arcade automation — retainers ready at nearby bell."] = "[Saucy] 暂停街机自动化——附近传唤铃有雇员待处理。",
        ["[Saucy] AutoRetainer pause timed out; resuming automation."] = "[Saucy] AutoRetainer 暂停已超时，恢复自动化。",
        ["[Saucy] AutoRetainer finished; resuming automation."] = "[Saucy] AutoRetainer 处理完成，恢复自动化。",

        // Deck select automation
        ["[Saucy] Could not find deck {0} in the selection list."] = "[Saucy] 在选择列表中找不到卡组 {0}。",
        ["[Saucy] Could not use game recommended deck. Pick a deck manually or try another option."] =
            "[Saucy] 无法使用游戏推荐卡组，请手动选择卡组或尝试其他选项。",
        ["[Saucy] Using game recommended deck..."] = "[Saucy] 正在使用游戏推荐卡组…",
        ["[Saucy] Selecting first deck..."] = "[Saucy] 正在选择第一个卡组…",

        // Run session
        ["[Saucy] You already have every card from {0}. Farming MGP instead."] = "[Saucy] 你已拥有 {0} 的全部卡牌，改为刷取 MGP。",
        ["[Saucy] Stopped navigation, travel, and triad automation."] = "[Saucy] 已停止导航、传送与幻卡自动化。",

        // Battlehall
        ["[Saucy] The Battlehall is a Duty Finder instance.\nSaucy cannot path there — enter via Duty Finder."] =
            "[Saucy] 幻卡对战室是任务搜索器副本。\nSaucy 无法自动前往——请通过任务搜索器进入。",

        // Map navigation
        ["[Saucy] Navigation timed out."] = "[Saucy] 导航超时。",
        ["[Saucy] Could not reach the Triple Triad NPC."] = "[Saucy] 无法抵达九宫幻卡 NPC。",
        ["[Saucy] Arrived at {0}. Starting Triple Triad..."] = "[Saucy] 已抵达 {0}，正在开始九宫幻卡…",
        ["[Saucy] Could not open Triple Triad with this NPC."] = "[Saucy] 无法与该 NPC 开始九宫幻卡。",

        // Travel
        ["[Saucy] Stopped all navigation and automation."] = "[Saucy] 已停止所有导航与自动化。",
        ["[Saucy] Install or update MappingTheRealm to travel to NPCs from Saucy."] = "[Saucy] 请安装或更新 MappingTheRealm 以便从 Saucy 前往 NPC。",
        ["[Saucy] MappingTheRealm is busy. Try again in a moment."] = "[Saucy] MappingTheRealm 正忙，请稍后再试。",
        ["[Saucy] Travel to {0} was cancelled."] = "[Saucy] 前往 {0} 的移动已取消。",
        ["[Saucy] Could not travel to {0}: {1}"] = "[Saucy] 无法前往 {0}：{1}",
        ["[Saucy] Moving to {0}..."] = "[Saucy] 正在前往 {0}…",

        // NPC unlock
        ["[Saucy] {0}'s Triple Triad isn't unlocked yet — complete {1} first."] = "[Saucy] {0} 的九宫幻卡尚未解锁——请先完成 {1}。",
        ["[Saucy] {0}'s Triple Triad isn't unlocked yet."] = "[Saucy] {0} 的九宫幻卡尚未解锁。",
        ["[Saucy] {0}'s Triple Triad isn't unlocked yet — complete one of: {1}."] = "[Saucy] {0} 的九宫幻卡尚未解锁——请先完成以下任务之一：{1}。",
        ["[Saucy] Could not verify Triple Triad unlock for {0}."] = "[Saucy] 无法确认 {0} 的九宫幻卡解锁状态。",
        ["[Saucy] Triple Triad is not available with {0} (unlocked yet?). Aborting."] = "[Saucy] 无法与 {0} 进行九宫幻卡（可能尚未解锁），已中止。",
        ["this NPC"] = "该 NPC",
        ["quest #{0}"] = "任务 #{0}",

        // Punctuation keys used to build the "complete one of: …" quest list.
        [", "] = "、",
        ["\"{0}\""] = "“{0}”",

        // GATE runner
        ["[Saucy] Start the GATE runner in the Gold Saucer with MappingTheRealm installed."] = "[Saucy] 请在金碟游乐场内并安装 MappingTheRealm 后再启动自动机遇任务。",
        ["[Saucy] Stop the other game automation before starting the GATE runner."] = "[Saucy] 启动自动机遇任务前，请先停止其他游戏的自动化。",
        ["[Saucy] Enable Air Force One or automatic movement for an enabled GATE before starting."] = "[Saucy] 启动前请启用空军装甲驾驶员，或为已启用的机遇任务开启自动移动。",
        ["[Saucy] GATE runner started."] = "[Saucy] 自动机遇任务已启动。",
        ["[Saucy] GATE runner stopped."] = "[Saucy] 自动机遇任务已停止。",
        ["[Saucy] GATE runner stopped. Finishing the current round first."] = "[Saucy] 自动机遇任务已停止，正在完成当前这一局。",
        ["[Saucy] GATE runner timed out during a game. Stopping."] = "[Saucy] 自动机遇任务在游戏中超时，正在停止。",
        ["[Saucy] Could not enter this GATE. Waiting for the next one."] = "[Saucy] 无法进入本场机遇任务，等待下一场。",
        ["[Saucy] {0} GATE is starting. Travelling there after the current round."] = "[Saucy] 机遇任务「{0}」即将开始。将在本局结束后前往。",

        // Keybound Brawler
        ["[Saucy] Keybound Brawler played {0} matches. Auto-queue disabled."] = "[Saucy] Keybound Brawler 已完成 {0} 场对局。自动排队已关闭。",
        ["[Saucy] MGC cap reached. Keybound Brawler auto-queue disabled."] = "[Saucy] MGC 已达上限。Keybound Brawler 自动排队已关闭。",

        // GATE timeline
        ["[Saucy] {0} entry is open for {1} minutes. {2}."] = "[Saucy] {0} 现已开放报名，持续 {1} 分钟。{2}。",

        // Arcade module conflicts
        ["Disabled {0} to enable {1}."] = "已关闭「{0}」以启用「{1}」。",
        ["Disabled {0} and {1} to enable {2}."] = "已关闭「{0}」和「{1}」以启用「{2}」。"
    };
}
