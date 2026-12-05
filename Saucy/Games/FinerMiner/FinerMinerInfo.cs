using FFXIVClientStructs.FFXIV.Component.GUI;
using Saucy.OutOnALimb.ECEmbedded;
using System;
using System.Runtime.InteropServices;
using static ECommons.GenericHelpers;
namespace Saucy.FinerMiner;

/// <summary>
///     Client facts for the Gold Saucer arcade game "The Finer Miner", taken from static analysis
///     of AddonMiniGameMiner and its bases (AddonGoldSaucerGatheringMiniGameBase,
///     AddonGoldSaucerMiniGameBase). The game shares its bases with Out on a Limb
///     (MiniGameBotanist), so the AtkValues and base fields are the same and only the node ids
///     and the cursor differ.
/// </summary>
internal static unsafe class FinerMinerInfo
{
    public const string AddonName = "MiniGameMiner";

    /// <summary>
    ///     Offset of the button pointer in AddonGoldSaucerMiniGameBase, set by the addon's own setup.
    ///     Used for MiniGameAimg, whose button node id depends on the layout.
    /// </summary>
    public const int AimButtonOffset = 0x238;

    /// <summary>The cursor node is scaled, not rotated: scale = position * 8.5 / 10000 + 0.5.</summary>
    private const float CursorScaleMin = 0.5f;

    private const float CursorScaleRange = 8.5f;

    /// <summary>Cursor position as drawn, 0 to 100, read back from the scale of the cursor node.</summary>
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

    /// <summary>Node ids resolved in AddonMiniGameMiner.OnSetup. Out on a Limb's id is in the comment.</summary>
    public static class NodeIds
    {
        /// <summary>Moving cursor. Limb: 17.</summary>
        public const uint Cursor = 15;

        /// <summary>Swing button. Limb: 24.</summary>
        public const uint SwingButton = 21;
    }

    /// <summary>AtkValues read by the base classes. Indexes match Out on a Limb.</summary>
    public static class AtkValueIndex
    {
        /// <summary>UInt. See <see cref="FinerMinerState" />.</summary>
        public const int State = 0;

        /// <summary>UInt.</summary>
        public const int SwingsLeft = 11;
    }
}

/// <summary>Values of <see cref="FinerMinerInfo.AtkValueIndex.State" />, handled in AddonGoldSaucerMiniGameBase.OnRefresh.</summary>
internal enum FinerMinerState : uint
{
    /// <summary>A swing can be made. Clears HitPending.</summary>
    TurnReady = 3
}

[StructLayout(LayoutKind.Explicit)]
internal unsafe struct AddonMiniGameMiner
{
    [FieldOffset(0)] public AtkUnitBase AtkUnitBase;

    /// <summary>Set while a swing has been sent and its result is pending.</summary>
    [FieldOffset(0x2D1)] public byte HitPendingRaw;

    /// <summary>AtkValues[12] * 100.</summary>
    [FieldOffset(0x328)] public uint Health;

    public readonly bool HitPending => HitPendingRaw != 0;

    internal static AddonMiniGameMiner* From(AtkUnitBase* addon) => (AddonMiniGameMiner*)addon;
}

public unsafe class ReaderMiniGameMiner(AtkUnitBase* UnitBase, int BeginOffset = 0) : AtkReader(UnitBase, BeginOffset)
{
    public uint State => ReadUInt(FinerMinerInfo.AtkValueIndex.State) ?? 0;

    public uint SwingsLeft => ReadUInt(FinerMinerInfo.AtkValueIndex.SwingsLeft) ?? 0;
}
