using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.ThanTai.Classic;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.ThanTai.Classic;

/// <summary>
/// Sunwin's Thần Tài (204) on the wire (docs/HOP-DONG-SLOT-LON.md §3–§8, ASFullScreenGameView.ts:731-801): its client takes its 25 lines from
/// 1300's <c>ls</c>, keeps only the jackpot rows naming gid 204, counts free spins from <c>fss</c>, opens Lucky Cat Treasure
/// from <c>MG</c> and X2 from <c>lsp</c> and <c>lss</c>.
/// </summary>
internal sealed class ThanTaiClassicWire : IBigSlotWire
{
    public ISlotMachine Machine { get; } = SlotMachines.Of(ThanTaiClassicMachine.Gid)!;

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
