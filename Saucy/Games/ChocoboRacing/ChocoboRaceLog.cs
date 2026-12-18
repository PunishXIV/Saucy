using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.GameHelpers;
using ECommons.Schedulers;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer;
using Saucy.ChocoboBreeding;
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
    private static (bool Left, bool Right, int Turn) lastTurn;

    public static void RequestChocobo()
    {
        if (C.ShowDebugUi)
        {
            RaceChocobo.RequestIfMissing();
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

        // Extra rows on turn changes, to time the server's response.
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
            Lines.AppendLine(Invariant($"# race {Svc.ClientState.TerritoryType} duty {GameMain.Instance()->CurrentContentFinderConditionId} track {cfg.Roulette} rankGoal {cfg.RankGoal}"));
            Lines.AppendLine(Invariant($"# settings sprintFrom={cfg.FinalSprintPercent} freeLane={cfg.FreeLane} lanes={cfg.PreferredLaneMin}-{cfg.PreferredLaneMax} ping={cfg.PingCorrection}"));
            Lines.AppendLine("# before " + DescribeChocobo());
            Lines.AppendLine("time,progress,stamina,place,lane,hud,statuses,accelerating,left,right,serverTurn,braking,item,x,y,z,target,stopsAt,reason,near");
        }

        var near = string.Join(' ', Svc.Objects
            .Where(o => (o.ObjectKind == ObjectKind.EventObj && Player.DistanceTo(o) < 4f) || (ChocoboRaceTrack.IsHazard(o) && Player.DistanceTo(o) < 8f))
            .Select(o => o.ObjectKind == ObjectKind.EventObj ? $"{o.BaseId}" : $"npc{((IBattleNpc)o).NameId}"));
        var steer = ChocoboRaceDriver.State;
        var target = steer?.Target is { } aim ? Invariant($"{aim:F2}") : "";
        var stopsAt = steer is { } state ? Invariant($"{state.Rest:F2}") : "";
        Lines.AppendLine(Invariant($"{director->StateTimer:F3},{director->Progress:F4},{racer.Stamina:F3},{ChocoboRaceReader.GetPlace(racer)},{ChocoboRaceDriver.CurrentLane},{ChocoboRaceReader.GetHudState()},{racer.StatusFlags:X},{B(director->IsAccelerating)},{B(director->IsTurningLeft)},{B(director->IsTurningRight)},{(int)racer.Turn},{B(director->IsDecelerating)},{director->HeldItem},{racer.Position.X:F2},{racer.Position.Y:F2},{racer.Position.Z:F2},{target},{stopsAt},{steer?.Reason},{near}"));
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
            _ = new TickScheduler(() => AppendChocobo(path), AfterRaceMs);
        }
        catch (Exception e)
        {
            Svc.Log.Error(e, "[ChocoboRacing] Could not write the race log");
        }

        Lines.Clear();
    }

    private static void AppendChocobo(string path)
    {
        try
        {
            File.AppendAllText(path, $"# after {DescribeChocobo()}{Environment.NewLine}");
        }
        catch (Exception e)
        {
            Svc.Log.Error(e, "[ChocoboRacing] Could not write the race log");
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
