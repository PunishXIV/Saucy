using Dalamud.Game.ClientState.Objects.Types;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Saucy.Verminion;

internal static unsafe class VerminionPlayer
{
    private const float StandDistance = 2f;
    private const float ArrivedDistance = 4f;
    private const float SpecialDistance = 6f;
    private const float StuckDistance = 0.5f;
    private const int StuckMs = 3000;
    private const string ThrottleKey = "Saucy.Verminion";

    private static readonly Dictionary<uint, Order> Orders = [];
    private static VerminionPhase lastPhase;
    private static int targetIndex = -1;
    private static uint? chosenMinion;

    public static string LastDecision { get; private set; } = string.Empty;

    public static void Reset()
    {
        Orders.Clear();
        lastPhase = VerminionPhase.None;
        targetIndex = -1;
        chosenMinion = null;
        LastDecision = string.Empty;
    }

    public static void Tick(GoldSaucerDirector* director)
    {
        var phase = VerminionGame.GetPhase(director);
        if (phase != lastPhase)
        {
            Svc.Log.Information($"[Verminion] Phase {lastPhase} -> {phase}, rule {VerminionGame.GetRule(director)}, side {VerminionGame.GetSide(director)}, time left {VerminionGame.GetTimeLeft(director):F0}s");
            lastPhase = phase;
        }

        if (phase is not (VerminionPhase.ChoosingStarters or VerminionPhase.Battle))
        {
            return;
        }

        if (EzThrottler.Throttle($"{ThrottleKey}.State", 5000))
        {
            LogState(director);
        }

        TickSummon(director);
        if (phase == VerminionPhase.Battle)
        {
            TickOrders(director);
        }
    }

    internal static double GetValue(int hp, int attack, int defense, int cost) => hp * (double)attack * (100 + defense) / 100 / cost;

    internal static bool IsAllowed(byte rule, int cost, int defense, uint race) => rule switch
    {
        1 => cost == 10,
        2 => cost <= 20,
        3 => cost > 10,
        4 => defense <= 60,
        5 => race == 1,
        6 => race == 2,
        7 => race == 3,
        _ => true
    };

    private static void TickSummon(GoldSaucerDirector* director)
    {
        var minion = chosenMinion ??= ChooseMinion(VerminionGame.GetRule(director));
        if (minion == 0)
        {
            return;
        }

        var sheet = Svc.Data.GetExcelSheet<Companion>();
        var planned = VerminionGame.GetUsedCost(director) + VerminionGame.GetQueue(director).Sum(id => sheet.GetRowOrDefault(id)?.Cost ?? 0);
        if (planned + sheet.GetRow(minion).Cost > VerminionGame.GetCostLimit(director) || !EzThrottler.Throttle($"{ThrottleKey}.Summon", 500))
        {
            return;
        }

        var gate = ChooseGate(director);
        if (gate >= 0 && gate != VerminionGame.GetGate(director))
        {
            var before = VerminionGame.GetGate(director);
            VerminionGame.SelectGate(gate);
            Svc.Log.Information($"[Verminion] Gate {before} -> {VerminionGame.GetGate(director)}, wanted {gate}");
        }

        Svc.Log.Information($"[Verminion] Summon {minion} at gate {VerminionGame.GetGate(director)}, cost {planned} of {VerminionGame.GetCostLimit(director)}");
        VerminionGame.Summon(director, minion);
    }

    private static uint ChooseMinion(byte rule)
    {
        var details = Svc.Data.GetExcelSheet<CompanionTransient>();
        var best = Svc.Data.GetExcelSheet<Companion>()
            .Where(minion => minion.Cost > 0 && minion.RowId is < 67 or > 74) // 67-74: Minion of Light and the wind-up leaders, whose rows stand for each other
            .Where(minion => UIState.Instance()->IsCompanionUnlocked(minion.RowId))
            .Select(minion => (Minion: minion, Details: details.GetRow(minion.RowId)))
            .Where(entry => IsAllowed(rule, entry.Minion.Cost, entry.Details.Defense, entry.Minion.MinionRace.RowId))
            .OrderByDescending(entry => entry.Details.StrengthArcana)
            .ThenByDescending(entry => GetValue(entry.Minion.HP, entry.Details.Attack, entry.Details.Defense, entry.Minion.Cost))
            .FirstOrDefault();
        Svc.Log.Information($"[Verminion] Minion for rule {rule}: {best.Minion.RowId} {(best.Minion.RowId == 0 ? "none" : best.Minion.Singular.ExtractText())}");
        return best.Minion.RowId;
    }

