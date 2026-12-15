using FFXIVClientStructs.FFXIV.Client.Enums;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System.Collections.Generic;
using System.Numerics;

namespace Saucy.Verminion;

internal enum VerminionPhase
{
    None = 0,
    ChoosingStarters = 3,
    SendingStarters = 4,
    Battle = 5,
    Over = 6
}

internal enum VerminionStructureKind
{
    Gate,
    ArcanaStone,
    SearchEye,
    Shield
}

internal sealed record VerminionStructure(int Index, bool IsAlive, int Hp, Vector3 Position)
{
    public VerminionStructureKind Kind => Index switch
    {
        < 3 => VerminionStructureKind.Gate,
        < 6 => VerminionStructureKind.ArcanaStone,
        6 => VerminionStructureKind.SearchEye,
        _ => VerminionStructureKind.Shield
    };
}

internal sealed record VerminionQueued(uint MinionId, int Gate);

internal sealed record VerminionMinion(uint EntityId, uint MinionId, int Hp, int MaxHp, bool IsSpecialReady);

internal static unsafe class VerminionGame
{
    // VerminionDirector offsets from IDA; not in ClientStructs.
    private const int PhaseOffset = 0x628;
    private const int StageOffset = 0x62D;
    private const int RuleOffset = 0x62E;
    private const int IsLoadedOffset = 0x630;
    private const int SideOffset = 0x631;
    private const int SummonWaitOffset = 0x65C;
    private const int SummonWaitTotalOffset = 0x660;
    private const int QueueOffset = 0x664;
    private const int QueueEntrySize = 8;
    private const int QueueCountOffset = 0x6B4;
    private const int UsedCostOffset = 0x6B9;
    private const int GateOffset = 0x6BA;
    private const int TimeLeftOffset = 0x6BC;
    private const int StructuresOffset = 0x7F0;
    private const int StructureSize = 48;
    private const int StructuresPerSide = 8;
    private const int MinionsOffset = 0xAF0;
    private const int MinionSize = 20;
    private const int MinionsPerSide = 24;
    private const uint VerminionContentId = 7;

    private const int MoveCommand = 2000;
    private const int SpecialCommand = 2003;
    private const int TriggerTrapCommand = 2004;
    private const int WithdrawCommand = 2005;
    private const int RuleLargerStart = 8; // C120 Briefing
    private const int PaletteEventKind = 2;
    private const int PaletteFirstGateValue = 7;

    private const string SummonSignature = "48 89 5C 24 ?? 57 48 83 EC 30 8B FA 48 8B D9 E8 ?? ?? ?? ?? 85 C0";
    private const string FinishMoveSignature = "E8 ?? ?? ?? ?? 48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 4C 8B 74 24 ?? 48 8B 6C 24 ?? 48 85 C0 74 ?? 48 8B 10 48 8B C8 FF 92 ?? ?? ?? ?? 48 8B C8 BA CE 00 00 00";

    private static bool scanned;
    private static nint summon;
    private static nint finishMove;

    public static bool TryGet(out GoldSaucerDirector* director)
    {
        director = null;
        var framework = EventFramework.Instance();
        if (framework == null || GameMain.Instance()->CurrentTerritoryIntendedUseId != TerritoryIntendedUse.LordOfVerminion)
        {
            return false;
        }

        foreach (var entry in framework->DirectorModule.DirectorList)
        {
            var candidate = (GoldSaucerDirector*)entry.Value;
            if (candidate != null && candidate->EventHandlerInfo != null &&
                candidate->EventHandlerInfo->EventId.ContentId == EventHandlerContent.GoldSaucerDirector &&
                candidate->ContentId == VerminionContentId && *((byte*)candidate + IsLoadedOffset) != 0)
            {
                director = candidate;
                return true;
            }
        }

        return false;
    }

    public static VerminionPhase GetPhase(GoldSaucerDirector* director) => (VerminionPhase)(*(int*)((byte*)director + PhaseOffset));

    public static byte GetStage(GoldSaucerDirector* director) => *((byte*)director + StageOffset);

    public static byte GetRule(GoldSaucerDirector* director) => *((byte*)director + RuleOffset);

    public static int GetSide(GoldSaucerDirector* director) => *((byte*)director + SideOffset) == 0 ? 0 : 1;

    public static int GetGate(GoldSaucerDirector* director) => *((byte*)director + GateOffset);

