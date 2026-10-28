namespace Games.RongHo;

/// <summary>
/// A card's suit. The value is the suit's index in the client's card code (RHViewController.ts:1597-1605 maps "s", "c",
/// "d", "h" to 0..3), and the client draws suit 0..3 as Bích, Tép, Rô, Cơ (MauBinh_CardLib.ts:46-69).
/// </summary>
public enum Suit
{
    /// <summary>Bích, black.</summary>
    Spades = 0,

    /// <summary>Tép (chuồn), black.</summary>
    Clubs = 1,

    /// <summary>Rô, red.</summary>
    Diamonds = 2,

    /// <summary>Cơ, red.</summary>
    Hearts = 3,
}

/// <summary>
/// One card. <see cref="Rank"/> is 1 (ace, the LOWEST in Rồng Hổ) to 13 (king, the highest); the suit never decides who
/// wins, only the colour gates (docs/THIET-KE-RONG-HO.md §3). An undefined card cannot exist.
/// </summary>
public readonly record struct Card
{
    /// <summary>The client's rank letters, by rank − 1 (RHViewController.ts:1600).</summary>
    private const string RankLetters = "a23456789tjqk";

    /// <summary>The client's suit letters, by suit (RHViewController.ts:1602).</summary>
    private const string SuitLetters = "scdh";

    public const int Ranks = 13;

    public const int Suits = 4;

    /// <summary>The cards of one deck: 52.</summary>
    public const int Kinds = Ranks * Suits;

    public Card(int rank, Suit suit)
    {
        Rank = rank is >= 1 and <= Ranks ? rank : throw new ArgumentOutOfRangeException(nameof(rank), rank, "A rank is 1 (ace) to 13 (king).");
        Suit = Enum.IsDefined(suit) ? suit : throw new ArgumentOutOfRangeException(nameof(suit), suit, "A suit is 0 to 3.");
    }

    public int Rank { get; }

    public Suit Suit { get; }

    /// <summary>Bích and Tép are black; Rô and Cơ are red (RHAnim.ts:274, 309 tests "B" and "T").</summary>
    public bool IsBlack => Suit is Suit.Spades or Suit.Clubs;

    /// <summary>The card's index among the 52 kinds, rank-major: 4 × (rank − 1) + suit — the client's own card code.</summary>
    public int Kind => (4 * (Rank - 1)) + (int)Suit;

    /// <summary>The card as the client reads it: the rank letter then the suit letter, e.g. "as", "tc", "kh".</summary>
    public string Wire() => string.Concat(RankLetters[Rank - 1], SuitLetters[(int)Suit]);

    /// <summary>The card of index <paramref name="kind"/> among the 52 (see <see cref="Kind"/>).</summary>
    public static Card OfKind(int kind) =>
        kind is >= 0 and < Kinds
            ? new Card((kind / 4) + 1, (Suit)(kind % 4))
            : throw new ArgumentOutOfRangeException(nameof(kind), kind, "A card kind is 0 to 51.");

    /// <summary>The card a wire string names; throws on anything else.</summary>
    public static Card FromWire(string wire)
    {
        ArgumentNullException.ThrowIfNull(wire);
        var rank = wire.Length == 2 ? RankLetters.IndexOf(wire[0], StringComparison.Ordinal) : -1;
        var suit = wire.Length == 2 ? SuitLetters.IndexOf(wire[1], StringComparison.Ordinal) : -1;
        return rank >= 0 && suit >= 0
            ? new Card(rank + 1, (Suit)suit)
            : throw new ArgumentException($"'{wire}' is not a card: a rank letter of \"{RankLetters}\" then a suit letter of \"{SuitLetters}\".", nameof(wire));
    }

    public override string ToString() => Wire();
}
