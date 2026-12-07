using Saucy.Resources.Dependencies;
using Saucy.Resources.Triad;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Saucy.IPC;
using System;
namespace Saucy;

internal static class GoldSaucerRunSettingsUi
{
    internal const float CompactCountInputWidth = 56f;

    private static readonly int[] DraftMatchCounts = [1, 1, 1];

    public static void CommitDraftMatchCount(GoldSaucerArcadeMachine machine)
    {
        if (!GoldSaucerArcadeRunSession.PlayXTimes(machine))
        {
            return;
        }

        ApplyMatchCount(machine, GoldSaucerArcadeRunSession.GetSettings(machine), DraftMatchCounts[(int)machine]);
    }

    public static void Draw(GoldSaucerArcadeMachine machine, string moduleBlurb)
    {
        SaucyTheme.DrawCard(TriadStrings.RunMode, null, () => DrawRunMode(machine, moduleBlurb));
        SaucyTheme.DrawCard("AutoRetainer", DependenciesStrings.PlacedBellMustBeInRange, DrawAutoRetainerIntegration);
    }

    private static void DrawRunMode(GoldSaucerArcadeMachine machine, string moduleBlurb)
    {
        ImGui.TextWrapped(moduleBlurb);
        ImGui.Dummy(new(0, 4));

        var settings = GoldSaucerArcadeRunSession.GetSettings(machine);
        var playFixedCount = settings.PlayXTimes;
        if (ImGui.Checkbox($"{TriadStrings.FixedMatchCount}###GoldSaucerFixedCount{(int)machine}", ref playFixedCount))
        {
            settings.PlayXTimes = playFixedCount;
            if (playFixedCount && settings.MatchCount <= 0)
            {
                settings.MatchCount = 1;
            }

            C.Save();
        }

        if (!settings.PlayXTimes)
        {
            if (!settings.MgpStop.Enabled)
            {
                SaucyTheme.TextDisabledWrapped(TriadStrings.NoStopConditionRunsUntilAutomationIsDisabled);
            }

            SaucyTheme.TextDisabledWrapped(DependenciesStrings.StopsQueuingNewGamesWhileDutyFinderIsReady);
        }
        else
        {
            ImGui.Text(TriadStrings.HowManyTimes);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(CompactCountInputWidth * ImGuiHelpers.GlobalScale);
            var count = Math.Max(1, settings.MatchCount);
            if (ImGui.InputInt($"###GoldSaucerPlayCount{(int)machine}", ref count) ||
                ImGui.IsItemDeactivatedAfterEdit())
            {
                ApplyMatchCount(machine, settings, count);
            }

            DraftMatchCounts[(int)machine] = Math.Max(1, count);

            var remaining = GoldSaucerArcadeMachineHelper.IsEnabled(machine)
                ? GoldSaucerArcadeRunSession.GetRemaining(machine)
                : Math.Max(1, settings.MatchCount);
            SaucyTheme.TextDisabledWrapped(Loc.Format(TriadStrings.MatchesLeftThisSessionX, remaining));
        }

        DrawMgpStop(settings.MgpStop, $"GoldSaucer{(int)machine}");

        ImGui.Dummy(new(0, 4));
        DrawFakeBreakSettings(machine, settings);
    }

