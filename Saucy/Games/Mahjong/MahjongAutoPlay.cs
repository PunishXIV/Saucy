using Dalamud.Game.DutyState;
using ECommons;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Emj;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Saucy.Framework;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Saucy.Mahjong;

internal static unsafe class MahjongAutoPlay
{
    private const uint RiichiSelectState = 28;
    private const uint CallPromptState = 21;
    private const uint CallChoiceState = 23;
    private const uint RoundResultState = 38;
    private const uint RonResultState = 39;
    private const uint DrawResultState = 40;
    private const uint MatchResultState = 43;
    private const uint PassOrDrawnTile = 8;
    private const int DiscardSlot = 7;
    private const int PickOption = 11;
    private const int PickTile = 12;
    private const uint NextButtonNodeId = 97;
    private const uint RiichiOption = 3;
    private const int NoRiichi = -1;
    private const int DrawnTileSlot = -2;
    private const uint PonOption = 5;
    private const uint ChiOption = 6;
    private const uint TsumoOption = 1;
    private const uint RonOption = 2;
    private const long ThinkMs = 700;
    private const long TableThinkMs = 300;
    private const int MinPlayerThinkMs = 1500;
    private const int MaxPlayerThinkMs = 3000;
    private const long EndMatchRetryMs = 3000;
    private const long LeaveDelayMs = 3000;
    private const ushort FullMatchWithoutKuitan = 650;
    private const ushort QuickMatchWithoutKuitan = 769;
    private const long ResultPageTimeoutMs = 15000;
    private const uint RedFlag = 0x100;

    private static uint lastState;
    private static long actAt;
    private static long resultPageLateAt;
    private static long leaveAllowedAt;
    private static bool saidWaiting;
    private static int riichiSlot = NoRiichi;
    private static int chiChoice;

    public static string LastDecision { get; private set; } = string.Empty;

    public static bool Enabled
    {
        get;
        set
        {
            if (value == field)
            {
                return;
            }

            field = value;
            Svc.Log.Information($"[Mahjong] Auto-play {(value ? "on" : "off")}");
            if (value)
            {
                lastState = 0;
                actAt = 0;
                riichiSlot = NoRiichi;
                chiChoice = 0;
                matchReported = false;
                Array.Clear(riichiMarks);
                ForgetDuty(0);
                Svc.DutyState.DutyCompleted += OnDutyCompleted;
                Svc.ClientState.TerritoryChanged += ForgetDuty;
                Svc.Framework.Update += OnUpdate;
            }
            else
            {
                Svc.DutyState.DutyCompleted -= OnDutyCompleted;
                Svc.ClientState.TerritoryChanged -= ForgetDuty;
                Svc.Framework.Update -= OnUpdate;
            }
        }
    }

    public static event Action<int>? MatchFinished;

    private static bool matchReported;

    private static void OnDutyCompleted(IDutyStateEventArgs _)
    {
        leaveAllowedAt = Environment.TickCount64 + LeaveDelayMs;
        if (Svc.ClientState.TerritoryType == MahjongSources.DutyTerritory)
        {
            Svc.Log.Information("[Mahjong] The game marked the duty as complete");
        }
    }

    private static void ForgetDuty(uint _)
    {
        leaveAllowedAt = long.MaxValue;
        saidWaiting = false;
    }

    // Closing the result windows leaves the duty, and before the game marks it complete that is a 30 minute penalty.
    private static bool CanCloseResults()
    {
        if (Svc.ClientState.TerritoryType != MahjongSources.DutyTerritory || Environment.TickCount64 >= leaveAllowedAt)
        {
            return true;
        }

        if (!saidWaiting)
        {
            saidWaiting = true;
            Decide("match result: waiting until the game marks the duty as complete");
        }

        return false;
    }

