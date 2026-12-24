using ECommons.Automation;
using ECommons.Automation.UIInput;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Enums;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using static ECommons.GenericHelpers;
namespace Saucy.Framework;

internal static unsafe class DutyFinderJoin
{
    private const uint JoinButtonNodeId = 74;

    // The game sends these with every queue request, so ones left on for another duty would apply here too.
    public static void ResetOptions()
    {
        var finder = ContentsFinder.Instance();
        finder->LootRules = ContentsFinder.LootRule.Normal;
        finder->IsUnrestrictedParty = false;
        finder->IsMinimalIL = false;
        finder->IsSilenceEcho = false;
        finder->IsExplorerMode = false;
        finder->IsLevelSync = false;
        finder->IsLimitedLevelingRoulette = false;
    }

    public static bool TryLeaveQueue(uint dutyId)
    {
        var queue = ContentsFinder.Instance()->GetQueueInfo();
        if (queue->QueueState is not (ContentsFinderQueueState.Pending or ContentsFinderQueueState.Queued))
        {
            return false;
        }

        foreach (var entry in queue->QueuedEntries)
        {
            if (IsDuty(entry, dutyId))
            {
                queue->CancelQueue();
                return true;
            }
        }

        return false;
    }

    public static void Tick(uint dutyId)
    {
        ResetOptions();
        var agent = AgentContentsFinder.Instance();
        if (!TryGetAddonByName<AtkUnitBase>("ContentsFinder", out var finder) || !finder->IsReady() || !IsDuty(agent->SelectedDuty, dutyId))
        {
            if (EzThrottler.Throttle("Saucy.DutyFinder.Open", 2500))
            {
                agent->OpenRegularDuty(dutyId);
            }

            return;
        }

        if (agent->SelectedContent.Count != 1 || !IsDuty(agent->SelectedContent[0], dutyId))
        {
            if (EzThrottler.Throttle("Saucy.DutyFinder.Tick", 1000))
            {
                TickCheckbox(agent, finder, dutyId);
            }

            return;
        }

        var join = finder->GetComponentButtonById(JoinButtonNodeId);
        if (join != null && join->IsEnabled && join->AtkResNode->IsVisible() && EzThrottler.Throttle("Saucy.DutyFinder.Join", 5000))
        {
            join->ClickAddonButton(finder);
        }
    }

    private static bool IsDuty(ContentsId duty, uint dutyId) => duty.ContentType == ContentsType.Regular && duty.Id == dutyId;

    private static void TickCheckbox(AgentContentsFinder* agent, AtkUnitBase* finder, uint dutyId)
    {
        if (agent->SelectedContent.Count > 0)
        {
            Callback.Fire(finder, true, 13);
            return;
        }

        for (var i = 0; i < agent->ContentList.Count; i++)
        {
            var entry = agent->ContentList[i].Value;
            if (entry != null && IsDuty(entry->Id, dutyId))
            {
                Callback.Fire(finder, true, 3, (uint)(i + 1));
                return;
            }
        }
    }
}
