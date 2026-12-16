using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.Phom;
using Platform.GameHost.Tables;
using Platform.Protocol.Phom;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.Phom;

// Everything a round of Phỏm tells a socket, as the two kinds of frame the table knows (docs/THIET-KE-P6.md §5.4), on
// Tiến Lên's pattern (TienLenFrameTypes): a SeatFrame, which may carry cards nobody else has seen, is built from ONE seat's
// RoundView and from numbers beside it — never a card of anybody's making; a TableFrame, the same for everybody, holds
// only what the rules say happened in the open — a discard, an eat, a lay, a send, a round's end — or a number. The bytes
// are Platform.Protocol.Phom's; these types only decide what a frame is built FROM. Platform.Architecture.Tests
// (PhomPlugInTests) reads this file.
//
// The one hidden card of a step is a DRAW: the drawer's frame takes it from the drawer's view (View.Drawn), and the frame
// everybody else gets is a player and a flag. The suggestions (ssc, sMs, sAMC, sAC) are read off a hand: they go into a
// seat's own frame only, from its own view.

/// <summary>850 to the seat of <paramref name="View"/>: its cards in the order to arrange them, who plays first, who was dealt in.</summary>
/// <param name="MayDeclare"><c>cfl</c>: the seat's dealt hand already wins.</param>
internal sealed record DealFrame(RoundView View, ImmutableArray<DealtSeat> Seats, bool MayDeclare) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire() => PhomFrames.Deal(new PhomDeal(
        PhomWireValues.Codes(View.Arranged),
        PhomWireValues.Player(Seats, View.TurnSeat ?? throw new InvalidOperationException("A deal is told while its first seat is to act.")),
        [.. View.Others.Select(other => other.Seat).Append(View.Seat).Order().Select(seat => PhomWireValues.Player(Seats, seat))],
        MayDeclare));
}

/// <summary>852 to the seat of <paramref name="View"/>, which drew: the card it drew, and its suggestions.</summary>
internal sealed record DrawnToDrawerFrame(RoundView View, ImmutableArray<DealtSeat> Seats, bool NoMeld) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire() => PhomFrames.DrawnToDrawer(
        PhomWireValues.Player(Seats, View.Seat),
        (View.Drawn ?? throw new InvalidOperationException($"Seat {View.Seat}'s last move was not a draw.")).Code,
        NoMeld,
        PhomWireValues.Hints(View));
}

/// <summary>852 to everybody but the drawer: who drew — never what.</summary>
internal sealed record DrawnFrame(long PlayerId, bool NoMeld) : TableFrame
{
    public override JsonArray ToWire() => PhomFrames.Drawn(PlayerId, NoMeld);
}

/// <summary>853 to the seat of <paramref name="View"/>, which ate: the eat, and its suggestions.</summary>
/// <param name="Amount"><c>fP.mX</c>: the eat's price in stakes times the stake.</param>
/// <param name="EaterShown"><c>fP.m</c> on the generation-B wire: the eater's balance as the table shows it; null on Sunwin's.</param>
internal sealed record EatenToEaterFrame(RoundView View, ImmutableArray<DealtSeat> Seats, long Amount, TableWireKind Wire, long? EaterShown) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire()
    {
        var eat = View.LastEat ?? throw new InvalidOperationException($"Seat {View.Seat}'s last move was not an eat.");
        return PhomFrames.Eaten(PhomWireValues.ToEat(eat, Seats, Amount), PhomWireValues.Hints(View), Wire, EaterShown);
    }
}

/// <summary>853 to everybody but the eater: the rules' own event of the eat — the card eaten is face up.</summary>
/// <param name="EaterShown"><c>fP.m</c> on the generation-B wire: the eater's balance as the table shows it; null on Sunwin's.</param>
internal sealed record EatenFrame(CardEaten Eaten, ImmutableArray<DealtSeat> Seats, long Amount, TableWireKind Wire, long? EaterShown) : TableFrame
{
    public override JsonArray ToWire() => PhomFrames.Eaten(PhomWireValues.ToEat(Eaten.Eat, Seats, Amount), hints: null, Wire, EaterShown);
}

