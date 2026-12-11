using FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer;
using System.Text;
using GameFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace Saucy.Framework;

internal static unsafe class GateDirectorLogger
{
    private const int StateOffset = 0x7A0;
    private const uint EntryClosedFlag = 0x20;
    private static readonly uint[] GateNpcBaseIds = [1016306, 1031796, 1010476];

    private static string lastKey = string.Empty;

    public static bool Enabled { get; private set; }

    public static void SetEnabled(bool on)
    {
        if (on == Enabled)
        {
            return;
        }

        Enabled = on;
        lastKey = string.Empty;
        if (on)
        {
            Svc.Framework.Update += OnUpdate;
            Svc.Log.Information("[GateDirector] Logging on");
        }
        else
        {
            Svc.Framework.Update -= OnUpdate;
            Svc.Log.Information("[GateDirector] Logging off");
        }
    }

    public static void Disable() => SetEnabled(false);

    public static string Describe()
    {
        var key = DescribeChanging();
        var server = GameFramework.GetServerTime();
        var dir = Director();
        var left = dir == null || dir->EndTimestamp == 0 ? "-" : (dir->EndTimestamp - server).ToString();
        return $"{key} | server {server} | end-server {left}s";
    }

    private static void OnUpdate(IFramework framework)
    {
        var key = DescribeChanging();
        if (key == lastKey)
        {
            return;
        }

        lastKey = key;
        Svc.Log.Information($"[GateDirector] {Describe()}");
    }

    private static GFateDirector* Director()
    {
        var mgr = GoldSaucerManager.Instance();
        return mgr == null ? null : mgr->CurrentGFateDirector;
    }

    private static string DescribeChanging()
    {
        var sb = new StringBuilder();
        var dir = Director();
        if (dir == null)
        {
            sb.Append("director none");
        }
        else
        {
            var flags = (uint)dir->Flags;
            sb.Append($"director {dir->GateType} | state {*((byte*)dir + StateOffset)} | flags 0x{flags:X} (0x20 {((flags & EntryClosedFlag) != 0 ? "on" : "off")}) | end {dir->EndTimestamp}");
        }

        foreach (var baseId in GateNpcBaseIds)
        {
            var npc = ObjectHelper.FindNearestByBaseId(baseId);
            if (npc != null)
            {
                sb.Append($" | npc {baseId} icon {(ObjectHelper.HasNamePlateIcon(npc) ? "yes" : "no")}");
            }
        }

        return sb.ToString();
    }
}
