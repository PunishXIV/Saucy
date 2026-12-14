using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.ImGuiMethods;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Saucy.Framework;
using Saucy.Resources.Games;
using System;
namespace Saucy.Arcade;

internal sealed class ArcadePlayerModule(GoldSaucerArcadeMachine machine) : Module
{
    public override string InternalName => GoldSaucerArcadeMachineHelper.GetModuleName(machine);
    public override string Name => GoldSaucerArcadeMachineHelper.GetDisplayName(machine);

    public override void Enable() => GoldSaucerArcadeLifecycle.OnModuleEnabled(machine);

    public override void Disable() => GoldSaucerArcadeLifecycle.OnModuleDisabled(machine);
}

internal abstract unsafe class ArcadePlayer(GoldSaucerArcadeMachine machine, uint[] baseIds, string addonName)
{
    public static readonly ArcadePlayer[] All =
    [
        new GaugePlayer(GoldSaucerArcadeMachine.Cuff, ArcadeMachineBaseIds.Cuff, "PunchingMachine", 23, 3, waitsForReady: false),
        new GaugePlayer(GoldSaucerArcadeMachine.Striker, ArcadeMachineBaseIds.CrystalTowerStriker, "Hummer", 29, 3, waitsForReady: true),
        new GaugePlayer(GoldSaucerArcadeMachine.Toss, ArcadeMachineBaseIds.MonsterToss, "BasketBall", 10, 1, waitsForReady: true),
        new ClawPlayer(GoldSaucerArcadeMachine.Paw, ArcadeMachineBaseIds.MooglesPaw, "UfoCatcher")
    ];

    private const int IsStartedOffset = 0x2D0;
    private const int IsPausedOffset = 0x2D1;
    private const int IsAnimatingOffset = 0x2D4;

    private readonly string scope = GoldSaucerArcadeMachineHelper.GetScope(machine);
    private readonly string throttleKey = $"Saucy.{GoldSaucerArcadeMachineHelper.GetModuleName(machine)}";

    public GoldSaucerArcadeMachine Machine => machine;

    private bool IsEnabled => GoldSaucerArcadeMachineHelper.IsEnabled(machine);

    public bool IsInActiveMinigame => TryGetWindow(out _);

    public static ArcadePlayer? Find(GoldSaucerArcadeMachine machine) => Array.Find(All, player => player.Machine == machine);

    public static ArcadePlayer? FindEnabled() => Array.Find(All, static player => player.IsEnabled);

    protected abstract void Play(AtkUnitBase* window);

    protected abstract string Describe(AtkUnitBase* window);

    protected static bool IsReady(AtkUnitBase* window)
    {
        var data = (byte*)window;
        return data[IsStartedOffset] != 0 && data[IsPausedOffset] == 0 && data[IsAnimatingOffset] == 0;
    }

    protected static void SendButtonEvent(AtkUnitBase* window, uint buttonNodeId, AtkEventType type, int param)
    {
        var button = window->GetNodeById(buttonNodeId);
        if (button == null)
        {
            return;
        }

        var evt = stackalloc AtkEvent[]
        {
            new()
            {
                Node = button, Target = (AtkEventTarget*)button, Param = (uint)param, NextEvent = null
            }
        };
        window->ReceiveEvent(type, param, evt);
    }

    private bool TryGetWindow(out AtkUnitBase* window)
    {
        window = (AtkUnitBase*)Svc.GameGui.GetAddonByName(addonName).Address;
        return window != null && window->IsVisible;
    }

    public void ResetSession(bool unregisterMachines = true)
    {
        ArcadeMachineSession.ResetRunState(machine);
        ArcadeMachineGate.ClearFlow(scope);
        if (unregisterMachines)
        {
            ObjectHelper.ClearTrackedObjects(scope);
        }

        EzThrottler.Throttle($"{throttleKey}.Interact", 0, true);
        EzThrottler.Throttle($"{throttleKey}.Interact.Target", 0, true);
        EzThrottler.Throttle($"{throttleKey}.StartMenu", 0, true);
        EzThrottler.Throttle(GoldSaucerArcadeMachineHelper.GetDeclineStartThrottleKey(machine), 0, true);
    }

    public void PrepareSession()
    {
        ResetSession(unregisterMachines: false);
        ObjectHelper.SetTrackedObjects(scope, baseIds, logLabel: GoldSaucerArcadeMachineHelper.GetModuleName(machine));
        if (FindNearestMachine() != null)
        {
            ArcadeMachineGate.MarkFlow(scope);
        }
    }

