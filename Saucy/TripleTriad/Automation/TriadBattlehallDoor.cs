using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using Saucy.Framework;
using Saucy.IPC;
namespace Saucy.TripleTriad;

internal static unsafe class TriadBattlehallDoor
{
    private const uint DutyId = 195;
    private const uint ExitBaseId = 2007526;
    private const string ThrottleKey = "Saucy.BattlehallDoor";
    private const int ClickMs = 1000;
    private const float NpcTalkRange = 5f;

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
        var position = ObjectHelper.FindNearestByBaseId(npcInfo.ENpcBaseId)?.Position ?? npcInfo.WorldPosition!.Value;
        if (Vnavmesh.IsWithinHorizontalRange(position, NpcTalkRange))
        {
            Vnavmesh.StopPath();
            return true;
        }

        if (!Vnavmesh.IsMoving() && EzThrottler.Throttle($"{ThrottleKey}.Walk", 1000))
        {
            Vnavmesh.TryPathfindAndMoveCloseTo(position, false, NpcTalkRange - 1f);
        }

        return false;
    }

    public static void WalkAndTalk(IGameObject? target)
    {
        if (target == null || !Player.Interactable || Svc.Condition[ConditionFlag.OccupiedInQuestEvent])
        {
            return;
        }

        if (ObjectHelper.IsInInteractRange(target))
        {
            Vnavmesh.StopPath();
            ObjectHelper.TryInteractWithObject(target, $"{ThrottleKey}.Interact");
        }
        else if (!Vnavmesh.IsMoving() && EzThrottler.Throttle($"{ThrottleKey}.Walk", ClickMs))
        {
            Vnavmesh.TryPathfindAndMoveCloseTo(target.Position, false, 2f);
        }
    }
}
