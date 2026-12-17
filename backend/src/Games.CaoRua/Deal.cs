using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Games.CaoRua;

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

/// <summary>A seat of the round and its three cards, in the order they were dealt.</summary>
public readonly record struct SeatHand(int Seat, ImmutableArray<Card> Cards);

/// <summary>
/// A deal (docs/cong/go88/HOP-DONG-CAO-RUA.md §4.1): three cards to each of two to nine seats, by ascending seat — the deal's
/// order, which no seat leads — and the rest of the deck, the STOCK, in the order a tie draws from it. The hands and the stock
/// are the 52 cards, each once: the deal alone decides the round (<see cref="RoundOutcome.Of"/>).
/// </summary>
public sealed class Deal
{
    public const int HandSize = 3;

    public const int MinimumPlayers = 2;

    public const int MaximumPlayers = 9;

    /// <param name="hands">Every seat of the round, each once; any order (the deal's is ascending seats).</param>
    /// <param name="stock">The rest of the deck, in the order it is drawn.</param>
    public Deal(IEnumerable<SeatHand> hands, IEnumerable<Card> stock)
    {
        ArgumentNullException.ThrowIfNull(hands);
        ArgumentNullException.ThrowIfNull(stock);
        Hands = [.. hands.OrderBy(hand => hand.Seat)];
        Stock = [.. stock];
        if (Hands.Length is < MinimumPlayers or > MaximumPlayers)
        {
            throw new ArgumentException($"A round has {MinimumPlayers} to {MaximumPlayers} players, not {Hands.Length}.", nameof(hands));
        }

        var seen = new bool[Card.DeckSize];
        for (var i = 0; i < Hands.Length; i++)
        {
            var (seat, cards) = Hands[i];
            if (seat < 0 || (i > 0 && seat == Hands[i - 1].Seat))
            {
                throw new ArgumentException($"Seat {seat} is negative or given twice.", nameof(hands));
            }

            if (cards.IsDefault || cards.Length != HandSize)
            {
                throw new ArgumentException($"Seat {seat} holds {(cards.IsDefault ? 0 : cards.Length)} cards, not {HandSize}.", nameof(hands));
            }

            foreach (var card in cards)
            {
                Mark(seen, card, nameof(hands));
            }
        }

        foreach (var card in Stock)
        {
            Mark(seen, card, nameof(stock));
        }

        if (Hands.Length * HandSize + Stock.Length != Card.DeckSize)
        {
            throw new ArgumentException($"The hands and the stock are {(Hands.Length * HandSize) + Stock.Length} cards, not the deck's {Card.DeckSize}.", nameof(stock));
        }
    }

    /// <summary>Every seat of the round, by ascending seat: the deal's order.</summary>
    public ImmutableArray<SeatHand> Hands { get; }

    /// <summary>The cards not dealt, in the order a tie draws them.</summary>
    public ImmutableArray<Card> Stock { get; }

    public ImmutableArray<Card> HandOf(int seat)
    {
        foreach (var hand in Hands)
        {
            if (hand.Seat == seat)
            {
                return hand.Cards;
            }
        }

        throw new ArgumentException($"Seat {seat} is not in the round.", nameof(seat));
    }