    private static void OnUpdate(IFramework _)
    {
        if (GenericHelpers.TryGetAddonByName<AtkUnitBase>("EmjRankResult", out var rank) && GenericHelpers.IsAddonReady(rank) &&
            CanCloseResults() && ECommons.Throttlers.EzThrottler.Throttle("Saucy.Mahjong.RankResult", 1500))
        {
            Decide("ranked result: close");
            rank->FireCallbackInt(-1);
        }

        var agent = MahjongGame.GetAgent();
        if (agent == null)
        {
            lastState = 0;
            matchReported = false;
            return;
        }

        var game = agent->Game;
        TrackRiichi(game);
        var state = MahjongGame.GetState(game);
        if (state is RoundResultState or RonResultState or DrawResultState)
        {
            PressNext(game, state);
            return;
        }

        if (state != lastState)
        {
            lastState = state;
            actAt = Environment.TickCount64 + ThinkTime(state);
            return;
        }

        if (actAt == 0 || Environment.TickCount64 < actAt)
        {
            return;
        }

        actAt = 0;
        MahjongBrain.OpenTanyaoCounts = GameMain.Instance()->CurrentContentFinderConditionId is not (FullMatchWithoutKuitan or QuickMatchWithoutKuitan);
        try
        {
            if (state == MahjongGame.OwnTurnState && riichiSlot != NoRiichi)
            {
                Decide($"riichi discard {(riichiSlot == DrawnTileSlot ? "drawn tile" : $"slot {riichiSlot}")}");
                if (riichiSlot == DrawnTileSlot)
                {
                    MahjongGame.SendInput(agent, (int)PassOrDrawnTile);
                }
                else
                {
                    MahjongGame.SendInput(agent, DiscardSlot, riichiSlot);
                }

                riichiSlot = NoRiichi;
            }
            else if (state == MahjongGame.OwnTurnState)
            {
                PlayOwnTurn(agent, game);
            }
            else if (state == RiichiSelectState && riichiSlot != NoRiichi)
            {
                Decide($"riichi pick slot {riichiSlot}");
                MahjongGame.SendInput(agent, PickTile, riichiSlot == DrawnTileSlot ? 13 : riichiSlot);
                riichiSlot = NoRiichi;
            }
            else if (state == MatchResultState)
            {
                if (!matchReported)
                {
                    matchReported = true;
                    var place = Placement(game, out var scores);
                    Decide($"match finished in place {place} ({scores})");
                    MatchFinished?.Invoke(place);
                }

                if (GenericHelpers.TryGetAddonByName<AtkUnitBase>("EmjTotalResult", out var results) && GenericHelpers.IsAddonReady(results) && CanCloseResults())
                {
                    Decide("match result: end match");
                    results->FireCallbackInt(-1);
                    actAt = Environment.TickCount64 + EndMatchRetryMs;
                }
                else
                {
                    actAt = Environment.TickCount64 + ThinkMs;
                }
            }
            else if (state == CallChoiceState)
            {
                Decide($"call: taking choice {chiChoice}");
                MahjongGame.SendInput(agent, PickTile, chiChoice);
                chiChoice = 0;
            }
            else if (state == CallPromptState)
            {
                AnswerCall(agent, game);
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "[Mahjong] Auto-play failed; turning it off.");
            Enabled = false;
            MahjongSession.StopForError();
        }
    }

    private static long ThinkTime(uint state)
    {
        if (state != MahjongGame.OwnTurnState || riichiSlot != NoRiichi || Svc.ClientState.TerritoryType != MahjongSources.DutyTerritory)
        {
            return Svc.ClientState.TerritoryType == MahjongSources.DutyTerritory ? ThinkMs : TableThinkMs;
        }

        var pause = Random.Shared.Next(MinPlayerThinkMs, MaxPlayerThinkMs + 1);
        Svc.Log.Information($"[Mahjong] thinking {pause} ms before discarding");
        return pause;
    }

