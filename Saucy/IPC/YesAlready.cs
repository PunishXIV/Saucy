using Dalamud.Game.ClientState.Conditions;
using ECommons.EzSharedDataManager;
using Saucy.Framework;
using System;
using System.Collections.Generic;
namespace Saucy.IPC;

internal static class YesAlready
{
    private const string StopRequestsKey = "YesAlready.StopRequests";

    // YesAlready answers a window the moment it opens, so the pause has to outlast the gap between two windows.
    private static readonly TimedFlowWindow Hold = new(TimeSpan.FromSeconds(3));

    private static bool pausedBySaucy;

    public static void SyncForGameActivity(bool gamePlaying)
    {
        if (gamePlaying)
        {
            Hold.Mark();
        }
        else if (Svc.Condition[ConditionFlag.BetweenAreas])
        {
            Hold.Clear();
        }

        if (Hold.IsActive)
        {
            if (!pausedBySaucy)
            {
                Lock();
                pausedBySaucy = true;
            }

            return;
        }

        ResumeIfPausedBySaucy();
    }

    public static void ResumeIfPausedBySaucy()
    {
        if (!pausedBySaucy)
        {
            return;
        }

        pausedBySaucy = false;
        Unlock();
    }

    private static void Lock()
    {
        if (EzSharedData.TryGet<HashSet<string>>(StopRequestsKey, out var data))
        {
            data.Add(Svc.PluginInterface.Manifest.InternalName);
        }
    }

    private static void Unlock()
    {
        if (EzSharedData.TryGet<HashSet<string>>(StopRequestsKey, out var data))
        {
            data.Remove(Svc.PluginInterface.Manifest.InternalName);
        }
    }
}
