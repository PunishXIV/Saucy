using Dalamud.Hooking;
using ECommons;
using ECommons.GameHelpers;
using ECommons.MathHelpers;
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
//
// Race input goes through RaceChocoboDirector.HandleInput, which runs every frame from the director's update. It polls the
// movement and jump binds and sends director event commands when a state changes: 10/11 accelerate on/off, 12/13 turn left
// on/off, 14/15 turn right on/off, 22/23 brake on/off, 16 jump. The on/off state is kept in IsAccelerating, IsTurningLeft,
// IsTurningRight and IsDecelerating. While driving, the hook replaces that function and sends the same commands from what
// Drive() wants. Otherwise it calls the original, so the game handles the player's input and turns off anything still on.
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
    private const float SteerStart = 0.35f; // lanes off target (after prediction) before a turn starts
    private const float SteerStop = 0.12f; // lanes off target (after prediction) at which a turn ends
    private const float TurnAcceleration = 2.6f; // lanes/s² of sideways speed a turn adds while the server applies it
    private const float DefaultCoastSeconds = 0.8f; // sideways speed times this is how far the chocobo slides after a turn
    private const float DefaultReleaseDelay = 0.26f; // seconds from sending a release to the server ending the turn
    private const long SlideTimeoutMs = 1500;
    private const float SlideRestart = 0.75f; // lanes the slide's resting point may be off target before a turn starts mid-slide
    private const long BlockedAfterMs = 700;
    private const float BlockedSpeed = 0.3f; // lanes per second
    private const int BadPanelClearance = 3; // lanes to keep between the chocobo and a purple or red panel
    private const float PanelHalfWidth = 1.5f; // lanes either side of a panel's centre it can catch the chocobo
    private const float TrackPerLaneChange = 3f; // track a lane change needs at least; nearer targets in other lanes are skipped
    private const uint Heavy = 630;
    private const uint Tireless = 631;
    private const uint Frenzied = 632;
    private const uint SuperSprint = 1058;
    private const int SprintBoost = 2;
    private static readonly uint[] Enfeebled = [Heavy, Frenzied, 633, 634, 635]; // Lamed, Silenced, Distracted

    private delegate void HandleInputDelegate(RaceChocoboDirector* director);

    private static Hook<HandleInputDelegate>? handleInputHook;
    private static readonly HashSet<Command> Wanted = [];
    private static bool jumpWanted;
    private static long lastDriveAt;
    private static int lastLane = -1;
    private static bool sprinting;
    private static int goAroundLane = -1;
    private static long goAroundUntil;
    private static Command? steering;
    private static long steeringSince;
    private static float steeringFromSpeed; // sideways speed when the turn started
    private static long settleUntil;
    private static float lastLateral = float.NaN;
    private static float lateralSpeed; // lanes per second, towards higher lane numbers
    private static float learnedLead = float.NaN; // coasting time in seconds; kept between races
    private static readonly List<float> ReleaseDelays = []; // seconds, the most recent ones; kept between races
    private static long releasedAt;
    private static int lastServerTurn;
    private static (float Lateral, float Speed, long At)? drift; // the slide after a turn, from when the server ended it
    private static (ulong Id, bool Bad, int DodgeLane)? commitment; // the panel or box being taken or dodged

    public static bool IsPausedForManualInput => !EzThrottler.Check("Saucy.ChocoboRacing.ManualInput");

    public static float ManualPauseSecondsLeft => EzThrottler.GetRemainingTime("Saucy.ChocoboRacing.ManualInput") / 1000f;

    public static int CurrentLane => lastLane;

    private static ChocoboRacingSettings Cfg => C.ChocoboRacing;

    // What the steering is doing, for the debug overlay. Positions are across the track, in lanes.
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
            // The race stays in Racing until everyone is in, but nothing done after the line counts.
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
            // The player is steering, so the turn state and the drift being measured are not ours.
            StopSteering();
        }
        else if (!ChocoboRaceTrack.IsInNoSteerArea(Svc.ClientState.TerritoryType, Player.Position))
        {
            var currentLane = ChocoboRaceTrack.GetClosestLaneIndex(lanes, Player.Position, out _);
            lastLane = currentLane;
            UseHotbar();
            if (ChocoboRaceTrack.TryGetLateral(lanes, Player.Position, out var lateral))
            {
                Steer(lateral, GetSteerTarget(lanes, currentLane, lateral), hasRacer ? ServerTurn(racer) : 0, commands);
            }
            else
            {
                StopSteering();
            }
        }
        else
        {
            StopSteering();
        }

        Wanted.Clear();
        Wanted.UnionWith(commands);
        lastDriveAt = Environment.TickCount64;
    }

    // Hands control back to the game. Its HandleInput turns off anything still on at the next frame.
    public static void Release()
    {
        Wanted.Clear();
        jumpWanted = false;
        lastDriveAt = 0;
        lastLane = -1;
        sprinting = false;
        goAroundLane = -1;
        goAroundUntil = 0;
        settleUntil = 0;
        commitment = null;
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
                director->SendEventCommand(JumpCommand, 0, 0);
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

        director->SendEventCommand(wanted ? on : off, 0, 0);
        active = wanted;
    }

    private static bool IsRacingChocobo()
    {
        var player = Control.GetLocalPlayer();
        return player != null && player->Mode == CharacterModes.RaceChocobo;
    }

    // The same inputs and stick threshold that HandleInput reads. Nothing is injected, so anything here is the player.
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

        if (Cfg.EaseWhenLathered && stamina > 10 && ChocoboRaceReader.GetHudState() == RaceHudState.Lathered)
        {
            if (EzThrottler.Throttle("Saucy.ChocoboRacing.Lather", 4000))
            {
                EzThrottler.Throttle("Saucy.ChocoboRacing.LatherEase", 900, true);
            }

            // A short let-off. sprinting is left alone so the pacing carries on afterwards instead of waiting for the
            // budget to climb back to the start threshold.
            if (!EzThrottler.Check("Saucy.ChocoboRacing.LatherEase"))
            {
                return false;
            }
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

    // Steers towards a position across the track, in lanes. Higher lane numbers are to the right.
    //
    // The server runs the race; the client only sends turn on/off. While the server applies a turn, the chocobo's
    // sideways speed builds up (about 2.6 lanes/s²). Once it stops, the chocobo keeps sliding and only slowly
    // straightens, roughly 1-2 lanes from full speed. The server also ends a turn 0.1-0.75 s after the release is sent,
    // and the turn keeps adding speed until then. Racer.Turn shows the server's turn, so:
    // - a turn is let go once the chocobo would come to rest on the target, counting the speed the typical release
    //   delay still adds and the slide after it;
    // - no new turn starts while the server is still turning, nor while the chocobo is still sliding unless it would
    //   stop well off target; small corrections during the slide are what made it swing from side to side;
    // - the slide is measured from when the server actually ended the turn, and the release delays from the server.
    private static void Steer(float lateral, float? target, int serverTurn, HashSet<Command> commands)
    {
        var dt = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance()->FrameDeltaTime;
        if (!float.IsNaN(lastLateral) && dt > 0f)
        {
            lateralSpeed = lateralSpeed * 0.7f + (lateral - lastLateral) / dt * 0.3f;
        }

        lastLateral = lateral;
        var now = Environment.TickCount64;
        if (serverTurn == 0 && lastServerTurn != 0 && steering == null)
        {
            var delay = (now - releasedAt) / 1000f;
            if (releasedAt > 0 && delay < 1.5f)
            {
                ReleaseDelays.Add(delay);
                if (ReleaseDelays.Count > 30)
                {
                    ReleaseDelays.RemoveAt(0);
                }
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
                Svc.Log.Debug($"[ChocoboRacing] Slid {lateral - d.Lateral:F2} lanes after the server ended a turn at {d.Speed:F2} lanes/s; coasting time now {learnedLead:F2}s, release delay {GetReleaseDelay():F2}s");
            }

            drift = null;
        }

        var coast = float.IsNaN(learnedLead) ? DefaultCoastSeconds : learnedLead;
        var releaseDelay = GetReleaseDelay();

        // Where the chocobo comes to rest if the server turns `direction` for `seconds` more and then lets go.
        float Rest(float seconds, int direction)
        {
            var push = direction * TurnAcceleration;
            return lateral + lateralSpeed * seconds + 0.5f * push * seconds * seconds + (lateralSpeed + push * seconds) * coast;
        }

        var steeringSign = steering == Command.Right ? 1 : steering == Command.Left ? -1 : 0;
        State = new SteerState(lateral, target, steeringSign != 0 ? Rest(releaseDelay, steeringSign) : Rest(0f, 0), steeringSign,
            serverTurn, drift != null, steerReason, commitment?.Id, commitment?.Bad == true);

        if (steering is { } held)
        {
            var sign = held == Command.Right ? 1 : -1;
            if (now - steeringSince > BlockedAfterMs && (lateralSpeed - steeringFromSpeed) * sign < BlockedSpeed)
            {
                // Held for a while without the sideways speed changing: a rail or another chocobo is in the way.
                steering = null;
                releasedAt = now;
                settleUntil = now + 400;
                return;
            }

            if (serverTurn != sign && now - steeringSince < 300)
            {
                commands.Add(held); // hold until the server has the turn
                return;
            }

            if (target is { } aim && (aim - Rest(releaseDelay, sign)) * sign > SteerStop)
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
        if (MathF.Abs(off) <= (drift != null ? SlideRestart : SteerStart) ||
            (goal - Rest(releaseDelay, direction)) * direction <= SteerStop)
        {
            return; // close enough, or even the shortest turn would overshoot
        }

        drift = null; // a turn during the slide spoils its measurement
        steering = direction > 0 ? Command.Right : Command.Left;
        steeringSince = now;
        steeringFromSpeed = lateralSpeed;
        commands.Add(steering.Value);
    }

    private static float GetReleaseDelay()
    {
        if (ReleaseDelays.Count < 3)
        {
            return DefaultReleaseDelay;
        }

        var sorted = ReleaseDelays.Order().ToList();
        return sorted[sorted.Count / 2];
    }

    // Racer.Turn as a direction across the track: 1 is left, 2 is right.
    private static int ServerTurn(RaceChocoboDirector.Racer racer) => (int)racer.Turn switch
    {
        1 => -1,
        2 => 1,
        _ => 0
    };

    // Where to steer to, as a position across the track, or null to hold course.
    private static float? GetSteerTarget(List<List<Vector3>> lanes, int currentLane, float lateral)
    {
        var target = ChooseTarget(lanes, lateral, out var committed);
        if (committed)
        {
            steerReason = commitment?.Bad == true ? "Dodging a purple or red panel" : "Going for a panel or box";
            return target;
        }

        // A racer close ahead in the lane: pass it in the next lane over, and stay on that side for a while.
        var now = Environment.TickCount64;
        if (goAroundLane >= 0 && goAroundLane < lanes.Count && goAroundLane != currentLane && now < goAroundUntil)
        {
            steerReason = $"Going around a racer (lane {goAroundLane + 1})";
            return ChocoboRaceTrack.GetLaneLateral(lanes, goAroundLane, Player.Position);
        }

        if (currentLane >= 0 && ChocoboRaceTrack.IsRacerAhead(lanes[currentLane], Player.Position, BlockRange))
        {
            goAroundLane = Beside(currentLane, lanes.Count - 1);
            goAroundUntil = now + GoAroundCommitMs;
            steerReason = $"Going around a racer (lane {goAroundLane + 1})";
            return ChocoboRaceTrack.GetLaneLateral(lanes, goAroundLane, Player.Position);
        }

        steerReason = target == null ? "Holding course" : "Back to the preferred lanes";
        return target;
    }

    private static int Beside(int lane, int last)
    {
        if (lane > 0 && lane < last)
        {
            return lane <= last / 2 ? lane + 1 : lane - 1;
        }

        return lane == 0 ? 1 : last - 1;
    }

    // Picks a panel or box to take, or a purple or red panel to dodge, and sticks with it until it is passed or gone, so
    // moving towards it cannot change the choice. committed is true while one is being followed.
    private static float? ChooseTarget(List<List<Vector3>> lanes, float lateral, out bool committed)
    {
        committed = false;
        var last = lanes.Count - 1;
        var objects = Svc.Objects
            .Where(o => o.BaseId.EqualsAny(ChocoboRaceTrack.FlyingTreasures) ||
                        o.BaseId.EqualsAny(ChocoboRaceTrack.GroundTreasures) ||
                        o.BaseId.EqualsAny(ChocoboRaceTrack.BadTreasures))
            .Select(o => (Id: o.GameObjectId, Bad: o.BaseId.EqualsAny(ChocoboRaceTrack.BadTreasures), o.Position))
            .ToArray();
        var ahead = ChocoboRaceTrack.GetTargetsAhead(lanes, Player.Position, [.. objects.Select(o => o.Position)])
            .Select(t => (t.Gap, t.Distance, t.InAir, objects[t.Index].Id, objects[t.Index].Bad,
                Lateral: ChocoboRaceTrack.TryGetLateral(lanes, objects[t.Index].Position, out var l) ? Math.Clamp(l, 0f, last) : t.Lane))
            .ToList();

        if (commitment is { } kept)
        {
            var index = ahead.FindIndex(t => t.Id == kept.Id);
            if (index >= 0)
            {
                var t = ahead[index];
                if (kept.Bad)
                {
                    committed = true;
                    return ChocoboRaceTrack.GetLaneLateral(lanes, kept.DodgeLane, Player.Position);
                }

                if (!IsBlocked(ahead, t.Gap, lateral, t.Lateral))
                {
                    committed = true;
                    Jump(t.InAir, t.Distance);
                    return t.Lateral;
                }
            }

            commitment = null;
        }

        // Nearest first. A purple or red panel is dodged when it is close to the chocobo's line; a panel or box is taken
        // when there is room to reach it and no purple or red panel sits between.
        foreach (var t in ahead)
        {
            if (t.Bad)
            {
                if (MathF.Abs(t.Lateral - lateral) >= BadPanelClearance)
                {
                    continue;
                }

                var dodge = DodgeLane((int)MathF.Round(t.Lateral), (int)MathF.Round(lateral), last);
                commitment = (t.Id, true, dodge);
                committed = true;
                return ChocoboRaceTrack.GetLaneLateral(lanes, dodge, Player.Position);
            }

            if (t.Gap < MathF.Abs(t.Lateral - lateral) * TrackPerLaneChange || IsBlocked(ahead, t.Gap, lateral, t.Lateral))
            {
                continue;
            }

            commitment = (t.Id, false, -1);
            committed = true;
            Jump(t.InAir, t.Distance);
            return t.Lateral;
        }

        // Nothing to go for: hold course inside the preferred lanes, or drift back into them. The settings allow lanes
        // 1-8; a track with fewer lanes uses its outermost one.
        var min = Math.Clamp(Cfg.PreferredLaneMin - 1, 0, last);
        var max = Math.Clamp(Cfg.PreferredLaneMax - 1, min, last);
        var minLateral = ChocoboRaceTrack.GetLaneLateral(lanes, min, Player.Position);
        var maxLateral = ChocoboRaceTrack.GetLaneLateral(lanes, max, Player.Position);
        if (Cfg.FreeLane || (lateral >= minLateral - 0.5f && lateral <= maxLateral + 0.5f))
        {
            return null;
        }

        return lateral < minLateral ? minLateral : maxLateral;
    }

    // A purple or red panel nearer than the target, on the way from the chocobo to it.
    private static bool IsBlocked(List<(float Gap, float Distance, bool InAir, ulong Id, bool Bad, float Lateral)> ahead,
        float gap, float from, float to)
    {
        var low = MathF.Min(from, to) - PanelHalfWidth;
        var high = MathF.Max(from, to) + PanelHalfWidth;
        return ahead.Any(t => t.Bad && t.Gap < gap && t.Lateral >= low && t.Lateral <= high);
    }

    private static void Jump(bool inAir, float distance)
    {
        if (inAir && distance < 7f + Cfg.PingCorrection && EzThrottler.Throttle("Saucy.ChocoboRacing.Jump", 1000))
        {
            jumpWanted = true;
        }
    }

    // The lane nearest the chocobo that is clear of the panel, towards the middle when two are as near.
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

        // No lane is clear on a narrow stretch: go as far from the panel as possible.
        return best >= 0 ? best : panelLane * 2 <= last ? last : 0;
    }

    private static void UseHotbar()
    {
        var hotbars = RaptureHotbarModule.Instance();
        if (hotbars == null || Player.IsAnimationLocked || !ChocoboRaceReader.TryGetLocalRacer(out var racer))
        {
            return;
        }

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
            if (isItem
                    ? Cfg.ExcludedItems.Contains(slot.CommandId) || !ShouldUseItem(slot.CommandId, racer)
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
            58 => progress > 80,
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
            3 => !ChocoboRaceTrack.TryGetLanes(Svc.ClientState.TerritoryType, out var lanes) || lastLane < 0 ||
                 !ChocoboRaceTrack.IsRacerAhead(lanes[lastLane], Player.Position, 6f),
            5 or 6 or 9 => ChocoboRaceReader.GetPlace(racer) > 1, // Bacchus's Water, Graviball, Choco Meteor
            7 => Svc.Objects.Count(o => o.BaseId == ChocoboRaceTrack.RacingChocoboDataId && Player.DistanceTo(o) < 6f) > 1, // Briar Caltrop
            10 => ChocoboRaceReader.TryGetRacerAhead(out var ahead) && ahead.Stamina > racer.Stamina, // Stamina Swapper
            11 => ChocoboRaceReader.TryGetDirector(out var director) && ChocoboRaceReader.GetPlace(racer) < director->RacerCount, // Spiderweb
            _ => true
        };
    }
}
