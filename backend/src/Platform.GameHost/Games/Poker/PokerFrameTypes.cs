using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.Poker;
using Platform.GameHost.Tables;
using Platform.Protocol.Poker;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.Poker;

// Everything a round of Poker tells a socket, as the two kinds of frame the table knows (docs/THIET-KE-P6.md §5.4): a
// SeatFrame, which may carry cards nobody else has seen and is built from ONE seat's RoundView and from nothing wider; and
// a TableFrame, the same for everybody, which carries cards only as the rules' own event carries them — the board a street
// turned (StreetDealt), the hands a showdown made public (RoundFinished). The bytes are Platform.Protocol.Poker's; these
// types only decide what a frame is built FROM. Platform.Architecture.Tests reads this file (PokerPlugInTests).
//
// Only the rules make a RoundView, of the seat asked for, and a seat frame's recipient is its view's seat: one seat's hole
// cannot be addressed to another, and a view holds the board its streets turned and no card of a street to come. Only the
// rules make an event of a round or an outcome (internal constructors in Games.Poker, which opens its internals to its own
// tests alone): a 753 cannot show a card no street turned, and a 752 cannot exist for a round the rules have not ended — nor
// carry a hand they did not make public (RoundOutcome.Shown holds the hands of the seats still in at a showdown, and no
// other). The deal's event holds every hole: the frame for the seats that only watch takes its seat NUMBERS (DealMarks),
// never the event.

/// <summary>
/// 750, the deal, for the seat of <paramref name="View"/>: its two cards, who was dealt in, the dealer, the blinds and who acts
/// first. The recipient is the view's own seat — there is no second place to say whom the cards are for.
/// </summary>
/// <param name="Seats">Who sits where: a frame names players, the rules name seats. No card is in it.</param>
/// <param name="Wire">The wire the table is told on (<see cref="TableWireKind"/>): the host's.</param>
internal sealed record DealFrame(RoundView View, ImmutableArray<DealtSeat> Seats, TableWireKind Wire) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire() => PokerFrames.Deal(
        PokerWireValues.Codes(View.Hole.Cards),
        PokerWireValues.Players(Seats),
        PokerWireValues.Player(Seats, View.Button),
        PokerWireValues.Player(Seats, View.SmallBlindSeat),
        PokerWireValues.Player(Seats, View.BigBlindSeat),
        View.TurnSeat is { } first ? PokerWireValues.Player(Seats, first) : null,
        Wire);
}

/// <summary>The seats of a deal that every page may know: the dealer's button, the blinds, the first to act (null: nobody). No card.</summary>
internal sealed record DealMarks(int Button, int SmallBlindSeat, int BigBlindSeat, int? FirstSeat);

/// <summary>
/// 750 with no card, for every seat that only watches the round (docs/HOP-DONG-POKER.md §4.3): the page draws two backs for
/// each player dealt in, marks the dealer and the blinds, takes the blinds off itself, and buys nothing (probe P3).
/// </summary>
internal sealed record UndealtFrame(ImmutableArray<DealtSeat> Seats, DealMarks Marks, TableWireKind Wire) : TableFrame
{
    public override JsonArray ToWire() => PokerFrames.Deal(
        [],
        PokerWireValues.Players(Seats),
        PokerWireValues.Player(Seats, Marks.Button),
        PokerWireValues.Player(Seats, Marks.SmallBlindSeat),
        PokerWireValues.Player(Seats, Marks.BigBlindSeat),
        Marks.FirstSeat is { } first ? PokerWireValues.Player(Seats, first) : null,
        Wire);
}