/// <summary>854 to the seat of <paramref name="View"/>, which laid: its melds on the table, and what it may now send.</summary>
internal sealed record LaidToLayerFrame(RoundView View, ImmutableArray<DealtSeat> Seats) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire() => PhomFrames.Laid(
        PhomWireValues.Player(Seats, View.Seat),
        [.. View.Table.Where(meld => meld.Seat == View.Seat).Select(PhomWireValues.ToMeld)],
        PhomWireValues.Codes(View.Sendable));
}

/// <summary>854 to everybody but the seat that laid: the rules' own event of the lay.</summary>
internal sealed record LaidFrame(MeldsLaid Laid, ImmutableArray<DealtSeat> Seats) : TableFrame
{
    public override JsonArray ToWire() => PhomFrames.Laid(PhomWireValues.Player(Seats, Laid.Seat), [.. Laid.Melds.Select(PhomWireValues.ToMeld)]);
}

/// <summary>856 to everybody: the rules' own event of the send.</summary>
internal sealed record SentFrame(CardsSent Sent, ImmutableArray<DealtSeat> Seats) : TableFrame
{
    public override JsonArray ToWire() =>
        PhomFrames.Sent(PhomWireValues.Player(Seats, Sent.Seat), [.. Sent.Cards.Select(card => new PhomSent(card.MeldId, card.Card.Code))]);
}

/// <summary>
/// 851 to the seat of <paramref name="View"/>, the seat to act now: the discard of the seat before it, and whether it may
/// eat it (<c>ssc</c> — the eat button shows on any page that gets it, so only this seat's frame carries it).
/// </summary>
internal sealed record TurnToNextFrame(RoundView View, ImmutableArray<DealtSeat> Seats, TableWireKind Wire) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire()
    {
        var (seat, card) = View.LastDiscard ?? throw new InvalidOperationException("A turn is told right after a discard.");
        if (View.TurnSeat != View.Seat)
        {
            throw new InvalidOperationException($"Seat {View.Seat} is not the seat to act.");
        }

        return PhomFrames.Turn(PhomWireValues.Player(Seats, seat), card.Code, PhomWireValues.Player(Seats, View.Seat), View.MayEat, Wire);
    }
}

/// <summary>851 to everybody but the seat to act: the rules' own event of the discard, without the eat button.</summary>
internal sealed record TurnFrame(CardDiscarded Discarded, ImmutableArray<DealtSeat> Seats, TableWireKind Wire) : TableFrame
{
    public override JsonArray ToWire() =>
        PhomFrames.Turn(PhomWireValues.Player(Seats, Discarded.Seat), Discarded.Card.Code, PhomWireValues.Player(Seats, Discarded.NextSeat), mayEat: null, Wire);
}

/// <summary>
/// 202 with <c>re: 1</c>, for the seat of <paramref name="View"/> that comes back to its round: the table as the frame
/// draws it, and on it what that seat may see — its own cards in its own row, every seat's discards, eaten cards, count
/// and status, the melds on the table, what is left of the turn's bar, and its suggestions when it is its turn.
/// </summary>
/// <param name="Table">The table's plain snapshot, as the frame would send it.</param>
/// <param name="BarLeft">What is left of the bar of the turn that runs; the frame's bytes say 20 s at the most.</param>
internal sealed record ResumeFrame(RoundView View, ImmutableArray<DealtSeat> Seats, TableSnapshot Table, TimeSpan BarLeft) : SeatFrame
{
    public override int Seat => View.Seat;

    public override JsonArray ToWire()
    {
        var turn = View.TurnSeat ?? throw new InvalidOperationException("A seat resumes a round that goes on.");
        PhomTurnHints? hints = null;
        if (turn == View.Seat)
        {
            long? eatFrom = View.MayEat && View.LastDiscard is { } discard ? PhomWireValues.Player(Seats, discard.Seat) : null;
            hints = new PhomTurnHints(eatFrom, PhomWireValues.Hints(View));
        }

        return PhomFrames.ResumeSnapshot(Table, new PhomResume(
            PhomWireValues.Player(Seats, View.Seat),
            PhomWireValues.Codes(View.Arranged),
            PhomWireValues.Player(Seats, turn),
            (long)BarLeft.TotalMilliseconds,
            View.StockLeft,
            [.. View.Table.Select(meld => new PhomTableMeld(PhomWireValues.Player(Seats, meld.Seat), meld.Id, PhomWireValues.Codes(meld.Meld.Cards)))],
            [.. Table.Players.Select(Progress)],
            hints));
    }

