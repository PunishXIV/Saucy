using Dalamud.Hooking;
using ECommons;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Saucy.ChocoboRacing;

// Steering, acceleration and item use from Chocoholic by kawaii.
// While driving, the HandleInput hook sends the race commands itself instead of reading the player's binds.
internal static unsafe class ChocoboRaceDriver
{
    private enum Command
    {
        Forward,
        Left,
        Right,
        Back
    }

    private const int AccelerateOn = 10;
    private const int AccelerateOff = 11;
    private const int TurnLeftOn = 12;
    private const int TurnLeftOff = 13;
    private const int TurnRightOn = 14;
    private const int TurnRightOff = 15;
    private const int JumpCommand = 16;
    private const int BrakeOn = 22;
    private const int BrakeOff = 23;
    private const float StickThreshold = 0.4f; // the game's own threshold for the movement sticks

    private const float SprintBudget = 100f;
    private const float ConserveBudget = 88f;
    private const float BlockRange = 9f;
    private const float CrowdRange = 10f;
    private const long GoAroundCommitMs = 2500;
    private const long DriveStaleMs = 500;
    private const float SteerStart = 0.35f;
    private const float SteerStop = 0.12f;
    private const float LaneSnap = 0.3f; // lanes from the target at which the game likely clamps the chocobo onto it
    private const float TurnAcceleration = 3.4f; // yalms/s², fitted from race logs (2.6 lanes/s² at the median 1.3 yalm lane)
    private const float MinLaneWidth = 0.5f; // yalms; where the outer lanes meet, the spacing says nothing about the turn
    private const float MaxLaneWidth = 2.5f;
    private const float DefaultCoastSeconds = 0.8f;
    private const float DefaultReleaseDelay = 0.26f;
    private const float DefaultShortestTurn = 0.45f;
    private const long SlideTimeoutMs = 1500;
    private const float SlideRestart = 0.75f;
    // Steering back soon after a turn needs this many lanes off target. Even a tap is stretched by the server and moves
    // the chocobo 0.1-0.9 lanes, so smaller corrections overshoot the other way and the chocobo sways.
    private const float CounterSteerStart = 1.0f;
    private const long CounterSteerWindowMs = 2000;
    private const float CornerLookAhead = 40f; // yalms of track to find the inside lane over, with no preferred lane
    private const float CornerMinSaving = 1.5f; // yalms the inside lane must save over that stretch to count as a corner
    private const float CornerSwitchMargin = 0.5f; // yalms another lane must be shorter by to become the inside lane
    private const long InsideLaneCheckMs = 250;
    private const float TargetRange = 60f; // yalms ahead to go for or dodge objects; they were taken from ~120-150 before
    private const float ChestItemRange = 25f;
    private const float TapDistance = 0.5f; // yalms the shortest turn moves the chocobo sideways, median from race logs
    private const long BlockedAfterMs = 700;
    private const float BlockedSpeed = 0.3f;
    private const int BadPanelClearance = 4;
    private const float TrackPerLaneChange = 3f;
    private const uint Heavy = 630;
    private const uint Tireless = 631;
    private const uint Frenzied = 632;
    private const uint SuperSprint = 1058;
    public const uint SuperSprintAbility = 58;
    private const int SprintBoost = 2;
    private static readonly uint[] Enfeebled = [Heavy, Frenzied, 633, 634, 635]; // Lamed, Silenced, Distracted

    private delegate void HandleInputDelegate(RaceChocoboDirector* director);

