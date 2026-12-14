#if DEBUG
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Memory;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
using System.Collections.Generic;
namespace Saucy.TripleTriad.UI;

internal static unsafe class TriadTournamentLogger
{
    private static readonly string[] TriadWindows =
    [
        "TripleTriad", "TripleTriadRequest", "TripleTriadResult", "TripleTriadSelDeck", "TripleTriadRanking", "TripleTriadRule",
        "TripleTriadRuleAnnounce", "TripleTriadRuleSetting", "TripleTriadPlayerInfo", "TripleTriadTournamentResult",
        "TripleTriadTournamentReward", "TripleTriadTournamentMatchList", "TripleTriadTournamentMLReport", "TripleTriadPickUpDeckSelect",
        "TripleTriadDeckConfirmation", "TripleTriadRoundResult", "LovmConfirm", "GSInfoGeneral"
    ];

    private static readonly string[] SharedWindows = ["SelectString", "SelectIconString", "SelectYesno", "SelectOk", "Talk", "ContentsFinderConfirm"];

    private static readonly uint[] GoldSaucerTerritories =
    [
        144, // Gold Saucer
        388, // Chocobo Square
        579, // Battlehall
        940, // Open Tournament
        941, // Invitational Parlor
    ];

    private static readonly Dictionary<string, string> LastValues = [];

    public static void Enable()
    {
        string[] windows = [.. TriadWindows, .. SharedWindows];
        Svc.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, windows, OnWindow);
        Svc.AddonLifecycle.RegisterListener(AddonEvent.PostRefresh, windows, OnWindow);
        Svc.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, windows, OnWindow);
        Svc.AddonLifecycle.RegisterListener(AddonEvent.PostReceiveEvent, windows, OnInput);
        Svc.Condition.ConditionChange += OnCondition;
        Svc.ClientState.TerritoryChanged += OnTerritory;
        Svc.Log.Information("[TriadTournament] Logger on");
    }

    public static void Disable()
    {
        Svc.AddonLifecycle.UnregisterListener(OnWindow);
        Svc.AddonLifecycle.UnregisterListener(OnInput);
        Svc.Condition.ConditionChange -= OnCondition;
        Svc.ClientState.TerritoryChanged -= OnTerritory;
        LastValues.Clear();
    }

    private static bool InGoldSaucer => Array.IndexOf(GoldSaucerTerritories, Svc.ClientState.TerritoryType) >= 0;

    private static bool ShouldLog(string window) => InGoldSaucer || Array.IndexOf(TriadWindows, window) >= 0;

    private static void OnWindow(AddonEvent type, AddonArgs args)
    {
        if (!ShouldLog(args.AddonName))
        {
            return;
        }

        if (type == AddonEvent.PreFinalize)
        {
            LastValues.Remove(args.AddonName);
            Log($"{args.AddonName} closed");
            return;
        }

        var unit = (AtkUnitBase*)args.Addon.Address;
        if (unit == null || unit->AtkValues == null)
        {
            return;
        }

        var parts = new List<string>();
        for (var idx = 0; idx < unit->AtkValuesCount; idx++)
        {
            if (Describe(unit->AtkValues[idx]) is { } value)
            {
                parts.Add($"[{idx}]={value}");
            }
        }

        var values = string.Join(" ", parts);
        if (type == AddonEvent.PostRefresh && LastValues.TryGetValue(args.AddonName, out var last) && last == values)
        {
            return;
        }

        LastValues[args.AddonName] = values;
        Log($"{args.AddonName} {type} target={Svc.Targets.Target?.BaseId ?? 0} {values}");
    }

    private static string? Describe(AtkValue value) => value.Type switch
    {
        AtkValueType.Int => value.Int.ToString(),
        AtkValueType.UInt => value.UInt + "u",
        AtkValueType.Bool => value.Byte != 0 ? "true" : "false",
        AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString when value.String.Value != null =>
            $"\"{MemoryHelper.ReadSeStringNullTerminated((nint)value.String.Value).TextValue.ReplaceLineEndings(" / ")}\"",
        _ => null
    };

    private static void OnInput(AddonEvent type, AddonArgs args)
    {
        if (args is not AddonReceiveEventArgs input || !ShouldLog(args.AddonName))
        {
            return;
        }

        var eventType = (AtkEventType)input.AtkEventType;
        if (eventType is AtkEventType.ButtonClick or AtkEventType.ListItemClick or AtkEventType.MouseClick)
        {
            Log($"{args.AddonName} {eventType} param={input.EventParam}");
        }
    }

    private static void OnCondition(ConditionFlag flag, bool value)
    {
        if (InGoldSaucer)
        {
            Log($"Condition {(int)flag} {flag}={value}");
        }
    }

    private static void OnTerritory(uint territory) => Log($"Territory {territory}");

    private static void Log(string line) => Svc.Log.Information($"[TriadTournament] {line}");
}
#endif
