using ECommons.EzIpcManager;
using System;
using System.Collections.Generic;
namespace Saucy.IPC;

internal static class BossMod
{
    public const string GateAiPresetName = "VBM AI";

    [EzIPC("Presets.GetActiveList")]
    private static Func<List<string>> PresetsGetActiveListRpc = null!;

    [EzIPC("Presets.SetActiveList")]
    private static Func<List<string>, bool> PresetsSetActiveListRpc = null!;

    [EzIPC("Presets.SetActive")]
    private static Func<string, bool> PresetsSetActiveRpc = null!;

    [EzIPC("Presets.ClearActive")]
    private static Func<bool> PresetsClearActiveRpc = null!;

    private static List<string> _savedActivePresets = [];
    private static bool _gateAiEngaged;

    public static bool IsInstalled => SubscriptionManager.IsInitialized(IPCNames.BossMod);

    public static bool TryEnableGateAi()
    {
        if (!IsInstalled)
        {
            return false;
        }

        if (_gateAiEngaged)
        {
            return true;
        }

        _savedActivePresets = PresetsGetActiveListRpc.TryInvoke(out var active) ? active ?? [] : [];
        if (!PresetsSetActiveRpc.TryInvoke(GateAiPresetName, out var started) || !started)
        {
            return false;
        }

        _gateAiEngaged = true;
        return true;
    }

    public static void TryDisableGateAi()
    {
        if (!_gateAiEngaged || !IsInstalled)
        {
            _gateAiEngaged = false;
            return;
        }

        _gateAiEngaged = false;

        if (!PresetsSetActiveListRpc.TryInvoke(_savedActivePresets, out var restored) || !restored)
        {
            PresetsClearActiveRpc.TryInvoke(out var _);
        }

        _savedActivePresets = [];
    }
}
