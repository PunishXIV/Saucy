using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Components;
using ECommons.ImGuiMethods;
using FFXIVClientStructs.FFXIV.Client.Game;
using Saucy.CuffACur;
using Saucy.JumboCactpot;
using Saucy.KeyboundBrawler;
using Saucy.Resources.Core;
using Saucy.Resources.Dependencies;
using Saucy.Resources.Games;
using Saucy.Resources.Triad;
using System;
namespace Saucy;

public unsafe partial class PluginUI
{
    private void DrawCuffPanel()
    {
        if (C.ShowDebugUi)
        {
            ImGuiEx.EzTabBar("###Cuff",
                ($"{CoreStrings.Main}###SaucyCuffMain", CuffACurAutomation.DrawSettings, null, false),
                ($"{CoreStrings.Debug}###SaucyCuffDebug", CuffACurAutomation.DrawDebug, null, false));
        }
        else
        {
            CuffACurAutomation.DrawSettings();
        }
    }

    private void DrawLimbPanel()
    {
        if (C.ShowDebugUi)
        {
            ImGuiEx.EzTabBar("###Limb",
                ($"{CoreStrings.Main}###SaucyLimbMain", P.LimbManager.DrawSettings, null, false),
                ($"{CoreStrings.Debug}###SaucyLimbDebug", P.LimbManager.DrawDebug, null, false));
        }
        else
        {
            P.LimbManager.DrawSettings();
        }
    }

    private void DrawMinerPanel()
    {
        if (C.ShowDebugUi)
        {
            ImGuiEx.EzTabBar("###Miner",
                ($"{CoreStrings.Main}###SaucyMinerMain", P.MinerManager.DrawSettings, null, false),
                ($"{CoreStrings.Debug}###SaucyMinerDebug", P.MinerManager.DrawDebug, null, false));
        }
        else
        {
            P.MinerManager.DrawSettings();
        }
    }

    private static void DrawSliceIsRightPanel()
    {
        SaucyTheme.DrawCard(GamesStrings.Options, null, () =>
        {
            ImGui.TextWrapped(GamesStrings.DrawsSliceAndAoEMarkersDuringTheGATE);
            var autoMove = C.GoldSaucerGates.SliceIsRightAutoMovement;
            if (ImGui.Checkbox($"{GamesStrings.AutomaticMovementBossModVBMAI}###SaucySliceAuto", ref autoMove))
            {
                C.GoldSaucerGates.SliceIsRightAutoMovement = autoMove;
                C.Save();
            }

            if (autoMove)
            {
                ImGui.TextWrapped(GamesStrings.ActivatesTheVBMAIPresetSoBossModSSliceIsRightModuleCanPathYo);
            }
        });

        SaucyTheme.DrawCard(TriadStrings.Dependencies, TriadStrings.OptionalIntegrations, DrawSliceIsRightDependencies);
    }

    private static void DrawGateRunnerPanel()
    {
        SaucyTheme.DrawCard(GamesStrings.Options, null, DrawGateRunnerPanelBody);
        SaucyTheme.DrawCard(TriadStrings.Dependencies, null, DrawGateRunnerDependencies);
    }

    private static void DrawGateRunnerDependencies() =>
        PluginDependenciesUi.Draw(
            GamesStrings.MappingTheRealmAndVnavmeshAreRequiredBossModAndAutoRetainerAreOpt,
            [
                PluginDependenciesUi.MappingTheRealmPlugin(
                    GamesStrings.RequiredTravelsToTheGATEsAndToTheCuffACurAndOutOnALimbMachin),
                PluginDependenciesUi.Vnavmesh(
                    GamesStrings.RequiredFindsTheWalkingPathsMappingTheRealmUsesAndWalksToTheSafe),
                PluginDependenciesUi.BossModPlugin(
                    GamesStrings.OptionalDodgesTheHazardsInSliceIsRight),
                PluginDependenciesUi.AutoRetainerPlugin(
                    DependenciesStrings.CollectsAndReassignsRetainerVenturesSaucyEnablesItAtTheBellA)
            ]);

