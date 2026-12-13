using System.Text.Json.Nodes;
using Games.Slots;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.KimCuong.AnyTwo;

/// <summary>
/// Kim Cương AnyTwo on the generation-B wire (docs/cong/go88/HOP-DONG-MINI-SLOT.md §3.2). The version runs under its canonical id
/// (<see cref="SlotMachines.KimCuongAnyTwoGid"/>, 2202), its client names it 202 and drops every frame of another gid
/// (KimCuongController.ts:316, <c>i.gid === GAME.KIM_CUONG</c>). A spin tells its id, <c>sid</c>: the client shows "#" + sid before it
/// stops the reels, and without it the reels turn forever (KimCuongController.ts:255-261). Its twenty lines are the client's own: no
/// <c>ls</c>.
/// </summary>
internal sealed class KimCuongAnyTwoWire : ISlotWire
{
    /// <summary>The gid the generation-B client knows Kim Cương by (GAME.KIM_CUONG; vgmn_202, MessageCardGameHandler.ts:143-144).</summary>
    public const short ClientGid = 202;

    public ISlotMachine Machine { get; } = SlotMachines.Of(SlotMachines.KimCuongAnyTwoGid)!;

    public short ClientGameId => ClientGid;

    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots) => SlotFrames.Subscribed(ClientGid, jackpots, lines: null);

    public JsonArray Spun(SlotSpinTaken spin) => LineWires.Spun(ClientGid, spin, spin.SpinId);
}
