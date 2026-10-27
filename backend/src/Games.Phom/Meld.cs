using System.Collections.Immutable;

namespace Games.Phom;

/// <summary>The two shapes of a phỏm.</summary>
public enum MeldKind
{
    /// <summary>Three or four cards of one face ("bộ ba", "bộ bốn").</summary>
    Set = 1,

    /// <summary>Three or more cards of one suit whose faces follow each other ("sảnh"): A-2-3 is one, Q-K-A is not.</summary>
    Run = 2,
}

/// <summary>
/// A phỏm: a <see cref="MeldKind.Set"/> or a <see cref="MeldKind.Run"/> — the only shapes of the owner's rules
/// (2026-10-26). The ace is low: it starts a run and never follows the king, and a run never goes around. A meld is a
/// value; <see cref="Classify"/> is the one way to get one.
/// </summary>
public sealed record Meld
{
    /// <summary>The fewest cards a meld has.</summary>
    public const int MinimumSize = 3;

    /// <summary>A set has four cards at the most: the four suits of its face.</summary>
    public const int LargestSet = Card.SuitCount;

    private Meld(MeldKind kind, CardSet cards) => (Kind, Cards) = (kind, cards);

    public MeldKind Kind { get; }

    /// <summary>Its cards; a run's are also its order from the lowest face up.</summary>
    public CardSet Cards { get; }

    /// <summary>The meld these cards make, or null when they make none.</summary>
    public static Meld? Classify(CardSet cards)
    {
        var count = cards.Count;
        if (count < MinimumSize)
        {
            return null;
        }

        var lowest = cards.Lowest;
        if (count <= LargestSet && cards.CountOfFace(lowest.Face) == count)
        {
            return new Meld(MeldKind.Set, cards);
        }

        var highest = cards.Highest;
        if (highest.Face - lowest.Face + 1 != count)
        {
            return null;
        }

        foreach (var card in cards)
        {
            if (card.Suit != lowest.Suit)
            {
                return null;
            }
        }

        return new Meld(MeldKind.Run, cards);
    }

    /// <summary>
    /// This meld with one more card ("gửi"), or null when the card does not fit: a set of three takes the fourth card of
    /// its face; a run takes the card of its suit just below its lowest face or just above its highest.
    /// </summary>
    public Meld? Extend(Card card)
    {
        if (Cards.Contains(card))
        {
            return null;
        }

        var lowest = Cards.Lowest;
        if (Kind == MeldKind.Set)
        {
            return card.Face == lowest.Face && Cards.Count < LargestSet ? new Meld(MeldKind.Set, Cards.With(card)) : null;
        }

        var fits = card.Suit == lowest.Suit && (card.Face == lowest.Face - 1 || card.Face == Cards.Highest.Face + 1);
        return fits ? new Meld(MeldKind.Run, Cards.With(card)) : null;
    }

    /// <summary>
    /// Every meld that can be made of cards of <paramref name="hand"/>: each set of three and four of a face, and each run
    /// of three or more inside a row of one suit. A card may be in many of them; an arrangement picks melds that share
    /// none (<see cref="Melds"/>).
    /// </summary>
    public static ImmutableArray<Meld> AllIn(CardSet hand)
    {
        var melds = ImmutableArray.CreateBuilder<Meld>();
        for (var face = Card.AceFace; face <= Card.KingFace; face++)
        {
            var ofFace = hand.Intersect(CardSet.AllOfFace(face));
            if (ofFace.Count < MinimumSize)
            {
                continue;
            }

            if (ofFace.Count == LargestSet)
            {
                melds.Add(new Meld(MeldKind.Set, ofFace));
                foreach (var left in ofFace)
                {
                    melds.Add(new Meld(MeldKind.Set, ofFace.Without(left)));
                }
            }
            else
            {
                melds.Add(new Meld(MeldKind.Set, ofFace));
            }
        }

        for (var suit = Suit.Spades; suit <= Suit.Hearts; suit++)
        {
            for (var low = Card.AceFace; low <= Card.KingFace - MinimumSize + 1; low++)
            {
                var run = CardSet.Empty;
                for (var face = low; face <= Card.KingFace && hand.Contains(Card.Of(face, suit)); face++)
                {
                    run = run.With(Card.Of(face, suit));
                    if (run.Count >= MinimumSize)
                    {
                        melds.Add(new Meld(MeldKind.Run, run));
                    }
                }
            }
        }

        return melds.ToImmutable();
    }

    public override string ToString() => $"{Kind} {Cards}";
}
