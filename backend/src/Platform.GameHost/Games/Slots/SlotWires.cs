using System.Text.Json.Nodes;
using Games.Slots;
using Platform.GameHost.Games.Slots.DragonBall;
using Platform.GameHost.Games.Slots.KimCuong;
using Platform.GameHost.Games.Slots.MiniPoker;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots;

/// <summary>How one version tells a spin and a subscription: what its client reads, and no more.</summary>
internal interface ISlotWire
{
    /// <summary>The version this tells; its gid is the machine's.</summary>
    ISlotMachine Machine { get; }

    JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots);

    JsonArray Spun(SlotSpinTaken spin);
}

/// <summary>The version of each gid the zone serves. Another version's wire joins here.</summary>
internal static class SlotWires
{
    public static IReadOnlyList<ISlotWire> All { get; } = [new MiniPokerWire(), new KimCuongWire(), new DragonBallWire()];

    public static ISlotWire? Of(long gameId) => All.FirstOrDefault(wire => wire.Machine.GameId == gameId);
}

/// <summary>What the versions with lines tell alike: <c>wls</c>, one entry a line paid.</summary>
internal static class LineWires
{
    public static JsonArray Spun(SlotSpinTaken spin) =>
        SlotFrames.LinesSpun(spin.GameId, spin.Paid, spin.Symbols, spin.Lines.Select(line => new SlotLineShown(line.Line, line.Jackpot)));
}
