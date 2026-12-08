using FFXIVClientStructs.FFXIV.Component.GUI;
using Saucy.OutOnALimb.ECEmbedded;
using System;
using System.Runtime.InteropServices;
using static ECommons.GenericHelpers;
namespace Saucy.FinerMiner;

internal static unsafe class FinerMinerInfo
{
    public const string AddonName = "MiniGameMiner";

    public const int AimButtonOffset = 0x238;

    private const float CursorScaleMin = 0.5f;

    private const float CursorScaleRange = 8.5f;

    public static int? GetDrawnCursorPercent()
    {
        if (!TryGetAddonByName<AtkUnitBase>(AddonName, out var addon) || !IsAddonReady(addon))
        {
            return null;
        }

        var node = addon->GetNodeById(NodeIds.Cursor);
        if (node == null)
        {
            return null;
        }

        var percent = (node->ScaleX - CursorScaleMin) / CursorScaleRange * 100f;
        return (int)Math.Round(Math.Clamp(percent, 0f, 100f));
    }

    public static class NodeIds
    {
        public const uint Cursor = 15;

        public const uint SwingButton = 21;
    }

    public static class AtkValueIndex
    {
        public const int State = 0;

        public const int SwingsLeft = 11;
    }
}

internal enum FinerMinerState : uint
{
    TurnReady = 3
}

[StructLayout(LayoutKind.Explicit)]
internal unsafe struct AddonMiniGameMiner
{
    [FieldOffset(0)] public AtkUnitBase AtkUnitBase;

    [FieldOffset(0x2D1)] public byte HitPendingRaw;

    [FieldOffset(0x328)] public uint Health;

    public readonly bool HitPending => HitPendingRaw != 0;

    internal static AddonMiniGameMiner* From(AtkUnitBase* addon) => (AddonMiniGameMiner*)addon;
}

public unsafe class ReaderMiniGameMiner(AtkUnitBase* UnitBase, int BeginOffset = 0) : AtkReader(UnitBase, BeginOffset)
{
    public uint State => ReadUInt(FinerMinerInfo.AtkValueIndex.State) ?? 0;

    public uint SwingsLeft => ReadUInt(FinerMinerInfo.AtkValueIndex.SwingsLeft) ?? 0;
}