    private static void PressNext(AgentEmj.EmjGame* game, uint state)
    {
        var now = Environment.TickCount64;
        var ready = MahjongGame.IsResultPageReady(game);
        if (state != lastState)
        {
            lastState = state;
            actAt = now + ThinkMs;
            resultPageLateAt = now + ResultPageTimeoutMs;
        }
        else if (!ready)
        {
            actAt = now + ThinkMs;
        }

        // Pressing Next before the page is ready leaves the Mahjong window locked for the rest of the match.
        if (ready && now >= actAt &&
            GenericHelpers.TryGetAddonByName<AtkUnitBase>("Emj", out var table) && GenericHelpers.IsAddonReady(table) &&
            AddonButton.TryClick(table, NextButtonNodeId))
        {
            Decide("round result: next");
            actAt = now + ThinkMs;
            resultPageLateAt = now + ResultPageTimeoutMs;
        }
        else if (now >= resultPageLateAt)
        {
            Svc.Log.Warning($"[Mahjong] Next has not been possible for {ResultPageTimeoutMs / 1000} s (state {state}, page ready: {ready})");
            resultPageLateAt = now + ResultPageTimeoutMs;
        }
    }

    private static void PlayOwnTurn(AgentEmj* agent, AgentEmj.EmjGame* game)
    {
        var table = MahjongGame.GetTable(game);
        if (table == null || table->Table.Board == null || !MahjongGame.TryGetLocalSeat(game, out var seat))
        {
            return;
        }

        var board = table->Table.Board;
        var index = (int)table->LocalSeat;
        var me = table->Players[index];
        var raw = me.HandTiles[..Math.Clamp(me.HandTileCount, 0, me.HandTiles.Length)].ToArray();
        var hand = raw.Select(MahjongBrain.Normalize).ToList();
        var melds = board->MeldLists[(int)seat].Count;
        var drawn = MahjongBrain.Normalize(table->DrawnTile.Tile);
        var hasDrawn = hand.Count + (3 * melds) == 13 && table->DrawnTile.Seat == seat;
        if (hand.Any(t => t < 0) || (hasDrawn && drawn < 0))
        {
            Decide($"unknown tile ids: hand [{string.Join(" ", raw)}], drawn {table->DrawnTile.Tile}; discarding the drawn tile");
            MahjongGame.SendInput(agent, (int)PassOrDrawnTile);
            return;
        }

        List<int> all = hasDrawn ? [.. hand, drawn] : hand;
        var options = MahjongGame.GetOptions(game);
        if (options.Contains(TsumoOption) && MahjongBrain.Shanten(MahjongBrain.Counts(all), melds) == -1)
        {
            Decide($"tsumo, options [{string.Join(", ", options)}], hand [{string.Join(" ", all)}]");
            MahjongGame.SendInput(agent, PickOption, options.IndexOf(TsumoOption));
            return;
        }

        if (board->RoundState.IsRiichi[(int)seat] != 0)
        {
            Decide("in riichi, discarding the drawn tile");
            MahjongGame.SendInput(agent, (int)PassOrDrawnTile);
            return;
        }

        var reds = raw.Count(t => (t & RedFlag) != 0) + (hasDrawn && (table->DrawnTile.Tile & RedFlag) != 0 ? 1 : 0);
        var view = Read(board, (int)seat, index, all, reds);
        var counts = MahjongBrain.Counts(all);
        var closed = view.Melds.Count == 0;
        int danger(int t) => MahjongBrain.Danger(t, view.Threats, view.Visible, view.Dora);
        var attack = MahjongBrain.ChooseDiscard(counts, melds, view.Unseen, danger, false, view.Valued, view.OwnPond, view.Dora,
            view.Melds, view.Turn >= 13);

        counts[attack.Tile]--;
        var tenpaiWithYaku = attack.Shanten == 0 && !attack.NoYaku;
        var otherYaku = MahjongBrain.ClosedYakuBesidesRiichi(counts, view.Valued);
        counts[attack.Tile]++;
        var points = MahjongBrain.EstimatePoints(MahjongBrain.EstimateHan(counts, view.Melds, view.Valued, view.DoraCount, closed), view.Dealer);
        var foldWhy = MahjongBrain.FoldReason(attack.Shanten, view.Threats.Count > 0, tenpaiWithYaku, view.Turn, points, attack.Danger, view.Standing);
        var fold = foldWhy.Length > 0;
        var pick = fold ? MahjongBrain.ChooseDiscard(counts, melds, view.Unseen, danger, true) : attack;

        var slot = PickSlot(hand, raw, hasDrawn, drawn, (table->DrawnTile.Tile & RedFlag) != 0, pick.Tile);
        var riichi = !fold && pick.Shanten == 0 && closed && me.CanRiichi && options.Contains(RiichiOption)
            && ShouldRiichi(pick, otherYaku, view);
        Decide($"{(fold ? $"fold ({foldWhy})" : "attack")} tile {pick.Tile} (shanten {pick.Shanten}, ukeire {pick.Ukeire}, danger {pick.Danger}" +
               $"{(pick.Furiten ? ", furiten" : string.Empty)}{(pick.NoYaku ? ", no yaku" : string.Empty)}) slot {slot}, ~{points} pts, turn {view.Turn}, threats {view.Threats.Count}" +
               $"{(riichi ? " with riichi" : string.Empty)}, options [{string.Join(", ", options)}], hand [{string.Join(" ", all)}]");

        if (riichi)
        {
            riichiSlot = slot < 0 ? DrawnTileSlot : slot;
            MahjongGame.SendInput(agent, PickOption, options.IndexOf(RiichiOption));
            actAt = Environment.TickCount64 + ThinkMs;
        }
        else if (slot < 0)
        {
            MahjongGame.SendInput(agent, (int)PassOrDrawnTile);
        }
        else
        {
            MahjongGame.SendInput(agent, DiscardSlot, slot);
        }
    }

