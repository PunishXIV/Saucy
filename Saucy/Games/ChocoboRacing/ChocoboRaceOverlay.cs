using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using ECommons.GameHelpers;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Saucy.ChocoboRacing;

// Debug overlay, drawn over the game: the lanes ahead, where the steering is heading, where the chocobo would come to
// rest if the turn were let go now, and the panel or box it has picked. Every marker has a text label, so colour is never
// the only signal.
internal static class ChocoboRaceOverlay
{
    private const float MarkerAhead = 18f; // units along the track where the target and resting point are drawn
    private const float LaneFrom = -6f;
    private const float LaneTo = 60f;
    private const float LaneStep = 3f;

    // Artisan status colours (dark palette); the overlay sits over the game, so it does not follow the light theme.
    private static readonly Vector4 LaneColour = new(0.93f, 0.93f, 0.93f, 0.35f);
    private static readonly Vector4 TargetColour = Hex(0x6EA2F7);
    private static readonly Vector4 RestColour = Hex(0xF5C542);
    private static readonly Vector4 GoodColour = Hex(0x3DD68C);
    private static readonly Vector4 BadColour = Hex(0xE5484D);
    private static readonly Vector4 LabelBack = Hex(0x151515) with { W = 0.85f };
    private static readonly Vector4 LabelText = Hex(0xEDEDED);

    public static void Draw()
    {
        if (!C.ShowDebugUi || !C.ChocoboRacing.ShowSteeringOverlay || !ChocoboRacingSession.IsInRace ||
            ChocoboRaceDriver.State is not { } state || !Player.Available ||
            !ChocoboRaceTrack.TryGetLanes(Svc.ClientState.TerritoryType, out var lanes) || lanes.Count < 2)
        {
            return;
        }

        var draw = ImGui.GetBackgroundDrawList();
        var scale = ImGuiHelpers.GlobalScale;
        var position = Player.Position;
        DrawLanes(draw, lanes, position, scale);

        var restPoint = ChocoboRaceTrack.GetPointAhead(lanes, position, state.Rest, MarkerAhead);
        var hasRest = Svc.GameGui.WorldToScreen(restPoint, out var rest);
        var hasMe = Svc.GameGui.WorldToScreen(position, out var me);
        if (state.Target is { } target &&
            Svc.GameGui.WorldToScreen(ChocoboRaceTrack.GetPointAhead(lanes, position, target, MarkerAhead), out var aim))
        {
            if (hasMe)
            {
                draw.AddLine(me, aim, U32(TargetColour), 2.5f * scale);
            }

            if (hasRest)
            {
                draw.AddLine(rest, aim, U32(RestColour with { W = 0.6f }), 1.5f * scale); // how far off it would stop
            }

            draw.AddCircle(aim, 9f * scale, U32(TargetColour), 0, 3f * scale);
            Label(draw, aim + new Vector2(0, -24f * scale), $"Target (lane {target + 1:F1})", TargetColour, scale);
        }

        if (hasRest)
        {
            var size = 7f * scale;
            draw.AddQuadFilled(rest + new Vector2(0, -size), rest + new Vector2(size, 0), rest + new Vector2(0, size), rest + new Vector2(-size, 0), U32(RestColour));
            Label(draw, rest + new Vector2(0, 14f * scale), $"Stops here if let go (lane {state.Rest + 1:F1})", RestColour, scale);
        }

        DrawPickedObject(draw, state, scale);
        if (hasMe)
        {
            DrawStatus(draw, me + new Vector2(0, 30f * scale), state, scale);
        }
    }

    private static void DrawLanes(ImDrawListPtr draw, List<List<Vector3>> lanes, Vector3 position, float scale)
    {
        for (var i = 0; i < lanes.Count; i++)
        {
            var along = ChocoboRaceTrack.GetDistanceAlong(lanes[i], position);
            Vector2? previous = null;
            for (var step = LaneFrom; step <= LaneTo; step += LaneStep)
            {
                if (!Svc.GameGui.WorldToScreen(ChocoboRaceTrack.GetPointAlong(lanes[i], along + step), out var screen))
                {
                    previous = null;
                    continue;
                }

                if (previous is { } from)
                {
                    draw.AddLine(from, screen, U32(LaneColour), 1.5f * scale);
                }

                previous = screen;
            }

            if (Svc.GameGui.WorldToScreen(ChocoboRaceTrack.GetPointAlong(lanes[i], along + 30f), out var label))
            {
                Label(draw, label, $"{i + 1}", LaneColour with { W = 0.9f }, scale);
            }
        }
    }

    private static void DrawPickedObject(ImDrawListPtr draw, ChocoboRaceDriver.SteerState state, float scale)
    {
        if (state.ObjectId is not { } id ||
            Svc.Objects.FirstOrDefault(o => o.GameObjectId == id) is not { } picked ||
            !Svc.GameGui.WorldToScreen(picked.Position, out var screen))
        {
            return;
        }

        var colour = state.ObjectBad ? BadColour : GoodColour;
        draw.AddCircle(screen, 16f * scale, U32(colour), 0, 3f * scale);
        Label(draw, screen + new Vector2(0, -32f * scale), state.ObjectBad ? "Dodging" : "Going for", colour, scale);
    }

    private static void DrawStatus(ImDrawListPtr draw, Vector2 at, ChocoboRaceDriver.SteerState state, float scale)
    {
        var lines = new List<string>
        {
            state.Reason,
            $"Turning: {Direction(state.Steering)}   server: {Direction(state.ServerTurn)}",
            $"Now at lane {state.Lateral + 1:F1}" + (state.Sliding ? ", sliding" : ""),
        };
        foreach (var line in lines)
        {
            Label(draw, at, line, LabelText, scale);
            at.Y += ImGui.GetTextLineHeight() + 6f * scale;
        }
    }

    private static string Direction(int direction) => direction switch
    {
        < 0 => "left",
        > 0 => "right",
        _ => "none"
    };

    // Text centred on `at`, on a dark box with a coloured bar on the left.
    private static void Label(ImDrawListPtr draw, Vector2 at, string text, Vector4 colour, float scale)
    {
        var size = ImGui.CalcTextSize(text);
        var pad = new Vector2(6f, 3f) * scale;
        var bar = 3f * scale;
        var min = at - (size / 2) - pad - new Vector2(bar / 2, 0);
        var max = at + (size / 2) + pad + new Vector2(bar / 2, 0);
        draw.AddRectFilled(min, max, U32(LabelBack), 4f * scale);
        draw.AddRectFilled(min, new Vector2(min.X + bar, max.Y), U32(colour with { W = 1f }), 4f * scale, ImDrawFlags.RoundCornersLeft);
        draw.AddText(new Vector2(min.X + bar + pad.X, min.Y + pad.Y), U32(LabelText), text);
    }

    private static uint U32(Vector4 colour) => ImGui.ColorConvertFloat4ToU32(colour);

    private static Vector4 Hex(uint rgb) => new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);
}
