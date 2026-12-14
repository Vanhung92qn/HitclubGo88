using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.SamLoc;
using Platform.GameHost.Tables;
using Platform.Protocol.SamLoc;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.SamLoc;

// Everything a round of Sâm tells a socket, as the two kinds of frame the table knows (docs/THIET-KE-P6.md §5.4): a
// SeatFrame, which may carry cards nobody else has seen and is built from ONE seat's RoundView and from nothing wider;
// and a TableFrame, the same for everybody, which carries cards only as the rules' own event carries them — the play of
// a CardsPlayed, the hands of a RoundFinished. The bytes are Platform.Protocol.SamLoc's; these types only decide what a
// frame is built FROM. Platform.Architecture.Tests reads this file (SamLocPlugInTests): a SeatFrame takes its cards from
// a RoundView, a TableFrame holds no view and no cards of anybody's making.
//
// Both halves are structure. Only the rules make a RoundView, of the seat asked for, and a seat frame's recipient is
// its view's seat: one seat's cards cannot be addressed to another. And only the rules make an event of a round or an
// outcome (internal constructors in Games.SamLoc, nothing to set from outside it; this assembly is not let in): a 703
// cannot show cards no seat played, and a 701 cannot exist for a round the rules have not ended.
//
// What the types do NOT say: WHICH round's event a frame is given, and what the NUMBERS beside it are (a player, an
// amount, a mark). The one file that makes these frames holds every hand; that it reads none and asks the rules about
// its own round only is pinned (SamLocPlugInTests), and every frame told is scanned (SamLocTableRunTests). Keep both.

/// <summary>
/// 700, the deal, for the seat of <paramref name="View"/>: its ten cards and who was dealt in. The recipient is the
/// view's own seat — there is no second place to say whom the cards are for. Who leads is not in it: the 703 that ends
/// the asking says so.
/// </summary>
/// <param name="Seats">Who sits where: a frame names players, the rules name seats. No card is in it.</param>
internal sealed record DealFrame(RoundView View, ImmutableArray<DealtSeat> Seats) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire() => SamLocFrames.Deal(new SamLocDeal(
        SamLocWireValues.Codes(View.Hand),
        [.. View.Others.Select(other => other.Seat).Append(View.Seat).Order().Select(seat => SamLocWireValues.Player(Seats, seat))]));
}

/// <summary>
/// 202 with <c>re: 1</c>, for the seat of <paramref name="View"/> that comes back to its round: the table as the frame
/// draws it, and on it what that seat may see — its own cards in its own row; a status, a count and an answer in every
/// row; the play on the table; what is left of the bar that runs (the asking's, or the turn's).
/// </summary>
/// <param name="Seats">Who sits where in the round.</param>
/// <param name="Table">The table's plain snapshot, as the frame would send it.</param>
/// <param name="BarLeft">What is left of the bar that runs: <c>rmT</c>. The frame's bytes say 10 s or 20 s at the most.</param>
internal sealed record ResumeFrame(RoundView View, ImmutableArray<DealtSeat> Seats, TableSnapshot Table, TimeSpan BarLeft) : SeatFrame
{
    public override int Seat => View.Seat;

    private bool Declaring => View.Phase == RoundPhase.Declaring;

    public override JsonArray ToWire() => SamLocFrames.ResumeSnapshot(Table, new SamLocResume(
        SamLocWireValues.Player(Seats, View.Seat),
        SamLocWireValues.Codes(View.Hand),
        View.OnTable is { } onTable ? SamLocWireValues.Codes(onTable.Cards) : [],
        Declaring,
        (long)BarLeft.TotalMilliseconds,
        [.. Table.Players.Select(Progress)]));

    // A row of the table: the view's own seat, another seat of the round, or somebody who only watches it.
    private SamLocSeatProgress Progress(TableSeat player)
    {
        if (!Seats.Contains(new DealtSeat(player.Seat, player.PlayerId)))
        {
            return new SamLocSeatProgress(player.PlayerId, SamLocSeatStatus.NotDealt, CardsLeft: 0, Declined: false, Declared: false);
        }

        if (player.Seat == View.Seat)
        {
            return Row(player.PlayerId, View.Seat, View.HasPassed, View.Hand.Count, View.Answer);
        }

        foreach (var other in View.Others)
        {
            if (other.Seat == player.Seat)
            {
                return Row(player.PlayerId, other.Seat, other.HasPassed, other.CardsLeft, other.Answer);
            }
        }

        throw new InvalidOperationException($"Seat {player.Seat} was dealt in and is not in the view of seat {View.Seat}.");
    }

