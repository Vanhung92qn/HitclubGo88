using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.XiTo;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.XiTo;

namespace Platform.GameHost.Games.XiTo;

// Everything a round of Xì Tố tells a socket, as the two kinds of frame the table knows (docs/THIET-KE-P6.md §5.4): a
// SeatFrame, which may carry cards nobody else has seen and is built from ONE seat's RoundView and from nothing wider; and
// a TableFrame, the same for everybody, which carries cards only as the rules' own event carries them — the cards turned up
// at once (CardsRevealed), the cards face up of a street (StreetDealt), the hands a round's end made public
// (RoundFinished). The bytes are Platform.Protocol.XiTo's; these types only decide what a frame is built FROM.
// Platform.Architecture.Tests reads this file (XiToPlugInTests).
//
// Only the rules make a RoundView, of the seat asked for — with that seat's cards dealt so far and none of a later street —,
// and a seat frame's recipient is its view's seat: one seat's cards cannot be addressed to another. Only the rules make an
// event of a round or an outcome (internal constructors in Games.XiTo, which opens its internals to its own tests alone):
// an 802 or an 803 cannot carry a card no seat has face up, and an 804 cannot exist for a round the rules have not ended —
// nor carry a hand they did not make public.

/// <summary>
/// 801, the deal, for the seat of <paramref name="View"/>: its two cards and who was dealt in. The recipient is the view's
/// own seat — there is no second place to say whom the cards are for.
/// </summary>
/// <param name="Seats">Who sits where: a frame names players, the rules name seats. No card is in it.</param>
internal sealed record DealFrame(RoundView View, ImmutableArray<DealtSeat> Seats) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire() => XiToFrames.Deal(XiToWireValues.Codes(View.Dealt), XiToWireValues.Players(Seats));
}

/// <summary>
/// 801 with no card, for every seat that only watches the round (docs/HOP-DONG-XI-TO.md §4.1): the page draws two backs
/// for each player dealt in and takes their antes off itself, and buys nothing.
/// </summary>
internal sealed record UndealtFrame(ImmutableArray<DealtSeat> Seats) : TableFrame
{
    public override JsonArray ToWire() => XiToFrames.Deal([], XiToWireValues.Players(Seats));
}

/// <summary>
/// 202 with <c>re: 1</c>, for the seat of <paramref name="View"/> that comes back to its round: the table as the frame
/// draws it, and on it what that seat may see — its own cards (its hole card first, named in <c>fc</c>, once it chose) in
/// its own row, every seat's bet, action and cards face up, the pots, the seat in turn and what is left of its bar.
/// </summary>
/// <param name="Seats">Who sits where in the round.</param>
/// <param name="Table">The table's plain snapshot, as the frame would send it.</param>
/// <param name="BarLeft">What is left of the bar of the turn that runs; nothing while the cards are chosen.</param>
internal sealed record ResumeFrame(RoundView View, ImmutableArray<DealtSeat> Seats, TableSnapshot Table, TimeSpan BarLeft) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire()
    {
        var seats = new List<XiToSeatInRound>(Seats.Length)
        {
            InRound(View.Seat, View.Action, View.StreetBet, View.Remaining, View.UpCards),
        };
        foreach (var other in View.Others)
        {
            seats.Add(InRound(other.Seat, other.Action, other.StreetBet, other.Remaining, other.UpCards));
        }

        ImmutableArray<Card> own = View.Hole is { } hole ? [hole, .. View.UpCards] : View.Dealt;
        return XiToFrames.ResumeSnapshot(
            Table,
            XiToGame.BuyIn.LeastBuyIn(Table.Stake),
            XiToGame.BuyIn.MostBuyIn(Table.Stake),
            new XiToRoundOnTable(View.MaxBet, seats, [.. View.Pots.Select(pot => pot.Amount)]),
            new XiToResume(
                XiToWireValues.Player(Seats, View.Seat),
                XiToWireValues.Codes(own),
                View.Hole?.Code,
                View.TurnSeat is null ? 0 : TableFrames.Milliseconds(BarLeft)));
    }

    private XiToSeatInRound InRound(int seat, SeatAction action, long streetBet, long remaining, ImmutableArray<Card> upCards) => new(
        XiToWireValues.Player(Seats, seat),
        seat == View.TurnSeat ? XiToSeatStatus.ToAct : XiToWireValues.Status(action),
        streetBet,
        remaining,
        XiToWireValues.Codes(upCards));
}

