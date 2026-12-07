#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
namespace Saucy.TripleTriad.GameLogic;

public partial class TriadDeckOptimizer
{
    private void FindDecksScored(List<TriadCard> lockedCards)
    {
        var stopwatch = new Stopwatch();
        stopwatch.Start();

        if (currentPool.commonList == null && currentPool.priorityLists == null)
        {
            stopwatch.Stop();
            Logger.WriteLine("Skip deck building, everything was locked");

            optimizedDeck = new(lockedCards);
            return;
        }

        var slotIterator = new SlotIterator(currentPool, lockedCards);
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = SaucyParallelism.DeckOptimizerThreads
        };
        Logger.WriteLine(
            "Deck optimizer threads: {0} of {1} logical cores (configured {2}, Wine host: {3})",
            options.MaxDegreeOfParallelism,
            SaucyParallelism.LogicalProcessorCount,
            SaucyParallelism.DeckOptimizerConfiguredThreads <= 0
                ? "all"
                : SaucyParallelism.DeckOptimizerConfiguredThreads.ToString(),
            SaucyParallelism.IsWineHost);

        using var threadSolvers = new ThreadLocal<TriadGameSolver>(currentSolver.CreateWorkerCopy);

        var decks = new List<TriadDeck>();
        var seeds = new List<int>();
        foreach (var deckInfo in slotIterator.GetDecks(0))
        {
            if (deckInfo.IsValid())
            {
                decks.Add(new TriadDeck(deckInfo.Cards));
                seeds.Add(GetRandomSeed(deckInfo.Idx0, deckInfo.Idx1, deckInfo.Idx2, deckInfo.Idx3, deckInfo.Idx4));
            }
        }

        // Rank every deck on a short run, then re-score only the leaders on the full run.
        var quickScores = RunScoringPass(decks, seeds, options, threadSolvers, QuickPassGamesDiv, true);
        var ranked = new List<int>();
        for (var idx = 0; idx < decks.Count; idx++)
        {
            if (quickScores[idx] >= 0)
            {
                ranked.Add(idx);
            }
        }

        ranked.Sort((a, b) => quickScores[b].CompareTo(quickScores[a]));
        var numFinalists = Math.Min(ranked.Count, Math.Max(MinFinalists, ranked.Count * FinalistPct / 100));
        var finalDecks = new List<TriadDeck>();
        var finalSeeds = new List<int>();
        for (var idx = 0; idx < numFinalists; idx++)
        {
            finalDecks.Add(decks[ranked[idx]]);
            finalSeeds.Add(seeds[ranked[idx]]);
        }

        var finalScores = RunScoringPass(finalDecks, finalSeeds, options, threadSolvers, 1, false);
        var bestIdx = -1;
        for (var idx = 0; idx < finalScores.Length; idx++)
        {
            if (finalScores[idx] >= 0 && (bestIdx < 0 || finalScores[idx] > finalScores[bestIdx]))
            {
                bestIdx = idx;
            }
        }

        TriadDeck bestDeck;
        if (bestIdx >= 0)
        {
            bestDeck = finalDecks[bestIdx];
            OnFoundDeck?.Invoke(bestDeck, 1.0f * finalScores[bestIdx] / (numGamesToPlay * 2));
        }
        else
        {
            bestDeck = ranked.Count > 0 ? decks[ranked[0]] : new TriadDeck(PlayerSettingsDB.Get().starterCards);
        }

        Logger.WriteLine($"Deck search: {ranked.Count} decks ranked on {numGamesToPlay / QuickPassGamesDiv} games, top {numFinalists} re-scored on {numGamesToPlay}");

        if (CompareWithFullSearch && !bAbort)
        {
            var twoPassMs = stopwatch.ElapsedMilliseconds;
            var fullScores = RunScoringPass(decks, seeds, options, threadSolvers, 1, false);
            var oldBest = -1;
            for (var idx = 0; idx < fullScores.Length; idx++)
            {
                if (fullScores[idx] >= 0 && (oldBest < 0 || fullScores[idx] > fullScores[oldBest]))
                {
                    oldBest = idx;
                }
            }

            var oldBestRank = ranked.IndexOf(oldBest);
            var newPick = bestIdx >= 0 ? ranked[bestIdx] : -1;
            Logger.WriteLine($"[DeckCompare] two-pass {twoPassMs}ms, full {stopwatch.ElapsedMilliseconds - twoPassMs}ms | " +
                             $"old best #{oldBest} score {(oldBest >= 0 ? fullScores[oldBest] : -1)} quick rank {oldBestRank + 1}/{ranked.Count} | " +
                             $"new pick #{newPick} full score {(newPick >= 0 ? fullScores[newPick] : -1)} | same={oldBest == newPick}");
        }

