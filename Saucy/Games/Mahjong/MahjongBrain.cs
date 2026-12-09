using System;
using System.Collections.Generic;
using System.Linq;

namespace Saucy.Mahjong;

// Tiles 0-33: 0-8 characters, 9-17 dots, 18-26 bamboo, 27-33 honours.
internal static class MahjongBrain
{
    public const int Kinds = 34;
    private static readonly int[] Terminals = [0, 8, 9, 17, 18, 26, 27, 28, 29, 30, 31, 32, 33];

    public static int Shanten(int[] counts, int melds)
    {
        var best = RegularShanten(counts, melds);
        if (melds == 0)
        {
            best = Math.Min(best, SevenPairsShanten(counts));
            best = Math.Min(best, ThirteenOrphansShanten(counts));
        }

        return best;
    }

    public static int Ukeire(int[] counts, int melds, int[] unseen)
    {
        var current = Shanten(counts, melds);
        var total = 0;
        for (var tile = 0; tile < Kinds; tile++)
        {
            if (unseen[tile] <= 0 || counts[tile] >= 4)
            {
                continue;
            }

            counts[tile]++;
            if (Shanten(counts, melds) < current)
            {
                total += unseen[tile];
            }

            counts[tile]--;
        }

        return total;
    }

    public readonly record struct Choice(int Tile, int Shanten, int Ukeire, int Danger, bool BreaksValuedPair);

    public static Choice ChooseDiscard(int[] hand, int melds, int[] unseen, Func<int, int> danger, bool fold, IReadOnlyCollection<int>? valued = null)
    {
        var choices = new List<Choice>();
        for (var tile = 0; tile < Kinds; tile++)
        {
            if (hand[tile] == 0)
            {
                continue;
            }

            var breaksPair = valued != null && valued.Contains(tile) && hand[tile] >= 2;
            hand[tile]--;
            choices.Add(new Choice(tile, Shanten(hand, melds), Ukeire(hand, melds, unseen), danger(tile), breaksPair));
            hand[tile]++;
        }

        var ordered = fold
            ? choices.OrderBy(c => c.Danger).ThenBy(c => c.Shanten).ThenByDescending(c => c.Ukeire)
            : choices.OrderBy(c => c.Shanten).ThenBy(c => c.BreaksValuedPair).ThenByDescending(c => c.Ukeire).ThenBy(c => c.Danger).ThenBy(c => KeepValue(c.Tile));
        return ordered.First();
    }

    public static int BestShantenAfterDiscard(int[] hand, int melds)
    {
        var best = 8;
        for (var tile = 0; tile < Kinds; tile++)
        {
            if (hand[tile] == 0)
            {
                continue;
            }

            hand[tile]--;
            best = Math.Min(best, Shanten(hand, melds));
            hand[tile]++;
        }

        return best;
    }

    // Red fives carry flag 0x100 on the normal tile id (260 = red 5 characters).
    public static int Normalize(uint raw) => (raw & 0xFF) < Kinds ? (int)(raw & 0xFF) : -1;

    private static int KeepValue(int tile) => tile >= 27 ? 0 : (tile % 9) is 0 or 8 ? 1 : (tile % 9) is 1 or 7 ? 2 : 3;

    public static int Danger(int tile, IReadOnlyCollection<int> riichiDiscards, int[] visible)
    {
        if (riichiDiscards.Contains(tile))
        {
            return 0;
        }

        if (tile >= 27)
        {
            return visible[tile] >= 3 ? 1 : visible[tile] == 2 ? 2 : 4;
        }

        var rank = tile % 9;
        var suji = (rank >= 3 && riichiDiscards.Contains(tile - 3)) || (rank <= 5 && riichiDiscards.Contains(tile + 3));
        if (suji)
        {
            return rank is 0 or 8 ? 2 : 3;
        }

        return rank is 0 or 8 ? 5 : rank is 1 or 7 ? 6 : 7;
    }

    private static int RegularShanten(int[] counts, int melds)
    {
        var work = (int[])counts.Clone();
        var best = 8;
        Search(work, 0, melds, 0, false, ref best);
        for (var tile = 0; tile < Kinds; tile++)
        {
            if (work[tile] >= 2)
            {
                work[tile] -= 2;
                Search(work, 0, melds, 0, true, ref best);
                work[tile] += 2;
            }
        }

        return best;
    }