    private static void DrawGateRunnerPanelBody()
    {
        ImGui.TextWrapped(GamesStrings.CyclesThroughEnabledGATEsAirForceOneSliceIsRightAndAnyWayThe);

        var activity = C.GoldSaucerGates.BetweenGates;
        if (ImGui.RadioButton($"{GamesStrings.CuffACurBetweenGATEs}###SaucyGateRunnerCuff", activity == BetweenGatesActivity.CuffACur))
        {
            C.GoldSaucerGates.BetweenGates = BetweenGatesActivity.CuffACur;
            C.Save();
        }

        if (ImGui.RadioButton($"{GamesStrings.OutOnALimbBetweenGATEs}###SaucyGateRunnerLimb", activity == BetweenGatesActivity.OutOnALimb))
        {
            C.GoldSaucerGates.BetweenGates = BetweenGatesActivity.OutOnALimb;
            C.Save();
        }

        if (ImGui.RadioButton($"{GamesStrings.ChocoboRacingBetweenGATEs}###SaucyGateRunnerRacing", activity == BetweenGatesActivity.ChocoboRacing))
        {
            C.GoldSaucerGates.BetweenGates = BetweenGatesActivity.ChocoboRacing;
            C.Save();
        }

        ImGuiComponents.HelpMarker(GamesStrings.ChocoboRacingBetweenGATEsHelp);
        if (ImGui.RadioButton($"{GamesStrings.DomanMahjongBetweenGATEs}###SaucyGateRunnerMahjong", activity == BetweenGatesActivity.Mahjong))
        {
            C.GoldSaucerGates.BetweenGates = BetweenGatesActivity.Mahjong;
            C.Save();
        }

        ImGuiComponents.HelpMarker(GamesStrings.DomanMahjongBetweenGATEsHelp);
        if (ImGui.RadioButton($"{GamesStrings.WaitBetweenGATEs}###SaucyGateRunnerIdle", activity == BetweenGatesActivity.Idle))
        {
            C.GoldSaucerGates.BetweenGates = BetweenGatesActivity.Idle;
            C.Save();
        }

        var bellTrips = C.GoldSaucerGates.RetainerBellTrips;
        if (ImGui.Checkbox($"{GamesStrings.VisitASummoningBellBetweenGATEsWhenRetainersAreReady}###SaucyGateRunnerBell", ref bellTrips))
        {
            C.GoldSaucerGates.RetainerBellTrips = bellTrips;
            C.Save();
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(GamesStrings.BellTripHelp);

        ImGui.TextDisabled(GoldSaucerGateRunner.Status);
    }

    private static void DrawWindBlowsPanel()
    {
        SaucyTheme.DrawCard(GamesStrings.Options, null, () =>
        {
            ImGui.TextWrapped(GamesStrings.ShowsTheStatisticalSafeSpotDuringTheGATE);
            var autoMove = C.GoldSaucerGates.WindBlowsAutoMovement;
            if (ImGui.Checkbox($"{GamesStrings.AutomaticMovementVnavmesh}###SaucyWindAuto", ref autoMove))
            {
                C.GoldSaucerGates.WindBlowsAutoMovement = autoMove;
                C.Save();
            }

            if (autoMove)
            {
                ImGui.TextWrapped(GamesStrings.PathfindsYouOntoTheSafeSpotWhileYouAreOffIt);
            }
        });

        SaucyTheme.DrawCard(TriadStrings.Dependencies, TriadStrings.OptionalIntegrations, DrawWindBlowsDependencies);
    }

    private static void DrawAirForcePanel() =>
        SaucyTheme.DrawCard(GamesStrings.Options, null, static () => ImGui.TextWrapped(
            GamesStrings.RunsAutomaticallyWhenEnabledPlaysTheAirForceOneRideShootingM));

    private static void DrawKeyboundBrawlerPanel()
    {
        SaucyTheme.DrawCard(GamesStrings.Options, null, DrawKeyboundBrawlerPanelBody);
        SaucyTheme.DrawCard(TriadStrings.Dependencies, TriadStrings.OptionalIntegrations, static () =>
            DrawWalkingDependencies(GamesStrings.OptionalPluginsForWalkingToTheEntryNPCAlsoUsedBySaucyBrawlerGo, GamesStrings.WalksYouToTheKeyboundBrawlerEntryNPC));
    }

    private static void DrawWalkingDependencies(string intro, string destination) =>
        PluginDependenciesUi.Draw(
            intro,
            [
                PluginDependenciesUi.MappingTheRealmPlugin(destination),
                PluginDependenciesUi.Vnavmesh(TriadStrings.FindsTheWalkingPathsMappingTheRealmUses)
            ]);

    private static void DrawKeyboundBrawlerPanelBody()
    {
        var openAutomatically = C.KeyboundBrawlerOpenAutomatically;
        if (ImGui.Checkbox($"{GamesStrings.OpenWindowWhenAMatchStarts}###SaucyBrawlerAutoOpen", ref openAutomatically))
        {
            C.KeyboundBrawlerOpenAutomatically = openAutomatically;
            C.Save();
        }

        var autoQueue = KeyboundBrawlerAutomation.KeyboundBrawlerAutoQueue;
        if (ImGui.Checkbox($"{GamesStrings.EnableAutoQueue}###SaucyBrawlerAutoQueue", ref autoQueue))
        {
            KeyboundBrawlerAutomation.KeyboundBrawlerAutoQueue = autoQueue;
        }

        if (autoQueue)
        {
            ImGui.TextDisabled(Loc.T(KeyboundBrawlerAutomation.BrawlerStatus));
        }

        DrawKeyboundBrawlerStopConditions();

        var style = ImGui.GetStyle();
        var inputWidth =
            ImGui.CalcTextSize("000000").X +
            style.FramePadding.X * 2 +
            ImGui.GetFrameHeight() * 2;

        var requeueDelay = C.KeyboundBrawlerRequeueDelaySeconds;
        ImGui.SetNextItemWidth(inputWidth);
        if (ImGui.InputInt($"{GamesStrings.DelayBeforeNextQueueSeconds}###SaucyBrawlerRequeueDelay", ref requeueDelay))
        {
            C.KeyboundBrawlerRequeueDelaySeconds = Math.Max(0, requeueDelay);
            C.Save();
        }

        var min = C.KeyboundBrawlerMinMsPerCharacter;
        ImGui.SetNextItemWidth(inputWidth);
        if (ImGui.InputInt($"{GamesStrings.MinimumTypingTimePerCharacterMs}###SaucyBrawlerMinDelay", ref min))
        {
            C.KeyboundBrawlerMinMsPerCharacter = Math.Clamp(min, 100, 2000);
            C.KeyboundBrawlerMaxMsPerCharacter = Math.Clamp(C.KeyboundBrawlerMaxMsPerCharacter, C.KeyboundBrawlerMinMsPerCharacter, 2000);
            C.Save();
        }

        var max = C.KeyboundBrawlerMaxMsPerCharacter;
        ImGui.SetNextItemWidth(inputWidth);
        if (ImGui.InputInt($"{GamesStrings.MaximumTypingTimePerCharacterMs}###SaucyBrawlerMaxDelay", ref max))
        {
            C.KeyboundBrawlerMaxMsPerCharacter = Math.Clamp(max, C.KeyboundBrawlerMinMsPerCharacter, 2000);
            C.Save();
        }

        if (KeyboundBrawlerAutomation.ScanFailed)
        {
            ImGui.TextDisabled(GamesStrings.ThisGameVersionIsNotSupportedByTheCurrentActionSignature);
        }

        const string phrase = "An Unforgettable Night";
        ImGui.TextDisabled(Loc.Format(GamesStrings.TypingXTakesXToXSeconds,
            phrase,
            C.KeyboundBrawlerMinMsPerCharacter * phrase.Length / 1000f,
            C.KeyboundBrawlerMaxMsPerCharacter * phrase.Length / 1000f));
    }

    private static void DrawKeyboundBrawlerStopConditions()
    {
        var stopAtCap = C.KeyboundBrawlerStopAtMgcCap;
        if (ImGui.Checkbox($"{Loc.Format(GamesStrings.StopAtTheMGCCapOfX, KeyboundBrawlerAutomation.MgcCap)}###SaucyBrawlerStopAtCap", ref stopAtCap))
        {
            C.KeyboundBrawlerStopAtMgcCap = stopAtCap;
            C.Save();
        }

        var inventory = InventoryManager.Instance();
        if (inventory != null)
        {
            ImGui.SameLine();
            ImGui.TextDisabled($"({inventory->GetInventoryItemCount(KeyboundBrawlerAutomation.MgcItemId, false, false, false)})");
        }

        var playXTimes = C.KeyboundBrawlerPlayXTimes;
        if (ImGui.Checkbox($"{TriadStrings.FixedMatchCount}###SaucyBrawlerFixedCount", ref playXTimes))
        {
            C.KeyboundBrawlerPlayXTimes = playXTimes;
            C.Save();
        }

        if (!playXTimes)
        {
            return;
        }

        ImGui.Text(TriadStrings.HowManyTimes);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(GoldSaucerRunSettingsUi.CompactCountInputWidth * ImGuiHelpers.GlobalScale);
        var count = Math.Max(1, C.KeyboundBrawlerMatchCount);
        if (ImGui.InputInt("###SaucyBrawlerPlayCount", ref count))
        {
            C.KeyboundBrawlerMatchCount = Math.Max(1, count);
            C.Save();
        }

        ImGui.TextDisabled(Loc.Format(TriadStrings.MatchesLeftThisSessionX, KeyboundBrawlerAutomation.RemainingMatches));
    }

    private static void DrawMiniCactpotPanel() =>
        SaucyTheme.DrawCard(GamesStrings.Options, null, static () => ImGui.TextWrapped(
            GamesStrings.PlaysMiniCactpotAutomaticallyWhenYouOpenTheDailyScratcherAtT));

    private static void DrawJumboCactpotPanel()
    {
        SaucyTheme.DrawCard(GamesStrings.Options, null, DrawJumboCactpotPanelBody);
        SaucyTheme.DrawCard(TriadStrings.Dependencies, TriadStrings.OptionalIntegrations, static () =>
            DrawWalkingDependencies(GamesStrings.OptionalPluginsForWalkingToTheBrokerAlsoUsedBySaucyJumboGo, GamesStrings.WalksYouToTheJumboCactpotBroker));
    }

    private static void DrawJumboCactpotPanelBody()
    {
        ImGui.TextWrapped(GamesStrings.UseSaucyJumboGoOrTalkToTheCactpotCashierYourself);

        ImGui.Spacing();
        ImGui.TextUnformatted(GamesStrings.NumberSelection);
        var numberMode = C.JumboCactpot.NumberMode;
        var save = false;
        if (ImGui.RadioButton($"{GamesStrings.Random}###SaucyJumboNumbersRandom", numberMode == JumboCactpotNumberMode.Random))
        {
            numberMode = JumboCactpotNumberMode.Random;
            save = true;
        }

        ImGui.SameLine();
        if (ImGui.RadioButton($"{GamesStrings.SpecificNumbers}###SaucyJumboNumbersSpecific", numberMode == JumboCactpotNumberMode.Specific))
        {
            numberMode = JumboCactpotNumberMode.Specific;
            save = true;
        }

        if (save)
        {
            C.JumboCactpot.NumberMode = numberMode;
            C.Save();
        }

        var specificEnabled = numberMode == JumboCactpotNumberMode.Specific;
        if (!specificEnabled)
        {
            ImGui.BeginDisabled();
        }

        var ticket1 = C.JumboCactpot.Ticket1Number;
        var ticket2 = C.JumboCactpot.Ticket2Number;
        var ticket3 = C.JumboCactpot.Ticket3Number;
        save |= DrawJumboTicketNumberField(GamesStrings.Ticket1100MGP, ref ticket1);
        save |= DrawJumboTicketNumberField(GamesStrings.Ticket2150MGP, ref ticket2);
        save |= DrawJumboTicketNumberField(GamesStrings.Ticket3200MGP, ref ticket3);
        if (save)
        {
            C.JumboCactpot.Ticket1Number = ticket1;
            C.JumboCactpot.Ticket2Number = ticket2;
            C.JumboCactpot.Ticket3Number = ticket3;
        }

        if (!specificEnabled)
        {
            ImGui.EndDisabled();
        }

        if (save)
        {
            C.Save();
        }

        if (specificEnabled)
        {
            ImGui.TextDisabled(GamesStrings.LeaveATicketBlankToRandomizeThatPurchase);
        }
    }

    private static bool DrawJumboTicketNumberField(string label, ref string value)
    {
        var buffer = value ?? string.Empty;
        if (buffer.Length > 4)
        {
            buffer = buffer[..4];
        }

        if (!ImGui.InputText(label, ref buffer, 4, ImGuiInputTextFlags.CharsDecimal))
        {
            return false;
        }

        buffer = buffer.Trim();
        if (string.Equals(buffer, value, StringComparison.Ordinal))
        {
            return false;
        }

        value = buffer;
        return true;
    }

    private static BannerInfo BuildBannerInfo()
    {
        var im = InventoryManager.Instance();
        var mgp = im != null ? (int)im->GetGoldSaucerCoin() : 0;

        string status;
        if (GoldSaucerGateRunner.IsRunning)
        {
            status = ModuleDisplayNames.GateRunner;
        }
        else if (TriadRunSession.ModuleEnabled)
        {
            status = ModuleDisplayNames.TripleTriad;
        }
        else if (GoldSaucerGameActivity.IsBrawlerSessionActive())
        {
            status = ModuleDisplayNames.KeyboundBrawler;
        }
        else if (ChocoboRacing.ChocoboRacingSession.IsEnabled)
        {
            status = ModuleDisplayNames.ChocoboRacing;
        }
        else if (Mahjong.MahjongSession.IsEnabled)
        {
            status = ModuleDisplayNames.Mahjong;
        }
        else if (CuffACurAutomation.IsEnabled)
        {
            status = ModuleDisplayNames.CuffACur;
        }
        else if (GoldSaucerArcadeMachineHelper.IsEnabled(GoldSaucerArcadeMachine.Limb))
        {
            status = ModuleDisplayNames.OutOnALimb;
        }
        else if (GoldSaucerArcadeMachineHelper.IsEnabled(GoldSaucerArcadeMachine.Miner))
        {
            status = ModuleDisplayNames.FinerMiner;
        }
        else if (C.IsModuleEnabled(ModuleNames.SliceIsRight))
        {
            status = ModuleDisplayNames.SliceIsRight;
        }
        else if (C.IsModuleEnabled(ModuleNames.AnyWayTheWindBlows))
        {
            status = ModuleDisplayNames.AnyWayTheWindBlows;
        }
        else if (C.IsModuleEnabled(ModuleNames.AirForceOne))
        {
            status = ModuleDisplayNames.AirForceOne;
        }
        else if (C.IsModuleEnabled(ModuleNames.MiniCactpot))
        {
            status = ModuleDisplayNames.MiniCactpot;
        }
        else if (C.IsModuleEnabled(ModuleNames.JumboCactpot))
        {
            status = ModuleDisplayNames.JumboCactpot;
        }
        else
        {
            status = ModuleDisplayNames.Idle;
        }

        var sessionDelta = C.SessionStats.MGPWon + C.SessionStats.CuffMGP + C.SessionStats.LimbMGP + C.SessionStats.MinerMGP +
                           C.SessionStats.AirForceMGP + C.SessionStats.BrawlerMGP;

        return new()
        {
            Mgp = mgp, SessionDelta = sessionDelta, ModuleStatus = status
        };
    }

    private static void DrawSliceIsRightDependencies() =>
        PluginDependenciesUi.Draw(
            GamesStrings.OptionalPluginForAutomaticDodgingDuringTheGATEOverlaysStillW,
            [
                PluginDependenciesUi.BossModPlugin(
                    GamesStrings.ProvidesTheSliceIsRightBossModuleHazardZonesAndTheVBMAIPrese)
            ]);

    private static void DrawWindBlowsDependencies() =>
        PluginDependenciesUi.Draw(
            GamesStrings.OptionalPluginForAutomaticMovementToTheSafeSpotOverlaysStill,
            [
                PluginDependenciesUi.Vnavmesh(
                    GamesStrings.PathfindsYouOntoTheStatisticalSafeSpotDuringTheGATE)
            ]);
}
