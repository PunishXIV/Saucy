using System;

namespace Saucy.Mahjong;

[Serializable]
public class MahjongSettings
{
    public uint Source { get; set; } = MahjongSources.NoviceTable;
    public int MatchCount { get; set; } = 1;
    public bool WinsOnly { get; set; }
}

public static class MahjongSources
{
    public const uint NoviceTable = 2009669;
    public const uint IntermediateTable = 2009707;
    public const uint AdvancedTable = 2009708;
    public const uint DutyTerritory = 831;
    public const ushort GoldSaucerTerritory = 144;

    public static bool IsTable(uint source) => source is NoviceTable or IntermediateTable or AdvancedTable;
}
