using Dalamud.Game.ClientState.Conditions;
using ECommons;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
using System.Numerics;
using System.Runtime.InteropServices;
namespace Saucy.AirForce;

public class AirForceOne : Framework.Module
{
    public override string InternalName => ModuleNames.AirForceOne;
    private const string FireCachedTargetSignature = "48 8B C4 53 48 81 EC ?? ?? ?? ?? 0F 29 70 ?? 0F 57 C9 0F 29 78 ?? 48 8B D9 F3 0F 10 B9 ?? ?? ?? ?? BA FF FF 00 00";
    public override string Name => "Air Force One";

    public override void Enable()
    {
        Svc.Framework.Update += OnFrameworkUpdate;
        if (Svc.SigScanner.TryScanText(FireCachedTargetSignature, out var fireCachedTargetAddress))
        {
            AirForceAutomation.FireCachedTarget = Marshal.GetDelegateForFunctionPointer<AirForceAutomation.FireCachedTargetDelegate>(fireCachedTargetAddress);
        }
    }

    public override void Disable() => Svc.Framework.Update -= OnFrameworkUpdate;

    private static void OnFrameworkUpdate(IFramework _) => AirForceAutomation.OnUpdate();
}

public static unsafe class AirForceAutomation
{
    private const int MaxTargetWalk = 128;
    private const long MinShotIntervalMs = 500;
    private const int ResultMgpValueIndex = 2;

    internal static FireCachedTargetDelegate? FireCachedTarget;
    private static long LastShotAt;

    private static bool resultRecorded;

    private static void TrackResultScreen()
    {
        if (!GenericHelpers.TryGetAddonByName("RideShootingResult", out AtkUnitBase* result) || !result->IsReady())
        {
            resultRecorded = false;
            return;
        }

        if (resultRecorded || result->AtkValuesCount <= ResultMgpValueIndex)
        {
            return;
        }

        var mgp = (int)result->AtkValues[ResultMgpValueIndex].UInt;
        resultRecorded = true;
        StatsSessionClock.MarkAirForceActive();
        C.UpdateStats(stats =>
        {
            stats.AirForceMGP += StatsBonusHelper.ApplyMgpBonus(mgp);
            stats.AirForceGamesPlayed++;
        });
        C.Save();
        result->FireCallbackInt(-1);
    }

    public static void OnUpdate()
    {
        if (!C.IsModuleEnabled(ModuleNames.AirForceOne))
        {
            return;
        }
        TrackResultScreen();

        var inDuty = Svc.Condition[ConditionFlag.BoundByDuty95] &&
                     GenericHelpers.TryGetAddonByName("RideShooting", out AtkUnitBase* addon) &&
                     addon->IsReady();

        if (inDuty)
        {
            var now = Environment.TickCount64;
            if (now - LastShotAt < MinShotIntervalMs)
            {
                return;
            }

            var agent = AgentModule.Instance()->GetAgentByInternalId(AgentId.RideShooting);
            if (agent == null)
            {
                return;
            }

            var addonEventInterface = *(nint*)((byte*)agent + 0x30);
            if (addonEventInterface == 0)
            {
                return;
            }

            var context = addonEventInterface - 0x20;

            var target = FindBestTarget(context);
            if (target == 0)
            {
                return;
            }

            *(Vector3*)(context + 0xCA0) = *(Vector3*)(target + 0x00);
            *(int*)(context + 0xCB0) = 1;
            *(ushort*)(context + 0xCB4) = *(ushort*)(target + 0x30);

            FireCachedTarget?.Invoke(context);

            LastShotAt = now;
        }
    }

    private static nint FindBestTarget(nint context)
    {
        var sentinel = *(nint*)(context + 0xC58);
        if (sentinel == 0)
        {
            return 0;
        }

        nint best = 0;
        short bestScore = 0;

        var node = *(nint*)(sentinel + 0x00);
        for (var i = 0; i < MaxTargetWalk && node != 0 && node != sentinel; i++, node = *(nint*)(node + 0x00))
        {
            var target = *(nint*)(node + 0x10);
            if (target == 0)
            {
                continue;
            }

            var kind = *(int*)(target + 0x4C);
            var subState = *(int*)(target + 0x50);
            var targetType = *(nint*)(target + 0x40);

            if (kind != 2 || subState != 0 || targetType == 0)
            {
                continue;
            }

            var score = *(short*)(targetType + 0x04);
            if (score < bestScore)
            {
                continue;
            }

            best = target;
            bestScore = score;
        }

        return best;
    }

    internal delegate nint FireCachedTargetDelegate(nint context);
}
