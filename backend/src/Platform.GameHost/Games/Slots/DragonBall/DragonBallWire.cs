using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.DragonBall;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.DragonBall;

/// <summary>
/// Dragon Ball on the wire (DragonBallMessageHandler.ts:56-62, 71-72): its client takes its lines from 1300's <c>ls</c>, and
/// without them refuses to spin: "Vui lòng chọn dòng" (DragonBallGameView.ts:263).
/// </summary>
internal sealed class DragonBallWire : ISlotWire
{
    public ISlotMachine Machine { get; } = SlotMachines.Of(DragonBallMachine.Gid)!;

    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots) => SlotFrames.Subscribed(Machine.GameId, jackpots, Machine.Lines);

    public JsonArray Spun(SlotSpinTaken spin) => LineWires.Spun(spin);
}