/// <summary>
/// 202 for a seat that only WATCHES the round (<see cref="IWatchedRound"/>): every seat's bets, chips, action and cards face
/// up, the street's bet, the pots so far and the bar of the seat in turn, from the rules' view of the round as everybody
/// sees it — which has no room for a hole card.
/// </summary>
internal sealed record WatchFrame(PublicView View, ImmutableArray<DealtSeat> Seats, TableSnapshot Table, TimeSpan BarLeft) : TableFrame
{
    public override JsonArray ToWire() => XiToFrames.WatchSnapshot(
        Table,
        XiToGame.BuyIn.LeastBuyIn(Table.Stake),
        XiToGame.BuyIn.MostBuyIn(Table.Stake),
        new XiToRoundOnTable(
            View.MaxBet,
            [.. View.Seats.Select(seat => new XiToSeatInRound(
                XiToWireValues.Player(Seats, seat.Seat),
                seat.Seat == View.TurnSeat ? XiToSeatStatus.ToAct : XiToWireValues.Status(seat.Action),
                seat.StreetBet,
                seat.Remaining,
                XiToWireValues.Codes(seat.UpCards)))],
            [.. View.Pots.Select(pot => pot.Amount)]),
        View.TurnSeat is null ? 0 : TableFrames.Milliseconds(BarLeft));
}

/// <summary>802: every seat's chosen card turned at once — the rules' own event of it — and the seat that bets first, whose card the client turns last.</summary>
internal sealed record CardsRevealedFrame(CardsRevealed Turned, ImmutableArray<DealtSeat> Seats) : TableFrame
{
    public override JsonArray ToWire()
    {
        XiToRevealedCard Row(RevealedCard card) => new(XiToWireValues.Player(Seats, card.Seat), card.Card.Code);

        return XiToFrames.CardsRevealed(
            [.. Turned.Cards.Where(card => card.Seat != Turned.FirstSeat).Select(Row)],
            Turned.FirstSeat is { } first ? Row(Turned.Cards.Single(card => card.Seat == first)) : null);
    }
}

/// <summary>803 without <c>ps</c>: a bet that does not end the street — a player's, or the machine's for a seat whose time ran out: the same frame.</summary>
/// <param name="Acted">The rules' own event of the bet: what the seat did, its bet and chips left, who acts next, the street's bet.</param>
internal sealed record ActedFrame(SeatActed Acted, ImmutableArray<DealtSeat> Seats) : TableFrame
{
    public override JsonArray ToWire() => XiToFrames.Acted(XiToWireValues.Move(Seats, Acted.Move), XiToWireValues.Player(Seats, Acted.NextSeat), Acted.MaxBet);
}

/// <summary>803 with <c>ps</c>: a street's end — its closing bet, every seat still in with its cards face up, the pots, and who opens the next street.</summary>
/// <param name="Wire">The wire the table is told on (<see cref="TableWireKind"/>): the host's.</param>
internal sealed record StreetFrame(StreetDealt Street, ImmutableArray<DealtSeat> Seats, TableWireKind Wire) : TableFrame
{
    // A street no move closed — the antes', under Hitclub's and Go88's version, which bets from the third card — is told with no fP
    // on Sunwin's wire (docs/cong/SO-LUAT-NHOM-A.md §16.1), and with fP:{uid:""} on the generation-B wire (docs/cong/go88/HOP-DONG-XI-TO.md
    // §8). Sunwin's version closes every street with a move.
    public override JsonArray ToWire() => XiToFrames.StreetDealt(
        Street.Closing is { } closing ? XiToWireValues.Move(Seats, closing) : null,
        [.. Street.Seats.Select(seat => new XiToUpCards(XiToWireValues.Player(Seats, seat.Seat), XiToWireValues.Codes(seat.UpCards), seat.Remaining))],
        XiToWireValues.Player(Seats, Street.FirstSeat),
        [.. Street.Pots.Select(pot => pot.Amount)],
        Wire);
}

