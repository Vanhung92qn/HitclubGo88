using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.TienLen;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using Platform.Protocol.TienLen.StakeMultiples;

namespace Platform.GameHost.Games.TienLen;

// Everything a round of Tiến Lên tells a socket, as the two kinds of frame the table knows (docs/THIET-KE-P6.md §5.4):
// a SeatFrame, which may carry cards nobody else has seen and is built from ONE seat's RoundView and from nothing
// wider; and a TableFrame, the same for everybody, which carries cards only as the rules' own event carries them — the
// play of a CardsPlayed, the hands of a RoundFinished. The bytes are Platform.Protocol.TienLen's; these types only
// decide what a frame is built FROM. Platform.Architecture.Tests reads this file: a SeatFrame takes its cards from a
// RoundView, a TableFrame holds no view and no cards of anybody's making.
//
// Both halves are structure. Only the rules make a RoundView, of the seat asked for, and a seat frame's recipient is
// its view's seat: one seat's cards cannot be addressed to another. And only the rules make an event of a round or an
// outcome (internal constructors in Games.TienLen, nothing to set from outside it; this assembly is not let in): a
// 251 cannot show cards no seat played, and a 252 cannot exist for a round the rules have not ended.
//
// What the types do NOT say: WHICH round's event a frame is given, and what the NUMBERS beside it are (a player, an
// amount). The one file that makes these frames holds every hand; that it reads none and asks the rules about its own
// round only is pinned (TienLenPlugInTests), and every frame told is scanned (TienLenTableRunTests). Keep both.

/// <summary>
/// 250, the deal, for the seat of <paramref name="View"/>: its thirteen cards, who plays first, who was dealt in. The
/// recipient is the view's own seat — there is no second place to say whom the cards are for.
/// </summary>
/// <param name="Seats">Who sits where: a frame names players, the rules name seats. No card is in it.</param>
internal sealed record DealFrame(RoundView View, ImmutableArray<DealtSeat> Seats) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire() => TienLenFrames.Deal(new TienLenDeal(
        TienLenWireValues.Codes(View.Hand),
        TienLenWireValues.Player(Seats, View.TurnSeat ?? throw new InvalidOperationException("A deal is told while its first seat is to act.")),
        [.. View.Others.Select(other => other.Seat).Append(View.Seat).Order().Select(seat => TienLenWireValues.Player(Seats, seat))]));
}

/// <summary>
/// 202 with <c>re: 1</c>, for the seat of <paramref name="View"/> that comes back to its round: the table as the frame
/// draws it, and on it what that seat may see — its own cards in its own row, a status and a count in every row, the
/// play on the table, what is left of the turn's bar.
/// </summary>
/// <param name="Seats">Who sits where in the round.</param>
/// <param name="Table">The table's plain snapshot, as the frame would send it.</param>
/// <param name="BarLeft">What is left of the bar of the turn that runs; the frame's bytes say 20 s at the most.</param>
internal sealed record ResumeFrame(RoundView View, ImmutableArray<DealtSeat> Seats, TableSnapshot Table, TimeSpan BarLeft) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire() => TienLenFrames.ResumeSnapshot(Table, new TienLenResume(
        TienLenWireValues.Player(Seats, View.Seat),
        TienLenWireValues.Codes(View.Hand),
        View.OnTable is { } onTable ? TienLenWireValues.Codes(onTable.Cards) : [],
        (long)BarLeft.TotalMilliseconds,
        [.. Table.Players.Select(Progress)]));

    // A row of the table: the view's own seat, another seat of the round, or somebody who only watches it.
    private TienLenSeatProgress Progress(TableSeat player)
    {
        if (!Seats.Contains(new DealtSeat(player.Seat, player.PlayerId)))
        {
            return new TienLenSeatProgress(player.PlayerId, TienLenSeatStatus.NotDealt, CardsLeft: 0);
        }

        if (player.Seat == View.Seat)
        {
            return new TienLenSeatProgress(player.PlayerId, Status(View.Seat, View.HasPassed), View.Hand.Count);
        }

        foreach (var other in View.Others)
        {
            if (other.Seat == player.Seat)
            {
                return new TienLenSeatProgress(player.PlayerId, Status(other.Seat, other.HasPassed), other.CardsLeft);
            }
        }

        throw new InvalidOperationException($"Seat {player.Seat} was dealt in and is not in the view of seat {View.Seat}.");
    }

    private TienLenSeatStatus Status(int seat, bool hasPassed) =>
        seat == View.TurnSeat ? TienLenSeatStatus.ToAct : hasPassed ? TienLenSeatStatus.Passed : TienLenSeatStatus.InRound;
}

