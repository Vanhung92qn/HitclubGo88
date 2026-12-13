using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.MiniPoker;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.MiniPoker;

/// <summary>
/// Mini Poker on the generation-B wire (docs/cong/go88/HOP-DONG-MINI-SLOT.md §3.1): the same version and gid as Sunwin's
/// (<see cref="MiniPokerWire"/>), and a spin tells its id, <c>sid</c>, shown as "#" + sid (MinipokerController.ts:330-331; missing, the
/// client shows "#undefined").
/// </summary>
internal sealed class MiniPokerSimmsJsonWire : ISlotWire
{
    public ISlotMachine Machine { get; } = SlotMachines.Of(MiniPokerMachine.Gid)!;

    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots) => SlotFrames.Subscribed(Machine.GameId, jackpots, lines: null);

    public JsonArray Spun(SlotSpinTaken spin) => SlotFrames.HandSpun(Machine.GameId, spin.Paid, spin.Symbols, spin.Jackpot, spin.SpinId);
}
