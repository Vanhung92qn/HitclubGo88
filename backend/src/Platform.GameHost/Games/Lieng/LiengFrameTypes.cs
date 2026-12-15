using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.Lieng;
using Platform.GameHost.Tables;
using Platform.Protocol.Lieng;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.Lieng;

// Everything a round of Liêng tells a socket, as the two kinds of frame the table knows (docs/THIET-KE-P6.md §5.4): a
// SeatFrame, which may carry cards nobody else has seen and is built from ONE seat's RoundView and from nothing wider; and
// a TableFrame, the same for everybody, which carries cards only as the rules' own event carries them — the cards a seat
// showed (CardsShown), the hands a round's end made public (RoundFinished). The bytes are Platform.Protocol.Lieng's; these
// types only decide what a frame is built FROM. Platform.Architecture.Tests reads this file (LiengPlugInTests).
//
// Only the rules make a RoundView, of the seat asked for, and a seat frame's recipient is its view's seat: one seat's cards
// cannot be addressed to another. Only the rules make an event of a round or an outcome (internal constructors in
// Games.Lieng, which opens its internals to its own tests alone): a 709 cannot show cards no seat turned up, and a 702
// cannot exist for a round the rules have not ended — nor carry a hand they did not make public (RoundOutcome.Shown holds
// the hands of the seats still in at a showdown, and no other).

/// <summary>
/// 700, the deal, for the seat of <paramref name="View"/>: its three cards and who was dealt in. The recipient is the
/// view's own seat — there is no second place to say whom the cards are for.
/// </summary>
/// <param name="Seats">Who sits where: a frame names players, the rules name seats. No card is in it.</param>
/// <param name="Wire">The wire the table is told on (<see cref="TableWireKind"/>): the host's.</param>
internal sealed record DealFrame(RoundView View, ImmutableArray<DealtSeat> Seats, TableWireKind Wire) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire() => LiengFrames.Deal(LiengWireValues.Codes(View.Hand.Cards), LiengWireValues.Players(Seats), Wire);
}

/// <summary>
/// 700 with no card, for every seat that only watches the round (docs/HOP-DONG-LIENG.md §4.3): the page draws three backs
/// for each player dealt in and takes their antes off itself, and buys nothing (probe L7).
/// </summary>
internal sealed record UndealtFrame(ImmutableArray<DealtSeat> Seats, TableWireKind Wire) : TableFrame
{
    public override JsonArray ToWire() => LiengFrames.Deal([], LiengWireValues.Players(Seats), Wire);
}

/// <summary>
/// 202 with <c>re: 1</c>, for the seat of <paramref name="View"/> that comes back to its round: the table as the frame
/// draws it, and on it what that seat may see — its own cards in its own row, every seat's bet, action and shown cards,
/// the seat in turn and what is left of its bar.
/// </summary>
/// <param name="Seats">Who sits where in the round.</param>
/// <param name="Table">The table's plain snapshot, as the frame would send it.</param>
/// <param name="BarLeft">What is left of the bar of the turn that runs; nothing in the squeeze.</param>
internal sealed record ResumeFrame(RoundView View, ImmutableArray<DealtSeat> Seats, TableSnapshot Table, TimeSpan BarLeft) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire()
    {
        var seats = new List<LiengSeatInRound>(Seats.Length)
        {
            InRound(View.Seat, View.Action, View.Bet, View.Remaining, View.Shown),
        };
        foreach (var other in View.Others)
        {
            seats.Add(InRound(other.Seat, other.Action, other.Bet, other.Remaining, other.Shown));
        }

        return LiengFrames.ResumeSnapshot(
            Table,
            LiengGame.BuyIn.LeastBuyIn(Table.Stake),
            LiengGame.BuyIn.MostBuyIn(Table.Stake),
            new LiengRoundOnTable(View.MaxBet, seats),
            new LiengResume(
                LiengWireValues.Player(Seats, View.Seat),
                LiengWireValues.Codes(View.Hand.Cards),
                View.TurnSeat is null ? 0 : TableFrames.Milliseconds(BarLeft)));
    }

    private LiengSeatInRound InRound(int seat, SeatAction action, long bet, long remaining, ImmutableArray<Card> shown) => new(
        LiengWireValues.Player(Seats, seat),
        seat == View.TurnSeat ? LiengSeatStatus.ToAct : LiengWireValues.Status(action),
        bet,
        remaining,
        LiengWireValues.Codes(shown));
}

/// <summary>
/// 202 for a seat that only WATCHES the round (<see cref="IWatchedRound"/>): every seat's bet, chips and action, the cards
/// it showed, the table's bet and the bar of the seat in turn, from the rules' view of the round as everybody sees it —
/// which has no room for a hand.
/// </summary>
internal sealed record WatchFrame(PublicView View, ImmutableArray<DealtSeat> Seats, TableSnapshot Table, TimeSpan BarLeft) : TableFrame
{
    public override JsonArray ToWire() => LiengFrames.WatchSnapshot(
        Table,
        LiengGame.BuyIn.LeastBuyIn(Table.Stake),
        LiengGame.BuyIn.MostBuyIn(Table.Stake),
        new LiengRoundOnTable(
            View.MaxBet,
            [.. View.Seats.Select(seat => new LiengSeatInRound(
                LiengWireValues.Player(Seats, seat.Seat),
                seat.Seat == View.TurnSeat ? LiengSeatStatus.ToAct : LiengWireValues.Status(seat.Action),
                seat.Bet,
                seat.Remaining,
                LiengWireValues.Codes(seat.Shown)))]),
        View.TurnSeat is null ? 0 : TableFrames.Milliseconds(BarLeft));
}

