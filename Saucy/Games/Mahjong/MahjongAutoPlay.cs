using ECommons;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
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
    private const int NextRound = 14;
    private const uint RiichiOption = 3;
    private const int NoRiichi = -1;
    private const int DrawnTileSlot = -2;
    private const uint PonOption = 5;
    private const uint ChiOption = 6;
    private const uint TsumoOption = 1;
    private const uint RonOption = 2;
    private const long ThinkMs = 700;

    private static uint lastState;
    private static long actAt;
    private static int riichiSlot = NoRiichi;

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
                Svc.Framework.Update += OnUpdate;
            }
            else
            {
                Svc.Framework.Update -= OnUpdate;
            }
        }
    }

    public static event Action<int>? MatchFinished;

    private static bool matchReported;

    private static void OnUpdate(IFramework _)
    {
        if (GenericHelpers.TryGetAddonByName<AtkUnitBase>("EmjRankResult", out var rank) && GenericHelpers.IsAddonReady(rank) &&
            ECommons.Throttlers.EzThrottler.Throttle("Saucy.Mahjong.RankResult", 1500))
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
        var state = MahjongGame.GetState(game);
        if (state != lastState)
        {
            lastState = state;
            actAt = Environment.TickCount64 + ThinkMs;
            return;
        }

        if (actAt == 0 || Environment.TickCount64 < actAt)
        {
            return;
        }

        actAt = 0;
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

                if (GenericHelpers.TryGetAddonByName<AtkUnitBase>("EmjTotalResult", out var results) && GenericHelpers.IsAddonReady(results))
                {
                    Decide("match result: end match");
                    results->FireCallbackInt(-1);
                }
                else
                {
                    actAt = Environment.TickCount64 + ThinkMs;
                }
            }
            else if (state is RoundResultState or RonResultState or DrawResultState)
            {
                Decide("round result: next");
                MahjongGame.SendInput(agent, NextRound);
            }
            else if (state == CallChoiceState)
            {
                Decide("call: taking the first choice");
                MahjongGame.SendInput(agent, PickTile, 0);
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

        var valued = ValuedTiles(board, seat);
        var visible = VisibleCounts(board, all);
        var unseen = visible.Select(v => Math.Max(0, 4 - v)).ToArray();
        var riichiDiscards = RiichiDiscards(board, (int)seat);
        var counts = MahjongBrain.Counts(all);
        var attack = MahjongBrain.ChooseDiscard(counts, melds, unseen, t => MahjongBrain.Danger(t, riichiDiscards, visible), false, valued);
        var fold = riichiDiscards.Count > 0 && attack.Shanten >= 1;
        var pick = fold
            ? MahjongBrain.ChooseDiscard(counts, melds, unseen, t => MahjongBrain.Danger(t, riichiDiscards, visible), true)
            : attack;

        var slot = hasDrawn && pick.Tile == drawn && !hand.Contains(pick.Tile) ? -1 : hand.IndexOf(pick.Tile);
        var riichi = !fold && pick.Shanten == 0 && melds == 0 && me.CanRiichi && options.Contains(RiichiOption);
        Decide($"{(fold ? "fold" : "attack")} tile {pick.Tile} (shanten {pick.Shanten}, ukeire {pick.Ukeire}, danger {pick.Danger}) slot {slot}" +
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
        var valued = ValuedTiles(board, seat);
        var current = MahjongBrain.Shanten(counts, melds);
        var openWithYaku = OpenWithValuedMeld(board, (int)seat, valued);

        counts[tile]++;
        var wins = MahjongBrain.Shanten(counts, melds) == -1;
        counts[tile]--;
        if (wins && options.Contains(RonOption))
        {
            Decide($"call: ron on tile {tile}, options [{string.Join(", ", options)}]");
            MahjongGame.SendInput(agent, PickOption, options.IndexOf(RonOption));
            return;
        }

        if (options.Contains(PonOption) && counts[tile] >= 2)
        {
            counts[tile] -= 2;
            var after = MahjongBrain.BestShantenAfterDiscard(counts, melds + 1);
            counts[tile] += 2;
            if (valued.Contains(tile) || (openWithYaku && after < current))
            {
                Decide($"call: pon tile {tile} (shanten {current} -> {after}), options [{string.Join(", ", options)}]");
                MahjongGame.SendInput(agent, PickOption, options.IndexOf(PonOption));
                return;
            }
        }

        if (options.Contains(ChiOption) && openWithYaku && tile < 27)
        {
            foreach (var (low, high) in new[] { (tile - 2, tile - 1), (tile - 1, tile + 1), (tile + 1, tile + 2) })
            {
                if (low < 0 || high >= 27 || low / 9 != tile / 9 || high / 9 != tile / 9 || counts[low] == 0 || counts[high] == 0)
                {
                    continue;
                }

                counts[low]--;
                counts[high]--;
                var after = MahjongBrain.BestShantenAfterDiscard(counts, melds + 1);
                counts[low]++;
                counts[high]++;
                if (after < current)
                {
                    Decide($"call: chi tile {tile} with {low}/{high} (shanten {current} -> {after}), options [{string.Join(", ", options)}]");
                    MahjongGame.SendInput(agent, PickOption, options.IndexOf(ChiOption));
                    return;
                }
            }
        }

        Decide($"call: passing on tile {tile} (shanten {current}), options [{string.Join(", ", options)}]");
        MahjongGame.SendInput(agent, (int)PassOrDrawnTile);
    }

    // Seat 0-3 is the seat wind (east to north); dragons and both winds give a yaku as a triplet.
    private static HashSet<int> ValuedTiles(FFXIVClientStructs.FFXIV.Client.Game.Emj.Board* board, uint seat) =>
        [31, 32, 33, 27 + (int)(seat & 3), 27 + (board->RoundState.RoundWind & 3)];

    private static bool OpenWithValuedMeld(FFXIVClientStructs.FFXIV.Client.Game.Emj.Board* board, int index, HashSet<int> valued)
    {
        var list = board->MeldLists[index];
        for (var i = 0; i < Math.Clamp(list.Count, 0, list.Melds.Length); i++)
        {
            if (valued.Contains(MahjongBrain.Normalize(list.Melds[i].Tiles[0])))
            {
                return true;
            }
        }

        return false;
    }

    private static int Placement(AgentEmj.EmjGame* game, out string scores)
    {
        scores = string.Empty;
        var table = MahjongGame.GetTable(game);
        if (table == null || table->Table.Board == null || !MahjongGame.TryGetLocalSeat(game, out var seat))
        {
            return 0;
        }

        var points = table->Table.Board->RoundState.Points;
        scores = $"seat {seat}, points [{string.Join(", ", points.ToArray())}]";
        var mine = points[(int)seat];
        var place = 1;
        for (var i = 0; i < points.Length && i < 4; i++)
        {
            place += i != seat && points[i] > mine ? 1 : 0;
        }

        return place;
    }

    private static int[] VisibleCounts(FFXIVClientStructs.FFXIV.Client.Game.Emj.Board* board, List<int> hand)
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

    // shortcut: every discard of a riichi player counts as safe against them, not only the ones after riichi; fine for folding.
    private static List<int> RiichiDiscards(FFXIVClientStructs.FFXIV.Client.Game.Emj.Board* board, int me)
    {
        var safe = new List<int>();
        for (var seat = 0; seat < board->DiscardPiles.Length && seat < board->RoundState.IsRiichi.Length; seat++)
        {
            if (seat == me || board->RoundState.IsRiichi[seat] == 0)
            {
                continue;
            }

            var pile = board->DiscardPiles[seat];
            safe.AddRange(pile.Tiles[..Math.Clamp(pile.Count, 0, pile.Tiles.Length)].ToArray().Where(t => t < MahjongBrain.Kinds).Select(t => (int)t));
        }

        return safe;
    }

    private static void Add(int[] visible, uint tile)
    {
        if (tile < MahjongBrain.Kinds)
        {
            visible[tile]++;
        }
    }

    private static void Decide(string text)
    {
        LastDecision = text;
        Svc.Log.Information($"[Mahjong] {text}");
    }
}
