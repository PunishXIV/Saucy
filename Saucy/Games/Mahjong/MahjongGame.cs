using FFXIVClientStructs.FFXIV.Client.Game.Emj;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System.Collections.Generic;

namespace Saucy.Mahjong;

internal static unsafe class MahjongGame
{
    // EmjGame offsets from IDA (AgentEmj event handler and Update state machine); not in ClientStructs.
    private const int ActionOffset = 0xF88;
    private const int StateOffset = 0xF8C;
    private const int ResultPageOffset = 0xF94;
    private const int ResultPageReady = 2;
    private const int OptionsOffset = 0x8;
    private const int OptionCountOffset = 0xFA8;
    private const int AiActionOffset = 0x470;

    private const string RunAiDecisionSignature = "40 55 56 57 48 83 EC 20 48 8B 71";
    private const string LocalSeatSignature = "48 8B 41 ?? 48 8B 88 ?? ?? ?? ?? 48 8B 91";

    public const uint OwnTurnState = 14;

    private static bool scanned;
    private static nint runAiDecision;
    private static nint localSeat;

    public static AgentEmj* GetAgent()
    {
        var agent = (AgentEmj*)AgentModule.Instance()->GetAgentByInternalId(AgentId.Emj);
        return agent != null && agent->AgentInterface.IsAgentActive() && agent->Game != null ? agent : null;
    }

    public static uint GetState(AgentEmj.EmjGame* game) => *(uint*)((byte*)game + StateOffset);

    public static bool IsResultPageReady(AgentEmj.EmjGame* game) => *(int*)((byte*)game + ResultPageOffset) == ResultPageReady;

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

    public static bool IsCallPrompt(uint state) => state is >= 21 and <= 23;

    public static ClientTable* GetTable(AgentEmj.EmjGame* game) =>
        game->Engine != null && game->Engine->Core != null ? game->Engine->Core->Table : null;

    public static bool TryGetLocalSeat(AgentEmj.EmjGame* game, out uint seat)
    {
        seat = 0;
        if (!EnsureFunctions() || game->Engine == null)
        {
            return false;
        }

        seat = ((delegate* unmanaged<EmjEngine*, uint>)localSeat)(game->Engine);
        return true;
    }

    public static bool TryGetAiAction(AgentEmj.EmjGame* game, out uint[] action)
    {
        action = [];
        if (!TryGetLocalSeat(game, out var seat) ||
            ((delegate* unmanaged<EmjEngine*, int, byte>)runAiDecision)(game->Engine, (int)seat) == 0)
        {
            return false;
        }

        var slot = (uint*)(*(byte**)((byte*)game->Engine + 8) + AiActionOffset);
        action = [slot[0], slot[1], slot[2], slot[3], slot[4]];
        return true;
    }

    // Event kind 0 is the table input the Mahjong window sends: [7, slot] discards a hand slot, [8] is the timeout action.
    public static void SendInput(AgentEmj* agent, params int[] values)
    {
        var atkValues = stackalloc AtkValue[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            atkValues[i].SetInt(values[i]);
        }

        var result = new AtkValue();
        agent->AgentInterface.ReceiveEvent(&result, atkValues, (uint)values.Length, 0);
    }

    public static bool EnsureFunctions()
    {
        if (!scanned)
        {
            scanned = true;
            if (!Svc.SigScanner.TryScanText(RunAiDecisionSignature, out runAiDecision) ||
                !Svc.SigScanner.TryScanText(LocalSeatSignature, out localSeat))
            {
                Svc.Log.Warning("[Mahjong] Game AI signatures were not found.");
            }
        }

        return runAiDecision != 0 && localSeat != 0;
    }
}
