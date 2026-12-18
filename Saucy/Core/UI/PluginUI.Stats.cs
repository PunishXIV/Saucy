using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Saucy.Resources.Core;
using Saucy.Resources.Games;
using Saucy.Resources.Stats;
using Saucy.Resources.Triad;
using System;
using System.Linq;
using System.Numerics;
namespace Saucy;

public partial class PluginUI
{
    private void DrawStatsTab()
    {
        DrawStatsToolbar();

        (var life, var sess) = (C.Stats, C.SessionStats);

        DrawStatsCard(CoreStrings.TripleTriad, TriadHeadline(life), () => DrawTriadRows(life, sess));
        DrawStatsCard(GamesStrings.OpenTournament,
            life.TournamentsPlayed == 0 ? StatsStrings.NoTournamentsPlayed : Loc.Format(StatsStrings.XTournaments, life.TournamentsPlayed.ToString("N0")),
            () => DrawTournamentRows(life, sess));
        DrawStatsCard(GamesStrings.BattlehallCup,
            life.CupMatches == 0 ? StatsStrings.NoCupMatchesPlayed : Loc.Format(StatsStrings.XCupMatches, life.CupMatches.ToString("N0")),
            () => DrawCupRows(life, sess));
        DrawStatsCard(CoreStrings.CuffACur, CuffHeadline(life), () => DrawCuffRows(life, sess));
        DrawStatsCard(CoreStrings.OutOnALimb, LimbHeadline(life), () => DrawLimbRows(life, sess));
        DrawStatsCard(Loc.T(ModuleDisplayNames.FinerMiner), MinerHeadline(life), () => DrawMinerRows(life, sess));
        DrawMachineCard(GoldSaucerArcadeMachine.Striker, static stats => (stats.StrikerGamesPlayed, stats.StrikerMGP));
        DrawMachineCard(GoldSaucerArcadeMachine.Toss, static stats => (stats.TossGamesPlayed, stats.TossMGP));
        DrawMachineCard(GoldSaucerArcadeMachine.Paw, static stats => (stats.PawGamesPlayed, stats.PawMGP));
        DrawStatsCard(CoreStrings.AirForceOne, AirForceHeadline(life), () => DrawAirForceRows(life, sess));
        DrawStatsCard(Loc.T(ModuleDisplayNames.KeyboundBrawler), BrawlerHeadline(life), () => DrawBrawlerRows(life, sess));
        DrawStatsCard(Loc.T(ModuleDisplayNames.ChocoboRacing), ChocoboRacingHeadline(life), () => DrawChocoboRacingRows(life, sess));
        DrawStatsCard(Loc.T(ModuleDisplayNames.Mahjong),
            life.MahjongMatches == 0 ? StatsStrings.NoGamesPlayed : Loc.Format(StatsStrings.XGames, life.MahjongMatches.ToString("N0")),
            () => DrawMahjongRows(life, sess));
    }

    private static void DrawStatsToolbar()
    {
        ImGui.TextDisabled(StatsStrings.HoldCtrlToResetStats);
        ImGui.SameLine();
        var lifeLbl = StatsStrings.ResetLifetime;
        var sessLbl = StatsStrings.ResetSession;
        var pad = ImGui.GetStyle().FramePadding.X * 2f;
        var lifeW = ImGui.CalcTextSize(lifeLbl).X + pad;
        var sessW = ImGui.CalcTextSize(sessLbl).X + pad;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var rightX = ImGui.GetWindowContentRegionMax().X - lifeW - sessW - spacing;
        if (rightX > ImGui.GetCursorPosX())
        {
            ImGui.SetCursorPosX(rightX);
        }
        using var disabled = ImRaii.Disabled(!ImGui.GetIO().KeyCtrl);
        if (ImGui.Button(lifeLbl))
        {
            C.Stats = new();
            C.Save();
        }
        ImGui.SameLine();
        if (ImGui.Button(sessLbl))
        {
            C.SessionStats = new();
            C.SessionStartTime = DateTime.UtcNow;
            StatsSessionClock.ResetAll();
        }
        ImGui.Dummy(new(0, 2));
    }

