using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.XocDia.SevenGates;

/// <summary>
/// Where Xóc Đĩa 2009 keeps its jackpot, "Hũ Phụng" (docs/cong/go88/HOP-DONG-XOC-DIA.md "Hũ Phụng", V803 — LAB ONLY): the Phoenix
/// house room, room 9, the one room whose rounds draw the four slot cells (<see cref="global::Games.XocDia.SevenGates.XocDiaSevenGatesSlot"/>)
/// while the jackpot runs. One place for the store, the hosts, the admin's ask and the worker's.
/// </summary>
public static class XocDiaSevenGatesJackpotRoom
{
    /// <summary>The version's game: its row in game.jackpot_pool (V803).</summary>
    public const short GameId = 2009;

    /// <summary>The Phoenix house room (V800): the last of the four, Mu 1004.</summary>
    public const short Room = 9;

    /// <summary>
    /// The gate an operator's ask is written on: "the bowl's gate" — no eid of the client's seven. The close names the real one, the
    /// gate of the bowl's figure, and writes it as the ask pops (V803's CHECK and trigger; <see cref="JackpotStore"/>'s askGate close).
    /// </summary>
    public const short BowlGate = 7;
}

/// <summary>
/// The Phoenix room's close as <see cref="XocDiaRoundStore.CloseWithJackpotAsync"/> did it: whether it closed, the four cells it laid,
/// and the jackpot's decision — the round's pop (asked or by its cells), a cancelled ask, or null.
/// </summary>
public sealed record XocDiaSevenGatesClose(bool Closed, IReadOnlyList<int>? Cells, JackpotPop? Jackpot)
{
    /// <summary>A round that was not closed by this call: not open, not due, or the lease not held.</summary>
    public static readonly XocDiaSevenGatesClose NotClosed = new(false, null, null);
}
