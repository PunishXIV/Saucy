using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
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
using System.Text.RegularExpressions;
namespace Saucy;

public partial class PluginUI
{
    private static readonly Regex WordPattern = new(@"\s*(?:[\u3000-\u9FFF][ー・！]*|[^\s\-\u3000-\u9FFF]+-?|-)", RegexOptions.Compiled);

    private const int ScheduleRows = 5;

    private static readonly Page BreedingTile = new(NavItem.ChocoboBreeding, "", ModuleDisplayNames.ChocoboBreeding, FontAwesomeIcon.Egg,
        "Breed to pedigree 9 automatically", new(static () => ChocoboBreeding.BreedingRun.IsRunning, static _ => ChocoboBreeding.BreedingRun.Stop()));

    private static readonly Page[] TriadTiles =
    [
        new(NavItem.CardTour, "", "Card tour", FontAwesomeIcon.MapMarkedAlt, "win your missing cards from NPCs everywhere",
            RunSwitch(static () => TriadCardTour.IsRunning, TriadCardTour.Start, TriadCardTour.Stop)),
        new(NavItem.OpenTournament, "", "Open Tournament", FontAwesomeIcon.Users, "play tournaments while sign-up is open",
            RunSwitch(static () => GoldSaucerGateRunner.PlaysTournamentsOnly, static () => GoldSaucerGateRunner.Start(onlyTournaments: true), GoldSaucerGateRunner.Stop)),
        new(NavItem.BattlehallCup, "", "Battlehall cup", FontAwesomeIcon.Trophy, "sign up and play all your cup matches",
            RunSwitch(static () => TriadBattlehallCup.IsRunning, TriadBattlehallCup.Start, TriadBattlehallCup.Stop))
    ];

