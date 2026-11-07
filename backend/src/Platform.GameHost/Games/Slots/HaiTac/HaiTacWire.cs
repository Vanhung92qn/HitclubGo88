using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.HaiTac;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.HaiTac;

/// <summary>
/// Hải Tặc on the wire (docs/HOP-DONG-SLOT-LON.md §12.1, BigCityFullScreenGameView.ts:775-852): its client takes its 25 lines from 1300's
/// <c>ls</c> (line 1 the middle row, as its line picker numbers them), keeps only the jackpot rows naming gid 217, counts free spins from
/// <c>fss</c>, opens "Tìm Báu Vật" from <c>MG</c> and X2 from <c>lsp</c> and <c>lss</c>. Nothing on the wire names a chain of free spins:
/// <c>sbs</c> is the grid as it was paid - covered, and in a chain stuck - and <c>crd</c>, <c>mX</c> are what each spin paid, a chain at ×2
/// doubled (docs/THIET-KE-SLOT-LON.md HT8, HT9).
/// </summary>
internal sealed class HaiTacWire : IBigSlotWire
{
    public ISlotMachine Machine { get; } = SlotMachines.Of(HaiTacMachine.Gid)!;

    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots) => Subscribed(jackpots, [], null);

    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots, IReadOnlyList<SlotFreeSpinsLeft> freeSpins, SlotGamblePlaying? gambling) =>
        BigSlotWires.Subscribed(Machine, jackpots, freeSpins, gambling);

    public JsonArray Spun(SlotSpinTaken spin) => BigSlotWires.Spun(Machine, spin);

    public JsonArray Trial(SlotTrialSpin spin) => BigSlotWires.Trial(Machine, spin);

    public JsonArray Picked(SlotGamblePicked picked)
    {
        ArgumentNullException.ThrowIfNull(picked);
        return BigSlotFrames.Picked(Machine.GameId, picked.Won, picked.Credit);
    }

    public JsonArray Jackpots(IReadOnlyList<SlotJackpotShown> jackpots) => BigSlotFrames.Jackpots(Machine.GameId, jackpots);
}
