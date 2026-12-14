using FFXIVClientStructs.FFXIV.Component.GUI;
namespace Saucy.Arcade;

internal sealed unsafe class GaugePlayer(GoldSaucerArcadeMachine machine, uint[] baseIds, string addonName, uint buttonNodeId, int bestHitZone, bool waitsForReady)
    : ArcadePlayer(machine, baseIds, addonName)
{
    private const int HitZoneOffset = 0x2B8;

    private static int GetHitZone(AtkUnitBase* window) => *(int*)((byte*)window + HitZoneOffset);

    protected override void Play(AtkUnitBase* window)
    {
        // Pressing again during the swing restarts its animation, and the round never ends.
        if (GetHitZone(window) == bestHitZone && (!waitsForReady || IsReady(window)))
        {
            SendButtonEvent(window, buttonNodeId, AtkEventType.ButtonPress, 0);
        }
    }

    protected override string Describe(AtkUnitBase* window) => $"hit zone {GetHitZone(window)} (best {bestHitZone}), ready {IsReady(window)}";
}
