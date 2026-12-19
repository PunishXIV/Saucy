using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using ECommons.GameHelpers;
using ECommons.ImGuiMethods;
using Saucy.Framework;
using Saucy.Resources.Games;
using System;
using System.Numerics;
namespace Saucy.OtherGames;

public class AnyWayTheWindBlows : Module
{
    public override string InternalName => ModuleNames.AnyWayTheWindBlows;
    public override string Name => "Any Way the Wind Blows";

    public override void Enable()
    {
        Svc.Framework.Update += OnUpdate;
        Svc.PluginInterface.UiBuilder.Draw += Draw;
    }

    public override void Disable()
    {
        Svc.Framework.Update -= OnUpdate;
        Svc.PluginInterface.UiBuilder.Draw -= Draw;
        WindBlowsGateMovement.Stop();
    }

    private void OnUpdate(IFramework _)
    {
        if (!IsInGate(GateType.AnyWayTheWindBlows))
        {
            WindBlowsGateMovement.Stop();
            Stage.ForgetSpot();
            return;
        }

        if (Stage.SafeSpot.On)
        {
            WindBlowsGateMovement.Stop();
            return;
        }

        if (!C.GoldSaucerGates.WindBlowsAutoMovement)
        {
            WindBlowsGateMovement.Stop();
            return;
        }

        WindBlowsGateMovement.MoveTo(Stage.SafeSpot.Position);
    }

    public void Draw()
    {
        if (!IsInGate(GateType.AnyWayTheWindBlows))
        {
            return;
        }

        if (Svc.GameGui.WorldToScreen(Stage.SafeSpot.Position, out var pos))
        {
            ImGuiHelpers.SetNextWindowPosRelativeMainViewport(new(pos.X - 15, pos.Y - 15));
            ImGui.SetNextWindowSize(new Vector2(90, 50) * ImGuiHelpers.GlobalScale);
            using var pointerWindow = ImGuiLayout.Window(
                "Pointer",
                ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoTitleBar |
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoInputs);
            if (pointerWindow.Success)
            {
                ImGui.GetWindowDrawList().AddCircleFilled(pos, 5f, Stage.SafeSpot.On ? EzColor.Green : EzColor.Red);
                if (!Stage.SafeSpot.On && Stage.SafeSpot.Near)
                {
                    ImGui.SetCursorPosY(24f);
                    using var child = ImRaii.Child("GuideText", new Vector2(80f, 20f) * ImGuiHelpers.GlobalScale);
                    using var guideBg = ImRaii.PushColor(ImGuiCol.ChildBg, new Vector4(0, 0, 0, 0.8f));
                    ImGui.SetCursorPosX(4f * ImGuiHelpers.GlobalScale);

                    if (Player.Position.X - Stage.SafeSpot.Position.X > 0.015)
                    {
                        ImGui.Text(GamesStrings.MoveLeft);
                    }
                    else if (Stage.SafeSpot.Position.X - Player.Position.X > 0.015)
                    {
                        ImGui.Text(GamesStrings.MoveRight);
                    }
                    else if (Player.Position.Z < Stage.SafeSpot.Position.Z)
                    {
                        ImGui.Text(GamesStrings.MoveDown);
                    }
                    else if (Player.Position.Z > Stage.SafeSpot.Position.Z)
                    {
                        ImGui.Text(GamesStrings.MoveUp);
                    }
                }
            }
        }
    }

    public class Stage
    {
        private const float SpotRadius = 0.5f;
        private static readonly Vector3 Center = new(66.96f, -4.48f, -24.69f);

        public static SafeSpotWrapper SafeSpot
        {
            get => field ??= new(PickSpot());
            private set;
        }

        public static void ForgetSpot() => SafeSpot = null!;

        private static Vector3 PickSpot()
        {
            var distance = SpotRadius * MathF.Sqrt(Random.Shared.NextSingle());
            var (sin, cos) = MathF.SinCos(MathF.Tau * Random.Shared.NextSingle());
            return Center + new Vector3(distance * cos, 0f, distance * sin);
        }

        public class SafeSpotWrapper
        {
            public SafeSpotWrapper(Vector3 position) => Position = position;
            public Vector3 Position { get; }
            public bool On => Player.DistanceTo(Position) < 0.00025;
            public bool Near => Player.DistanceTo(Position) < 0.05;
        }
    }
}
