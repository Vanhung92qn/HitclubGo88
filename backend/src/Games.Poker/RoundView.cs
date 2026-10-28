using System.Collections.Immutable;

namespace Games.Poker;

/// <summary>Another seat of a round, as everybody at the table knows it: its chips and bets, what it did last — never its hole.</summary>
/// <param name="Chips">What it had on the table when the round was dealt.</param>
/// <param name="Committed">What it has put in over the round, its blind included.</param>
/// <param name="StreetBet">What it has put in on the current street.</param>
public readonly record struct OtherSeat(int Seat, long Chips, long Committed, long StreetBet, bool Folded, SeatAction Action)
{
    public long Remaining => Chips - Committed;
}

/// <summary>
/// What ONE seat may see of a round: its own hole, the cards of the board its streets have turned, and of everything else
/// only what the whole table knows.
/// <para>
/// It is the one value that carries a hole out of the rules while the round is played: a frame that shows cards nobody
/// else has seen is built from a view and from nothing wider, and a machine that plays for a seat is handed the same view
/// and nothing else (CLAUDE.md rule 17). It has room for ONE hole and for the turned board only; only
/// <see cref="Round.ViewOf"/> makes one, from the seat it is asked for — so whose hole a view holds and whose view it is
/// cannot be two things, and a card of a street still to come is in no view.
/// </para>
/// </summary>
public sealed class RoundView
{
    internal RoundView(SeatState own, ImmutableArray<OtherSeat> others, PokerRoundState state)
    {
        Seat = own.Seat;
        Hole = own.Hole;
        Chips = own.Chips;
        Committed = own.Committed;
        StreetBet = own.StreetBet;
        Folded = own.Folded;
        Action = own.Action;
        Others = others;
        Stake = state.Setup.Stake;
        Button = state.Setup.Button;
        SmallBlindSeat = state.Setup.SmallBlindSeat;
        BigBlindSeat = state.Setup.BigBlindSeat;
        Street = state.Street;
        Phase = state.Phase;
        Board = state.Board;
        MaxBet = state.MaxBet;
        TurnSeat = state.TurnSeat;
        RaiseRange = Round.RaiseRange(state, own.Seat);
        Pots = Round.Pots(state);
    }

    /// <summary>The seat whose view this is.</summary>
    public int Seat { get; }

    /// <summary>The two cards that seat was dealt.</summary>
    public Hole Hole { get; }

    public long Chips { get; }

    public long Committed { get; }

    public long StreetBet { get; }

    public long Remaining => Chips - Committed;

    public bool Folded { get; }

    public SeatAction Action { get; }

    /// <summary>Every other seat of the round, by ascending seat.</summary>
    public ImmutableArray<OtherSeat> Others { get; }

    public long Stake { get; }

    public int Button { get; }

    public int SmallBlindSeat { get; }

    public int BigBlindSeat { get; }

    public Street Street { get; }

    public RoundPhase Phase { get; }

    /// <summary>The cards of the board turned so far: none before the flop.</summary>
    public ImmutableArray<Card> Board { get; }

    public long MaxBet { get; }

    /// <summary>The seat to act; null while the board runs out and once the round is over.</summary>
    public int? TurnSeat { get; }

    /// <summary>The raises this seat may make now; null when it is not its turn or it may raise nothing.</summary>
    public RaiseRange? RaiseRange { get; }

    /// <summary>What each pot holds, main pot first: the bets of the streets before this one.</summary>
    public ImmutableArray<long> Pots { get; }
}
