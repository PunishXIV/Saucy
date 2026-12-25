using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Saucy.Resources.Dependencies;
using Saucy.Resources.Games;
using Saucy.Resources.Triad;
using System;
namespace Saucy;

internal static class GoldSaucerRunSettingsUi
{
    internal const float CompactCountInputWidth = 56f;
    internal const int MaxCount = 99999;

    private static readonly int[] DraftMatchCounts = Array.ConvertAll(GoldSaucerArcadeMachineHelper.All, static _ => 1);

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
        SaucyTheme.DrawSection(TriadStrings.RunMode, null, () => DrawRunMode(machine, moduleBlurb));
        SaucyTheme.DrawSection("AutoRetainer", null, () => DrawAutoRetainerIntegration(machine));
    }

    private static void DrawRunMode(GoldSaucerArcadeMachine machine, string moduleBlurb)
    {
        ImGui.TextWrapped(moduleBlurb);
        ImGui.Dummy(new(0, 4));

        var settings = GoldSaucerArcadeRunSession.GetSettings(machine);
        DrawMatchCount(machine);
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
            var remaining = GoldSaucerArcadeMachineHelper.IsEnabled(machine)
                ? GoldSaucerArcadeRunSession.GetRemaining(machine)
                : Math.Max(1, settings.MatchCount);
            SaucyTheme.TextDisabledWrapped(Loc.Format(TriadStrings.MatchesLeftThisSessionX, remaining));
        }

        DrawMgpStop(settings.MgpStop, $"GoldSaucer{(int)machine}");

        ImGui.Dummy(new(0, 4));
        DrawFakeBreakSettings(machine, settings);
    }

    public static void DrawMatchCount(GoldSaucerArcadeMachine machine)
    {
        var settings = GoldSaucerArcadeRunSession.GetSettings(machine);
        var playFixedCount = settings.PlayXTimes;
        if (Widgets.CheckRow(TriadStrings.FixedMatchCount, ref playFixedCount))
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
            return;
        }

        var count = Math.Max(1, settings.MatchCount);
        if (Widgets.NumberRow(TriadStrings.HowManyTimes, ref count, 1, MaxCount))
        {
            ApplyMatchCount(machine, settings, count);
        }

        DraftMatchCounts[(int)machine] = count;
    }

    public static void DrawMgpStop(MgpStopSettings settings, string id)
    {
        var enabled = settings.Enabled;
        if (Widgets.CheckRow(DependenciesStrings.StopWhenMGPReaches, ref enabled))
        {
            settings.Enabled = enabled;
            C.Save();
        }

        if (!settings.Enabled)
        {
            return;
        }

        using var indent = ImRaii.PushIndent();
        ImGui.SetNextItemWidth(CompactCountInputWidth * 2 * ImGuiHelpers.GlobalScale);
        var target = settings.Target;
        if (ImGui.InputInt($"###{id}MgpTarget", ref target))
        {
            settings.Target = Math.Clamp(target, 1, MgpStopSettings.MaxMgp);
            C.Save();
        }
    }

    private static void DrawAutoRetainerIntegration(GoldSaucerArcadeMachine machine)
    {
        var settings = GoldSaucerArcadeRunSession.GetSettings(machine);
        var bellTrips = settings.RetainerBellTrips;
        if (Widgets.SwitchRow(DependenciesStrings.VisitASummoningBellWhenRetainersAreReady, ref bellTrips, DependenciesStrings.BellTripArcadeHelp))
        {
            settings.RetainerBellTrips = bellTrips;
            C.Save();
        }

        if (AutoRetainerPause.IsHandling)
        {
            SaucyTheme.TextDisabledWrapped(DependenciesStrings.WaitingForAutoRetainer);
        }
        else if (RetainerBellTrip.IsActive)
        {
            SaucyTheme.TextDisabledWrapped(GamesStrings.VisitingASummoningBell);
        }

        ImGui.Dummy(new(0, 4));
        PluginDependenciesUi.Draw(
            DependenciesStrings.OptionalPluginForRetainerVentureAutomation,
            [
                PluginDependenciesUi.AutoRetainerPlugin(DependenciesStrings.CollectsAndReassignsRetainerVenturesSaucyEnablesItAtTheBellA),
                PluginDependenciesUi.MappingTheRealmPlugin(DependenciesStrings.WalksToTheNearestSummoningBellAndBack)
            ]);
    }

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
        if (Widgets.SwitchRow(DependenciesStrings.TakeABreak, ref enableFakeBreak, DependenciesStrings.AfterPlayingForAWhilePauseStartingNewGamesForAShortBreakCurr))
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

        if (!settings.EnableFakeBreak)
        {
            return;
        }

        if (GoldSaucerArcadeFakeBreak.TryGetStatusLine(machine, out var status))
        {
            SaucyTheme.TextDisabledWrapped(status);
        }

        var playMinutes = settings.FakeBreakPlayMinutes;
        if (Widgets.NumberRow(DependenciesStrings.PlayTimeBeforeBreakMinutes, ref playMinutes, 1, 24 * 60))
        {
            settings.FakeBreakPlayMinutes = playMinutes;
            C.Save();
        }

        var breakMinutes = settings.FakeBreakMinutes;
        if (Widgets.NumberRow(DependenciesStrings.BreakLengthMinutes, ref breakMinutes, 1, 120))
        {
            settings.FakeBreakMinutes = breakMinutes;
            C.Save();
        }
    }
}
