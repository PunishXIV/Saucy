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
        SaucyTheme.DrawCard(Loc.T("Run mode"), null, () => DrawRunMode(machine, moduleBlurb));
        SaucyTheme.DrawCard("AutoRetainer", Loc.T("Placed bell must be in range"), DrawAutoRetainerIntegration);
    }

    private static void DrawRunMode(GoldSaucerArcadeMachine machine, string moduleBlurb)
    {
        ImGui.TextWrapped(moduleBlurb);
        ImGui.Dummy(new(0, 4));

        var settings = GoldSaucerArcadeRunSession.GetSettings(machine);
        var playFixedCount = settings.PlayXTimes;
        if (ImGui.Checkbox($"{Loc.T("Fixed match count")}###GoldSaucerFixedCount{(int)machine}", ref playFixedCount))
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
                SaucyTheme.TextDisabledWrapped(Loc.T("No stop condition — runs until automation is disabled."));
            }

            SaucyTheme.TextDisabledWrapped(Loc.T("Stops queuing new games while Duty Finder is ready."));
        }
        else
        {
            ImGui.Text(Loc.T("How many times:"));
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
            SaucyTheme.TextDisabledWrapped(Loc.T("Matches left this session: {0}", remaining));
        }

        DrawMgpStop(settings.MgpStop, $"GoldSaucer{(int)machine}");

        ImGui.Dummy(new(0, 4));
        DrawFakeBreakSettings(machine, settings);
    }

    public static void DrawMgpStop(MgpStopSettings settings, string id)
    {
        var enabled = settings.Enabled;
        if (ImGui.Checkbox($"{Loc.T("Stop when MGP reaches")}###{id}MgpStop", ref enabled))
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
        if (ImGui.Checkbox($"{Loc.T("Pause when retainers are ready (bell nearby)")}###SaucyPauseForAutoRetainer", ref pause))
        {
            C.PauseForAutoRetainer = pause;
            C.Save();
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(Loc.T(
            "Cuff-a-Cur and Out on a Limb only. When a placed summoning bell is in range " +
            "and AutoRetainer reports retainers ready, Saucy finishes the current game, opens the bell, " +
            "waits for AutoRetainer to finish, then resumes."));

        if (!C.PauseForAutoRetainer)
        {
            return;
        }

        using var indent = ImRaii.PushIndent();

        if (AutoRetainerPause.IsHandling)
        {
            SaucyTheme.TextDisabledWrapped(Loc.T("Waiting for AutoRetainer…"));
        }
        else if (AutoRetainerPause.IsBlocking)
        {
            SaucyTheme.TextDisabledWrapped(Loc.T("Retainers ready — finishing current game…"));
        }
        else if (!AutoRetainerPause.HasBellInRange())
        {
            SaucyTheme.TextDisabledWrapped(Loc.T("No placed summoning bell in range."));
        }

        ImGui.Dummy(new(0, 4));
        PluginDependenciesUi.Draw(
            Loc.T("Optional plugin for retainer venture automation."),
            [AutoRetainerDependency()]);
    }

    private static PluginDependenciesUi.DependencyEntry AutoRetainerDependency() =>
        new(
            "AutoRetainer",
            IPCNames.AutoRetainer,
            Loc.T("Collects and reassigns retainer ventures. Saucy enables it at the bell automatically."),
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
        if (ImGui.Checkbox($"{Loc.T("Take a break")}###GoldSaucerFakeBreak{(int)machine}", ref enableFakeBreak))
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
        ImGuiComponents.HelpMarker(Loc.T(
            "After playing for a while, pause starting new games for a short break. Current games can still finish."));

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
        if (ImGui.DragInt($"{Loc.T("Play time before break (minutes)")}###GoldSaucerFakeBreakPlay{(int)machine}",
                ref playMinutes, 1f, 1, 24 * 60))
        {
            settings.FakeBreakPlayMinutes = playMinutes;
            C.Save();
        }

        ImGui.SetNextItemWidth(120f);
        var breakMinutes = settings.FakeBreakMinutes;
        if (ImGui.DragInt($"{Loc.T("Break length (minutes)")}###GoldSaucerFakeBreakLength{(int)machine}",
                ref breakMinutes, 1f, 1, 120))
        {
            settings.FakeBreakMinutes = breakMinutes;
            C.Save();
        }
    }
}
