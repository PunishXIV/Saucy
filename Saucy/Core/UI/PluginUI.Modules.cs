using Dalamud.Bindings.ImGui;
using ECommons.ImGuiMethods;
using FFXIVClientStructs.FFXIV.Client.Game;
using Saucy.CuffACur;
using Saucy.JumboCactpot;
using Saucy.KeyboundBrawler;
using System;
namespace Saucy;

public unsafe partial class PluginUI
{
    private void DrawCuffPanel()
    {
        if (C.ShowDebugUi)
        {
            ImGuiEx.EzTabBar("###Cuff",
                ($"{Loc.T("Main")}###SaucyCuffMain", CuffACurAutomation.DrawSettings, null, false),
                ($"{Loc.T("Debug")}###SaucyCuffDebug", CuffACurAutomation.DrawDebug, null, false));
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
                ($"{Loc.T("Main")}###SaucyLimbMain", P.LimbManager.DrawSettings, null, false),
                ($"{Loc.T("Debug")}###SaucyLimbDebug", P.LimbManager.DrawDebug, null, false));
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
                ($"{Loc.T("Main")}###SaucyMinerMain", P.MinerManager.DrawSettings, null, false),
                ($"{Loc.T("Debug")}###SaucyMinerDebug", P.MinerManager.DrawDebug, null, false));
        }
        else
        {
            P.MinerManager.DrawSettings();
        }
    }

    private static void DrawSliceIsRightPanel()
    {
        SaucyTheme.DrawCard(Loc.T("Options"), null, () =>
        {
            ImGui.TextWrapped(Loc.T("Draws slice and AoE markers during the GATE."));
            var autoMove = C.GoldSaucerGates.SliceIsRightAutoMovement;
            if (ImGui.Checkbox($"{Loc.T("Automatic movement (Boss Mod VBM AI)")}###SaucySliceAuto", ref autoMove))
            {
                C.GoldSaucerGates.SliceIsRightAutoMovement = autoMove;
                C.Save();
            }

            if (autoMove)
            {
                ImGui.TextWrapped(Loc.T("Activates the VBM AI preset so Boss Mod's Slice is Right module can path you out of hazards."));
            }
        });

        SaucyTheme.DrawCard(Loc.T("Dependencies"), Loc.T("Optional integrations"), DrawSliceIsRightDependencies);
    }

    private static void DrawGateRunnerPanel()
    {
        SaucyTheme.DrawCard(Loc.T("Options"), null, DrawGateRunnerPanelBody);
        SaucyTheme.DrawCard(Loc.T("Dependencies"), null, DrawGateRunnerDependencies);
    }

    private static void DrawGateRunnerDependencies() =>
        PluginDependenciesUi.Draw(
            Loc.T("MappingTheRealm is required. Boss Mod and vnavmesh are optional, for dodging in Slice is Right and Any Way the Wind Blows."),
            [
                PluginDependenciesUi.MappingTheRealmPlugin(
                    Loc.T("Required. Travels to the GATEs and to the Cuff-a-Cur and Out on a Limb machines.")),
                PluginDependenciesUi.BossModPlugin(
                    Loc.T("Optional. Dodges the hazards in Slice is Right.")),
                PluginDependenciesUi.Vnavmesh(
                    Loc.T("Optional. Walks to the safe spot in Any Way the Wind Blows."))
            ]);

    private static void DrawGateRunnerPanelBody()
    {
        ImGui.TextWrapped(Loc.T(
            "Cycles through enabled GATEs: Air Force One, Slice is Right, and Any Way the Wind Blows. " +
            "Requires MappingTheRealm. Slice also needs Boss Mod and automatic movement. Wind needs automatic movement."));

        var activity = C.GoldSaucerGates.BetweenGates;
        if (ImGui.RadioButton($"{Loc.T("Cuff-a-Cur between GATEs")}###SaucyGateRunnerCuff", activity == BetweenGatesActivity.CuffACur))
        {
            C.GoldSaucerGates.BetweenGates = BetweenGatesActivity.CuffACur;
            C.Save();
        }

        if (ImGui.RadioButton($"{Loc.T("Out on a Limb between GATEs")}###SaucyGateRunnerLimb", activity == BetweenGatesActivity.OutOnALimb))
        {
            C.GoldSaucerGates.BetweenGates = BetweenGatesActivity.OutOnALimb;
            C.Save();
        }

        if (ImGui.RadioButton($"{Loc.T("Wait between GATEs")}###SaucyGateRunnerIdle", activity == BetweenGatesActivity.Idle))
        {
            C.GoldSaucerGates.BetweenGates = BetweenGatesActivity.Idle;
            C.Save();
        }

        ImGui.TextDisabled(GoldSaucerGateRunner.Status);
    }

    private static void DrawWindBlowsPanel()
    {
        SaucyTheme.DrawCard(Loc.T("Options"), null, () =>
        {
            ImGui.TextWrapped(Loc.T("Shows the statistical safe spot during the GATE."));
            var autoMove = C.GoldSaucerGates.WindBlowsAutoMovement;
            if (ImGui.Checkbox($"{Loc.T("Automatic movement (vnavmesh)")}###SaucyWindAuto", ref autoMove))
            {
                C.GoldSaucerGates.WindBlowsAutoMovement = autoMove;
                C.Save();
            }

            if (autoMove)
            {
                ImGui.TextWrapped(Loc.T("Pathfinds you onto the safe spot while you are off it."));
            }
        });

        SaucyTheme.DrawCard(Loc.T("Dependencies"), Loc.T("Optional integrations"), DrawWindBlowsDependencies);
    }

    private static void DrawAirForcePanel() =>
        SaucyTheme.DrawCard(Loc.T("Options"), null, static () => ImGui.TextWrapped(
            Loc.T("Runs automatically when enabled. Plays the Air Force One ride-shooting minigame for you.")));

    private static void DrawKeyboundBrawlerPanel() => SaucyTheme.DrawCard(Loc.T("Options"), null, DrawKeyboundBrawlerPanelBody);

    private static void DrawKeyboundBrawlerPanelBody()
    {
        var openAutomatically = C.KeyboundBrawlerOpenAutomatically;
        if (ImGui.Checkbox($"{Loc.T("Open window when a match starts")}###SaucyBrawlerAutoOpen", ref openAutomatically))
        {
            C.KeyboundBrawlerOpenAutomatically = openAutomatically;
            C.Save();
        }

        var autoQueue = KeyboundBrawlerAutomation.KeyboundBrawlerAutoQueue;
        if (ImGui.Checkbox($"{Loc.T("Enable auto-queue")}###SaucyBrawlerAutoQueue", ref autoQueue))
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
        if (ImGui.InputInt($"{Loc.T("Delay before next queue (seconds)")}###SaucyBrawlerRequeueDelay", ref requeueDelay))
        {
            C.KeyboundBrawlerRequeueDelaySeconds = Math.Max(0, requeueDelay);
            C.Save();
        }

        var min = C.KeyboundBrawlerMinMsPerCharacter;
        ImGui.SetNextItemWidth(inputWidth);
        if (ImGui.InputInt($"{Loc.T("Minimum typing time per character (ms)")}###SaucyBrawlerMinDelay", ref min))
        {
            C.KeyboundBrawlerMinMsPerCharacter = Math.Clamp(min, 100, 2000);
            C.KeyboundBrawlerMaxMsPerCharacter = Math.Clamp(C.KeyboundBrawlerMaxMsPerCharacter, C.KeyboundBrawlerMinMsPerCharacter, 2000);
            C.Save();
        }

        var max = C.KeyboundBrawlerMaxMsPerCharacter;
        ImGui.SetNextItemWidth(inputWidth);
        if (ImGui.InputInt($"{Loc.T("Maximum typing time per character (ms)")}###SaucyBrawlerMaxDelay", ref max))
        {
            C.KeyboundBrawlerMaxMsPerCharacter = Math.Clamp(max, C.KeyboundBrawlerMinMsPerCharacter, 2000);
            C.Save();
        }

        if (KeyboundBrawlerAutomation.ScanFailed)
        {
            ImGui.TextDisabled(Loc.T("This game version is not supported by the current action signature."));
        }

        const string phrase = "An Unforgettable Night";
        ImGui.TextDisabled(Loc.T(
            "Typing \"{0}\" takes {1:0.0} to {2:0.0} seconds.",
            phrase,
            C.KeyboundBrawlerMinMsPerCharacter * phrase.Length / 1000f,
            C.KeyboundBrawlerMaxMsPerCharacter * phrase.Length / 1000f));
    }

    private static void DrawKeyboundBrawlerStopConditions()
    {
        var stopAtCap = C.KeyboundBrawlerStopAtMgcCap;
        if (ImGui.Checkbox($"{Loc.T("Stop at the MGC cap of {0}", KeyboundBrawlerAutomation.MgcCap)}###SaucyBrawlerStopAtCap", ref stopAtCap))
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
        if (ImGui.Checkbox($"{Loc.T("Fixed match count")}###SaucyBrawlerFixedCount", ref playXTimes))
        {
            C.KeyboundBrawlerPlayXTimes = playXTimes;
            C.Save();
        }

        if (!playXTimes)
        {
            return;
        }

        ImGui.Text(Loc.T("How many times:"));
        ImGui.SameLine();
        ImGui.SetNextItemWidth(GoldSaucerRunSettingsUi.CompactCountInputWidth * ImGuiHelpers.GlobalScale);
        var count = Math.Max(1, C.KeyboundBrawlerMatchCount);
        if (ImGui.InputInt("###SaucyBrawlerPlayCount", ref count))
        {
            C.KeyboundBrawlerMatchCount = Math.Max(1, count);
            C.Save();
        }

        ImGui.TextDisabled(Loc.T("Matches left this session: {0}", KeyboundBrawlerAutomation.RemainingMatches));
    }

    private static void DrawMiniCactpotPanel() =>
        SaucyTheme.DrawCard(Loc.T("Options"), null, static () => ImGui.TextWrapped(
            Loc.T("Plays Mini Cactpot automatically when you open the daily scratcher at the Gold Saucer.")));

    private static void DrawJumboCactpotPanel() => SaucyTheme.DrawCard(Loc.T("Options"), null, DrawJumboCactpotPanelBody);

    private static void DrawJumboCactpotPanelBody()
    {
        ImGui.TextWrapped(Loc.T(
            "Collect prizes at the Cactpot cashier yourself. Saucy then paths you to the Jumbo " +
            "broker and handles ticket purchase dialogue and confirms."));

        ImGui.Spacing();
        ImGui.TextUnformatted(Loc.T("Number selection"));
        var numberMode = C.JumboCactpot.NumberMode;
        var save = false;
        if (ImGui.RadioButton($"{Loc.T("Random")}###SaucyJumboNumbersRandom", numberMode == JumboCactpotNumberMode.Random))
        {
            numberMode = JumboCactpotNumberMode.Random;
            save = true;
        }

        ImGui.SameLine();
        if (ImGui.RadioButton($"{Loc.T("Specific numbers")}###SaucyJumboNumbersSpecific", numberMode == JumboCactpotNumberMode.Specific))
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
        save |= DrawJumboTicketNumberField(Loc.T("Ticket 1 (100 MGP)"), ref ticket1);
        save |= DrawJumboTicketNumberField(Loc.T("Ticket 2 (150 MGP)"), ref ticket2);
        save |= DrawJumboTicketNumberField(Loc.T("Ticket 3 (200 MGP)"), ref ticket3);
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
            ImGui.TextDisabled(Loc.T("Leave a ticket blank to randomize that purchase."));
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
            Loc.T("Optional plugin for automatic dodging during the GATE. Overlays still work without it."),
            [
                PluginDependenciesUi.BossModPlugin(
                    Loc.T("Provides the Slice is Right boss module (hazard zones) and the VBM AI preset Saucy activates during the GATE. " +
                          "Keep the Gold Saucer Slice is Right module enabled in Boss Mod settings."))
            ]);

    private static void DrawWindBlowsDependencies() =>
        PluginDependenciesUi.Draw(
            Loc.T("Optional plugin for automatic movement to the safe spot. Overlays still work without it."),
            [
                PluginDependenciesUi.Vnavmesh(
                    Loc.T("Pathfinds you onto the statistical safe spot during the GATE."))
            ]);
}