    private static string TriadHeadline(Stats s)
    {
        if (s.GamesPlayedWithSaucy == 0)
        {
            return StatsStrings.NoGamesPlayed;
        }
        var pct = Math.Round(s.GamesWonWithSaucy / (double)s.GamesPlayedWithSaucy * 100, 1);
        return Loc.Format(StatsStrings.XGamesXWin, s.GamesPlayedWithSaucy.ToString("N0"), pct);
    }

    private static string CuffHeadline(Stats s) =>
        s.CuffGamesPlayed == 0 ? StatsStrings.NoGamesPlayed : Loc.Format(StatsStrings.XGames, s.CuffGamesPlayed.ToString("N0"));

    private static string LimbHeadline(Stats s) =>
        s.LimbGamesPlayed == 0 ? StatsStrings.NoGamesPlayed : Loc.Format(StatsStrings.XGames, s.LimbGamesPlayed.ToString("N0"));

    private static string MinerHeadline(Stats s) =>
        s.MinerGamesPlayed == 0 ? StatsStrings.NoGamesPlayed : Loc.Format(StatsStrings.XGames, s.MinerGamesPlayed.ToString("N0"));

    private static string AirForceHeadline(Stats s) =>
        s.AirForceGamesPlayed == 0 ? StatsStrings.NoGamesPlayed : Loc.Format(StatsStrings.XGames, s.AirForceGamesPlayed.ToString("N0"));

    private static string BrawlerHeadline(Stats s) =>
        s.BrawlerGamesPlayed == 0 ? StatsStrings.NoGamesPlayed : Loc.Format(StatsStrings.XGames, s.BrawlerGamesPlayed.ToString("N0"));

    private static string ChocoboRacingHeadline(Stats s) =>
        s.ChocoboRacesRun == 0 ? StatsStrings.NoRacesRun : Loc.Format(StatsStrings.XRaces, s.ChocoboRacesRun.ToString("N0"));

    private static void DrawTriadRows(Stats life, Stats sess)
    {
        if (life.GamesPlayedWithSaucy > 0)
        {
            Widgets.Bar(life.GamesWonWithSaucy / (float)life.GamesPlayedWithSaucy, Widgets.Available, Theme.Colors.Accent.Bright);
        }

        using var table = ImRaii.Table("##stats_triad", 4, ImGuiTableFlags.NoBordersInBody | ImGuiTableFlags.SizingStretchProp);
        if (!table)
        {
            return;
        }
        StatsHeader();
        StatsRow(StatsStrings.Games, life.GamesPlayedWithSaucy, sess.GamesPlayedWithSaucy,
            perHour: SessionCountPerHour(sess.GamesPlayedWithSaucy, StatsSessionClock.GetTriadElapsedHours()));
        StatsRow(StatsStrings.Wins, life.GamesWonWithSaucy, sess.GamesWonWithSaucy);
        StatsRow(StatsStrings.Losses, life.GamesLostWithSaucy, sess.GamesLostWithSaucy);
        StatsRow(StatsStrings.Draws, life.GamesDrawnWithSaucy, sess.GamesDrawnWithSaucy);
        StatsRow(StatsStrings.CardsWon, life.CardsDroppedWithSaucy, sess.CardsDroppedWithSaucy);
        StatsRow(StatsStrings.CardResaleValue, $"{GetDroppedCardValues(life):N0}", $"{GetDroppedCardValues(sess):N0}");
        StatsRow(StatsStrings.MGPWon, $"{life.MGPWon:N0}", $"{sess.MGPWon:N0}", true,
            perHour: SessionMgpPerHour(sess.MGPWon, StatsSessionClock.GetTriadElapsedHours()));

        (var lifeNpc, var lifeNpcTip) = TopNpcCell(life);
        (var sessNpc, var sessNpcTip) = TopNpcCell(sess);
        StatsRow(StatsStrings.MostPlayedNPC, lifeNpc, sessNpc, tooltipLife: lifeNpcTip, tooltipSess: sessNpcTip);

        (var lifeCard, var lifeCardTip) = TopCardCell(life);
        (var sessCard, var sessCardTip) = TopCardCell(sess);
        StatsRow(StatsStrings.MostWonCard, lifeCard, sessCard, tooltipLife: lifeCardTip, tooltipSess: sessCardTip);
    }