    public bool Has(int seat)
    {
        foreach (var hand in Hands)
        {
            if (hand.Seat == seat)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Shuffles a deck — 51 choices drawn from <paramref name="source"/> — and deals it in the deal's order: the k-th seat by
    /// ascending seat (from 0) takes cards 3k, 3k + 1, 3k + 2; the rest is the stock, in the shuffled order.
    /// </summary>
    public static Deal Shuffle(IReadOnlyCollection<int> seats, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(seats);
        ArgumentNullException.ThrowIfNull(source);
        if (seats.Count is < MinimumPlayers or > MaximumPlayers)
        {
            throw new ArgumentException($"A round has {MinimumPlayers} to {MaximumPlayers} players, not {seats.Count}.", nameof(seats));
        }

        var deck = new Card[Card.DeckSize];
        for (var code = 0; code < deck.Length; code++)
        {
            deck[code] = new Card(code);
        }

        Mix(deck, source);
        var ordered = seats.Order().ToArray();
        var hands = new SeatHand[ordered.Length];
        for (var k = 0; k < ordered.Length; k++)
        {
            hands[k] = new SeatHand(ordered[k], [.. deck.AsSpan(k * HandSize, HandSize)]);
        }

        return new Deal(hands, deck.AsSpan(ordered.Length * HandSize).ToArray());
    }

    /// <summary>
    /// A deal of chosen hands — the admin's set hand, a steered deal — whose stock is the rest of the deck shuffled from
    /// <paramref name="source"/>: a tie among the chosen hands draws from cards nobody chose.
    /// </summary>
    public static Deal WithHands(IEnumerable<SeatHand> hands, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(hands);
        ArgumentNullException.ThrowIfNull(source);
        var chosen = hands.ToArray();
        var taken = new bool[Card.DeckSize];
        foreach (var hand in chosen)
        {
            foreach (var card in hand.Cards.IsDefault ? [] : hand.Cards)
            {
                taken[card.Code] = true;
            }
        }

        var rest = Enumerable.Range(0, Card.DeckSize).Where(code => !taken[code]).Select(code => new Card(code)).ToArray();
        Mix(rest, source);
        return new Deal(chosen, rest);
    }

    /// <summary>
    /// A deal in which the seat of <paramref name="chosen"/> holds its three cards, and everything else is drawn from
    /// <paramref name="source"/> as <see cref="Shuffle"/> draws a deal: the three cards in a shuffled order (2 choices); the rest of
    /// the deck shuffled (48 choices) and dealt to the other seats in the deal's order, so that the k-th other seat by ascending
    /// seat (from 0) takes cards 3k, 3k + 1 and 3k + 2 of it; what is left is the stock, in that order. This is the admin's named
    /// hand BUILT for its seat (contract §16 R8), for a hand too rare for drawn deals to find: a given seat is dealt J♥ Q♥ K♥ once
    /// in 22,100 deals.
    /// </summary>
    /// <param name="seats">Every seat of the round, the chosen one among them.</param>
    public static Deal Around(IReadOnlyCollection<int> seats, SeatHand chosen, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(seats);
        ArgumentNullException.ThrowIfNull(source);
        if (seats.Count is < MinimumPlayers or > MaximumPlayers)
        {
            throw new ArgumentException($"A round has {MinimumPlayers} to {MaximumPlayers} players, not {seats.Count}.", nameof(seats));
        }

        if (seats.Distinct().Count() != seats.Count)
        {
            throw new ArgumentException("A seat is given twice.", nameof(seats));
        }

        if (!seats.Contains(chosen.Seat))
        {
            throw new ArgumentException($"Seat {chosen.Seat} is not in the round.", nameof(chosen));
        }

        if (chosen.Cards.IsDefault || chosen.Cards.Length != HandSize)
        {
            throw new ArgumentException($"Seat {chosen.Seat} holds {(chosen.Cards.IsDefault ? 0 : chosen.Cards.Length)} cards, not {HandSize}.", nameof(chosen));
        }

        var own = chosen.Cards.ToArray();
        Mix(own, source);
        var taken = new bool[Card.DeckSize];
        foreach (var card in own)
        {
            taken[card.Code] = true;
        }

        var rest = Enumerable.Range(0, Card.DeckSize).Where(code => !taken[code]).Select(code => new Card(code)).ToArray();
        Mix(rest, source);
        var others = seats.Where(seat => seat != chosen.Seat).Order().ToArray();
        var hands = new SeatHand[others.Length + 1];
        hands[0] = new SeatHand(chosen.Seat, [.. own]);
        for (var k = 0; k < others.Length; k++)
        {
            hands[k + 1] = new SeatHand(others[k], [.. rest.AsSpan(k * HandSize, HandSize)]);
        }

        // The constructor holds the rest: a card given twice, a seat given twice, a deck not whole.
        return new Deal(hands, rest.AsSpan(others.Length * HandSize).ToArray());
    }

    private static void Mix(Card[] cards, IShuffleSource source)
    {
        for (var last = cards.Length - 1; last > 0; last--)
        {
            var chosen = Draw(source, last + 1);
            (cards[last], cards[chosen]) = (cards[chosen], cards[last]);
        }
    }

    private static void Mark(bool[] seen, Card card, string parameter)
    {
        if (seen[card.Code])
        {
            throw new ArgumentException($"{card} is dealt twice.", parameter);
        }

        seen[card.Code] = true;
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