    private static void AnswerCall(AgentEmj* agent, AgentEmj.EmjGame* game)
    {
        var options = MahjongGame.GetOptions(game);
        var table = MahjongGame.GetTable(game);
        if (table == null || table->Table.Board == null || !MahjongGame.TryGetLocalSeat(game, out var seat))
        {
            return;
        }

        var board = table->Table.Board;
        var index = (int)table->LocalSeat;
        var me = table->Players[index];
        var hand = me.HandTiles[..Math.Clamp(me.HandTileCount, 0, me.HandTiles.Length)].ToArray().Select(MahjongBrain.Normalize).ToList();
        var tile = MahjongBrain.Normalize(table->LastDiscard.Tile);
        if (tile < 0 || hand.Any(t => t < 0))
        {
            Decide($"call: unknown tile {table->LastDiscard.Tile}, passing");
            MahjongGame.SendInput(agent, (int)PassOrDrawnTile);
            return;
        }

        var melds = board->MeldLists[(int)seat].Count;
        var counts = MahjongBrain.Counts(hand);
        var reds = me.HandTiles[..Math.Clamp(me.HandTileCount, 0, me.HandTiles.Length)].ToArray().Count(t => (t & RedFlag) != 0);
        var view = Read(board, (int)seat, index, hand, reds);
        var current = MahjongBrain.Shanten(counts, melds);

        counts[tile]++;
        var wins = MahjongBrain.Shanten(counts, melds) == -1;
        counts[tile]--;
        if (wins && options.Contains(RonOption))
        {
            Decide($"call: ron on tile {tile}, options [{string.Join(", ", options)}]");
            MahjongGame.SendInput(agent, PickOption, options.IndexOf(RonOption));
            return;
        }

        var closed = view.Melds.Count == 0;
        var points = MahjongBrain.EstimatePoints(MahjongBrain.EstimateHan(counts, view.Melds, view.Valued, view.DoraCount, closed), view.Dealer);
        var foldWhy = MahjongBrain.FoldReason(current, view.Threats.Count > 0, false, view.Turn, points, MahjongBrain.LowRisk, view.Standing);
        if (current >= 1 && foldWhy.Length > 0)
        {
            Decide($"call: passing on tile {tile}, folding ({foldWhy}), options [{string.Join(", ", options)}]");
            MahjongGame.SendInput(agent, (int)PassOrDrawnTile);
            return;
        }

        if (options.Contains(PonOption) && counts[tile] >= 2)
        {
            counts[tile] -= 2;
            List<MahjongBrain.MeldInfo> after = [.. view.Melds, new(tile, false)];
            var shanten = MahjongBrain.BestShantenAfterDiscard(counts, melds + 1);
            var yaku = MahjongBrain.CallKeepsYaku(counts, after, view.Valued);
            var worth = WorthCalling(counts, after, view);
            counts[tile] += 2;
            if (yaku && worth && ((view.Valued.Contains(tile) && counts[tile] < 3) || shanten < current))
            {
                Decide($"call: pon tile {tile} (shanten {current} -> {shanten}), options [{string.Join(", ", options)}]");
                MahjongGame.SendInput(agent, PickOption, options.IndexOf(PonOption));
                return;
            }
        }

        if (options.Contains(ChiOption) && tile < 27)
        {
            var shapes = new List<(int Low, int High)>();
            foreach (var (low, high) in new[] { (tile - 2, tile - 1), (tile - 1, tile + 1), (tile + 1, tile + 2) })
            {
                if (low >= 0 && high < 27 && low / 9 == tile / 9 && high / 9 == tile / 9 && counts[low] > 0 && counts[high] > 0)
                {
                    shapes.Add((low, high));
                }
            }

            var best = -1;
            var bestShanten = current;
            for (var i = 0; i < shapes.Count; i++)
            {
                var (low, high) = shapes[i];
                counts[low]--;
                counts[high]--;
                List<MahjongBrain.MeldInfo> after = [.. view.Melds, new(Math.Min(low, tile), true)];
                var shanten = MahjongBrain.BestShantenAfterDiscard(counts, melds + 1);
                if (shanten < bestShanten && MahjongBrain.CallKeepsYaku(counts, after, view.Valued) && WorthCalling(counts, after, view))
                {
                    best = i;
                    bestShanten = shanten;
                }

                counts[low]++;
                counts[high]++;
            }

            if (best >= 0)
            {
                chiChoice = best;
                Decide($"call: chi tile {tile} with {shapes[best].Low}/{shapes[best].High} (shape {best + 1} of {shapes.Count}, shanten {current} -> {bestShanten}), options [{string.Join(", ", options)}]");
                MahjongGame.SendInput(agent, PickOption, options.IndexOf(ChiOption));
                return;
            }
        }

        Decide($"call: passing on tile {tile} (shanten {current}), options [{string.Join(", ", options)}]");
        MahjongGame.SendInput(agent, (int)PassOrDrawnTile);
    }

