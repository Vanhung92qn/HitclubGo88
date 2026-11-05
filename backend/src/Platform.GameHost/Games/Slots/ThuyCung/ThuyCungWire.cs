using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.ThuyCung;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.ThuyCung;

/// <summary>
/// Thủy Cung on the wire (docs/HOP-DONG-SLOT-LON.md §11, MIBFullScreenGameView.ts:794-840): its client draws its 20 lines from
/// 1300's <c>ls</c>, keeps only the jackpot rows naming gid 205, counts free spins from <c>fss</c> and opens "Kho báu" from
/// <c>MG</c>. It has no X2: no <c>lss</c>, <c>taxes</c> or <c>lsp</c>, which its client never reads.
/// </summary>
internal sealed class ThuyCungWire : IBigSlotWire
{
    public ISlotMachine Machine { get; } = SlotMachines.Of(ThuyCungMachine.Gid)!;

    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots) => Subscribed(jackpots, [], null);

    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots, IReadOnlyList<SlotFreeSpinsLeft> freeSpins, SlotGamblePlaying? gambling) =>
        BigSlotWires.Subscribed(Machine, jackpots, freeSpins, gambling);

    public JsonArray Spun(SlotSpinTaken spin) => BigSlotWires.Spun(Machine, spin);

    public JsonArray Trial(SlotTrialSpin spin) => BigSlotWires.Trial(Machine, spin);

    /// <summary>Never told: 1306 for a version without X2 is refused before any pick (SlotCommands).</summary>
    public JsonArray Picked(SlotGamblePicked picked) =>
        throw new InvalidOperationException($"Game {ThuyCungMachine.Gid} has no X2 to tell a pick of.");

    public JsonArray Jackpots(IReadOnlyList<SlotJackpotShown> jackpots) => BigSlotFrames.Jackpots(Machine.GameId, jackpots);
}
