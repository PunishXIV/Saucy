using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace Saucy.TripleTriad.GameLogic;

public partial class TriadDeckOptimizer
{
    public delegate void FoundDeckDelegate(TriadDeck deck, float estWinChance);
    private const int DeckSlotCommon = -1;
    private const int DeckSlotLocked = -2;

    private const float optimizerScoreAvgSides = 1.0f;
    private const float optimizerScoreMaxSides = 0.75f;
    private const float optimizerScoreRarity = 0.2f;
    private const float optimizerMaxScore = optimizerScoreAvgSides + optimizerScoreMaxSides + optimizerScoreRarity;

    private readonly ETriadCardRarity commonRarity;
    private readonly bool debugMode;

    private readonly ManualResetEvent loopPauseEvent = new(true);
    private readonly Dictionary<ETriadCardRarity, int> maxSlotsPerRarity;
    private readonly int numCommonPctToDropPerPriSlot;
    private readonly int numCommonToBuild;

    private readonly int numGamesToPlay;
    private readonly int numPriorityToBuild;
    private volatile bool bAbort;
    private CardPool currentPool;
    private TriadGameSolver currentSolver = null!;
    private bool isOrderImportant;
    private bool hasRandomRules;

    public volatile bool IsPaused;

    private TriadDeck[] redDecks = [];
    private long numMsElapsed;
    private long numPossibleDecks;
    private long numTestedDecks;
    public TriadDeck? optimizedDeck;

    public TriadDeckOptimizer()
    {
        numGamesToPlay = 2000;
        numPriorityToBuild = 10;
        numCommonToBuild = 20;
        numCommonPctToDropPerPriSlot = 10;

        maxSlotsPerRarity = new()
        {
            {
                ETriadCardRarity.Legendary, 1
            },
            {
                ETriadCardRarity.Epic, 2
            }
        };
        commonRarity = ETriadCardRarity.Rare;

        debugMode = false;
        bAbort = false;
#if DEBUG
        debugMode = true;
#endif
    }

    public event FoundDeckDelegate? OnFoundDeck;

    public void Initialize(TriadNpc npc, TriadGameModifier[] regionMods, List<TriadCard?> lockedCards, TriadDeck[]? opponentDecks = null)
    {
        redDecks = opponentDecks is { Length: > 0 } ? opponentDecks
            : npc?.Deck != null ? [new TriadDeck(npc.Deck.knownCards, npc.Deck.unknownCardPool)]
            : [];
        numPossibleDecks = 1;
        numTestedDecks = 0;
        numMsElapsed = 0;

        var playerDB = PlayerSettingsDB.Get();

        currentSolver = new(new TriadGameAgentRandom(null, 0));
        TriadNpcSimulationRules.InitializeSimulation(currentSolver, npc, regionMods);

        hasRandomRules = opponentDecks is { Length: > 0 } &&
                         currentSolver.simulation.modifiers.Exists(static mod => mod is TriadGameModifierRoulette roulette && roulette.GetResolvedRule() == null);
        isOrderImportant = false;
        foreach (var mod in currentSolver.simulation.modifiers)
        {
            isOrderImportant = isOrderImportant || mod.IsDeckOrderImportant();
        }

        var foundCards = FindCardPool(playerDB.ownedCards, currentSolver.simulation.modifiers, lockedCards);
        if (foundCards)
        {
            UpdatePossibleDeckCount();
        }
    }

    public static int FindBestDeck(IReadOnlyList<TriadDeck> decks, List<TriadGameModifier> mods, TriadDeck[] opponentDecks)
    {
        var scorer = new TriadDeckOptimizer { redDecks = opponentDecks };
        var solver = new TriadGameSolver(new TriadGameAgentRandom(null, 0));
        solver.InitializeSimulation(mods);
        var bestIdx = 0;
        var bestScore = -1;
        for (var idx = 0; idx < decks.Count; idx++)
        {
            var score = scorer.GetDeckScore(solver, decks[idx], 0, 1);
            if (score > bestScore)
            {
                bestScore = score;
                bestIdx = idx;
            }
        }

        return bestIdx;
    }

    public Task Process(List<TriadCard?> lockedCards)
    {
        numTestedDecks = 0;
        bAbort = false;

        return Task.Run(() => { FindDecksScored(lockedCards); });
    }

