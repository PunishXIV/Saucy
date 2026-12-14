using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using ECommons.GameHelpers;
using Saucy.Framework;
using Saucy.IPC;
using Saucy.Resources.Chat;
using System;
using System.Numerics;
using System.Threading.Tasks;
namespace Saucy.TripleTriad;

internal static unsafe partial class TriadMapNavigation
{
    private const float NpcInteractionRange = 6f;

    private const float NpcMinStandoffDistance = 2.75f;
    private const float NpcStopDistance = 4.5f;
    private static readonly TimeSpan DefaultNavigationTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan RouteStartTimeout = TimeSpan.FromSeconds(10);

    private static PendingNavigation? _pending;
    private static bool _frameworkSubscribed;

    public static bool IsNavigationActive => _pending != null;

    public static bool IsTravelingToNpcTerritory =>
        _pending is { Phase: NavigationPhase.Traveling } &&
        Svc.ClientState.TerritoryType != _pending.TargetTerritoryId;

    public static void HandleMapClick(MapLinkPayload location, TriadNpc? npc, TriadNavigationGoal goal)
    {
        if (TryRejectLockedNpcOnClick(npc))
        {
            return;
        }

        if (TriadBattleHall.ShouldBlockMapNavigation(npc, location))
        {
            TriadBattleHall.PrintNavigationBlocked();
            return;
        }

        if (npc != null &&
            _pending?.Npc.Id == npc.Id &&
            _pending.NavigationGoal == goal)
        {
            return;
        }

        TriadCardTour.Stop();
        if (npc == null || !TryTravelAndPlay(npc, goal))
        {
            Svc.GameGui.OpenMapWithMapLink(location);
        }
    }

    public static bool TryTravelAndPlay(TriadNpc npc, TriadNavigationGoal goal)
    {
        if (!TryBeginNavigation(npc, goal))
        {
            return false;
        }

        TriadRunSession.PrepareNavigationRunMode(npc, goal);
        TriadRun.OnNpcSelected(npc, [], true, true);
        return true;
    }

    private static bool TryBeginNavigation(TriadNpc npc, TriadNavigationGoal goal)
    {
        if (!MappingTheRealm.IsInstalled)
        {
            Svc.Chat.Print(ChatStrings.InstallOrUpdateMappingTheRealmToTravelToNPCsFromSaucy);
            return false;
        }

        if (!GameNpcDB.Get().mapNpcs.TryGetValue(npc.Id, out var info))
        {
            return false;
        }

        ClearPending();

        var (territoryId, baseId, position) = ResolveTravelTarget(info);
        _pending = new()
        {
            Npc = npc,
            NavigationGoal = goal,
            TargetTerritoryId = territoryId,
            TargetBaseId = baseId,
            Destination = position,
            StartedUtc = DateTime.UtcNow,
            PhaseStartedUtc = DateTime.UtcNow
        };

        if (!MappingTheRealm.IsPathing() && IsPlayerWithinNpcInteractionRange(_pending))
        {
            _pending.Phase = NavigationPhase.AtNpc;
        }

        EnsureFrameworkSubscription();
        return true;
    }

    private static (uint TerritoryId, uint BaseId, Vector3 Position) ResolveTravelTarget(GameNpcInfo info) =>
        info.ENpcBaseId switch
        {
            1021294 => (759, 1024797, new(20.7f, 0f, -42.4f)), // Kiuka, rebuilt Doman Enclave
            _ => (info.TerritoryId, info.ENpcBaseId, info.WorldPosition ?? Vector3.Zero)
        };

    private static bool TryRejectLockedNpcOnClick(TriadNpc? npc) =>
        TriadNpcUnlockHelper.TryRejectForClick(npc, out var _);

    public static bool TryRejectLockedNpcDuringNavigation(TriadNpc? npc)
    {
        if (!TriadNpcUnlockHelper.TryReject(npc, out var reason))
        {
            return false;
        }

        TriadNpcUnlockHelper.Announce(reason);
        CancelActiveNavigation();
        return true;
    }

    public static void CancelActiveNavigation()
    {
        TriadRunSession.ClearNavigationDeckBuildOverride();

        ClearPending();
    }

    public static void Tick()
    {
        var pending = _pending;
        if (pending == null)
        {
            return;
        }

        if (TriadUiState.IsAutomationFlowActive())
        {
            CancelActiveNavigation();
            return;
        }

        if (TryRejectLockedNpcDuringNavigation(pending.Npc))
        {
            return;
        }

        TriadRun.EnsureNavigationDeckOptimizerStarted(pending.Npc);

        if (pending.Phase == NavigationPhase.Traveling ||
            TriadRun.IsNavigationBlockedWaitingForOptimizer(pending.Npc) ||
            IsPlayerWithinNpcInteractionRange(pending))
        {
            pending.StartedUtc = DateTime.UtcNow;
        }
        else if (DateTime.UtcNow - pending.StartedUtc > DefaultNavigationTimeout)
        {
            Svc.Chat.PrintError(ChatStrings.NavigationTimedOut);
            ClearPending();
            return;
        }

        switch (pending.Phase)
        {
            case NavigationPhase.Traveling:
                TickTraveling(pending);
                return;

            case NavigationPhase.AtNpc:
                TickAtNpc(pending);
                return;

            case NavigationPhase.StartingTriadMatch:
                TickStartingTriadMatch(pending);
                return;
        }
    }

