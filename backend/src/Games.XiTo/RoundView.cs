using System.Collections.Immutable;

namespace Games.XiTo;

/// <summary>Another seat of a round, as everybody at the table knows it: its chips and bets, what it did last, its cards face up — never its hole card, never a card of a later street.</summary>
/// <param name="Chips">What it had on the table when the round was dealt.</param>
/// <param name="Committed">What it has put in over the round, the ante included.</param>
/// <param name="StreetBet">What it has put in in the street being played.</param>
/// <param name="UpCards">Its cards face up, in the order they came; none while the cards are being chosen.</param>
public readonly record struct OtherSeat(int Seat, long Chips, long Committed, long StreetBet, bool Folded, SeatAction Action, ImmutableArray<Card> UpCards)
{
    public long Remaining => Chips - Committed;
}

/// <summary>
/// What ONE seat may see of a round: its own cards dealt so far, and of everything else only what the whole table knows.
/// <para>
/// It is the one value that carries a hidden card out of the rules while the round is played: a frame that shows cards
/// nobody else has seen is built from a view and from nothing wider, and a machine that plays for a seat is handed the
/// same view and nothing else (CLAUDE.md rule 17). It has room for ONE seat's cards, and none of a street not yet played —
/// its own either; only <see cref="Round.ViewOf"/> makes one, from the seat it is asked for — so whose cards a view holds
/// and whose view it is cannot be two things.
/// </para>
/// </summary>
public sealed class RoundView
{
    internal RoundView(SeatState own, ImmutableArray<OtherSeat> others, XiToRoundState state)
    {
        Seat = own.Seat;
        Dealt = own.DealtBy(state.Street);
        Revealed = own.Revealed;
        Hole = own.Hole;
        UpCards = own.UpCards(state.Street);
        Chips = own.Chips;
        Committed = own.Committed;
        StreetBet = own.StreetBet;
        Folded = own.Folded;
        Action = own.Action;
        Others = others;
        Stake = state.Setup.Stake;
        MaxBet = state.MaxBet;
        Phase = state.Phase;
        Street = state.Street;
        TurnSeat = state.TurnSeat;
        RaiseRange = Round.RaiseRange(state, own.Seat);
        Pots = Games.XiTo.Pots.SoFar(state.Seats);
    }

    /// <summary>The seat whose view this is.</summary>
    public int Seat { get; }

    /// <summary>The cards that seat got so far, in the order it got them: two at the deal, one a street after the first.</summary>
    public ImmutableArray<Card> Dealt { get; }

    /// <summary>The card it chose to turn face up; null while it has not chosen.</summary>
    public Card? Revealed { get; }

    /// <summary>Its hole card; null while it has not chosen.</summary>
    public Card? Hole { get; }

    /// <summary>Its cards face up (once it chose): the one it turned, then one a street.</summary>
    public ImmutableArray<Card> UpCards { get; }

    public long Chips { get; }

    public long Committed { get; }

    public long StreetBet { get; }

    public long Remaining => Chips - Committed;

    public bool Folded { get; }

    public SeatAction Action { get; }

    /// <summary>Every other seat of the round, by ascending seat.</summary>
    public ImmutableArray<OtherSeat> Others { get; }

    public long Stake { get; }

    /// <summary>The street's highest bet.</summary>
    public long MaxBet { get; }

    public RoundPhase Phase { get; }

    public int Street { get; }

    /// <summary>The seat to act; null while the cards are chosen and once the round is over.</summary>
    public int? TurnSeat { get; }

    /// <summary>The raises this seat may make now; null when it is not its turn or it may raise nothing.</summary>
    public RaiseRange? RaiseRange { get; }

    /// <summary>The pots of the streets already over (<see cref="Games.XiTo.Pots.SoFar"/>).</summary>
    public ImmutableArray<PotSoFar> Pots { get; }
}

/// <summary>
/// What EVERYBODY at the table sees of a round — a seat that only watches it, above all: every seat's chips, bets, last
/// action and cards face up (none while the cards are being chosen: a card chosen is turned for everybody at once, 802),
/// the street's bet, the pots so far, whose turn it is. Never a hole card: only <see cref="Round.PublicOf"/> makes one, and
/// it has no room for a hand.
/// </summary>
public sealed class PublicView
{
    internal PublicView(ImmutableArray<OtherSeat> seats, long maxBet, RoundPhase phase, int street, int? turnSeat, ImmutableArray<PotSoFar> pots)
    {
        Seats = seats;
        MaxBet = maxBet;
        Phase = phase;
        Street = street;
        TurnSeat = turnSeat;
        Pots = pots;
    }

    /// <summary>Every seat of the round, by ascending seat: chips, bets, action, cards face up — never its hole card.</summary>
    public ImmutableArray<OtherSeat> Seats { get; }

    /// <summary>The street's highest bet.</summary>
    public long MaxBet { get; }

    public RoundPhase Phase { get; }

    public int Street { get; }

    /// <summary>The seat to act; null while the cards are chosen and once the round is over.</summary>
    public int? TurnSeat { get; }

    /// <summary>The pots of the streets already over.</summary>
    public ImmutableArray<PotSoFar> Pots { get; }
}
