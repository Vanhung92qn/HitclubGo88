using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.MiniPoker;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.MiniPoker;

/// <summary>Mini Poker on the wire (MiniPokerMessageHandler.ts:57-61): five cards and <c>iJ</c> at the top; no lines.</summary>
internal sealed class MiniPokerWire : ISlotWire
{
    public ISlotMachine Machine { get; } = SlotMachines.Of(MiniPokerMachine.Gid)!;

    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots) => SlotFrames.Subscribed(Machine.GameId, jackpots, lines: null);

    public JsonArray Spun(SlotSpinTaken spin) => SlotFrames.HandSpun(spin.GameId, spin.Paid, spin.Symbols, spin.Jackpot);
}
