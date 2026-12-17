using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Saucy.Resources.Core;
using Saucy.Resources.Games;
using Saucy.Resources.Triad;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
namespace Saucy.TripleTriad;

internal static class TriadSettingsUi
{
    private static int DraftMatchCount = 1;

    public static void SetEnabled(bool enabled)
    {
        if (enabled && !TriadBattleHall.IsMatchedTerritory(Svc.ClientState.TerritoryType) &&
            !TriadUiState.IsAutomationFlowActive() && !TriadNpcProximity.IsRelevantTriadNpcNearby())
        {
            DuoLog.Warning(TriadNpcProximity.DescribeNoNpcNearby());
            return;
        }

        if (!enabled)
        {
            TriadCardTour.Stop();
            TriadBattlehallCup.Stop();
        }

        TriadRunSession.ModuleEnabled = enabled;
        if (enabled)
        {
            GoldSaucerArcadeMachineHelper.DisableConflictingModules();
            TriadRunSession.BeginAutomationSession();
            TriadCardFarmSession.SyncDisplay(TriadRunTarget.Resolve());
            TriadAutomator.RunModule();
        }
        else
        {
            TriadCardFarmSession.DeactivateSession(clearProgress: true);
        }
    }

    public static void DrawPlay()
    {
        DraftMatchCount = Math.Max(1, C.TriadMatchCount);

        SaucyTheme.DrawCard(TriadStrings.RunMode, null, DrawRunModeBody);
        SaucyTheme.DrawCard(GamesStrings.CardTour, null, DrawCardTourBody);
        SaucyTheme.DrawCard(GamesStrings.OpenTournament, null, DrawTournamentBody);
        SaucyTheme.DrawCard(GamesStrings.BattlehallCup, null, DrawBattlehallCupBody);
        SaucyTheme.DrawCard(GamesStrings.Options, null, DrawOptionsBody);
        SaucyTheme.DrawCard(TriadStrings.Notifications, null, DrawNotificationsBody);
        SaucyTheme.DrawCard(TriadStrings.Dependencies, TriadStrings.OptionalIntegrations, DrawDependencies);
    }

    public static void DrawDeck()
    {
        SaucyTheme.DrawCard(TriadStrings.Deck, null, DrawDeckBody);
        SaucyTheme.DrawCard(CoreStrings.Cache, null, TriadCacheSettingsUi.Draw);
    }

    private static void DrawTournamentBody()
    {
        ImGui.TextWrapped(GamesStrings.TournamentsNonstopHelp);
        var isRunning = GoldSaucerGateRunner.PlaysTournamentsOnly;
        ImGui.TextDisabled(isRunning ? GoldSaucerGateRunner.Status : TriadOpenTournament.SignUpStatus);
        if (!ImGui.Button(isRunning ? GamesStrings.Stop : GamesStrings.PlayTournaments))
        {
            return;
        }

        if (isRunning)
        {
            GoldSaucerGateRunner.Stop();
        }
        else
        {
            GoldSaucerGateRunner.Start(onlyTournaments: true);
        }
    }

    private static void DrawCardTourBody()
    {
        ImGui.TextWrapped(GamesStrings.CardTourHelp);
        var isRunning = TriadCardTour.IsRunning;
        if (isRunning)
        {
            ImGui.TextDisabled(TriadCardTour.Status);
            ImGui.TextDisabled(TriadCardTour.Progress);
        }

        ImGui.Text(GamesStrings.MatchesPerNPCWithoutANewCard);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(GoldSaucerRunSettingsUi.CompactCountInputWidth * ImGuiHelpers.GlobalScale);
        var limit = C.TriadCardTourMatchLimit;
        if (ImGui.InputInt("###CardTourMatchLimit", ref limit))
        {
            C.TriadCardTourMatchLimit = Math.Clamp(limit, TriadCardTour.MinMatchLimit, TriadCardTour.MaxMatchLimit);
            C.Save();
        }

        if (!ImGui.Button($"{(isRunning ? GamesStrings.Stop : GamesStrings.StartTheTour)}###CardTour"))
        {
            return;
        }

        if (isRunning)
        {
            TriadCardTour.Stop();
        }
        else
        {
            TriadCardTour.Start();
        }
    }