    private static int ChooseGate(GoldSaucerDirector* director)
    {
        var side = VerminionGame.GetSide(director);
        var gates = VerminionGame.GetStructures(director, side).Where(structure => structure is { Kind: VerminionStructureKind.Gate, IsAlive: true }).ToList();
        if (gates.Count == 0)
        {
            return -1;
        }

        var target = ChooseTarget(director);
        return target == null ? gates[0].Index : gates.MinBy(gate => Vector3.DistanceSquared(gate.Position, target.Position))!.Index;
    }

    private static VerminionStructure? ChooseTarget(GoldSaucerDirector* director)
    {
        var stones = VerminionGame.GetStructures(director, 1 - VerminionGame.GetSide(director))
            .Where(structure => structure is { Kind: VerminionStructureKind.ArcanaStone, IsAlive: true })
            .ToList();
        var target = stones.Find(stone => stone.Index == targetIndex) ?? stones.OrderBy(stone => stone.Hp).ThenBy(stone => MathF.Abs(stone.Position.X)).FirstOrDefault();
        if (target != null && target.Index != targetIndex)
        {
            targetIndex = target.Index;
            Svc.Log.Information($"[Verminion] Target stone {target.Index - 3} at {target.Position}, HP {target.Hp}");
        }

        return target;
    }

    private static void TickOrders(GoldSaucerDirector* director)
    {
        if (!EzThrottler.Throttle($"{ThrottleKey}.Orders", 1000) || ChooseTarget(director) is not { } target)
        {
            return;
        }

        var side = VerminionGame.GetSide(director);
        var home = VerminionGame.GetStructures(director, side)[1].Position;
        var point = target.Position + (Vector3.Normalize(home - target.Position) * StandDistance);
        var toMove = new List<uint>();
        uint special = 0;
        var arrived = 0;
        foreach (var minion in VerminionGame.GetMinions(director, side))
        {
            if (Svc.Objects.SearchByEntityId(minion.EntityId) is not { } body)
            {
                continue;
            }

            var distance = GetDistance(body, target.Position);
            arrived += distance <= ArrivedDistance ? 1 : 0;
            if (minion.IsSpecialReady && distance <= SpecialDistance)
            {
                special = minion.EntityId;
            }

            if (NeedsOrder(minion.EntityId, body, point, distance))
            {
                toMove.Add(minion.EntityId);
            }
        }

        if (toMove.Count > 0)
        {
            VerminionGame.Move(toMove, point);
            Svc.Log.Information($"[Verminion] Sent {toMove.Count} minions to {point}");
        }

        if (special != 0 && EzThrottler.Throttle($"{ThrottleKey}.Special", 2000))
        {
            VerminionGame.UseSpecial(special);
            Svc.Log.Information($"[Verminion] Special action with {special:X}");
        }

        LastDecision = $"Stone {target.Index - 3}: {target.Hp} HP, {arrived} minions there";
    }

    private static bool NeedsOrder(uint entityId, IGameObject body, Vector3 point, float distance)
    {
        var now = Environment.TickCount64;
        if (!Orders.TryGetValue(entityId, out var order) || order.Point != point)
        {
            Orders[entityId] = new(point, body.Position, now);
            return true;
        }

        if (distance <= ArrivedDistance || Vector3.Distance(order.SeenAt, body.Position) > StuckDistance)
        {
            Orders[entityId] = order with { SeenAt = body.Position, SeenMs = now };
            return false;
        }

        if (now - order.SeenMs < StuckMs)
        {
            return false;
        }

        Orders[entityId] = order with { SeenMs = now };
        return true;
    }

    private static float GetDistance(IGameObject body, Vector3 position) =>
        Vector2.Distance(new(body.Position.X, body.Position.Z), new(position.X, position.Z));

    private static void LogState(GoldSaucerDirector* director)
    {
        var side = VerminionGame.GetSide(director);
        Svc.Log.Information($"[Verminion] {VerminionGame.GetTimeLeft(director):F0}s left, cost {VerminionGame.GetUsedCost(director)}, queue [{string.Join(", ", VerminionGame.GetQueue(director))}] | " +
                            $"mine {Describe(director, side)} | enemy {Describe(director, 1 - side)}");
    }

    private static string Describe(GoldSaucerDirector* director, int side)
    {
        var structures = string.Join(" ", VerminionGame.GetStructures(director, side).Select(structure => $"{structure.Kind}{structure.Index}:{(structure.IsAlive ? structure.Hp : 0)}"));
        var minions = string.Join(" ", VerminionGame.GetMinions(director, side)
            .GroupBy(minion => minion.MinionId)
            .Select(group => $"{group.Count()}x{group.Key}({group.Sum(minion => minion.Hp)}/{group.Sum(minion => minion.MaxHp)} HP, {group.Count(minion => minion.IsSpecialReady)} ready)"));
        return $"{structures} minions {minions}";
    }

    private sealed record Order(Vector3 Point, Vector3 SeenAt, long SeenMs);
}