/// <summary>
/// 202 for a seat that only WATCHES the round (<see cref="IWatchedRound"/>): every seat's backs, the play on the table and
/// the turn, from the rules' view of the round as everybody sees it — which has no room for a hand.
/// </summary>
internal sealed record WatchFrame(PublicView View, ImmutableArray<DealtSeat> Seats, TableSnapshot Table, TimeSpan BarLeft, long WatcherId) : TableFrame
{
    public override JsonArray ToWire() => TienLenFrames.WatchSnapshot(Table, new TienLenWatch(
        WatcherId,
        View.OnTable is { } onTable ? TienLenWireValues.Codes(onTable.Cards) : [],
        (long)BarLeft.TotalMilliseconds,
        [.. Table.Players.Select(Progress)]));

    // A row of the table: a seat of the round, or somebody who only watches it — the watcher among them.
    private TienLenSeatProgress Progress(TableSeat player)
    {
        if (!Seats.Contains(new DealtSeat(player.Seat, player.PlayerId)))
        {
            return new TienLenSeatProgress(player.PlayerId, TienLenSeatStatus.NotDealt, CardsLeft: 0);
        }

        foreach (var seat in View.Seats)
        {
            if (seat.Seat == player.Seat)
            {
                var status = seat.Seat == View.TurnSeat ? TienLenSeatStatus.ToAct : seat.HasPassed ? TienLenSeatStatus.Passed : TienLenSeatStatus.InRound;
                return new TienLenSeatProgress(player.PlayerId, status, seat.CardsLeft);
            }
        }

        throw new InvalidOperationException($"Seat {player.Seat} was dealt in and is not in the round as everybody sees it.");
    }
}

/// <summary>251 for a play that does not end the round: the combination the rules took, and who acts next.</summary>
/// <param name="Played">The rules' own event of the play. Its cards are the frame's cards: there is no other way to give this frame one.</param>
/// <param name="Seats">Who sits where in the round.</param>
/// <param name="ChopAmount">
/// <c>fP.mX</c>: what the play's chop moves the moment it is made, in money (<c>TienLenSettlement.TransferInUnits</c> times the stake) —
/// on a chop and on no other play.
/// </param>
/// <param name="ChoppedSeat">The seat chopped, who pays <paramref name="ChopAmount"/>: the generation-B wire names its player (<c>fP.puid</c>).</param>
/// <param name="Wire">The wire the table is told on (<see cref="TableWireKind"/>).</param>
/// <param name="FreeTrick">
/// In a round played until every place is taken, whether the next seat leads a free trick: <c>nR</c> true or false
/// (<see cref="StakeMultiplesFrames.MarkTrick"/>); null in a round that ends at the first out, whose 251 has no <c>nR</c>.
/// </param>
internal sealed record PlayedFrame(CardsPlayed Played, ImmutableArray<DealtSeat> Seats, long? ChopAmount, int? ChoppedSeat, TableWireKind Wire, bool? FreeTrick) : TableFrame
{
    public override JsonArray ToWire()
    {
        var frame = TienLenFrames.Played(
            TienLenWireValues.Player(Seats, Played.Seat),
            TienLenWireValues.Codes(Played.Play.Cards),
            TienLenWireValues.Player(Seats, Played.NextSeat),
            ChopAmount,
            ChopAmount is null || ChoppedSeat is not { } chopped ? null : TienLenWireValues.Player(Seats, chopped),
            Wire);
        return FreeTrick is { } free ? StakeMultiplesFrames.MarkTrick(frame, free) : frame;
    }
}

/// <summary>251 for a pass — a player's, or the machine's for a seat whose time ran out: the same frame.</summary>
/// <param name="FreeTrick">
/// In a round played until every place is taken, whether the pass ended the trick: <c>nR</c> true or false; null in a round that
/// ends at the first out, whose 251 has no <c>nR</c>.
/// </param>
internal sealed record PassedFrame(long PlayerId, long NextPlayerId, TableWireKind Wire, bool? FreeTrick) : TableFrame
{
    public override JsonArray ToWire()
    {
        var frame = TienLenFrames.Passed(PlayerId, NextPlayerId, Wire);
        return FreeTrick is { } free ? StakeMultiplesFrames.MarkTrick(frame, free) : frame;
    }
}

/// <summary>
/// 252, the result of a round that is over: every seat's cards are public now. Built from the rows the settlement wrote
/// (<paramref name="Settled"/>): <c>m</c> and <c>mX</c> are what it stored, never a number worked out here.
/// </summary>
/// <param name="Finished">
/// The rules' own event of a round's end, and in it how the round ended. The TYPE says a round is over: only the rules
/// make this event and its outcome, and they make them when a seat played its last card or won at the deal. (WHICH
/// round's end it is the type does not say — the round tells its own: TienLenRound, pinned by TienLenPlugInTests.)
/// </param>
/// <param name="Losses">
/// <c>lT</c> of a round played until every place is taken, by ascending seat: the mark the rules and the settlement give each seat
/// (TienLenRound.LossMarks). Empty for every other round.
/// </param>
internal sealed record ResultFrame(RoundFinished Finished, ImmutableArray<DealtSeat> Seats, ImmutableArray<SeatPayout> Settled, ImmutableArray<LossMark> Losses) : TableFrame
{
    private RoundOutcome Outcome => Finished.Outcome;

