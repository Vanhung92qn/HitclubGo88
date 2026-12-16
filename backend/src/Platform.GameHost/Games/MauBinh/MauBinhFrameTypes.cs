using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.MauBinh;
using Platform.GameHost.Tables;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.MauBinh;

// Everything a round of Mậu Binh tells a socket, as the two kinds of frame the table knows (docs/THIET-KE-P6.md §5.4):
// a SeatFrame, which may carry cards nobody else has seen and is built from ONE seat's own standing in the round
// (SeatArranging: its hand and its rows) and from nothing wider; and a TableFrame, the same for everybody, which carries
// no card of a round in progress — the one table frame with cards is the result, made from a round that is closed, whose
// every card the 602 shows. The bytes are Platform.Protocol.MauBinh's; these types only decide what a frame is built FROM.

/// <summary>600 for the seat of <paramref name="Own"/>: its thirteen cards as dealt, and who was dealt in.</summary>
/// <param name="Dealt">The players dealt in, by seat. No card is in it.</param>
internal sealed record DealFrame(int OwnSeat, SeatArranging Own, ImmutableArray<long> Dealt) : SeatFrame
{
    public override int Seat => OwnSeat;

    public override JsonArray ToWire() => MauBinhFrames.Deal([.. Own.Hand.Select(card => card.Code)], Dealt);
}

/// <summary>600 with no card, to every seat that is not of the deal: the round is on, and who is in it.</summary>
internal sealed record WatchedDealFrame(ImmutableArray<long> Dealt) : TableFrame
{
    public override JsonArray ToWire() => MauBinhFrames.Deal([], Dealt);
}

/// <summary>603 to everybody: a player is done arranging, or arranging again. No card, no code.</summary>
internal sealed record ArrangedFrame(long PlayerId, bool Done) : TableFrame
{
    public override JsonArray ToWire() => MauBinhFrames.Arranged(PlayerId, Done);
}

/// <summary>603 with <c>r</c> to the seat whose declaration was accepted, and to nobody else (HOP-DONG §5.4).</summary>
internal sealed record DeclaredFrame(int OwnSeat, long PlayerId, NaturalKind Natural) : SeatFrame
{
    public override int Seat => OwnSeat;

    public override JsonArray ToWire() => MauBinhFrames.Arranged(PlayerId, done: true, naturalCode: (int)Natural);
}

/// <summary>
/// <c>{cmd:1, c:600}</c> to the seat whose declaration was refused: Sunwin's page says its own "Báo Binh không thành công!"; on the
/// generation-B wire the words go with it as <c>mgs</c> (<see cref="MauBinhFrames.DeclareRefused(TableWireKind)"/>).
/// </summary>
/// <param name="Wire">The wire the table is told on: the host's.</param>
internal sealed record DeclareRefusedFrame(int OwnSeat, TableWireKind Wire) : SeatFrame
{
    public override int Seat => OwnSeat;

    public override JsonArray ToWire() => MauBinhFrames.DeclareRefused(Wire);
}

/// <summary>
/// 603 with <c>iar: false</c> to the declarer alone, after its declaration was refused while it still arranges — on the generation-B
/// wire, whose page locks "Xếp Xong" and "Báo Binh" when it declares and has no branch for the refusal: its own 603 of arranging again
/// (<c>xepLaiResponse</c>) gives both back (MauBinhController.ts:712-729, :918-937, :881-897 of Go88; docs/cong/go88/HOP-DONG-MAU-BINH.md
/// §7.2, L-M1). Nobody else is told: the seat was arranging and still is.
/// </summary>
internal sealed record StillArrangingFrame(int OwnSeat, long PlayerId) : SeatFrame
{
    public override int Seat => OwnSeat;

    public override JsonArray ToWire() => MauBinhFrames.Arranged(PlayerId, done: false);
}

