using System;
using System.Collections.Generic;
using System.Linq;

namespace Saucy.Mahjong;

// Tiles 0-33: 0-8 characters, 9-17 dots, 18-26 bamboo, 27-33 honours.
internal static class MahjongBrain
{
    public const int Kinds = 34;
    public static bool OpenTanyaoCounts { get; set; } = true;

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

    public readonly record struct Choice(int Tile, int Shanten, int Ukeire, int Danger, bool BreaksValuedPair, bool Furiten, bool NoYaku);

    public static Choice ChooseDiscard(int[] hand, int melds, int[] unseen, Func<int, int> danger, bool fold,
        IReadOnlyCollection<int>? valued = null, IReadOnlyCollection<int>? ownPond = null, int[]? dora = null,
        IReadOnlyList<MeldInfo>? openMelds = null, bool late = false)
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
            var shanten = Shanten(hand, melds);
            var furiten = shanten == 0 && ownPond != null && Waits(hand, melds).Any(ownPond.Contains);
            var noYaku = shanten == 0 && openMelds is { Count: > 0 } && !WinsWithYaku(hand, openMelds, valued ?? []);
            choices.Add(new Choice(tile, shanten, Ukeire(hand, melds, unseen), danger(tile), breaksPair, furiten, noYaku));
            hand[tile]++;
        }

        var ordered = fold
            ? choices.OrderBy(c => c.Danger).ThenBy(c => c.Shanten).ThenByDescending(c => c.Ukeire)
            : choices.OrderBy(c => c.NoYaku && !late ? 1 : c.Shanten).ThenBy(c => c.NoYaku).ThenBy(c => c.Furiten).ThenBy(c => c.BreaksValuedPair).ThenByDescending(c => c.Ukeire)
                .ThenBy(c => c.Danger).ThenBy(c => dora?[c.Tile] ?? 0).ThenBy(c => KeepValue(c.Tile));
        return ordered.First();
    }

    public static List<int> Waits(int[] hand, int melds)
    {
        var waits = new List<int>();
        for (var tile = 0; tile < Kinds; tile++)
        {
            if (hand[tile] >= 4)
            {
                continue;
            }

            hand[tile]++;
            if (Shanten(hand, melds) == -1)
            {
                waits.Add(tile);
            }

            hand[tile]--;
        }

        return waits;
    }

    public static int DoraFromIndicator(int indicator) => indicator switch
    {
        < 27 => indicator - (indicator % 9) + ((indicator % 9) + 1) % 9,
        < 31 => 27 + ((indicator - 27 + 1) % 4),
        _ => 31 + ((indicator - 31 + 1) % 3),
    };

    public readonly record struct MeldInfo(int Tile, bool Sequence);

    private static bool Simple(int tile) => tile < 27 && tile % 9 is not (0 or 8);

    public static bool Tanyao(int[] hand, IReadOnlyList<MeldInfo> melds, int allowedTerminals) =>
        (melds.Count == 0 || OpenTanyaoCounts) && melds.All(m => Simple(m.Tile) && (!m.Sequence || Simple(m.Tile + 2))) && Terminals.Sum(t => hand[t]) <= allowedTerminals;

    public static bool Honitsu(int[] hand, IReadOnlyList<MeldInfo> melds, int allowedOffSuit)
    {
        for (var suit = 0; suit < 3; suit++)
        {
            var offSuit = 0;
            for (var tile = 0; tile < 27; tile++)
            {
                offSuit += tile / 9 == suit ? 0 : hand[tile];
            }

            if (offSuit <= allowedOffSuit && melds.All(m => m.Tile >= 27 || m.Tile / 9 == suit))
            {
                return true;
            }
        }

        return false;
    }

    public static bool Toitoi(int[] hand, IReadOnlyList<MeldInfo> melds) =>
        melds.All(m => !m.Sequence) && melds.Count + hand.Count(c => c >= 2) >= 5;

    public static bool OpenYakuRoute(int[] hand, IReadOnlyList<MeldInfo> melds, IReadOnlyCollection<int> valued) =>
        valued.Any(v => hand[v] >= 2 || melds.Any(m => !m.Sequence && m.Tile == v))
        || Tanyao(hand, melds, 3) || Honitsu(hand, melds, 2) || Toitoi(hand, melds);

    public static bool WinsWithYaku(int[] hand, IReadOnlyList<MeldInfo> melds, IReadOnlyCollection<int> valued)
    {
        foreach (var wait in Waits(hand, melds.Count))
        {
            hand[wait]++;
            var yaku = valued.Any(v => hand[v] >= 3 || melds.Any(m => !m.Sequence && m.Tile == v))
                || Tanyao(hand, melds, 0) || Honitsu(hand, melds, 0)
                || (melds.All(m => !m.Sequence) && hand.All(c => c is 0 or 2 or 3) && hand.Count(c => c == 2) == 1);
            hand[wait]--;
            if (yaku)
            {
                return true;
            }
        }

        return false;
    }

    public static bool CallKeepsYaku(int[] hand, IReadOnlyList<MeldInfo> melds, IReadOnlyCollection<int> valued)
    {
        if (BestShantenAfterDiscard(hand, melds.Count) > 0)
        {
            return OpenYakuRoute(hand, melds, valued);
        }

        for (var tile = 0; tile < Kinds; tile++)
        {
            if (hand[tile] == 0)
            {
                continue;
            }

            hand[tile]--;
            var wins = WinsWithYaku(hand, melds, valued);
            hand[tile]++;
            if (wins)
            {
                return true;
            }
        }

        return false;
    }

    public static bool ClosedYakuBesidesRiichi(int[] hand, IReadOnlyCollection<int> valued) =>
        valued.Any(v => hand[v] >= 3) || Tanyao(hand, [], 0) || Honitsu(hand, [], 0) || SevenPairsShanten(hand) == 0;

    public static int EstimateHan(int[] all, IReadOnlyList<MeldInfo> melds, IReadOnlyCollection<int> valued, int doraCount, bool closed)
    {
        var han = valued.Count(v => all[v] >= 3 || melds.Any(m => !m.Sequence && m.Tile == v));
        han += Tanyao(all, melds, 1) ? 1 : 0;
        han += Honitsu(all, melds, 1) ? (closed ? 3 : 2) : 0;
        han += closed ? 1 : 0;
        return han > 0 ? han + doraCount : 0;
    }

    // shortcut: assumes 30 fu and no yaku beyond the ones EstimateHan sees; good enough to tell cheap hands from mangan.
    public static int EstimatePoints(int han, bool dealer)
    {
        var points = han >= 5 ? 8000 : han == 4 ? 7700 : han == 3 ? 3900 : han == 2 ? 2000 : han == 1 ? 1000 : 0;
        return dealer ? points * 3 / 2 : points;
    }

    public readonly record struct Standing(bool Leading, bool Chasing, bool Fragile, int GapToThird);

    public const int SafeRisk = 0;
    public const int LowRisk = 15;
    public const int HighRisk = 35;

    // Push/fold rules from wahjong (wahtf/wahjong, used with permission); returns why we fold, or empty to push.
    public static string FoldReason(int shanten, bool threats, bool tenpaiWithYaku, int turn, int points, int risk, Standing standing)
    {
        if (!threats)
        {
            return string.Empty;
        }

        if (shanten <= 0)
        {
            return tenpaiWithYaku || turn >= 13 ? string.Empty : "open tenpai without a yaku";
        }

        if (standing.Leading)
        {
            return "leading late, protecting the lead";
        }

        if (standing.Fragile && !standing.Chasing && risk > SafeRisk)
        {
            return "too few points to risk a deal-in";
        }

        if (shanten == 1)
        {
            if (risk == SafeRisk || (points >= 7700 && turn <= 8 && risk < HighRisk) || (turn >= 13 && risk < HighRisk))
            {
                return string.Empty;
            }

            return "one away against a threat";
        }

        return standing.Chasing && turn <= 8 && points >= 7700 ? string.Empty : "too far from tenpai against a threat";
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

    public sealed record Threat(bool Riichi, HashSet<int> Pond, HashSet<int> Safe);

    public static int Danger(int tile, IReadOnlyList<Threat> threats, int[] visible, int[] dora)
    {
        var worst = 0;
        foreach (var threat in threats)
        {
            worst = Math.Max(worst, Risk(tile, threat, visible, dora[tile] > 0));
        }

        return worst;
    }

    // Danger table from wahjong (wahtf/wahjong, used with permission).
    public static int Risk(int tile, Threat threat, int[] visible, bool isDora)
    {
        if (threat.Safe.Contains(tile))
        {
            return 0;
        }

        double risk;
        if (tile >= 27)
        {
            risk = visible[tile] >= 3 ? 5 : visible[tile] == 2 ? 12 : 25;
        }
        else
        {
            var rank = tile % 9;
            risk = rank is >= 3 and <= 5 ? 55 : rank is 2 or 6 ? 50 : rank is 1 or 7 ? 45 : 33;
            var low = rank >= 3 && threat.Pond.Contains(tile - 3);
            var high = rank <= 5 && threat.Pond.Contains(tile + 3);
            if (rank is >= 3 and <= 5)
            {
                risk *= low && high ? 0.15 : low || high ? 0.6 : 1;
            }
            else if (low || high)
            {
                risk *= rank is 0 or 8 ? 0.25 : 0.55;
            }

            if ((rank == 0 || visible[tile - 1] >= 4) && (rank == 8 || visible[tile + 1] >= 4))
            {
                risk *= 0.4;
            }
        }

        if (isDora)
        {
            risk *= tile >= 27 || tile % 9 is 0 or 8 ? 1.85 : 1.6;
        }

        if (!threat.Riichi)
        {
            risk *= 0.5;
        }

        return Math.Max(1, (int)Math.Round(risk));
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

        var riichi = new Threat(true, [4], [4]);
        var noDora = new int[Kinds];
        var safe = ChooseDiscard(Counts([0, 4, 13, 27, 27, 27, 9, 10, 11, 18, 19, 20, 22, 23]), 0, unseen,
            tile => Danger(tile, [riichi], new int[Kinds], noDora), true);
        if (safe.Tile != 4)
        {
            failures.Add($"fold: expected tile 4 (riichi player's own discard), got {safe.Tile}");
        }

        var other = new Threat(true, [], []);
        if (Danger(4, [riichi, other], new int[Kinds], noDora) == 0)
        {
            failures.Add("fold: a tile safe against one riichi player must not count as safe against another");
        }

        var suji = new Threat(true, [0, 6], [0, 6]);
        if (Risk(3, suji, new int[Kinds], false) >= Risk(12, suji, new int[Kinds], false))
        {
            failures.Add("danger: a both-sides suji 4 should be safer than a bare 4");
        }

        if (DoraFromIndicator(8) != 0 || DoraFromIndicator(30) != 27 || DoraFromIndicator(33) != 31)
        {
            failures.Add("dora: indicator wrap-around is wrong");
        }

        var furitenHand = Counts([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 27, 31]);
        var avoid = ChooseDiscard(furitenHand, 0, unseen, _ => 0, false, ownPond: [27]);
        if (avoid.Tile != 27 || avoid.Furiten)
        {
            failures.Add($"furiten: expected to drop the honour already in our pond's wait, got tile {avoid.Tile}");
        }

        if (!OpenYakuRoute(Counts([1, 2, 3, 12, 13, 14, 21, 22]), [new MeldInfo(4, false)], []))
        {
            failures.Add("calls: an all-simples hand should have an open yaku route");
        }

        MeldInfo[] ponOfFour = [new(12, false)];
        var deadHand = Counts([11, 11, 13, 14, 15, 18, 19, 22, 24, 25, 26]);
        if (CallKeepsYaku(deadHand, ponOfFour, []) || ChooseDiscard(deadHand, 1, unseen, _ => 0, false, openMelds: ponOfFour).NoYaku)
        {
            failures.Add("calls: must not call into, or settle for, a ready hand that has no yaku");
        }

        if (CallKeepsYaku(Counts([3, 4, 17, 17, 19, 20, 21, 21, 23, 23, 25]), [new MeldInfo(9, false)], []))
        {
            failures.Add("calls: a hand built on runs is not on its way to all triplets");
        }

        var lateHand = Counts([11, 11, 13, 14, 15, 18, 19, 19, 23, 24, 25]);
        if (ChooseDiscard(lateHand, 1, unseen, _ => 0, false, openMelds: ponOfFour, late: true).Tile != 18)
        {
            failures.Add("discard: a late ready hand with a yaku should beat one without");
        }

        if (!CallKeepsYaku(Counts([7, 7, 11, 12, 13, 14, 15, 16, 20, 21, 30]), [new MeldInfo(3, true)], [])
            || !CallKeepsYaku(Counts([0, 1, 2, 9, 10, 11, 22, 22, 24, 25, 30]), [new MeldInfo(31, false)], [31])
            || !CallKeepsYaku(Counts([0, 0, 0, 9, 9, 18, 18, 30]), [new MeldInfo(8, false), new MeldInfo(26, false)], []))
        {
            failures.Add("calls: an all-simples, valued or all-triplets ready hand should be worth calling");
        }

        if (FoldReason(1, true, false, 5, 1000, 50, default).Length == 0 || FoldReason(0, true, true, 5, 1000, 50, default).Length != 0)
        {
            failures.Add("push/fold: expected fold at one-away with a cheap hand, push at tenpai with a yaku");
        }

        var countsBefore = OpenTanyaoCounts;
        OpenTanyaoCounts = false;
        if (CallKeepsYaku(Counts([7, 7, 11, 12, 13, 14, 15, 16, 20, 21, 30]), [new MeldInfo(3, true)], [])
            || !Tanyao(Counts([1, 2, 3, 12, 13, 14, 21, 22]), [], 0))
        {
            failures.Add("kuitan off: all-simples must count for a closed hand only");
        }

        OpenTanyaoCounts = countsBefore;
        return failures.Count == 0 ? "Mahjong self-check passed." : "Mahjong self-check failed: " + string.Join("; ", failures);
    }
}