    private static void DrawBattlehallCupBody()
    {
        ImGui.TextWrapped(GamesStrings.BattlehallCupHelp);
        var isRunning = TriadBattlehallCup.IsRunning;
        if (isRunning)
        {
            ImGui.TextDisabled(TriadBattlehallCup.Status);
            ImGui.TextDisabled(TriadBattlehallCup.Progress);
        }

        var playNpcs = C.TriadCupPlayNpcs;
        if (ImGui.Checkbox($"{GamesStrings.PlayNPCsWhileWaiting}###CupPlayNpcs", ref playNpcs))
        {
            C.TriadCupPlayNpcs = playNpcs;
            C.Save();
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(GamesStrings.PlayNPCsWhileWaitingHelp);

        if (ImGui.Button($"{(isRunning ? GamesStrings.Stop : GamesStrings.PlayTheCup)}###BattlehallCup"))
        {
            if (isRunning)
            {
                TriadBattlehallCup.Stop();
            }
            else
            {
                TriadBattlehallCup.Start();
            }
        }

        if (isRunning)
        {
            return;
        }

        ImGui.SameLine();
        if (ImGui.Button($"{(TriadCupPrize.IsRunning ? GamesStrings.Stop : GamesStrings.CollectThePrize)}###CupPrize"))
        {
            if (TriadCupPrize.IsRunning)
            {
                TriadCupPrize.Stop();
            }
            else
            {
                TriadCupPrize.Start();
            }
        }
    }

    private static void DrawOptionsBody()
    {
        var autoOpen = C.OpenAutomatically;
        if (ImGui.Checkbox(TriadStrings.OpenWindowWhenChallengingAnNPC, ref autoOpen))
        {
            C.OpenAutomatically = autoOpen;
            C.Save();
        }

        var collectionUi = C.CollectionUiEnabled;
        if (ImGui.Checkbox(TriadStrings.GoldSaucerCardSearchPanels, ref collectionUi))
        {
            C.CollectionUiEnabled = collectionUi;
            C.Save();
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(
            TriadStrings.ShowsASearchableCardListBesideTheGoldSaucerCardUIIncludingEd);

        var autoRegister = C.AutoRegisterTriadCards;
        if (ImGui.Checkbox("Register won cards automatically", ref autoRegister))
        {
            C.AutoRegisterTriadCards = autoRegister;
            C.Save();
        }
        ImGui.SameLine();
        ImGuiComponents.HelpMarker(
            "Uses Triple Triad card items in your inventory that aren't in your collection yet, once triad automation is idle.");

        if (!C.ShowDebugUi)
        {
            return;
        }

        var sellSpare = C.SellSpareTriadCards;
        if (ImGui.Checkbox(TriadStrings.OpenCardPacksAndSellSpareCards, ref sellSpare))
        {
            C.SellSpareTriadCards = sellSpare;
            C.Save();
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(TriadStrings.OpenCardPacksAndSellSpareCardsHelp);
        if (sellSpare)
        {
            using var indent = ImRaii.PushIndent();
            using var disabled = ImRaii.Disabled(TriadSpareCards.IsRunning);
            if (ImGui.Button(TriadStrings.SellSpareCardsNow))
            {
                TriadSpareCards.StartFromButton();
            }
        }
    }

    private static void DrawDeckOptimizerSettings()
    {
        using var indent = ImRaii.PushIndent();
        var showOptimizerChatSpam = C.ShowOptimizerChatSpam;
        if (ImGui.Checkbox(TriadStrings.ShowDeckAutomationMessagesInChat, ref showOptimizerChatSpam))
        {
            C.ShowOptimizerChatSpam = showOptimizerChatSpam;
            C.Save();
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(
            TriadStrings.ShowsSaucyDeckOptimizerDeckSelectionAndProfileWriteMessagesI);

        DrawDeckOptimizerMaxThreadsSlider();
        DrawDeckOptimizerTimeoutSlider();

        var skipBeatenOrCompleted = C.SkipOptimizedDeckForBeatenOrCompletedNpcs;
        if (ImGui.Checkbox(TriadStrings.SkipBeatenOrCompletedNPCs, ref skipBeatenOrCompleted))
        {
            C.SkipOptimizedDeckForBeatenOrCompletedNpcs = skipBeatenOrCompleted;
            C.Save();
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(
            TriadStrings.DonTStartABackgroundDeckBuildWhenYouTargetAnNPCYouVeAlreadyB);

        var pauseForQuestionable = C.PauseOptimizedDeckBuildWhileQuestionable;
        if (ImGui.Checkbox(TriadStrings.PauseWhileQuestionableIsRunning, ref pauseForQuestionable))
        {
            C.PauseOptimizedDeckBuildWhileQuestionable = pauseForQuestionable;
            C.Save();
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(
            TriadStrings.PausesBackgroundDeckBuildsWhileQuestionableQstIsQuestingMatc);

        DrawDeckOptimizerStatus();
    }

    private static void DrawDeckOptimizerMaxThreadsSlider()
    {
        var threads = Configuration.ClampDeckOptimizerMaxThreads(C.DeckOptimizerMaxThreads);
        var maxCores = Environment.ProcessorCount;
        ImGui.SetNextItemWidth(220f * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderInt(TriadStrings.OptimizerThreads0All, ref threads, 0, maxCores, threads == 0 ? Loc.Printf(TriadStrings.All) : "%d"))
        {
            C.DeckOptimizerMaxThreads = Configuration.ClampDeckOptimizerMaxThreads(threads);
            C.Save();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                Loc.Format(TriadStrings.UsesXOfXLogicalCoresForParallelDeckTests, SaucyParallelism.DeckOptimizerThreads, maxCores));
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(
            TriadStrings.ParallelThreadsWhileBuildingAnOptimizedDeck0AllCores +
            (SaucyParallelism.IsWineHost
                ? "\n\n" + TriadStrings.LinuxWineXLCoreSteamDeckDeckBuildsAreCappedToHalfYourLogical
                : ""));
    }

    private static void DrawDeckOptimizerTimeoutSlider()
    {
        var timeout = Math.Clamp(C.DeckOptimizerTimeoutMinutes, 1, 15);
        ImGui.SetNextItemWidth(220f * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderInt(TriadStrings.OptimizerTimeoutMin, ref timeout, 1, 15, "%d " + Loc.Printf(TriadStrings.Min)))
        {
            C.DeckOptimizerTimeoutMinutes = Math.Clamp(timeout, 1, 15);
            C.Save();
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(
            TriadStrings.CancelsABackgroundDeckBuildAfterThisLongIfTheBuildIsNotFinis);
    }

    private static void DrawDeckBody()
    {
        if (TriadRun.profileGS?.GetPlayerDecks() is not { } profileDecks || profileDecks.Count() == 0)
        {
            ImGui.TextWrapped(TriadStrings.ChallengeAnNPCOnceToLoadYourProfileDecksHere);
            return;
        }

        var useAutoDeck = C.UseSimmedDeck;
        if (ImGui.Checkbox(TriadStrings.AutoPickBestDeck, ref useAutoDeck))
        {
            C.UseSimmedDeck = useAutoDeck;
            C.Save();
            if (!useAutoDeck)
            {
                TriadRun.ResetDeckOptimizerState();
            }
        }

        var targetedNpc = TriadTargetNpc.FromWorldTarget();
        var autoPickNpc = targetedNpc ?? TriadRun.preGameNpc;
        if (C.UseSimmedDeck && autoPickNpc != null)
        {
            var autoPickSummary = TriadRun.GetAutoPickDeckSummary(autoPickNpc);
            if (!string.IsNullOrEmpty(autoPickSummary))
            {
                ImGui.SameLine();
                ImGui.TextDisabled(autoPickSummary);
            }
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(
            TriadStrings.PicksADeckAtDeckSelectDefaultHighestOpeningWinAmongYourProfi);

        if (C.UseSimmedDeck)
        {
            using var indent = ImRaii.PushIndent();

            if (autoPickNpc != null)
            {
                TriadRun.RefreshPrepRulesFromLive();
                TriadRun.EnsurePreviewEvalForNpc(autoPickNpc);
                if (TriadRun.ShouldBuildOptimizedDeck())
                {
                    TriadRun.EnsureOptimizedDeckPreviewEval(autoPickNpc);
                }
            }

            if (C.AlwaysBuildOptimizedDeck && C.UseCachedOptimizedDeckIfAvailable)
            {
                C.UseCachedOptimizedDeckIfAvailable = false;
                C.Save();
            }

            var useCachedDeck = C.UseCachedOptimizedDeckIfAvailable;
            if (ImGui.Checkbox(TriadStrings.UseCachedDeckIfAvailable, ref useCachedDeck))
            {
                if (useCachedDeck)
                {
                    C.UseCachedOptimizedDeckIfAvailable = true;
                    C.AlwaysBuildOptimizedDeck = false;
                    if (!TriadCardFarmSession.IsModeActive())
                    {
                        TriadRun.CancelDeckOptimizerJob(userCancelled: true);
                    }
                }
                else
                {
                    C.UseCachedOptimizedDeckIfAvailable = false;
                    TriadRun.ResetDeckOptimizerState();
                }

                C.Save();
            }

            ImGui.SameLine();
            ImGuiComponents.HelpMarker(
                TriadStrings.AtMatchPrepLoadsAMatchingCachedDeckIntoProfileSlot5WhenOneEx);

            var alwaysBuild = C.AlwaysBuildOptimizedDeck;
            if (ImGui.Checkbox(TriadStrings.BuildOptimizedDeck, ref alwaysBuild))
            {
                if (alwaysBuild)
                {
                    C.AlwaysBuildOptimizedDeck = true;
                    C.UseCachedOptimizedDeckIfAvailable = false;
                    TriadRun.ResetDeckOptimizerState();
                }
                else
                {
                    C.AlwaysBuildOptimizedDeck = false;
                    if (!TriadCardFarmSession.IsModeActive())
                    {
                        TriadRun.CancelDeckOptimizerJob(userCancelled: true);
                    }
                }

                C.Save();
            }

            ImGui.SameLine();
            ImGuiComponents.HelpMarker(
                Loc.Format(TriadStrings.AtMatchPrepBuildsADeckFromYourOwnedCardsWhenNoValidCacheOrEx,
                    TriadOptimizedDeckCacheStore.RebuildAfterNewCardCount));

            if (C.AlwaysBuildOptimizedDeck)
            {
                DrawDeckOptimizerSettings();
            }

            return;
        }

        if (targetedNpc != null)
        {
            TriadRun.RefreshPrepRulesFromLive();
            TriadRun.EnsurePreviewEvalForNpc(targetedNpc);

            if (TriadRun.IsPreviewEvalPendingForNpc(targetedNpc))
            {
                ImGui.TextDisabled(Loc.Format(TriadStrings.TargetNPCXCalculatingWin, targetedNpc.Name));
            }
            else
            {
                ImGui.TextDisabled(Loc.Format(TriadStrings.TargetNPCX, targetedNpc.Name));
            }

            ImGui.Spacing();
        }

        var selectedDeck = C.SelectedDeckIndex;
        var decks = TriadRun.profileGS.GetPlayerDecks()!;
        var previewName = TriadStrings.None;
        if (selectedDeck == Configuration.GameRecommendedDeckIndex)
        {
            previewName = TriadStrings.GameRecommended;
        }
        else if (selectedDeck >= 0 && selectedDeck < decks.Count() && decks[selectedDeck] != null)
        {
            var rawName = decks[selectedDeck]!.name ?? string.Empty;
            var previewData = targetedNpc != null ? TriadRun.GetDeckPreviewData(targetedNpc, selectedDeck) : null;
            previewName = TriadDeckEvalDisplay.FormatDeckNameWithWinChance(rawName, previewData);
            if (string.IsNullOrEmpty(previewName))
            {
                previewName = TriadStrings.None;
            }
        }

        ImGui.TextUnformatted(TriadStrings.SelectDeck);
        ImGui.SameLine();
        ImGuiComponents.HelpMarker(
            TriadStrings.GameRecommendedUsesFFXIVSBuiltInDeckSuggestionForTheCurrentM);
        ImGui.SetNextItemWidth(300f * ImGuiHelpers.GlobalScale);
        using var deckCombo = ImRaii.Combo("##SaucyDeckSelect", previewName);
        if (deckCombo)
        {
            if (ImGui.Selectable(TriadStrings.None + "###SaucyClearDeckSelection", selectedDeck == -1))
            {
                C.SelectedDeckIndex = -1;
                C.Save();
            }

            if (ImGui.Selectable(TriadStrings.GameRecommended + "###SaucyGameRecommendedDeck",
                selectedDeck == Configuration.GameRecommendedDeckIndex))
            {
                C.SelectedDeckIndex = Configuration.GameRecommendedDeckIndex;
                C.Save();
            }

            foreach (var deck in decks)
            {
                if (deck is null)
                {
                    continue;
                }

                if (ImGui.Selectable(FormatDeckLabel(deck.id, deck.name, targetedNpc), deck.id == selectedDeck))
                {
                    C.SelectedDeckIndex = deck.id;
                    C.Save();
                }
            }
        }
    }

    private static void DrawRunModeBody()
    {
        ImGui.TextWrapped(
            TriadStrings.ChooseWhenSaucyStopsPlayingOnPluginLoadNoOptionIsSelectedAnd);
        ImGui.Dummy(new(0, 4));

        if (ImGui.RadioButton(TriadStrings.FixedMatchCount, TriadRunSession.PlayXTimes))
        {
            CommitDraftMatchCount();
            TriadRunSession.ApplyRunMode(TriadRunMode.PlayXTimes, matchCount: DraftMatchCount);
        }

        if (TriadRunSession.PlayXTimes)
        {
            using var subIndent = ImRaii.PushIndent();
            ImGui.Text(TriadStrings.HowManyTimes);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(GoldSaucerRunSettingsUi.CompactCountInputWidth * ImGuiHelpers.GlobalScale);
            var count = Math.Max(1, C.TriadMatchCount);
            if (ImGui.InputInt("###TriadMatchCount", ref count) ||
                ImGui.IsItemDeactivatedAfterEdit())
            {
                ApplyMatchCount(count);
            }

            DraftMatchCount = Math.Max(1, count);

            var winsOnly = C.TriadWinsOnly;
            if (ImGui.Checkbox($"{GamesStrings.CountWinsOnly}###TriadWinsOnly", ref winsOnly))
            {
                C.TriadWinsOnly = winsOnly;
                C.Save();
            }

            var remaining = TriadRunSession.ModuleEnabled
                ? Math.Max(0, TriadRunSession.NumberOfTimes)
                : Math.Max(1, C.TriadMatchCount);
            ImGui.TextDisabled(Loc.Format(C.TriadWinsOnly ? GamesStrings.WinsLeftThisSessionX : TriadStrings.MatchesLeftThisSessionX, remaining));
        }

        if (ImGui.RadioButton(TriadStrings.StopAfterFirstCardDrop, TriadRunSession.PlayUntilCardDrops))
        {
            TriadRunSession.ApplyRunMode(TriadRunMode.PlayUntilAnyCard);
        }

        if (ImGui.RadioButton(TriadStrings.FarmAllNPCCardsOnce, TriadRunSession.PlayUntilAllCardsDropOnce))
        {
            TriadRunSession.ApplyRunMode(TriadRunMode.PlayUntilAllCards, TriadRunTarget.Resolve());
        }

        if (TriadRunSession.NoRunModeSelected)
        {
            if (!C.TriadMgpStop.Enabled)
            {
                ImGui.TextDisabled(TriadStrings.NoStopConditionRunsUntilAutomationIsDisabled);
            }

            ImGui.TextDisabled(TriadStrings.StopsRematchingWhileDutyFinderIsReady);
        }

        if (TriadRunSession.PlayUntilAllCardsDropOnce)
        {
            using var subIndent = ImRaii.PushIndent();

            TriadRunTarget.RefreshFromPrep();
            var runTargetNpc = TriadRunTarget.Resolve();
            var onMatchRegistration = uiReaderPrep.HasMatchRequestUI || TriadUiState.IsMatchRegistrationVisible();

            if (runTargetNpc != null)
            {
                ImGui.TextDisabled(Loc.Format(TriadStrings.NPCX2, TriadNpcDB.Get().FindByID(runTargetNpc.npcId)!.Name));
                if (onMatchRegistration)
                {
                    ImGui.TextDisabled(TriadStrings.MatchRegistrationOpen);
                }
            }
            else if (onMatchRegistration)
            {
                ImGui.TextDisabled(TriadStrings.NPCReadingMatchRegistration);
            }
            else
            {
                ImGui.TextDisabled(TriadStrings.NPCOpenMatchRegistrationToListMissingCards);
            }

            var onlyUnobtained = C.OnlyUnobtainedCards;
            if (ImGui.Checkbox(TriadStrings.MissingCardsOnly, ref onlyUnobtained))
            {
                C.OnlyUnobtainedCards = onlyUnobtained;
                C.Save();
                if (runTargetNpc != null)
                {
                    TriadCardFarmSession.StartTargets(runTargetNpc);
                }
            }

            if (runTargetNpc != null)
            {
                TriadCardFarmSession.SyncDisplay(runTargetNpc);
            }

            foreach (var entry in TriadCardFarmSession.TempCardsWonList)
            {
                var cardInfo = GameCardDB.Get().FindById((int)entry.Key);
                var cardName = cardInfo != null
                    ? TriadCardDB.Get().FindById(cardInfo.CardId)?.Name ?? Loc.Format(TriadStrings.CardX, entry.Key)
                    : Loc.Format(TriadStrings.CardX, entry.Key);
                ImGui.Text($"\u2022 {cardName} \u2014 {entry.Value}/1");
            }

            if (onlyUnobtained && runTargetNpc != null &&
                !TriadCardFarmSession.HasUnobtainedNpcRewards(runTargetNpc))
            {
                SaucyTheme.TextErrorWrapped(TriadStrings.YouAlreadyHaveEveryCardFromThisNPCUncheckMissingCardsOnlyOrC);
            }
            else if (onlyUnobtained && TriadCardFarmSession.TempCardsWonList.Count == 0)
            {
                SaucyTheme.TextErrorWrapped(TriadStrings.StartAMatchWithAnNPCToSeeWhichCardsAreStillMissing);
            }
        }

        ImGui.Dummy(new(0, 4));
        GoldSaucerRunSettingsUi.DrawMgpStop(C.TriadMgpStop, "SaucyTriad");
        var logOutAfterRun = C.LogOutAfterTriadRun;
        if (ImGui.Checkbox(TriadStrings.LogOutWhenRunCompletes, ref logOutAfterRun))
        {
            C.LogOutAfterTriadRun = logOutAfterRun;
            C.Save();
        }
        ImGui.SameLine();
        ImGuiComponents.HelpMarker(
            TriadStrings.LogsOutOfTheGameWhenARunFinishesFixedMatchCountReachesZeroCa);
    }

    public static void CommitDraftMatchCount()
    {
        if (!TriadRunSession.PlayXTimes)
        {
            return;
        }

        ApplyMatchCount(DraftMatchCount);
    }

    private static void ApplyMatchCount(int count) => TriadRunSession.SyncPlayXTimesSession(Math.Max(1, count), true);

    private static void DrawNotificationsBody()
    {
        var playSound = C.PlaySound;
        if (ImGui.Checkbox(TriadStrings.PlaySoundWhenRunCompletes, ref playSound))
        {
            C.PlaySound = playSound;
            C.Save();
        }

        if (playSound)
        {
            using var _ = ImRaii.PushIndent();
            DrawSoundPicker();
        }
    }

    internal static void DrawSoundPicker()
    {
        ImGui.SetNextItemWidth(140f * ImGuiHelpers.GlobalScale);
        using var soundCombo = ImRaii.Combo("###SelectSound", C.SelectedSound);
        if (soundCombo)
        {
            var path = Path.Combine(Svc.PluginInterface.AssemblyLocation.Directory!.FullName, "Sounds");
            Directory.CreateDirectory(path);
            foreach (var file in new DirectoryInfo(path).GetFiles())
            {
                var name = Path.GetFileNameWithoutExtension(file.FullName);
                if (ImGui.Selectable(name, C.SelectedSound == name))
                {
                    C.SelectedSound = name;
                    C.Save();
                }
            }
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButton(FontAwesomeIcon.FolderOpen))
        {
            Process.Start("explorer.exe", Path.Combine(Svc.PluginInterface.AssemblyLocation.Directory!.FullName, "Sounds"));
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(TriadStrings.OpenSoundFolderDropMP3sHereToAddYourOwn);
        }
    }

    private static string FormatDeckLabel(int deckId, string deckName, TriadNpc? targetNpc)
    {
        if (string.IsNullOrWhiteSpace(deckName))
        {
            deckName = Loc.Format(TriadStrings.DeckX, deckId + 1);
        }

        if (targetNpc == null)
        {
            return deckName;
        }

        return TriadDeckEvalDisplay.FormatDeckNameWithWinChance(deckName, TriadRun.GetDeckPreviewData(targetNpc, deckId));
    }

    private static void DrawDependencies() =>
        PluginDependenciesUi.Draw(
            TriadStrings.OptionalPluginsForPathingToNPCsOnTheMapTeleportingWhenNeeded,
            [
                PluginDependenciesUi.MappingTheRealmPlugin(
                    TriadStrings.TravelsToTripleTriadNPCsFromSaucyMapLinksIncludingTeleportsN),
                PluginDependenciesUi.Vnavmesh(
                    TriadStrings.FindsTheWalkingPathsMappingTheRealmUses),
                PluginDependenciesUi.QuestionablePlugin(
                    TriadStrings.StartTripleTriadUnlockQuestsFromSaucyCardAndNPCSearch)
            ]);

    private static void DrawDeckOptimizerStatus()
    {
        if (!TriadRun.ShouldBuildOptimizedDeck() ||
            !TriadDeckOptimizerJobs.TryGetActive(out var job))
        {
            return;
        }

        ImGui.Spacing();
        SaucyTheme.TextWarning(Loc.Format(TriadStrings.BuildingDeckForX, job.NpcName));

        var openingLabel = job.FormatBestWinChance();
        if (!string.IsNullOrEmpty(openingLabel))
        {
            ImGui.Text(Loc.Format(TriadStrings.OpeningWinChanceX, openingLabel));
        }

        var progress = Math.Clamp(job.ProgressPercent, 0, 100) / 100f;
        ImGui.ProgressBar(progress, new Vector2(-1, 0));

        ImGui.TextDisabled(Loc.Format(TriadStrings.CardsOwnedX, job.NumOwnedCards.ToString("N0")));
        ImGui.TextDisabled(Loc.Format(TriadStrings.PossibleDecksX, job.NumPossibleDecksDesc));
        ImGui.TextDisabled(Loc.Format(TriadStrings.TestedX, job.NumTestedDecksDesc));
        ImGui.TextDisabled(Loc.Format(TriadStrings.ProgressX, job.ProgressPercent));
        ImGui.TextDisabled(Loc.Format(TriadStrings.TimeLeftX, job.FormatTimeLeftDesc()));

        if (ImGui.Button(TriadStrings.CancelBuild, new(-1, 0)))
        {
            TriadRun.CancelDeckOptimizerJob(userCancelled: true);
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(TriadStrings.StopsTheCurrentBackgroundDeckBuild);
        }
    }
}
