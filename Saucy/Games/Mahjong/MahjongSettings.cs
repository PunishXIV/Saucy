using System;
using System.Collections.Generic;
using System.Numerics;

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

    public static readonly IReadOnlyDictionary<uint, Vector3> TablePositions = new Dictionary<uint, Vector3>
    {
        [NoviceTable] = new(54.25f, 21.35f, 80.31f),
        [IntermediateTable] = new(59.92f, 21.35f, 78.05f),
        [AdvancedTable] = new(61.36f, 21.35f, 84.73f)
    };

    public static bool IsTable(uint source) => TablePositions.ContainsKey(source);
}