/// <summary>701 without <c>fP</c>: the squeeze is over, every page turns its own cards up, and the rules' first bettor acts.</summary>
/// <param name="Opened">The rules' own event of the betting's opening, with a seat to act.</param>
internal sealed record BettingOpenedFrame(BettingOpened Opened, ImmutableArray<DealtSeat> Seats) : TableFrame
{
    public override JsonArray ToWire() =>
        LiengFrames.BettingOpened(LiengWireValues.Player(Seats, Opened.TurnSeat ?? throw new InvalidOperationException("The betting opened with nobody to act.")));
}

/// <summary>
/// The bare 701 of the generation-B wire, of a round nobody can bet in (docs/cong/go88/HOP-DONG-LIENG.md §9, L-L3): its page turns its
/// own cards up. The round tells it on that wire alone, right before the round's end.
/// </summary>
/// <param name="Opened">The rules' own event of the betting's opening, with nobody to act.</param>
internal sealed record NobodyBetsFrame(BettingOpened Opened) : TableFrame
{
    public override JsonArray ToWire() => Opened.TurnSeat is null
        ? LiengFrames.NobodyBets()
        : throw new InvalidOperationException("The betting opened with a seat to act: its 701 names it.");
}

/// <summary>701 with <c>fP</c>: a bet that does not end the round — a player's, or the machine's for a seat whose time ran out: the same frame.</summary>
/// <param name="Acted">The rules' own event of the bet: what the seat did, its bet and chips left, who acts next, the table's bet.</param>
internal sealed record ActedFrame(SeatActed Acted, ImmutableArray<DealtSeat> Seats) : TableFrame
{
    public override JsonArray ToWire() => LiengFrames.Acted(
        new LiengMove(LiengWireValues.Player(Seats, Acted.Move.Seat), LiengWireValues.Status(Acted.Move.Action), Acted.Move.Bet, Acted.Move.Remaining),
        LiengWireValues.Player(Seats, Acted.NextSeat),
        Acted.MaxBet);
}

/// <summary>709 to everybody: the cards a seat turned up — the rules' own event of it, and no other cards.</summary>
internal sealed record ShownFrame(CardsShown Shown, ImmutableArray<DealtSeat> Seats) : TableFrame
{
    public override JsonArray ToWire() => LiengFrames.Shown(LiengWireValues.Player(Seats, Shown.Seat), LiengWireValues.Codes(Shown.Cards));
}

/// <summary>
/// 702, the result of a round that is over. Built from the rows the settlement wrote (<paramref name="Settled"/>): <c>m</c>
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
        // ps + [fP], AloneLiengMessageManager.ts:173). No fP when nobody could bet — but the generation-B page reads fP.uid
        // unchecked, so there fP is the first seat of lpi (Seats' order), a check with the bet it has: a label hidden as it
        // is drawn, no chips moved (docs/cong/go88/HOP-DONG-LIENG.md §9, L-L2).
        var fP = outcome.LastMove?.Seat ?? (Wire == TableWireKind.GenerationB ? Seats[0].Seat : null);
        LiengLastMove? last = outcome.LastMove is { } move
            ? new LiengLastMove(LiengWireValues.Status(move.Action), move.Bet, Row(move.Seat))
            : fP is { } first
                ? new LiengLastMove(LiengSeatStatus.Check, BetOf(first), Row(first))
                : null;
        return LiengFrames.Finished(
            last,
            [.. Seats.Where(dealt => dealt.Seat != fP).Select(dealt => Row(dealt.Seat))],
            [.. outcome.Pots.Select(pot => new LiengPot(pot.Amount, LiengWireValues.Player(Seats, pot.Winner)))],
            Wire);
    }

    private long BetOf(int seat)
    {
        foreach (var result in Finished.Outcome.Seats)
        {
            if (result.Seat == seat)
            {
                return result.Bet;
            }
        }

        throw new InvalidOperationException($"The outcome has no row for seat {seat}.");
    }

    private LiengSeatResult Row(int seat)
    {
        var paid = Paid(seat);
        LiengShownHand? shown = null;
        foreach (var hand in Finished.Outcome.Shown)
        {
            if (hand.Seat == seat)
            {
                shown = new LiengShownHand(hand.Hand.Label, LiengWireValues.Codes(hand.Hand.Cards));
            }
        }

        return new LiengSeatResult(LiengWireValues.Player(Seats, seat), paid.Chips, checked(paid.BalanceAfter + paid.Chips), paid.Net, shown);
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

/// <summary>The result of a finished round: its 702, built when the settlement has committed and from what it wrote.</summary>
internal sealed class LiengResult(RoundFinished finished, ImmutableArray<DealtSeat> seats, TableWireKind wire) : IRoundResult
{
    public TableFrame Tell(ImmutableArray<SeatPayout> settled) => new ResultFrame(finished, seats, settled, wire);
}

/// <summary>From the rules' values to the wire's: cards as codes, a seat as its player, an action as a <c>pS</c>.</summary>
internal static class LiengWireValues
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

    /// <summary>Every player dealt in, by seat: <c>lpi</c> of a 700.</summary>
    public static long[] Players(ImmutableArray<DealtSeat> seats) => [.. seats.Select(dealt => dealt.PlayerId)];

    /// <summary><c>pS</c> of what a seat did last (AlonePokerMessageCode.ts:30-37).</summary>
    public static LiengSeatStatus Status(SeatAction action) => action switch
    {
        SeatAction.None => LiengSeatStatus.None,
        SeatAction.Fold => LiengSeatStatus.Fold,
        SeatAction.Call => LiengSeatStatus.Call,
        SeatAction.Check => LiengSeatStatus.Check,
        SeatAction.Raise => LiengSeatStatus.Raise,
        SeatAction.AllIn => LiengSeatStatus.AllIn,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "An action the client has no pS for."),
    };
}
