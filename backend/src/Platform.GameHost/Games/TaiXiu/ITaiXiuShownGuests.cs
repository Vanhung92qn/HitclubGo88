using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// What a virtual table shows bet beside a round's own positions — display only: no bet, no row, no ledger entry — for the narrator to tell with
/// them in every frame that shows the sides' totals (its snapshot, its live totals and the lobby's, the players at the close). A version without
/// one (Tài Xỉu 100: its crowd bets real money, in the positions already) tells the positions alone. Tài Xỉu MD5's:
/// <see cref="Md5.TaiXiuMd5VirtualTable"/> (Phiếu B M2, 2026-12-17).
/// </summary>
internal interface ITaiXiuShownGuests
{
    /// <summary>
    /// <paramref name="positions"/> — a side's money and players as the round's own bets make them — with what the table shows bet on
    /// <paramref name="round"/> added: while it takes bets, the chips down <paramref name="sinceOpened"/> into its betting (on the database's
    /// clock, the one that stamped its opening: <see cref="TaiXiuRoundView.Since"/>); once it stopped, every chip of it. Any thread; no I/O.
    /// </summary>
    SideTotals Shown(RoundRecord round, SideTotals positions, TimeSpan sinceOpened);

    /// <summary>
    /// The guests the table showed on the winning side of <paramref name="settled"/>, each with what it would have won as the round's bets win
    /// — for the lobby's ticker, beside the round's own winners (cmd 10; Phiếu A F4, the lead's way B, 2026-12-17). Never a guest of the losing
    /// side. None while the table shows nobody, or for a round without its dice. Any thread; no I/O.
    /// </summary>
    IReadOnlyList<TaiXiuRoundWinner> WinnersOf(RoundRecord settled);
}
