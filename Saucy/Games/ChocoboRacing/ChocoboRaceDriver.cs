using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using ECommons;
using ECommons.GameHelpers;
using ECommons.Interop;
using ECommons.MathHelpers;
using ECommons.Reflection;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game;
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
internal static unsafe class ChocoboRaceDriver
{
    private enum Command
    {
        Forward,
        Left,
        Right,
        Back,
        Jump
    }

    private static readonly (Command Command, InputId Input)[] Bindings =
    [
        (Command.Forward, InputId.MOVE_FORE),
        (Command.Left, InputId.MOVE_LEFT),
        (Command.Right, InputId.MOVE_RIGHT),
        (Command.Back, InputId.MOVE_BACK),
        (Command.Jump, InputId.JUMP),
    ];

    private const float SprintBudget = 100f;
    private const float ConserveBudget = 88f;
    private const float BlockRange = 9f;
    private const float CrowdRange = 10f;
    private const long GoAroundCommitMs = 2500;
    private const uint JumpGeneralAction = 2;
    private const uint Heavy = 630;
    private const uint Tireless = 631;
    private const uint Frenzied = 632;
    private const uint SuperSprint = 1058;
    private const int SprintBoost = 2;
    private static readonly uint[] Enfeebled = [Heavy, Frenzied, 633, 634, 635]; // Lamed, Silenced, Distracted

    private static readonly Dictionary<Command, VirtualKey> Keys = [];
    private static readonly HashSet<Command> Held = [];
    private static int lastLane = -1;
    private static bool sprinting;
    private static int goAroundLane = -1;
    private static long goAroundUntil;

    public static IReadOnlyCollection<string> MissingKeybinds { get; private set; } = [];

    public static bool IsPausedForManualInput => !EzThrottler.Check("Saucy.ChocoboRacing.ManualInput");

    public static float ManualPauseSecondsLeft => EzThrottler.GetRemainingTime("Saucy.ChocoboRacing.ManualInput") / 1000f;

    public static int CurrentLane => lastLane;

    private static ChocoboRacingSettings Cfg => C.ChocoboRacing;

    public static void Drive()
    {
        RefreshKeybinds();
        if (!ChocoboRaceReader.TryGetDirector(out var director) ||
            director->State != RaceChocoboDirector.RaceState.Racing ||
            !ChocoboRaceTrack.TryGetLanes(Svc.ClientState.TerritoryType, out var lanes) ||
            !GenericHelpers.IsScreenReady())
        {
            Release();
            return;
        }

        DetectManualInput();
        var commands = new HashSet<Command>();
        if (ChocoboRaceReader.TryGetLocalRacer(out var racer) && ShouldSprint(racer))
        {
            commands.Add(Command.Forward);
        }

        if (!ChocoboRaceTrack.IsInNoSteerArea(Svc.ClientState.TerritoryType, Player.Position))
        {
            var currentLane = ChocoboRaceTrack.GetClosestLaneIndex(lanes, Player.Position, out var isPrecise);
            if (currentLane != lastLane)
            {
                EzThrottler.Reset("Saucy.ChocoboRacing.Steer");
                EzThrottler.Throttle("Saucy.ChocoboRacing.Steer", Cfg.PingCorrection * 200 + 200, true);
            }

            lastLane = currentLane;
            UseHotbar();
            var preferred = GetPreferredLane(lanes, currentLane, commands, out var avoiding);
            if (avoiding || isPrecise)
            {
                Steer(currentLane, preferred, commands);
            }
        }

        if (!IsPausedForManualInput)
        {
            Hold(commands);
        }
    }