    private static void Search(int[] c, int i, int sets, int partials, bool pair, ref int best)
    {
        while (i < Kinds && c[i] == 0)
        {
            i++;
        }

        if (i == Kinds)
        {
            var usable = Math.Min(partials, 4 - sets);
            best = Math.Min(best, 8 - (2 * sets) - usable - (pair ? 1 : 0));
            return;
        }

        var suited = i < 27;
        var rank = i % 9;
        if (c[i] >= 3)
        {
            c[i] -= 3;
            Search(c, i, sets + 1, partials, pair, ref best);
            c[i] += 3;
        }

        if (suited && rank <= 6 && c[i + 1] > 0 && c[i + 2] > 0)
        {
            c[i]--; c[i + 1]--; c[i + 2]--;
            Search(c, i, sets + 1, partials, pair, ref best);
            c[i]++; c[i + 1]++; c[i + 2]++;
        }

        if (sets + partials < 4)
        {
            if (c[i] >= 2)
            {
                c[i] -= 2;
                Search(c, i, sets, partials + 1, pair, ref best);
                c[i] += 2;
            }

            if (suited && rank <= 7 && c[i + 1] > 0)
            {
                c[i]--; c[i + 1]--;
                Search(c, i, sets, partials + 1, pair, ref best);
                c[i]++; c[i + 1]++;
            }

            if (suited && rank <= 6 && c[i + 2] > 0)
            {
                c[i]--; c[i + 2]--;
                Search(c, i, sets, partials + 1, pair, ref best);
                c[i]++; c[i + 2]++;
            }
        }

        var saved = c[i];
        c[i] = 0;
        Search(c, i + 1, sets, partials, pair, ref best);
        c[i] = saved;
    }

    private static int SevenPairsShanten(int[] c)
    {
        var pairs = c.Count(n => n >= 2);
        var kinds = c.Count(n => n > 0);
        return 6 - pairs + Math.Max(0, 7 - kinds);
    }

    private static int ThirteenOrphansShanten(int[] c)
    {
        var kinds = Terminals.Count(t => c[t] > 0);
        var pair = Terminals.Any(t => c[t] >= 2) ? 1 : 0;
        return 13 - kinds - pair;
    }

    public static int[] Counts(IEnumerable<int> tiles)
    {
        var counts = new int[Kinds];
        foreach (var tile in tiles)
        {
            counts[tile]++;
        }

        return counts;
    }

    public static string SelfCheck()
    {
        var failures = new List<string>();
        void Expect(string name, int[] tiles, int expected)
        {
            var got = Shanten(Counts(tiles), 0);
            if (got != expected)
            {
                failures.Add($"{name}: expected {expected}, got {got}");
            }
        }

        Expect("complete", [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 27, 27], -1);
        Expect("tenpai", [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 27], 0);
        Expect("seven pairs tenpai", [0, 0, 2, 2, 4, 4, 6, 6, 9, 9, 11, 11, 13], 0);
        Expect("thirteen orphans tenpai", [0, 8, 9, 17, 18, 26, 27, 28, 29, 30, 31, 32, 33], 0);
        Expect("one away", [0, 1, 2, 3, 4, 5, 6, 7, 9, 11, 27, 28, 30], 2);

        var hand = Counts([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 27, 31]);
        var unseen = Enumerable.Repeat(4, Kinds).ToArray();
        var pick = ChooseDiscard(hand, 0, unseen, _ => 0, false);
        if (pick.Tile is not (27 or 31) || pick.Shanten != 0)
        {
            failures.Add($"discard: expected a lone honour at tenpai, got tile {pick.Tile} shanten {pick.Shanten}");
        }

        var safe = ChooseDiscard(Counts([0, 4, 13, 27, 27, 27, 9, 10, 11, 18, 19, 20, 22, 23]), 0, unseen,
            tile => Danger(tile, [4], new int[Kinds]), true);
        if (safe.Tile != 4)
        {
            failures.Add($"fold: expected tile 4 (riichi player's own discard), got {safe.Tile}");
        }

        return failures.Count == 0 ? "Mahjong self-check passed." : "Mahjong self-check failed: " + string.Join("; ", failures);
    }
}