/// <summary>
/// 202 for the seat of <paramref name="Own"/> that comes back while the round is arranged: the table as the frame draws
/// it, every row's <c>pi</c> and <c>pS</c>, and in its own row alone its rows as last laid out and its Mậu Binh.
/// </summary>
/// <param name="Table">The table's plain snapshot, as the frame would send it.</param>
/// <param name="States">Every seated player: dealt in or not, done or still arranging — no card.</param>
/// <param name="BarLeft">What is left of the client's 60 s.</param>
internal sealed record ResumeFrame(int OwnSeat, long PlayerId, SeatArranging Own, TableSnapshot Table, ImmutableArray<MauBinhSeatState> States, TimeSpan BarLeft) : SeatFrame
{
    public override int Seat => OwnSeat;

    public override JsonArray ToWire() => MauBinhFrames.ResumeSnapshot(Table, new MauBinhResume(
        PlayerId,
        [.. Own.Current.Codes],
        Own.Natural is { } natural ? (int)natural : null,
        (long)BarLeft.TotalMilliseconds,
        States));
}

/// <summary>
/// 202 for a seat that only WATCHES the round (<see cref="IWatchedRound"/>): every dealt seat as backs, whether it said "Xếp
/// xong" (a 603 everybody was told), and what is left of the arranging — no card of anybody.
/// </summary>
internal sealed record WatchFrame(TableSnapshot Table, ImmutableArray<MauBinhSeatState> States, TimeSpan BarLeft) : TableFrame
{
    public override JsonArray ToWire() => MauBinhFrames.WatchSnapshot(Table, States, (long)BarLeft.TotalMilliseconds);
}

/// <summary>
/// 602, the result of a round that is closed — every seat's cards are public now. Built from the rows the settlement
/// wrote (<paramref name="Settled"/>): <c>m</c> and <c>mX</c> are what it stored, never a number worked out here.
/// </summary>
internal sealed record ResultFrame(RoundClosed Closed, ImmutableArray<DealtSeat> Seats, ImmutableArray<SeatPayout> Settled) : TableFrame
{
    public override JsonArray ToWire()
    {
        var settlement = Closed.Settlement;
        return MauBinhFrames.Finished(new MauBinhResult(
            settlement.AnyShowdown,
            settlement.AnyCompared,
            settlement.AnyScoop,
            settlement.AnyScoopAll,
            [
                .. settlement.Seats.Select(seat => new MauBinhResultSeat(
                    MauBinhWireValues.Player(Seats, seat.Seat),
                    [.. Closed.Plays.Single(play => play.Seat == seat.Seat).Arrangement.Codes],
                    [.. seat.Rows.Select(row => (IReadOnlyList<MauBinhCell>)[.. row.Select(cell => new MauBinhCell(MauBinhWireValues.Player(Seats, cell.Opponent), cell.Chi))])],
                    seat.Scoop,
                    seat.ScoopAll,
                    seat.Showdown,
                    seat.Total,
                    seat.Code,
                    Paid(seat.Seat).Net,
                    Paid(seat.Seat).BalanceAfter)),
            ]));
    }

    private SeatPayout Paid(int seat)
    {
        foreach (var row in Settled)
        {
            if (row.Seat == seat)
            {
                return row;
            }
        }

        throw new InvalidOperationException($"The settlement has no row for seat {seat}.");
    }
}

/// <summary>The result of a closed round: its 602, built when the settlement has committed and from what it wrote.</summary>
internal sealed class MauBinhRoundResult(RoundClosed closed, ImmutableArray<DealtSeat> seats) : IRoundResult
{
    public TableFrame Tell(ImmutableArray<SeatPayout> settled) => new ResultFrame(closed, seats, settled);
}

/// <summary>From the rules' seats to the wire's players.</summary>
internal static class MauBinhWireValues
{
    /// <summary>The player dealt in at <paramref name="seat"/>.</summary>
    public static long Player(ImmutableArray<DealtSeat> seats, int seat)
    {
        foreach (var dealt in seats)
        {
            if (dealt.Seat == seat)
            {
                return dealt.PlayerId;
            }
        }

        throw new InvalidOperationException($"Seat {seat} was not dealt in.");
    }
}
