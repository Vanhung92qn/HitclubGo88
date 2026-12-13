using System.Collections.Immutable;

namespace Games.SamLoc;

/// <summary>Another player of the round as one seat knows it: how many cards it holds and whether it passed in the trick on the table — never which cards.</summary>
public readonly record struct Opponent(long PlayerId, int CardsLeft, bool HasPassed);

/// <summary>A play of the chain of chops that ends in the play on the table, and who played it: null for the seat that remembers.</summary>
public readonly record struct ChoppedPlay(long? By, Combination Play);

/// <summary>Whether a seat declared Sâm, as one seat knows it: from the 703 that opened the play (<c>tP.ib</c>).</summary>
public enum Declaration : byte
{
    /// <summary>Nobody declared: the round is played to the first seat out.</summary>
    None = 0,

    /// <summary>This seat declared: it leads every trick and must never be beaten.</summary>
    Mine = 1,

    /// <summary>Another seat declared: whatever beats its play ends the round, and the declarer pays for it.</summary>
    Another = 2,
}

/// <summary>
/// What ONE seat knows of the round it plays, and nothing wider (CLAUDE.md rule 17): its own cards, and what the whole table
/// has seen — every card played face up, who played what is on the table, each other player's count and pass, and who
/// declared. A bot decides from this alone; the game host builds it from the frames the seat receives, the frames a client
/// reads.
/// </summary>
/// <param name="Hand">The seat's cards now.</param>
/// <param name="HasPlayed">The seat has played a card this round. One that has not pays 15 cards ("cóng") if somebody goes out.</param>
/// <param name="Opponents">The other players dealt in, in the order of play from the seat after this one.</param>
/// <param name="OnTable">The play to beat; null when the seat leads.</param>
/// <param name="OnTableBy">Who played <paramref name="OnTable"/>; null with it, and after a resume.</param>
/// <param name="Played">Every card played face up this round, the seat's own included.</param>
/// <param name="Declared">Whether a seat declared Sâm, and which.</param>
/// <param name="ChopChain">
/// The plays chopped before <paramref name="OnTable"/> in the chain it ends, first to last: each chopped by the next, the last by
/// <paramref name="OnTable"/>. Empty — or default — when <paramref name="OnTable"/> chopped nothing. Where a chain is paid to its
/// last chopper, chopping the play on the table takes the whole chain's money.
/// </param>
public sealed record SeatMemory(
    CardSet Hand,
    bool HasPlayed,
    ImmutableArray<Opponent> Opponents,
    Combination? OnTable,
    long? OnTableBy,
    CardSet Played,
    Declaration Declared,
    ImmutableArray<ChoppedPlay> ChopChain = default)
{
    /// <summary>The cards nobody has shown: the other players hold some of them — not all of them were dealt.</summary>
    public CardSet Unseen => CardSet.FullDeck.Except(Hand).Except(Played);
}

/// <summary>
/// A bot's way of playing Sâm Lốc: whether it declares with the hand it was dealt, and, from what its seat knows, the move
/// it makes now. Pure; every random choice from <paramref name="random"/>.
/// </summary>
public interface ISeatBrain
{
    /// <summary>Whether to declare Sâm with <paramref name="hand"/>, dealt at a round of <paramref name="players"/>: asked once, after the deal.</summary>
    bool Declares(CardSet hand, int players, IShuffleSource random);

    /// <summary>The play or the pass the seat makes on its turn: never an answer to "Báo Sâm?".</summary>
    Move Decide(SeatMemory memory, IShuffleSource random);
}
