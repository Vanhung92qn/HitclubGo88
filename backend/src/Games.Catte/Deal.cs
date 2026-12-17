using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Games.Catte;

/// <summary>Where a shuffle's choices come from: injected, so that the rules stay pure and a test can fix them.</summary>
public interface IShuffleSource
{
    /// <summary>A whole number from 0 to <paramref name="exclusiveUpperBound"/> − 1.</summary>
    int NextBelow(int exclusiveUpperBound);
}

/// <summary>The source of every shuffle that decides money: the cryptographic generator (CLAUDE.md rule 15).</summary>
public sealed class CryptoShuffleSource : IShuffleSource
{
    public int NextBelow(int exclusiveUpperBound) => RandomNumberGenerator.GetInt32(exclusiveUpperBound);
}

/// <summary>A seat of the round and the six cards it was dealt.</summary>
public readonly record struct SeatHand(int Seat, CardSet Hand);

/// <summary>
/// A deal: six cards to each of two to six seats (docs/cong/go88/HOP-DONG-CATTE.md §4.1), and the seat that leads the first
/// round. The rest of the deck takes no part in the round.
/// </summary>
public sealed class Deal
{
    public const int HandSize = 6;

    public const int MinimumPlayers = 2;

    public const int MaximumPlayers = 6;

    public Deal(IEnumerable<SeatHand> hands, int firstSeat)
    {
        ArgumentNullException.ThrowIfNull(hands);
        Hands = [.. hands.OrderBy(h => h.Seat)];
        if (Hands.Length is < MinimumPlayers or > MaximumPlayers)
        {
            throw new ArgumentException($"A round has {MinimumPlayers} to {MaximumPlayers} players, not {Hands.Length}.", nameof(hands));
        }

        if (!Hands.Any(h => h.Seat == firstSeat))
        {
            throw new ArgumentException($"The first seat, {firstSeat}, is not in the round.", nameof(firstSeat));
        }

        var dealt = CardSet.Empty;
        for (var i = 0; i < Hands.Length; i++)
        {
            var (seat, hand) = Hands[i];
            if (seat < 0 || (i > 0 && seat == Hands[i - 1].Seat))
            {
                throw new ArgumentException($"Seat {seat} is negative or given twice.", nameof(hands));
            }

            if (hand.Count != HandSize)
            {
                throw new ArgumentException($"Seat {seat} holds {hand.Count} cards, not {HandSize}.", nameof(hands));
            }

            if (hand.Overlaps(dealt))
            {
                throw new ArgumentException($"Seat {seat} holds a card another seat holds.", nameof(hands));
            }

            dealt = dealt.Union(hand);
        }

        FirstSeat = firstSeat;
    }

    /// <summary>Every seat of the round, by ascending seat: the order of play, from the seat that leads.</summary>
    public ImmutableArray<SeatHand> Hands { get; }

    /// <summary>The seat that leads the first round.</summary>
    public int FirstSeat { get; }

    public CardSet HandOf(int seat)
    {
        foreach (var hand in Hands)
        {
            if (hand.Seat == seat)
            {
                return hand.Hand;
            }
        }

        throw new ArgumentException($"Seat {seat} is not in the round.", nameof(seat));
    }

    /// <summary>
    /// Shuffles a deck and deals six cards to each seat, every choice drawn from <paramref name="source"/>: 51 for the deck,
    /// and one more for the seat that leads unless <paramref name="firstSeat"/> names a seat of the round (the last winner,
    /// docs/cong/go88/HOP-DONG-CATTE.md §4.1).
    /// </summary>
    public static Deal Shuffle(IReadOnlyCollection<int> seats, int? firstSeat, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(seats);
        ArgumentNullException.ThrowIfNull(source);
        if (seats.Count is < MinimumPlayers or > MaximumPlayers)
        {
            throw new ArgumentException($"A round has {MinimumPlayers} to {MaximumPlayers} players, not {seats.Count}.", nameof(seats));
        }

        var ordered = seats.Order().ToArray();
        var deck = new Card[Card.DeckSize];
        for (var code = 0; code < deck.Length; code++)
        {
            deck[code] = new Card(code);
        }

        for (var last = deck.Length - 1; last > 0; last--)
        {
            var chosen = Draw(source, last + 1);
            (deck[last], deck[chosen]) = (deck[chosen], deck[last]);
        }

        var first = firstSeat is { } wanted && ordered.Contains(wanted) ? wanted : ordered[Draw(source, ordered.Length)];
        var hands = new List<SeatHand>(ordered.Length);
        var next = 0;
        foreach (var seat in ordered)
        {
            hands.Add(new SeatHand(seat, CardSet.Of(deck.AsSpan(next, HandSize))));
            next += HandSize;
        }

        return new Deal(hands, first);
    }

    // A source that answers outside its bound is broken; a deal made from it would not be fair. Fail closed.
    private static int Draw(IShuffleSource source, int exclusiveUpperBound)
    {
        var value = source.NextBelow(exclusiveUpperBound);
        return value >= 0 && value < exclusiveUpperBound
            ? value
            : throw new InvalidOperationException($"The shuffle source answered {value} for a bound of {exclusiveUpperBound}.");
    }
}