    // While the seats are asked a row says "Không Sâm" (icbs) and nothing else: a declaration is told by the 703 that
    // opens the play, and until then — the asking ends no earlier than the deal animation — nobody is shown one.
    private SamLocSeatProgress Row(long playerId, int seat, bool hasPassed, int cardsLeft, SamAnswer answer) => new(
        playerId,
        Declaring ? SamLocSeatStatus.InRound : seat == View.TurnSeat ? SamLocSeatStatus.ToAct : hasPassed ? SamLocSeatStatus.Passed : SamLocSeatStatus.InRound,
        cardsLeft,
        Declined: Declaring && answer == SamAnswer.Declined,
        Declared: !Declaring && answer == SamAnswer.Declared);
}

/// <summary>
/// 202 for a seat that only WATCHES the round (<see cref="IWatchedRound"/>): every seat's backs and answer as the table was
/// told it, the play on the table and the turn, from the rules' view of the round as everybody sees it — no room for a hand.
/// </summary>
internal sealed record WatchFrame(PublicView View, ImmutableArray<DealtSeat> Seats, TableSnapshot Table, TimeSpan BarLeft, long WatcherId) : TableFrame
{
    private bool Declaring => View.Phase == RoundPhase.Declaring;

    public override JsonArray ToWire() => SamLocFrames.WatchSnapshot(Table, new SamLocWatch(
        WatcherId,
        View.OnTable is { } onTable ? SamLocWireValues.Codes(onTable.Cards) : [],
        Declaring,
        (long)BarLeft.TotalMilliseconds,
        [.. Table.Players.Select(Progress)]));

    // A row of the table: a seat of the round, or somebody who only watches it — the watcher among them. While the seats are
    // asked a row says "Không Sâm" and nothing else, as a seat of the round reads it (ResumeFrame).
    private SamLocSeatProgress Progress(TableSeat player)
    {
        if (!Seats.Contains(new DealtSeat(player.Seat, player.PlayerId)))
        {
            return new SamLocSeatProgress(player.PlayerId, SamLocSeatStatus.NotDealt, CardsLeft: 0, Declined: false, Declared: false);
        }

        foreach (var seat in View.Seats)
        {
            if (seat.Seat == player.Seat)
            {
                return new SamLocSeatProgress(
                    player.PlayerId,
                    Declaring ? SamLocSeatStatus.InRound : seat.Seat == View.TurnSeat ? SamLocSeatStatus.ToAct : seat.HasPassed ? SamLocSeatStatus.Passed : SamLocSeatStatus.InRound,
                    seat.CardsLeft,
                    Declined: Declaring && seat.Answer == SamAnswer.Declined,
                    Declared: !Declaring && seat.Answer == SamAnswer.Declared);
            }
        }

        throw new InvalidOperationException($"Seat {player.Seat} was dealt in and is not in the round as everybody sees it.");
    }
}

/// <summary>702, a seat said "Không Sâm": to everybody, at once.</summary>
/// <param name="Declined">The rules' own event of the answer.</param>
internal sealed record DeclinedFrame(SamDeclined Declined, ImmutableArray<DealtSeat> Seats) : TableFrame
{
    public override JsonArray ToWire() => SamLocFrames.Declined(SamLocWireValues.Player(Seats, Declined.Seat));
}

/// <summary>703 without <c>fP</c>: the asking is over, and who leads — with <c>ib</c> when that seat declared Sâm.</summary>
/// <param name="Opened">The rules' own event of the play's start.</param>
internal sealed record OpenedFrame(PlayOpened Opened, ImmutableArray<DealtSeat> Seats) : TableFrame
{
    public override JsonArray ToWire() => SamLocFrames.Opened(SamLocWireValues.Player(Seats, Opened.LeaderSeat), Opened.DeclarerSeat is not null);
}

/// <summary>703 for a play that does not end the round: the combination the rules took, and who acts next.</summary>
/// <param name="Played">The rules' own event of the play. Its cards are the frame's cards: there is no other way to give this frame one.</param>
/// <param name="Seats">Who sits where in the round.</param>
/// <param name="ChopAmount"><c>fP.mX</c>: the price of the twos the play chopped, times the stake — on a chop and on no other play.</param>
/// <param name="ChoppedSeat">The seat chopped, who pays <paramref name="ChopAmount"/>: the generation-B wire names its player (<c>fP.puid</c>).</param>
/// <param name="Wire">The wire the frame is told on.</param>
internal sealed record PlayedFrame(
    CardsPlayed Played, ImmutableArray<DealtSeat> Seats, long? ChopAmount, int? ChoppedSeat, TableWireKind Wire) : TableFrame
{
    public override JsonArray ToWire() => SamLocFrames.Played(
        SamLocWireValues.Player(Seats, Played.Seat),
        SamLocWireValues.Codes(Played.Play.Cards),
        SamLocWireValues.Player(Seats, Played.NextSeat),
        ChopAmount,
        ChopAmount is null || ChoppedSeat is not { } chopped ? null : SamLocWireValues.Player(Seats, chopped),
        Wire);
}

