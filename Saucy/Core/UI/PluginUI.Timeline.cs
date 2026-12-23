using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Saucy.Resources.Games;
using Saucy.Resources.Stats;
using System;
using System.Globalization;
namespace Saucy;

public partial class PluginUI
{
    private const int TimelineRowsPerPage = 20;

    private int _timelineRowsVisible = TimelineRowsPerPage;

    private void DrawTimelinePanel()
    {
        var now = GoldSaucerGateTimeline.Now;
        var pinned = GoldSaucerGateTimeline.Current(now);

        DrawGateCard();
        SaucyTheme.DrawCard(StatsStrings.Tournaments, null, () => DrawTournamentTimes(now));

        SaucyTheme.DrawCard(GamesStrings.Options, null, () =>
        {
            for (var i = 0; i < GoldSaucerGateTimeline.Names.Length; i++)
            {
                var selected = (C.GoldSaucerGates.TimelineGateFilter & (1 << i)) != 0;
                if (Widgets.SwitchRow(GoldSaucerGateTimeline.Names[i].Localized, ref selected))
                {
                    C.GoldSaucerGates.TimelineGateFilter ^= 1 << i;
                    _timelineRowsVisible = TimelineRowsPerPage;
                    C.Save();
                }
            }

            var notify = C.GoldSaucerGates.TimelineNotifyOnEntry;
            if (Widgets.SwitchRow(GamesStrings.NotifyInChatWhenEntryOpens, ref notify))
            {
                C.GoldSaucerGates.TimelineNotifyOnEntry = notify;
                C.Save();
            }

            if (notify)
            {
                using var _ = ImRaii.PushIndent();
                var sound = C.GoldSaucerGates.TimelineNotifySound;
                if (Widgets.SwitchRow(GamesStrings.AlsoPlayASound, ref sound))
                {
                    C.GoldSaucerGates.TimelineNotifySound = sound;
                    C.Save();
                }

                if (sound)
                {
                    TriadSettingsUi.DrawSoundPicker();
                }
            }
        });

        SaucyTheme.DrawCard(GamesStrings.Upcoming, null, () => DrawUpcomingGates(pinned, now));
    }

    private static void DrawGateCard()
    {
        var gate = CurrentGate();
        SaucyTheme.DrawCard(gate.Heading, null, () =>
        {
            ImGui.TextWrapped(gate.Name);
            ImGui.TextDisabled($"{gate.Start} \u2022 {gate.Countdown}");
            Widgets.Bar(gate.Done, Widgets.Available, Theme.Colors.Accent.Bright);
        });
    }

    private static void DrawTournamentTimes(long now)
    {
        var (isCupHeld, cupChangesAt) = TriadBattlehallCup.GetSchedule(now);
        ImGui.TextWrapped(GamesStrings.OpenTournament);
        ImGui.TextDisabled(TriadOpenTournament.SignUpStatus);
        ImGui.TextWrapped(GamesStrings.BattlehallCup);
        ImGui.TextDisabled(Loc.Format(isCupHeld ? GamesStrings.RunsUntilX : GamesStrings.StartX, FormatTimelineStart(cupChangesAt, now)));
    }

    private static void DrawGateSummary()
    {
        var gate = CurrentGate();
        var width = ImGui.GetContentRegionAvail().X;
        var countdownWidth = ImGui.CalcTextSize(gate.Countdown).X;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var left = ImGui.GetCursorPosX();
        var sameLine = ImGui.CalcTextSize(gate.Heading).X + ImGui.CalcTextSize(gate.Name).X + countdownWidth + spacing * 3f <= width;
        ImGui.TextColored(SaucyTheme.SectionTitle, gate.Heading);
        if (sameLine)
        {
            ImGui.SameLine();
        }

        ImGui.TextWrapped(gate.Name);
        if (sameLine)
        {
            ImGui.SameLine();
            ImGui.SetCursorPosX(left + width - countdownWidth);
        }

        SaucyTheme.TextMuted(gate.Countdown);
        Widgets.Bar(gate.Done, Widgets.Available, Theme.Colors.Accent.Bright);
    }

    private static (string Heading, string Name, string Start, string Countdown, float Done) CurrentGate()
    {
        var now = GoldSaucerGateTimeline.Now;
        var pinned = GoldSaucerGateTimeline.Current(now);
        var remaining = Math.Max(0, pinned.EndsAt - now);
        var countdown = $"{remaining / 60}:{remaining % 60:D2}";
        var total = pinned.State switch
        {
            TimelineState.Entry => pinned.Gate.EntrySeconds,
            TimelineState.InProgress => pinned.Gate.InProgressSeconds,
            _ => GoldSaucerGateTimeline.SlotSeconds
        };
        return (
            pinned.State == TimelineState.Coming ? GamesStrings.ComingUp : GamesStrings.Now,
            $"{pinned.Gate.Name.Localized} \u2022 {pinned.Gate.Variant.Localized}",
            FormatTimelineStart(pinned.Gate.Slot, now),
            pinned.State switch
            {
                TimelineState.Entry => Loc.Format(GamesStrings.EntryClosesInX, countdown),
                TimelineState.InProgress => Loc.Format(GamesStrings.EndsInX, countdown),
                _ => Loc.Format(GamesStrings.StartsInX, countdown)
            },
            1f - (float)remaining / total);
    }

    private void DrawUpcomingGates(TimelinePinned pinned, long now)
    {
        if ((C.GoldSaucerGates.TimelineGateFilter & GoldSaucerGateTimeline.AllGateMask) == 0)
        {
            ImGui.TextDisabled(GamesStrings.SelectAtLeastOneGATEAbove);
            return;
        }

        var slot = pinned.Gate.Slot + GoldSaucerGateTimeline.SlotSeconds;
        var shown = 0;
        while (shown < _timelineRowsVisible)
        {
            var gate = GoldSaucerGateTimeline.Predict(slot);
            if (GoldSaucerGateTimeline.IsShown(C.GoldSaucerGates.TimelineGateFilter, gate))
            {
                ImGui.Separator();
                ImGui.TextWrapped($"{FormatTimelineStart(slot, now)}  {gate.Name.Localized}");
                ImGui.TextWrapped(gate.Variant.Localized);
                shown++;
            }

            slot += GoldSaucerGateTimeline.SlotSeconds;
        }

        if (ImGui.Button($"{Loc.Format(GamesStrings.ShowXMore, TimelineRowsPerPage)}###SaucyTimelineMore"))
        {
            _timelineRowsVisible += TimelineRowsPerPage;
        }
    }

    private static string FormatTimelineStart(long slot, long now)
    {
        var local = DateTimeOffset.FromUnixTimeSeconds(slot).ToLocalTime();
        return slot - now < 86400 ? local.ToString("t", CultureInfo.CurrentCulture) : local.ToString("ddd, MMM d, HH:mm", CultureInfo.CurrentCulture);
    }
}
