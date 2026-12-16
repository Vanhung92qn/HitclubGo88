using System.Collections.Immutable;

namespace Platform.GameHost.Tables;

// The balances a round's own frames show (the portal lead, 2026-12-15, Phỏm's "route C"; docs/cong/go88/HOP-DONG-PHOM.md §8): NOT one of
// the frozen seams. The generation-B Phỏm page sets the eater's number to the m of an 853 (PC:923), and that number must be the one the
// seat's row shows in the table's snapshots of the same round (L-P1) — a number of the TABLE, which a round's frame, built without the
// table (TableFrame.ToWire), cannot read. A round that implements this is given those numbers once, before it begins; a round that
// does not is never asked.

/// <summary>
/// A round whose frames show a seat's balance as the table shows it. Display alone (CLAUDE.md §3.2, 12): the numbers never decide
/// anything, go into no record, no database and no other frame, and the money of the round is still the hold and the settlement.
/// </summary>
internal interface IShownBalancesRound
{
    /// <summary>
    /// The same round, holding <paramref name="balances"/>: for each seat of its deal, in the order of <see cref="DealRequest.Seats"/>,
    /// the balance the seat's row of the table's snapshot (202) shows once the hold has committed — what the player owns at the
    /// table, the round's hold in it. Called by the table once, between the deal and <see cref="ITableRound.Begin"/>, on every
    /// round it deals (TableActor.BeginRoundAsync); a balance moved from outside the table during the round is not seen.
    /// </summary>
    ITableRound WithShownBalances(ImmutableArray<long> balances);
}
