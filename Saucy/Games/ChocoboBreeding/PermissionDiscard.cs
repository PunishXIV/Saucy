using ECommons.GameHelpers;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;
using Saucy.Framework;
using System;
using System.Collections.Generic;

namespace Saucy.ChocoboBreeding;

internal static unsafe class PermissionDiscard
{
    private const long TimeoutMs = 20000;
    private const long OwnPromptMs = 3000;

    private static readonly Queue<uint> pending = [];
    private static uint item;
    private static int lastCount;
    private static long progressAt;
    private static long requestedAt;

    public static bool IsRunning => item != 0;

    public static void Start(params IEnumerable<uint> forms)
    {
        pending.Clear();
        foreach (var form in forms)
        {
            pending.Enqueue(form);
        }

        StartNext();
    }

    private static void StartNext()
    {
        if (!pending.TryDequeue(out item))
        {
            return;
        }

        lastCount = Count();
        progressAt = Environment.TickCount64;
        requestedAt = 0;
        Svc.Log.Information($"[ChocoboBreeding] Discarding {lastCount} leftover {RaceChocobo.ItemName(item)}");
    }

    public static void Stop()
    {
        pending.Clear();
        item = 0;
    }

    public static void Tick()
    {
        var count = Count();
        if (count < lastCount)
        {
            lastCount = count;
            progressAt = Environment.TickCount64;
        }

        if (!RaceChocobo.TryFindSlot(item, out var bag, out var slot) || Environment.TickCount64 - progressAt > TimeoutMs)
        {
            if (count > 0)
            {
                Svc.Log.Warning($"[ChocoboBreeding] Gave up discarding {RaceChocobo.ItemName(item)}, {count} left");
                Stop();
                return;
            }

            StartNext();
            return;
        }

        if (SelectYesnoHelper.TryGetVisible(out var yesno))
        {
            // The game's discard question is a blocked prompt everywhere else; only answer the one Saucy just asked for.
            if (Environment.TickCount64 - requestedAt < OwnPromptMs && NamesItem(SelectYesnoHelper.GetPromptText(yesno)) &&
                EzThrottler.Throttle("Saucy.Breeding.DiscardYes", 800))
            {
                SelectYesnoHelper.PressYes(yesno);
                requestedAt = 0;
            }

            return;
        }

        if (Player.Interactable && EzThrottler.Throttle("Saucy.Breeding.Discard", 1500))
        {
            var entry = InventoryManager.Instance()->GetInventoryContainer(bag)->GetInventorySlot(slot);
            AgentInventoryContext.Instance()->DiscardItem(entry, bag, slot, AgentModule.Instance()->GetAgentByInternalId(AgentId.Inventory)->GetAddonId());
            requestedAt = Environment.TickCount64;
        }
    }

    private static int Count() => InventoryManager.Instance()->GetInventoryItemCount(item);

    private static bool NamesItem(string prompt)
    {
        var row = Svc.Data.GetExcelSheet<Item>().GetRow(item);
        return Contains(prompt, row.Name.ToString()) || Contains(prompt, row.Singular.ToString());
    }

    private static bool Contains(string prompt, string name) =>
        name.Length > 0 && Strip(prompt).Contains(Strip(name), StringComparison.OrdinalIgnoreCase);

    private static string Strip(string text) => string.Concat(text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