    public void RunModule()
    {
        try
        {
            if (ArcadeMachineSession.TickPendingShutdown(machine, IsInActiveMinigame))
            {
                return;
            }

            ArcadeMachineGate.TryReclaimSession(scope, HasMinigameUi, IsMachineNearby);

            if (HasSessionUi())
            {
                if (SelectStringHelper.TryGetArcadeMenu(out var menu) &&
                    SelectStringHelper.IsArcadeYesnoMenu(menu))
                {
                    TryConfirmStart(menu);
                    return;
                }

                if (!TryConfirmStart() && TryGetWindow(out var window))
                {
                    Play(window);
                }

                return;
            }

            if (Svc.Condition[ConditionFlag.OccupiedInQuestEvent] &&
                ArcadeMachineGate.IsUnrelatedQuestOccupancy(scope, HasMinigameUi, IsMachineNearby))
            {
                DisableForMissingMachine();
                return;
            }

            if (ArcadeMachineSession.BlocksRewardHandling(machine) ||
                ArcadeMachineSession.IsPlayingFinalRound(machine))
            {
                return;
            }

            if (!GoldSaucerArcadeRunSession.ShouldContinue(machine))
            {
                if (GoldSaucerArcadeRunSession.IsGoalReached(machine))
                {
                    ArcadeMachineSession.RequestShutdown(machine, goalReached: true);
                }

                return;
            }

            if (GoldSaucerArcadeFakeBreak.IsActive(machine) ||
                AutoRetainerPause.IsBlocking)
            {
                ArcadeMachineSession.ClearInteractPending(machine);
                return;
            }

            var nearest = FindNearestMachine();
            if (nearest == null)
            {
                DisableForMissingMachine();
                return;
            }

            if (ArcadeMachineSession.IsInteractPending(machine) &&
                !ArcadeMachineSession.TryClearStaleInteractPending(machine, HasSessionUi))
            {
                return;
            }

            if (!ObjectHelper.TryInteractWithObject(nearest, $"{throttleKey}.Interact"))
            {
                return;
            }

            ArcadeMachineSession.SetInteractPending(machine, true);
            ArcadeMachineGate.MarkFlow(scope);
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, $"[Arcade] {machine} failed");
        }
    }

    private bool HasMinigameUi() => IsInActiveMinigame || ObjectHelper.HasInitiatedArcadeMenu(scope);

    private bool HasSessionUi() =>
        HasMinigameUi() ||
        (ArcadeMachineGate.IsInFlow(scope) && ArcadeMachineGate.HasVisibleArcadeStartMenu());

    private bool IsMachineNearby() => FindNearestMachine() != null;

    private bool TryConfirmStart(AddonSelectString* menu = null) =>
        ArcadeMachineGate.TryConfirmStartMenu(machine, $"{throttleKey}.StartMenu", menu: menu);

    private void DisableForMissingMachine()
    {
        WarnAboutMissingMachine();
        GoldSaucerArcadeRunSession.ClearStopForDutyFinder(machine);
        GoldSaucerArcadeFakeBreak.Clear(machine);
        C.SetModuleEnabled(GoldSaucerArcadeMachineHelper.GetModuleName(machine), false);
        C.Save();
    }

    private void WarnAboutMissingMachine() =>
        DuoLog.Warning(Loc.Format(GamesStrings.XNoMachineNearbyMoveCloserToIt, Loc.T(GoldSaucerArcadeMachineHelper.GetDisplayName(machine))));

    private float GetMaxDistance(IGameObject obj) => obj.BaseId == baseIds[0] ? 1f : 4f;

    private IGameObject? FindNearestMachine() =>
        ObjectHelper.FindNearest(scope, ObjectHelper.GetMachineDistance, GetMaxDistance);

    private bool IsAnyMachineInRange()
    {
        foreach (var obj in Svc.Objects)
        {
            if (Array.IndexOf(baseIds, obj.BaseId) >= 0 && ObjectHelper.GetMachineDistance(obj) <= GetMaxDistance(obj))
            {
                return true;
            }
        }

        return false;
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled && !IsAnyMachineInRange())
        {
            WarnAboutMissingMachine();
            return;
        }

        if (enabled)
        {
            GoldSaucerArcadeMachineHelper.DisableConflictingModules(machine);
        }

        C.SetModuleEnabled(GoldSaucerArcadeMachineHelper.GetModuleName(machine), enabled);
        C.Save();
    }

    public void DrawSettings() =>
        GoldSaucerRunSettingsUi.Draw(machine, GamesStrings.PlaysByItselfWhileYouStandAtTheMachine);

    public void DrawDebug()
    {
        ImGuiEx.Text($"Module enabled: {IsEnabled}");
        ImGuiEx.Text($"Play X: {GoldSaucerArcadeRunSession.PlayXTimes(machine)}");
        ImGuiEx.Text($"Pending shutdown: {ArcadeMachineSession.IsPendingShutdown(machine)}");
        ImGuiEx.Text($"Playing final round: {ArcadeMachineSession.IsPlayingFinalRound(machine)}");
        ImGuiEx.Text($"Remaining: {GoldSaucerArcadeRunSession.GetRemaining(machine)}");
        ImGuiEx.Text($"Interact pending: {ArcadeMachineSession.IsInteractPending(machine)}");
        ImGuiEx.Text($"In quest event: {Svc.Condition[ConditionFlag.OccupiedInQuestEvent]}");
        ImGuiEx.Text($"Results UI: {uiReaderGamesResults.HasResultsUI}");
        ImGuiEx.Text($"Flow active: {ArcadeMachineGate.IsInFlow(scope)}");

        var nearest = FindNearestMachine();
        ImGuiEx.Text(nearest == null
            ? "Nearest machine: none"
            : $"Nearest machine: {nearest.Name.TextValue} ({nearest.BaseId}) dist={ObjectHelper.GetHorizontalEdgeDistance(nearest):F2}");
        ImGuiEx.Text(TryGetWindow(out var window) ? $"{addonName}: {Describe(window)}" : $"{addonName}: not open");
    }
}