    private static void TickTraveling(PendingNavigation pending)
    {
        if (pending.Route == null)
        {
            // MTR refuses a new route until the one just stopped has ended.
            if (MappingTheRealm.IsPathing())
            {
                if (DateTime.UtcNow - pending.PhaseStartedUtc > RouteStartTimeout)
                {
                    Svc.Chat.PrintError(ChatStrings.MappingTheRealmIsBusyTryAgainInAMoment);
                    ClearPending();
                }

                return;
            }

            pending.Route = MappingTheRealm.PathToInteractable(
                pending.TargetTerritoryId, pending.Destination, pending.TargetBaseId, NpcStopDistance);
            Svc.Chat.Print(Loc.Format(ChatStrings.MovingToX, pending.Npc.Name));
            return;
        }

        if (!pending.Route.IsCompleted)
        {
            return;
        }

        if (!pending.Route.IsCompletedSuccessfully && !IsPlayerWithinNpcInteractionRange(pending))
        {
            Svc.Chat.PrintError(pending.Route.IsCanceled
                ? Loc.Format(ChatStrings.TravelToXWasCancelled, pending.Npc.Name)
                : Loc.Format(ChatStrings.CouldNotTravelToXX, pending.Npc.Name,
                    pending.Route.Exception!.GetBaseException().Message));
            ClearPending();
            return;
        }

        pending.Phase = NavigationPhase.AtNpc;
        pending.PhaseStartedUtc = DateTime.UtcNow;
    }

    public static bool TryGetPendingNpc(out TriadNpc? npc)
    {
        npc = _pending?.Npc;
        return npc != null;
    }

    public static bool IsAwaitingTriadStartDialog() =>
        _pending?.Phase == NavigationPhase.StartingTriadMatch;

    public static bool TryAdvanceTriadStartDialog()
    {
        if (TalkHelper.IsVisible())
        {
            if (!IsStableForNpcCommands())
            {
                return false;
            }

            if (SelectYesnoHelper.TryGetTriadYesno(out var talkYesno) &&
                SelectYesnoHelper.PressYes(talkYesno))
            {
                TriadNpcGate.MarkDialogueFlow();
                return true;
            }

            if (TalkHelper.TryAdvance("SaucyNavTalk"))
            {
                TriadNpcGate.MarkDialogueFlow();
                return true;
            }

            return false;
        }

        if (SelectStringHelper.IsNpcListMenuVisible() &&
            SelectStringHelper.TrySelectTriadEntry())
        {
            TriadNpcGate.MarkDialogueFlow();
            return true;
        }

        if (!IsStableForNpcCommands())
        {
            return false;
        }

        if (SelectYesnoHelper.TryGetTriadYesno(out var yesno) &&
            SelectYesnoHelper.PressYes(yesno))
        {
            TriadNpcGate.MarkDialogueFlow();
            return true;
        }

        return false;
    }

    private static void ClearPending()
    {
        TriadRun.SyncDeckOptimizerBackgroundPause();
        if (_pending?.Route is { IsCompleted: false })
        {
            MappingTheRealm.Stop();
        }
        else if (_pending is { Phase: not NavigationPhase.Traveling })
        {
            StopVnavIfRunning();
        }

        _pending = null;
    }

    private static bool IsBetweenAreas() => Svc.Condition[ConditionFlag.BetweenAreas];

    private static bool CanBeginLocalNavigation() =>
        Player.Interactable &&
        !IsBetweenAreas() &&
        !Player.IsAnimationLocked &&
        !Svc.Condition[ConditionFlag.Jumping] &&
        !Svc.Condition[ConditionFlag.MountOrOrnamentTransition] &&
        !Svc.Condition[ConditionFlag.Casting];

    private static bool IsStableForNpcCommands() =>
        !Svc.Condition[ConditionFlag.Mounted] &&
        CanBeginLocalNavigation();

    private static bool IsReadyForNpcInteraction() =>
        EnsureDismountedForNpcInteraction() && IsStableForNpcCommands();

    private static void EnsureFrameworkSubscription()
    {
        if (_frameworkSubscribed)
        {
            return;
        }

        Svc.Framework.Update += OnFrameworkUpdate;
        _frameworkSubscribed = true;
    }

    private static void OnFrameworkUpdate(IFramework _)
    {
        Tick();

        if (_pending == null && _frameworkSubscribed)
        {
            Svc.Framework.Update -= OnFrameworkUpdate;
            _frameworkSubscribed = false;
        }
    }

    private enum NavigationPhase
    {
        Traveling,
        AtNpc,
        StartingTriadMatch
    }

    private sealed class PendingNavigation
    {
        public bool AnnouncedTriadStart;
        public required Vector3 Destination;
        public required TriadNavigationGoal NavigationGoal;
        public required TriadNpc Npc;
        public int NpcInteractionAttempts;
        public NavigationPhase Phase;
        public DateTime PhaseStartedUtc;
        public Task? Route;
        public DateTime StartedUtc;
        public required uint TargetBaseId;
        public required uint TargetTerritoryId;
    }
}
