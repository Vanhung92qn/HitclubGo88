using System.Collections.Immutable;

namespace Games.TienLen;

/// <summary>Another seat of a round, as everybody at the table knows it: how many cards it holds and whether it has passed — never which cards.</summary>
/// <param name="CardsLeft">How many cards the seat still holds.</param>
/// <param name="HasPassed">It passed in the trick on the table and is out of it.</param>
public readonly record struct OtherSeat(int Seat, int CardsLeft, bool HasPassed);

/// <summary>
/// What ONE seat may see of a round: its own cards, and of everything else only what the whole table knows — a count and
/// a pass for each other seat, the play on the table, whose turn it is.
/// <para>
/// It is the one value that carries a hand out of the rules: a frame that shows cards nobody else has seen is built
/// from a view and from nothing wider, and a machine that plays for a seat is handed the same view and nothing else
/// (CLAUDE.md rule 17). It has room for ONE hand; only <see cref="Round.ViewOf"/> makes one, from the seat it is asked
/// for — so whose hand a view holds and whose view it is cannot be two things.
/// </para>
/// </summary>
public sealed class RoundView
{
    internal RoundView(int seat, CardSet hand, bool hasPassed, ImmutableArray<OtherSeat> others, Combination? onTable, int? turnSeat)
    {
        Seat = seat;
        Hand = hand;
        HasPassed = hasPassed;
        Others = others;
        OnTable = onTable;
        TurnSeat = turnSeat;
    }

    /// <summary>The seat whose view this is.</summary>
    public int Seat { get; }

    /// <summary>The cards that seat holds now.</summary>
    public CardSet Hand { get; }

    /// <summary>The seat passed in the trick on the table.</summary>
    public bool HasPassed { get; }

    /// <summary>Every other seat of the round, by ascending seat.</summary>
    public ImmutableArray<OtherSeat> Others { get; }

    /// <summary>The play to beat; null when the seat to act leads a new trick.</summary>
    public Combination? OnTable { get; }

    /// <summary>The seat to act; null once the round is over.</summary>
    public int? TurnSeat { get; }
}

/// <summary>
/// What EVERYBODY at the table sees of a round — a seat that only watches it, above all: every seat's count of cards and
/// whether it passed, the play on the table, whose turn it is. It holds no card a seat holds: only
/// <see cref="Round.PublicOf"/> makes one, and it has no room for a hand.
/// </summary>
public sealed class PublicView
{
    internal PublicView(ImmutableArray<OtherSeat> seats, Combination? onTable, int? turnSeat)
    {
        Seats = seats;
        OnTable = onTable;
        TurnSeat = turnSeat;
    }

    /// <summary>Every seat of the round, by ascending seat: a count and a pass, never a card.</summary>
    public ImmutableArray<OtherSeat> Seats { get; }

    /// <summary>The play to beat; null when the seat to act leads a new trick.</summary>
    public Combination? OnTable { get; }

    /// <summary>The seat to act; null once the round is over.</summary>
    public int? TurnSeat { get; }
}
