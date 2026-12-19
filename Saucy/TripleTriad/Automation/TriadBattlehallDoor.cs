using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using Saucy.Framework;
using Saucy.IPC;
using System.Numerics;
using System.Threading.Tasks;
namespace Saucy.TripleTriad;

internal static unsafe class TriadBattlehallDoor
{
    private const uint DutyId = 195;
    private const uint ExitBaseId = 2007526;
    private const string ThrottleKey = "Saucy.BattlehallDoor";
    private const int ClickMs = 1000;
    private const int RetryMs = 5000;

    private static Task? route;

    public static bool IsInside => TriadBattleHall.IsBattleHallTerritory(Svc.ClientState.TerritoryType);

    public static void TickEnter()
    {
        if (DutyConfirmHelper.IsVisible())
        {
            if (DutyConfirmHelper.IsFor(TriadBattleHall.TerritoryId) && EzThrottler.Throttle($"{ThrottleKey}.Commence", 2000))
            {
                DutyConfirmHelper.TryCommence();
            }

            return;
        }

        if (!DutyConfirmHelper.IsQueued() && !Svc.Condition[ConditionFlag.BoundByDuty56] && Player.Interactable)
        {
            DutyFinderJoin.Tick(DutyId);
        }
    }

    public static void TickLeave()
    {
        if (Svc.Targets.Target?.BaseId == ExitBaseId && SelectYesnoHelper.TryGetVisible(out var yesno))
        {
            if (!SelectYesnoHelper.IsBlockedSystemPrompt(yesno) && EzThrottler.Throttle(ThrottleKey, ClickMs))
            {
                SelectYesnoHelper.PressYes(yesno);
            }

            return;
        }

        if (!TalkHelper.TryAdvance($"{ThrottleKey}.Talk"))
        {
            WalkAndTalk(ObjectHelper.FindNearestByBaseId(ExitBaseId));
        }
    }

    public static bool WalkToNpc(GameNpcInfo npcInfo)
    {
        if (route is { IsCompleted: false })
        {
            return false;
        }

        var npc = ObjectHelper.FindNearestByBaseId(npcInfo.ENpcBaseId);
        if (npc != null && ObjectHelper.IsInInteractRange(npc))
        {
            return true;
        }

        Walk(npc?.Position ?? npcInfo.WorldPosition!.Value, npcInfo.ENpcBaseId);
        return false;
    }

    public static void WalkAndTalk(IGameObject? target)
    {
        if (target == null || !Player.Interactable || Svc.Condition[ConditionFlag.OccupiedInQuestEvent] || route is { IsCompleted: false })
        {
            return;
        }

        if (ObjectHelper.IsInInteractRange(target))
        {
            ObjectHelper.TryInteractWithObject(target, $"{ThrottleKey}.Interact");
        }
        else
        {
            Walk(target.Position, target.BaseId);
        }
    }

    public static void StopWalk()
    {
        if (route is { IsCompleted: false })
        {
            MappingTheRealm.Stop();
        }

        route = null;
    }

    private static void Walk(Vector3 position, uint baseId)
    {
        if (!MappingTheRealm.IsPathing() && EzThrottler.Throttle($"{ThrottleKey}.Walk", RetryMs))
        {
            route = MappingTheRealm.PathToInteractable(Svc.ClientState.TerritoryType, position, baseId);
        }
    }
}
