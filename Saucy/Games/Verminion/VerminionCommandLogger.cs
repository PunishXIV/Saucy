using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;
using System;
using System.Numerics;

namespace Saucy.Verminion;

internal static unsafe class VerminionCommandLogger
{
    private delegate bool ExecuteCommandDelegate(int command, int param1, int param2, int param3, int param4);
    private delegate bool ExecuteLocationCommandDelegate(int command, Vector3* position, int param1, int param2, int param3, int param4);
    private delegate bool UseActionDelegate(ActionManager* manager, ActionType type, uint actionId, ulong targetId, uint extraParam,
        ActionManager.UseActionMode mode, uint comboRouteId, bool* outOptAreaTargeted);
    private delegate bool UseActionLocationDelegate(ActionManager* manager, ActionType type, uint actionId, ulong targetId, Vector3* location,
        uint extraParam, byte a7);

    private static Hook<ExecuteCommandDelegate>? executeCommand;
    private static Hook<ExecuteLocationCommandDelegate>? executeLocationCommand;
    private static Hook<UseActionDelegate>? useAction;
    private static Hook<UseActionLocationDelegate>? useActionLocation;

    public static bool Enabled => executeCommand != null;

    public static void SetEnabled(bool on)
    {
        if (on == Enabled)
        {
            return;
        }

        if (!on)
        {
            Disable();
            return;
        }

        try
        {
            executeCommand = Svc.Hook.HookFromAddress<ExecuteCommandDelegate>(GameMain.Addresses.ExecuteCommand.Value, ExecuteCommandDetour);
            executeLocationCommand = Svc.Hook.HookFromAddress<ExecuteLocationCommandDelegate>(GameMain.Addresses.ExecuteLocationCommand.Value, ExecuteLocationCommandDetour);
            useAction = Svc.Hook.HookFromAddress<UseActionDelegate>(ActionManager.Addresses.UseAction.Value, UseActionDetour);
            useActionLocation = Svc.Hook.HookFromAddress<UseActionLocationDelegate>(ActionManager.Addresses.UseActionLocation.Value, UseActionLocationDetour);
            executeCommand.Enable();
            executeLocationCommand.Enable();
            useAction.Enable();
            useActionLocation.Enable();
            Svc.Log.Information("[Verminion] Command logger on");
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "[Verminion] Command logger could not hook");
            Disable();
        }
    }

    public static void Disable()
    {
        executeCommand?.Dispose();
        executeLocationCommand?.Dispose();
        useAction?.Dispose();
        useActionLocation?.Dispose();
        executeCommand = null;
        executeLocationCommand = null;
        useAction = null;
        useActionLocation = null;
    }

    private static bool ExecuteCommandDetour(int command, int param1, int param2, int param3, int param4)
    {
        Svc.Log.Information($"[Verminion] ExecuteCommand {command} ({param1}, {param2}, {param3}, {param4}){Where()}");
        return executeCommand!.Original(command, param1, param2, param3, param4);
    }

    private static bool ExecuteLocationCommandDetour(int command, Vector3* position, int param1, int param2, int param3, int param4)
    {
        Svc.Log.Information($"[Verminion] ExecuteLocationCommand {command} at {(position != null ? *position : default)} ({param1}, {param2}, {param3}, {param4}){Where()}");
        return executeLocationCommand!.Original(command, position, param1, param2, param3, param4);
    }

    private static bool UseActionDetour(ActionManager* manager, ActionType type, uint actionId, ulong targetId, uint extraParam,
        ActionManager.UseActionMode mode, uint comboRouteId, bool* outOptAreaTargeted)
    {
        Svc.Log.Information($"[Verminion] UseAction {type} {actionId} target {Describe(targetId)} extra {extraParam} mode {mode}{Where()}");
        return useAction!.Original(manager, type, actionId, targetId, extraParam, mode, comboRouteId, outOptAreaTargeted);
    }

    private static bool UseActionLocationDetour(ActionManager* manager, ActionType type, uint actionId, ulong targetId, Vector3* location,
        uint extraParam, byte a7)
    {
        Svc.Log.Information($"[Verminion] UseActionLocation {type} {actionId} target {Describe(targetId)} at {(location != null ? *location : default)} extra {extraParam} {a7}{Where()}");
        return useActionLocation!.Original(manager, type, actionId, targetId, location, extraParam, a7);
    }

    private static string Describe(ulong targetId)
    {
        var obj = Svc.Objects.SearchById(targetId);
        return obj == null ? $"{targetId:X}" : $"{obj.Name} (base {obj.BaseId}, kind {obj.ObjectKind}, {targetId:X})";
    }

    private static string Where() => $" [territory {Svc.ClientState.TerritoryType}]";
}
