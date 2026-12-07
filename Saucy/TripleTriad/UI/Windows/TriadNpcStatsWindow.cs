using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Components;
using Dalamud.Interface.Windowing;
using Saucy.Resources.Triad;
using System;
namespace Saucy.TripleTriad;

public class TriadNpcStatsWindow : Window, IDisposable
{
    private readonly StatTracker statTracker;

    private GameNpcInfo? npcInfo;
    private string? npcName;

    public TriadNpcStatsWindow(StatTracker statTracker) : base(TriadStrings.NPCStats + "###SaucyNpcStats")
    {
        this.statTracker = statTracker;

        IsOpen = false;

        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new(350, 0), MaximumSize = new(700, 800)
        };

        Flags = ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoScrollbar;
        RespectCloseHotkey = false;
    }

    public void Dispose()
    {
    }

    public void SetupAndOpen(TriadNpc? triadNpc)
    {
        this.npcInfo = null;

        if (triadNpc == null)
        {
            return;
        }

        if (GameNpcDB.Get().mapNpcs.TryGetValue(triadNpc.Id, out var npcInfo))
        {
            this.npcInfo = npcInfo;
            npcName = triadNpc.Name;

            IsOpen = true;
        }
    }

    public override void PreDraw()
    {
        // Re-resolve every frame so the title follows a language change without a reload.
        WindowName = TriadStrings.NPCStats + "###SaucyNpcStats";
    }

    public override void Draw()
    {
        var colorName = SaucyTheme.SectionTitle;
        var colorValue = SaucyTheme.BodyTextAccent;
        var colorGray = SaucyTheme.TextMutedColor;

        if (npcInfo != null)
        {
            ImGui.TextColored(colorName, npcName);

            var savedStats = statTracker.GetNpcStatsOrDefault(npcInfo);
            var numMatches = savedStats.GetNumMatches();

            ImGui.Text(Loc.Format(TriadStrings.MatchesTrackedX, numMatches));
            ImGui.Spacing();

            ImGui.Text(TriadStrings.GameStats);
            ImGui.Indent();
            // One key rather than three fragments: the separators and their order are the
            // translator's to choose, and CJK does not want an ASCII ", " welded on.
            ImGui.Text(Loc.Format(TriadStrings.XWinsXDrawsXLosses,
                savedStats.NumWins,
                savedStats.NumDraws,
                savedStats.NumLosses));
            if (numMatches > 0)
            {
                // No "%%" escaping: Dalamud's ImGui.Text* overloads all route to
                // igTextUnformatted, so a bare '%' is rendered literally.
                var winPctDesc = (1.0f * savedStats.NumWins / numMatches).ToString("P1");
                ImGui.TextColored(colorValue, Loc.Format(TriadStrings.WinRateX, winPctDesc));
            }
            ImGui.Unindent();
            ImGui.Spacing();

            ImGui.Text(TriadStrings.RewardStats);
            ImGui.Indent();
            ImGui.Text(Loc.Format(TriadStrings.MGPX, savedStats.NumCoins));

            var cardDB = TriadCardDB.Get();
            var gameCardDB = GameCardDB.Get();
            foreach (var kvp in savedStats.Cards)
            {
                if (kvp.Key >= 0 && kvp.Key < cardDB.cards.Count && kvp.Value > 0)
                {
                    var cardOb = cardDB.FindById(kvp.Key);
                    if (cardOb != null && cardOb.IsValid() && gameCardDB.mapCards.ContainsKey(kvp.Key))
                    {
                        ImGui.Text(Loc.Format(TriadStrings.XCardX, cardOb.Name, kvp.Value));
                        if (savedStats.NumWins > 0)
                        {
                            var dropPct = 1.0f * kvp.Value / savedStats.NumWins;

                            ImGui.SameLine();
                            ImGui.TextColored(colorValue, dropPct.ToString("P1"));
                        }
                    }
                }
            }

            ImGui.Unindent();
            ImGui.Spacing();

            ImGui.Text(TriadStrings.MGPPerMatch);
            ImGui.SameLine();
            if (StatTracker.GetAverageRewardPerMatchDesc(C.TriadCollection, npcInfo, out var avgMgpPerMatch))
            {
                ImGui.TextColored(colorValue, $"{avgMgpPerMatch:0.#}");
                ImGui.SameLine();
                ImGuiComponents.HelpMarker(TriadStrings.IncludesMGPFromSellingCards);
            }
            else
            {
                ImGui.TextColored(colorGray, "--");
            }

            ImGui.NewLine();

            if (ImGui.Button(TriadStrings.Copy))
            {
                CopyStatstoClipboard(savedStats);
            }
            ImGui.SameLine();
            if (ImGui.Button(TriadStrings.Reset))
            {
                statTracker.RemoveNpcStats(npcInfo);
            }
        }
        else
        {
            ImGui.Text(TriadStrings.NPCStats);
            ImGui.SameLine();
            ImGui.TextColored(colorGray, "--");
        }
    }

    private void CopyStatstoClipboard(TriadNpcStatRecord savedStats)
    {
        var desc = Loc.Format(TriadStrings.XStats, npcName) + "\n" +
                   Loc.Format(TriadStrings.XMatchesWXDXLX, savedStats.GetNumMatches(), savedStats.NumWins, savedStats.NumDraws, savedStats.NumLosses);
        if (savedStats.Cards.Count > 0)
        {
            var cardDB = TriadCardDB.Get();
            foreach (var kvp in savedStats.Cards)
            {
                if (kvp.Key >= 0 && kvp.Key < cardDB.cards.Count && kvp.Value > 0)
                {
                    var cardOb = cardDB.FindById(kvp.Key);
                    if (cardOb != null && cardOb.IsValid())
                    {
                        desc += $"\n[{cardOb.Id}]:{cardOb.Name} => {kvp.Value}";
                    }
                }
            }
        }
        else
        {
            desc += "\n" + TriadStrings.NoCardDrops;
        }

        ImGui.SetClipboardText(desc);
    }
}