    private static bool WorthCalling(int[] counts, List<MahjongBrain.MeldInfo> melds, View view)
    {
        if (!view.Standing.Chasing)
        {
            return true;
        }

        var han = MahjongBrain.EstimateHan(counts, melds, view.Valued, view.DoraCount, false);
        return MahjongBrain.EstimatePoints(han, view.Dealer) >= view.Standing.GapToThird;
    }

    private static bool ShouldRiichi(MahjongBrain.Choice pick, bool otherYaku, View view)
    {
        var why = pick.Furiten ? "furiten"
            : pick.Ukeire == 0 ? "no winning tiles left"
            : !otherYaku ? string.Empty
            : view.Standing.Leading ? "leading, staying quiet"
            : pick.Ukeire <= 2 && view.Turn >= 9 && !view.Standing.Chasing ? "thin wait late"
            : string.Empty;
        if (why.Length > 0)
        {
            Decide($"no riichi: {why}");
        }

        return why.Length == 0;
    }

    private static int PickSlot(List<int> hand, uint[] raw, bool hasDrawn, int drawn, bool drawnRed, int tile)
    {
        var slots = Enumerable.Range(0, hand.Count).Where(i => hand[i] == tile).ToList();
        var plain = slots.Where(i => (raw[i] & RedFlag) == 0).ToList();
        if (plain.Count > 0)
        {
            return plain[0];
        }

        if (hasDrawn && drawn == tile && (!drawnRed || slots.Count == 0))
        {
            return -1;
        }

        return slots.Count > 0 ? slots[0] : -1;
    }