    private static GameSwitch RunSwitch(Func<bool> isRunning, Action start, Action stop) =>
        new(isRunning, on => (on ? start : stop)());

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
        ImGui.TextColored(SaucyTheme.SectionTitle, CoreStrings.Minigames);
        DrawGameGrid([.. Pages.Where(static page => page.Switch != null && page.Group is not ("GATES" or "CACTPOT"))
            .SelectMany(static page => page.Item switch
            {
                NavItem.TripleTriad => [page, .. TriadTiles],
                NavItem.ChocoboRacing => [page, BreedingTile],
                _ => new[] { page }
            })
            .Select(static page => (page, page.Switch!.IsOn()))]);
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
        var rightClicked = ImGui.IsItemClicked(ImGuiMouseButton.Right);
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
                hints.Add(CoreStrings.RightClickToOpenItsPage);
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
        else if (rightClicked && canPlay)
        {
            OpenPage(row.Gate.Type switch
            {
                Module.GateType.AirForceOne => NavItem.AirForceOne,
                Module.GateType.SliceIsRight => NavItem.SliceIsRight,
                _ => NavItem.AnyWayTheWindBlows
            });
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

    private void OpenPage(NavItem item)
    {
        (_selectedNav, SaucyWidgets.TabToOpen) = item switch
        {
            NavItem.ChocoboBreeding => (NavItem.ChocoboRacing, BreedingTab),
            NavItem.CardTour or NavItem.OpenTournament or NavItem.BattlehallCup => (NavItem.TripleTriad, TriadPlayTab),
            _ => (item, null)
        };
    }

    private void DrawGameGrid((Page Page, bool On)[] games)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var gap = Widgets.CardGap;
        var padding = 8f * scale;
        var iconSize = 34f * scale;
        var lineHeight = ImGui.GetTextLineHeight();
        var words = games.Select(static game => WordPattern.Matches(Loc.T(game.Page.Label)).Select(static match => match.Value).ToArray()).ToArray();
        var tileWidth = Math.Max(92f * scale, words.Max(static label => label.Max(static word => ImGui.CalcTextSize(word.Trim()).X)) + padding * 2f);
        var columns = Math.Clamp((int)((Widgets.Available + gap) / (tileWidth + gap)), 1, games.Length);
        tileWidth = (Widgets.Available - gap * (columns - 1)) / columns;
        var labels = words.Select(label => WrapLabel(label, tileWidth - padding * 2f)).ToArray();
        var labelGap = 5f * scale;
        var labelHeight = labels.Max(static lines => lines.Count) * lineHeight;
        var rows = (games.Length + columns - 1) / columns;
        var rowHeight = (ImGui.GetContentRegionAvail().Y - gap * (rows - 1)) / rows;
        var shrink = Math.Clamp((rowHeight - labelHeight) / (padding * 2f + iconSize + labelGap), 0.6f, 1f);
        padding *= shrink;
        iconSize *= shrink;
        labelGap *= shrink;
        var size = new Vector2(tileWidth, padding * 2f + iconSize + labelGap + labelHeight);

        var start = ImGui.GetCursorPos();
        var rounding = 8f * scale;
        for (var index = 0; index < games.Length; index++)
        {
            var (page, on) = games[index];
            ImGui.SetCursorPos(start + new Vector2(index % columns * (size.X + gap), index / columns * (size.Y + gap)));
            var min = ImGui.GetCursorScreenPos();
            var clicked = ImGui.InvisibleButton($"##SaucyHome{page.Item}", size);
            var rightClicked = ImGui.IsItemClicked(ImGuiMouseButton.Right);
            var hovered = ImGui.IsItemHovered();

            var drawList = ImGui.GetWindowDrawList();
            drawList.AddRectFilled(min, min + size, ImGui.GetColorU32(hovered ? Theme.Colors.Control : Theme.Colors.Panel), rounding);
            drawList.AddRect(min, min + size, ImGui.GetColorU32(on ? Theme.Colors.Accent.Bright : Theme.Colors.PanelBorder), rounding);
            Widgets.DrawIconTile(page.Icon, min + new Vector2((size.X - iconSize) / 2f, padding), iconSize, on ? 1f : 0f);
            var top = min.Y + padding + iconSize + labelGap;
            foreach (var line in labels[index])
            {
                drawList.AddText(new Vector2(min.X + (size.X - ImGui.CalcTextSize(line).X) / 2f, top), ImGui.GetColorU32(SaucyTheme.BodyText), line);
                top += lineHeight;
            }

            if (on && RunProgress(page.Item) is { } progress)
            {
                var barMin = new Vector2(min.X + rounding, min.Y + size.Y - (5f * scale));
                var barMax = new Vector2(min.X + size.X - rounding, barMin.Y + (3f * scale));
                drawList.AddRectFilled(barMin, barMax, ImGui.GetColorU32(Theme.Colors.Track), 1.5f * scale);
                drawList.AddRectFilled(barMin, barMax with { X = barMin.X + ((barMax.X - barMin.X) * progress.Done) },
                    ImGui.GetColorU32(Theme.Colors.Accent.Bright), 1.5f * scale);
            }

            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                var click = on ? CoreStrings.ClickToTurnOff : page == BreedingTile ? CoreStrings.ClickToSeeTheCostsAndStart : CoreStrings.ClickToTurnOn;
                string?[] hints = [Loc.T(page.Subtitle), on ? RunProgress(page.Item)?.Text : null, click,
                    page == BreedingTile && !on ? null : CoreStrings.RightClickToOpenItsPage];
                ImGui.SetTooltip(string.Join('\n', hints.Where(static hint => !string.IsNullOrEmpty(hint))));
            }

            if (rightClicked || (clicked && page == BreedingTile && !on))
            {
                OpenPage(page.Item);
            }
            else if (clicked)
            {
                page.Switch!.Set(!on);
            }
        }
    }

    private static List<string> WrapLabel(string[] words, float width)
    {
        var lines = new List<string> { "" };
        foreach (var word in words)
        {
            var longer = (lines[^1] + word).Trim();
            if (lines[^1].Length == 0 || ImGui.CalcTextSize(longer).X <= width)
            {
                lines[^1] = longer;
            }
            else
            {
                lines.Add(word.Trim());
            }
        }

        return lines;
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