/// <summary>
/// 202 with <c>re: 1</c>, for the seat of <paramref name="View"/> that comes back to its round: the table as the frame draws
/// it, and on it what that seat may see — its own cards in its own row, the board turned so far, the marks, the pots, every
/// seat's bet of the street and action, the seat in turn and what is left of its bar.
/// </summary>
/// <param name="Seats">Who sits where in the round.</param>
/// <param name="Table">The table's plain snapshot, as the frame would send it.</param>
/// <param name="BarLeft">What is left of the bar of the turn that runs; nothing while the board runs out.</param>
internal sealed record ResumeFrame(RoundView View, ImmutableArray<DealtSeat> Seats, TableSnapshot Table, TimeSpan BarLeft) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire()
    {
        var seats = new List<PokerSeatInRound>(Seats.Length)
        {
            InRound(View.Seat, View.Action, View.StreetBet, View.Remaining),
        };
        foreach (var other in View.Others)
        {
            seats.Add(InRound(other.Seat, other.Action, other.StreetBet, other.Remaining));
        }

        return PokerFrames.ResumeSnapshot(
            Table,
            PokerGame.BuyIn.LeastBuyIn(Table.Stake),
            PokerGame.BuyIn.MostBuyIn(Table.Stake),
            new PokerRoundOnTable(
                View.MaxBet,
                PokerWireValues.Codes(View.Board),
                PokerWireValues.Player(Seats, View.Button),
                PokerWireValues.Player(Seats, View.SmallBlindSeat),
                PokerWireValues.Player(Seats, View.BigBlindSeat),
                [.. View.Pots],
                seats),
            new PokerResume(
                PokerWireValues.Player(Seats, View.Seat),
                PokerWireValues.Codes(View.Hole.Cards),
                View.TurnSeat is null ? 0 : TableFrames.Milliseconds(BarLeft)));
    }

    private PokerSeatInRound InRound(int seat, SeatAction action, long streetBet, long remaining) => new(
        PokerWireValues.Player(Seats, seat),
        seat == View.TurnSeat ? PokerSeatStatus.ToAct : PokerWireValues.Status(action),
        streetBet,
        remaining);
}

/// <summary>
/// 202 for a seat that only WATCHES the round (<see cref="IWatchedRound"/>; F2): the board, the marks, the street's bet, the
/// pots, each seat's bet and state and the bar of the seat in turn, from the rules' view of the round as everybody sees it —
/// which has no room for a hole card.
/// </summary>
internal sealed record WatchFrame(PublicView View, ImmutableArray<DealtSeat> Seats, TableSnapshot Table, TimeSpan BarLeft) : TableFrame
{
    public override JsonArray ToWire() => PokerFrames.WatchSnapshot(
        Table,
        PokerGame.BuyIn.LeastBuyIn(Table.Stake),
        PokerGame.BuyIn.MostBuyIn(Table.Stake),
        new PokerRoundOnTable(
            View.MaxBet,
            PokerWireValues.Codes(View.Board),
            PokerWireValues.Player(Seats, View.Button),
            PokerWireValues.Player(Seats, View.SmallBlindSeat),
            PokerWireValues.Player(Seats, View.BigBlindSeat),
            [.. View.Pots],
            [.. View.Seats.Select(seat => new PokerSeatInRound(
                PokerWireValues.Player(Seats, seat.Seat),
                seat.Seat == View.TurnSeat ? PokerSeatStatus.ToAct : PokerWireValues.Status(seat.Action),
                seat.StreetBet,
                seat.Remaining))]),
        View.TurnSeat is null ? 0 : TableFrames.Milliseconds(BarLeft));
}

/// <summary>751: a move that does not end the street — a player's, or the machine's for a seat whose time ran out: the same frame.</summary>
/// <param name="Acted">The rules' own event of the move: what the seat did, its bet of the street and chips left, who acts next, the street's bet.</param>
internal sealed record ActedFrame(SeatActed Acted, ImmutableArray<DealtSeat> Seats) : TableFrame
{
    public override JsonArray ToWire() => PokerFrames.Acted(
        PokerWireValues.Move(Seats, Acted.Move),
        PokerWireValues.Player(Seats, Acted.NextSeat),
        Acted.MaxBet);
}

/// <summary>
/// 753: a new street — the move that closed the one before (none while the board runs out), every board card turned so far,
/// the pots, and who acts first on it (nobody while the board runs out). The board is the rules' own event's: the cards its
/// street turned, and no card of a street to come.
/// </summary>
internal sealed record StreetFrame(StreetDealt Dealt, ImmutableArray<DealtSeat> Seats, TableWireKind Wire) : TableFrame
{
    public override JsonArray ToWire() => PokerFrames.Street(
        Dealt.Closing is { } closing ? PokerWireValues.Move(Seats, closing) : null,
        Dealt.TurnSeat is { } first ? PokerWireValues.Player(Seats, first) : null,
        PokerWireValues.Codes(Dealt.Board),
        [.. Dealt.Pots],
        Wire);
}

