using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.CaoRua;
using Platform.GameHost.Tables;
using Platform.Protocol.CaoRua;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.CaoRua;

// Everything a round of Cào Rùa tells a socket, as the two kinds of frame the table knows (docs/THIET-KE-P6.md §5.4), on Mậu Binh's
// pattern (MauBinhFrameTypes): a SeatFrame, which may carry cards nobody else has seen, is built from ONE seat's own hand and from values
// beside it — never a card of another seat; a TableFrame, the same for everybody, carries only cards a seat turned over itself (1504) —
// or, once the round is over, every card, in its result (1502). The bytes are Platform.Protocol.CaoRua's; these types only decide what a
// frame is built FROM.
//
// The hidden cards of a round (docs/cong/go88/HOP-DONG-CAO-RUA.md §11): a seat's hand, told to it alone by its deal and its resume; the
// cards a seat has not turned, told to nobody until the result; the stock and its extra draws, told in the result alone.

/// <summary>1500 to the seat <paramref name="OwnSeat"/>: its three cards as dealt, and everybody dealt in, in deal order (BCC:216-222).</summary>
internal sealed record DealFrame(int OwnSeat, ImmutableArray<Card> Hand, ImmutableArray<DealtSeat> Seats) : SeatFrame
{
    public override int Seat => OwnSeat;

    public override JsonArray ToWire() => CaoRuaFrames.Deal(CaoRuaWireValues.Codes(Hand), CaoRuaWireValues.Players(Seats));
}

/// <summary>1500 to every page not dealt in: no card (the page draws no hand of its own, BCC:426), and everybody dealt in.</summary>
internal sealed record UndealtDealFrame(ImmutableArray<DealtSeat> Seats) : TableFrame
{
    public override JsonArray ToWire() => CaoRuaFrames.Deal([], CaoRuaWireValues.Players(Seats));
}

/// <summary>
/// 1504 to everybody: the cards <paramref name="PlayerId"/> turned over that nobody had seen, in the order it named them — public by its
/// own act. Never a card told before: the page turns one back for each code it reads (contract §7.3).
/// </summary>
internal sealed record RevealedFrame(long PlayerId, ImmutableArray<Card> Turned) : TableFrame
{
    public override JsonArray ToWire() => CaoRuaFrames.Revealed(PlayerId, CaoRuaWireValues.Codes(Turned));
}

/// <summary>
/// 202 with <c>re: true</c> for the seat <paramref name="OwnSeat"/> that comes back while the seats reveal their cards (contract §9): the
/// table as the frame draws it, and in its own row alone its three cards and how many seats were dealt in. Nothing of what the other seats
/// turned: the page reads the cards of its own row alone (contract §14).
/// </summary>
/// <param name="Table">The table's plain snapshot, as the frame would send it.</param>
/// <param name="ClockLeft">What is left of the round's clock.</param>
internal sealed record ResumeFrame(int OwnSeat, long PlayerId, ImmutableArray<Card> Hand, TableSnapshot Table, TimeSpan ClockLeft) : SeatFrame
{
    public override int Seat => OwnSeat;

    public override JsonArray ToWire() =>
        CaoRuaFrames.ResumeSnapshot(Table, new CaoRuaResume(PlayerId, CaoRuaWireValues.Codes(Hand), CaoRuaClock.RevealLeft(ClockLeft)));
}

/// <summary>
/// 1502, the result of a round that is over (contract §8): every seat's three cards and score, and every round of extra draws — all public
/// now. Built from the deal and its outcome, and from the rows the settlement wrote (<paramref name="Settled"/>): <c>m</c> and <c>mX</c> are
/// what it stored, never a number worked out here.
/// </summary>
internal sealed record ResultFrame(Deal Dealt, RoundOutcome Outcome, ImmutableArray<DealtSeat> Seats, ImmutableArray<SeatPayout> Settled) : TableFrame
{
    public override JsonArray ToWire() => CaoRuaFrames.Finished(new CaoRuaResult(
        [
            .. Outcome.Scores.Select(score => new CaoRuaResultRow(
                CaoRuaWireValues.Player(Seats, score.Seat),
                CaoRuaWireValues.Codes(Dealt.HandOf(score.Seat)),
                score.Score.WireValue,
                Paid(score.Seat).Net,
                Paid(score.Seat).BalanceAfter)),
        ],
        [
            .. Outcome.ExtraRounds.Select(round =>
                (IReadOnlyList<CaoRuaDraw>)[.. round.Select(draw => new CaoRuaDraw(CaoRuaWireValues.Player(Seats, draw.Seat), draw.Card.Code))]),
        ]));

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

/// <summary>The result of a round that is over: its 1502, built when the settlement has committed and from what it wrote.</summary>
internal sealed class CaoRuaRoundResult(Deal dealt, RoundOutcome outcome, ImmutableArray<DealtSeat> seats) : IRoundResult
{
    public TableFrame Tell(ImmutableArray<SeatPayout> settled) => new ResultFrame(dealt, outcome, seats, settled);
}

/// <summary>From the rules' values to the wire's: cards as codes, a seat as its player.</summary>
internal static class CaoRuaWireValues
{
    /// <summary>The codes of the cards, in their order.</summary>
    public static int[] Codes(ImmutableArray<Card> cards) => [.. cards.Select(card => card.Code)];

    /// <summary>Everybody dealt in, in deal order.</summary>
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
