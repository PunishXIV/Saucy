using Dalamud.Plugin;
using ECommons;
using ECommons.Configuration;
using ECommons.SimpleGui;
using NAudio.Wave;
using PunishLib;
using Saucy.FinerMiner;
using Saucy.Framework;
using Saucy.IPC;
using Saucy.KeyboundBrawler;
using Saucy.OutOnALimb;
using Saucy.Resources.Chat;
using Saucy.Resources.Core;
using System;
using System.Collections.Specialized;
using System.Threading;
using System.Threading.Tasks;
using Module = ECommons.Module;

namespace Saucy;

public sealed partial class Saucy(IDalamudPluginInterface pluginInterface) : IAsyncDalamudPlugin
{
    private const string commandName = "/saucy";
    public static Saucy P = null!;

    public static TriadSession TriadRun = new();

    public static UIReaderTriadGame uiReaderGame = null!;
    public static UIReaderTriadPrep uiReaderPrep = null!;
    public static UIReaderTriadResults uiReaderMatchResults = null!;
    public static UIReaderScheduler uiReaderScheduler = null!;
    public static UIReaderGamesResults uiReaderGamesResults = null!;
    public static GameDataLoader dataLoader = null!;
    public static ModuleManager ModuleManager = null!;

    private readonly object _lockObj = new();
    private readonly PluginUI _pluginUi = new();
    private bool _autoOpenedForTriadFlow;
    private bool _autoOpenedForKeyboundFlow;
    private Mp3FileReader? _currentReader;
    private WaveOutEvent? _currentWaveOut;
    private bool _ecommonsReady;
    private bool _initialized;
    private TriadCollectionHost? _triadCollectionHost;

