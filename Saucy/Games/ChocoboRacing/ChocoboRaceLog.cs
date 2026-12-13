using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using ECommons.GameHelpers;
using ECommons.Schedulers;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Saucy.ChocoboRacing;

internal static unsafe class ChocoboRaceLog
{
    private const int AfterRaceMs = 20000;

    private static readonly StringBuilder Lines = new();
    private static bool requested;
    private static (bool Left, bool Right, int Turn) lastTurn;

    public static void RequestChocobo()
    {
        var manager = RaceChocoboManager.Instance();
        if (C.ShowDebugUi && !requested && manager != null && manager->State == RaceChocoboManager.RaceChocoboState.Invalid)
        {
            requested = manager->RequestParameters();
        }
    }

    public static void Reset()
    {
        Lines.Clear();
        lastTurn = default;
    }

    public static void Record()
    {
        if (!C.ShowDebugUi || !ChocoboRaceReader.TryGetDirector(out var director) ||
            director->State != RaceChocoboDirector.RaceState.Racing ||
            !ChocoboRaceReader.TryGetLocalRacer(out var racer) || racer.HasFinished)
        {
            return;
        }

        // A row every 0.2 s, and one on every frame the turn sent or the server's turn for this chocobo changes, so the
        // time between the two can be read to the frame.
        var turn = (director->IsTurningLeft, director->IsTurningRight, (int)racer.Turn);
        var turnChanged = turn != lastTurn;
        lastTurn = turn;
        if (!EzThrottler.Throttle("Saucy.ChocoboRacing.Log", 200) && !turnChanged)
        {
            return;
        }

        if (Lines.Length == 0)
        {
            var cfg = C.ChocoboRacing;
            Lines.AppendLine(Invariant($"# race {Svc.ClientState.TerritoryType} duty {GameMain.Instance()->CurrentContentFinderConditionId} track {cfg.Roulette}"));
            Lines.AppendLine(Invariant($"# settings sprintFrom={cfg.FinalSprintPercent} easeLathered={cfg.EaseWhenLathered} freeLane={cfg.FreeLane} lanes={cfg.PreferredLaneMin}-{cfg.PreferredLaneMax} ping={cfg.PingCorrection}"));
            Lines.AppendLine("# before " + DescribeChocobo());
            Lines.AppendLine("time,progress,stamina,place,lane,hud,statuses,accelerating,left,right,serverTurn,braking,item,x,y,z,near");
        }

        var near = string.Join(' ', Svc.Objects.Where(o => o.ObjectKind == ObjectKind.EventObj && Player.DistanceTo(o) < 4f).Select(o => o.BaseId));
        Lines.AppendLine(Invariant($"{director->StateTimer:F3},{director->Progress:F4},{racer.Stamina:F3},{ChocoboRaceReader.GetPlace(racer)},{ChocoboRaceDriver.CurrentLane},{ChocoboRaceReader.GetHudState()},{racer.StatusFlags:X},{B(director->IsAccelerating)},{B(director->IsTurningLeft)},{B(director->IsTurningRight)},{(int)racer.Turn},{B(director->IsDecelerating)},{director->HeldItem},{racer.Position.X:F2},{racer.Position.Y:F2},{racer.Position.Z:F2},{near}"));
    }

    public static void Finish()
    {
        if (Lines.Length == 0 || !ChocoboRaceReader.TryGetDirector(out var director))
        {
            return;
        }

        for (var i = 0; i < director->RacerCount; i++)
        {
            ref var racer = ref director->Racers[i];
            Lines.AppendLine(Invariant($"# racer {i}{(i == director->LocalRacerIndex ? " (you)" : "")} place={ChocoboRaceReader.GetPlace(racer)} time={racer.FinishTime} stamina={racer.Stamina:F3}"));
        }

        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), "RaceLogs"));
            var path = Path.Combine(folder.FullName, $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.csv");
            File.WriteAllText(path, Lines.ToString());
            _ = new TickScheduler(() => AppendChocobo(path, "after", true), AfterRaceMs);
        }
        catch (Exception e)
        {
            Svc.Log.Error(e, "[ChocoboRacing] Could not write the race log");
        }

        Lines.Clear();
    }

    private static void AppendChocobo(string path, string label, bool requestNext)
    {
        try
        {
            File.AppendAllText(path, $"# {label} {DescribeChocobo()}{Environment.NewLine}");
        }
        catch (Exception e)
        {
            Svc.Log.Error(e, "[ChocoboRacing] Could not write the race log");
        }

        if (requestNext && !Svc.Condition[ConditionFlag.BoundByDuty56] && RaceChocoboManager.Instance()->RequestParameters())
        {
            _ = new TickScheduler(() => AppendChocobo(path, "after request", false), 3000);
        }
    }

    private static string DescribeChocobo()
    {
        var manager = RaceChocoboManager.Instance();
        if (manager == null || manager->State != RaceChocoboManager.RaceChocoboState.Loaded)
        {
            return "chocobo data not loaded";
        }

        return Invariant($"rank={manager->Rank} exp={manager->ExperienceCurrent}/{manager->ExperienceMax} rating={manager->GetRating()} pedigree={manager->GetPedigreeLevel()} sessions={manager->SessionsAvailable} speed={manager->MaximumSpeed}% acceleration={manager->Acceleration}% endurance={manager->Endurance}% stamina={manager->Stamina}% cunning={manager->Cunning}% abilities={manager->AbilityHereditary},{manager->AbilityLearned}");
    }

    private static int B(bool value) => value ? 1 : 0;

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
