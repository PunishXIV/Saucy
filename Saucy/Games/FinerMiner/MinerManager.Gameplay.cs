using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Saucy.Framework;
using Saucy.OutOnALimb;
using System;
using static ECommons.GenericHelpers;
namespace Saucy.FinerMiner;

public unsafe partial class MinerManager
{
    private const int MinerYesnoThrottleMs = 800;
    private const long NewGameGapMs = 2000;
    private const uint TurnReady = (uint)FinerMinerState.TurnReady;
    private const string StartMenuThrottleKey = "Saucy.FinerMiner.StartMenu";

    public bool IsInActiveMinigame => HasMinerMinigameUi();

    private static bool HasMinerMinigameUi() =>
        (TryGetAddonByName<AtkUnitBase>("MiniGameAimg", out var aimg) && IsAddonReady(aimg)) ||
        (TryGetAddonByName<AtkUnitBase>(FinerMinerInfo.AddonName, out var miner) && IsAddonReady(miner));

    private static bool HasMinerSessionUi() =>
        HasMinerMinigameUi() ||
        ObjectHelper.HasInitiatedArcadeMenu(ArcadeMachineScopes.Miner) ||
        (ArcadeMachineGate.IsInFlow(ArcadeMachineScopes.Miner) && ArcadeMachineGate.HasVisibleArcadeStartMenu());

    private bool IsInTargetZone(AtkUnitBase* addon) =>
        *(int*)((byte*)addon + HitZoneOffset) == Cfg.Difficulty switch
        {
            LimbDifficulty.Titan => 2,
            LimbDifficulty.Morbol => 1,
            var _ => 0
        };

    private void RunMinerMinigame()
    {
        ArcadeMachineGate.RefreshFlow(
            ArcadeMachineScopes.Miner,
            ArcadeMachineGate.IsInFlow(ArcadeMachineScopes.Miner),
            () => ArcadeMachineGate.MarkFlow(ArcadeMachineScopes.Miner),
            HasMinerMinigameUi);

        if (SelectStringHelper.TryGetArcadeMenu(out var startMenu) &&
            SelectStringHelper.IsArcadeYesnoMenu(startMenu))
        {
            if (TryConfirmMinerStart(startMenu))
            {
                RoundsWonThisGame = 0;
                return;
            }
        }
        else if (TryConfirmMinerStart())
        {
            RoundsWonThisGame = 0;
            return;
        }

        {
            if (TryGetAddonByName<AtkUnitBase>("MiniGameAimg", out var addon) && IsAddonReady(addon))
            {
                if (IsInTargetZone(addon))
                {
                    SafeClickButtonAimg();
                }
            }
        }
        HandleYesno();
        {
            if (TryGetAddonByName<AtkUnitBase>(FinerMinerInfo.AddonName, out var addon) && IsAddonReady(addon))
            {
                var reader = new ReaderMiniGameMiner(addon);
                var hitPending = GetHitPending(addon);
                var now = Environment.TickCount64;
                var addonReappeared = now - LastSeenTick > NewGameGapMs;
                LastSeenTick = now;

                if (PendingCursor != null && OldHitPending && !hitPending)
                {
                    PluginLog.Debug("Finer Miner - hit result event");
                    Record(addon);
                    Next = GetNextTargetCursorPos();
                }

                if (reader.State == TurnReady)
                {
                    if (OldState != TurnReady)
                    {
                        PreviousHealth = GetHealth(addon);
                        // Out on a Limb resets on "10 swings left". The starting count here is not
                        // known, so a new game is any of: no table yet, the addon was away, or the
                        // swing count went up.
                        if (Results.Count == 0 || addonReappeared || reader.SwingsLeft > LastSwingsLeft)
                        {
                            PluginLog.Debug("Finer Miner - GAME RESET");
                            Reset();
                            PreviousHealth = GetHealth(addon);
                        }

                        LastSwingsLeft = reader.SwingsLeft;
                        PluginLog.Debug($"Finer Miner - turn start event, swings left {reader.SwingsLeft}");
                        Next = GetNextTargetCursorPos();
                    }

                    if (OnlyRequest)
                    {
                        if (Request != null)
                        {
                            AtkStage.Instance()->GetNumberArrayData(NumberArrayType.GoldSaucerArcadeMachine)->IntArray[0] = Math.Clamp(Request.Value * 100 + Random.Shared.Next(61) - 30, 1, 9999);
                            if (SafeClickButtonMiner(Request.Value))
                            {
                                Request = null;
                            }
                        }
                    }
                    else
                    {
                        if (Next != null)
                        {
                            AtkStage.Instance()->GetNumberArrayData(NumberArrayType.GoldSaucerArcadeMachine)->IntArray[0] = Math.Clamp(Next.Value * 100 + Random.Shared.Next(61) - 30, 1, 9999);
                            if (SafeClickButtonMiner(Next.Value))
                            {
                                Next = null;
                            }
                        }
                    }
                }
                else
                {
                    if (OldState == TurnReady)
                    {
                        PluginLog.Debug("Finer Miner - turn finish event");
                    }
                }

                OldState = reader.State;
                OldHitPending = hitPending;
            }
        }
    }