        stopwatch.Stop();
        Logger.WriteLine($"Building list of decks: {stopwatch.ElapsedMilliseconds}ms, num:{numPossibleDecks}");
        optimizedDeck = bestDeck;
    }

    private const int QuickPassGamesDiv = 10;
    // shortcut: also runs the old full search to compare picks; set false (and remove) once the two-pass picks are confirmed.
    private const bool CompareWithFullSearch = true;
    private const int FinalistPct = 2;
    private const int MinFinalists = 50;

    private int[] RunScoringPass(List<TriadDeck> decks, List<int> seeds, ParallelOptions options, ThreadLocal<TriadGameSolver> threadSolvers,
                                 int numGamesDiv, bool reportProgress)
    {
        var scores = new int[decks.Count];
        Array.Fill(scores, -1);
        var lockOb = new object();
        var bestScore = 0;
        bool canFinishLoop;
        do
        {
            var loopResult = Parallel.For(0, decks.Count, options, (idx, state) =>
            {
                if (IsPaused)
                {
                    state.Break();
                    return;
                }

                if (bAbort)
                {
                    state.Stop();
                    return;
                }

                if (scores[idx] >= 0)
                {
                    return;
                }

                var testScore = GetDeckScore(threadSolvers.Value, decks[idx], seeds[idx], numGamesDiv);
                // A pause or abort cuts GetDeckScore short; a partial score must not count.
                if (IsPaused || bAbort)
                {
                    return;
                }

                scores[idx] = testScore;
                if (!reportProgress)
                {
                    return;
                }

                Interlocked.Increment(ref numTestedDecks);
                if (testScore > bestScore)
                {
                    lock (lockOb)
                    {
                        if (testScore > bestScore)
                        {
                            bestScore = testScore;
                            OnFoundDeck?.Invoke(decks[idx], 1.0f * testScore * numGamesDiv / (numGamesToPlay * 2));
                        }
                    }
                }
            });

            if (IsPaused)
            {
                loopPauseEvent.WaitOne();
            }

            canFinishLoop = bAbort || loopResult.IsCompleted || loopResult.LowestBreakIteration == null;
        }
        while (!canFinishLoop);

        return scores;
    }

    public int GetProgress()
    {
        if (numPossibleDecks > 0)
        {
            var desc = (100 * Interlocked.Read(ref numTestedDecks) / numPossibleDecks).ToString();
            var progressPct = int.Parse(desc);
            return Math.Max(0, Math.Min(100, progressPct));
        }

        return 0;
    }

    public void SetPaused(bool wantsPaused)
    {
        if (wantsPaused && !IsPaused)
        {
            loopPauseEvent.Reset();
            IsPaused = true;
        }
        else if (!wantsPaused && IsPaused)
        {
            IsPaused = false;
            loopPauseEvent.Set();
        }
    }

    public string GetNumTestedDesc() =>
        Interlocked.Read(ref numTestedDecks).ToString("N0", CultureInfo.InvariantCulture);

    public string GetNumPossibleDecksDesc() =>
        numPossibleDecks.ToString("N0", CultureInfo.InvariantCulture);

    public int GetSecondsRemaining(int elapsedMs)
    {
        numMsElapsed += elapsedMs;

        var numTestedDecksSafe = Interlocked.Read(ref numTestedDecks);
        var numTestedPerMs = numTestedDecksSafe / (double)Math.Max(1, numMsElapsed);
        var numMsPerTest = numTestedDecksSafe == 0 ? 1 : numMsElapsed / numTestedDecksSafe;
        var numTestsRemaining = numPossibleDecks - numTestedDecksSafe;

        var numSecRemaining = numTestedPerMs > 0
            ? (long)((numTestsRemaining / numTestedPerMs) / 1000)
            : (numTestsRemaining * numMsPerTest) / 1000;

        return Math.Max(0, (int)Math.Min(int.MaxValue, numSecRemaining));
    }

    public static float GetCardScore(TriadCard card)
    {
        var numberMax = Math.Max(Math.Max(card.Sides[0], card.Sides[1]), Math.Max(card.Sides[2], card.Sides[3]));
        var numberSum = card.Sides[0] + card.Sides[1] + card.Sides[2] + card.Sides[3];
        var numberAvg = numberSum / 4.0f;

        var cardScore =
            ((numberAvg / 10.0f) * optimizerScoreAvgSides) +
            ((numberMax / 10.0f) * optimizerScoreMaxSides) +
            (((int)card.Rarity / (float)ETriadCardRarity.Legendary) * optimizerScoreRarity);

        return cardScore / optimizerMaxScore;
    }

    private struct CardPool
    {
        public TriadCard[][] priorityLists;
        public TriadCard[] commonList;

        public int[] deckSlotTypes;
    }

    private struct CardScoreData : IComparable<CardScoreData>
    {
        public TriadCard card;
        public float score;

        public readonly int CompareTo(CardScoreData other) => -score.CompareTo(other.score);

        public override readonly string ToString() => card.ToShortCodeString() + ", score: " + score;
    }

    private class SlotIterator
    {
        public const int numSlots = 5;
        private readonly bool[] isSlotCommon = new bool[numSlots];
        public TriadCard[][] slotLists = new TriadCard[numSlots][];

        public SlotIterator(CardPool cardPool, List<TriadCard> lockedCards)
        {
            for (var idx = 0; idx < numSlots; idx++)
            {
                slotLists[idx] =
                    (cardPool.deckSlotTypes[idx] == DeckSlotCommon) ? cardPool.commonList :
                    (cardPool.deckSlotTypes[idx] >= 0) ? cardPool.priorityLists[cardPool.deckSlotTypes[idx]] :
                    [lockedCards[idx]];

                isSlotCommon[idx] = (cardPool.deckSlotTypes[idx] == DeckSlotCommon);
            }
        }

        private int FindLoopStart(int SlotIdx, int IdxS0, int IdxS1, int IdxS2, int IdxS3)
        {
            if (!isSlotCommon[SlotIdx]) { return 0; }

            if (SlotIdx >= 4 && isSlotCommon[3]) { return IdxS3 + 1; }
            if (SlotIdx >= 3 && isSlotCommon[2]) { return IdxS2 + 1; }
            if (SlotIdx >= 2 && isSlotCommon[1]) { return IdxS1 + 1; }
            if (SlotIdx >= 1 && isSlotCommon[0]) { return IdxS0 + 1; }

            return 0;
        }

        public IEnumerable<ItemInfo> GetDecks(long skipIdx)
        {
            var skipCounter = skipIdx;
            for (var IdxS0 = 0; IdxS0 < slotLists[0].Length; IdxS0++)
            {
                var startS1 = FindLoopStart(1, IdxS0, -1, -1, -1);
                for (var IdxS1 = startS1; IdxS1 < slotLists[1].Length; IdxS1++)
                {
                    var startS2 = FindLoopStart(2, IdxS0, IdxS1, -1, -1);
                    for (var IdxS2 = startS2; IdxS2 < slotLists[2].Length; IdxS2++)
                    {
                        var startS3 = FindLoopStart(3, IdxS0, IdxS1, IdxS2, -1);
                        for (var IdxS3 = startS3; IdxS3 < slotLists[3].Length; IdxS3++)
                        {
                            var startS4 = FindLoopStart(4, IdxS0, IdxS1, IdxS2, IdxS3);
                            for (var IdxS4 = startS4; IdxS4 < slotLists[4].Length; IdxS4++)
                            {
                                if (skipCounter > 0)
                                {
                                    skipCounter--;
                                    continue;
                                }

                                yield return new(IdxS0, IdxS1, IdxS2, IdxS3, IdxS4, this);
                            }
                        }
                    }
                }
            }
        }

        public struct ItemInfo
        {
            public int Idx0;
            public int Idx1;
            public int Idx2;
            public int Idx3;
            public int Idx4;
            public TriadCard[] Cards;

            public ItemInfo(int idx0, int idx1, int idx2, int idx3, int idx4, SlotIterator iterator)
            {
                Idx0 = idx0;
                Idx1 = idx1;
                Idx2 = idx2;
                Idx3 = idx3;
                Idx4 = idx4;
                Cards = [iterator.slotLists[0][Idx0], iterator.slotLists[1][Idx1], iterator.slotLists[2][Idx2], iterator.slotLists[3][Idx3], iterator.slotLists[4][Idx4]];
            }

            public readonly bool IsValid() =>
                (Cards[0] != Cards[1]) && (Cards[0] != Cards[2]) && (Cards[0] != Cards[3]) && (Cards[0] != Cards[4]) &&
                (Cards[1] != Cards[2]) && (Cards[1] != Cards[3]) && (Cards[1] != Cards[4]) &&
                (Cards[2] != Cards[3]) && (Cards[2] != Cards[4]) &&
                (Cards[3] != Cards[4]);
        }
    }
}
