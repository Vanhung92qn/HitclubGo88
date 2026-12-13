namespace Games.SamLoc.FoursOnly;

/// <summary>
/// Sâm as Sunwin plays it: the rule sheet lc_sam.png ("KHÁI NIỆM VỀ QUÂN BÀI VÀ TỔ HỢP BÀI", "CÁCH CHƠI", "CÁCH TÍNH ĐIỂM
/// TRONG LUẬT CHƠI SÂM LỐC") and the owner's answers S1–S13 of 2026-10-26 (docs/THIET-KE-SAM-LOC.md §2). Only fours of a
/// kind chop: one four of a kind a single two, two fours of a kind a pair of twos — there are no pair-straights. Every
/// shape of the family is played (<see cref="Combination.Classify"/>); a two chopped costs ten cards to the seat that
/// played it.
/// </summary>
public sealed class FoursOnlyRules : SamLocRules
{
    /// <summary>"Cóng: Tính 15 lá."</summary>
    public const int NeverPlayedCards = 15;

    /// <summary>"Thối 2: Tính 10 lá", for each two.</summary>
    public const int CardsPerHeldTwo = 10;

    /// <summary>"Tứ Quý chém 2: Tính 10 lá", for each two chopped.</summary>
    public const int CardsPerChoppedTwo = 10;

    /// <summary>"Về nhất bằng 2 sẽ bị tính đền 15 lá", to each other seat.</summary>
    public const int WentOutOnTwoCards = 15;

    /// <summary>"Báo 1 … bị bắt đền 15 lá", for each loser.</summary>
    public const int GatekeeperCards = 15;

    /// <summary>"Báo Sâm … 20 lá", and as much for a declarer that is blocked, for each other seat.</summary>
    public const int SamCards = 20;

    /// <summary>A win at the deal: as a declaration that went through.</summary>
    public const int InstantWinCards = 20;

    /// <summary>2% of what a seat collects, as at Tiến Lên (answer S13).</summary>
    public const int DefaultRakeBasisPoints = 200;

    /// <summary>
    /// The most twos a seat can have had in a round that was PLAYED: four twos win at the deal (<see cref="InstantWinKind.FourTwos"/>).
    /// </summary>
    public const int MostTwosOfAPlayedHand = 3;

    private FoursOnlyRules()
        : base(
            new SamLocPrices(
            NeverPlayedCards,
            CardsPerHeldTwo,
            cardsPerHeldTwoNeverPlayed: CardsPerHeldTwo,
            cardsPerHeldFour: 0,
            cardsPerHeldFourNeverPlayed: 0,
            CardsPerChoppedTwo,
            WentOutOnTwoCards,
            GatekeeperCards,
            SamCards,
            InstantWinCards,
            [.. Enumerable.Range(Deal.MinimumPlayers, Deal.MaximumPlayers - Deal.MinimumPlayers + 1).Select(MaximumBillInCards)]),
            ChainedChopPayee.EachChopper)
    {
    }

    /// <summary>The rules every round of Sunwin's Sâm is played under.</summary>
    public static FoursOnlyRules Rules { get; } = new();

    /// <summary>
    /// The most a seat can OWE in a round of <paramref name="players"/> seats, in cards — its end-of-round bill and its chop
    /// debts together — whatever is dealt and however the round is played. The largest of:
    /// <list type="bullet">
    /// <item>a loser that never played and holds three twos: 15 + 3 × 10 = 45 (a seat that played and was chopped owes less:
    ///   each two it lost to a chop is a two it does not hold, and it holds at most nine cards);</item>
    /// <item>a gatekeeper whose three twos were chopped before: 15 × (players − 1) + 3 × 10;</item>
    /// <item>a seat that went out on a two (that two is not chopped) and had its two others chopped: 15 × (players − 1) + 2 × 10;</item>
    /// <item>a declarer that was blocked (no chop in a declared round): 20 × (players − 1).</item>
    /// </list>
    /// 45, 60, 75 and 90 cards for two to five seats: what <see cref="SamLocPrices.MaximumBillInCards"/> states.
    /// MaximumLossTests proves each bound reachable and none exceeded.
    /// </summary>
    public static int MaximumBillInCards(int players)
    {
        SamLocPrices.RequirePlayers(players);
        var others = players - 1;
        var neverPlayed = NeverPlayedCards + (MostTwosOfAPlayedHand * CardsPerHeldTwo);
        var gatekeeper = (GatekeeperCards * others) + (MostTwosOfAPlayedHand * CardsPerChoppedTwo);
        var wentOutOnTwo = (WentOutOnTwoCards * others) + ((MostTwosOfAPlayedHand - 1) * CardsPerChoppedTwo);
        var samCaught = SamCards * others;
        return Math.Max(Math.Max(neverPlayed, gatekeeper), Math.Max(wentOutOnTwo, samCaught));
    }

    /// <summary>Every shape of the family, two fours of a kind included: exactly what the client's PLAY button accepts (SamFullScreenGameView.ts:467).</summary>
    public override Combination? Classify(CardSet cards) => Combination.Classify(cards);