/// <summary>703 for a pass — a player's, or the machine's for a seat whose time ran out: the same frame.</summary>
internal sealed record PassedFrame(long PlayerId, long NextPlayerId) : TableFrame
{
    public override JsonArray ToWire() => SamLocFrames.Passed(PlayerId, NextPlayerId);
}

/// <summary>What the client writes under one seat with the result (<c>lt</c>), as the rules' settlement marked it.</summary>
internal readonly record struct SeatMark(int Seat, ResultMark Mark);

/// <summary>
/// 701, the result of a round that is over: every seat's cards are public now. Built from the rows the settlement wrote
/// (<paramref name="Settled"/>): <c>m</c> and <c>mX</c> are what it stored, never a number worked out here.
/// </summary>
/// <param name="Finished">
/// The rules' own event of a round's end, and in it how the round ended. The TYPE says a round is over: only the rules
/// make this event and its outcome. (WHICH round's end it is the type does not say — the round tells its own:
/// SamLocRound, pinned by SamLocPlugInTests.)
/// </param>
/// <param name="Marks">The rules' mark of every seat of the deal: the words under it (<c>lt</c>).</param>
internal sealed record ResultFrame(RoundFinished Finished, ImmutableArray<DealtSeat> Seats, ImmutableArray<SeatPayout> Settled, ImmutableArray<SeatMark> Marks) : TableFrame
{
    private RoundOutcome Outcome => Finished.Outcome;

    public override JsonArray ToWire()
    {
        if (Outcome.InstantWin is { } instant)
        {
            // No fP: a row for every seat dealt in, the winner too, each with its ten cards.
            return SamLocFrames.InstantWin(
            [
                .. Outcome.Hands.Select(hand => new SamLocInstantWinRow(
                    SamLocWireValues.Player(Seats, hand.Seat),
                    Paid(hand.Seat).BalanceAfter,
                    Paid(hand.Seat).Net,
                    SamLocWireValues.Codes(hand.Hand),
                    hand.Seat == instant.Seat ? (int)instant.Kind : null)),
            ]);
        }

        // The seat whose play ended the round is fP — its last play is told here and by no 703; every other seat has a
        // row, by seat.
        var last = Outcome.FinishingPlay ?? throw new InvalidOperationException("A round that was played ends on a play.");
        var finisherSeat = Outcome.FinisherSeat ?? throw new InvalidOperationException("A round that was played ends on a seat's play.");
        var finisher = Paid(finisherSeat);
        return SamLocFrames.Finished(
            new SamLocFinisher(
                SamLocWireValues.Player(Seats, finisherSeat),
                SamLocWireValues.Codes(last.Cards),
                SamLocWireValues.Codes(HandAtTheEnd(finisherSeat)),
                finisher.BalanceAfter,
                finisher.Net,
                MarkOf(finisherSeat)),
            [
                .. Outcome.Hands.Where(hand => hand.Seat != finisherSeat).Select(hand => new SamLocSeatResult(
                    SamLocWireValues.Player(Seats, hand.Seat),
                    Paid(hand.Seat).BalanceAfter,
                    Paid(hand.Seat).Net,
                    SamLocWireValues.Codes(hand.Hand),
                    MarkOf(hand.Seat))),
            ]);
    }

    // What the seat held when the round ended: the outcome's hands are public now.
    private CardSet HandAtTheEnd(int seat)
    {
        foreach (var hand in Outcome.Hands)
        {
            if (hand.Seat == seat)
            {
                return hand.Hand;
            }
        }

        throw new InvalidOperationException($"The outcome has no hand for seat {seat}.");
    }

    private int MarkOf(int seat)
    {
        foreach (var mark in Marks)
        {
            if (mark.Seat == seat)
            {
                return (int)mark.Mark;
            }
        }

        throw new InvalidOperationException($"The settlement has no mark for seat {seat}.");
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

/// <summary>The result of a finished round: its 701, built when the settlement has committed and from what it wrote.</summary>
internal sealed class SamLocResult(RoundFinished finished, ImmutableArray<DealtSeat> seats, ImmutableArray<SeatMark> marks) : IRoundResult
{
    public TableFrame Tell(ImmutableArray<SeatPayout> settled) => new ResultFrame(finished, seats, settled, marks);
}

/// <summary>From the rules' values to the wire's: a set of cards as codes, a seat as its player.</summary>
internal static class SamLocWireValues
{
    /// <summary>The codes of the cards, the weakest card first: the client shows cards in the order it reads them.</summary>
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
