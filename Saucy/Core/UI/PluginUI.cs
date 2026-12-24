using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer;
using PunishLib.ImGuiMethods;
using Saucy.Arcade;
using Saucy.ChocoboRacing;
using Saucy.Framework;
using Saucy.Resources.Core;
using Saucy.Resources.Triad;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static ECommons.GenericHelpers;
namespace Saucy;

public unsafe partial class PluginUI : ThemedWindow
{
    private const long DeltaVisibleMs = 30_000;

    private const string KagekazuKofiUrl = "https://ko-fi.com/kagekazu";

    private const float NarrowWidth = 480f;

    private static readonly Page[] Pages =
    [
        new(NavItem.Home, "", "Home", FontAwesomeIcon.Home),

        new(NavItem.OutOnALimb, "MACHINES", ModuleDisplayNames.OutOnALimb, FontAwesomeIcon.Tree, "swing the hatchet",
            new(static () => C.IsModuleEnabled(ModuleNames.OutOnALimb), static on => P.LimbManager.SetEnabled(on),
                static () => GoldSaucerRunSettingsUi.CommitDraftMatchCount(GoldSaucerArcadeMachine.Limb),
                "Walk up to the Out on a Limb machine, set how many games to play, and Saucy runs them.")),
        new(NavItem.FinerMiner, "MACHINES", ModuleDisplayNames.FinerMiner, FontAwesomeIcon.Gem, "swing the pickaxe",
            new(static () => C.IsModuleEnabled(ModuleNames.FinerMiner), static on => P.MinerManager.SetEnabled(on),
                static () => GoldSaucerRunSettingsUi.CommitDraftMatchCount(GoldSaucerArcadeMachine.Miner),
                "Walk up to the Finer Miner machine, set how many games to play, and Saucy runs them.")),
        new(NavItem.CuffACur, "MACHINES", ModuleDisplayNames.CuffACur, FontAwesomeIcon.HandRock, "punch the cactuar", ArcadeSwitch(GoldSaucerArcadeMachine.Cuff)),
        new(NavItem.CrystalTowerStriker, "MACHINES", ModuleDisplayNames.CrystalTowerStriker, FontAwesomeIcon.Hammer, "swing the hammer", ArcadeSwitch(GoldSaucerArcadeMachine.Striker)),
        new(NavItem.MonsterToss, "MACHINES", ModuleDisplayNames.MonsterToss, FontAwesomeIcon.BasketballBall, "hit the moving target", ArcadeSwitch(GoldSaucerArcadeMachine.Toss)),
        new(NavItem.MooglesPaw, "MACHINES", ModuleDisplayNames.MooglesPaw, FontAwesomeIcon.Paw, "grab the small item", ArcadeSwitch(GoldSaucerArcadeMachine.Paw)),

        new(NavItem.Timeline, "GATES", "Timeline", FontAwesomeIcon.Clock, "predicted Gold Saucer GATE schedule"),
        new(NavItem.GateRunner, "GATES", ModuleDisplayNames.GateRunner, FontAwesomeIcon.Route, "travel to and play supported GATEs",
            new(static () => GoldSaucerGateRunner.IsRunning && !GoldSaucerGateRunner.PlaysTournamentsOnly, static on =>
            {
                if (on)
                {
                    GoldSaucerGateRunner.Start();
                }
                else
                {
                    GoldSaucerGateRunner.Stop();
                }
            })),
        new(NavItem.SliceIsRight, "GATES", ModuleDisplayNames.SliceIsRight, FontAwesomeIcon.Khanda, "dodge the falling slices",
            ModuleSwitch(ModuleNames.SliceIsRight)),
        new(NavItem.AnyWayTheWindBlows, "GATES", ModuleDisplayNames.WindBlows, FontAwesomeIcon.Wind, "statistical safe spot",
            ModuleSwitch(ModuleNames.AnyWayTheWindBlows)),
        new(NavItem.AirForceOne, "GATES", ModuleDisplayNames.AirForceOne, FontAwesomeIcon.Crosshairs, "ride shooting minigame",
            ModuleSwitch(ModuleNames.AirForceOne)),

        new(NavItem.TripleTriad, "OTHER GAMES", ModuleDisplayNames.TripleTriad, FontAwesomeIcon.Clone, null,
            new(static () => TriadRunSession.ModuleEnabled, TriadSettingsUi.SetEnabled, TriadSettingsUi.CommitDraftMatchCount,
                "Accepts match invites, selects a deck, and plays through rematches. Turn on before or during match prep.")),
        new(NavItem.KeyboundBrawler, "OTHER GAMES", ModuleDisplayNames.KeyboundBrawler, FontAwesomeIcon.Keyboard, "word action minigame",
            new(static () => C.IsModuleEnabled(ModuleNames.KeyboundBrawler), static on =>
            {
                if (on)
                {
                    ChocoboRacingSession.StopForConflict(ModuleDisplayNames.KeyboundBrawler);
                    Mahjong.MahjongSession.StopForConflict(ModuleDisplayNames.KeyboundBrawler);
                }

                C.SetModuleEnabled(ModuleNames.KeyboundBrawler, on);
                C.Save();
            })),
        new(NavItem.ChocoboRacing, "OTHER GAMES", ModuleDisplayNames.ChocoboRacing, FontAwesomeIcon.FlagCheckered, "race against NPCs or friends",
            new(static () => ChocoboRacingSession.IsEnabled, ChocoboRacingSession.SetEnabled)),
        new(NavItem.Mahjong, "OTHER GAMES", ModuleDisplayNames.Mahjong, FontAwesomeIcon.Dice, "NPC tables or Duty Finder matches",
            new(static () => Mahjong.MahjongSession.IsEnabled, Mahjong.MahjongSession.SetEnabled)),

        new(NavItem.MiniCactpot, "CACTPOT", ModuleDisplayNames.MiniCactpot, FontAwesomeIcon.Th, "daily 3\u00d73 scratcher",
            ModuleSwitch(ModuleNames.MiniCactpot)),
        new(NavItem.JumboCactpot, "CACTPOT", ModuleDisplayNames.JumboCactpot, FontAwesomeIcon.TicketAlt, "weekly 4-digit raffle",
            ModuleSwitch(ModuleNames.JumboCactpot)),

        new(NavItem.Stats, "SAUCY", "Stats", FontAwesomeIcon.ChartBar),
        new(NavItem.Settings, "SAUCY", "Settings", FontAwesomeIcon.Cog),
        new(NavItem.About, "SAUCY", "About", FontAwesomeIcon.InfoCircle),
        new(NavItem.Debug, "SAUCY", "Debug", FontAwesomeIcon.Bug)
    ];

