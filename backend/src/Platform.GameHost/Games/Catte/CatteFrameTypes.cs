using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.Catte;
using Platform.GameHost.Tables;
using Platform.Protocol.Catte;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.Catte;

// Everything a round of Catte tells a socket, as the two kinds of frame the table knows (docs/THIET-KE-P6.md §5.4), on Phỏm's
// pattern (PhomFrameTypes): a SeatFrame, which may carry cards nobody else has seen, is built from ONE seat's RoundView and from
// values beside it — never a card of anybody's making; a TableFrame, the same for everybody, holds only what the rules say happened
// in the open — a card played (face up: the card; face down: none), a round's end — or a number. The bytes are
// Platform.Protocol.Catte's; these types only decide what a frame is built FROM. Platform.Architecture.Tests (CattePlugInTests) reads
// this file.
//
// The hidden cards of a round (docs/cong/go88/HOP-DONG-CATTE.md §11): a seat's hand, told to it alone by its deal and its resume; and
// a card laid face down ("thiệp"), told to the seat that laid it alone (iGC) from its own view — the frame everybody else gets is the
// rules' event, which has no card for it.

/// <summary>1800 to the seat of <paramref name="View"/>: its six cards, and everybody dealt in (CC:96-175).</summary>
internal sealed record DealFrame(RoundView View, ImmutableArray<DealtSeat> Seats) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire() => CatteFrames.Deal(CatteWireValues.Codes(View.Hand), CatteWireValues.Players(Seats));
}

/// <summary>1800 to every page not dealt in: no card (the page draws no hand, CC:136-142), and everybody dealt in.</summary>
internal sealed record UndealtDealFrame(ImmutableArray<DealtSeat> Seats) : TableFrame
{
    public override JsonArray ToWire() => CatteFrames.Deal([], CatteWireValues.Players(Seats));
}

/// <summary>1802 that opens the round, to everybody: the player who leads round 1.</summary>
internal sealed record FirstTurnFrame(long PlayerId) : TableFrame
{
    public override JsonArray ToWire() => CatteFrames.FirstTurn(PlayerId);
}

/// <summary>
/// 1802 after a card, to everybody — but the seat that laid it face down, which gets its own (<see cref="FolderTurnFrame"/>): the
/// rules' own event of the card, whose card face down is none.
/// </summary>
internal sealed record TurnFrame(CardPlayed Played, ImmutableArray<DealtSeat> Seats) : TableFrame
{
    public override JsonArray ToWire() => CatteFrames.Turn(new CattePlay(
        CatteWireValues.Player(Seats, Played.Seat),
        Played.Round,
        Played.Shown?.Code,
        Played.NextSeat is { } next ? CatteWireValues.Player(Seats, next) : null,
        Played.NextRound,
        [.. Played.ShutOut.Select(seat => CatteWireValues.Player(Seats, seat))]));
}

/// <summary>
/// 1802 to the seat of <paramref name="View"/>, which just laid a card face down: <see cref="TurnFrame"/> as everybody reads it, and
/// <c>iGC</c>, the card — its page finds it in the hand by that code (CC:217-219). Built from the seat's own view alone: the card is
/// the last it played, its round the count of cards it played (one a round), the seat to play next and its round the table's now.
/// </summary>
internal sealed record FolderTurnFrame(RoundView View, ImmutableArray<DealtSeat> Seats) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire()
    {
        if (View.Played.IsEmpty || View.Played[^1].FaceUp)
        {
            throw new InvalidOperationException($"Seat {View.Seat}'s last card was not laid face down.");
        }

        var table = View.Table;
        int? next = table.TurnSeat;
        return CatteFrames.TurnToFolder(
            new CattePlay(
                CatteWireValues.Player(Seats, View.Seat),
                View.Played.Length,
                Card: null,
                next is { } seat ? CatteWireValues.Player(Seats, seat) : null,
                next is null ? null : table.RoundNumber,

                // Seats are shut out when round 4 ends, and no card is laid face down after it: a seat shut out by now was by this card.
                [.. table.Seats.Where(open => open.ShutOut).Select(open => CatteWireValues.Player(Seats, open.Seat))]),
            View.Played[^1].Card.Code);
    }
}

