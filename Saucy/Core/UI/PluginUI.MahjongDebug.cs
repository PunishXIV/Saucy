using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Saucy.Mahjong;
using System.Collections.Generic;

namespace Saucy;

public unsafe partial class PluginUI
{
    private static readonly List<string> MahjongStateLog = [];
    private static string mahjongLastSeen = string.Empty;

    private static void DrawMahjongDebug()
    {
        var game = MahjongGame.GetGame();
        if (game == null)
        {
            ImGui.TextDisabled("No Mahjong game open.");
            return;
        }

        var state = MahjongGame.GetState(game);
        var action = MahjongGame.GetAction(game);
        var options = string.Join(", ", MahjongGame.GetOptions(game));
        var line = $"state {state}, action {action}, options [{options}]";
        if (line != mahjongLastSeen)
        {
            mahjongLastSeen = line;
            MahjongStateLog.Insert(0, $"{System.DateTime.Now:HH:mm:ss.f} {line}");
            if (MahjongStateLog.Count > 20)
            {
                MahjongStateLog.RemoveAt(MahjongStateLog.Count - 1);
            }

            Svc.Log.Debug($"[Mahjong] {line}");
        }

        var pending = MahjongGame.IsDecisionPending(state);
        ImGui.TextUnformatted($"Now: {line}");
        ImGui.TextUnformatted(pending ? "Waiting for your decision." : "Not your decision.");
        using (ImRaii.Disabled(!pending))
        {
            if (ImGui.Button("Let the game AI play this turn###SaucyMahjongAi"))
            {
                Svc.Log.Information($"[Mahjong] AI turn requested at {line}");
                MahjongGame.LetGameAiPlay(game);
            }
        }

        ImGui.TextDisabled("Recent changes (newest first):");
        foreach (var entry in MahjongStateLog)
        {
            ImGui.TextUnformatted(entry);
        }
    }
}
