using Dalamud.Configuration;
using ECommons.Configuration;
using Newtonsoft.Json;
using Saucy.ChocoboRacing;
using Saucy.FinerMiner;
using Saucy.JumboCactpot;
using Saucy.OutOnALimb;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
namespace Saucy;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public const int ConfigVersionBackgroundCpuCores = 1;
    public const int ConfigVersionLanguageCode = 2;
    public const int ConfigVersionBellTrips = 3;
    public const int ConfigVersionRaceRewards = 4;
    public const int ConfigVersionBetweenGatesList = 5;

    public const int GameRecommendedDeckIndex = -2;
    public ObservableCollection<string> EnabledModules = [];

    public bool UseSimmedDeck { get; set; }

    public bool AlwaysBuildOptimizedDeck { get; set; }

    public bool SkipOptimizedDeckForBeatenOrCompletedNpcs { get; set; } = true;

    public bool PauseOptimizedDeckBuildWhileQuestionable { get; set; } = true;

    public bool UseCachedOptimizedDeckIfAvailable { get; set; }
    public bool ShowOptimizerChatSpam { get; set; }

    public Dictionary<int, long> TriadOptimizedDeckBuiltUtcTicksByNpcId { get; set; } = [];

    public int SelectedDeckIndex { get; set; } = -1;

    [JsonIgnore]
    public TriadRunMode TriadRunMode { get; set; } = TriadRunMode.None;

    [JsonIgnore]
    public bool ShowDebugUi { get; set; }

    public int TriadMatchCount { get; set; } = 1;
    public bool TriadWinsOnly { get; set; }
    public int TriadCardTourMatchLimit { get; set; } = 50;
    public bool TriadCupPlayNpcs { get; set; }

    public MgpStopSettings TriadMgpStop { get; set; } = new();

    public bool LogOutAfterTriadRun { get; set; }

    public Stats Stats { get; set; } = new();

    [JsonIgnore]
    public Stats SessionStats { get; set; } = new();

    [JsonIgnore]
    public DateTime SessionStartTime { get; set; } = DateTime.UtcNow;

    public bool PlaySound { get; set; }
    public string SelectedSound { get; set; } = "Moogle";
    public bool OnlyUnobtainedCards { get; set; }
    public bool AutoRegisterTriadCards { get; set; }
    public bool SellSpareTriadCards { get; set; }
    public bool OpenAutomatically { get; set; }

    public LimbConfig LimbConfig { get; set; } = new();

    public MinerConfig MinerConfig { get; set; } = new();

    public GoldSaucerArcadeRunSettings CuffArcadeRun { get; set; } = new();
    public GoldSaucerArcadeRunSettings StrikerArcadeRun { get; set; } = new();
    public GoldSaucerArcadeRunSettings TossArcadeRun { get; set; } = new();
    public GoldSaucerArcadeRunSettings PawArcadeRun { get; set; } = new();

    public GoldSaucerArcadeRunSettings LimbArcadeRun { get; set; } = new();

    public GoldSaucerArcadeRunSettings MinerArcadeRun { get; set; } = new();

    public bool MenuCollapsed { get; set; }

    public ThemeChoice? SelectedTheme { get; set; }

    public bool UseDalamudTheme { get; set; }

    public string Language { get; set; } = string.Empty;

    // Only read to migrate configs saved before Language existed.
    public UiLanguage? UiLanguage { get; set; }

    public bool CollectionUiEnabled { get; set; } = true;

    [JsonProperty("BackgroundWorkCpuCores")]
    public int DeckOptimizerMaxThreads { get; set; }

    public int DeckOptimizerTimeoutMinutes { get; set; } = 2;

    [JsonProperty("CpuUsagePercent")]
    private int LegacyCpuUsagePercent { get; set; } = 100;

    public TriadCollectionSettings TriadCollection { get; set; } = new();

    public GoldSaucerGateSettings GoldSaucerGates { get; set; } = new();

    public int KeyboundBrawlerRequeueDelaySeconds { get; set; }
    public bool KeyboundBrawlerOpenAutomatically { get; set; }
    public bool KeyboundBrawlerStopAtMgcCap { get; set; }
    public bool KeyboundBrawlerPlayXTimes { get; set; }
    public int KeyboundBrawlerMatchCount { get; set; } = 1;
    public int KeyboundBrawlerMinMsPerCharacter { get; set; } = 100;
    public int KeyboundBrawlerMaxMsPerCharacter { get; set; } = 300;

    public JumboCactpotSettings JumboCactpot { get; set; } = new();

    public ChocoboRacingSettings ChocoboRacing { get; set; } = new();

    public Mahjong.MahjongSettings Mahjong { get; set; } = new();

    // Only read to migrate.
    public bool PauseForAutoRetainer { get; set; }

    public int Version { get; set; }

    public bool MigrateToRaceRewards()
    {
        if (Version >= ConfigVersionRaceRewards)
        {
            return false;
        }

        var moved = ChocoboRacing.Roulette == ChocoboRaceRoulette.RandomNpc;
        if (moved)
        {
            ChocoboRacing.Roulette = ChocoboRaceRoulette.Random;
        }

        Version = ConfigVersionRaceRewards;
        Save();
        return moved;
    }

    public void MigrateToBetweenGatesList()
    {
        if (Version >= ConfigVersionBetweenGatesList)
        {
            return;
        }

        if (GoldSaucerGates.BetweenGates != BetweenGatesActivity.Idle)
        {
            GoldSaucerGates.BetweenGatesGames = [new() { Game = GoldSaucerGates.BetweenGates }];
        }

        Version = ConfigVersionBetweenGatesList;
        Save();
    }

    public void MigrateToBellTrips()
    {
        if (Version >= ConfigVersionBellTrips)
        {
            return;
        }

        if (PauseForAutoRetainer)
        {
            CuffArcadeRun.RetainerBellTrips = true;
            LimbArcadeRun.RetainerBellTrips = true;
            MinerArcadeRun.RetainerBellTrips = true;
            PauseForAutoRetainer = false;
        }

        Version = ConfigVersionBellTrips;
        Save();
    }

    public void MigrateToLanguageCode()
    {
        if (Version >= ConfigVersionLanguageCode)
        {
            return;
        }

        Language = UiLanguage switch
        {
            Localization.UiLanguage.English => "en",
            Localization.UiLanguage.ChineseSimplified => "zh",
            _ => string.Empty
        };
        UiLanguage = null;
        Version = ConfigVersionLanguageCode;
        Save();
    }

    public void MigrateToBackgroundCpuCores()
    {
        if (Version < ConfigVersionBackgroundCpuCores)
        {
            if (DeckOptimizerMaxThreads <= 0)
            {
                var pct = Math.Clamp(LegacyCpuUsagePercent, 10, 100);
                DeckOptimizerMaxThreads = pct >= 100
                    ? 0
                    : Math.Max(1, Environment.ProcessorCount * pct / 100);
            }
            else
            {
                DeckOptimizerMaxThreads = ClampDeckOptimizerMaxThreads(DeckOptimizerMaxThreads);
            }

            Version = ConfigVersionBackgroundCpuCores;
        }
        else
        {
            DeckOptimizerMaxThreads = ClampDeckOptimizerMaxThreads(DeckOptimizerMaxThreads);
        }
    }

    public static int ClampDeckOptimizerMaxThreads(int threads) =>
        Math.Clamp(threads, 0, Environment.ProcessorCount);

    public bool IsModuleEnabled(string moduleName) => EnabledModules.Contains(moduleName);

    public void SetModuleEnabled(string moduleName, bool enabled)
    {
        if (enabled)
        {
            if (!EnabledModules.Contains(moduleName))
            {
                EnabledModules.Add(moduleName);
            }
        }
        else
        {
            while (EnabledModules.Remove(moduleName))
            {
            }
        }
    }

    public void UpdateStats(Action<Stats> updateAction)
    {
        updateAction(Stats);
        updateAction(SessionStats);
    }

    public void Save() => EzConfig.Save();
}

