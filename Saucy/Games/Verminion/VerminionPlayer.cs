using Dalamud.Game.ClientState.Objects.Types;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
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
    private const float SamePointDistance = 1.5f;
    private const float DefendDistance = 8f;
    private const float LaneHalfWidth = 8f;
    private const int MiddleStone = 4;
    private const int MinDefenders = 4; // A special action needs four of the same minion together
    private const int MaxQueued = 2;
    private const int StuckMs = 3000;
    private const int StallMs = 10000;
    private const int StallMinions = 3;
    private const int WithdrawMs = 6000;
    private const string ThrottleKey = "Saucy.Verminion";
    private const uint TrapDeviceId = 2005108; // trap device, stage 9
    private const float TrapPlaceDistance = 2.5f;
    private const int StaleTrapMs = 30000;
    private const uint TrapperStatus = 987; // Trapper
    private const int BossMinHp = 5000; // bosses: stage 4 goobbue 8,000, 6 mindflayer 6,000, 9 slime 10,000, 12 boss 12,000
    private const int BossRetryMs = 20000;
    private const uint MinionBodyId = 472; // every Verminion minion is BattleNpc 472, also before the director lists it
    private const int TrapHitsNeeded = 2; // once on the big slime, once on the three parts it splits into; only then does it take damage
    private const int TrapperWaitMs = 25000;
    private const int TriggerDelayMs = 10500; // the game refuses to trigger a trap within 10 s of placing it
    private const float TrapRadius = 5f; // shortcut: guessed from screenshots, tune once the log shows hits and misses

    private static readonly Dictionary<uint, int> Targets = [];
    private static readonly HashSet<uint> Defenders = [];
    private static readonly Dictionary<uint, Order> Orders = [];
    private static readonly Dictionary<int, (int Hp, long Ms)> StoneProgress = [];
    private static readonly HashSet<int> Stalled = [];
    private static VerminionPhase lastPhase;
    private static uint? attacker;
    private static uint? fighter;
    private static uint? breaker;
    private static bool isDefending;
    private static bool hadEnemyStones;
    private static uint trapper;
    private static long trapperAtDeviceMs;
    private static long trapSetMs;
    private static Vector3 trapPosition;
    private static long nearBossMs;
    private static uint slimeId;
    private static uint immuneId;
    private static int trapHits;
    private static int bossHp = -1;
    private static long bossHpMs;
    private static long bossStalledUntilMs;
    private static uint fighterRace;
    private static uint preyRace;
    private static readonly HashSet<(nint, uint)> StartObjects = [];
    private static readonly Dictionary<nint, uint> Soakers = [];
    private static readonly Dictionary<uint, uint> Casts = [];
    private static byte[]? lastDirector;
    private static readonly HashSet<(nint, uint, int, int)> SeenObjects = [];

    public static string LastDecision { get; private set; } = string.Empty;

    public static bool AreEnemyStonesDown { get; private set; }

    public static void Reset()
    {
        Targets.Clear();
        Defenders.Clear();
        Orders.Clear();
        StoneProgress.Clear();
        Stalled.Clear();
        breaker = null;
        lastPhase = VerminionPhase.None;
        attacker = null;
        fighter = null;
        isDefending = false;
        hadEnemyStones = false;
        trapper = 0;
        trapperAtDeviceMs = 0;
        trapSetMs = 0;
        nearBossMs = 0;
        slimeId = 0;
        immuneId = 0;
        trapHits = 0;
        bossHp = -1;
        bossHpMs = 0;
        bossStalledUntilMs = 0;
        fighterRace = 0;
        preyRace = 0;
        StartObjects.Clear();
        Soakers.Clear();
        Casts.Clear();
        lastDirector = null;
        SeenObjects.Clear();
        AreEnemyStonesDown = false;
        LastDecision = string.Empty;
    }

    public static void Tick(GoldSaucerDirector* director)
    {
        var phase = VerminionGame.GetPhase(director);
        if (phase != lastPhase)
        {
            Svc.Log.Information($"[Verminion] Phase {lastPhase} -> {phase}, stage {VerminionGame.GetStage(director)}, rule {VerminionGame.GetRule(director)}, side {VerminionGame.GetSide(director)}, time left {VerminionGame.GetTimeLeft(director):F0}s");
            lastPhase = phase;
            if (phase == VerminionPhase.Battle)
            {
                foreach (var obj in Svc.Objects)
                {
                    StartObjects.Add((obj.Address, obj.BaseId));
                }

                LogField(director);
            }

            if (phase == VerminionPhase.Over)
            {
                AreEnemyStonesDown = hadEnemyStones && GetStones(director, 1 - VerminionGame.GetSide(director)).TrueForAll(stone => !stone.IsAlive);
                LogState(director);
            }
        }

        if (phase is not (VerminionPhase.ChoosingStarters or VerminionPhase.Battle))
        {
            return;
        }

        if (EzThrottler.Throttle($"{ThrottleKey}.State", 5000))
        {
            LogState(director);
        }

        if (phase == VerminionPhase.Battle)
        {
            LogCasts(director);
            if (EzThrottler.Throttle($"{ThrottleKey}.Diff", 500))
            {
                LogDirectorChanges(director);
            }
        }

        if (phase == VerminionPhase.Battle && EzThrottler.Throttle($"{ThrottleKey}.Orders", 1000))
        {
            TickOrders(director);
        }

        TickSummon(director);
    }

    internal static double GetStrength(int hp, int attack, int defense) => hp * (double)attack * (100 + defense) / 100;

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
        var rule = VerminionGame.GetRule(director);
        var isStarting = VerminionGame.GetPhase(director) == VerminionPhase.ChoosingStarters;
        var prey = GetPrey(director);
        if (preyRace != fighterRace)
        {
            fighterRace = preyRace;
            fighter = null;
        }

        var minion = isDefending || prey != null ? fighter ??= ChooseMinion(rule, MinionRole.Defender, fighterRace)
            : Stalled.Count > 0 ? breaker ??= ChooseMinion(rule, MinionRole.Breaker)
            : attacker ??= ChooseMinion(rule, MinionRole.Attacker);
        if (minion == 0)
        {
            return;
        }

        var sheet = Svc.Data.GetExcelSheet<Companion>();
        var queue = VerminionGame.GetQueue(director);
        var planned = VerminionGame.GetUsedCost(director) + queue.Sum(entry => sheet.GetRowOrDefault(entry.MinionId)?.Cost ?? 0);
        var fits = planned + sheet.GetRow(minion).Cost <= VerminionGame.GetCostLimit(director);
        if (!fits && !isStarting && !isDefending && Stalled.Count > 0 && queue.Count == 0)
        {
            MakeRoom(director, minion);
        }

        if ((!isStarting && queue.Count >= MaxQueued) || !fits || !EzThrottler.Throttle($"{ThrottleKey}.Summon", 500))
        {
            return;
        }

        var gate = ChooseGate(director, queue, isStarting, prey);
        if (gate >= 0 && gate != VerminionGame.GetGate(director))
        {
            VerminionGame.SelectGate(gate);
        }

        Svc.Log.Information($"[Verminion] Summon {minion} at gate {VerminionGame.GetGate(director)} (wanted {gate}), cost {planned} of {VerminionGame.GetCostLimit(director)}");
        VerminionGame.Summon(director, minion);
    }

    private static uint ChooseMinion(byte rule, MinionRole role, uint targetRace = 0)
    {
        var details = Svc.Data.GetExcelSheet<CompanionTransient>();
        var allowed = Svc.Data.GetExcelSheet<Companion>()
            .Where(minion => minion.Cost > 0 && minion.RowId is < 67 or > 74) // 67-74: Minion of Light and the wind-up leaders, whose rows stand for each other
            .Where(minion => UIState.Instance()->IsCompanionUnlocked(minion.RowId))
            .Select(minion => (Minion: minion, Details: details.GetRow(minion.RowId)))
            .Where(entry => IsAllowed(rule, entry.Minion.Cost, entry.Details.Defense, entry.Minion.MinionRace.RowId));
        var best = allowed
            .OrderByDescending(entry => role != MinionRole.Defender && entry.Details.StrengthArcana)
            .ThenBy(entry => role == MinionRole.Attacker ? entry.Minion.Cost : 0)
            .ThenByDescending(entry => role == MinionRole.Breaker ? entry.Details.Attack : 0)
            .ThenByDescending(entry => role == MinionRole.Defender ? GetDominance(entry.Minion.MinionRace.RowId, targetRace) : 0)
            .ThenByDescending(entry => GetStrength(entry.Minion.HP, entry.Details.Attack, entry.Details.Defense) / (role == MinionRole.Defender ? entry.Minion.Cost : 1))
            .FirstOrDefault();
        Svc.Log.Information($"[Verminion] {role} for rule {rule}, enemy type {targetRace}: {best.Minion.RowId} {(best.Minion.RowId == 0 ? "none" : best.Minion.Singular.ExtractText())}");
        return best.Minion.RowId;
    }

    private static void MakeRoom(GoldSaucerDirector* director, uint wanted)
    {
        var side = VerminionGame.GetSide(director);
        var stones = GetStones(director, 1 - side).FindAll(stone => Stalled.Contains(stone.Index));
        var spare = GetBodies(director, side)
            .Where(entry => entry.Minion.MinionId != wanted && !Defenders.Contains(entry.Minion.EntityId))
            .Where(entry => stones.Exists(stone => GetDistance(entry.Body.Position, stone.Position) <= ArrivedDistance))
            .OrderBy(entry => entry.Minion.Hp)
            .FirstOrDefault();
        if (spare.Body != null && EzThrottler.Throttle($"{ThrottleKey}.Withdraw", WithdrawMs))
        {
            VerminionGame.Withdraw(spare.Minion.EntityId);
            Svc.Log.Information($"[Verminion] Withdrew {spare.Minion.MinionId} ({spare.Minion.EntityId:X}, {spare.Minion.Hp} HP) to make room for {wanted}");
        }
    }

    private static int ChooseGate(GoldSaucerDirector* director, List<VerminionQueued> queue, bool isStarting, Vector3? prey)
    {
        var side = VerminionGame.GetSide(director);
        var gates = VerminionGame.GetStructures(director, side).FindAll(structure => structure is { Kind: VerminionStructureKind.Gate, IsAlive: true });
        if (gates.Count == 0)
        {
            return -1;
        }

        if (isDefending && GetStones(director, side).Find(stone => stone.IsAlive) is { } myStone)
        {
            return GetNearest(gates, myStone.Position).Index;
        }

        if (prey is { } preyPosition)
        {
            return GetNearest(gates, preyPosition).Index;
        }

        var stones = GetStones(director, 1 - side);
        if (stones.Find(stone => stone.IsAlive && Stalled.Contains(stone.Index)) is { } stalled)
        {
            return GetNearest(gates, stalled.Position).Index;
        }

        var perStone = GetMinionsPerStone();
        var allGates = VerminionGame.GetStructures(director, side);
        foreach (var gate in queue.Select(entry => entry.Gate).Where(gate => gate < stones.Count))
        {
            var index = GetNearest(stones, allGates[gate].Position).Index;
            perStone[index] = perStone.GetValueOrDefault(index) + 1;
        }

        var enemies = isStarting ? new() { [MiddleStone] = int.MaxValue } : GetEnemiesPerStone(stones, GetBodies(director, 1 - side));
        var target = VerminionPlan.ChooseStone(stones, perStone, enemies, stone => GetDistance(GetNearest(gates, stone.Position).Position, stone.Position));
        return target == null ? gates[0].Index : GetNearest(gates, target.Position).Index;
    }

    private static void TickOrders(GoldSaucerDirector* director)
    {
        var side = VerminionGame.GetSide(director);
        var myStones = GetStones(director, side);
        var enemyStones = GetStones(director, 1 - side);
        var gates = VerminionGame.GetStructures(director, side).FindAll(structure => structure.Kind == VerminionStructureKind.Gate);
        var mine = GetBodies(director, side);
        var enemies = GetBodies(director, 1 - side);
        Forget(mine);
        UpdateDefence(myStones, enemyStones, mine, enemies);
        UpdateStalls(enemyStones, mine, enemies);

        var defencePoint = GetDefencePoint(myStones.Find(stone => stone.IsAlive)?.Position ?? Vector3.Zero, enemies);
        var enemiesPerStone = GetEnemiesPerStone(enemyStones, enemies);
        if (slimeId == 0 && enemies.Find(enemy => enemy.Minion.MaxHp >= BossMinHp) is { Body: not null } big)
        {
            slimeId = big.Minion.MinionId;
        }

        var device = Svc.Objects.FirstOrDefault(obj => obj.BaseId == TrapDeviceId);
        var slimes = enemies.FindAll(enemy => enemy.Minion.MinionId == slimeId);
        var isTrapping = device != null && slimeId != 0 && trapHits < TrapHitsNeeded && slimes.Count > 0;
        immuneId = isTrapping ? slimeId : 0;
        UpdateBossStall(mine, enemies);
        var prey = GetPrey(director);
        hadEnemyStones |= enemyStones.Exists(stone => stone.IsAlive);
        var moves = new Dictionary<Vector3, List<uint>>();
        if (isTrapping)
        {
            TickTrap(mine, slimes, moves, device!.Position);
        }

        UpdateSoakers(director, mine, moves);
        uint special = 0;
        foreach (var (minion, body) in mine)
        {
            if (isTrapping && minion.EntityId == trapper || Soakers.ContainsValue(minion.EntityId))
            {
                continue;
            }

            Vector3 point;
            Vector3 goal;
            if (Defenders.Contains(minion.EntityId))
            {
                point = goal = defencePoint;
            }
            else if (GetTarget(minion.EntityId, body, enemyStones, enemiesPerStone) is { } target)
            {
                var home = GetNearest(gates, target.Position).Position;
                goal = target.Position;
                point = goal + (Vector3.Normalize(home - goal) * StandDistance);
            }
            else if (prey is { } preyPosition)
            {
                point = goal = preyPosition;
            }
            else
            {
                continue;
            }

            var distance = GetDistance(body.Position, goal);
            if (minion.IsSpecialReady && distance <= SpecialDistance)
            {
                special = minion.EntityId;
            }

            AddMove(moves, minion.EntityId, body, point, distance);
        }

        foreach (var (point, group) in moves)
        {
            VerminionGame.Move(group, point);
            Svc.Log.Information($"[Verminion] Sent {group.Count} minions to {point}");
        }

        if (special != 0 && EzThrottler.Throttle($"{ThrottleKey}.Special", 2000))
        {
            VerminionGame.UseSpecial(special);
            Svc.Log.Information($"[Verminion] Special action with {special:X}");
        }

        LogField(director, "New field objects");
        LastDecision = DescribePlan(enemyStones, mine);
    }

    // Debug: find where stage 24 towers live; skips the queue, timers, structures and minions Saucy already reads.
    private static void LogDirectorChanges(GoldSaucerDirector* director)
    {
        const int start = 0x620, end = 0x1368;
        var now = new ReadOnlySpan<byte>((byte*)director + start, end - start).ToArray();
        if (lastDirector != null)
        {
            var changes = new List<string>();
            for (var i = 0; i < now.Length; i += 4)
            {
                var offset = start + i;
                if (offset is >= 0x658 and < 0x6C0 or >= 0x7F0 and < 0xEB0 || BitConverter.ToInt32(now, i) == BitConverter.ToInt32(lastDirector, i))
                {
                    continue;
                }

                changes.Add($"{offset:X}: {BitConverter.ToUInt32(lastDirector, i):X} -> {BitConverter.ToUInt32(now, i):X} ({BitConverter.ToSingle(now, i):G4})");
            }

            if (changes.Count > 0)
            {
                Svc.Log.Information($"[Verminion] Director changed: {string.Join(" | ", changes.Take(40))}");
            }
        }

        lastDirector = now;
    }

    private static void LogCasts(GoldSaucerDirector* director)
    {
        foreach (var minion in VerminionGame.GetMinions(director, 1 - VerminionGame.GetSide(director)))
        {
            var obj = GameObjectManager.Instance()->Objects.GetObjectByEntityId(minion.EntityId);
            var character = obj == null ? null : obj->GetAsCharacter();
            var cast = character == null ? null : character->GetCastInfo();
            if (cast == null || !cast->IsCasting)
            {
                Casts.Remove(minion.EntityId);
                continue;
            }

            if (Casts.TryGetValue(minion.EntityId, out var logged) && logged == cast->ActionId)
            {
                continue;
            }

            Casts[minion.EntityId] = cast->ActionId;
            var name = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(cast->ActionId)?.Name.ExtractText();
            Svc.Log.Information($"[Verminion] Enemy {minion.MinionId} ({minion.EntityId:X}) casts {cast->ActionType} {cast->ActionId} \"{name}\" at {cast->TargetLocation.X:F1},{cast->TargetLocation.Z:F1}, " +
                                $"target {cast->TargetId:X}, {cast->TotalCastTime:F1} s, enemy at {obj->Position.X:F1},{obj->Position.Z:F1}");
        }
    }

    private static void LogField(GoldSaucerDirector* director, string title = "Field objects")
    {
        var minions = VerminionGame.GetMinions(director, 0).Concat(VerminionGame.GetMinions(director, 1)).Select(minion => minion.EntityId).ToHashSet();
        var fresh = Svc.Objects
            .Where(obj => !minions.Contains(obj.EntityId) && obj.Address != Svc.Objects.LocalPlayer?.Address && SeenObjects.Add((obj.Address, obj.BaseId, (int)obj.Position.X, (int)obj.Position.Z)))
            .Take(60)
            .Select(obj => $"{obj.ObjectKind} {obj.BaseId} \"{obj.Name}\" at {obj.Position.X:F1},{obj.Position.Z:F1}")
            .ToList();
        if (fresh.Count > 0)
        {
            Svc.Log.Information($"[Verminion] {title}: {string.Join(" | ", fresh)}");
        }
    }

    private static void AddMove(Dictionary<Vector3, List<uint>> moves, uint entityId, IGameObject body, Vector3 point, float distance)
    {
        if (!NeedsOrder(entityId, body, point, distance))
        {
            return;
        }

        if (!moves.TryGetValue(point, out var group))
        {
            moves[point] = group = [];
        }

        group.Add(entityId);
    }

    // Stage 24: every tower needs one of ours in it, or all three stones take damage.
    private static void UpdateSoakers(GoldSaucerDirector* director, List<(VerminionMinion Minion, IGameObject Body)> mine, Dictionary<Vector3, List<uint>> moves)
    {
        if (StartObjects.Count == 0)
        {
            return;
        }

        var minions = VerminionGame.GetMinions(director, 0).Concat(VerminionGame.GetMinions(director, 1)).Select(minion => minion.EntityId).ToHashSet();
        var towers = Svc.Objects
            .Where(obj => obj.BaseId != MinionBodyId && !minions.Contains(obj.EntityId) && obj.Address != Svc.Objects.LocalPlayer?.Address && !StartObjects.Contains((obj.Address, obj.BaseId)))
            .ToList();
        foreach (var gone in Soakers.Keys.Where(address => !towers.Exists(tower => tower.Address == address)).ToList())
        {
            Soakers.Remove(gone);
        }

        foreach (var tower in towers)
        {
            if (!Soakers.TryGetValue(tower.Address, out var soaker) || !mine.Exists(entry => entry.Minion.EntityId == soaker))
            {
                var free = mine
                    .Where(entry => entry.Minion.EntityId != trapper && !Defenders.Contains(entry.Minion.EntityId) && !Soakers.ContainsValue(entry.Minion.EntityId))
                    .OrderBy(entry => GetDistance(entry.Body.Position, tower.Position))
                    .FirstOrDefault();
                if (free.Body == null)
                {
                    continue;
                }

                Soakers[tower.Address] = soaker = free.Minion.EntityId;
                Svc.Log.Information($"[Verminion] {free.Minion.MinionId} ({soaker:X}) stands in {tower.ObjectKind} {tower.BaseId} \"{tower.Name}\" at {tower.Position.X:F1},{tower.Position.Z:F1}");
            }

            var body = mine.Find(entry => entry.Minion.EntityId == soaker).Body;
            AddMove(moves, soaker, body, tower.Position, GetDistance(body.Position, tower.Position));
        }
    }

    private static (VerminionMinion Minion, IGameObject Body) GetBoss(List<(VerminionMinion Minion, IGameObject Body)> enemies) =>
        enemies.Where(enemy => enemy.Minion.MaxHp >= BossMinHp && enemy.Minion.MinionId != immuneId).OrderByDescending(enemy => enemy.Minion.MaxHp).FirstOrDefault();

    private static void UpdateBossStall(List<(VerminionMinion Minion, IGameObject Body)> mine, List<(VerminionMinion Minion, IGameObject Body)> enemies)
    {
        var now = Environment.TickCount64;
        var boss = GetBoss(enemies);
        if (boss.Body == null)
        {
            bossHp = -1;
            return;
        }

        var near = mine.Count(entry => GetDistance(entry.Body.Position, boss.Body.Position) <= SpecialDistance);
        if (boss.Minion.Hp != bossHp || near < StallMinions)
        {
            bossHp = boss.Minion.Hp;
            bossHpMs = now;
            return;
        }

        if (now - bossHpMs >= StallMs && now >= bossStalledUntilMs)
        {
            bossStalledUntilMs = now + BossRetryMs;
            bossHpMs = now;
            Svc.Log.Information($"[Verminion] Boss {boss.Minion.MinionId} took no damage for {StallMs / 1000} s with {near} of ours on it, fighting the others for {BossRetryMs / 1000} s");
        }
    }

    private static void TickTrap(List<(VerminionMinion Minion, IGameObject Body)> mine, List<(VerminionMinion Minion, IGameObject Body)> slimes, Dictionary<Vector3, List<uint>> moves, Vector3 trapDevice)
    {
        var now = Environment.TickCount64;
        var inTrap = slimes.Count(slime => GetDistance(slime.Body.Position, trapPosition) <= TrapRadius);
        if (trapSetMs != 0 && now - trapSetMs >= TriggerDelayMs && (inTrap > 0 || now - trapSetMs >= StaleTrapMs))
        {
            trapSetMs = 0;
            trapHits += inTrap > 0 ? 1 : 0;
            VerminionGame.TriggerTrap();
            Svc.Log.Information($"[Verminion] Trap triggered with {inTrap} of {slimes.Count} slimes in it, hits {trapHits} of {TrapHitsNeeded}");
        }

        var carrier = mine.Find(entry => entry.Minion.EntityId == trapper);
        if (carrier.Body == null)
        {
            carrier = mine.Where(entry => !Defenders.Contains(entry.Minion.EntityId)).OrderBy(entry => GetDistance(entry.Body.Position, trapDevice)).FirstOrDefault();
            if (carrier.Body == null)
            {
                return;
            }

            trapper = carrier.Minion.EntityId;
            trapperAtDeviceMs = 0;
            Svc.Log.Information($"[Verminion] Trap carrier {carrier.Minion.MinionId} ({trapper:X})");
        }

        var hasStatus = carrier.Body is IBattleChara chara && chara.StatusList.Any(status => status.StatusId == TrapperStatus);
        var deviceDistance = GetDistance(carrier.Body.Position, trapDevice);
        if (deviceDistance <= ArrivedDistance && trapperAtDeviceMs == 0)
        {
            trapperAtDeviceMs = now;
        }

        if (!hasStatus && (trapperAtDeviceMs == 0 || now - trapperAtDeviceMs < TrapperWaitMs))
        {
            AddMove(moves, trapper, carrier.Body, trapDevice, deviceDistance);
            return;
        }

        var boss = slimes.OrderByDescending(slime => slime.Minion.MaxHp).ThenBy(slime => GetDistance(slime.Body.Position, carrier.Body.Position)).First();
        var bossDistance = GetDistance(carrier.Body.Position, boss.Body.Position);
        nearBossMs = bossDistance > TrapRadius ? 0 : nearBossMs == 0 ? now : nearBossMs;
        var isOnBoss = bossDistance <= TrapPlaceDistance || nearBossMs != 0 && now - nearBossMs >= StuckMs;
        if (isOnBoss && trapSetMs == 0 && EzThrottler.Throttle($"{ThrottleKey}.Trap", 3000))
        {
            VerminionGame.UseSpecial(trapper);
            trapSetMs = now;
            trapPosition = carrier.Body.Position;
            trapperAtDeviceMs = 0;
            Svc.Log.Information($"[Verminion] Trap set by {trapper:X} (Trapper status seen {hasStatus}) {bossDistance:F1} from the boss at {boss.Minion.Hp} HP");
            return;
        }

        AddMove(moves, trapper, carrier.Body, boss.Body.Position, bossDistance);
    }

    private static VerminionStructure? GetTarget(uint entityId, IGameObject body, List<VerminionStructure> enemyStones, Dictionary<int, int> enemiesPerStone)
    {
        if (Targets.TryGetValue(entityId, out var index) && enemyStones.Find(stone => stone.Index == index) is { IsAlive: true } current)
        {
            return current;
        }

        var target = Targets.Remove(entityId) || GetNearest(enemyStones, body.Position) is not { IsAlive: true } ahead
            ? VerminionPlan.ChooseStone(enemyStones, GetMinionsPerStone(), enemiesPerStone, stone => GetDistance(body.Position, stone.Position))
            : ahead;
        if (target != null)
        {
            Targets[entityId] = target.Index;
        }

        return target;
    }

    private static void UpdateDefence(List<VerminionStructure> myStones, List<VerminionStructure> enemyStones, List<(VerminionMinion Minion, IGameObject Body)> mine, List<(VerminionMinion Minion, IGameObject Body)> enemies)
    {
        if (myStones.Find(stone => stone.IsAlive) is not { } myStone)
        {
            return;
        }

        var near = enemies.Count(enemy => GetDistance(enemy.Body.Position, myStone.Position) <= DefendDistance);
        var mustDefend = VerminionPlan.IsLosingTheRace(myStones, enemyStones, GetStoneRate(mine), GetStoneRate(enemies)) || (isDefending && near > 0);
        if (mustDefend != isDefending)
        {
            isDefending = mustDefend;
            Svc.Log.Information($"[Verminion] {(isDefending ? "Defending the last stone" : "Attacking again")}: stone {myStone.Index - 3} at {myStone.Hp} HP, {near} enemies there");
        }

        if (!isDefending)
        {
            Defenders.Clear();
            return;
        }

        var missing = Math.Max(MinDefenders, near) - Defenders.Count;
        foreach (var (minion, _) in mine.Where(entry => !Defenders.Contains(entry.Minion.EntityId)).OrderBy(entry => GetDistance(entry.Body.Position, myStone.Position)).Take(Math.Max(0, missing)).ToList())
        {
            Defenders.Add(minion.EntityId);
            Targets.Remove(minion.EntityId);
        }
    }

    private static void UpdateStalls(List<VerminionStructure> enemyStones, List<(VerminionMinion Minion, IGameObject Body)> mine, List<(VerminionMinion Minion, IGameObject Body)> enemies)
    {
        var now = Environment.TickCount64;
        foreach (var stone in enemyStones)
        {
            var there = mine.FindAll(entry => GetDistance(entry.Body.Position, stone.Position) <= ArrivedDistance);
            if (!StoneProgress.TryGetValue(stone.Index, out var seen) || seen.Hp != stone.Hp || !stone.IsAlive || there.Count < StallMinions)
            {
                StoneProgress[stone.Index] = (stone.Hp, now);
                if (Stalled.Remove(stone.Index))
                {
                    Svc.Log.Information($"[Verminion] Stone {stone.Index - 3} no longer stalled: {stone.Hp} HP, {there.Count} minions there");
                }

                continue;
            }

            if (now - seen.Ms < StallMs || !Stalled.Add(stone.Index))
            {
                continue;
            }

            var targets = string.Join(", ", there.GroupBy(entry => entry.Body.TargetObjectId).Select(group => $"{group.Count()}x{group.Key:X}"));
            var near = string.Join(", ", enemies.Where(entry => GetDistance(entry.Body.Position, stone.Position) <= DefendDistance)
                .Select(entry => $"{entry.Minion.MinionId} {entry.Minion.EntityId:X} {entry.Minion.Hp}/{entry.Minion.MaxHp} HP at {GetDistance(entry.Body.Position, stone.Position):F1}"));
            Svc.Log.Information($"[Verminion] Stone {stone.Index - 3} stalled at {stone.Hp} HP: {there.Count} minions there, their targets [{targets}], enemies near [{near}]");
        }
    }

    private static Vector3 GetDefencePoint(Vector3 stone, List<(VerminionMinion Minion, IGameObject Body)> enemies) =>
        enemies.Select(enemy => enemy.Body.Position).Where(position => GetDistance(position, stone) <= DefendDistance).OrderBy(position => GetDistance(position, stone)).FirstOrDefault(stone);

    private static void Forget(List<(VerminionMinion Minion, IGameObject Body)> mine)
    {
        var alive = mine.Select(entry => entry.Minion.EntityId).ToHashSet();
        Defenders.RemoveWhere(id => !alive.Contains(id));
        foreach (var id in Targets.Keys.Where(id => !alive.Contains(id)).ToList())
        {
            Targets.Remove(id);
        }

        foreach (var id in Orders.Keys.Where(id => !alive.Contains(id)).ToList())
        {
            Orders.Remove(id);
        }
    }

    private static bool NeedsOrder(uint entityId, IGameObject body, Vector3 point, float distance)
    {
        var now = Environment.TickCount64;
        if (!Orders.TryGetValue(entityId, out var order) || GetDistance(order.Point, point) > SamePointDistance)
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

    // Stages like 4 have no enemy stones, only enemy minions; without this nobody gets an order.
    private static Vector3? GetPrey(GoldSaucerDirector* director)
    {
        var side = VerminionGame.GetSide(director);
        if (GetStones(director, 1 - side).Exists(stone => stone.IsAlive))
        {
            return null;
        }

        preyRace = 0;
        var guarded = GetStones(director, side).FindAll(stone => stone.IsAlive);
        var all = GetBodies(director, 1 - side);
        var hurtable = all.FindAll(enemy => enemy.Minion.MinionId != immuneId);
        var enemies = hurtable.Count > 0 ? hurtable : all;
        if (enemies.Count == 0)
        {
            return null;
        }

        // Boss first (stage 12 gates) unless UpdateBossStall benched it (stage 6 imp);
        // then stone attackers (stage 9 split slimes), then lowest HP.
        var attackers = enemies.FindAll(enemy => guarded.Exists(stone => GetDistance(enemy.Body.Position, stone.Position) <= DefendDistance));
        var target = Environment.TickCount64 >= bossStalledUntilMs && GetBoss(enemies) is { Body: not null } boss ? boss
            : (attackers.Count > 0 ? attackers : enemies)
                .OrderBy(enemy => enemy.Minion.Hp)
                .ThenBy(enemy => guarded.Select(stone => GetDistance(enemy.Body.Position, stone.Position)).DefaultIfEmpty().Min())
                .First();
        preyRace = Svc.Data.GetExcelSheet<Companion>().GetRowOrDefault(target.Minion.MinionId)?.MinionRace.RowId ?? 0;
        return target.Body.Position;
    }

    // Play Guide (HowToPage 2181-2182): monster > critter > poppet > monster; gadgets neither.
    private static int GetDominance(uint race, uint enemyRace) => (race, enemyRace) switch
    {
        (2, 1) or (1, 3) or (3, 2) => 1, // monster, critter, poppet
        (1, 2) or (3, 1) or (2, 3) => -1,
        _ => 0,
    };

    private static List<VerminionStructure> GetStones(GoldSaucerDirector* director, int side) =>
        VerminionGame.GetStructures(director, side).FindAll(structure => structure.Kind == VerminionStructureKind.ArcanaStone);

    private static List<(VerminionMinion Minion, IGameObject Body)> GetBodies(GoldSaucerDirector* director, int side)
    {
        var bodies = new List<(VerminionMinion, IGameObject)>();
        foreach (var minion in VerminionGame.GetMinions(director, side))
        {
            if (Svc.Objects.SearchByEntityId(minion.EntityId) is { } body)
            {
                bodies.Add((minion, body));
            }
        }

        return bodies;
    }

    private static int GetStoneRate(List<(VerminionMinion Minion, IGameObject Body)> minions)
    {
        var details = Svc.Data.GetExcelSheet<CompanionTransient>();
        return minions.Sum(entry => details.GetRowOrDefault(entry.Minion.MinionId)?.StrengthArcana == true ? VerminionPlan.StrongStoneRate : VerminionPlan.StoneRate);
    }

    private static Dictionary<int, int> GetMinionsPerStone() => Targets.Values.GroupBy(index => index).ToDictionary(group => group.Key, group => group.Count());

    private static Dictionary<int, int> GetEnemiesPerStone(List<VerminionStructure> stones, List<(VerminionMinion Minion, IGameObject Body)> enemies) =>
        stones.ToDictionary(stone => stone.Index, stone => enemies.Count(enemy => MathF.Abs(enemy.Body.Position.X - stone.Position.X) <= LaneHalfWidth));

    private static VerminionStructure GetNearest(List<VerminionStructure> structures, Vector3 position) =>
        structures.MinBy(structure => GetDistance(structure.Position, position))!;

    private static float GetDistance(Vector3 from, Vector3 to) => Vector2.Distance(new(from.X, from.Z), new(to.X, to.Z));

    private static string DescribePlan(List<VerminionStructure> enemyStones, List<(VerminionMinion Minion, IGameObject Body)> mine)
    {
        var perStone = enemyStones.Select(stone =>
        {
            var sent = mine.Where(entry => Targets.TryGetValue(entry.Minion.EntityId, out var index) && index == stone.Index).ToList();
            return $"stone {stone.Index - 3}: {sent.Count} sent, {sent.Count(entry => GetDistance(entry.Body.Position, stone.Position) <= ArrivedDistance)} there";
        });
        return string.Join("; ", perStone) + (Stalled.Count > 0 ? $"; stalled {string.Join(", ", Stalled.Select(index => index - 3))}" : string.Empty) + (isDefending ? $"; {Defenders.Count} defending" : string.Empty);
    }

    private static void LogState(GoldSaucerDirector* director)
    {
        var side = VerminionGame.GetSide(director);
        var wait = VerminionGame.GetSummonWait(director);
        Svc.Log.Information($"[Verminion] {VerminionGame.GetTimeLeft(director):F0}s left, cost {VerminionGame.GetUsedCost(director)}, summon wait {wait.Left:F1}/{wait.Total:F1}, " +
                            $"queue [{string.Join(", ", VerminionGame.GetQueue(director).Select(entry => $"{entry.MinionId}@{entry.Gate}"))}] | " +
                            $"mine {Describe(director, side)} | enemy {Describe(director, 1 - side)} | {LastDecision}");
    }

    private static string Describe(GoldSaucerDirector* director, int side)
    {
        var structures = string.Join(" ", VerminionGame.GetStructures(director, side).Select(structure => $"{structure.Kind}{structure.Index}:{(structure.IsAlive ? structure.Hp : 0)}"));
        var minions = string.Join(" ", VerminionGame.GetMinions(director, side)
            .GroupBy(minion => minion.MinionId)
            .Select(group => $"{group.Count()}x{group.Key}({group.Sum(minion => minion.Hp)}/{group.Sum(minion => minion.MaxHp)} HP, {group.Count(minion => minion.IsSpecialReady)} ready)"));
        return $"{structures} minions {minions}";
    }

    private enum MinionRole
    {
        Attacker,
        Breaker,
        Defender
    }

    private sealed record Order(Vector3 Point, Vector3 SeenAt, long SeenMs);
}