    public static void Release()
    {
        if (Held.Count == 0)
        {
            return;
        }

        foreach (var command in Held)
        {
            if (Keys.TryGetValue(command, out var key))
            {
                DalamudReflector.SetKeyState(key, 0);
            }
        }

        Held.Clear();
        lastLane = -1;
        sprinting = false;
        goAroundUntil = 0;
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

            if (!EzThrottler.Check("Saucy.ChocoboRacing.LatherEase"))
            {
                sprinting = false;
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

    private static void Hold(HashSet<Command> commands)
    {
        foreach (var command in Held.Where(c => !commands.Contains(c)).ToArray())
        {
            if (Keys.TryGetValue(command, out var key))
            {
                DalamudReflector.SetKeyState(key, 0);
            }

            Held.Remove(command);
        }

        foreach (var command in commands)
        {
            if (Keys.TryGetValue(command, out var key))
            {
                DalamudReflector.SetKeyState(key, 3);
                Held.Add(command);
            }
        }
    }

    private static void Steer(int currentLane, int preferred, HashSet<Command> commands)
    {
        if (currentLane == preferred ||
            (!EzThrottler.Throttle("Saucy.ChocoboRacing.Steer", 2000) && EzThrottler.Check("Saucy.ChocoboRacing.SteerActive")))
        {
            return;
        }

        EzThrottler.Throttle("Saucy.ChocoboRacing.SteerActive", 100);
        commands.Add(currentLane > preferred ? Command.Left : Command.Right);
    }

    private static int GetPreferredLane(List<List<Vector3>> lanes, int currentLane, HashSet<Command> commands, out bool avoiding)
    {
        var lane = ChooseLane(lanes, currentLane, commands, out avoiding);
        if (avoiding)
        {
            return lane;
        }

        if (goAroundLane != currentLane && Environment.TickCount64 < goAroundUntil)
        {
            avoiding = true;
            return goAroundLane;
        }

        if (currentLane >= 0 && ChocoboRaceTrack.IsRacerAhead(lanes[currentLane], Player.Position, BlockRange))
        {
            goAroundLane = Beside(currentLane, lanes.Count - 1);
            goAroundUntil = Environment.TickCount64 + GoAroundCommitMs;
            avoiding = true;
            return goAroundLane;
        }

        return lane;
    }

    private static int Beside(int lane, int last)
    {
        if (lane > 0 && lane < last)
        {
            return lane <= last / 2 ? lane + 1 : lane - 1;
        }

        return lane == 0 ? 1 : last - 1;
    }

    private static int ChooseLane(List<List<Vector3>> lanes, int currentLane, HashSet<Command> commands, out bool avoiding)
    {
        avoiding = false;
        var treasures = Svc.Objects
            .Where(o => o.BaseId.EqualsAny(ChocoboRaceTrack.FlyingTreasures) ||
                        o.BaseId.EqualsAny(ChocoboRaceTrack.GroundTreasures) ||
                        o.BaseId.EqualsAny(ChocoboRaceTrack.BadTreasures))
            .ToArray();
        if (treasures.Length > 0 &&
            ChocoboRaceTrack.FindClosestAhead(lanes, Player.Position, [.. treasures.Select(t => t.Position)],
                out var laneIndex, out var targetIndex, out var isInAir, out var distance))
        {
            if (treasures[targetIndex].BaseId.EqualsAny(ChocoboRaceTrack.BadTreasures))
            {
                avoiding = true;
                var left = laneIndex - 4;
                var right = laneIndex + 4;
                if (left >= 0 && right <= 7)
                {
                    return Math.Abs(currentLane - left) <= Math.Abs(currentLane - right) ? left : right;
                }

                return Math.Clamp(left >= 0 ? left : right, 0, 7);
            }

            if (isInAir && distance < 7f + Cfg.PingCorrection &&
                (EzThrottler.Throttle("Saucy.ChocoboRacing.Jump", 1000) || !EzThrottler.Check("Saucy.ChocoboRacing.JumpActive")))
            {
                EzThrottler.Throttle("Saucy.ChocoboRacing.JumpActive", 200);
                commands.Add(Command.Jump);
                if (EzThrottler.Throttle("Saucy.ChocoboRacing.JumpAction", 100))
                {
                    ActionManager.Instance()->UseAction(ActionType.GeneralAction, JumpGeneralAction);
                }
            }

            return laneIndex;
        }

        if (Cfg.FreeLane || currentLane.InRange(Cfg.PreferredLaneMin - 1, Cfg.PreferredLaneMax - 1, true))
        {
            return currentLane;
        }

        return currentLane <= Cfg.PreferredLaneMax - 1 ? Cfg.PreferredLaneMin - 1 : Cfg.PreferredLaneMax - 1;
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

    private static void DetectManualInput()
    {
        if (FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance()->WindowInactive || ImGui.GetIO().WantCaptureKeyboard ||
            RaptureAtkModule.Instance()->AtkModule.IsTextInputActive())
        {
            return;
        }

        foreach (var key in Keys.Values)
        {
            if (GenericHelpers.IsKeyPressed((LimitedKeys)key))
            {
                EzThrottler.Throttle("Saucy.ChocoboRacing.ManualInput", 2000, true);
                Release();
                return;
            }
        }
    }

    private static void RefreshKeybinds()
    {
        if (!EzThrottler.Throttle("Saucy.ChocoboRacing.Keybinds", 10000))
        {
            return;
        }

        var missing = new List<string>();
        foreach (var (command, input) in Bindings)
        {
            if (ChocoboRaceReader.TryGetKey(input, out var key))
            {
                Keys[command] = key;
            }
            else
            {
                Keys.Remove(command);
                missing.Add(input.ToString());
            }
        }

        MissingKeybinds = missing;
    }
}
