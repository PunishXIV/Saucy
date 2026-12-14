using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
namespace Saucy.OutOnALimb.ECEmbedded;

public abstract unsafe class AtkReader(AtkUnitBase* UnitBase, int BeginOffset = 0)
{
    public AtkReader(nint UnitBasePtr, int BeginOffset = 0) : this((AtkUnitBase*)UnitBasePtr, BeginOffset) { }

    protected uint? ReadUInt(int n)
    {
        var num = n + BeginOffset;
        EnsureCount(UnitBase, num);
        var value = UnitBase->AtkValues[num];
        if (value.Type == 0)
        {
            return null;
        }
        if (value.Type != AtkValueType.UInt)
        {
            throw new InvalidCastException($"Value {num} from Addon {UnitBase->NameString} was requested as uint but it was {value.Type}");
        }
        return value.UInt;
    }

    private void EnsureCount(AtkUnitBase* Addon, int num)
    {
        if (num >= Addon->AtkValuesCount)
        {
            throw new ArgumentOutOfRangeException(nameof(num));
        }
    }
}
