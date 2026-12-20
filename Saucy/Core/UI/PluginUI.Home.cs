using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Saucy.Arcade;
using Saucy.ChocoboRacing;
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

    private void DrawHomePanel()
    {
        SaucyTheme.DrawCard(null, null, () =>
        {
            var start = ImGui.GetCursorPos();
            var width = ImGui.GetContentRegionAvail().X;
            ImGui.SetWindowFontScale(1.4f);
            var mgp = $"{_banner.Mgp:N0} MGP";
            var mgpWidth = ImGui.CalcTextSize(mgp).X;
            ImGui.TextColored(SaucyTheme.SectionTitle, mgp);
            ImGui.SetWindowFontScale(1f);
            if (_banner.SessionDelta > 0)
            {
                SaucyTheme.TextMuted(Loc.Format(CoreStrings.XThisSession, _banner.SessionDelta.ToString("N0")));
            }

            var end = ImGui.GetCursorPos();
            var style = ImGui.GetStyle();
            var buttonWidth = ImGui.CalcTextSize(CoreStrings.StopAllAutomation).X + style.FramePadding.X * 2f;
            var beside = width >= mgpWidth + buttonWidth + style.ItemSpacing.X;
            if (beside)
            {
                ImGui.SetCursorPos(start with { X = start.X + width - buttonWidth });
            }

            if (ImGui.Button($"{CoreStrings.StopAllAutomation}###SaucyStopAll"))
            {
                StopEverything();
            }

            if (beside)
            {
                ImGui.SetCursorPos(end with { Y = Math.Max(end.Y, ImGui.GetCursorPosY()) });
            }

            ImGui.Spacing();
            DrawGateSummary();
        });

        var games = Pages.Where(static page => page.Switch != null && IsVisible(page))
            .Select(static page => (Page: page, On: page.Switch!.IsOn())).ToArray();
        if (games.Any(static game => game.On))
        {
            ImGui.TextColored(SaucyTheme.SectionTitle, CoreStrings.SwitchedOn);
            using var card = Widgets.Card(highlighted: true);
            foreach (var (page, on) in games)
            {
                if (on)
                {
                    DrawRunningGame(page);
                }
            }
        }

        ImGui.TextColored(SaucyTheme.SectionTitle, CoreStrings.Minigames);
        DrawGameGrid(games);
    }

    private void DrawRunningGame(Page page)
    {
        var start = ImGui.GetCursorPos();
        var width = Widgets.Available;
        var label = Loc.T(page.Label);
        var progress = RunProgress(page.Item);
        var detail = progress?.Text ?? Loc.T(page.Subtitle);
        var iconWidth = ImGui.GetTextLineHeight() * 1.6f;
        var detailWidth = ImGui.CalcTextSize(detail).X;
        var sameLine = iconWidth + ImGui.CalcTextSize(label).X + ImGui.GetStyle().ItemSpacing.X * 2f + detailWidth <= width;

        if (ImGui.InvisibleButton($"##SaucyHomeOpen{page.Item}", new Vector2(width, ImGui.GetTextLineHeight())))
        {
            _selectedNav = page.Item;
        }

        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        ImGui.SetCursorPos(start);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(SaucyTheme.SectionTitle, page.Icon.ToIconString());
        }

        ImGui.SetCursorPos(start with { X = start.X + iconWidth });
        ImGui.TextColored(hovered ? SaucyTheme.BodyTextAccent : SaucyTheme.BodyText, label);
        if (detail.Length > 0)
        {
            if (sameLine)
            {
                ImGui.SetCursorPos(start with { X = start.X + width - detailWidth });
            }
            else
            {
                ImGui.SetCursorPosX(start.X + iconWidth);
            }

            using var color = ImRaii.PushColor(ImGuiCol.Text, SaucyTheme.TextMutedColor);
            if (sameLine)
            {
                ImGui.PushTextWrapPos(-1f);
                ImGui.TextUnformatted(detail);
                ImGui.PopTextWrapPos();
            }
            else
            {
                ImGui.TextWrapped(detail);
            }
        }

        if (progress is { } run)
        {
            Widgets.Bar(run.Done, width, Theme.Colors.Accent.Bright);
        }
    }

    private static void DrawGameGrid((Page Page, bool On)[] games)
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

            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (page.Subtitle != null)
                {
                    ImGui.SetTooltip(Loc.T(page.Subtitle));
                }
            }

            if (clicked)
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
        SaucyTheme.DrawCard(null, null, () =>
        {
            var dalamudTheme = C.UseDalamudTheme;
            if (Widgets.SwitchRow(CoreStrings.UseDalamudTheme, ref dalamudTheme))
            {
                Theme.UseDalamudTheme = C.UseDalamudTheme = dalamudTheme;
                C.Save();
            }

            ImGui.TextDisabled(CoreStrings.DesignedByWah);
        });
    }
}
