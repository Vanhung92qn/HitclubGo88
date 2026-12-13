using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.KimCuong.Classic;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.KimCuong.Classic;

/// <summary>Kim Cương, its Classic version, on the wire (KimCuongMessageHandler.ts:57-61): its client knows its twenty lines (KimCuongGameView.ts:116): no <c>ls</c>.</summary>
internal sealed class KimCuongClassicWire : ISlotWire
{
    public ISlotMachine Machine { get; } = SlotMachines.Of(KimCuongClassicMachine.Gid)!;

    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots) => SlotFrames.Subscribed(Machine.GameId, jackpots, lines: null);

    public JsonArray Spun(SlotSpinTaken spin) => LineWires.Spun(spin);
}