    private static void DrawTournamentRows(Stats life, Stats sess)
    {
        using var table = ImRaii.Table("##stats_tournament", 4, ImGuiTableFlags.NoBordersInBody | ImGuiTableFlags.SizingStretchProp);
        if (!table)
        {
            return;
        }
        StatsHeader();
        StatsRow(StatsStrings.Tournaments, life.TournamentsPlayed, sess.TournamentsPlayed);
        StatsRow(StatsStrings.FirstPlaces, life.TournamentFirstPlaces, sess.TournamentFirstPlaces);
        StatsRow(StatsStrings.TopThreePlaces, life.TournamentTopThrees, sess.TournamentTopThrees);
        StatsRow(StatsStrings.MGPWon, life.TournamentMGP, sess.TournamentMGP, true);
    }

    private static void DrawCupRows(Stats life, Stats sess)
    {
        using var table = ImRaii.Table("##stats_cup", 4, ImGuiTableFlags.NoBordersInBody | ImGuiTableFlags.SizingStretchProp);
        if (!table)
        {
            return;
        }
        StatsHeader();
        StatsRow(StatsStrings.Games, life.CupMatches, sess.CupMatches);
        StatsRow(StatsStrings.Wins, life.CupWins, sess.CupWins);
        StatsRow(StatsStrings.CupPoints, life.CupPoints, sess.CupPoints);
    }

    private static void DrawCuffRows(Stats life, Stats sess)
    {
        using var table = ImRaii.Table("##stats_cuff", 4, ImGuiTableFlags.NoBordersInBody | ImGuiTableFlags.SizingStretchProp);
        if (!table)
        {
            return;
        }
        StatsHeader();
        StatsRow(StatsStrings.Games, life.CuffGamesPlayed, sess.CuffGamesPlayed,
            perHour: SessionCountPerHour(sess.CuffGamesPlayed, StatsSessionClock.GetCuffElapsedHours()));
        StatsRow(StatsStrings.Bruisings, life.CuffBruisings, sess.CuffBruisings);
        StatsRow(StatsStrings.Punishings, life.CuffPunishings, sess.CuffPunishings);
        StatsRow(StatsStrings.Brutals, life.CuffBrutals, sess.CuffBrutals);
        StatsRow(StatsStrings.MGPWon, $"{life.CuffMGP:N0}", $"{sess.CuffMGP:N0}", true,
            perHour: SessionMgpPerHour(sess.CuffMGP, StatsSessionClock.GetCuffElapsedHours()));
    }

    private static void DrawLimbRows(Stats life, Stats sess)
    {
        using var table = ImRaii.Table("##stats_limb", 4, ImGuiTableFlags.NoBordersInBody | ImGuiTableFlags.SizingStretchProp);
        if (!table)
        {
            return;
        }
        StatsHeader();
        StatsRow(StatsStrings.Games, life.LimbGamesPlayed, sess.LimbGamesPlayed,
            perHour: SessionCountPerHour(sess.LimbGamesPlayed, StatsSessionClock.GetLimbElapsedHours()));
        StatsRow(StatsStrings.MGPWon, $"{life.LimbMGP:N0}", $"{sess.LimbMGP:N0}", true,
            perHour: SessionMgpPerHour(sess.LimbMGP, StatsSessionClock.GetLimbElapsedHours()));
    }

    private static void DrawMinerRows(Stats life, Stats sess)
    {
        using var table = ImRaii.Table("##stats_miner", 4, ImGuiTableFlags.NoBordersInBody | ImGuiTableFlags.SizingStretchProp);
        if (!table)
        {
            return;
        }
        StatsHeader();
        StatsRow(StatsStrings.Games, life.MinerGamesPlayed, sess.MinerGamesPlayed,
            perHour: SessionCountPerHour(sess.MinerGamesPlayed, StatsSessionClock.GetMinerElapsedHours()));
        StatsRow(StatsStrings.MGPWon, $"{life.MinerMGP:N0}", $"{sess.MinerMGP:N0}", true,
            perHour: SessionMgpPerHour(sess.MinerMGP, StatsSessionClock.GetMinerElapsedHours()));
    }

