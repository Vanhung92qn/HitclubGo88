using System.Collections.Immutable;

namespace Games.Poker.Aof;

/// <summary>
/// How a closed hand of All-in or Fold ends: the Poker family's settlement (<see cref="Settlement"/> — pots cut at each level a
/// seat still in stopped at, what folded seats put in stays in, a bet nobody could answer comes back to its seat untaxed, ties
/// split with the odd chips after the button, R15–R17 of docs/THIET-KE-POKER.md §3), with this version's one difference: a
/// hand won because every other seat folded pays no rake (docs/THIET-KE-POKER-AOF.md §13 Q6).
/// </summary>
public static class AofSettlement
{
    /// <param name="holes">The hole of every seat dealt in.</param>
    /// <param name="board">The five cards of the board when the hand has a showdown; empty when one seat was left in (no board is turned).</param>
    /// <param name="rakeBasisPoints">The table's rake, taken only at a showdown.</param>
    public static AofOutcome Settle(AofHand hand, IReadOnlyDictionary<int, Hole> holes, ImmutableArray<Card> board, int rakeBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(hand);
        ArgumentNullException.ThrowIfNull(holes);
        if (!hand.IsClosed)
        {
            throw new InvalidOperationException($"Seat {hand.TurnSeat} is still to act: an open hand is not settled.");
        }

        if (holes.Count != hand.Seats.Length || hand.Seats.Any(s => !holes.ContainsKey(s.Seat)))
        {
            throw new ArgumentException("A hole is given for every seat dealt in, and for none else.", nameof(holes));
        }

        var showdown = hand.Showdown;
        if (showdown ? board.Length != Deal.BoardSize : !board.IsDefaultOrEmpty)
        {
            throw new ArgumentException(showdown ? "A showdown is settled on the whole board." : "A hand nobody called turns no board.", nameof(board));
        }

        // The family's settlement reads of its setup only the button and the rake, and of the board only at a showdown; a
        // deal needs five cards all the same, so a hand without a board lends it five that no seat holds — never read, never shown.
        var seatHoles = hand.Seats.Select(s => new SeatHole(s.Seat, holes[s.Seat])).ToArray();
        var deal = new Deal(seatHoles, showdown ? board : Unused(seatHoles));
        var setup = new RoundSetup(deal, hand.Setup.Chips, hand.Setup.SmallBlind, showdown ? rakeBasisPoints : 0, hand.Setup.Button);
        ImmutableArray<SeatState> seats =
        [
            .. hand.Seats.Select(s => new SeatState(s.Seat, holes[s.Seat], s.Chips, s.Committed, 0, s.Folded, ActionOf(s), HasActed: true)),
        ];
        return new AofOutcome(Settlement.Settle(setup, seats, showdown ? board : [], lastMove: null));
    }

    private static SeatAction ActionOf(AofSeat seat) => seat.Action switch
    {
        AofAction.AllIn => SeatAction.AllIn,
        AofAction.Fold or AofAction.TimedOut => SeatAction.Fold,
        _ => SeatAction.None,
    };

    private static Card[] Unused(IEnumerable<SeatHole> holes)
    {
        var held = holes.SelectMany(h => h.Hole.Cards).Select(c => c.Code).ToHashSet();
        return [.. Enumerable.Range(0, Card.DeckSize).Where(code => !held.Contains(code)).Take(Deal.BoardSize).Select(code => new Card(code))];
    }
}

/// <summary>
/// A settled hand, as the family's settlement made it (<see cref="RoundOutcome"/>) — plus what the client shows of it: the bets
/// nobody could answer coming back first (the client's <c>ra</c>, docs/HOP-DONG-POKER-AOF.md §6.3), then the pots that were
/// fought for (<c>sp</c>, <c>wpd</c>).
/// </summary>
public sealed class AofOutcome
{
    internal AofOutcome(RoundOutcome outcome)
    {
        Outcome = outcome;
    }

    public RoundOutcome Outcome { get; }

    /// <summary>Every seat dealt in, ascending. Σ <see cref="SeatResult.Net"/> + <see cref="Rake"/> = 0.</summary>
    public ImmutableArray<SeatResult> Seats => Outcome.Seats;

    public bool Showdown => Outcome.Showdown;

    public long Rake => Outcome.Rake;

    /// <summary>The rake's base: what the winners took from the other seats.</summary>
    public long Collected => Outcome.Collected;

    /// <summary>
    /// What comes back to <paramref name="seat"/> untouched: its own chips in the pots only it contested — a bet nobody could
    /// answer, or, alone at the end, what it put in itself.
    /// </summary>
    public long Returned(int seat) =>
        Outcome.Pots.Where(p => p.Contenders.Length == 1 && p.Contenders[0] == seat)
            .SelectMany(p => p.Shares)
            .Where(share => share.Seat == seat)
            .Sum(share => share.Share - share.Take);

    /// <summary>What <paramref name="seat"/> won beyond its own chips coming back: <see cref="SeatResult.Won"/> − <see cref="Returned"/>.</summary>
    public long WonBeyondReturned(int seat) => Outcome.ResultOf(seat).Won - Returned(seat);

    /// <summary>
    /// The pots the client draws: those that took chips of another seat (a fight, or what the folded seats left) — the main one
    /// first, numbered from 0. A pot of a seat's own chips only (<see cref="Returned"/>) is not one of them.
    /// </summary>
    public ImmutableArray<Pot> ShownPots =>
    [
        .. Outcome.Pots.Where(p => p.Contenders.Length > 1 || p.Shares.Any(share => share.Take > 0))
            .Select((p, i) => p with { Index = i }),
    ];
}
