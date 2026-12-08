using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using System.Collections.Generic;

namespace Saucy.Mahjong;

internal static unsafe class MahjongGame
{
    // EmjGame offsets from IDA (AgentEmj event handler and Update state machine); not in ClientStructs.
    private const int ActionOffset = 0xF88;
    private const int StateOffset = 0xF8C;
    private const int OptionsOffset = 0x8;
    private const int OptionCountOffset = 0xFA8;

    public const uint CallPromptState = 14;
    public const uint SubmitState = 24;

    public static AgentEmj.EmjGame* GetGame()
    {
        var agent = (AgentEmj*)AgentModule.Instance()->GetAgentByInternalId(AgentId.Emj);
        return agent != null && agent->AgentInterface.IsAgentActive() ? agent->Game : null;
    }

    public static uint GetState(AgentEmj.EmjGame* game) => *(uint*)((byte*)game + StateOffset);

    public static uint GetAction(AgentEmj.EmjGame* game) => *(uint*)((byte*)game + ActionOffset);

    public static List<uint> GetOptions(AgentEmj.EmjGame* game)
    {
        var count = *(sbyte*)((byte*)game + OptionCountOffset);
        var options = new List<uint>();
        for (var i = 0; i < count && i < 16; i++)
        {
            options.Add(*(uint*)((byte*)game + OptionsOffset + (i * 4)));
        }

        return options;
    }

    public static bool IsDecisionPending(uint state) => state is CallPromptState or (>= 21 and <= 23);

    // Same path as the turn timer running out: state 24 with no chosen action makes the game's own AI play the seat.
    public static void LetGameAiPlay(AgentEmj.EmjGame* game)
    {
        *(uint*)((byte*)game + ActionOffset) = 0;
        *(uint*)((byte*)game + StateOffset) = SubmitState;
    }
}