    public override JsonArray ToWire()
    {
        if (Outcome.Rules.RoundEnding == RoundEnding.AllPlaced)
        {
            return Places();
        }

        if (Outcome.InstantWin is { } kind)
        {
            // No fP: a row for every seat dealt in, the winner too, each with its thirteen cards.
            return TienLenFrames.InstantWin(
            [
                .. Outcome.Hands.Select(hand => new TienLenInstantWinRow(
                    TienLenWireValues.Player(Seats, hand.Seat),
                    Paid(hand.Seat).BalanceAfter,
                    Paid(hand.Seat).Net,
                    TienLenWireValues.Codes(hand.Hand),
                    hand.Seat == Outcome.WinnerSeat ? (int)kind : null)),
            ]);
        }

        // The seat that went out is fP — its last play is told here and by no 251; every other seat has a row, by seat.
        var last = Outcome.FinishingPlay ?? throw new InvalidOperationException("A round that was played ends on a play.");
        var finisher = Paid(Outcome.WinnerSeat);
        return TienLenFrames.Finished(
            new TienLenFinisher(TienLenWireValues.Player(Seats, Outcome.WinnerSeat), TienLenWireValues.Codes(last.Cards), finisher.BalanceAfter, finisher.Net),
            [
                .. Outcome.Hands.Where(hand => hand.Seat != Outcome.WinnerSeat).Select(hand => new TienLenSeatResult(
                    TienLenWireValues.Player(Seats, hand.Seat),
                    Paid(hand.Seat).BalanceAfter,
                    Paid(hand.Seat).Net,
                    TienLenWireValues.Codes(hand.Hand))),
            ]);
    }

    /// <summary>
    /// The 252 of a round played until every place is taken (Miền Nam, 3001: <see cref="StakeMultiplesFrames"/>): <c>fP</c> the play that
    /// ended it and its seat, a row for every other seat with its place — a seat knocked out below every place, by ascending seat —
    /// and every row's mark. After an instant win, the instant win's rows with their marks.
    /// </summary>
    private JsonArray Places()
    {
        if (Losses.Length != Outcome.Hands.Length)
        {
            throw new InvalidOperationException("A round played until every place is taken has a loss mark for every seat.");
        }

        if (Outcome.InstantWin is { } kind)
        {
            return StakeMultiplesFrames.InstantWin(
                [
                    .. Outcome.Hands.Select(hand => new TienLenInstantWinRow(
                        TienLenWireValues.Player(Seats, hand.Seat),
                        Paid(hand.Seat).BalanceAfter,
                        Paid(hand.Seat).Net,
                        TienLenWireValues.Codes(hand.Hand),
                        hand.Seat == Outcome.WinnerSeat ? (int)kind : null)),
                ],
                Losses);
        }

        var ender = Outcome.LastPlaySeat ?? throw new InvalidOperationException("A round that was played ends on a seat's play.");
        var last = Outcome.LastPlay ?? throw new InvalidOperationException("A round that was played ends on a play.");
        var places = Outcome.Places.AddRange(Outcome.NeverPlayed);
        return StakeMultiplesFrames.Finished(
            new StakeMultiplesEnder(
                TienLenWireValues.Player(Seats, ender), TienLenWireValues.Codes(last.Cards), places.IndexOf(ender) + 1, Paid(ender).BalanceAfter, Paid(ender).Net),
            [
                .. Outcome.Hands.Select((hand, index) => (hand, index)).Where(each => each.hand.Seat != ender).Select(each => new StakeMultiplesSeatResult(
                    TienLenWireValues.Player(Seats, each.hand.Seat),
                    places.IndexOf(each.hand.Seat) + 1,
                    TienLenWireValues.Codes(each.hand.Hand),
                    Losses[each.index],
                    Paid(each.hand.Seat).BalanceAfter,
                    Paid(each.hand.Seat).Net)),
            ]);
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

/// <summary>The result of a finished round: its 252, built when the settlement has committed and from what it wrote.</summary>
internal sealed class TienLenResult(RoundFinished finished, ImmutableArray<DealtSeat> seats, ImmutableArray<LossMark> losses) : IRoundResult
{
    public TableFrame Tell(ImmutableArray<SeatPayout> settled) => new ResultFrame(finished, seats, settled, losses);
}

/// <summary>From the rules' values to the wire's: a set of cards as codes, a seat as its player.</summary>
internal static class TienLenWireValues
{
    /// <summary>The codes of the cards, the weakest card first: the client shows cards in the order it reads them and never sorts.</summary>
    public static int[] Codes(CardSet cards)
    {
        var codes = new int[cards.Count];
        var at = 0;
        foreach (var card in cards)
        {
            codes[at++] = card.Code;
        }

        return codes;
    }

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
