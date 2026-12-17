namespace Games.CaoRua;

/// <summary>
/// What a hand of three cards is worth (docs/cong/go88/HOP-DONG-CAO-RUA.md §3, §4.2): three faces — "Ba Tây", any three of J, Q, K
/// whatever their suits — above everything; otherwise the cards' points summed, the units alone kept (19 is 9, 30 is 0). Two hands
/// of one rank tie: no suit and no card breaks it (a tie is settled by drawing, <see cref="RoundOutcome"/>).
/// </summary>
public readonly record struct HandScore : IComparable<HandScore>
{
    /// <summary>What the client computes for three faces, and what <c>tp</c> of 1502 says for them (getTotalScore :1091-1093).</summary>
    public const int ThreeFacesOnTheWire = 999;

    /// <summary>The rank of three faces: above 9, the best points.</summary>
    public const int ThreeFacesRank = 10;

    private HandScore(int points, bool threeFaces)
    {
        Points = points;
        IsThreeFaces = threeFaces;
    }

    /// <summary>0 to 9: the cards' points summed, the units alone. 0 for three faces, which no client draws as points.</summary>
    public int Points { get; }

    /// <summary>Three faces: "Ba Tây".</summary>
    public bool IsThreeFaces { get; }

    /// <summary>0 to 10: the points, or <see cref="ThreeFacesRank"/>. A higher rank beats a lower; an equal one ties.</summary>
    public int Rank => IsThreeFaces ? ThreeFacesRank : Points;

    /// <summary>What the client's getTotalScore gives for the hand: <see cref="ThreeFacesOnTheWire"/> or the points.</summary>
    public int WireValue => IsThreeFaces ? ThreeFacesOnTheWire : Points;

    public static HandScore Of(IReadOnlyList<Card> hand)
    {
        ArgumentNullException.ThrowIfNull(hand);
        if (hand.Count != Deal.HandSize)
        {
            throw new ArgumentException($"A hand is {Deal.HandSize} cards, not {hand.Count}.", nameof(hand));
        }

        var points = 0;
        var faces = 0;
        foreach (var card in hand)
        {
            points += card.Points;
            faces += card.IsFaceCard ? 1 : 0;
        }

        return faces == Deal.HandSize ? new HandScore(0, threeFaces: true) : new HandScore(points % 10, threeFaces: false);
    }

    public static bool operator <(HandScore left, HandScore right) => left.Rank < right.Rank;

    public static bool operator >(HandScore left, HandScore right) => left.Rank > right.Rank;

    public static bool operator <=(HandScore left, HandScore right) => left.Rank <= right.Rank;

    public static bool operator >=(HandScore left, HandScore right) => left.Rank >= right.Rank;

    public int CompareTo(HandScore other) => Rank.CompareTo(other.Rank);

    public override string ToString() =>
        IsThreeFaces ? "Ba Tây" : Points.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