    private sealed record View(
        List<MahjongBrain.Threat> Threats,
        int[] Visible,
        int[] Unseen,
        int[] Dora,
        int DoraCount,
        HashSet<int> Valued,
        HashSet<int> OwnPond,
        List<MahjongBrain.MeldInfo> Melds,
        int Turn,
        bool Dealer,
        MahjongBrain.Standing Standing);

    private static View Read(Board* board, int seat, int scoreSeat, List<int> concealed, int redsInHand)
    {
        var visible = VisibleCounts(board, concealed);
        var dora = new int[MahjongBrain.Kinds];
        for (var i = 0; i < Math.Clamp(board->RoundState.DoraIndicatorCount, 0, board->RoundState.DoraIndicators.Length); i++)
        {
            var indicator = MahjongBrain.Normalize(board->RoundState.DoraIndicators[i]);
            if (indicator >= 0)
            {
                dora[MahjongBrain.DoraFromIndicator(indicator)]++;
            }
        }

        var melds = new List<MahjongBrain.MeldInfo>();
        var doraCount = redsInHand + concealed.Sum(t => dora[t]);
        var list = board->MeldLists[seat];
        for (var i = 0; i < Math.Clamp(list.Count, 0, list.Melds.Length); i++)
        {
            var meld = list.Melds[i];
            var size = (meld.Type & (MeldType.Quad | MeldType.AddedQuad | MeldType.ConcealedQuad)) != 0 ? 4 : 3;
            var kinds = meld.Tiles[..size].ToArray().Select(MahjongBrain.Normalize).Where(t => t >= 0).ToList();
            if (kinds.Count == 0)
            {
                continue;
            }

            melds.Add(new MahjongBrain.MeldInfo(kinds.Min(), (meld.Type & MeldType.Sequence) != 0));
            doraCount += kinds.Sum(t => dora[t]) + meld.Tiles[..size].ToArray().Count(t => (t & RedFlag) != 0);
        }

        var pile = board->DiscardPiles[seat];
        var ownPond = Pond(board, seat);
        return new View(
            Threats(board, seat),
            visible,
            [.. visible.Select(v => Math.Max(0, 4 - v))],
            dora,
            doraCount,
            ValuedTiles(board, (uint)seat),
            ownPond,
            melds,
            Math.Clamp(pile.Count, 0, pile.Tiles.Length) + 1,
            seat == 0,
            ReadStanding(board, scoreSeat));
    }

    private static HashSet<int> Pond(Board* board, int seat, int from = 0)
    {
        var pile = board->DiscardPiles[seat];
        var count = Math.Clamp(pile.Count, 0, pile.Tiles.Length);
        var pond = new HashSet<int>();
        for (var i = Math.Clamp(from, 0, count); i < count; i++)
        {
            var tile = MahjongBrain.Normalize(pile.Tiles[i]);
            if (tile >= 0)
            {
                pond.Add(tile);
            }
        }

        return pond;
    }

    private static List<MahjongBrain.Threat> Threats(Board* board, int me)
    {
        var threats = new List<MahjongBrain.Threat>();
        for (var seat = 0; seat < 4; seat++)
        {
            if (seat == me)
            {
                continue;
            }

            var riichi = board->RoundState.IsRiichi[seat] != 0;
            var list = board->MeldLists[seat];
            var calls = 0;
            for (var i = 0; i < Math.Clamp(list.Count, 0, list.Melds.Length); i++)
            {
                calls += (list.Melds[i].Type & MeldType.ConcealedQuad) == 0 ? 1 : 0;
            }

            if (!riichi && calls < 2)
            {
                continue;
            }

            var pond = Pond(board, seat);
            var safe = new HashSet<int>(pond);
            if (riichi && riichiMarks[seat] is { } mark)
            {
                for (var other = 0; other < 4; other++)
                {
                    safe.UnionWith(Pond(board, other, mark[other]));
                }
            }

            threats.Add(new MahjongBrain.Threat(riichi, pond, safe));
        }

        return threats;
    }