/// <summary>
/// 752, the result of a round that is over. Built from the rows the settlement wrote (<paramref name="Settled"/>): <c>m</c>
/// is a seat's chips after it, <c>mX</c> its net, <c>rM</c> its main balance and its chips — what the settlement stored and
/// read, never a number worked out here. The hands are those the rules' outcome made public, and no other.
/// </summary>
/// <param name="Finished">The rules' own event of a round's end: its pots and their winners, its last move, the board turned, the hands its showdown made public.</param>
internal sealed record ResultFrame(RoundFinished Finished, ImmutableArray<DealtSeat> Seats, ImmutableArray<SeatPayout> Settled, TableWireKind Wire) : TableFrame
{
    public override JsonArray ToWire()
    {
        var outcome = Finished.Outcome;

        // The seat of the last move is fP — its move and its result in one row — and no row of ps (the client handles
        // ps + [fP], AlonePokerMessageManager.ts:177-181). No fP when the board ran out to its end.
        PokerLastMove? last = outcome.LastMove is { } move
            ? new PokerLastMove(PokerWireValues.Status(move.Action), move.StreetBet, Row(move.Seat))
            : null;
        return PokerFrames.Finished(
            last,
            [.. Seats.Where(dealt => dealt.Seat != outcome.LastMove?.Seat).Select(dealt => Row(dealt.Seat))],
            PokerWireValues.Codes(outcome.Board),
            [.. outcome.Pots.Select(pot => new PokerPot(pot.Amount, [.. pot.Winners.Select(winner => PokerWireValues.Player(Seats, winner))]))],
            Wire);
    }

    private PokerSeatResult Row(int seat)
    {
        var paid = Paid(seat);
        PokerShownHand? shown = null;
        foreach (var hand in Finished.Outcome.Shown)
        {
            if (hand.Seat == seat)
            {
                shown = new PokerShownHand((int)hand.Value.Category, PokerWireValues.Codes(hand.Hole.Cards), PokerWireValues.Codes(hand.BestFive));
            }
        }

        return new PokerSeatResult(PokerWireValues.Player(Seats, seat), paid.Chips, checked(paid.BalanceAfter + paid.Chips), paid.Net, shown);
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

/// <summary>The result of a finished round: its 752, built when the settlement has committed and from what it wrote, for the table's wire.</summary>
internal sealed class PokerResult(RoundFinished finished, ImmutableArray<DealtSeat> seats, TableWireKind wire) : IRoundResult
{
    public TableFrame Tell(ImmutableArray<SeatPayout> settled) => new ResultFrame(finished, seats, settled, wire);
}

/// <summary>From the rules' values to the wire's: cards as codes, a seat as its player, an action as a <c>pS</c>.</summary>
internal static class PokerWireValues
{
    /// <summary>The codes of the cards, in the order the rules hold them: the client shows cards in the order it reads them.</summary>
    public static int[] Codes(ImmutableArray<Card> cards) => [.. cards.Select(card => card.Code)];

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

    /// <summary>Every player dealt in, by seat: <c>lpi</c> of a 750.</summary>
    public static long[] Players(ImmutableArray<DealtSeat> seats) => [.. seats.Select(dealt => dealt.PlayerId)];

    /// <summary><c>fP</c> of a move as the rules tell it.</summary>
    public static PokerMove Move(ImmutableArray<DealtSeat> seats, LastMove move) =>
        new(Player(seats, move.Seat), Status(move.Action), move.StreetBet, move.Remaining);

    /// <summary><c>pS</c> of what a seat did last (AlonePokerMessageCode.ts:30-37).</summary>
    public static PokerSeatStatus Status(SeatAction action) => action switch
    {
        SeatAction.None => PokerSeatStatus.None,
        SeatAction.Fold => PokerSeatStatus.Fold,
        SeatAction.Call => PokerSeatStatus.Call,
        SeatAction.Check => PokerSeatStatus.Check,
        SeatAction.Raise => PokerSeatStatus.Raise,
        SeatAction.AllIn => PokerSeatStatus.AllIn,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "An action the client has no pS for."),
    };
}