    private static Hook<HandleInputDelegate>? handleInputHook;
    private static readonly HashSet<Command> Wanted = [];
    private static bool jumpWanted;
    private static long lastDriveAt;
    private static bool sprinting;
    private static int goAroundLane = -1;
    private static long goAroundUntil;
    private static Command? steering;
    private static long steeringSince;
    private static float steeringFromSpeed;
    private static long settleUntil;
    private static float lastLateral = float.NaN;
    private static float lateralSpeed;
    private static float learnedLead = float.NaN; // kept between races, as are the samples below
    private static readonly List<float> ReleaseDelays = [];
    private static long releasedAt;
    private static int lastServerTurn;
    private static int insideLane = -1;
    private static long insideLaneCheckedAt;
    private static (int Sign, long At) lastTurnEnd; // the server's last turn, from when it ended
    private static long serverTurnSince;
    private static readonly List<float> ShortestTurns = [];
    private static (float Lateral, float Speed, long At)? drift;
    private static (ulong Id, bool Bad, int DodgeLane)? commitment;

    public static bool IsPausedForManualInput => !EzThrottler.Check("Saucy.ChocoboRacing.ManualInput");

    public static float ManualPauseSecondsLeft => EzThrottler.GetRemainingTime("Saucy.ChocoboRacing.ManualInput") / 1000f;

    public static int CurrentLane { get; private set; } = -1;

    private static ChocoboRacingSettings Cfg => C.ChocoboRacing;

    // For the debug overlay.
    internal readonly record struct SteerState(
        float Lateral, float? Target, float Rest, int Steering, int ServerTurn, bool Sliding, string Reason, ulong? ObjectId, bool ObjectBad);

    public static SteerState? State { get; private set; }

    private static string steerReason = "";

    private static bool IsDriving => Environment.TickCount64 - lastDriveAt < DriveStaleMs;

