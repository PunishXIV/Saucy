using ECommons.Automation;
using ECommons.Automation.UIInput;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using static ECommons.GenericHelpers;
namespace Saucy.Framework;

internal static unsafe class DutyFinderJoin
{
    private const uint JoinButtonNodeId = 74;

    public static void Tick(uint dutyId)
    {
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
