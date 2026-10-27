using System.Collections.Immutable;

namespace Games.SamLoc;

/// <summary>
/// Another seat of a round, as everybody at the table knows it: how many cards it holds, whether it has passed, and its
/// answer to "Báo Sâm?" — never which cards.
/// </summary>
/// <param name="CardsLeft">How many cards the seat still holds.</param>
/// <param name="HasPassed">It passed in the trick on the table and is out of it.</param>
public readonly record struct OtherSeat(int Seat, int CardsLeft, bool HasPassed, SamAnswer Answer);

/// <summary>
/// What ONE seat may see of a round: its own cards, and of everything else only what the whole table knows — a count, a
/// pass and an answer for each other seat, the play on the table, whose turn it is, who declared.
/// <para>
/// It is the one value that carries a hand out of the rules: a frame that shows cards nobody else has seen is built
/// from a view and from nothing wider, and a machine that plays for a seat is handed the same view and nothing else
/// (CLAUDE.md rule 17). It has room for ONE hand; only <see cref="Round.ViewOf"/> makes one, from the seat it is asked
/// for — so whose hand a view holds and whose view it is cannot be two things.
/// </para>
/// </summary>
public sealed class RoundView
{
    internal RoundView(
        int seat,
        CardSet hand,
        bool hasPassed,
        SamAnswer answer,
        ImmutableArray<OtherSeat> others,
        RoundPhase phase,
        int? declarerSeat,
        Combination? onTable,
        int? turnSeat)
    {
        Seat = seat;
        Hand = hand;
        HasPassed = hasPassed;
        Answer = answer;
        Others = others;
        Phase = phase;
        DeclarerSeat = declarerSeat;
        OnTable = onTable;
        TurnSeat = turnSeat;
    }

    /// <summary>The seat whose view this is.</summary>
    public int Seat { get; }

    /// <summary>The cards that seat holds now.</summary>
    public CardSet Hand { get; }

    /// <summary>The seat passed in the trick on the table.</summary>
    public bool HasPassed { get; }

    /// <summary>The seat's own answer to "Báo Sâm?".</summary>
    public SamAnswer Answer { get; }

    /// <summary>Every other seat of the round, by ascending seat.</summary>
    public ImmutableArray<OtherSeat> Others { get; }

    public RoundPhase Phase { get; }

    /// <summary>The seat that declared Sâm, or null.</summary>
    public int? DeclarerSeat { get; }

    /// <summary>The play to beat; null when the seat to act leads a new trick, and while the seats are asked.</summary>
    public Combination? OnTable { get; }

    /// <summary>The seat to act; null while the seats are asked, and once the round is over.</summary>
    public int? TurnSeat { get; }
}
