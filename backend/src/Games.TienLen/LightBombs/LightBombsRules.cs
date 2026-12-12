using System.Collections.Immutable;

namespace Games.TienLen.LightBombs;

/// <summary>
/// Tiến Lên Miền Nam as the Sunwin client's rule sheet plays it ("LUẬT TÍNH TIỀN", owner decision 2026-10-09): card
/// counting, the bombs priced light — three pair-straights 6, a four of a kind 10, four pair-straights 10 — and two lists of
/// instant wins, one for a table's opening round and one for every other round.
/// <para>
/// A loser of a round that was played pays its cards left, one stake each — or <see cref="NeverPlayedCards"/> instead
/// when it never played a card ("cóng"); that same count once more when the winner went out on the 3♠ alone ("đút 3
/// bích"); and a penalty for each two and each bomb it still holds ("thối"). A loser of an instant win pays
/// <see cref="InstantWinCards"/> and nothing else. Chop money ("chặt nào tính chặt đó", owner decision 2026-10-10;
/// docs/soat/p6/tien-chat.md §4.1) comes on top, seat to seat, every chop its own bill paid to its chopper
/// (<see cref="ChainedChopPayee.EachChopper"/>). The algorithm is the family's
/// (<see cref="CardCountSettlement"/>); this is its numbers.
/// </para>
/// <para>
/// Where the sheet says nothing these are defaults put to the owner, each pinned by its own test (docs/NHAT-KY.md, P6.1):
/// a two held is a card as well; the doubling leaves the penalties alone and doubles the 26 of a loser that never played;
/// those 26 stand in place of the thirteen cards; the costliest split into bombs; four twos charged twice over; nothing
/// but 26 after an instant win; no cap.
/// </para>
/// </summary>
public static class LightBombsRules
{
    // What a two or a bomb costs the seat that HOLDS it at the end of a round - and, since the owner's decision of
    // 2026-10-10, the seat it is CHOPPED out of (CardCountPrices.ChopPriceInCards): "giá chặt = giá thối của đúng những lá
    // đó". One list for both, on purpose: that nobody owes more than MaximumBillInCards is proved on a thing chopped
    // costing exactly what the same cards cost held (MaximumLossTests). A price of its own for a chop, or a change here,
    // must be proved again.

    /// <summary>"Heo Đỏ: phạt 6 lá", for each red two held.</summary>
    public const int CardsPerHeldRedTwo = 6;

    /// <summary>"Heo Đen: phạt 3 lá", for each black two held.</summary>
    public const int CardsPerHeldBlackTwo = 3;

    /// <summary>"Thối Ba Đôi Thông: phạt 6 lá."</summary>
    public const int CardsPerHeldThreePairStraight = 6;

    /// <summary>"Thối Tứ quý: phạt 10 lá."</summary>
    public const int CardsPerHeldFourOfAKind = 10;

    /// <summary>"Thối Tứ Đôi Thông: phạt 10 lá."</summary>
    public const int CardsPerHeldFourPairStraight = 10;

    /// <summary>"Thua Cóng: phạt 26 lá."</summary>
    public const int NeverPlayedCards = 26;

    /// <summary>"Ăn trắng: … mỗi người bị phạt 26 lá."</summary>
    public const int InstantWinCards = 26;

    /// <summary>The rake the owner decided on 2026-10-09: 2% of what the winner collects.</summary>
    public const int DefaultRakeBasisPoints = 200;

    /// <summary>
    /// The most a seat can OWE in a round, in cards — its end-of-round bill and its chop debts together — whatever is
    /// dealt and however the round is played: it never played (26), the winner went out on the 3♠ alone (26 more), and it
    /// holds the four twos — two red, two black, a four of a kind — and two more fours of a kind. That seat was never
    /// chopped: a seat that was chopped has played, and owes 66 cards at most (the winner, which owes its chops alone,
    /// 48 at most). MaximumLossTests proves it: no hand there is costs more, whatever was chopped out of it, and each of
    /// the three numbers is what a round played from a deal costs a seat, exactly.
    /// </summary>
    public const int MaximumBillInCards =
        NeverPlayedCards + NeverPlayedCards
        + (TwosOfAColor * CardsPerHeldRedTwo) + (TwosOfAColor * CardsPerHeldBlackTwo)
        + (FoursOfAKindInAHand * CardsPerHeldFourOfAKind);

    private const int TwosOfAColor = 2;

    /// <summary>Thirteen cards hold three fours of a kind at most.</summary>
    private const int FoursOfAKindInAHand = 3;

    /// <summary>The numbers above, for the family's settlement.</summary>
    public static CardCountPrices Prices { get; } = new(
        CardsPerHeldRedTwo,
        CardsPerHeldBlackTwo,
        CardsPerHeldThreePairStraight,
        CardsPerHeldFourOfAKind,
        CardsPerHeldFourPairStraight,
        NeverPlayedCards,
        InstantWinCards,
        MaximumBillInCards);

    /// <summary>"Tại các ván khởi đầu": a table's opening round.</summary>
    public static TienLenRules OpeningRound { get; } =
        new([InstantWinKind.FourThrees, InstantWinKind.ThreePairStraightWithThreeOfSpades], Prices, ChainedChopPayee.EachChopper);

    /// <summary>
    /// "Tại các ván khác": every other round. The sheet's order, except that six pair-straights come before five so that
    /// a hand is named by the most specific kind it fits.
    /// </summary>
    public static TienLenRules OtherRounds { get; } = new(
        [
            InstantWinKind.FourTwos,
            InstantWinKind.SixPairStraight,
            InstantWinKind.FivePairStraight,
            InstantWinKind.SixPairs,
            InstantWinKind.DragonStraight,
            InstantWinKind.SameColor,
        ],
        Prices,
        ChainedChopPayee.EachChopper);
}