public enum BetweenGatesActivity
{
    Idle,
    CuffACur,
    OutOnALimb,
    ChocoboRacing,
    Mahjong,
    FinerMiner,
    MiniCactpot,
    TripleTriad,
    JumboCactpot,
    ChocoboBreeding,
    CrystalTowerStriker,
    MonsterToss,
    MooglesPaw
}

[Serializable]
public class BetweenGatesEntry
{
    public BetweenGatesActivity Game { get; set; }

    public int Goal { get; set; }

    public int RankGoal { get; set; }

    public int TriadId { get; set; }

    public bool UntilAllCards { get; set; }
}

[Serializable]
public class GoldSaucerGateSettings
{
    // Only read to migrate.
    public BetweenGatesActivity BetweenGates { get; set; } = BetweenGatesActivity.CuffACur;

    public List<BetweenGatesEntry> BetweenGatesGames { get; set; } = [];

    public Dictionary<ulong, DateTime> MiniCactpotDoneUntilUtc { get; set; } = [];

    public Dictionary<ulong, DateTime> JumboCactpotDoneUntilUtc { get; set; } = [];

    public bool SliceIsRightAutoMovement { get; set; }

    public bool WindBlowsAutoMovement { get; set; }

    public int TimelineGateFilter { get; set; } = GoldSaucerGateTimeline.AllGateMask;

    public bool TimelineNotifyOnEntry { get; set; }

    public bool TimelineNotifySound { get; set; }

    public bool TimelineQuietInDuty { get; set; }

    public bool RetainerBellTrips { get; set; }

    public bool JoinOpenTournaments { get; set; }

    public bool UseVipCards { get; set; }

    public Dictionary<ulong, long> LastOpenTournamentSlot { get; set; } = [];
}