    private static TriadDeck CreateStrongestDeck(IEnumerable<TriadCard> ownedCards)
    {
        var hand = new List<TriadCard>();
        foreach (var card in ownedCards.Where(static card => card != null && card.IsValid()).OrderByDescending(GetCardScore))
        {
            if ((card.Rarity == ETriadCardRarity.Legendary && hand.Exists(static other => other.Rarity == ETriadCardRarity.Legendary)) ||
                (card.Rarity >= ETriadCardRarity.Epic && hand.Count(static other => other.Rarity >= ETriadCardRarity.Epic) >= 2))
            {
                continue;
            }

            hand.Add(card);
            if (hand.Count == SlotIterator.numSlots)
            {
                return new(hand);
            }
        }

        return new(PlayerSettingsDB.Get().starterCards);
    }

    public void AbortProcess()
    {
        bAbort = true;
        loopPauseEvent.Set();
    }

    public bool IsAborted() => bAbort;

    public void GuessDeck(List<TriadCard?> lockedCards)
    {
        if (currentPool.commonList == null && currentPool.priorityLists == null)
        {
            Logger.WriteLine("Skip deck building, everything was locked");

            optimizedDeck = new(lockedCards!);
        }
        else
        {
            var slotIterator = new SlotIterator(currentPool, lockedCards);
            optimizedDeck = null;

            long skipCounter = 0;
            var randomSkipRange = numPossibleDecks / 100;
            if (randomSkipRange > 0)
            {
                var rand = new Random();
                skipCounter = rand.Next((int)randomSkipRange);

                Logger.WriteLine("GuessDeck: {0} / {1}", skipCounter, randomSkipRange);
            }

            var deckList = slotIterator.GetDecks(skipCounter);
            foreach (var deckInfo in deckList)
            {
                if (deckInfo.IsValid())
                {
                    optimizedDeck = new(deckInfo.Cards);
                    break;
                }
            }

            optimizedDeck ??= new(PlayerSettingsDB.Get().starterCards);
        }
    }

    private void UpdatePossibleDeckCount()
    {
        numPossibleDecks = 1;

        var numCommonSlots = 0;
        for (var idx = 0; idx < currentPool.deckSlotTypes.Length; idx++)
        {
            var slotType = currentPool.deckSlotTypes[idx];
            if (slotType == DeckSlotCommon)
            {
                numCommonSlots++;
            }
            else if (slotType >= 0)
            {
                numPossibleDecks *= currentPool.priorityLists[slotType].Length;
            }
        }

        if (numCommonSlots > 0)
        {
            var FactNumCommon = 1;
            for (var Idx = 0; Idx < numCommonSlots; Idx++)
            {
                numPossibleDecks *= (currentPool.commonList.Length - Idx);
                FactNumCommon *= (Idx + 1);
            }

            numPossibleDecks /= FactNumCommon;
        }
    }

    private int GetRandomSeed(int Idx0, int Idx1, int Idx2, int Idx3, int Idx4)
    {
        var Hash = 13;
        Hash = (Hash * 37) + Idx0;
        Hash = (Hash * 37) + Idx1;
        Hash = (Hash * 37) + Idx2;
        Hash = (Hash * 37) + Idx3;
        Hash = (Hash * 37) + Idx4;

        return Hash;
    }

    private int GetDeckScore(TriadGameSolver solver, TriadDeck testDeck, int randomSeed, int numGamesDiv)
    {
        if (redDecks.Length == 0)
        {
            return 0;
        }

        var agentRandom = new TriadGameAgentRandom(solver, randomSeed);
        var deckScore = 0;
        var maxGames = (numGamesToPlay / numGamesDiv) / 2;

        for (var idxGame = 0; idxGame < maxGames; idxGame++)
        {
            if (bAbort || IsPaused)
            {
                break;
            }

            var gameStateR = solver.StartSimulation(testDeck, redDecks[idxGame % redDecks.Length], ETriadGameState.InProgressRed);
            solver.RunSimulation(gameStateR, agentRandom, agentRandom);
            deckScore += gameStateR.state == ETriadGameState.BlueWins ? 2 :
                gameStateR.state == ETriadGameState.BlueDraw ? 1 : 0;

            if (bAbort || IsPaused)
            {
                break;
            }

            var gameStateB = solver.StartSimulation(testDeck, redDecks[idxGame % redDecks.Length], ETriadGameState.InProgressBlue);
            solver.RunSimulation(gameStateB, agentRandom, agentRandom);
            deckScore += gameStateB.state == ETriadGameState.BlueWins ? 2 :
                gameStateB.state == ETriadGameState.BlueDraw ? 1 : 0;
        }

        return deckScore;
    }
}