    private static void DrawMachineCard(GoldSaucerArcadeMachine machine, Func<Stats, (int Games, int Mgp)> read)
    {
        var (life, sess) = (read(C.Stats), read(C.SessionStats));
        DrawStatsCard(Loc.T(GoldSaucerArcadeMachineHelper.GetDisplayName(machine)),
            life.Games == 0 ? StatsStrings.NoGamesPlayed : Loc.Format(StatsStrings.XGames, life.Games.ToString("N0")),
            () =>
            {
                using var table = ImRaii.Table($"##stats_{machine}", 4, ImGuiTableFlags.NoBordersInBody | ImGuiTableFlags.SizingStretchProp);
                if (!table)
                {
                    return;
                }

                var hours = StatsSessionClock.GetMachineElapsedHours(machine);
                StatsHeader();
                StatsRow(StatsStrings.Games, life.Games, sess.Games, perHour: SessionCountPerHour(sess.Games, hours));
                StatsRow(StatsStrings.MGPWon, $"{life.Mgp:N0}", $"{sess.Mgp:N0}", true, perHour: SessionMgpPerHour(sess.Mgp, hours));
            });
    }

    private static void DrawAirForceRows(Stats life, Stats sess)
    {
        using var table = ImRaii.Table("##stats_airforce", 4, ImGuiTableFlags.NoBordersInBody | ImGuiTableFlags.SizingStretchProp);
        if (!table)
        {
            return;
        }
        StatsHeader();
        StatsRow(StatsStrings.Games, life.AirForceGamesPlayed, sess.AirForceGamesPlayed,
            perHour: SessionCountPerHour(sess.AirForceGamesPlayed, StatsSessionClock.GetAirForceElapsedHours()));
        StatsRow(StatsStrings.MGPWon, $"{life.AirForceMGP:N0}", $"{sess.AirForceMGP:N0}", true,
            perHour: SessionMgpPerHour(sess.AirForceMGP, StatsSessionClock.GetAirForceElapsedHours()));
    }

    private static void DrawBrawlerRows(Stats life, Stats sess)
    {
        using var table = ImRaii.Table("##stats_brawler", 4, ImGuiTableFlags.NoBordersInBody | ImGuiTableFlags.SizingStretchProp);
        if (!table) return;
        StatsHeader();
        var hours = StatsSessionClock.GetBrawlerElapsedHours();
        StatsRow(StatsStrings.Games, life.BrawlerGamesPlayed, sess.BrawlerGamesPlayed,
            perHour: SessionCountPerHour(sess.BrawlerGamesPlayed, hours));
        StatsRow(StatsStrings.MGPWon, life.BrawlerMGP, sess.BrawlerMGP, true,
            perHour: SessionMgpPerHour(sess.BrawlerMGP, hours));
        StatsRow(StatsStrings.MGCWon, life.BrawlerMGC, sess.BrawlerMGC, true,
            perHour: SessionCountPerHour(sess.BrawlerMGC, hours));
    }

    private static void DrawChocoboRacingRows(Stats life, Stats sess)
    {
        using var table = ImRaii.Table("##stats_chocobo_racing", 4, ImGuiTableFlags.NoBordersInBody | ImGuiTableFlags.SizingStretchProp);
        if (!table) return;
        StatsHeader();
        var hours = StatsSessionClock.GetChocoboRacingElapsedHours();
        StatsRow(StatsStrings.Races, life.ChocoboRacesRun, sess.ChocoboRacesRun,
            perHour: SessionCountPerHour(sess.ChocoboRacesRun, hours));
        StatsRow(StatsStrings.Wins, life.ChocoboRaceWins, sess.ChocoboRaceWins,
            perHour: SessionCountPerHour(sess.ChocoboRaceWins, hours));
        StatsRow(StatsStrings.MGPWon, life.ChocoboRaceMGP, sess.ChocoboRaceMGP, true,
            perHour: SessionMgpPerHour(sess.ChocoboRaceMGP, hours));
    }

    private static void DrawMahjongRows(Stats life, Stats sess)
    {
        using var table = ImRaii.Table("##stats_mahjong", 4, ImGuiTableFlags.NoBordersInBody | ImGuiTableFlags.SizingStretchProp);
        if (!table) return;
        StatsHeader();
        var hours = StatsSessionClock.GetMahjongElapsedHours();
        StatsRow(StatsStrings.Games, life.MahjongMatches, sess.MahjongMatches,
            perHour: SessionCountPerHour(sess.MahjongMatches, hours));
        StatsRow(StatsStrings.Wins, life.MahjongWins, sess.MahjongWins,
            perHour: SessionCountPerHour(sess.MahjongWins, hours));
    }

