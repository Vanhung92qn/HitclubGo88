using System.Collections.Immutable;

namespace Games.Catte;

/// <summary>A card of the round being played as the table saw it: the card when it went face up, null when it went face down.</summary>
public readonly record struct TrickCard(int Seat, Card? Card);

/// <summary>A seat of the round as the whole table sees it: how many cards it holds, its tricks of rounds 1 to 4, whether it was shut out.</summary>
public readonly record struct SeenSeat(int Seat, int CardsLeft, int TricksWon, bool ShutOut);

/// <summary>
/// What ONE seat knows of the round it plays, and nothing wider (CLAUDE.md rule 17): its own cards, and what the whole table sees —
/// the cards of the round being played, every seat's cards left, tricks and whether it was shut out. A bot decides from this alone;
/// the game host builds it from the frames the seat receives.
/// </summary>
/// <param name="Seat">The seat that knows: any number, the seats playing in ascending order.</param>
/// <param name="RoundNumber">The round it plays in, 1 to 5.</param>
/// <param name="Trick">The cards of the round being played so far, in the order they were played: empty when it leads.</param>
/// <param name="Seats">Every seat of the round, itself among them, by ascending seat.</param>
public sealed record SeatMemory(int Seat, CardSet Hand, int RoundNumber, ImmutableArray<TrickCard> Trick, ImmutableArray<SeenSeat> Seats)
{
    /// <summary>It leads the round: no card of it has been played.</summary>
    public bool Leading => Trick.IsEmpty;

    /// <summary>The card face up that wins the round so far — the highest of the suit led —; null when it leads.</summary>
    public Card? Highest
    {
        get
        {
            Card? best = null;
            foreach (var played in Trick)
            {
                if (played.Card is { } card && (best is not { } top || card.Beats(top)))
                {
                    best = card;
                }
            }

            return best;
        }
    }

    /// <summary>Its own tricks of rounds 1 to 4.</summary>
    public int TricksWon => Seats.FirstOrDefault(seat => seat.Seat == Seat).TricksWon;

    /// <summary>
    /// The moves the rules take from it now (<see cref="Round.Check"/>): leading a round, or in round 5, any card face up; after the
    /// lead in rounds 1 to 4, a card that beats the highest face up, or any card face down. Cards lowest first, face up first.
    /// </summary>
    public ImmutableArray<Move> LegalMoves()
    {
        var cards = Hand.OrderBy(card => card.Rank).ThenBy(card => card.Suit).ToArray();
        if (Leading || RoundNumber == Round.ShowRound)
        {
            return [.. cards.Select(Move.Up)];
        }

        var highest = Highest;
        return [.. cards.Where(card => highest is not { } top || card.Beats(top)).Select(Move.Up), .. cards.Select(Move.Down)];
    }
}

/// <summary>A bot's way of playing Catte: from what its seat knows, its move when it is to play. Pure; every random choice from <paramref name="random"/>.</summary>
public interface ISeatBrain
{
    Move Decide(SeatMemory memory, IShuffleSource random);
}

/// <summary>
/// "Mốc": leads its highest card to take the trick; after the lead beats with the lowest card that beats, and lays its lowest card
/// face down when none does — an ace instead in round 4 with no trick yet, which a seat shut out would pay for; in round 5 plays its
/// lowest card and keeps its highest for round 6.
/// </summary>
public sealed class BaselineBrain : ISeatBrain
{
    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        var hand = memory.Hand;
        if (memory.RoundNumber == Round.ShowRound)
        {
            return Move.Up(hand.LowestRank);
        }

        if (memory.Leading)
        {
            return Move.Up(hand.MaxBy(card => (card.Rank * Card.SuitCount) + (int)card.Suit));
        }

        var top = memory.Highest!.Value;
        var beating = hand.Where(card => card.Beats(top)).ToArray();
        if (beating.Length > 0)
        {
            return Move.Up(beating.MinBy(card => card.Rank));
        }

        // No trick by the end of round 4 is a seat shut out: an ace it still holds costs it two stakes more. Lay one face down.
        if (memory.RoundNumber == Round.TrickRounds && memory.TricksWon == 0 && hand.Where(card => card.IsAce).Select(card => (Card?)card).FirstOrDefault() is { } ace)
        {
            return Move.Down(ace);
        }

        return Move.Down(hand.LowestRank);
    }
}

/// <summary>
/// "Mới tập": any move the rules take, drawn at random — a card that beats half the time one does. The floor every other way of
/// playing is measured against.
/// </summary>
public sealed class NoviceBrain : ISeatBrain
{
    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        var moves = memory.LegalMoves();
        var up = moves.Where(move => move.FaceUp).ToArray();
        var down = moves.Where(move => !move.FaceUp).ToArray();
        var pool = down.Length == 0 || (up.Length > 0 && random.NextBelow(2) == 0) ? up : down;
        return pool[random.NextBelow(pool.Length)];
    }
}