    /// <summary>Everything may open a trick, except two fours of a kind (owner, answer S12).</summary>
    public override bool CanLead(Combination play)
    {
        ArgumentNullException.ThrowIfNull(play);
        return play.Kind != CombinationKind.TwoFoursOfAKind;
    }

    /// <summary>
    /// Whether <paramref name="play"/> may be played on <paramref name="onTable"/> — the sheet's "CÁCH CHƠI" and the client's
    /// own answers (Sam_CardLib.ts:159-177, <c>getRecommendCards</c>):
    /// <list type="bullet">
    /// <item>a single on a single of a HIGHER RANK — the suit never counts; a single two only by a four of a kind
    ///   ("Tứ quý bất kỳ có thể chặn được 2");</item>
    /// <item>a pair, three or four of a kind on the same of a higher rank; a pair of twos only by two fours of a kind
    ///   ("Một tứ quý chỉ chặn được một quân 2");</item>
    /// <item>a straight on a straight of the same length with a higher <see cref="Combination.LowValue"/>.</item>
    /// </list>
    /// Nothing else beats anything: a four of a kind beats no single but a two, and nothing beats three twos.
    /// </summary>
    public override bool Beats(Combination play, Combination onTable)
    {
        ArgumentNullException.ThrowIfNull(play);
        ArgumentNullException.ThrowIfNull(onTable);
        if (IsChopOf(play, onTable))
        {
            return true;
        }

        if (play.Kind != onTable.Kind || play.Length != onTable.Length || onTable.IsSingleTwo || onTable.IsPairOfTwos)
        {
            return false;
        }

        return play.Kind != CombinationKind.TwoFoursOfAKind && play.LowValue > onTable.LowValue;
    }

    /// <summary>
    /// Whether playing <paramref name="play"/> on <paramref name="onTable"/> chops twos ("Tứ quý chém 2"): a four of a kind on
    /// a single two, or two fours of a kind on a pair of twos. A four of a kind on a lower four of a kind beats it and is no
    /// chop.
    /// </summary>
    public override bool IsChopOf(Combination play, Combination onTable)
    {
        ArgumentNullException.ThrowIfNull(play);
        ArgumentNullException.ThrowIfNull(onTable);
        return (play.Kind == CombinationKind.FourOfAKind && onTable.IsSingleTwo) || (play.Kind == CombinationKind.TwoFoursOfAKind && onTable.IsPairOfTwos);
    }

    /// <summary>
    /// Only twos are chopped: <see cref="CardsPerChoppedTwo"/> for each two of a single two or a pair of twos. Nothing chops a
    /// chop here — a four of a kind on a four beats it for nothing —, so every chop is paid to its chopper
    /// (<see cref="ChainedChopPayee.EachChopper"/>).
    /// </summary>
    public override int? ChopPriceInCards(Combination play)
    {
        ArgumentNullException.ThrowIfNull(play);
        return play.IsSingleTwo || play.IsPairOfTwos ? play.Length * Prices.CardsPerChoppedTwo : null;
    }

    /// <summary>
    /// A higher rank of as many cards, a higher straight of the same length, a four of a kind on a single two, two fours of a
    /// kind on a pair of twos. Nothing beats three twos, nor two fours of a kind.
    /// </summary>
    public override bool HasPlayOn(CardSet cards, Combination onTable)
    {
        ArgumentNullException.ThrowIfNull(onTable);
        if (cards.IsEmpty)
        {
            return false;
        }

        return onTable.Kind switch
        {
            CombinationKind.SingleCard => onTable.IsSingleTwo ? SamLocPrices.FoursOfAKindIn(cards) >= 1 : cards.HighestRank > onTable.LowValue,
            CombinationKind.Pair => onTable.IsPairOfTwos ? SamLocPrices.FoursOfAKindIn(cards) >= 2 : HasRankAbove(cards, onTable.LowValue, 2),
            CombinationKind.Triple => HasRankAbove(cards, onTable.LowValue, 3),
            CombinationKind.FourOfAKind => HasRankAbove(cards, onTable.LowValue, Card.SuitCount),
            CombinationKind.Straight => HasStraightAbove(cards, onTable.LowValue, onTable.Length),
            _ => false,
        };
    }

    private static bool HasRankAbove(CardSet cards, int rank, int count)
    {
        for (var higher = rank + 1; higher <= Card.TwoRank; higher++)
        {
            if (cards.CountOfRank(higher) >= count)
            {
                return true;
            }
        }

        return false;
    }

    // A straight of the same length starting at a higher value. Values as a straight reads them: the two is 2, right after
    // the ace read low (1), and the ace is 14 above the king; a straight above a value of 1 or more starts at 2 at the
    // lowest, so it never holds the ace read low.
    private static bool HasStraightAbove(CardSet cards, int lowValue, int length)
    {
        for (var start = Math.Max(lowValue + 1, Combination.TwoValue); start + length - 1 <= Card.AceRank; start++)
        {
            var whole = true;
            for (var value = start; value < start + length && whole; value++)
            {
                whole = cards.CountOfRank(value == Combination.TwoValue ? Card.TwoRank : value) > 0;
            }

            if (whole)
            {
                return true;
            }
        }

        return false;
    }
}