    private static readonly int[]?[] riichiMarks = new int[]?[4];

    private static void TrackRiichi(AgentEmj.EmjGame* game)
    {
        var table = MahjongGame.GetTable(game);
        if (table == null || table->Table.Board == null)
        {
            return;
        }

        var board = table->Table.Board;
        for (var seat = 0; seat < 4; seat++)
        {
            if (board->RoundState.IsRiichi[seat] == 0)
            {
                riichiMarks[seat] = null;
            }
            else if (riichiMarks[seat] == null)
            {
                var mark = new int[4];
                for (var other = 0; other < 4; other++)
                {
                    mark[other] = board->DiscardPiles[other].Count;
                }

                riichiMarks[seat] = mark;
            }
        }
    }

    private static MahjongBrain.Standing ReadStanding(Board* board, int seat)
    {
        // Points are in hundreds (25000 = 250) and follow LocalSeat, not the wind seat; otherwise this reads another player's score or folds everything.
        var points = board->RoundState.Points.ToArray().Select(p => p * 100).ToArray();
        var mine = points[seat];
        var others = points.Where((_, i) => i != seat).OrderByDescending(p => p).ToArray();
        var place = 1 + others.Count(p => p > mine);
        var south = (board->RoundState.RoundWind & 3) >= 1;
        return new MahjongBrain.Standing(
            Leading: south && place == 1 && mine - others[0] >= 8000,
            Chasing: south && place == 4 && others[^1] - mine >= 8000,
            Fragile: mine < 8000,
            GapToThird: Math.Max(0, others[^1] - mine));
    }

    // Seat 0-3 is the seat wind (east to north); dragons and both winds give a yaku as a triplet.
    private static HashSet<int> ValuedTiles(Board* board, uint seat) =>
        [31, 32, 33, 27 + (int)(seat & 3), 27 + (board->RoundState.RoundWind & 3)];

    private static int Placement(AgentEmj.EmjGame* game, out string scores)
    {
        scores = string.Empty;
        var table = MahjongGame.GetTable(game);
        if (table == null || table->Table.Board == null)
        {
            return 0;
        }

        var seat = (int)table->LocalSeat;

        var points = table->Table.Board->RoundState.Points;
        scores = $"seat {seat}, points [{string.Join(", ", points.ToArray())}]";
        var mine = points[seat];
        var place = 1;
        for (var i = 0; i < points.Length && i < 4; i++)
        {
            place += i != seat && points[i] > mine ? 1 : 0;
        }

        return place;
    }

    private static int[] VisibleCounts(Board* board, List<int> hand)
    {
        var visible = MahjongBrain.Counts(hand);
        foreach (var pile in board->DiscardPiles)
        {
            foreach (var tile in pile.Tiles[..Math.Clamp(pile.Count, 0, pile.Tiles.Length)])
            {
                Add(visible, tile);
            }
        }

        foreach (var list in board->MeldLists)
        {
            for (var i = 0; i < Math.Clamp(list.Count, 0, list.Melds.Length); i++)
            {
                foreach (var tile in list.Melds[i].Tiles[..3])
                {
                    Add(visible, tile);
                }
            }
        }

        for (var i = 0; i < Math.Clamp(board->RoundState.DoraIndicatorCount, 0, board->RoundState.DoraIndicators.Length); i++)
        {
            Add(visible, board->RoundState.DoraIndicators[i]);
        }

        return visible;
    }

    private static void Add(int[] visible, uint tile)
    {
        var kind = MahjongBrain.Normalize(tile);
        if (kind >= 0)
        {
            visible[kind]++;
        }
    }

    private static void Decide(string text)
    {
        LastDecision = text;
        Svc.Log.Information($"[Mahjong] {text}");
    }
}