/// <summary>
/// 202 with <c>re: true</c>, for the seat of <paramref name="View"/> that comes back to its round (contract §8): the table as the frame
/// draws it, and on it what that seat may see — its own cards in its own row, every seat's cards played as the page shows them
/// (<c>dCs</c>: a card face down or beaten is <c>-1</c>, its own too), whose turn, and what is left of it.
/// </summary>
/// <param name="Table">The table's plain snapshot, as the frame would send it.</param>
/// <param name="ClockLeft">What is left of the running turn on the server's clock; the frame's bytes take the page's margin off it.</param>
internal sealed record ResumeFrame(RoundView View, ImmutableArray<DealtSeat> Seats, TableSnapshot Table, TimeSpan ClockLeft) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire()
    {
        var turn = View.TurnSeat ?? throw new InvalidOperationException("A seat resumes a round that goes on.");
        return CatteFrames.ResumeSnapshot(Table, new CatteResume(
            CatteWireValues.Player(Seats, View.Seat),
            CatteWireValues.Codes(View.Hand),
            CatteWireValues.Player(Seats, turn),
            Math.Max(0L, (long)ClockLeft.TotalMilliseconds),
            [.. Table.Players.Select(Progress)]));
    }

    // A row of the table: a seat of the round, as everybody sees it — the view's own seat too —, or somebody who only watches it.
    private CatteSeatProgress Progress(TableSeat player)
    {
        if (!Seats.Contains(new DealtSeat(player.Seat, player.PlayerId)))
        {
            return new CatteSeatProgress(player.PlayerId, Dealt: false, []);
        }

        var open = View.Table.SeatOf(player.Seat);
        return new CatteSeatProgress(
            player.PlayerId,
            Dealt: true,
            [.. open.Played.Select(played => played.Showing && played.Card is { } card ? card.Code : CatteWire.FaceDown)]);
    }
}

/// <summary>
/// 1801, the result of a round that is over (contract §7), in the shape of how it ended. Built from the rows the settlement wrote
/// (<paramref name="Settled"/>): <c>m</c> and <c>mX</c> are what it stored, never a number worked out here. The cards it shows are the
/// rules' outcome's, public now: every hand of an instant win, the last card of every seat of round 6 — never a card of a seat shut out.
/// </summary>
internal sealed record ResultFrame(RoundFinished Finished, ImmutableArray<DealtSeat> Seats, ImmutableArray<SeatPayout> Settled) : TableFrame
{
    private RoundOutcome Outcome => Finished.Outcome;

    public override JsonArray ToWire()
    {
        switch (Outcome.Ending)
        {
            case RoundEnding.InstantWin:
                var kind = Outcome.WinnerKind ?? throw new InvalidOperationException("An instant win names its kind.");
                return CatteFrames.InstantWin([
                    .. Outcome.Seats.Select(seat => new CatteInstantRow(
                        CatteWireValues.Player(Seats, seat.Seat),
                        CatteWireValues.Codes(seat.Hand),
                        seat.Seat == Outcome.WinnerSeat ? (int)kind : null,
                        Paid(seat.Seat).Net,
                        Paid(seat.Seat).BalanceAfter)),
                ]);

            case RoundEnding.LastStanding:
                return CatteFrames.LastStanding(
                    Row(Outcome.SeatOf(Outcome.WinnerSeat)),
                    [.. Outcome.Seats.Where(seat => seat.Seat != Outcome.WinnerSeat).Select(Row)]);

            case RoundEnding.Showdown:
                var leader = Outcome.ShowdownLeader ?? throw new InvalidOperationException("A showdown is led by the winner of round 5.");
                return CatteFrames.Showdown(Row(Outcome.SeatOf(leader)), [.. Outcome.Seats.Where(seat => seat.Seat != leader).Select(Row)]);

            default:
                throw new InvalidOperationException($"No result frame for a round that ended {Outcome.Ending}.");
        }
    }

    // A row of 1801 after round 4 or 6: a seat shut out shows no card; a seat of round 6 its last.
    private CatteResultRow Row(global::Games.Catte.SeatResult seat) => new(
        CatteWireValues.Player(Seats, seat.Seat), Paid(seat.Seat).Net, Paid(seat.Seat).BalanceAfter, seat.LastCard?.Code, seat.ShutOut);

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

/// <summary>The result of a finished round: its 1801, built when the settlement has committed and from what it wrote.</summary>
internal sealed class CatteResult(RoundFinished finished, ImmutableArray<DealtSeat> seats) : IRoundResult
{
    public TableFrame Tell(ImmutableArray<SeatPayout> settled) => new ResultFrame(finished, seats, settled);
}

/// <summary>From the rules' values to the wire's: cards as codes, a seat as its player.</summary>
internal static class CatteWireValues
{
    /// <summary>The codes of the cards, the lowest code first.</summary>
    public static int[] Codes(CardSet cards) => [.. cards.Select(card => card.Code)];

    /// <summary>Everybody dealt in, by seat.</summary>
    public static long[] Players(ImmutableArray<DealtSeat> seats) => [.. seats.Select(dealt => dealt.PlayerId)];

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
