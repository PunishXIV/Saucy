using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Saucy.Verminion;

namespace Saucy;

public partial class PluginUI
{
    private static readonly string[] VerminionDifficulties = ["Master Battle", "Master Battle (Hard)", "Master Battle (Extreme)"];
    private static int verminionDifficulty;
    private static int verminionMatches = 1;

    private static void DrawVerminionDebug()
    {
        ImGui.Separator();
        using (ImRaii.Disabled(VerminionRun.IsRunning))
        {
            ImGui.SetNextItemWidth(220f * ImGuiHelpers.GlobalScale);
            ImGui.Combo("Match###SaucyVerminionDifficulty", ref verminionDifficulty, VerminionDifficulties, VerminionDifficulties.Length);
            ImGui.SetNextItemWidth(120f * ImGuiHelpers.GlobalScale);
            ImGui.InputInt("Matches###SaucyVerminionMatches", ref verminionMatches);
        }

        if (VerminionRun.IsRunning)
        {
            if (ImGui.Button("Stop###SaucyVerminionStop"))
            {
                VerminionRun.Stop();
            }
        }
        else if (ImGui.Button("Play###SaucyVerminionPlay"))
        {
            VerminionRun.Start(VerminionRun.MasterBattles[verminionDifficulty], verminionMatches);
        }

        ImGui.TextDisabled($"{VerminionRun.Status} | played {VerminionRun.Played}, won {VerminionRun.Wins}, left {VerminionRun.MatchesLeft}");
        if (VerminionPlayer.LastDecision.Length > 0)
        {
            ImGui.TextDisabled(VerminionPlayer.LastDecision);
        }
    }
}