    public static void EnableHook()
    {
        if (handleInputHook != null)
        {
            return;
        }

        try
        {
            handleInputHook = Svc.Hook.HookFromAddress<HandleInputDelegate>(RaceChocoboDirector.Addresses.HandleInput.Value, HandleInputDetour);
            handleInputHook.Enable();
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "[ChocoboRacing] Could not hook RaceChocoboDirector.HandleInput");
            DisableHook();
        }
    }

    public static void DisableHook()
    {
        Release();
        handleInputHook?.Dispose();
        handleInputHook = null;
    }

    public static void Drive()
    {
        if (!ChocoboRaceReader.TryGetDirector(out var director) ||
            director->State != RaceChocoboDirector.RaceState.Racing ||
            !ChocoboRaceTrack.TryGetLanes(Svc.ClientState.TerritoryType, out var lanes) ||
            !GenericHelpers.IsScreenReady())
        {
            Release();
            return;
        }

        ChocoboRaceCourse.Update(Svc.ClientState.TerritoryType, director, lanes, Player.Position);
        var hasRacer = ChocoboRaceReader.TryGetLocalRacer(out var racer);
        if (hasRacer && racer.HasFinished)
        {
            Release();
            return;
        }

        var commands = new HashSet<Command>();
        if (hasRacer && ShouldSprint(racer))
        {
            commands.Add(Command.Forward);
        }

        if (IsPausedForManualInput)
        {
            StopSteering();
        }
        else if (!ChocoboRaceTrack.IsInNoSteerArea(Svc.ClientState.TerritoryType, Player.Position))
        {
            var currentLane = ChocoboRaceTrack.GetClosestLaneIndex(lanes, Player.Position, out _);
            CurrentLane = currentLane;
            UseHotbar(lanes);
            if (ChocoboRaceTrack.TryGetLateral(lanes, Player.Position, out var lateral))
            {
                var laneWidth = Math.Clamp(ChocoboRaceTrack.GetLaneWidth(lanes, Player.Position), MinLaneWidth, MaxLaneWidth);
                Steer(lateral, GetSteerTarget(lanes, currentLane, lateral), hasRacer ? ServerTurn(racer) : 0, laneWidth, commands);
            }
            else
            {
                StopSteering();
            }
        }
        else
        {
            StopSteering();
            if (Cfg.SuperSprintAtStart)
            {
                UseHotbar(lanes, SuperSprintAbility);
            }
        }

        Wanted.Clear();
        Wanted.UnionWith(commands);
        lastDriveAt = Environment.TickCount64;
    }

    public static void Release()
    {
        Wanted.Clear();
        jumpWanted = false;
        lastDriveAt = 0;
        CurrentLane = -1;
        sprinting = false;
        goAroundLane = -1;
        goAroundUntil = 0;
        settleUntil = 0;
        commitment = null;
        insideLane = -1;
        insideLaneCheckedAt = 0;
        StopSteering();
    }

    private static void StopSteering()
    {
        steering = null;
        lastLateral = float.NaN;
        lateralSpeed = 0f;
        drift = null;
        releasedAt = 0;
        lastServerTurn = 0;
        lastTurnEnd = default;
        serverTurnSince = 0;
        State = null;
    }

    private static void HandleInputDetour(RaceChocoboDirector* director)
    {
        try
        {
            if (!IsDriving || !IsRacingChocobo())
            {
                handleInputHook!.Original(director);
                return;
            }

            if (HasManualInput())
            {
                EzThrottler.Throttle("Saucy.ChocoboRacing.ManualInput", 2000, true);
            }

            if (IsPausedForManualInput)
            {
                jumpWanted = false;
                handleInputHook!.Original(director);
                return;
            }

            Apply(director, ref director->IsAccelerating, Wanted.Contains(Command.Forward), AccelerateOn, AccelerateOff);
            Apply(director, ref director->IsTurningLeft, Wanted.Contains(Command.Left), TurnLeftOn, TurnLeftOff);
            Apply(director, ref director->IsTurningRight, Wanted.Contains(Command.Right), TurnRightOn, TurnRightOff);
            Apply(director, ref director->IsDecelerating, Wanted.Contains(Command.Back), BrakeOn, BrakeOff);
            if (jumpWanted)
            {
                jumpWanted = false;
                director->SendEventCommand(JumpCommand);
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "[ChocoboRacing] HandleInput detour failed");
            handleInputHook!.Original(director);
        }
    }

    private static void Apply(RaceChocoboDirector* director, ref bool active, bool wanted, int on, int off)
    {
        if (wanted == active)
        {
            return;
        }

        director->SendEventCommand(wanted ? on : off);
        active = wanted;
    }

    private static bool IsRacingChocobo()
    {
        var player = Control.GetLocalPlayer();
        return player != null && player->Mode == CharacterModes.RaceChocobo;
    }

    // The same inputs HandleInput reads.
    private static bool HasManualInput()
    {
        var input = UIInputData.Instance();
        if (input == null)
        {
            return false;
        }

        var stickX = input->GetAxisInput(3) / 100f;
        var stickY = input->GetAxisInput(4) / 100f;
        return MathF.Abs(stickX) >= StickThreshold || MathF.Abs(stickY) >= StickThreshold ||
               input->IsInputIdDownIgnoreGamepadModifier(InputId.MOVE_FORE) ||
               input->IsInputIdDownIgnoreGamepadModifier(InputId.PAD_MAP_ZOOM) ||
               input->IsInputIdDownIgnoreGamepadModifier(InputId.MOVE_LEFT) ||
               input->IsInputIdDownIgnoreGamepadModifier(InputId.MOVE_STRIFE_L) ||
               input->IsInputIdDownIgnoreGamepadModifier(InputId.MOVE_RIGHT) ||
               input->IsInputIdDownIgnoreGamepadModifier(InputId.MOVE_STRIFE_R) ||
               input->IsInputIdDownIgnoreGamepadModifier(InputId.MOVE_BACK) ||
               input->IsInputIdPressedIgnoreGamepadModifier(InputId.JUMP) ||
               input->IsInputIdPressedIgnoreGamepadModifier(InputId.PAD_JUMPANDCANCELCAST);
    }

    // Pacing from wahcobo by wah.
    private static bool ShouldSprint(RaceChocoboDirector.Racer racer)
    {
        var progress = ChocoboRaceReader.GetProgressPercent();
        var stamina = ChocoboRaceReader.GetStaminaPercent(racer);
        if (ChocoboRaceReader.HasStatus(racer, Tireless) || ChocoboRaceReader.HasStatus(racer, SuperSprint) ||
            racer.HasStatus(SprintBoost) || progress >= Cfg.FinalSprintPercent)
        {
            return true;
        }

        if (stamina <= 3)
        {
            return false;
        }

        var budget = stamina + progress;
        var run = progress / 100f;
        var ease = ConserveBudget + (99f - ConserveBudget) * run * run;
        sprinting = budget >= (sprinting ? ease : MathF.Max(ease, SprintBudget));
        return sprinting;
    }

    // Turns build sideways speed while the server applies them, and the chocobo slides on afterwards. The server ends a
    // turn late and stretches taps, so turns are let go when the predicted resting point reaches the target.
    private static void Steer(float lateral, float? target, int serverTurn, float laneWidth, HashSet<Command> commands)
    {
        var dt = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance()->FrameDeltaTime;
        if (!float.IsNaN(lastLateral) && dt > 0f)
        {
            lateralSpeed = lateralSpeed * 0.7f + (lateral - lastLateral) / dt * 0.3f;
        }

        lastLateral = lateral;
        var now = Environment.TickCount64;
        if (serverTurn != 0 && lastServerTurn == 0)
        {
            serverTurnSince = now;
        }

        if (serverTurn == 0 && lastServerTurn != 0)
        {
            lastTurnEnd = (lastServerTurn, now);
        }

        if (serverTurn == 0 && lastServerTurn != 0 && steering == null)
        {
            var delay = (now - releasedAt) / 1000f;
            var heldAfterStart = (releasedAt - serverTurnSince) / 1000f;
            if (releasedAt > 0 && serverTurnSince > 0 && heldAfterStart < 0.15f)
            {
                AddSample(ShortestTurns, (now - serverTurnSince) / 1000f);
            }
            else if (releasedAt > 0 && heldAfterStart >= 0.6f && delay < 1.5f)
            {
                AddSample(ReleaseDelays, delay);
            }

            drift = (lateral, lateralSpeed, now);
        }

        lastServerTurn = serverTurn;
        if (drift is { } d && serverTurn == 0 && (MathF.Abs(lateralSpeed) < 0.15f * MathF.Abs(d.Speed) || now - d.At > SlideTimeoutMs))
        {
            if (MathF.Abs(d.Speed) > 0.5f)
            {
                var observed = Math.Clamp((lateral - d.Lateral) / d.Speed, 0.05f, 1.5f);
                learnedLead = float.IsNaN(learnedLead) ? observed : learnedLead * 0.7f + observed * 0.3f;
                Svc.Log.Debug($"[ChocoboRacing] Slid {lateral - d.Lateral:F2} lanes after the server ended a turn at {d.Speed:F2} lanes/s; coasting time now {learnedLead:F2}s, release delay {GetReleaseDelay():F2}s, shortest turn {Median(ShortestTurns, DefaultShortestTurn):F2}s");
            }

            drift = null;
        }

        var coast = float.IsNaN(learnedLead) ? DefaultCoastSeconds : learnedLead;
        var releaseDelay = GetReleaseDelay();
        var shortestTurn = Median(ShortestTurns, DefaultShortestTurn);

        float TurnLeft(bool serverStarted) =>
            MathF.Max(releaseDelay, shortestTurn - (serverStarted ? (now - serverTurnSince) / 1000f : 0f));

        float Rest(float seconds, int direction)
        {
            var push = direction * TurnAcceleration / laneWidth; // narrow lanes are crossed faster
            return lateral + lateralSpeed * seconds + 0.5f * push * seconds * seconds + (lateralSpeed + push * seconds) * coast;
        }

        var steeringSign = steering == Command.Right ? 1 : steering == Command.Left ? -1 : 0;
        State = new SteerState(lateral, target, steeringSign != 0 ? Rest(TurnLeft(serverTurn == steeringSign), steeringSign) : Rest(0f, 0), steeringSign,
            serverTurn, drift != null, steerReason, commitment?.Id, commitment?.Bad == true);

        if (steering is { } held)
        {
            var sign = held == Command.Right ? 1 : -1;
            if (now - steeringSince > BlockedAfterMs && (lateralSpeed - steeringFromSpeed) * sign < BlockedSpeed)
            {
                // Blocked by a rail or another chocobo.
                steering = null;
                releasedAt = now;
                settleUntil = now + 400;
                return;
            }

            if (serverTurn != sign && now - steeringSince < 300)
            {
                commands.Add(held);
                return;
            }

            if (target is { } aim && MathF.Abs(aim - lateral) > LaneSnap && (aim - Rest(TurnLeft(serverTurn == sign), sign)) * sign > SteerStop)
            {
                commands.Add(held);
                return;
            }

            steering = null;
            releasedAt = now;
            return;
        }

        if (now < settleUntil || serverTurn != 0 || target is not { } goal)
        {
            return;
        }

        var off = goal - Rest(0f, 0);
        var direction = off > 0f ? 1 : -1;
        var counterSteer = direction == -lastTurnEnd.Sign && now - lastTurnEnd.At < CounterSteerWindowMs;
        // A turn is only worth starting if even a tap leaves the chocobo nearer the goal than not turning. The turn model
        // makes a tap about three times too big, which blocked every single lane change, so a measured tap is used here.
        if (MathF.Abs(goal - lateral) <= LaneSnap ||
            MathF.Abs(off) <= (counterSteer ? CounterSteerStart : drift != null ? SlideRestart : SteerStart) ||
            MathF.Abs(off - direction * TapDistance / laneWidth) >= MathF.Abs(off))
        {
            return;
        }

        drift = null;
        steering = direction > 0 ? Command.Right : Command.Left;
        steeringSince = now;
        steeringFromSpeed = lateralSpeed;
        commands.Add(steering.Value);
    }

    private static float GetReleaseDelay() => Median(ReleaseDelays, DefaultReleaseDelay);

    private static float Median(List<float> samples, float fallback)
    {
        if (samples.Count < 3)
        {
            return fallback;
        }

        var sorted = samples.Order().ToList();
        return sorted[sorted.Count / 2];
    }

    private static void AddSample(List<float> samples, float value)
    {
        samples.Add(value);
        if (samples.Count > 30)
        {
            samples.RemoveAt(0);
        }
    }

    private static int ServerTurn(RaceChocoboDirector.Racer racer) => (int)racer.Turn switch
    {
        1 => -1,
        2 => 1,
        _ => 0
    };

    private static float? GetSteerTarget(List<List<Vector3>> lanes, int currentLane, float lateral)
    {
        var target = ChooseTarget(lanes, lateral, out var committed);
        if (committed)
        {
            steerReason = commitment?.Bad == true ? "Dodging a purple or red panel or a hazard" : "Going for a panel or box";
            return target;
        }

        var now = Environment.TickCount64;
        // The go-around lane stays the target until the time is up, even once the chocobo is nearest to it. Dropping it
        // halfway across sent the chocobo back, as the racer being passed also counts as ahead in the lane next to it.
        if (goAroundLane >= 0 && goAroundLane < lanes.Count && now < goAroundUntil)
        {
            steerReason = $"Going around a racer (lane {goAroundLane + 1})";
            return ChocoboRaceTrack.GetLaneLateral(lanes, goAroundLane, Player.Position);
        }

        if (currentLane >= 0 && ChocoboRaceTrack.IsRacerAhead(lanes[currentLane], Player.Position, BlockRange))
        {
            goAroundLane = Beside(lanes, currentLane);
            goAroundUntil = now + GoAroundCommitMs;
            steerReason = $"Going around a racer (lane {goAroundLane + 1})";
            return ChocoboRaceTrack.GetLaneLateral(lanes, goAroundLane, Player.Position);
        }

        steerReason = target == null ? "Holding course" : Cfg.FreeLane ? $"Taking the inside of the corner (lane {insideLane + 1})" : "Back to the preferred lanes";
        return target;
    }

    // The lane next to this one to pass in: one with no racer ahead if there is one, otherwise towards the middle.
    private static int Beside(List<List<Vector3>> lanes, int lane)
    {
        var last = lanes.Count - 1;
        int[] sides = lane > 0 && lane < last
            ? lane <= last / 2 ? [lane + 1, lane - 1] : [lane - 1, lane + 1]
            : [lane == 0 ? 1 : last - 1];
        foreach (var side in sides)
        {
            if (!ChocoboRaceTrack.IsRacerAhead(lanes[side], Player.Position, BlockRange))
            {
                return side;
            }
        }

        return sides[0];
    }

    // Only the next object ahead counts. A choice sticks until it is passed.
    private static float? ChooseTarget(List<List<Vector3>> lanes, float lateral, out bool committed)
    {
        committed = false;
        var last = lanes.Count - 1;
        var objects = Svc.Objects
            .Where(o => o.BaseId.EqualsAny(ChocoboRaceTrack.FlyingTreasures) ||
                        o.BaseId.EqualsAny(ChocoboRaceTrack.GroundTreasures) ||
                        o.BaseId.EqualsAny(ChocoboRaceTrack.BadTreasures) ||
                        ChocoboRaceTrack.IsHazard(o))
            .Select(o => (Id: o.GameObjectId, Bad: o.BaseId.EqualsAny(ChocoboRaceTrack.BadTreasures) || ChocoboRaceTrack.IsHazard(o),
                Moves: ChocoboRaceTrack.IsHazard(o), o.Position))
            .ToArray();
        var ahead = ChocoboRaceTrack.GetTargetsAhead(lanes, Player.Position, [.. objects.Select(o => o.Position)])
            .Where(t => t.Gap <= TargetRange)
            .Select(t => (t.Gap, t.Distance, t.InAir, objects[t.Index].Id, objects[t.Index].Bad, objects[t.Index].Moves,
                Lateral: ChocoboRaceTrack.TryGetLateral(lanes, objects[t.Index].Position, out var l) ? Math.Clamp(l, 0f, last) : t.Lane))
            .ToList();

        if (ahead.Count == 0)
        {
            commitment = null;
        }
        else
        {
            var next = ahead[0];
            if (commitment is { } kept && kept.Id == next.Id)
            {
                committed = true;
                if (kept.Bad)
                {
                    // A hazard can move into the lane picked to dodge it: pick again from where it is now.
                    if (next.Moves && MathF.Abs(kept.DodgeLane - next.Lateral) < BadPanelClearance)
                    {
                        var redodge = DodgeLane((int)MathF.Round(next.Lateral), (int)MathF.Round(lateral), last);
                        commitment = kept with { DodgeLane = redodge };
                        return ChocoboRaceTrack.GetLaneLateral(lanes, redodge, Player.Position);
                    }

                    return ChocoboRaceTrack.GetLaneLateral(lanes, kept.DodgeLane, Player.Position);
                }

                Jump(next.InAir, next.Distance);
                return next.Lateral;
            }

            commitment = null;
            if (next.Bad && MathF.Abs(next.Lateral - lateral) < BadPanelClearance)
            {
                var dodge = DodgeLane((int)MathF.Round(next.Lateral), (int)MathF.Round(lateral), last);
                commitment = (next.Id, true, dodge);
                committed = true;
                return ChocoboRaceTrack.GetLaneLateral(lanes, dodge, Player.Position);
            }

            if (!next.Bad && next.Gap >= MathF.Abs(next.Lateral - lateral) * TrackPerLaneChange)
            {
                commitment = (next.Id, false, -1);
                committed = true;
                Jump(next.InAir, next.Distance);
                return next.Lateral;
            }
        }

        var min = Math.Clamp(Cfg.PreferredLaneMin - 1, 0, last);
        var max = Math.Clamp(Cfg.PreferredLaneMax - 1, min, last);
        var minLateral = ChocoboRaceTrack.GetLaneLateral(lanes, min, Player.Position);
        var maxLateral = ChocoboRaceTrack.GetLaneLateral(lanes, max, Player.Position);
        if (Cfg.FreeLane)
        {
            var inside = GetInsideLane(lanes);
            return inside >= 0 ? ChocoboRaceTrack.GetLaneLateral(lanes, inside, Player.Position) : null;
        }

        if (lateral >= minLateral - 0.5f && lateral <= maxLateral + 0.5f)
        {
            return null;
        }

        return lateral < minLateral ? minLateral : maxLateral;
    }

    // The inside lane of the corners coming up, or -1 on a straight. It changes only when another lane is clearly
    // shorter, so it does not flick between lanes that are about as long.
    private static int GetInsideLane(List<List<Vector3>> lanes)
    {
        var now = Environment.TickCount64;
        if (now - insideLaneCheckedAt < InsideLaneCheckMs)
        {
            return insideLane;
        }

        insideLaneCheckedAt = now;
        var lengths = ChocoboRaceTrack.GetLaneLengthsAhead(lanes, Player.Position, CornerLookAhead);
        if (lengths.Any(length => length is <= 0f or > CornerLookAhead * 2f))
        {
            return insideLane; // a lane projected onto another part of the course, such as across a bridge
        }

        var shortest = Array.IndexOf(lengths, lengths.Min());
        if (lengths.Max() - lengths[shortest] < CornerMinSaving)
        {
            insideLane = -1;
        }
        else if (insideLane < 0 || insideLane >= lengths.Length || lengths[insideLane] - lengths[shortest] > CornerSwitchMargin)
        {
            insideLane = shortest;
        }

        return insideLane;
    }

    private static void Jump(bool inAir, float distance)
    {
        if (inAir && distance < 7f + Cfg.PingCorrection && EzThrottler.Throttle("Saucy.ChocoboRacing.Jump", 1000))
        {
            jumpWanted = true;
        }
    }

    private static int DodgeLane(int panelLane, int currentLane, int last)
    {
        var best = -1;
        for (var lane = 0; lane <= last; lane++)
        {
            if (Math.Abs(lane - panelLane) < BadPanelClearance)
            {
                continue;
            }

            if (best < 0 ||
                Math.Abs(lane - currentLane) < Math.Abs(best - currentLane) ||
                (Math.Abs(lane - currentLane) == Math.Abs(best - currentLane) && Math.Abs(lane * 2 - last) < Math.Abs(best * 2 - last)))
            {
                best = lane;
            }
        }

        return best >= 0 ? best : panelLane * 2 <= last ? last : 0;
    }

    private static void UseHotbar(List<List<Vector3>> lanes, uint onlyAbility = 0)
    {
        var hotbars = RaptureHotbarModule.Instance();
        if (hotbars == null || Player.IsAnimationLocked || !ChocoboRaceReader.TryGetLocalRacer(out var racer))
        {
            return;
        }

        // A held item blocks picking up a new one, so it goes before the next treasure box.
        var isChestAhead = ChocoboRaceTrack.GetTargetsAhead(lanes, Player.Position,
                [.. Svc.Objects.Where(o => o.BaseId.EqualsAny(ChocoboRaceTrack.FlyingTreasures)).Select(o => o.Position)])
            .Any(t => t.Gap <= ChestItemRange);

        var slots = hotbars->PetHotbar.Slots;
        for (var i = 0; i < slots.Length; i++)
        {
            ref var slot = ref slots[i];
            if (slot.IsEmpty || slot.CommandId == 0)
            {
                continue;
            }

            var isItem = slot.CommandType == RaptureHotbarModule.HotbarSlotType.ChocoboRaceItem;
            var isAbility = slot.CommandType == RaptureHotbarModule.HotbarSlotType.ChocoboRaceAbility;
            if (onlyAbility != 0 && (!isAbility || slot.CommandId != onlyAbility))
            {
                continue;
            }

            if (isItem
                    ? Cfg.ExcludedItems.Contains(slot.CommandId) || (!isChestAhead && !ShouldUseItem(slot.CommandId, racer))
                    : !isAbility || !Cfg.UseAbilities || Cfg.ExcludedAbilities.Contains(slot.CommandId) || !ShouldUseAbility(slot.CommandId, racer))
            {
                continue;
            }

            if (ActionManager.Instance()->GetActionStatus(isItem ? ActionType.ChocoboRaceItem : ActionType.ChocoboRaceAbility, slot.CommandId) != 0 ||
                !EzThrottler.Throttle(isItem ? "Saucy.ChocoboRacing.UseItem" : "Saucy.ChocoboRacing.UseAbility", 1000))
            {
                continue;
            }

            fixed (RaptureHotbarModule.HotbarSlot* pointer = &slot)
            {
                hotbars->ExecuteSlot(pointer);
            }
        }
    }

    // Ability rules and stamina item rules from wahcobo by wah.
    private static bool ShouldUseAbility(uint abilityId, RaceChocoboDirector.Racer racer)
    {
        if (!ChocoboRaceTrack.IsActiveAbility(abilityId))
        {
            return false;
        }

        var progress = ChocoboRaceReader.GetProgressPercent();
        var stamina = ChocoboRaceReader.GetStaminaPercent(racer);
        return abilityId switch
        {
            >= 1 and <= 3 => stamina < 40 || progress > 60,
            >= 4 and <= 6 => stamina < 60,
            >= 7 and <= 9 => Enfeebled.Any(status => ChocoboRaceReader.HasStatus(racer, status)),
            >= 10 and <= 12 => ChocoboRaceReader.HasStatus(racer, Heavy) || stamina < 60,
            >= 13 and <= 15 => ChocoboRaceReader.HasStatus(racer, Frenzied) || stamina < 60,
            >= 16 and <= 18 or >= 22 and <= 27 or >= 48 and <= 50 or >= 55 and <= 57 => RivalsWithin(CrowdRange) >= 1,
            >= 19 and <= 21 or >= 52 and <= 54 => ChocoboRaceReader.GetPlace(racer) > 1,
            SuperSprintAbility => Cfg.SuperSprintAtStart || progress > 80,
            _ => true
        };
    }

    private static int RivalsWithin(float range) =>
        Svc.Objects.Count(o => o.BaseId == ChocoboRaceTrack.RacingChocoboDataId && o.OwnerId != Player.Object?.EntityId && Player.DistanceTo(o) < range);

    private static bool ShouldUseItem(uint itemId, RaceChocoboDirector.Racer racer)
    {
        var stamina = ChocoboRaceReader.GetStaminaPercent(racer);
        return itemId switch
        {
            1 => stamina < 85,
            2 => stamina < 60,
            3 => !ChocoboRaceTrack.TryGetLanes(Svc.ClientState.TerritoryType, out var lanes) || CurrentLane < 0 ||
                 !ChocoboRaceTrack.IsRacerAhead(lanes[CurrentLane], Player.Position, 6f),
            5 or 6 or 9 => ChocoboRaceReader.GetPlace(racer) > 1, // Bacchus's Water, Graviball, Choco Meteor
            7 => Svc.Objects.Count(o => o.BaseId == ChocoboRaceTrack.RacingChocoboDataId && Player.DistanceTo(o) < 6f) > 1, // Briar Caltrop
            10 => ChocoboRaceReader.TryGetRacerAhead(out var ahead) && ahead.Stamina > racer.Stamina, // Stamina Swapper
            11 => ChocoboRaceReader.TryGetDirector(out var director) && ChocoboRaceReader.GetPlace(racer) < director->RacerCount, // Spiderweb
            _ => true
        };
    }
}
