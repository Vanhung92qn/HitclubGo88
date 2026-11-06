using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Avenger;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.Avenger;

/// <summary>
/// Avenger on the wire (docs/HOP-DONG-SLOT-LON.md §13.1, DiabloFullScreenGameView.ts:678-732): its client draws its 20 lines from
/// 1300's <c>ls</c> (line 1 the top row), keeps only the jackpot rows naming gid 218, counts free spins from <c>fss</c> and opens
/// the six stones from <c>MG</c>; <c>sbs</c> is the grid with its wild reels covered, as it was paid. It has no X2: no <c>lss</c>,
/// <c>taxes</c> or <c>lsp</c>, which its client never reads.
/// </summary>
internal sealed class AvengerWire : IBigSlotWire
{
    public ISlotMachine Machine { get; } = SlotMachines.Of(AvengerMachine.Gid)!;

    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots) => Subscribed(jackpots, [], null);

    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots, IReadOnlyList<SlotFreeSpinsLeft> freeSpins, SlotGamblePlaying? gambling) =>
        BigSlotWires.Subscribed(Machine, jackpots, freeSpins, gambling);

    public JsonArray Spun(SlotSpinTaken spin) => BigSlotWires.Spun(Machine, spin);

    public JsonArray Trial(SlotTrialSpin spin) => BigSlotWires.Trial(Machine, spin);

    /// <summary>Never told: 1306 for a version without X2 is refused before any pick (SlotCommands).</summary>
    public JsonArray Picked(SlotGamblePicked picked) =>
        throw new InvalidOperationException($"Game {AvengerMachine.Gid} has no X2 to tell a pick of.");

    public JsonArray Jackpots(IReadOnlyList<SlotJackpotShown> jackpots) => BigSlotFrames.Jackpots(Machine.GameId, jackpots);
}