    // A row of the table: the view's own seat, another seat of the round, or somebody who only watches it.
    private PhomSeatProgress Progress(TableSeat player)
    {
        if (!Seats.Contains(new DealtSeat(player.Seat, player.PlayerId)))
        {
            return new PhomSeatProgress(player.PlayerId, PhomSeatStatus.NotDealt, CardsLeft: 0, [], []);
        }

        if (player.Seat == View.Seat)
        {
            return new PhomSeatProgress(
                player.PlayerId, OwnStatus(), View.Hand.Count, PhomWireValues.Codes(View.Discards), PhomWireValues.Codes(View.Eaten));
        }

        foreach (var other in View.Others)
        {
            if (other.Seat == player.Seat)
            {
                return new PhomSeatProgress(
                    player.PlayerId,
                    other.Seat == View.TurnSeat ? PhomSeatStatus.ToTake : PhomSeatStatus.Waiting,
                    other.CardsLeft,
                    PhomWireValues.Codes(other.Discards),
                    PhomWireValues.Codes(other.Eaten));
            }
        }

        throw new InvalidOperationException($"Seat {player.Seat} was dealt in and is not in the view of seat {View.Seat}.");
    }

    // pS of the view's own seat (docs/HOP-DONG-PHOM.md §6): what it did last in its turn, or that it waits.
    private PhomSeatStatus OwnStatus() => View.TurnSeat != View.Seat ? PhomSeatStatus.Waiting : View.LastMove switch
    {
        MoveKind.Draw => PhomSeatStatus.Drew,
        MoveKind.Eat => PhomSeatStatus.Ate,
        MoveKind.Lay => PhomSeatStatus.Laid,
        MoveKind.Send => PhomSeatStatus.Sent,
        _ => PhomSeatStatus.ToTake,
    };
}

/// <summary>
/// 202 for a seat that only WATCHES the round (<see cref="IWatchedRound"/>): every seat's backs, discards and eaten cards,
/// the melds on the table, the cards left to draw and the turn, from the rules' view of the round as everybody sees it —
/// which has no room for a hand.
/// </summary>
internal sealed record WatchFrame(PublicView View, ImmutableArray<DealtSeat> Seats, TableSnapshot Table, TimeSpan BarLeft, long WatcherId) : TableFrame
{
    public override JsonArray ToWire()
    {
        var turn = View.TurnSeat ?? throw new InvalidOperationException("A seat watches a round that goes on.");
        return PhomFrames.WatchSnapshot(Table, new PhomWatch(
            WatcherId,
            PhomWireValues.Player(Seats, turn),
            (long)BarLeft.TotalMilliseconds,
            View.StockLeft,
            [.. View.Table.Select(meld => new PhomTableMeld(PhomWireValues.Player(Seats, meld.Seat), meld.Id, PhomWireValues.Codes(meld.Meld.Cards)))],
            [.. Table.Players.Select(Progress)]));
    }

    // A row of the table: a seat of the round — as another seat of it reads that row —, or somebody who only watches it.
    private PhomSeatProgress Progress(TableSeat player)
    {
        if (!Seats.Contains(new DealtSeat(player.Seat, player.PlayerId)))
        {
            return new PhomSeatProgress(player.PlayerId, PhomSeatStatus.NotDealt, CardsLeft: 0, [], []);
        }

        foreach (var seat in View.Seats)
        {
            if (seat.Seat == player.Seat)
            {
                return new PhomSeatProgress(
                    player.PlayerId,
                    seat.Seat == View.TurnSeat ? PhomSeatStatus.ToTake : PhomSeatStatus.Waiting,
                    seat.CardsLeft,
                    PhomWireValues.Codes(seat.Discards),
                    PhomWireValues.Codes(seat.Eaten));
            }
        }

        throw new InvalidOperationException($"Seat {player.Seat} was dealt in and is not in the round as everybody sees it.");
    }
}