    private static bool TryConfirmMinerStart(AddonSelectString* startMenu = null) =>
        ArcadeMachineGate.TryConfirmStartMenu(Machine, StartMenuThrottleKey, menu: startMenu);

    private static bool CanAutomateMinerYesno() =>
        ArcadeMachineGate.CanAutomateArcadeYesno(ArcadeMachineScopes.Miner) ||
        (HasMinerMinigameUi() && ArcadeMachineGate.IsInFlow(ArcadeMachineScopes.Miner));

    private void HandleYesno()
    {
        if (!SelectYesnoHelper.TryGetVisible(out var ss))
        {
            DoubleDownCounted = false;
            return;
        }

        if (!CanAutomateMinerYesno() || !SelectYesnoHelper.IsArcadeYesno(ss))
        {
            return;
        }

        if (!EzThrottler.Throttle("Miner.Yesno", MinerYesnoThrottleMs))
        {
            return;
        }

        if (!SelectYesnoHelper.IsArcadeDoubleDownYesno(ss))
        {
            if (Exit)
            {
                SelectYesnoHelper.PressNo(ss);
                Exit = false;
                ArcadeMachineSession.RequestShutdown(Machine);
                return;
            }

            PluginLog.Information("[FinerMiner] Arcade yesno visible but rejected (not detected as double-down).");
            return;
        }

        // The prompt only appears after a round is won. It can stay up for more than one pass.
        if (!DoubleDownCounted)
        {
            DoubleDownCounted = true;
            RoundsWonThisGame++;
        }

        PluginLog.Information($"[FinerMiner] Double-down yesno detected after round {RoundsWonThisGame}; evaluating.");

        if (ArcadeMachineSession.IsPendingShutdown(Machine))
        {
            SelectYesnoHelper.PressNo(ss);
            return;
        }

        if (Exit)
        {
            SelectYesnoHelper.PressNo(ss);
            Exit = false;
            ArcadeMachineSession.RequestShutdown(Machine);
            return;
        }

        if (GoldSaucerArcadeRunSession.IsStopForDutyFinder(Machine))
        {
            SelectYesnoHelper.PressNo(ss);
            return;
        }

        // The game has no clock: it runs until a round is failed or the reward is taken, so the
        // round limit is the only thing that decides when to stop doubling down.
        var limit = Math.Max(1, Cfg.MaxRoundsPerGame);
        var continueRound = RoundsWonThisGame < limit;

        PluginLog.Information(
            $"[FinerMiner] DoubleDown decision: round {RoundsWonThisGame} of {limit} -> " +
            $"{(continueRound ? "PressYes" : "PressNo")}");

        if (continueRound)
        {
            SelectYesnoHelper.PressYes(ss);
        }
        else
        {
            SelectYesnoHelper.PressNo(ss);
        }
    }

    private static uint GetHealth(AtkUnitBase* addon) => AddonMiniGameMiner.From(addon)->Health;

    private static bool GetHitPending(AtkUnitBase* addon) => AddonMiniGameMiner.From(addon)->HitPending;

    private HitPower GetHitPower(uint previousHealth, uint health)
    {
        if (health == 0)
        {
            return HitPower.Maximum;
        }

        if (previousHealth < health)
        {
            return HitPower.Unobserved;
        }

        // The amounts are Out on a Limb's and are not confirmed here, so anything between
        // them counts as weak instead of being thrown away.
        var delta = previousHealth - health;
        PluginLog.Debug($"Finer Miner - health {previousHealth} -> {health} (delta {delta})");
        return delta switch
        {
            0 => HitPower.Nothing,
            >= StrongHit => HitPower.Strong,
            var _ => HitPower.Weak
        };
    }

    private void Record(AtkUnitBase* addon)
    {
        if (PendingCursor == null || PreviousHealth == null)
        {
            return;
        }

        var health = GetHealth(addon);
        var result = GetHitPower(PreviousHealth.Value, health);
        if (result != HitPower.Unobserved)
        {
            Record(result, PendingCursor.Value);
        }

        PendingCursor = null;
        PreviousHealth = null;
    }
}