    private static (string display, string? tooltip) TopNpcCell(Stats s)
    {
        if (s.NPCsPlayed.Count == 0)
        {
            return ("\u2014", null);
        }
        var top = s.NPCsPlayed.OrderByDescending(x => x.Value).First();
        return ($"{top.Key} ({top.Value:N0})", Loc.Format(StatsStrings.XGamesVsX, top.Value.ToString("N0"), top.Key));
    }

    private static (string display, string? tooltip) TopCardCell(Stats s)
    {
        if (s.CardsWon.Count == 0)
        {
            return ("\u2014", null);
        }
        var top = s.CardsWon.OrderByDescending(x => x.Value).First();
        var name = TriadCardDB.Get().FindById((int)top.Key)?.Name ?? Loc.Format(TriadStrings.CardX, top.Key);
        return ($"{name} ({top.Value:N0})", Loc.Format(StatsStrings.XWonX, name, top.Value.ToString("N0")));
    }

    private static void StatsHeader()
    {
        ImGui.TableSetupColumn("Metric", ImGuiTableColumnFlags.WidthStretch, 0.30f);
        ImGui.TableSetupColumn("Lifetime", ImGuiTableColumnFlags.WidthStretch, 0.25f);
        ImGui.TableSetupColumn("Session", ImGuiTableColumnFlags.WidthStretch, 0.25f);
        ImGui.TableSetupColumn("Per Hour", ImGuiTableColumnFlags.WidthStretch, 0.20f);

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TableNextColumn();
        RightAlignCellText(StatsStrings.Lifetime, SaucyTheme.ColumnHeader);
        ImGui.TableNextColumn();
        RightAlignCellText(StatsStrings.Session, SaucyTheme.ColumnHeader);
        ImGui.TableNextColumn();
        RightAlignCellText(StatsStrings.PerHour, SaucyTheme.ColumnHeader);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(StatsStrings.SessionRateSinceTheFirstCountedGameOfThisMinigame);
        }
    }

    private static void StatsRow(string label, int life, int sess, bool accent = false, string? perHour = null) =>
        StatsRow(label, life.ToString("N0"), sess.ToString("N0"), accent, perHour: perHour);

    private static void StatsRow(string label, string life, string sess, bool accent = false,
        string? tooltipLife = null, string? tooltipSess = null, string? perHour = null)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextDisabled(label);

        var col = accent
            ? SaucyTheme.BodyTextAccent
            : SaucyTheme.BodyText;

        ImGui.TableNextColumn();
        RightAlignCellText(life, col);
        if (tooltipLife != null && ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(tooltipLife);
        }

        ImGui.TableNextColumn();
        RightAlignCellText(sess, col);
        if (tooltipSess != null && ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(tooltipSess);
        }

        ImGui.TableNextColumn();
        if (!string.IsNullOrEmpty(perHour))
        {
            RightAlignCellText(perHour, col);
        }
    }

    private static void RightAlignCellText(string text, Vector4 color)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var pad = ImGui.GetStyle().CellPadding;
        var avail = ImGui.GetContentRegionAvail();
        var tw = ImGui.CalcTextSize(text).X;
        var offset = Math.Max(0f, avail.X - tw - pad.X);
        if (offset > 0f)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + offset);
        }

        ImGui.TextColored(color, text);
    }

    private static void DrawStatsCard(string name, string subtitle, Action body) =>
        SaucyTheme.DrawCard(name, subtitle, body);

    private static string SessionMgpPerHour(int sessionMgp, double elapsedHours)
    {
        if (sessionMgp <= 0)
        {
            return "-";
        }

        return $"{(int)Math.Round(sessionMgp / elapsedHours):N0}";
    }

    private static string SessionCountPerHour(int sessionCount, double elapsedHours)
    {
        if (sessionCount <= 0)
        {
            return "-";
        }

        return $"{(int)Math.Round(sessionCount / elapsedHours):N0}";
    }

    private static int GetDroppedCardValues(Stats stat)
    {
        var output = 0;
        foreach (var card in stat.CardsWon)
        {
            output += GameCardDB.Get().FindById((int)card.Key)!.SaleValue * stat.CardsWon[card.Key];
        }
        return output;
    }
}