/// <summary>
/// 804, the result of a round that is over. Built from the rows the settlement wrote (<paramref name="Settled"/>): <c>m</c>
/// is a seat's chips after it, <c>mX</c> its net, <c>rM</c> its main balance and its chips — what the settlement stored and
/// read, never a number worked out here. The hands are those the rules' outcome made public, and no other.
/// </summary>
/// <param name="Finished">The rules' own event of a round's end: its pots, its last move, the hands its showdown made public.</param>
/// <param name="Wire">The wire the table is told on: the host's.</param>
internal sealed record ResultFrame(RoundFinished Finished, ImmutableArray<DealtSeat> Seats, ImmutableArray<SeatPayout> Settled, TableWireKind Wire) : TableFrame
{
    public override JsonArray ToWire()
    {
        var outcome = Finished.Outcome;

        // The seat of the last move is fP — its move and its result in one row — and no row of ps (the client handles
        // ps + [fP], AloneXitoMessageManager.ts:184). No fP when nobody could bet — the generation-B wire says {uid:""} there.
        XiToLastMove? last = outcome.LastMove is { } move
            ? new XiToLastMove(XiToWireValues.Status(move.Action), move.StreetBet, Row(move.Seat))
            : null;
        return XiToFrames.Finished(
            last,
            [.. Seats.Where(dealt => dealt.Seat != outcome.LastMove?.Seat).Select(dealt => Row(dealt.Seat))],
            [.. outcome.Pots.Select(pot => new XiToPot(pot.Amount, XiToWireValues.Player(Seats, pot.Winner)))],
            Wire);
    }

    private XiToSeatResult Row(int seat)
    {
        var paid = Paid(seat);
        XiToShownHand? shown = null;
        foreach (var hand in Finished.Outcome.Shown)
        {
            if (hand.Seat == seat)
            {
                shown = new XiToShownHand(hand.Hand.Label, XiToWireValues.Codes(hand.Cards));
            }
        }

        return new XiToSeatResult(XiToWireValues.Player(Seats, seat), paid.Chips, checked(paid.BalanceAfter + paid.Chips), paid.Net, shown);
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

/// <summary>The result of a finished round: its 804, built when the settlement has committed and from what it wrote.</summary>
internal sealed class XiToResult(RoundFinished finished, ImmutableArray<DealtSeat> seats, TableWireKind wire) : IRoundResult
{
    public TableFrame Tell(ImmutableArray<SeatPayout> settled) => new ResultFrame(finished, seats, settled, wire);
}

/// <summary>From the rules' values to the wire's: cards as codes, a seat as its player, an action as a <c>pS</c>.</summary>
internal static class XiToWireValues
{
    /// <summary>The codes of the cards, in the order the rules hold them: the client lays cards out in the order it reads them.</summary>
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

    /// <summary>Every player dealt in, by seat: <c>lpi</c> of an 801.</summary>
    public static long[] Players(ImmutableArray<DealtSeat> seats) => [.. seats.Select(dealt => dealt.PlayerId)];

    /// <summary><c>fP</c> of an 803: a move as the table is told of it.</summary>
    public static XiToMove Move(ImmutableArray<DealtSeat> seats, LastMove move) =>
        new(Player(seats, move.Seat), Status(move.Action), move.StreetBet, move.Remaining);

    /// <summary><c>pS</c> of what a seat did last (AlonePokerMessageCode.ts:31-36).</summary>
    public static XiToSeatStatus Status(SeatAction action) => action switch
    {
        SeatAction.None => XiToSeatStatus.None,
        SeatAction.Fold => XiToSeatStatus.Fold,
        SeatAction.Call => XiToSeatStatus.Call,
        SeatAction.Check => XiToSeatStatus.Check,
        SeatAction.Raise => XiToSeatStatus.Raise,
        SeatAction.AllIn => XiToSeatStatus.AllIn,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "An action the client has no pS for."),
    };
}
