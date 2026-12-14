using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
namespace Saucy.TripleTriad.UI;

internal static unsafe class TriadPrepRequestReader
{
    private const int MinRootChildCount = 9;
    private const int RulesGroupAIndex = 6;
    private const int RulesGroupBIndex = 7;
    private const int NpcNameIndex = 8;
    private const int TournamentAtkValueIndex = 2;

    public const int RegionalRuleSlot0 = 0;
    public const int RegionalRuleSlot1 = 1;

    public static void Read(AddonRequest* addon, UIStateTriadPrep state)
    {
        state.decks.Clear();
        state.npc = string.Empty;

        var baseNode = &addon->AtkUnitBase;
        state.isTournament = baseNode->AtkValuesCount > TournamentAtkValueIndex &&
                             baseNode->AtkValues[TournamentAtkValueIndex] is { Type: AtkValueType.Bool, Byte: not 0 };
        var nodeArrL0 = GUINodeUtils.GetImmediateChildNodes(baseNode->RootNode);
        if (nodeArrL0 is { Length: >= MinRootChildCount })
        {
            ReadLayout(nodeArrL0, state);
        }

        if (TriadTargetNpc.FromActiveMatch() is { } eventNpc)
        {
            state.npc = eventNpc.Name;
        }

        ReadClientRules(state);
    }

    private const int AgentRuleTableIndexA = 448;
    private const int AgentRuleIdC = 450;
    private const int AgentRuleTable = 472;

    // Regional rules are indexes into the agent's sorted rule table, the NPC's rules are row ids.
    private static void ReadClientRules(UIStateTriadPrep state)
    {
        var agent = (byte*)AgentModule.Instance()->GetAgentByInternalId(AgentId.TripleTriad);
        if (agent == null)
        {
            return;
        }

        uint[] rowIds =
        [
            agent[AgentRuleTable + 2 * agent[AgentRuleTableIndexA]],
            agent[AgentRuleTable + 2 * agent[AgentRuleTableIndexA + 1]],
            agent[AgentRuleIdC],
            agent[AgentRuleIdC + 1]
        ];

        for (var idx = 0; idx < rowIds.Length; idx++)
        {
            state.rules[idx] = GameDataLoader.FindRuleByRowId(rowIds[idx])?.GetCodeName() ?? string.Empty;
        }
    }

    private static void ReadLayout(AtkResNode*[] nodeArrL0, UIStateTriadPrep state)
    {
        var nodeRulesA = GUINodeUtils.PickNode(nodeArrL0, RulesGroupAIndex, nodeArrL0.Length);
        var nodeArrL1A = GUINodeUtils.GetImmediateChildNodes(nodeRulesA);
        if (nodeArrL1A is not null)
        {
            var nodeL2A1 = GUINodeUtils.PickNode(nodeArrL1A, 0, nodeArrL1A.Length);
            state.rules[3] = GUINodeUtils.GetNodeText(GUINodeUtils.PickChildNode(nodeL2A1, 2, 3)) ?? "";
            var nodeL2A2 = GUINodeUtils.PickNode(nodeArrL1A, 1, nodeArrL1A.Length);
            state.rules[2] = GUINodeUtils.GetNodeText(GUINodeUtils.PickChildNode(nodeL2A2, 2, 3)) ?? "";
        }

        var nodeRulesB = GUINodeUtils.PickNode(nodeArrL0, RulesGroupBIndex, nodeArrL0.Length);
        var nodeArrL1B = GUINodeUtils.GetImmediateChildNodes(nodeRulesB);
        if (nodeArrL1B is not null)
        {
            var nodeL2B1 = GUINodeUtils.PickNode(nodeArrL1B, 0, nodeArrL1B.Length);
            state.rules[1] = GUINodeUtils.GetNodeText(GUINodeUtils.PickChildNode(nodeL2B1, 2, 3)) ?? "";
            var nodeL2B2 = GUINodeUtils.PickNode(nodeArrL1B, 1, nodeArrL1B.Length);
            state.rules[0] = GUINodeUtils.GetNodeText(GUINodeUtils.PickChildNode(nodeL2B2, 2, 3)) ?? "";
        }

        var nodeNpc = GUINodeUtils.PickNode(nodeArrL0, NpcNameIndex, nodeArrL0.Length);
        state.npc = GUINodeUtils.GetNodeText(GUINodeUtils.GetChildNode(nodeNpc)) ?? "";
    }
}