    public LimbManager LimbManager = null!;
    public MinerManager MinerManager = null!;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Initialize();
        await dataLoader.StartAsyncWork(cancellationToken).ConfigureAwait(false);
    }

    private void RegisterCommand() =>
        Svc.Commands.AddHandler(commandName, new(OnCommand)
        {
            HelpMessage = string.Join(
                '\n',
                CoreStrings.OpensTheSaucyMenu,
                CoreStrings.SaucyStopStopAllNavigationAndAutomation,
                CoreStrings.SaucyTtGoEnableTripleTriadAutomation,
                CoreStrings.SaucyTtStopStopTripleTriadAutomation,
                CoreStrings.SaucyTtPlayNFixedMatchCount,
                CoreStrings.SaucyTtCardsAnyStopAfterFirstCardDrop,
                CoreStrings.SaucyTtCardsAllFarmAllNPCCardsOnce,
                CoreStrings.SaucyJumboGoTravelToTheCactpotCashier,
                CoreStrings.SaucyBrawlerGoTravelToTheKeyboundBrawlerEntryNPC,
                CoreStrings.SaucyDToggleDebugPanels)
        });

    internal static void RefreshCommandHelp()
    {
        if (P is null)
        {
            return;
        }

        Svc.Commands.RemoveHandler(commandName);
        P.RegisterCommand();
    }

    private void Initialize()
    {
        ECommonsMain.Init(pluginInterface, this, Module.DalamudReflector);
        _ecommonsReady = true;
        PunishLibMain.Init(pluginInterface, "Saucy", new AboutPlugin());
        EzConfig.Migrate<Configuration>();
        C = EzConfig.Init<Configuration>();
        C.MigrateToBackgroundCpuCores();
        C.MigrateToLanguageCode();
        C.MigrateToBellTrips();
        var movedToRaceRewards = C.MigrateToRaceRewards();
        C.MigrateToBetweenGatesList();
        C.SetModuleEnabled(ModuleNames.Mahjong, false);
        if (C.ChocoboRacing.StartedByBreedingRun || C.ChocoboRacing.StartedByGateRunner)
        {
            C.ChocoboRacing.StartedByBreedingRun = false;
            C.ChocoboRacing.StartedByGateRunner = false;
            C.ChocoboRacing.RankGoal = 0;
            C.SetModuleEnabled(ModuleNames.ChocoboRacing, false);
        }

        Resources.Localization.Init();
        Theme.SetPunishLook(SaucyLook.Look);
        Theme.LoadTitleFont(Svc.PluginInterface.UiBuilder);
        Theme.Choice = C.SelectedTheme ?? (C.UseDalamudTheme ? ThemeChoice.Dalamud : ThemeChoice.Punish);
        if (movedToRaceRewards)
        {
            if (Svc.ClientState.IsLoggedIn)
            {
                AnnounceRaceRewards();
            }
            else
            {
                Svc.ClientState.Login += AnnounceRaceRewards;
            }
        }

        TriadRunSession.ModuleEnabled = false;
        TriadCardFarmSession.DeactivateSession(clearProgress: true);
        TriadRunSession.ResetRunModeForPluginLoad();
        SwitchOffArcadeMachines();
        C.Save();
        PrepareTriadSessionForPluginLoad();
#if DEBUG
        if (!TriadRulesSelfCheck.Passes())
        {
            Svc.Log.Error("Triple Triad rules self-check failed");
        }

        if (!ChocoboBreeding.ChocoboBreedingPlan.SelfCheck())
        {
            Svc.Log.Error("Chocobo breeding self-check failed");
        }
#endif
        P = this;
        foreach (var machine in GoldSaucerArcadeMachineHelper.All)
        {
            ArcadeMachineSession.WireCompleteShutdown(machine, isFinished => DisableArcadeModule(machine, isFinished));
        }

        EzConfigGui.Init(_pluginUi);
        Svc.PluginInterface.UiBuilder.OpenMainUi += EzConfigGui.Open;

        RegisterCommand();

        dataLoader = new();

        TriadRun.profileGS = new();

        uiReaderGame = new();
        uiReaderGame.OnUIStateChanged += TriadRun.UpdateGame;

        uiReaderPrep = new()
        {
            shouldScanDeckData = (TriadRun.profileGS == null) || TriadRun.profileGS.HasErrors
        };
        uiReaderPrep.OnUIStateChanged += TriadRun.UpdateDecks;
        uiReaderPrep.OnMatchRequestChanged += OnTriadPrepUiChanged;
        uiReaderPrep.OnDeckSelectionChanged += OnTriadPrepUiChanged;

        uiReaderMatchResults = new();
        uiReaderMatchResults.OnUpdated += CheckResults;

        uiReaderGamesResults = new();
        uiReaderGamesResults.OnCuffUpdated += CheckCuffResults;
        uiReaderGamesResults.OnLimbUpdated += CheckLimbResults;
        uiReaderGamesResults.OnMinerUpdated += CheckMinerResults;
        uiReaderGamesResults.OnMachineUpdated += CheckMachineResults;

        uiReaderScheduler = new(Svc.GameGui);
        uiReaderScheduler.AddObservedAddon(uiReaderGame);
        uiReaderScheduler.AddObservedAddon(uiReaderPrep.uiReaderMatchRequest);
        uiReaderScheduler.AddObservedAddon(uiReaderPrep.uiReaderDeckSelect);
        uiReaderScheduler.AddObservedAddon(uiReaderMatchResults);
        uiReaderScheduler.AddObservedAddon(uiReaderGamesResults);

        LimbManager = new(C.LimbConfig);
        MinerManager = new(C.MinerConfig);
        ModuleManager = new();
        C.EnabledModules.CollectionChanged += OnChange;

        _triadCollectionHost = new(pluginInterface);

        SubscriptionManager.Subscribe();
        Svc.Framework.Update += RunBot;
#if DEBUG
        TriadTournamentLogger.Enable();
#endif
        _initialized = true;
    }

    public string Name => "Saucy";
    public static Configuration C { get; private set; } = null!;

    public ValueTask DisposeAsync()
    {
        if (_initialized)
        {
            Svc.Commands.RemoveHandler(commandName);
            Svc.PluginInterface.UiBuilder.OpenMainUi -= EzConfigGui.Open;
            Resources.Localization.Dispose();
            Svc.ClientState.Login -= AnnounceRaceRewards;
            Svc.Framework.Update -= RunBot;
            ChocoboBreeding.BreedingRun.Stop();
            GoldSaucerGateRunner.Stop();
            TriadBattlehallCup.Stop();
            TriadCardTour.Stop();
            TriadCupPrize.Stop();
            TriadSpareCards.Stop();
            Verminion.VerminionRun.Stop();
            ChocoboBreeding.StableErrand.Stop();
            PrepareTriadSessionForPluginUnload();
            _triadCollectionHost?.Dispose();
            YesAlready.ResumeIfPausedBySaucy();
            if (travelCommandRoute is { IsCompleted: false })
            {
                MappingTheRealm.Stop();
            }

            SubscriptionManager.DisposeAll();
            TriadMapNavigation.CancelActiveNavigation();
            _triadCollectionHost = null;
            lock (_lockObj) { DisposeAudio(); }
            ModuleManager.Dispose();
            Verminion.VerminionCommandLogger.Disable();
            GateDirectorLogger.Disable();
#if DEBUG
            TriadTournamentLogger.Disable();
#endif
        }

        if (_ecommonsReady)
        {
            ECommonsMain.Dispose();
        }

        P = null!;
        return ValueTask.CompletedTask;
    }

    private void OnChange(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var m in ModuleManager.Modules)
        {
            if (C.EnabledModules.Contains(m.InternalName) && !m.IsEnabled)
            {
                m.EnableInternal();
            }

            if (!C.EnabledModules.Contains(m.InternalName) && m.IsEnabled)
            {
                m.DisableInternal();
            }
        }
    }

    private static void AnnounceRaceRewards()
    {
        Svc.ClientState.Login -= AnnounceRaceRewards;
        Svc.Chat.Print(ChatStrings.ChocoboRacingNowRunsRacesWithRewards);
    }

    private static Task? travelCommandRoute;

    private static void SwitchOffArcadeMachines()
    {
        foreach (var machine in GoldSaucerArcadeMachineHelper.All)
        {
            C.SetModuleEnabled(GoldSaucerArcadeMachineHelper.GetModuleName(machine), false);
        }
    }

    internal static void StopEverything()
    {
        ChocoboBreeding.BreedingRun.Stop();
        GoldSaucerGateRunner.Stop();
        TriadBattlehallCup.Stop();
        TriadCardTour.Stop();
        TriadCupPrize.Stop();
        TriadSpareCards.Stop();
        Verminion.VerminionRun.Stop();
        ChocoboBreeding.StableErrand.Stop();
        RetainerBellTrip.Stop();
        JumboCactpot.JumboCactpotBrokerPath.CancelCashierTalk();
        if (travelCommandRoute is { IsCompleted: false })
        {
            MappingTheRealm.Stop();
        }

        TriadRunSession.StopAllAutomation(announce: false);
        SwitchOffArcadeMachines();
        KeyboundBrawlerAutomation.KeyboundBrawlerAutoQueue = false;
        C.SetModuleEnabled(ModuleNames.ChocoboRacing, false);
        C.SetModuleEnabled(ModuleNames.Mahjong, false);
        C.Save();
        Svc.Chat.Print(ChatStrings.StoppedAllNavigationAndAutomation);
    }

    private void OnCommand(string command, string arguments)
    {
        if (arguments.Length == 0)
        {
            EzConfigGui.Toggle();
            return;
        }

        var args = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (args.Length >= 1 && args[0].Equals("stop", StringComparison.OrdinalIgnoreCase))
        {
            StopEverything();
            return;
        }

        if (args.Length >= 1 && args[0].Equals("d", StringComparison.OrdinalIgnoreCase))
        {
            _pluginUi.ToggleDebug();
            if (C.ShowDebugUi)
            {
                EzConfigGui.Open();
            }

            return;
        }

        if (args.Length >= 2 && args[1].Equals("go", StringComparison.OrdinalIgnoreCase) &&
            (args[0].Equals("jumbo", StringComparison.OrdinalIgnoreCase) || args[0].Equals("brawler", StringComparison.OrdinalIgnoreCase)))
        {
            if (!MappingTheRealm.IsInstalled)
            {
                Svc.Chat.PrintError(ChatStrings.TravelNeedsMappingTheRealm);
                return;
            }

            if (MappingTheRealm.IsPathing())
            {
                Svc.Chat.PrintError(ChatStrings.MappingTheRealmIsBusyTryAgainInAMoment);
                return;
            }

            var jumbo = args[0].Equals("jumbo", StringComparison.OrdinalIgnoreCase);
            travelCommandRoute = jumbo ? JumboCactpot.JumboCactpotBrokerPath.TravelToCashier() : KeyboundBrawlerAutomation.TravelToEntryNpc();
            Svc.Chat.Print(jumbo ? ChatStrings.TravellingToTheCactpotCashier : ChatStrings.TravellingToTheKeyboundBrawlerEntryNPC);
            return;
        }

        if (args[0].Equals("tt", StringComparison.OrdinalIgnoreCase) && args.Length >= 2)
        {
            var subCommand = args[1];

            if (subCommand.Equals("go", StringComparison.OrdinalIgnoreCase))
            {
                TriadRunSession.ModuleEnabled = true;
                TriadRunSession.BeginAutomationSession();
                Svc.Chat.Print(ChatStrings.TripleTriadAutomationEnabled);
                return;
            }

            if (subCommand.Equals("stop", StringComparison.OrdinalIgnoreCase))
            {
                TriadRunSession.StopAllAutomation();
                return;
            }

            if (subCommand.Equals("play", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length >= 3 && int.TryParse(args[2], out var val) && val > 0)
                {
                    TriadRunSession.ApplyRunMode(TriadRunMode.PlayXTimes, matchCount: val);
                    Svc.Chat.Print(Loc.Format(ChatStrings.FixedMatchCountEnabledXMatches, val));
                }
                else
                {
                    Svc.Chat.Print(ChatStrings.UsageSaucyTtPlayNumberOfMatches);
                }

                return;
            }

            if (subCommand.Equals("cards", StringComparison.OrdinalIgnoreCase) && args.Length >= 3)
            {
                if (args[2].Equals("any", StringComparison.OrdinalIgnoreCase))
                {
                    TriadRunSession.ApplyRunMode(TriadRunMode.PlayUntilAnyCard);
                    Svc.Chat.Print(ChatStrings.StoppingAfterTheFirstCardDrop);
                    return;
                }

                if (args[2].Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    TriadRunSession.ApplyRunMode(TriadRunMode.PlayUntilAllCards);
                    Svc.Chat.Print(ChatStrings.FarmingAllNPCCardsOnce);
                    return;
                }
            }
        }

        Svc.Chat.Print(ChatStrings.UnknownCommandAvailableSaucySaucyStopSaucyDSaucyTtGoStopPlay);
    }

    private static void PrepareTriadSessionForPluginLoad()
    {
        TriadDeckOptimizerJobs.CancelActive(userCancelled: true);
        SaucyParallelism.ResetEvalConcurrency();
        TriadRun = new();
        TriadRun.DebugScreenMemory.ResetSolver();
    }

    private static void PrepareTriadSessionForPluginUnload()
    {
        TriadRunSession.StopAllAutomation(announce: false);
        DetachTriadUiReaders();
        TriadRun.InvalidatePendingMoveCalc();
        SaucyParallelism.ResetEvalConcurrency();
    }

    private static void DetachTriadUiReaders()
    {
        uiReaderGame.OnUIStateChanged -= TriadRun.UpdateGame;

        uiReaderPrep.OnUIStateChanged -= TriadRun.UpdateDecks;
        uiReaderPrep.OnMatchRequestChanged = null;
        uiReaderPrep.OnDeckSelectionChanged = null;

        uiReaderMatchResults.OnUpdated = null;

        uiReaderGamesResults.OnCuffUpdated = null;
        uiReaderGamesResults.OnLimbUpdated = null;
        uiReaderGamesResults.OnMinerUpdated = null;
        uiReaderGamesResults.OnMachineUpdated = null;
    }
}
