using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Games.MauBinh;

/// <summary>Where the shuffle's choices come from: injected, so the rules hold no randomness of their own and tests can fix a deal.</summary>
public interface IRandomSource
{
    /// <summary>A whole number from 0 up to, not including, <paramref name="exclusiveUpperBound"/>, each equally likely.</summary>
    int NextBelow(int exclusiveUpperBound);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator, which draws by rejection
/// so every value is exactly as likely as any other.
/// </summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveUpperBound) => RandomNumberGenerator.GetInt32(exclusiveUpperBound);
}

/// <summary>A seat and its thirteen cards, in the order they were dealt — the order the <c>600</c> sends them in.</summary>
public readonly record struct SeatHand(int Seat, ImmutableArray<Card> Cards);

/// <summary>Thirteen cards for each of two to four seats.</summary>
public sealed class Deal
{
    public const int HandSize = Arrangement.Size;

    public Deal(IEnumerable<SeatHand> hands)
    {
        ArgumentNullException.ThrowIfNull(hands);
        Hands = [.. hands.OrderBy(h => h.Seat)];
        if (Hands.Length is < Settlement.MinimumPlayers or > Settlement.MaximumPlayers)
        {
            throw new ArgumentException($"A round has {Settlement.MinimumPlayers} to {Settlement.MaximumPlayers} players, not {Hands.Length}.", nameof(hands));
        }

        var dealt = new HashSet<Card>();
        for (var i = 0; i < Hands.Length; i++)
        {
            var (seat, cards) = Hands[i];
            if (seat < 0 || (i > 0 && seat == Hands[i - 1].Seat))
            {
                throw new ArgumentException($"Seat {seat} is negative or given twice.", nameof(hands));
            }

            if (cards.Length != HandSize)
            {
                throw new ArgumentException($"Seat {seat} holds {cards.Length} cards, not {HandSize}.", nameof(hands));
            }

            foreach (var card in cards)
            {
                if (!dealt.Add(card))
                {
                    throw new ArgumentException($"{card} is dealt twice.", nameof(hands));
                }
            }
        }
    }

    /// <summary>By ascending seat.</summary>
    public ImmutableArray<SeatHand> Hands { get; }

    /// <summary>
    /// Shuffles the 52 cards (Fisher–Yates: every order equally likely when the source is uniform) and gives the first
    /// thirteen to the lowest seat, the next thirteen to the next and so on, each in the order shuffled — the owner chose
    /// that the server lays nothing out for the player (2026-10-27, L6). The source is asked 51 times (bounds 52 down to 2).
    /// </summary>
    public static Deal Shuffle(IReadOnlyCollection<int> seats, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(seats);
        ArgumentNullException.ThrowIfNull(source);
        if (seats.Count is < Settlement.MinimumPlayers or > Settlement.MaximumPlayers)
        {
            throw new ArgumentException($"A round has {Settlement.MinimumPlayers} to {Settlement.MaximumPlayers} players, not {seats.Count}.", nameof(seats));
        }

        var deck = new Card[Card.DeckSize];
        for (var code = 0; code < deck.Length; code++)
        {
            deck[code] = new Card(code);
        }

        for (var last = deck.Length - 1; last > 0; last--)
        {
            var bound = last + 1;
            var chosen = source.NextBelow(bound);
            if (chosen < 0 || chosen >= bound)
            {
                // A source that answers outside its bound is broken; a deal made from it would not be fair. Fail closed.
                throw new InvalidOperationException($"The shuffle source answered {chosen} for a bound of {bound}.");
            }

            (deck[last], deck[chosen]) = (deck[chosen], deck[last]);
        }

        return new Deal(seats.Order().Select((seat, index) => new SeatHand(seat, [.. deck.AsSpan(index * HandSize, HandSize)])));
    }
}
