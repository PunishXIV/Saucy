using Dalamud.Bindings.ImGui;
using Saucy.Mahjong;
using System.Collections.Generic;

namespace Saucy;

public unsafe partial class PluginUI
{
    private static readonly List<string> MahjongStateLog = [];
    private static string mahjongLastSeen = string.Empty;
    private static string mahjongAiSuggestion = string.Empty;
    private static int mahjongDiscardSlot;
    private static string mahjongSelfCheck = string.Empty;

    private static void DrawMahjongDebug()
    {
        var agent = MahjongGame.GetAgent();
        if (agent == null)
        {
            ImGui.TextDisabled("No Mahjong game open.");
            return;
        }

        var game = agent->Game;
        var state = MahjongGame.GetState(game);
        var line = $"state {state}, action {MahjongGame.GetAction(game)}, options [{string.Join(", ", MahjongGame.GetOptions(game))}]";
        if (line != mahjongLastSeen)
        {
            mahjongLastSeen = line;
            mahjongAiSuggestion = state == MahjongGame.OwnTurnState && MahjongGame.TryGetAiAction(game, out var ai)
                ? $"AI action [{string.Join(", ", ai)}]"
                : string.Empty;
            MahjongStateLog.Insert(0, $"{System.DateTime.Now:HH:mm:ss.f} {line} {mahjongAiSuggestion}");
            if (MahjongStateLog.Count > 20)
            {
                MahjongStateLog.RemoveAt(MahjongStateLog.Count - 1);
            }

            Svc.Log.Debug($"[Mahjong] {line} {mahjongAiSuggestion}");
        }

        var autoPlay = MahjongAutoPlay.Enabled;
        if (ImGui.Checkbox("Auto-play###SaucyMahjongAuto", ref autoPlay))
        {
            MahjongAutoPlay.Enabled = autoPlay;
        }

        ImGui.SameLine();
        if (ImGui.Button("Run hand self-check###SaucyMahjongCheck"))
        {
            mahjongSelfCheck = MahjongBrain.SelfCheck();
        }

        if (mahjongSelfCheck.Length > 0)
        {
            ImGui.TextUnformatted(mahjongSelfCheck);
        }

        if (MahjongAutoPlay.LastDecision.Length > 0)
        {
            ImGui.TextWrapped($"Last decision: {MahjongAutoPlay.LastDecision}");
        }

        ImGui.TextUnformatted($"Now: {line}");
        var table = MahjongGame.GetTable(game);
        if (table != null && MahjongGame.TryGetLocalSeat(game, out var seat))
        {
            ImGui.TextUnformatted($"Local seat {seat} (table LocalSeat {table->LocalSeat}), drawn {table->DrawnTile.Tile} (seat {table->DrawnTile.Seat}), last discard {table->LastDiscard.Tile}");
            foreach (var player in table->Players)
            {
                var hand = string.Join(" ", player.HandTiles[..System.Math.Clamp(player.HandTileCount, 0, player.HandTiles.Length)].ToArray());
                ImGui.TextUnformatted($"Seat {player.Seat}: {player.HandTileCount} tiles, riichi ok {player.CanRiichi} [{hand}]");
            }

            var board = table->Table.Board;
            if (board != null)
            {
                for (var i = 0; i < board->DiscardPiles.Length; i++)
                {
                    var pile = board->DiscardPiles[i];
                    var tiles = string.Join(" ", pile.Tiles[..System.Math.Clamp(pile.Count, 0, pile.Tiles.Length)].ToArray());
                    var riichi = i < board->RoundState.IsRiichi.Length ? board->RoundState.IsRiichi[i] : -1;
                    ImGui.TextUnformatted($"Pile {i}: riichi {riichi}, melds {board->MeldLists[i].Count} [{tiles}]");
                }
            }
        }

        if (mahjongAiSuggestion.Length > 0)
        {
            ImGui.TextUnformatted(mahjongAiSuggestion);
        }

        if (state == MahjongGame.OwnTurnState)
        {
            if (ImGui.Button("Discard drawn tile (timeout action)###SaucyMahjongTsumogiri"))
            {
                Svc.Log.Information($"[Mahjong] Discard drawn tile at {line}");
                MahjongGame.SendInput(agent, 8);
            }

            ImGui.SetNextItemWidth(100);
            ImGui.InputInt("###SaucyMahjongSlot", ref mahjongDiscardSlot);
            ImGui.SameLine();
            if (ImGui.Button("Discard hand slot###SaucyMahjongSlotBtn"))
            {
                Svc.Log.Information($"[Mahjong] Discard slot {mahjongDiscardSlot} at {line}");
                MahjongGame.SendInput(agent, 7, mahjongDiscardSlot);
            }
        }
        else if (MahjongGame.IsCallPrompt(state) && ImGui.Button("Pass (timeout action)###SaucyMahjongPass"))
        {
            Svc.Log.Information($"[Mahjong] Pass at {line}");
            MahjongGame.SendInput(agent, 8);
        }

        ImGui.TextDisabled("Recent changes (newest first):");
        foreach (var entry in MahjongStateLog)
        {
            ImGui.TextUnformatted(entry);
        }
    }
}