    public static void DrawMgpStop(MgpStopSettings settings, string id)
    {
        var enabled = settings.Enabled;
        if (ImGui.Checkbox($"{DependenciesStrings.StopWhenMGPReaches}###{id}MgpStop", ref enabled))
        {
            settings.Enabled = enabled;
            C.Save();
        }

        if (!settings.Enabled)
        {
            return;
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(CompactCountInputWidth * 2 * ImGuiHelpers.GlobalScale);
        var target = settings.Target;
        if (ImGui.InputInt($"###{id}MgpTarget", ref target, 0, 0))
        {
            settings.Target = Math.Clamp(target, 1, MgpStopSettings.MaxMgp);
            C.Save();
        }
    }

    private static void DrawAutoRetainerIntegration()
    {
        var pause = C.PauseForAutoRetainer;
        if (ImGui.Checkbox($"{DependenciesStrings.PauseWhenRetainersAreReadyBellNearby}###SaucyPauseForAutoRetainer", ref pause))
        {
            C.PauseForAutoRetainer = pause;
            C.Save();
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(DependenciesStrings.WhenAPlacedSummoningBellIsInRangeAndAutoRetainerReportsRetai);

        if (!C.PauseForAutoRetainer)
        {
            return;
        }

        using var indent = ImRaii.PushIndent();

        if (AutoRetainerPause.IsHandling)
        {
            SaucyTheme.TextDisabledWrapped(DependenciesStrings.WaitingForAutoRetainer);
        }
        else if (AutoRetainerPause.IsBlocking)
        {
            SaucyTheme.TextDisabledWrapped(DependenciesStrings.RetainersReadyFinishingCurrentGame);
        }
        else if (!AutoRetainerPause.HasBellInRange())
        {
            SaucyTheme.TextDisabledWrapped(DependenciesStrings.NoPlacedSummoningBellInRange);
        }

        ImGui.Dummy(new(0, 4));
        PluginDependenciesUi.Draw(
            DependenciesStrings.OptionalPluginForRetainerVentureAutomation,
            [AutoRetainerDependency()]);
    }

    private static PluginDependenciesUi.DependencyEntry AutoRetainerDependency() =>
        new(
            "AutoRetainer",
            IPCNames.AutoRetainer,
            DependenciesStrings.CollectsAndReassignsRetainerVenturesSaucyEnablesItAtTheBellA,
            "https://love.puni.sh/ment.json",
            [],
            () => AutoRetainerIpc.IsInstalled);

    private static void ApplyMatchCount(
        GoldSaucerArcadeMachine machine,
        GoldSaucerArcadeRunSettings settings,
        int count)
    {
        settings.MatchCount = Math.Max(1, count);
        if (GoldSaucerArcadeMachineHelper.IsEnabled(machine))
        {
            GoldSaucerArcadeRunSession.SyncSessionCount(machine);
        }

        C.Save();
    }

    private static void DrawFakeBreakSettings(GoldSaucerArcadeMachine machine, GoldSaucerArcadeRunSettings settings)
    {
        var enableFakeBreak = settings.EnableFakeBreak;
        if (ImGui.Checkbox($"{DependenciesStrings.TakeABreak}###GoldSaucerFakeBreak{(int)machine}", ref enableFakeBreak))
        {
            settings.EnableFakeBreak = enableFakeBreak;
            if (enableFakeBreak)
            {
                GoldSaucerArcadeFakeBreak.ResetPlayWindow(machine);
            }
            else
            {
                GoldSaucerArcadeFakeBreak.Clear(machine);
            }

            C.Save();
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(DependenciesStrings.AfterPlayingForAWhilePauseStartingNewGamesForAShortBreakCurr);

        if (!settings.EnableFakeBreak)
        {
            return;
        }

        if (GoldSaucerArcadeFakeBreak.TryGetStatusLine(machine, out var status))
        {
            SaucyTheme.TextDisabledWrapped(status);
        }

        ImGui.SetNextItemWidth(120f);
        var playMinutes = settings.FakeBreakPlayMinutes;
        if (ImGui.DragInt($"{DependenciesStrings.PlayTimeBeforeBreakMinutes}###GoldSaucerFakeBreakPlay{(int)machine}",
                ref playMinutes, 1f, 1, 24 * 60))
        {
            settings.FakeBreakPlayMinutes = playMinutes;
            C.Save();
        }

        ImGui.SetNextItemWidth(120f);
        var breakMinutes = settings.FakeBreakMinutes;
        if (ImGui.DragInt($"{DependenciesStrings.BreakLengthMinutes}###GoldSaucerFakeBreakLength{(int)machine}",
                ref breakMinutes, 1f, 1, 120))
        {
            settings.FakeBreakMinutes = breakMinutes;
            C.Save();
        }
    }
}
