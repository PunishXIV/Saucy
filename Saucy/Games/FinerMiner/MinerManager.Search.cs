using Saucy.OutOnALimb;
using System;
using System.Collections.Generic;
using System.Linq;
namespace Saucy.FinerMiner;

public unsafe partial class MinerManager
{
    private const int PositionMax = 100;

    private const float LearnedRadiusMargin = 0.5f;

    private float LearnedHitRadius => Cfg.LearnedHitRadius.GetValueOrDefault(Cfg.Difficulty);

    private float MissRadius => Math.Max(LearnedHitRadius, Math.Max(1, Cfg.Step) / 2f);

    private int GetNextTargetCursorPos()
    {
        var strong = Results.LastOrDefault(x => x.Power >= HitPower.Strong);
        if (strong != null)
        {
            return strong.Position;
        }

        var radius = MissRadius;
        var candidates = GetCandidates(radius);
        if (!candidates.Contains(true))
        {
            ShrinkLearnedHitRadius();
            radius = 0f;
            candidates = GetCandidates(radius);
            if (!candidates.Contains(true))
            {
                PluginLog.Error("Finer Miner - every position has been tried");
                return Random.Shared.Next(PositionMax + 1);
            }
        }

        var pick = RefineAroundHits(candidates, radius) ?? CoverLongestRun(candidates);
        PluginLog.Debug($"Finer Miner - next {pick}, miss radius {radius:F1}, {candidates.Count(x => x)} positions left");
        return pick;
    }

    private bool[] GetCandidates(float missRadius)
    {
        var candidates = new bool[PositionMax + 1];
        for (var p = 0; p <= PositionMax; p++)
        {
            candidates[p] = true;
            foreach (var result in Results)
            {
                var distance = Math.Abs(p - result.Position);
                if (distance == 0 || (result.Power == HitPower.Nothing && distance <= missRadius))
                {
                    candidates[p] = false;
                    break;
                }
            }
        }

        return candidates;
    }

    private int? RefineAroundHits(bool[] candidates, float missRadius)
    {
        int[] hits = [.. Results.Where(x => x.Power == HitPower.Weak).Select(x => x.Position)];
        if (hits.Length == 0)
        {
            return null;
        }

        var reach = (int)Math.Ceiling(Math.Max(2f * missRadius, Math.Max(1, Cfg.Step)));
        var left = Math.Max(0, hits.Max() - reach);
        var right = Math.Min(PositionMax, hits.Min() + reach);

        var best = -1;
        var bestGap = 0;
        for (var p = left; p <= right; p++)
        {
            if (!candidates[p])
            {
                continue;
            }

            var gap = Math.Min(p - (left - 1), right + 1 - p);
            foreach (var result in Results)
            {
                gap = Math.Min(gap, Math.Abs(p - result.Position));
            }

            if (gap > bestGap)
            {
                bestGap = gap;
                best = p;
            }
        }

        return best < 0 ? null : best;
    }

    private static int CoverLongestRun(bool[] candidates)
    {
        var bestStart = 0;
        var bestLength = 0;
        var start = -1;
        for (var p = 0; p <= PositionMax + 1; p++)
        {
            var open = p <= PositionMax && candidates[p];
            if (open && start < 0)
            {
                start = p;
            }
            else if (!open && start >= 0)
            {
                if (p - start > bestLength)
                {
                    bestLength = p - start;
                    bestStart = start;
                }

                start = -1;
            }
        }

        return bestStart + (bestLength - 1) / 2;
    }

    private void Record(HitPower result, int cursor)
    {
        Results.Add(new(cursor, result));
        PluginLog.Debug($"Finer Miner - {result} at {cursor}");
        if (result != HitPower.Nothing)
        {
            LearnHitRadius();
        }
    }

    private void LearnHitRadius()
    {
        int[] hits = [.. Results.Where(x => x.Power >= HitPower.Weak).Select(x => x.Position)];
        if (hits.Length < 2)
        {
            return;
        }

        var radius = (hits.Max() - hits.Min()) / 2f - LearnedRadiusMargin;
        if (radius <= LearnedHitRadius)
        {
            return;
        }

        Cfg.LearnedHitRadius[Cfg.Difficulty] = radius;
        C.Save();
        PluginLog.Information($"[FinerMiner] Hit radius for {Cfg.Difficulty} is at least {radius:F1}");
    }

    private void ShrinkLearnedHitRadius()
    {
        var learned = LearnedHitRadius;
        if (learned <= 0f)
        {
            return;
        }

        Cfg.LearnedHitRadius[Cfg.Difficulty] = learned / 2f;
        C.Save();
        PluginLog.Warning($"[FinerMiner] Hit radius {learned:F1} ruled out every position; halved it");
    }
}
