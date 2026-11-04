using System.Collections.Immutable;

namespace Games.Lieng;

/// <summary>Another seat of a round, as everybody at the table knows it: its chips and bet, what it did last, the cards it showed — never the others.</summary>
/// <param name="Chips">What it had on the table when the round was dealt.</param>
/// <param name="Bet">What it has put in, the ante included.</param>
/// <param name="Shown">The cards it turned face up for everybody.</param>
public readonly record struct OtherSeat(int Seat, long Chips, long Bet, bool Folded, SeatAction Action, ImmutableArray<Card> Shown)
{
    public long Remaining => Chips - Bet;
}

/// <summary>
/// What ONE seat may see of a round: its own cards, and of everything else only what the whole table knows.
/// <para>
/// It is the one value that carries a hand out of the rules while the round is played: a frame that shows cards nobody
/// else has seen is built from a view and from nothing wider, and a machine that plays for a seat is handed the same
/// view and nothing else (CLAUDE.md rule 17). It has room for ONE hand; only <see cref="Round.ViewOf"/> makes one, from
/// the seat it is asked for — so whose hand a view holds and whose view it is cannot be two things.
/// </para>
/// </summary>
public sealed class RoundView
{
    internal RoundView(SeatState own, ImmutableArray<OtherSeat> others, LiengRoundState state)
    {
        Seat = own.Seat;
        Hand = own.Hand;
        Chips = own.Chips;
        Bet = own.Bet;
        Folded = own.Folded;
        Action = own.Action;
        Shown = own.Shown;
        Others = others;
        Stake = state.Setup.Stake;
        MaxBet = state.MaxBet;
        Phase = state.Phase;
        TurnSeat = state.TurnSeat;
        RaiseRange = Round.RaiseRange(state, own.Seat);
    }

    /// <summary>The seat whose view this is.</summary>
    public int Seat { get; }

    /// <summary>The cards that seat was dealt.</summary>
    public Hand Hand { get; }

    public long Chips { get; }

    public long Bet { get; }

    public long Remaining => Chips - Bet;

    public bool Folded { get; }

    public SeatAction Action { get; }

    /// <summary>The cards this seat turned face up.</summary>
    public ImmutableArray<Card> Shown { get; }

    /// <summary>Every other seat of the round, by ascending seat.</summary>
    public ImmutableArray<OtherSeat> Others { get; }

    public long Stake { get; }

    public long MaxBet { get; }

    public RoundPhase Phase { get; }

    /// <summary>The seat to act; null in the squeeze and once the round is over.</summary>
    public int? TurnSeat { get; }

    /// <summary>The raises this seat may make now; null when it is not its turn or it may raise nothing.</summary>
    public RaiseRange? RaiseRange { get; }
}

/// <summary>
/// What EVERYBODY at the table sees of a round — a seat that only watches it, above all: every seat's chips, bet, last
/// action, the cards it showed; the table's bet; whose turn it is. It holds no card a seat holds unseen: only
/// <see cref="Round.PublicOf"/> makes one, and it has no room for a hand.
/// </summary>
public sealed class PublicView
{
    internal PublicView(ImmutableArray<OtherSeat> seats, long maxBet, RoundPhase phase, int? turnSeat)
    {
        Seats = seats;
        MaxBet = maxBet;
        Phase = phase;
        TurnSeat = turnSeat;
    }

    /// <summary>Every seat of the round, by ascending seat: chips, bet, action, shown cards — never its hand.</summary>
    public ImmutableArray<OtherSeat> Seats { get; }

    public long MaxBet { get; }

    public RoundPhase Phase { get; }

    /// <summary>The seat to act; null in the squeeze and once the round is over.</summary>
    public int? TurnSeat { get; }
}
