using Lumina.Data.Files;
using Lumina.Data.Parsing.Layer;
using Lumina.Excel.Sheets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Saucy.Framework;

internal static class LayoutPositions
{
    private static readonly Dictionary<uint, Dictionary<uint, Vector3>> Territories = [];
    private static readonly HashSet<(uint, uint)> Missing = [];

    public static Vector3 Get(uint territory, uint baseId)
    {
        if (!Territories.TryGetValue(territory, out var positions))
        {
            positions = Load(territory);
            Territories[territory] = positions;
        }

        if (positions.TryGetValue(baseId, out var position))
        {
            return position;
        }

        if (Missing.Add((territory, baseId)))
        {
            Svc.Log.Error($"[Layout] {baseId} is not in the layout files of territory {territory}");
        }

        return Vector3.Zero;
    }

    private static Dictionary<uint, Vector3> Load(uint territory)
    {
        var result = new Dictionary<uint, Vector3>();
        try
        {
            var bg = Svc.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(territory)?.Bg.ExtractText();
            var level = bg?.IndexOf("/level/", StringComparison.Ordinal) ?? -1;
            if (bg == null || level < 0)
            {
                return result;
            }

            var layers = ((string[])["planevent", "planmap", "planner"])
                .SelectMany(file => Svc.Data.GetFile<LgbFile>($"bg/{bg[..level]}/level/{file}.lgb")?.Layers ?? [])
                .OrderBy(layer => layer.FestivalID != 0);
            foreach (var obj in layers.SelectMany(layer => layer.InstanceObjects))
            {
                var baseId = obj.Object switch
                {
                    LayerCommon.ENPCInstanceObject npc => npc.ParentData.ParentData.BaseId,
                    LayerCommon.EventInstanceObject eventObject => eventObject.ParentData.BaseId,
                    _ => 0u
                };
                if (baseId != 0)
                {
                    var t = obj.Transform.Translation;
                    result.TryAdd(baseId, new Vector3(t.X, t.Y, t.Z));
                }
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, $"[Layout] Could not read the layout files of territory {territory}");
        }

        return result;
    }
}
