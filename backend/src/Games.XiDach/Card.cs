namespace Games.XiDach;

/// <summary>
/// One card of the deck, by the client's index: <c>suit × 13 + (rank − 1)</c> — hearts 0, diamonds 1, clubs 2, spades 3; ace 1 …
/// king 13. That is the order of the client's <c>CARDS_CODE</c> (Config3966.ts:393) and of its card skins (<c>card_00</c> = heart ace …
/// <c>card_51</c> = spade king, <c>card_52</c> = the back; anim_nanbai.json) — docs/lich-su/HOP-DONG-XI-HOANG-GIA.md §2. An invalid card cannot
/// exist.
/// </summary>
public readonly record struct Card
{
    /// <summary>The cards of the deck.</summary>
    public const int Count = 52;

    /// <summary>Ranks in a suit.</summary>
    public const int RanksPerSuit = 13;

    /// <summary>The rank letters of a code, ace to king — <c>M</c> is the ten (CARDS_CODE).</summary>
    private const string RankLetters = "A23456789MJQK";

    /// <summary>The suit letters of a code: <c>C</c> hearts, <c>R</c> diamonds, <c>H</c> clubs, <c>B</c> spades (CARDS_CODE against the skins).</summary>
    private const string SuitLetters = "CRHB";

    public Card(int index)
    {
        Index = index is >= 0 and < Count
            ? index
            : throw new ArgumentOutOfRangeException(nameof(index), index, "A card is numbered 0 to 51.");
    }

    /// <summary>The client's index: what <c>CARDS_CODE.indexOf(code)</c> gives and its skin's number.</summary>
    public int Index { get; }

    /// <summary>Ace 1, two 2 … ten 10, jack 11, queen 12, king 13.</summary>
    public int Rank => (Index % RanksPerSuit) + 1;

    /// <summary>Hearts 0, diamonds 1, clubs 2, spades 3.</summary>
    public int Suit => Index / RanksPerSuit;

    public bool IsAce => Rank == 1;

    /// <summary>Ten, jack, queen or king: each counts 10, and an ace with one of them is a Xì Dách.</summary>
    public bool IsTenValued => Rank >= 10;

    /// <summary>What the card counts when it is not an ace: 2 to 10 its face, a jack, queen or king 10 (the rules image).</summary>
    public int FacePoints => IsAce
        ? throw new InvalidOperationException("An ace counts by the hand it is in (Hand).")
        : Math.Min(Rank, 10);

    /// <summary>The two letters the wire carries: rank then suit, e.g. <c>"AC"</c>, <c>"MR"</c>, <c>"KB"</c> (CARDS_CODE).</summary>
    public string Code => string.Concat(RankLetters[Rank - 1], SuitLetters[Suit]);

    public static Card Of(int rank, int suit)
    {
        if (rank is < 1 or > RanksPerSuit)
        {
            throw new ArgumentOutOfRangeException(nameof(rank), rank, "A rank is 1 (ace) to 13 (king).");
        }

        if (suit is < 0 or > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(suit), suit, "A suit is 0 to 3.");
        }

        return new Card((suit * RanksPerSuit) + rank - 1);
    }

    /// <summary>The card a wire code names; false for anything else (the client has no hidden-card code: §2 of the contract).</summary>
    public static bool TryParse(string? code, out Card card)
    {
        card = default;
        if (code is not { Length: 2 })
        {
            return false;
        }

        var rank = RankLetters.IndexOf(code[0], StringComparison.Ordinal);
        var suit = SuitLetters.IndexOf(code[1], StringComparison.Ordinal);
        if (rank < 0 || suit < 0)
        {
            return false;
        }

        card = Of(rank + 1, suit);
        return true;
    }

    public static Card Parse(string code) =>
        TryParse(code, out var card) ? card : throw new FormatException($"'{code}' is not a card code.");

    public override string ToString() => Code;
}