    public static int GetUsedCost(GoldSaucerDirector* director) => *((byte*)director + UsedCostOffset);

    public static float GetTimeLeft(GoldSaucerDirector* director) => *(float*)((byte*)director + TimeLeftOffset);

    public static int GetCostLimit(GoldSaucerDirector* director) => GetPhase(director) switch
    {
        VerminionPhase.ChoosingStarters or VerminionPhase.SendingStarters => GetRule(director) == RuleLargerStart ? 120 : 60,
        VerminionPhase.Battle => 240,
        _ => 0
    };

    public static (float Left, float Total) GetSummonWait(GoldSaucerDirector* director) =>
        (*(float*)((byte*)director + SummonWaitOffset), *(float*)((byte*)director + SummonWaitTotalOffset));

    public static List<VerminionQueued> GetQueue(GoldSaucerDirector* director)
    {
        var queue = new List<VerminionQueued>();
        var count = *((byte*)director + QueueCountOffset);
        for (var i = 0; i < count && i < 10; i++)
        {
            var entry = (byte*)director + QueueOffset + (i * QueueEntrySize);
            queue.Add(new(*(uint*)(entry + 4), entry[1]));
        }

        return queue;
    }

    public static List<VerminionStructure> GetStructures(GoldSaucerDirector* director, int side)
    {
        var structures = new List<VerminionStructure>(StructuresPerSide);
        for (var i = 0; i < StructuresPerSide; i++)
        {
            var entry = (byte*)director + StructuresOffset + (((side * StructuresPerSide) + i) * StructureSize);
            structures.Add(new(i, *entry != 0, *(int*)(entry + 0xC), *(Vector3*)(entry + 0x10)));
        }

        return structures;
    }

    public static List<VerminionMinion> GetMinions(GoldSaucerDirector* director, int side)
    {
        var minions = new List<VerminionMinion>();
        for (var i = 0; i < MinionsPerSide; i++)
        {
            var entry = (byte*)director + MinionsOffset + (((side * MinionsPerSide) + i) * MinionSize);
            if (*entry != 0)
            {
                minions.Add(new(*(uint*)(entry + 4), *(uint*)(entry + 8), *(int*)(entry + 0x10), *(int*)(entry + 0xC), entry[3] != 0));
            }
        }

        return minions;
    }

    public static void Summon(GoldSaucerDirector* director, uint minionId)
    {
        if (EnsureFunctions())
        {
            ((delegate* unmanaged<GoldSaucerDirector*, uint, byte>)summon)(director, minionId);
        }
    }

    public static void Move(IReadOnlyCollection<uint> entityIds, Vector3 position)
    {
        if (!EnsureFunctions())
        {
            return;
        }

        foreach (var entityId in entityIds)
        {
            GameMain.ExecuteLocationCommand(MoveCommand, &position, (int)entityId, entityIds.Count, 0, 0);
        }

        ((delegate* unmanaged<void>)finishMove)(); // The game sends one closing message after the orders of a group
    }

    public static void UseSpecial(uint entityId) => GameMain.ExecuteCommand(SpecialCommand, (int)entityId, 0, 0, 0);

    public static void Withdraw(uint entityId) => GameMain.ExecuteCommand(WithdrawCommand, (int)entityId, 0, 0, 0);

    public static void TriggerTrap() => GameMain.ExecuteCommand(TriggerTrapCommand, 0, 0, 0, 0);

    public static void SelectGate(int gate)
    {
        var agent = AgentModule.Instance()->GetAgentByInternalId(AgentId.LovmParty);
        if (agent == null || !agent->IsAgentActive())
        {
            return;
        }

        var values = stackalloc AtkValue[2];
        values[0].SetInt(1);
        values[1].SetInt(PaletteFirstGateValue + gate);
        var result = new AtkValue();
        agent->ReceiveEvent(&result, values, 2, PaletteEventKind);
    }

    public static bool EnsureFunctions()
    {
        if (!scanned)
        {
            scanned = true;
            if (!Svc.SigScanner.TryScanText(SummonSignature, out summon) || !Svc.SigScanner.TryScanText(FinishMoveSignature, out finishMove))
            {
                Svc.Log.Warning("[Verminion] The summon or move function was not found.");
            }
        }

        return summon != 0 && finishMove != 0;
    }
}
