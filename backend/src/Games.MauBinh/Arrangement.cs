using System.Collections.Immutable;

namespace Games.MauBinh;

/// <summary>
/// Thirteen cards laid out in three rows, in wire order — the <c>cs</c> of <c>603</c>, <c>605</c>, <c>606</c> and
/// <c>602</c>: <c>[0..4]</c> the "Chi 1" row, <c>[5..9]</c> the middle, <c>[10..12]</c> the three-card row. The client
/// builds that order from its rows reversed (BV:2068-2084, 3680-3691) and lays a received one out the same way
/// (BV:579-591, 893-907).
/// </summary>
public sealed class Arrangement
{
    public const int Size = 13;

    public const int FiveRowSize = 5;

    public const int ThreeRowSize = 3;

    private Arrangement(ImmutableArray<Card> cards)
    {
        Cards = cards;
        Back = cards[..FiveRowSize];
        Middle = cards[FiveRowSize..(2 * FiveRowSize)];
        Front = cards[(2 * FiveRowSize)..];
    }

    /// <summary>In wire order.</summary>
    public ImmutableArray<Card> Cards { get; }

    public ImmutableArray<Card> Back { get; }

    public ImmutableArray<Card> Middle { get; }

    public ImmutableArray<Card> Front { get; }

    public IEnumerable<int> Codes => Cards.Select(c => c.Code);

    /// <summary>
    /// "Binh Lủng" — the rows out of order — exactly as the client decides it while the player arranges (updateTextBinh,
    /// BV:2954): sound when the middle is not below the three-card row (sosanhChi2vsChi1) and the "Chi 1" row is not
    /// below the middle (sosanhChi3vsChi2), both by the client's own comparisons, quirks and all. A server that judged it
    /// any other way would pay as fouled a hand the screen called sound, or the other way round.
    /// </summary>
    public bool IsFouled
    {
        get
        {
            var front = ClientRules.Keys(Front);
            var middle = ClientRules.Keys(Middle);
            var back = ClientRules.Keys(Back);
            return !(ClientRules.CompareFiveWithThree(middle, front) >= 0 && ClientRules.CompareFive(back, middle) >= 0);
        }
    }

    public ImmutableArray<Card> Row(RowPosition position) => position switch
    {
        RowPosition.Back => Back,
        RowPosition.Middle => Middle,
        RowPosition.Front => Front,
        _ => throw new ArgumentOutOfRangeException(nameof(position), position, "Unknown row."),
    };

    /// <summary>Thirteen distinct cards in wire order.</summary>
    public static Arrangement Of(IEnumerable<Card> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var all = cards.ToImmutableArray();
        if (all.Length != Size)
        {
            throw new ArgumentException($"An arrangement is {Size} cards, not {all.Length}.", nameof(cards));
        }

        if (all.Distinct().Count() != Size)
        {
            throw new ArgumentException("An arrangement holds a card twice.", nameof(cards));
        }

        return new Arrangement(all);
    }

    /// <summary>
    /// The arrangement a player sent, when it is exactly the hand dealt to them in some order; otherwise none. Never
    /// trusts the client: a code out of range, a card twice, a card not dealt to this seat or one missing is refused.
    /// </summary>
    public static Arrangement? Parse(IReadOnlyList<int>? codes, IReadOnlyCollection<Card> hand)
    {
        ArgumentNullException.ThrowIfNull(hand);
        if (codes is null || codes.Count != Size || hand.Count != Size)
        {
            return null;
        }

        var cards = new Card[Size];
        var seen = new HashSet<Card>();
        var dealt = hand.ToHashSet();
        for (var i = 0; i < Size; i++)
        {
            if (codes[i] is < 0 or >= Card.DeckSize)
            {
                return null;
            }

            var card = new Card(codes[i]);
            if (!dealt.Contains(card) || !seen.Add(card))
            {
                return null;
            }

            cards[i] = card;
        }

        return new Arrangement([.. cards]);
    }

    public override string ToString() => $"{string.Join(' ', Back)} | {string.Join(' ', Middle)} | {string.Join(' ', Front)}";
}
