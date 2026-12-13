using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Saucy.Resources.Games;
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

        SaucyTheme.DrawCard(GamesStrings.Options, null, () =>
        {
            for (var i = 0; i < GoldSaucerGateTimeline.Names.Length; i++)
            {
                var selected = (C.GoldSaucerGates.TimelineGateFilter & (1 << i)) != 0;
                if (ImGui.Checkbox($"{GoldSaucerGateTimeline.Names[i].Localized}###SaucyTimelineFilter{i}", ref selected))
                {
                    C.GoldSaucerGates.TimelineGateFilter ^= 1 << i;
                    _timelineRowsVisible = TimelineRowsPerPage;
                    C.Save();
                }
            }

            var notify = C.GoldSaucerGates.TimelineNotifyOnEntry;
            if (ImGui.Checkbox($"{GamesStrings.NotifyInChatWhenEntryOpens}###SaucyTimelineNotify", ref notify))
            {
                C.GoldSaucerGates.TimelineNotifyOnEntry = notify;
                C.Save();
            }

            if (notify)
            {
                using var _ = ImRaii.PushIndent();
                var sound = C.GoldSaucerGates.TimelineNotifySound;
                if (ImGui.Checkbox($"{GamesStrings.AlsoPlayASound}###SaucyTimelineSound", ref sound))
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
        var now = GoldSaucerGateTimeline.Now;
        var pinned = GoldSaucerGateTimeline.Current(now);
        SaucyTheme.DrawCard(pinned.State == TimelineState.Coming ? GamesStrings.ComingUp : GamesStrings.Now, null, () =>
        {
            ImGui.TextWrapped($"{pinned.Gate.Name.Localized} \u2022 {pinned.Gate.Variant.Localized}");
            var remaining = Math.Max(0, pinned.EndsAt - now);
            var countdown = $"{remaining / 60}:{remaining % 60:D2}";
            ImGui.TextDisabled($"{FormatTimelineStart(pinned.Gate.Slot, now)} \u2022 " + pinned.State switch
            {
                TimelineState.Entry => Loc.Format(GamesStrings.EntryClosesInX, countdown),
                TimelineState.InProgress => Loc.Format(GamesStrings.EndsInX, countdown),
                _ => Loc.Format(GamesStrings.StartsInX, countdown)
            });
            var total = pinned.State switch
            {
                TimelineState.Entry => pinned.Gate.EntrySeconds,
                TimelineState.InProgress => pinned.Gate.InProgressSeconds,
                _ => GoldSaucerGateTimeline.SlotSeconds
            };
            SaucyWidgets.ProgressBar(1f - (float)remaining / total);
        });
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
