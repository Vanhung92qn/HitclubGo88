namespace Games.Slots.MiniPoker;

/// <summary>What five cards are. Low pairs and high cards pay nothing; the client names a pair of any rank "Đôi J+", shown only when it pays.</summary>
public enum HandRank
{
    HighCard,
    LowPair,
    JacksOrBetter,
    TwoPair,
    Triple,
    Straight,
    Flush,
    FullHouse,
    FourOfAKind,
    StraightFlush,

    /// <summary>A straight flush holding a Jack: "Thùng Phá Sảnh J", the pop (docs/THIET-KE-MINI-SLOT.md Q3).</summary>
    JackStraightFlush,
}

/// <summary>
/// A card code as the client decodes it (MauBinh_CardLib.ts:46-52, for BINH): suit <c>code % 4</c>, number
/// <c>code / 4 + 1</c>, the number 1 an Ace above King. tools/minipoker-diff holds this reading to the client's own
/// on all 2,598,960 fives.
/// </summary>
public static class Hand
{
    public const int Deck = 52;
    public const int Size = 5;

    private const int Jack = 11;
    private const int Ace = 14;

    public static int Suit(int code) => code % 4;

    /// <summary>2 to 14, the Ace high.</summary>
    public static int Number(int code) => code / 4 == 0 ? Ace : code / 4 + 1;

    public static HandRank Rank(IReadOnlyList<short> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        Span<int> numbers = stackalloc int[Size];
        var flush = true;
        for (var i = 0; i < Size; i++)
        {
            numbers[i] = Number(cards[i]);
            flush &= Suit(cards[i]) == Suit(cards[0]);
        }

        numbers.Sort();
        var distinct = 1;
        var bestRun = 1;
        var run = 1;
        var pairedNumber = 0;
        for (var i = 1; i < Size; i++)
        {
            if (numbers[i] == numbers[i - 1])
            {
                run++;
                pairedNumber = numbers[i];
            }
            else
            {
                distinct++;
                run = 1;
            }

            bestRun = Math.Max(bestRun, run);
        }

        if (distinct == Size)
        {
            // A-2-3-4-5 is a straight as well as 10-J-Q-K-A; the Ace never lies inside a run.
            var straight = numbers[4] - numbers[0] == 4 || (numbers[4] == Ace && numbers[3] == 5);
            var holdsJack = numbers.Contains(Jack);
            return (straight, flush) switch
            {
                (true, true) => holdsJack ? HandRank.JackStraightFlush : HandRank.StraightFlush,
                (false, true) => HandRank.Flush,
                (true, false) => HandRank.Straight,
                _ => HandRank.HighCard,
            };
        }

        return (distinct, bestRun) switch
        {
            (2, 4) => HandRank.FourOfAKind,
            (2, _) => HandRank.FullHouse,
            (3, 3) => HandRank.Triple,
            (3, _) => HandRank.TwoPair,
            _ => pairedNumber >= Jack ? HandRank.JacksOrBetter : HandRank.LowPair,
        };
    }
}
