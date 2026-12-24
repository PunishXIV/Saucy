using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Saucy.Arcade;
using Saucy.ChocoboRacing;
using Saucy.Framework;
using Saucy.KeyboundBrawler;
using Saucy.Resources.Core;
using Saucy.Resources.Games;
using Saucy.Resources.Triad;
using Saucy.TripleTriad;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
namespace Saucy;

public partial class PluginUI
{
    private const int ScheduleRows = 5;

    private NavItem _pickedGame = NavItem.TripleTriad;

    private void DrawHomeHeader()
    {
        const float mgpScale = 1.4f;
        var mgp = $"{_banner.Mgp:N0} MGP";
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var mgpWidth = ImGui.CalcTextSize(mgp).X * mgpScale;
        var stopWidth = ButtonWidth(CoreStrings.StopAllAutomation);
        var stopRight = Widgets.Available - Widgets.ThemeDotsWidth - spacing;
        DrawThemeDots(mgpWidth);

        var start = ImGui.GetCursorPos();
        ImGui.SetWindowFontScale(mgpScale);
        ImGui.TextColored(SaucyTheme.SectionTitle, mgp);
        ImGui.SetWindowFontScale(1f);
        if (mgpWidth + spacing + stopWidth <= stopRight)
        {
            ImGui.SameLine();
            ImGui.SetCursorPosX(start.X + stopRight - stopWidth);
        }

        if (Widgets.DangerButton($"{CoreStrings.StopAllAutomation}###SaucyStopAll"))
        {
            StopEverything();
        }

        if (_banner.SessionDelta > 0)
        {
            SaucyTheme.TextMuted(Loc.Format(CoreStrings.XThisSession, _banner.SessionDelta.ToString("N0")));
        }

        ImGui.Spacing();
    }

    private void DrawHomePanel()
    {
        DrawScheduleHeader();
        DrawSchedule();
        ImGui.Spacing();
        foreach (var group in Pages.Where(static page => page.Switch != null && page.Group != "GATES" && IsVisible(page)).GroupBy(static page => page.Group))
        {
            SaucyTheme.TextMuted(Loc.T(group.Key));
            DrawGameButtons(group.Key, [.. group]);
        }

        ImGui.Spacing();
        DrawPickedGame(Pages.First(page => page.Item == _pickedGame));
    }

    private static float ButtonWidth(string label) => ImGui.CalcTextSize(label).X + (ImGui.GetStyle().FramePadding.X * 2f);

    private static void DrawScheduleHeader()
    {
        var runner = Pages.First(static page => page.Item == NavItem.GateRunner).Switch!;
        var isRunning = runner.IsOn();
        var label = isRunning ? CoreStrings.StopGATERunner : CoreStrings.StartGATERunner;
        var start = ImGui.GetCursorPosX();
        var width = Widgets.Available;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(SaucyTheme.SectionTitle, CoreStrings.GATESchedule);
        if (ImGui.CalcTextSize(CoreStrings.GATESchedule).X + ImGui.GetStyle().ItemSpacing.X + ButtonWidth(label) <= width)
        {
            ImGui.SameLine();
            ImGui.SetCursorPosX(start + width - ButtonWidth(label));
        }

        if (isRunning ? Widgets.DangerButton($"{label}###SaucyHomeRunner") : Widgets.PrimaryButton($"{label}###SaucyHomeRunner"))
        {
            runner.Set(!isRunning);
        }
    }

