using System.Collections.Immutable;

namespace Games.TienLen;

/// <summary>Another player of the round as one seat knows it: how many cards it holds and whether it passed in the trick on the table — never which cards.</summary>
public readonly record struct Opponent(long PlayerId, int CardsLeft, bool HasPassed);

/// <summary>
/// What ONE seat knows of the round it plays, and nothing wider (CLAUDE.md rule 17): its own cards, and what the whole table
/// has seen — every card played face up, who played what is on the table, each other player's count and pass. A bot decides
/// from this alone; the game host builds it from the frames the seat receives, the frames a client reads.
/// </summary>
/// <param name="Hand">The seat's cards now.</param>
/// <param name="HasPlayed">The seat has played a card this round. One that has not pays 26 cards ("cóng") if somebody goes out.</param>
/// <param name="Opponents">The other players dealt in, in the order of play from the seat after this one.</param>
/// <param name="OnTable">The play to beat; null when the seat leads.</param>
/// <param name="OnTableBy">Who played <paramref name="OnTable"/>; null with it.</param>
/// <param name="Played">Every card played face up this round, the seat's own included.</param>
public sealed record SeatMemory(CardSet Hand, bool HasPlayed, ImmutableArray<Opponent> Opponents, Combination? OnTable, long? OnTableBy, CardSet Played)
{
    /// <summary>
    /// The other players that have played their last card while the round went on, first place first — only a round played
    /// until every place is taken goes on after one (<see cref="RoundEnding.AllPlaced"/>). Once somebody is placed, every
    /// player still holding thirteen cards is knocked out ("cóng"): what the counts say, so it needs no list of its own.
    /// </summary>
    public ImmutableArray<long> Placed { get; init; } = [];

    /// <summary>The play first place went out with: whether it was the 3♠ alone. Null while nobody is placed, or when the seat did not see it (a resume).</summary>
    public Combination? FirstPlacePlay { get; init; }

    /// <summary>The cards nobody has shown: the other players hold some of them — at a table of fewer than four, not all were dealt.</summary>
    public CardSet Unseen => CardSet.FullDeck.Except(Hand).Except(Played);
}

/// <summary>A bot's way of playing Tiến Lên: from what its seat knows, the move it makes now. Pure; every random choice from <paramref name="random"/>.</summary>
public interface ISeatBrain
{
    Move Decide(SeatMemory memory, IShuffleSource random);
}
