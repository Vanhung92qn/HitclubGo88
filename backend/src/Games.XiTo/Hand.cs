using System.Collections.Immutable;

namespace Games.XiTo;

/// <summary>
/// What cards make, weakest first — the rule sheet's "KHÁI NIỆM VỀ QUÂN BÀI VÀ TỔ HỢP BÀI" (lc_xito.png), in the order of the
/// client's <c>rankToText</c> (AloneXitoFullScreenGameView.ts:162-166), whose numbers travel as <c>rh</c>: a full house
/// above a flush, as the sheet and the client both rank them — though a flush is the rarer of the two in 32 cards.
/// </summary>
public enum HandKind : byte
{
    /// <summary>"Mậu thầu": none of the below.</summary>
    HighCard = 0,

    /// <summary>"Đôi".</summary>
    Pair = 1,

    /// <summary>"Thú": two pairs.</summary>
    TwoPair = 2,

    /// <summary>"Xám": three of a face.</summary>
    Triple = 3,

    /// <summary>"Sảnh": five faces in a row, not of one suit — 7-8-9-10-J the lowest, 10-J-Q-K-A the highest; the ace ends a run, it never starts one.</summary>
    Straight = 4,

    /// <summary>"Thùng": five of one suit, not in a row.</summary>
    Flush = 5,

    /// <summary>"Cù lũ": three of a face and a pair.</summary>
    FullHouse = 6,

    /// <summary>"Tứ quý": four of a face.</summary>
    FourOfAKind = 7,

    /// <summary>"Thùng phá sảnh": five in a row of one suit. Its highest, 10-J-Q-K-A ("Sảnh Rồng"), is labelled apart (<see cref="Hand.RoyalLabel"/>).</summary>
    StraightFlush = 8,
}

/// <summary>
/// A seat's five cards, judged (decided by the owner, docs/THIET-KE-XI-TO.md §3 X3–X5). Two hands compare by kind; within a
/// kind by the faces in the order they matter — the bigger group first (four, three, the higher pair, the lower pair), the
/// higher face first within it, the odd cards from the highest down; a run by its highest card. Faces equal all along,
/// the suit of the card that matters most decides ("Chỉ sử dụng phần chất để so sánh khi mà phần số … là giống nhau"):
/// two hands of one deck never hold that card both, so two hands are never equal and every pot has exactly one winner.
/// </summary>
public sealed class Hand
{
    public const int Size = 5;

    /// <summary>The client's number for 10-J-Q-K-A of one suit, "TPS Thượng" (AloneXitoFullScreenGameView.ts:164).</summary>
    public const int RoyalLabel = 9;

    /// <param name="cards">Five different cards, in the order they were dealt.</param>
    public Hand(IReadOnlyList<Card> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (cards.Count != Size || cards.Distinct().Count() != Size)
        {
            throw new ArgumentException("A hand is five different cards.", nameof(cards));
        }

        Cards = [.. cards];
        (Kind, Ordered, Key) = Ranking.Judge(Cards, withRuns: true);
    }

    /// <summary>How hands compare: by <see cref="Key"/>.</summary>
    public static IComparer<Hand> Strength { get; } = Comparer<Hand>.Create((left, right) => left.Key.CompareTo(right.Key));

    /// <summary>The cards in the order they were dealt.</summary>
    public ImmutableArray<Card> Cards { get; }

    public HandKind Kind { get; }

    /// <summary>The cards in the order they matter: the order the faces compare in; the first is the card whose suit decides between equal faces.</summary>
    public ImmutableArray<Card> Ordered { get; }

    /// <summary>
    /// The hand's strength as one number: larger is stronger. Two hands of one strength hold the same deciding card
    /// (<see cref="Ordered"/>[0]), so two hands of one deal never have the same. 0 or more, far below 2^53.
    /// </summary>
    public long Key { get; }

    /// <summary>The client's <c>rh</c>, 0 to 9: the kind's number, and <see cref="RoyalLabel"/> for the highest straight flush.</summary>
    public int Label => Kind == HandKind.StraightFlush && Ordered[0].Rank == Card.AceRank ? RoyalLabel : (int)Kind;

    public static Hand Of(params Card[] cards) => new(cards);

    public bool Contains(Card card) => Cards.Contains(card);

    public override string ToString() => $"{string.Join(' ', Cards)} ({Kind})";
}

/// <summary>
/// The cards a seat shows face up — one to four — judged to say who bets first in a street ("bài ngửa lớn nhất nói trước",
/// docs/THIET-KE-XI-TO.md X7): four of a face, three, two pairs, a pair, the highest card; no run and no suit counts
/// short of five cards. Faces equal all along, the suit of the card that matters most decides: two seats never tie.
/// </summary>
public sealed class Showing
{
    public const int MostCards = 4;

    /// <param name="cards">One to four different cards.</param>
    public Showing(IReadOnlyList<Card> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (cards.Count is < 1 or > MostCards || cards.Distinct().Count() != cards.Count)
        {
            throw new ArgumentException($"A seat shows one to {MostCards} different cards.", nameof(cards));
        }

        Cards = [.. cards];
        (Kind, _, Key) = Ranking.Judge(Cards, withRuns: false);
    }

    public ImmutableArray<Card> Cards { get; }

    public HandKind Kind { get; }

    /// <summary>Larger is stronger between showings of as many cards; never equal for two seats of one deal.</summary>
    public long Key { get; }
}

/// <summary>How a hand or a showing is judged: one way for both, so they can never disagree on what a pair is.</summary>
internal static class Ranking
{
    // A rank (7 to 14) is one digit below 16; a suit's strength one below 4.
    private const long RankBase = 16;
    private const long SuitBase = Card.SuitCount;

    internal static (HandKind Kind, ImmutableArray<Card> Ordered, long Key) Judge(ImmutableArray<Card> cards, bool withRuns)
    {
        // The groups of one face, the bigger first, the higher face first among groups as big; within a group the
        // strongest suit first.
        var groups = cards
            .GroupBy(card => card.Rank)
            .Select(group => group.OrderByDescending(card => card.SuitStrength).ToArray())
            .OrderByDescending(group => group.Length)
            .ThenByDescending(group => group[0].Rank)
            .ToArray();
        ImmutableArray<Card> ordered = [.. groups.SelectMany(group => group)];
        var kind = groups.Select(group => group.Length).ToArray() switch
        {
            [4, ..] => HandKind.FourOfAKind,
            [3, 2] => HandKind.FullHouse,
            [3, ..] => HandKind.Triple,
            [2, 2, ..] => HandKind.TwoPair,
            [2, ..] => HandKind.Pair,
            _ => HandKind.HighCard,
        };

        if (withRuns && kind == HandKind.HighCard && cards.Length == Hand.Size)
        {
            // Five different faces, the highest first: a run when they are in a row — the ace high only.
            var straight = ordered[0].Rank - ordered[^1].Rank == Hand.Size - 1;
            var flush = cards.All(card => card.Suit == cards[0].Suit);
            kind = (straight, flush) switch
            {
                (true, true) => HandKind.StraightFlush,
                (true, false) => HandKind.Straight,
                (false, true) => HandKind.Flush,
                _ => HandKind.HighCard,
            };
        }

        var key = (long)kind;
        for (var i = 0; i < Hand.Size; i++)
        {
            key = (key * RankBase) + (i < ordered.Length ? ordered[i].Rank : 0);
        }

        key = (key * SuitBase) + ordered[0].SuitStrength;
        return (kind, ordered, key);
    }
}