    private void DrawSchedule()
    {
        var now = GoldSaucerGateTimeline.Now;
        var first = GoldSaucerGateTimeline.Current(now).Gate.Slot;
        var gates = Enumerable.Range(0, ScheduleRows)
            .Select(row => GoldSaucerGateTimeline.Predict(first + (row * GoldSaucerGateTimeline.SlotSeconds)))
            .Select(gate => (Gate: gate, Time: FormatTimelineStart(gate.Slot, now), Name: gate.Name.Localized, Plan: PlanFor(gate.Type))).ToArray();
        var timeWidth = gates.Max(static gate => ImGui.CalcTextSize(gate.Time).X);
        var nameWidth = gates.Max(static gate => ImGui.CalcTextSize(gate.Name).X);
        var planWidth = gates.Max(static gate => ImGui.CalcTextSize(gate.Plan.Text).X);

        var scale = ImGuiHelpers.GlobalScale;
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemSpacing with { Y = 3f * scale });
        for (var row = 0; row < gates.Length; row++)
        {
            DrawScheduleRow(gates[row], row == 0, timeWidth, nameWidth, planWidth);
        }
    }

    private void DrawScheduleRow(
        (TimelineGate Gate, string Time, string Name, (string Text, bool Plays) Plan) row, bool isCurrent, float timeWidth, float nameWidth, float planWidth)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var gap = 10f * scale;
        var padding = new Vector2(8f, 4f) * scale;
        var line = ImGui.GetTextLineHeight();
        var barHeight = 3f * scale;
        var size = new Vector2(Widgets.Available, (padding.Y * 2f) + line + (isCurrent ? line + (4f * scale) + barHeight : 0f));
        var min = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##SaucyGate{row.Gate.Slot}", size);
        var hovered = ImGui.IsItemHovered();
        var canPlay = GoldSaucerGateRunner.CanEverPlay(row.Gate.Type);

        var colors = Theme.Colors;
        var drawList = ImGui.GetWindowDrawList();
        void Text(float x, float y, Vector4 color, string text) => drawList.AddText(new(x, y), ImGui.GetColorU32(color), text);

        drawList.AddRectFilled(min, min + size, ImGui.GetColorU32(isCurrent ? colors.Accent.Main with { W = 0.18f } : colors.Panel), 3f * scale);
        if (hovered && canPlay)
        {
            drawList.AddRectFilled(min, min + size, ImGui.GetColorU32(colors.ControlHover with { W = 0.4f }), 3f * scale);
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        var left = min.X + padding.X;
        var right = min.X + size.X - padding.X;
        var top = min.Y + padding.Y;
        var nameLeft = left + timeWidth + gap;
        var planLeft = right - planWidth;
        var placeLeft = nameLeft + nameWidth + gap;
        var place = Shorten(row.Gate.Variant.Localized, planLeft - gap - placeLeft);
        Text(left, top, isCurrent ? colors.Accent.Bright : colors.Muted, row.Time);
        Text(nameLeft, top, isCurrent ? colors.Accent.Bright : colors.Text, Shorten(row.Name, planLeft - gap - nameLeft));
        Text(placeLeft, top, colors.Muted, place);
        Text(right - ImGui.CalcTextSize(row.Plan.Text).X, top,
            row.Plan.Plays && GoldSaucerGateRunner.IsRunning && !GoldSaucerGateRunner.PlaysTournamentsOnly ? colors.Accent.Bright : colors.Muted, row.Plan.Text);

        if (isCurrent)
        {
            var current = CurrentGate();
            Text(nameLeft, top + line, colors.Muted, Shorten(current.Countdown, right - nameLeft));
            var barMin = new Vector2(left, top + (line * 2f) + (4f * scale));
            var barMax = new Vector2(right, barMin.Y + barHeight);
            drawList.AddRectFilled(barMin, barMax, ImGui.GetColorU32(colors.Track), barHeight / 2f);
            drawList.AddRectFilled(barMin, barMax with { X = barMin.X + Math.Max(barHeight, (right - left) * Math.Clamp(current.Done, 0f, 1f)) },
                ImGui.GetColorU32(colors.Accent.Bright), barHeight / 2f);
        }

        if (hovered)
        {
            var hints = new List<string>();
            if (place != row.Gate.Variant.Localized)
            {
                hints.Add($"{row.Name} \u2022 {row.Gate.Variant.Localized}");
            }

            if (canPlay)
            {
                hints.Add(CoreStrings.ClickToPlayOrSkipThisGATE);
            }

            if (hints.Count > 0)
            {
                ImGui.SetTooltip(string.Join('\n', hints));
            }
        }

        if (clicked && canPlay)
        {
            TogglePlan(row.Gate.Type);
        }
    }

    private static (string Text, bool Plays) PlanFor(Module.GateType type) =>
        !GoldSaucerGateRunner.CanEverPlay(type) ? (CoreStrings.NotSupported, false)
        : GoldSaucerGateRunner.IsChosen(type) ? (CoreStrings.PlaysIt, true)
        : NeedsBossMod(type) ? (CoreStrings.NeedsBossMod, false)
        : (CoreStrings.Skipped, false);

    private static bool NeedsBossMod(Module.GateType type) =>
        type == Module.GateType.SliceIsRight && C.IsModuleEnabled(ModuleNames.SliceIsRight) && !IPC.BossMod.IsInstalled;

    private void TogglePlan(Module.GateType type)
    {
        if (NeedsBossMod(type))
        {
            _selectedNav = NavItem.SliceIsRight;
            return;
        }

        var play = !GoldSaucerGateRunner.IsChosen(type);
        switch (type)
        {
            case Module.GateType.AirForceOne:
                C.SetModuleEnabled(ModuleNames.AirForceOne, play);
                break;
            case Module.GateType.SliceIsRight:
                C.GoldSaucerGates.SliceIsRightAutoMovement |= play;
                C.SetModuleEnabled(ModuleNames.SliceIsRight, play);
                break;
            case Module.GateType.AnyWayTheWindBlows:
                C.GoldSaucerGates.WindBlowsAutoMovement |= play;
                C.SetModuleEnabled(ModuleNames.AnyWayTheWindBlows, play);
                break;
        }

        C.Save();
    }

    private void DrawGameButtons(string group, Page[] games)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var widest = games.Max(static page => ImGui.CalcTextSize(Loc.T(page.Label)).X) + (16f * scale);
        var columns = Math.Clamp((int)(Widgets.Available / widest), 2, 3);
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.CellPadding, new Vector2(2f * scale));
        using var table = ImRaii.Table($"##SaucyHome{group}", columns, ImGuiTableFlags.SizingStretchSame, new Vector2(Widgets.Available, 0f));
        if (!table)
        {
            return;
        }

        foreach (var page in games)
        {
            ImGui.TableNextColumn();
            var isOn = page.Switch!.IsOn();
            var done = isOn ? RunProgress(page.Item)?.Done ?? 0f : 0f;
            if (Widgets.Block($"##SaucyHome{page.Item}", string.Empty, 28f * scale, isOn ? Theme.Colors.Accent.Bright : null, done, _pickedGame == page.Item))
            {
                _pickedGame = page.Item;
                page.Switch.Set(!isOn);
            }

            var min = ImGui.GetItemRectMin();
            var size = ImGui.GetItemRectSize();
            var label = Loc.T(page.Label);
            var shown = Shorten(label, size.X - (8f * scale));
            var pos = min + ((size - ImGui.CalcTextSize(shown)) / 2f);
            ImGui.GetWindowDrawList().AddText(done > 0f ? pos with { Y = pos.Y - (2f * scale) } : pos,
                ImGui.GetColorU32(isOn ? Theme.Colors.Accent.Bright : Theme.Colors.Text), shown);
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (shown != label)
                {
                    ImGui.SetTooltip(label);
                }
            }
        }
    }

    private void DrawPickedGame(Page page) =>
        SaucyTheme.DrawCard(null, null, () =>
        {
            var label = Loc.T(page.Label);
            var progress = page.Switch!.IsOn() ? RunProgress(page.Item)?.Text : null;
            var state = progress ?? Loc.T(page.Subtitle);
            var start = ImGui.GetCursorPosX();
            var width = Widgets.Available;
            ImGui.TextColored(SaucyTheme.SectionTitle, label);
            if (state.Length > 0)
            {
                var stateWidth = ImGui.CalcTextSize(state).X;
                if (ImGui.CalcTextSize(label).X + ImGui.GetStyle().ItemSpacing.X + stateWidth <= width)
                {
                    ImGui.SameLine();
                    ImGui.SetCursorPosX(start + width - stateWidth);
                }

                ImGui.TextColored(progress != null ? SaucyTheme.BodyTextAccent : SaucyTheme.TextMutedColor, state);
            }

            DrawPickedGameCount(page.Item);
            if (ImGui.Button($"{CoreStrings.AllSettings}###SaucyHomeSettings"))
            {
                _selectedNav = page.Item;
            }
        });

    private static void DrawPickedGameCount(NavItem item)
    {
        switch (item)
        {
            case NavItem.OutOnALimb: GoldSaucerRunSettingsUi.DrawMatchCount(GoldSaucerArcadeMachine.Limb); break;
            case NavItem.FinerMiner: GoldSaucerRunSettingsUi.DrawMatchCount(GoldSaucerArcadeMachine.Miner); break;
            case NavItem.CuffACur: GoldSaucerRunSettingsUi.DrawMatchCount(GoldSaucerArcadeMachine.Cuff); break;
            case NavItem.CrystalTowerStriker: GoldSaucerRunSettingsUi.DrawMatchCount(GoldSaucerArcadeMachine.Striker); break;
            case NavItem.MonsterToss: GoldSaucerRunSettingsUi.DrawMatchCount(GoldSaucerArcadeMachine.Toss); break;
            case NavItem.MooglesPaw: GoldSaucerRunSettingsUi.DrawMatchCount(GoldSaucerArcadeMachine.Paw); break;
            case NavItem.TripleTriad when TriadRunSession.PlayXTimes: TriadSettingsUi.DrawMatchCount(); break;
            case NavItem.KeyboundBrawler: DrawBrawlerMatchCount(); break;
            case NavItem.ChocoboRacing when C.ChocoboRacing.RankGoal == 0: DrawRaceCount(); break;
            case NavItem.Mahjong: DrawMahjongAmount(); break;
        }
    }

    private static string Shorten(string text, float room)
    {
        if (ImGui.CalcTextSize(text).X <= room)
        {
            return text;
        }

        var length = text.Length;
        while (length > 0 && ImGui.CalcTextSize($"{text[..length]}...").X > room)
        {
            length--;
        }

        return length == 0 ? string.Empty : $"{text[..length]}...";
    }

    private static (string Text, float Done)? RunProgress(NavItem item)
    {
        return item switch
        {
            NavItem.OutOnALimb => Machine(GoldSaucerArcadeMachine.Limb),
            NavItem.FinerMiner => Machine(GoldSaucerArcadeMachine.Miner),
            NavItem.CuffACur => Machine(GoldSaucerArcadeMachine.Cuff),
            NavItem.CrystalTowerStriker => Machine(GoldSaucerArcadeMachine.Striker),
            NavItem.MonsterToss => Machine(GoldSaucerArcadeMachine.Toss),
            NavItem.MooglesPaw => Machine(GoldSaucerArcadeMachine.Paw),
            NavItem.TripleTriad when TriadRunSession.PlayXTimes => Left(
                C.TriadWinsOnly ? GamesStrings.WinsLeftThisSessionX : TriadStrings.MatchesLeftThisSessionX,
                TriadRunSession.NumberOfTimes, TriadRunSession.SessionInitialPlayCount),
            NavItem.KeyboundBrawler when C.KeyboundBrawlerPlayXTimes => Left(
                TriadStrings.MatchesLeftThisSessionX, KeyboundBrawlerAutomation.RemainingMatches, C.KeyboundBrawlerMatchCount),
            NavItem.ChocoboRacing when C.ChocoboRacing.RankGoal == 0 => Left(
                C.ChocoboRacing.WinsOnly ? GamesStrings.WinsLeftThisSessionX : GamesStrings.RacesLeftThisSessionX,
                ChocoboRacingSession.RemainingRaces, C.ChocoboRacing.RaceCount),
            NavItem.Mahjong when MahjongCfg.StopByTime => Left(
                GamesStrings.MinutesLeftThisSessionX, Mahjong.MahjongSession.MinutesLeft, MahjongCfg.MinutesToPlay),
            NavItem.Mahjong => Left(
                MahjongCfg.WinsOnly ? GamesStrings.WinsLeftThisSessionX : GamesStrings.MatchesLeftThisSessionX,
                Mahjong.MahjongSession.RemainingMatches, MahjongCfg.MatchCount),
            _ => null
        };

        static (string, float)? Machine(GoldSaucerArcadeMachine machine) =>
            GoldSaucerArcadeRunSession.PlayXTimes(machine)
                ? Left(TriadStrings.MatchesLeftThisSessionX, GoldSaucerArcadeRunSession.GetRemaining(machine),
                    GoldSaucerArcadeRunSession.GetSettings(machine).MatchCount)
                : null;

        static (string, float)? Left(string text, int left, int total) =>
            (Loc.Format(text, Math.Max(0, left)), Math.Clamp(1f - left / (float)Math.Max(1, total), 0f, 1f));
    }

    private static string FormatStatus(BannerInfo info) =>
        info.ModuleStatus == ModuleDisplayNames.Idle
            ? Loc.T(ModuleDisplayNames.Idle)
            : Loc.Format(CoreStrings.EnabledX, Loc.T(info.ModuleStatus));

    private static void DrawSettingsPanel()
    {
        SaucyTheme.DrawCard(CoreStrings.Language, null, DrawLanguageSelector);
        SaucyTheme.DrawCard(null, null, () => ImGui.TextDisabled(CoreStrings.DesignedByWah));
    }
}
