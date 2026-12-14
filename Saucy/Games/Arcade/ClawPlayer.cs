using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Component.GUI;
namespace Saucy.Arcade;

internal sealed unsafe class ClawPlayer(GoldSaucerArcadeMachine machine, uint[] baseIds, string addonName)
    : ArcadePlayer(machine, baseIds, addonName)
{
    private const uint RightButtonNodeId = 2;
    private const uint UpButtonNodeId = 3;

    private const int PrizesOffset = 0x2E8;
    private const int PhaseOffset = 0x334;
    private const int ClawXOffset = 0x338;
    private const int ClawYOffset = 0x33C;
    private const int IsHoldingOffset = 0x340;

    private const int PrizeCount = 3;
    private const int PrizeSize = 16;
    private const int PrizeXOffset = 8;
    private const int PrizeYOffset = 10;
    private const int PrizeValueOffset = 14;

    private const byte MovingRight = 1;
    private const byte MovingUp = 2;

    protected override void Play(AtkUnitBase* window)
    {
        var data = (byte*)window;
        var phase = data[PhaseOffset];
        if (phase is not (MovingRight or MovingUp))
        {
            return;
        }

        var button = phase == MovingRight ? RightButtonNodeId : UpButtonNodeId;
        if (data[IsHoldingOffset] == 0)
        {
            if (IsReady(window) && EzThrottler.Throttle("Saucy.MooglesPaw.Hold", 300))
            {
                SendButtonEvent(window, button, AtkEventType.ButtonPress, phase);
            }

            return;
        }

        var prize = FindBestPrize(data);
        var claw = *(float*)(data + (phase == MovingRight ? ClawXOffset : ClawYOffset));
        if (claw >= *(short*)(prize + (phase == MovingRight ? PrizeXOffset : PrizeYOffset)))
        {
            SendButtonEvent(window, button, AtkEventType.ButtonClick, phase);
        }
    }

    private static byte* FindBestPrize(byte* data)
    {
        var best = data + PrizesOffset;
        for (var i = 1; i < PrizeCount; i++)
        {
            var prize = data + PrizesOffset + (i * PrizeSize);
            if (prize[PrizeValueOffset] > best[PrizeValueOffset])
            {
                best = prize;
            }
        }

        return best;
    }

    protected override string Describe(AtkUnitBase* window)
    {
        var data = (byte*)window;
        var prize = FindBestPrize(data);
        return $"phase {data[PhaseOffset]} ready {IsReady(window)} holding {data[IsHoldingOffset]} " +
               $"claw {*(float*)(data + ClawXOffset):F0}/{*(float*)(data + ClawYOffset):F0} " +
               $"prize {*(short*)(prize + PrizeXOffset)}/{*(short*)(prize + PrizeYOffset)} value {prize[PrizeValueOffset]}";
    }
}