    private static int _lastMgp = -1;
    private static long _lastMgpIncreaseMs;
    private BannerInfo _banner;
    private NavItem _selectedNav = NavItem.Home;

    public PluginUI() : base("Saucy###SaucyWindow")
    {
        Size = new Vector2(620, 610);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new(280, 240), MaximumSize = new(float.MaxValue, float.MaxValue)
        };

        TitleBarButtons.Add(new()
        {
            ShowTooltip = () => ImGui.SetTooltip(CoreStrings.KoFiToSupportMyGachaAddiction),
            Icon = FontAwesomeIcon.Heart,
            IconOffset = new(1, 1),
            Click = _ => ShellStart(KagekazuKofiUrl)
        });
    }

    public void OpenForTriad()
    {
        _selectedNav = NavItem.TripleTriad;
        IsOpen = true;
    }

    public void OpenForKeybound()
    {
        _selectedNav = NavItem.KeyboundBrawler;
        IsOpen = true;
    }

    public void ToggleDebug()
    {
        C.ShowDebugUi = !C.ShowDebugUi;
        if (C.ShowDebugUi)
        {
            _selectedNav = NavItem.Debug;
            IsOpen = true;
        }
        else if (_selectedNav == NavItem.Debug)
        {
            _selectedNav = NavItem.Home;
        }
    }

    private static GameSwitch ArcadeSwitch(GoldSaucerArcadeMachine machine) =>
        new(() => GoldSaucerArcadeMachineHelper.IsEnabled(machine), ArcadePlayer.Find(machine)!.SetEnabled,
            () => GoldSaucerRunSettingsUi.CommitDraftMatchCount(machine),
            "Use \"Fixed match count\" below to stop after a set number of games.");

    private static GameSwitch ModuleSwitch(string moduleName) =>
        new(() => C.IsModuleEnabled(moduleName), on =>
        {
            C.SetModuleEnabled(moduleName, on);
            C.Save();
        });

    public override void PreDraw()
    {
        base.PreDraw();

        var info = _banner = BuildBannerInfo();

        if (_lastMgp >= 0 && info.Mgp > _lastMgp)
        {
            _lastMgpIncreaseMs = Environment.TickCount64;
        }
        _lastMgp = info.Mgp;

        var showDelta = info.SessionDelta > 0
                        && Environment.TickCount64 - _lastMgpIncreaseMs < DeltaVisibleMs;
        var delta = showDelta ? $"  +{info.SessionDelta:N0}" : "";
        WindowName = $"Saucy  \u2022  {FormatStatus(info)}  \u2022  MGP {info.Mgp:N0}{delta}###SaucyWindow";
    }

    protected override void DrawContent()
    {
        var avail = ImGui.GetContentRegionAvail();
        var scale = ImGuiHelpers.GlobalScale;
        var narrow = avail.X < NarrowWidth * scale;
        var iconsOnly = narrow || C.MenuCollapsed;

        using (ImRaii.PushColor(ImGuiCol.ChildBg, ImGui.GetStyle().Colors[(int)ImGuiCol.TitleBg]))
        using (var menu = ImRaii.Child("##Menu", new((iconsOnly ? 46f : 168f) * scale, avail.Y), true, ImGuiWindowFlags.NoScrollbar))
        {
            if (menu)
            {
                DrawMenu(iconsOnly, narrow);
            }
        }

        ImGui.SameLine();

        using (var panel = ImRaii.Child("##Panel", new(0, avail.Y), false))
        {
            if (panel)
            {
                var page = Pages.First(x => x.Item == _selectedNav);
                if (page.Item == NavItem.Home)
                {
                    DrawHomeHeader();
                }
                else
                {
                    DrawThemeDots(PageTitleWidth(page));
                    DrawPageHeader(page);
                }

                using var body = ImRaii.Child($"##Page{page.Item}", Vector2.Zero, false);
                if (body)
                {
                    DrawPanel();
                }
            }
        }

        DrawTitleBarVersion(TitleBarButtons.Count, AllowPinning || AllowClickthrough);
    }

    private static bool IsVisible(Page page) =>
        C.ShowDebugUi || page.Item != NavItem.Debug;

    private void DrawMenu(bool iconsOnly, bool narrow)
    {
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(4f, 2f) * ImGuiHelpers.GlobalScale);
        var pages = Pages.Where(IsVisible).ToArray();
        var rowHeight = MenuRowHeight(pages, iconsOnly, narrow);
        var group = "";
        foreach (var page in pages)
        {
            if (page.Group != group)
            {
                group = page.Group;
                ImGui.Dummy(new(0, 4));
                if (iconsOnly)
                {
                    ImGui.Separator();
                }
                else
                {
                    ImGui.TextColored(SaucyTheme.TextMutedColor, Loc.T(group));
                }
            }

            if (SaucyWidgets.MenuRow($"##Menu{page.Item}", page.Icon, Loc.T(page.Label), _selectedNav == page.Item, iconsOnly, rowHeight,
                    page.Switch?.IsOn() == true))
            {
                _selectedNav = page.Item;
            }
        }

        if (narrow)
        {
            return;
        }

        ImGui.Separator();
        if (SaucyWidgets.MenuRow("##MenuCollapse",
                C.MenuCollapsed ? FontAwesomeIcon.AngleDoubleRight : FontAwesomeIcon.AngleDoubleLeft,
                Loc.T(C.MenuCollapsed ? "Expand menu" : "Collapse menu"), false, iconsOnly, rowHeight))
        {
            C.MenuCollapsed = !C.MenuCollapsed;
            C.Save();
        }
    }

    private static float MenuRowHeight(Page[] pages, bool iconsOnly, bool narrow)
    {
        var lineHeight = ImGui.GetTextLineHeight();
        var spacing = ImGui.GetStyle().ItemSpacing.Y;
        var groups = pages.Select(static page => page.Group).Where(static group => group.Length > 0).Distinct().Count();
        var headers = groups * (4f + (iconsOnly ? 1f : lineHeight) + spacing * 2f);
        var rows = pages.Length;
        if (!narrow)
        {
            headers += 1f + spacing;
            rows++;
        }

        var fit = (ImGui.GetContentRegionAvail().Y + spacing - headers) / rows - spacing;
        return Math.Clamp(MathF.Floor(fit), lineHeight, 26f * ImGuiHelpers.GlobalScale);
    }

    private static float PageTitleWidth(Page page)
    {
        var titleWidth = ImGui.CalcTextSize(Loc.T(page.Label)).X * 1.25f;
        if (page.Switch != null)
        {
            titleWidth += (34f * ImGuiHelpers.GlobalScale) + ImGui.GetFontSize() + (ImGui.GetStyle().ItemSpacing.X * 2f);
        }

        return titleWidth;
    }

    private static void DrawThemeDots(float titleWidth)
    {
        var sameLine = titleWidth <= Widgets.Available - Widgets.ThemeDotsWidth;
        var start = ImGui.GetCursorPos();
        ImGui.SetCursorPos(new(start.X + Widgets.Available - Widgets.ThemeDotsWidth, start.Y + (3f * ImGuiHelpers.GlobalScale)));
        if (Widgets.ThemeDots(static choice => choice == ThemeChoice.Dalamud ? CoreStrings.DalamudThemeTooltip : Loc.Format(CoreStrings.ThemeTooltip, choice)))
        {
            C.SelectedTheme = Theme.Choice;
            C.Save();
        }

        if (sameLine)
        {
            ImGui.SetCursorPos(start);
        }
    }

    private static void DrawPageHeader(Page page)
    {
        ImGui.SetWindowFontScale(1.25f);
        ImGui.TextColored(SaucyTheme.SectionTitle, Loc.T(page.Label));
        ImGui.SetWindowFontScale(1f);

        if (page.Switch is { } gameSwitch)
        {
            ImGui.SameLine();
            var on = gameSwitch.IsOn();
            if (Widgets.Switch($"##Switch{page.Item}", ref on))
            {
                if (on)
                {
                    gameSwitch.CommitDraft?.Invoke();
                }

                gameSwitch.Set(on);
            }

            if (gameSwitch.Help != null)
            {
                Widgets.HelpMarker(Loc.T(gameSwitch.Help));
            }
        }

        if (page.Subtitle != null)
        {
            SaucyTheme.TextMuted(Loc.T(page.Subtitle));
        }

        ImGui.Spacing();
    }

    private static void DrawLanguageSelector()
    {
        var languages = Resources.Localization.SupportedLanguages;
        var current = Array.FindIndex(languages, language => language.Code == C.Language);
        ImGui.SetNextItemWidth(-1);
        using (var combo = ImRaii.Combo("##SaucyLanguage", current < 0 ? CoreStrings.Automatic : LanguageLabel(languages[current])))
        {
            if (combo)
            {
                if (ImGui.Selectable(CoreStrings.Automatic, current < 0))
                {
                    SetLanguage(string.Empty);
                }

                foreach (var language in languages)
                {
                    // Dalamud only loads Korean / Chinese glyphs when Dalamud itself uses that language; without them the whole window is boxes.
                    if (!CanDrawLanguage(language.Code))
                    {
                        continue;
                    }

                    if (ImGui.Selectable(language.Name, language.Code == C.Language))
                    {
                        SetLanguage(language.Code);
                    }
                }
            }
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(CoreStrings.Language);
        }
    }

    private static string LanguageLabel((string Code, string Name, string EnglishName) language) =>
        CanDraw(language.Name) ? language.Name : language.EnglishName;

    private static void SetLanguage(string code)
    {
        C.Language = code;
        Resources.Localization.Apply();
        C.Save();
    }

    private static bool CanDrawLanguage(string code)
    {
        if (!CanDraw(Resources.Localization.SupportedLanguages.First(language => language.Code == code).Name))
        {
            return false;
        }

        var culture = Resources.Localization.CultureFor(code);
        foreach (var key in new[] { nameof(CoreStrings.Settings), nameof(CoreStrings.Language), nameof(CoreStrings.Automatic) })
        {
            if (!CanDraw(CoreStrings.ResourceManager.GetString(key, culture) ?? string.Empty))
            {
                return false;
            }
        }

        return true;
    }

    private static bool CanDraw(string text)
    {
        var font = ImGui.GetFont();
        foreach (var character in text)
        {
            if (character > 0x7F && font.FindGlyphNoFallback(character) == null)
            {
                return false;
            }
        }

        return true;
    }

    private void DrawPanel()
    {
        switch (_selectedNav)
        {
            case NavItem.Home: DrawHomePanel(); break;
            case NavItem.Settings: DrawSettingsPanel(); break;
            case NavItem.TripleTriad: DrawTriadPanel(); break;
            case NavItem.KeyboundBrawler: DrawKeyboundBrawlerPanel(); break;
            case NavItem.ChocoboRacing: DrawChocoboPanel(); break;
            case NavItem.Mahjong: DrawMahjongPanel(); break;
            case NavItem.CuffACur: DrawArcadePanel(GoldSaucerArcadeMachine.Cuff); break;
            case NavItem.CrystalTowerStriker: DrawArcadePanel(GoldSaucerArcadeMachine.Striker); break;
            case NavItem.MonsterToss: DrawArcadePanel(GoldSaucerArcadeMachine.Toss); break;
            case NavItem.MooglesPaw: DrawArcadePanel(GoldSaucerArcadeMachine.Paw); break;
            case NavItem.OutOnALimb: DrawLimbPanel(); break;
            case NavItem.FinerMiner: DrawMinerPanel(); break;
            case NavItem.GateRunner: DrawGateRunnerPanel(); break;
            case NavItem.Timeline: DrawTimelinePanel(); break;
            case NavItem.SliceIsRight: DrawSliceIsRightPanel(); break;
            case NavItem.AnyWayTheWindBlows: DrawWindBlowsPanel(); break;
            case NavItem.AirForceOne: DrawAirForcePanel(); break;
            case NavItem.MiniCactpot: DrawMiniCactpotPanel(); break;
            case NavItem.JumboCactpot: DrawJumboCactpotPanel(); break;
            case NavItem.Stats: DrawStatsTab(); break;
            case NavItem.About: AboutTab.Draw("Saucy"); break;
            case NavItem.Debug: DrawDebugTab(); break;
        }
    }

    private static string TriadPlayTab => $"{CoreStrings.Play}###SaucyTriadPlay";

    private static void DrawTriadPanel()
    {
        SaucyWidgets.Tabs("###Triad",
            (TriadPlayTab, TriadSettingsUi.DrawPlay),
            ($"{TriadStrings.Deck}###SaucyTriadDeck", TriadSettingsUi.DrawDeck));
    }

    private static int _benchmarkGames = 50;

    private void DrawDebugTab()
    {
        ImGuiLayout.DrawCollapsingSection(CoreStrings.GoldSaucerGate, "SaucyDebugGate", ImGuiTreeNodeFlags.DefaultOpen, () =>
        {
            if (GoldSaucerManager.Instance() != null && GoldSaucerManager.Instance()->CurrentGFateDirector != null)
            {
                var dir = GoldSaucerManager.Instance()->CurrentGFateDirector;
                ImGui.Text($"GateType: {dir->GateType}");
                ImGui.Text($"GatePositionType: {dir->GatePositionType}");
                ImGui.Text($"Flags: {dir->Flags}");
            }
            else
            {
                ImGui.TextDisabled(CoreStrings.NoActiveGateDirector);
            }

            ImGui.TextWrapped(GateDirectorLogger.Describe());
            var logging = GateDirectorLogger.Enabled;
            if (ImGui.Checkbox("Log changes to the Dalamud log###SaucyGateDirectorLog", ref logging))
            {
                GateDirectorLogger.SetEnabled(logging);
            }

            ImGui.TextDisabled("Lines start with [GateDirector]. Turn it off after the GATE.");
        });

        ImGuiLayout.DrawCollapsingSection(CoreStrings.TripleTriadSolver, "SaucyDebugTriadSolver", ImGuiTreeNodeFlags.None, () =>
        {
            ImGui.Checkbox("Play NPC matches with a guessed (generic) opponent deck###SaucyForceGeneric", ref TriadSession.ForceGenericOpponent);
            ImGui.SetNextItemWidth(120f * ImGuiHelpers.GlobalScale);
            ImGui.InputInt("Games per run###SaucyBenchGames", ref _benchmarkGames);
            _benchmarkGames = Math.Clamp(_benchmarkGames, 5, 500);
            ImGui.SetNextItemWidth(120f * ImGuiHelpers.GlobalScale);
            ImGui.SliderFloat("Guess leans to strong cards (0 = any card)###SaucyGenericBias", ref TriadGenericOpponent.StrengthBias, 0f, 5f, "%.1f");
            ImGui.SetNextItemWidth(120f * ImGuiHelpers.GlobalScale);
            ImGui.SliderInt("Guesses per move###SaucyGenericGuesses", ref TriadGenericOpponent.GuessesPerMove, 1, 8);

            var npc = TriadRun.lastGameNpc;
            var deck = TriadRun.LastMatchBlueDeck;
            using (ImRaii.Disabled(deck == null || TriadSolverBenchmark.Running))
            {
                if (ImGui.Button("Compare solvers on the hardest NPCs###SaucyBenchRun") && deck != null)
                {
                    TriadSolverBenchmark.Start(deck, _benchmarkGames);
                }
            }

            if (TriadSolverBenchmark.Running)
            {
                ImGui.SameLine();
                if (ImGui.Button("Cancel###SaucyBenchCancel"))
                {
                    TriadSolverBenchmark.CancelRequested = true;
                }
            }

            ImGui.SameLine();
            using (ImRaii.Disabled(npc == null || TriadSolverBenchmark.Running))
            {
                if (ImGui.Button("Build deck vs generic opponent###SaucyBenchBuild") && npc != null)
                {
                    TriadSolverBenchmark.BuildGenericDeck(npc, built => TriadRun.LastMatchBlueDeck = built);
                }
            }

            ImGui.TextWrapped(npc == null || deck == null
                ? "Play one match first: the comparison uses your hand from that match. Use your strongest deck."
                : $"Last NPC: {npc.Name}");
            if (!string.IsNullOrEmpty(TriadSolverBenchmark.Status))
            {
                ImGui.TextWrapped(TriadSolverBenchmark.Status);
            }
        });

        ImGuiLayout.DrawCollapsingSection("Mahjong", "SaucyDebugMahjong", ImGuiTreeNodeFlags.None, DrawMahjongDebug);

        ImGuiLayout.DrawCollapsingSection("Lord of Verminion", "SaucyDebugVerminion", ImGuiTreeNodeFlags.None, () =>
        {
            var logging = Verminion.VerminionCommandLogger.Enabled;
            if (ImGui.Checkbox("Log commands and actions to the Dalamud log###SaucyVerminionLog", ref logging))
            {
                Verminion.VerminionCommandLogger.SetEnabled(logging);
            }

            ImGui.TextDisabled("Lines start with [Verminion]. Turn it off after the match.");
            DrawVerminionDebug();
        });

        ImGuiLayout.DrawCollapsingSection(CoreStrings.TripleTriadNPCMenu, "SaucyDebugTriadMenu", ImGuiTreeNodeFlags.DefaultOpen, () =>
        {
            ImGui.Text($"Navigation active: {TriadMapNavigation.IsNavigationActive}");
            ImGui.Text($"Awaiting triad start: {TriadMapNavigation.IsAwaitingTriadStartDialog()}");

            var menuLines = new List<string>();
            SelectStringHelper.CollectTriadMenuDebugLines(menuLines);
            if (menuLines.Count == 0)
            {
                ImGui.TextDisabled(CoreStrings.NoSelectStringMenuOpen);
            }
            else
            {
                var listHeight = Math.Clamp(menuLines.Count * ImGui.GetTextLineHeightWithSpacing() + 8f, 60f, 200f);
                using var scroll = ImRaii.Child("##TriadMenuDebug", new(0, listHeight), true);
                if (scroll)
                {
                    foreach (var line in menuLines)
                    {
                        ImGui.TextUnformatted(line);
                    }
                }
            }
        });

    }

    private sealed record GameSwitch(Func<bool> IsOn, Action<bool> Set, Action? CommitDraft = null, string? Help = null);

    private sealed record Page(
        NavItem Item,
        string Group,
        string Label,
        FontAwesomeIcon Icon,
        string? Subtitle = null,
        GameSwitch? Switch = null);

    private enum NavItem
    {
        Home,
        Settings,
        TripleTriad,
        CardTour,
        OpenTournament,
        BattlehallCup,
        KeyboundBrawler,
        ChocoboRacing,
        ChocoboBreeding,
        Mahjong,
        CuffACur,
        CrystalTowerStriker,
        MonsterToss,
        MooglesPaw,
        OutOnALimb,
        FinerMiner,
        GateRunner,
        Timeline,
        SliceIsRight,
        AnyWayTheWindBlows,
        AirForceOne,
        MiniCactpot,
        JumboCactpot,
        Stats,
        About,
        Debug
    }

    private static void DrawTitleBarVersion(int customTitleBarButtonCount, bool showAdditionalOptionsButton)
    {
        var windowPos = ImGui.GetWindowPos();
        var windowSize = ImGui.GetWindowSize();
        if (windowSize.X <= 0f || windowSize.Y <= 0f)
        {
            return;
        }

        var text = GetTitleBarVersionLabel();
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var textSize = ImGui.CalcTextSize(text);
        var style = ImGui.GetStyle();
        var buttonSize = ImGui.GetFontSize();
        var spacing = style.ItemInnerSpacing.X;

        var numNativeButtons = 1;
        if (style.WindowMenuButtonPosition == ImGuiDir.Right)
        {
            numNativeButtons++;
        }

        var numCustomButtons = customTitleBarButtonCount + (showAdditionalOptionsButton ? 1 : 0);
        var padRight = (numNativeButtons + numCustomButtons) * (buttonSize + spacing);

        var titleBarMaxX = windowPos.X + windowSize.X;
        var position = new Vector2(
            titleBarMaxX - padRight - textSize.X,
            windowPos.Y + style.FramePadding.Y);

        var color = ImGui.GetColorU32(SaucyTheme.BodyText with { W = 0.72f });

        var drawList = ImGui.GetWindowDrawList();
        var clipMax = windowPos + windowSize;
        drawList.PushClipRect(windowPos, clipMax, false);
        drawList.AddText(
            ImGui.GetFont(),
            ImGui.GetFontSize(),
            position,
            color,
            text);
        drawList.PopClipRect();
    }

    private static string GetTitleBarVersionLabel()
    {
        var manifestVersion = Svc.PluginInterface.Manifest.AssemblyVersion;
        if (manifestVersion != null)
        {
            return "v" + FormatTitleBarVersion(manifestVersion);
        }

        return "v?.?.?.?";
    }

    private static string FormatTitleBarVersion(Version version) =>
        version.Revision >= 0 ? version.ToString(4) : version.ToString(3);
}
