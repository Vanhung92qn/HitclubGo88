using System.Collections.Immutable;

namespace Games.Poker.Aof;

/// <summary>
/// The cards of a hand, drawn when they are needed and not before (docs/THIET-KE-POKER-AOF.md §3): the holes at the deal; the board
/// once the hand closes with a showdown, from the cards no hole holds. Each draw is a partial Fisher–Yates over the deck left, so every
/// order is as likely as any other; the source is injected (the server's cryptographic one, a test's scripted one).
/// </summary>
public static class AofDeck
{
    /// <summary>Two cards to each seat, in ascending seat order, the first drawn first.</summary>
    public static ImmutableSortedDictionary<int, Hole> Holes(IReadOnlyCollection<int> seats, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(seats);
        var ordered = seats.Order().ToArray();
        if (ordered.Length is < Deal.MinimumPlayers or > Deal.MaximumPlayers || ordered.Distinct().Count() != ordered.Length)
        {
            throw new ArgumentException($"A hand deals {Deal.MinimumPlayers} to {Deal.MaximumPlayers} different seats.", nameof(seats));
        }

        var drawn = Draw([], ordered.Length * Deal.HoleSize, source);
        return ordered.Select((seat, i) => (seat, Hole: new Hole(drawn[2 * i], drawn[(2 * i) + 1])))
            .ToImmutableSortedDictionary(p => p.seat, p => p.Hole);
    }

    /// <summary>The five cards of the board, flop first, from the cards none of <paramref name="holes"/> holds.</summary>
    public static ImmutableArray<Card> Board(IEnumerable<Hole> holes, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(holes);
        return [.. Draw([.. holes.SelectMany(h => h.Cards)], Deal.BoardSize, source)];
    }

    private static Card[] Draw(IReadOnlyCollection<Card> dead, int count, IShuffleSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var deck = Enumerable.Range(0, Card.DeckSize).Where(code => !dead.Any(c => c.Code == code)).ToArray();
        if (count > deck.Length)
        {
            throw new ArgumentException($"{count} cards are more than the {deck.Length} left.", nameof(count));
        }

        for (var i = 0; i < count; i++)
        {
            var pick = i + source.NextBelow(deck.Length - i);
            (deck[i], deck[pick]) = (deck[pick], deck[i]);
        }

        return [.. deck.Take(count).Select(code => new Card(code))];
    }
}
