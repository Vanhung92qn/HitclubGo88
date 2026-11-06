namespace Games.XiDach;

/// <summary>
/// What an admin's set result asks of one round (docs/THIET-KE-XI-HOANG-GIA.md §18.2, the owner's Q22): the dealer's hand at the end of its
/// turn — a Xì Bàng, a Xì Dách, a Ngũ Linh, a bust ("quắc"), or a plain hand of 15 to 21 — and whether its first two cards are one rank
/// ("Cái Đôi"). A Xì Bàng is always a pair and a Xì Dách never one; a plain hand of 21 has three or four cards (two would be a Xì Dách).
/// </summary>
public sealed record DealerTarget
{
    /// <summary>The least plain hand a target names: the dealer's age (a dealer under it never stops).</summary>
    public const int LeastPoints = Hand.DealerAge;

    /// <summary>The most a plain hand counts.</summary>
    public const int MostPoints = Hand.Best;

    private DealerTarget(HandKind kind, int? points, bool pair)
    {
        Kind = kind;
        Points = points;
        Pair = pair;
    }

    /// <summary>The dealer's hand at the end of its turn: <see cref="HandKind.Point"/>, <see cref="HandKind.Busted"/>, <see cref="HandKind.FiveCards"/>, or a natural.</summary>
    public HandKind Kind { get; }

    /// <summary>A plain hand's total, 15 to 21; none for the other kinds.</summary>
    public int? Points { get; }

    /// <summary>The dealer's first two cards are one rank: what the "Cái Đôi" bets are paid on.</summary>
    public bool Pair { get; }

    /// <summary>A Xì Bàng or a Xì Dách: decided by the deal alone — the dealer then has no turn.</summary>
    public bool IsNatural => Kind is HandKind.Blackjack or HandKind.DoubleAces;

    /// <summary>The target <paramref name="kind"/>, <paramref name="points"/> and <paramref name="pair"/> name; anything else the rules do not allow throws.</summary>
    public static DealerTarget Of(HandKind kind, int? points, bool pair)
    {
        var allowed = kind switch
        {
            HandKind.Point => points is >= LeastPoints and <= MostPoints,
            HandKind.Busted or HandKind.FiveCards => points is null,
            HandKind.Blackjack => points is null && !pair,
            HandKind.DoubleAces => points is null && pair,

            // A dealer stops drawing above 16, so it never reaches 28: "quắc nặng" is no target.
            _ => false,
        };

        return allowed
            ? new DealerTarget(kind, points, pair)
            : throw new ArgumentException($"A dealer target is a plain hand of {LeastPoints} to {MostPoints}, a bust, a Ngũ Linh, a Xì Dách (no pair) or a Xì Bàng (a pair) — not {kind}, {points?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "no points"}, pair {pair}.");
    }

    /// <summary>Whether <paramref name="dealerCards"/> — the dealer's whole hand at the end of its turn — is what this target asks.</summary>
    public bool IsMetBy(IReadOnlyList<Card> dealerCards)
    {
        ArgumentNullException.ThrowIfNull(dealerCards);
        var hand = Hand.Of(dealerCards);
        if (Showdown.IsPair(dealerCards) != Pair)
        {
            return false;
        }

        return Kind switch
        {
            HandKind.Point => hand.Kind == HandKind.Point && hand.Total == Points,
            HandKind.Busted => hand.IsBusted,
            _ => hand.Kind == Kind,
        };
    }

    public override string ToString() => Kind == HandKind.Point ? $"{Points} points, pair {Pair}" : $"{Kind}, pair {Pair}";
}