/// <summary>
/// 855, the result of a round that is over: every seat's cards are public now. Built from the rows the settlement wrote
/// (<paramref name="Settled"/>): <c>m</c> and <c>mX</c> are what it stored, never a number worked out here.
/// </summary>
/// <param name="Finished">The rules' own event of a round's end, and in it how the round ended.</param>
internal sealed record ResultFrame(RoundFinished Finished, ImmutableArray<DealtSeat> Seats, ImmutableArray<SeatPayout> Settled, TableWireKind Wire) : TableFrame
{
    private RoundOutcome Outcome => Finished.Outcome;

    public override JsonArray ToWire()
    {
        ImmutableArray<PhomResultRow> rows =
        [
            .. Outcome.Seats.Select(seat => new PhomResultRow(
                PhomWireValues.Player(Seats, seat.Seat),
                Paid(seat.Seat).BalanceAfter,
                Paid(seat.Seat).Net,
                (int)seat.Place,
                seat.Points,
                PhomWireValues.Codes(seat.Hand),
                [.. Outcome.Table.Where(meld => meld.Seat == seat.Seat).Select(PhomWireValues.ToMeld)])),
        ];
        switch (Outcome.Ending)
        {
            case RoundEnding.Played:
                var last = Outcome.LastDiscard ?? throw new InvalidOperationException("A round played out ends on a discard.");
                return PhomFrames.LastDiscard(PhomWireValues.Player(Seats, Outcome.FinishingSeat), last.Code, rows, Wire);

            // A win told as one (pS 6) with the winner's melds: a declared win lays them now, a dry win has none. The Hitclub and
            // Go88 win by a lay or a send that leaves one card (RisingEats) has none either: its melds and sends are on the table
            // already, told by the 854 / 856 before this frame (the gen-B Phỏm contract, its 855 section: pS 6, lCs []).
            case RoundEnding.Win:
            case RoundEnding.DryWin:
            case RoundEnding.LaidWin:
            case RoundEnding.SentWin:
                return PhomFrames.Declared(
                    PhomWireValues.Player(Seats, Outcome.WinnerSeat), [.. Outcome.WinningMelds.Select(meld => new PhomMeld(0, PhomWireValues.Codes(meld.Cards)))], rows, Wire);

            default:
                throw new InvalidOperationException($"No result frame for a round that ended {Outcome.Ending}.");
        }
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

/// <summary>The result of a finished round: its 855, built when the settlement has committed and from what it wrote.</summary>
internal sealed class PhomResult(RoundFinished finished, ImmutableArray<DealtSeat> seats, TableWireKind wire) : IRoundResult
{
    public TableFrame Tell(ImmutableArray<SeatPayout> settled) => new ResultFrame(finished, seats, settled, wire);
}

/// <summary>From the rules' values to the wire's: cards as codes, a seat as its player, a meld, an eat, a seat's suggestions.</summary>
internal static class PhomWireValues
{
    /// <summary>The codes of the cards, the lowest code first.</summary>
    public static int[] Codes(CardSet cards) => [.. cards.Select(card => card.Code)];

    /// <summary>The codes of the cards, in the order given.</summary>
    public static int[] Codes(IEnumerable<Card> cards) => [.. cards.Select(card => card.Code)];

    public static PhomMeld ToMeld(LaidMeld meld) => new(meld.Id, Codes(meld.Meld.Cards));

    public static PhomEat ToEat(Eat eat, ImmutableArray<DealtSeat> seats, long amount) =>
        new(Player(seats, eat.EaterSeat), Player(seats, eat.VictimSeat), eat.Card.Code, amount, eat.IsFinal);

    /// <summary>A seat's suggestions, read off its own view: never written into another seat's frame.</summary>
    public static PhomHints Hints(RoundView view) => new(Codes(view.ToLay), Codes(view.Sendable), Codes(view.Arranged));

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
