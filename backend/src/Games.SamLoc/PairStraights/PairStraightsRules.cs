namespace Games.SamLoc.PairStraights;

/// <summary>
/// Sâm as the gen-B clients play it (Go88, Hitclub: bundle <c>samlocremake</c>, rule sheet Help/luatCHoiSam.png), with the
/// owner's answers A6–A10 and A24 of 2026-12-13 (docs/cong/SO-LUAT-NHOM-A.md §12.5). Three and four pairs in a row are played,
/// two fours of a kind are not; what beats what is the client's own answer (SamLocRemakeRecommendCardsHelper.ts:6-62); every
/// shape may lead. A bomb — a four of a kind, three or four pairs in a row — chops a single two and chops a lower bomb; a chop
/// costs what the play chopped would cost held ("giá chặt = giá thối": a two ten cards, a four ten, pairs in a row nothing),
/// and a chain of chops is paid to its last chopper (<see cref="ChainedChopPayee.LastChopper"/>, "A không hoàn").
/// </summary>
public sealed class PairStraightsRules : SamLocRules
{
    /// <summary>"Cóng: Phạt 15 lần tiền cược (Tính 2 và Tứ Quý nếu có)."</summary>
    public const int NeverPlayedCards = 15;

    /// <summary>"Heo: Thua 10 lần tiền cược cho 1 con", in place of the card (answer A6): nine on top of its count.</summary>
    public const int CardsPerHeldTwo = 9;

    /// <summary>Each two of a loser that never played: ten on top of <see cref="NeverPlayedCards"/> (answer A24).</summary>
    public const int CardsPerHeldTwoNeverPlayed = 10;

    /// <summary>A four of a kind held is ten cards in place of its four (answer A7): six on top of its count.</summary>
    public const int CardsPerHeldFour = 6;

    /// <summary>Each four of a kind of a loser that never played: ten on top of <see cref="NeverPlayedCards"/> (answer A24).</summary>
    public const int CardsPerHeldFourNeverPlayed = 10;

    /// <summary>"Tứ Quý chặt 2 : Thua 10 lần tiền cược", for a single two chopped.</summary>
    public const int CardsPerChoppedTwo = 10;

    /// <summary>A four of a kind chopped costs what it would held: ten cards (answer A8, "như Đếm Lá").</summary>
    public const int ChoppedFourCards = 10;

    /// <summary>"Thối 2 (Về bằng quân 2): thua 15 lần tiền cược", to each other seat.</summary>
    public const int WentOutOnTwoCards = 15;

    /// <summary>"Báo 1": the gatekeeper pays fifteen for every loser, as Sunwin's S7 (answer A9).</summary>
    public const int GatekeeperCards = 15;

    /// <summary>"Báo Sâm : Ăn mỗi người chơi 20 lần tiền cược"; "Báo Sâm thất bại: Phạt 20 lần tiền cược x số người chơi".</summary>
    public const int SamCards = 20;

    /// <summary>"Ăn Trắng: Ăn mỗi người chơi còn lại 20 lần tiền cược."</summary>
    public const int InstantWinCards = 20;

    /// <summary>2% of what a seat collects, rounded down: the old capture of Go88 matched it on four samples out of four (§12.2).</summary>
    public const int DefaultRakeBasisPoints = 200;

    /// <summary>
    /// The most twos a hand of a round that was PLAYED holds: four twos win at the deal (<see cref="InstantWinKind.FourTwos"/>).
    /// </summary>
    public const int MostTwosOfAPlayedHand = 3;

    private const int ThreePairsTopToLow = 2;

    // The lowest pair of four pairs in a row with twos on top: Q-Q-K-K-A-A-2-2.
    private const int FourPairsWithTwosLow = Card.TwoRank - 3;

    private PairStraightsRules()
        : base(
            new SamLocPrices(
            NeverPlayedCards,
            CardsPerHeldTwo,
            CardsPerHeldTwoNeverPlayed,
            CardsPerHeldFour,
            CardsPerHeldFourNeverPlayed,
            CardsPerChoppedTwo,
            WentOutOnTwoCards,
            GatekeeperCards,
            SamCards,
            InstantWinCards,
            [.. Enumerable.Range(Deal.MinimumPlayers, Deal.MaximumPlayers - Deal.MinimumPlayers + 1).Select(MaximumBillInCards)]),
            ChainedChopPayee.LastChopper)
    {
    }

    /// <summary>The rules every round of the gen-B clients' Sâm is played under.</summary>
    public static PairStraightsRules Rules { get; } = new();

    /// <summary>
    /// The most a seat can OWE in a round of <paramref name="players"/> seats, in cards — its end-of-round bill and its chop
    /// debts together — whatever is dealt and however the round is played. Twos and fours of a kind cost ten each, held or
    /// chopped, and a hand of a round played holds at most three twos and one four of a kind, or one two and two fours: four twos
    /// win at the deal, two twos and two fours are five pairs (<see cref="InstantWinKind.FivePairs"/> counts a four as two pairs),
    /// three twos and two fours are eleven cards. The largest of:
    /// <list type="bullet">
    /// <item>a loser that never played, holding three twos and a four: 15 + 3 × 10 + 10 = 55 (it played nothing, so nothing of it
    ///   was chopped). A loser that played owes at most 43: each two ten held or chopped, the four ten held or chopped, its three
    ///   other cards one each, one of its cards gone;</item>
    /// <item>a gatekeeper whose three twos and four were chopped before: 15 × (players − 1) + 40 — chops are a seat's own plays,
    ///   and only a two or a four costs anything chopped;</item>
    /// <item>a seat that went out on a two (that two is not chopped), its two other twos and its four chopped:
    ///   15 × (players − 1) + 30;</item>
    /// <item>a declarer that was blocked (no chop in a declared round): 20 × (players − 1);</item>
    /// <item>any other seat: its chops, 40 at most.</item>
    /// </list>
    /// 55, 70, 85 and 100 cards for two to five seats: what <see cref="SamLocPrices.MaximumBillInCards"/> states.
    /// MaximumLossTests proves each bound reachable and none exceeded.
    /// </summary>
    public static int MaximumBillInCards(int players)
    {
        SamLocPrices.RequirePlayers(players);
        var others = players - 1;
        var neverPlayed = NeverPlayedCards + MostHeldOrChopped(CardsPerHeldTwoNeverPlayed, CardsPerHeldFourNeverPlayed);
        var chops = MostHeldOrChopped(CardsPerChoppedTwo, ChoppedFourCards);
        var gatekeeper = (GatekeeperCards * others) + chops;
        var wentOutOnTwo = (WentOutOnTwoCards * others) + chops - CardsPerChoppedTwo;
        var samCaught = SamCards * others;
        return Math.Max(Math.Max(neverPlayed, gatekeeper), Math.Max(wentOutOnTwo, samCaught));
    }

    /// <summary>
    /// The family's shapes without two fours of a kind, and three and four pairs in a row: what the client's <c>getCardType</c>
    /// knows (SamLocRemakeRecommendCardsHelper.ts:63-65).
    /// </summary>
    public override Combination? Classify(CardSet cards) =>
        Combination.PairStraight(cards) ?? (Combination.Classify(cards) is { Kind: not CombinationKind.TwoFoursOfAKind } play ? play : null);

    /// <summary>Every shape opens a trick: the client's PLAY button checks nothing more when the table is empty (SamLocRemakeController.ts:1146-1166).</summary>
    public override bool CanLead(Combination play)
    {
        ArgumentNullException.ThrowIfNull(play);
        return true;
    }

    /// <summary>
    /// Whether <paramref name="play"/> may go on <paramref name="onTable"/> — the client's own answers (getRecommendCards,
    /// SamLocRemakeRecommendCardsHelper.ts:6-37, and the functions it calls in SamLocRemakeGetCardsHeigherHelper.ts):
    /// <list type="bullet">
    /// <item>a single on a single of a higher rank, the suit never counting; a single two only by a four of a kind (:39-42);</item>
    /// <item>a pair or three of a kind on the same of a higher rank — nothing beats a pair or three of twos;</item>
    /// <item>a straight on a straight of the same length with a higher <see cref="Combination.LowValue"/>;</item>
    /// <item>a four of a kind by a higher four, or by ANY four pairs in a row: the client asks for four pairs above <c>{n: 3, s: 1}</c>,
    ///   lower case, where it reads <c>N</c> (:57-62), so no rank is compared;</item>
    /// <item>three pairs in a row by higher three pairs whose top pair is not twos (GetCardsHeigherHelper.ts:169), by any four
    ///   of a kind, or by four pairs in a row (:22-29) — but for the two the client never lets a player pick (<see cref="Hidden"/>);</item>
    /// <item>four pairs in a row by higher four pairs, twos or not (:192-219).</item>
    /// </list>
    /// What the client lets nobody send is refused, by name (<see cref="RefusalOn"/>): the rules ask of the play and the table
    /// alone, never of the rest of the hand.
    /// </summary>
    public override bool Beats(Combination play, Combination onTable)
    {
        ArgumentNullException.ThrowIfNull(play);
        ArgumentNullException.ThrowIfNull(onTable);
        var higher = play.Kind == onTable.Kind && play.LowValue > onTable.LowValue;
        return onTable.Kind switch
        {
            CombinationKind.SingleCard => onTable.IsSingleTwo ? play.Kind == CombinationKind.FourOfAKind : higher,
            CombinationKind.Pair or CombinationKind.Triple => higher,
            CombinationKind.Straight => higher && play.Length == onTable.Length,
            CombinationKind.FourOfAKind => higher || play.Kind == CombinationKind.FourPairStraight,
            CombinationKind.ThreePairStraight => (higher && !TopPairIsTwos(play)) || play.Kind == CombinationKind.FourOfAKind
                || (play.Kind == CombinationKind.FourPairStraight && Hidden(play.LowValue, onTable.LowValue) is null),
            CombinationKind.FourPairStraight => higher,
            _ => false,
        };
    }

    /// <summary>
    /// The plays the client lets nobody send that would otherwise beat, each by its name: three pairs in a row with twos on top
    /// on lower three pairs (<see cref="MoveRefusal.ThreePairStraightWithTwos"/>), and the two four pairs in a row
    /// <see cref="Hidden"/> names on three pairs. Anything else that does not beat: <see cref="MoveRefusal.DoesNotBeat"/>.
    /// </summary>
    internal override MoveRefusal RefusalOn(Combination play, Combination onTable)
    {
        ArgumentNullException.ThrowIfNull(play);
        ArgumentNullException.ThrowIfNull(onTable);
        if (onTable.Kind != CombinationKind.ThreePairStraight)
        {
            return MoveRefusal.DoesNotBeat;
        }

        return play.Kind switch
        {
            CombinationKind.ThreePairStraight when play.LowValue > onTable.LowValue && TopPairIsTwos(play) => MoveRefusal.ThreePairStraightWithTwos,
            CombinationKind.FourPairStraight => Hidden(play.LowValue, onTable.LowValue) ?? MoveRefusal.DoesNotBeat,
            _ => MoveRefusal.DoesNotBeat,
        };
    }

    /// <summary>
    /// A play that beats a single two or a bomb chops it: a four of a kind on a single two, and every bomb — a four of a kind,
    /// three or four pairs in a row — that beats a bomb ("hàng đè heo hay hàng đè hàng luôn là chặt", answer A8). A pair of twos
    /// is never chopped: nothing beats it.
    /// </summary>
    public override bool IsChopOf(Combination play, Combination onTable)
    {
        ArgumentNullException.ThrowIfNull(play);
        ArgumentNullException.ThrowIfNull(onTable);
        return (onTable.IsSingleTwo || IsBomb(onTable)) && Beats(play, onTable);
    }

    /// <summary>
    /// What a play chopped costs: a single two <see cref="CardsPerChoppedTwo"/>, a four of a kind <see cref="ChoppedFourCards"/>,
    /// pairs in a row nothing — the chop still links a chain, so its chopper is paid what the chain before it cost. Nothing chops
    /// anything else.
    /// </summary>
    public override int? ChopPriceInCards(Combination play)
    {
        ArgumentNullException.ThrowIfNull(play);
        return play.Kind switch
        {
            CombinationKind.SingleCard when play.IsSingleTwo => Prices.CardsPerChoppedTwo,
            CombinationKind.FourOfAKind => ChoppedFourCards,
            CombinationKind.ThreePairStraight or CombinationKind.FourPairStraight => 0,
            _ => null,
        };
    }

    /// <summary>
    /// A higher rank of as many cards, a higher straight of the same length, and the bombs as <see cref="Beats"/> says. Nothing
    /// beats a pair or three of twos.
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
            CombinationKind.Pair => HasRankAbove(cards, onTable.LowValue, 2),
            CombinationKind.Triple => HasRankAbove(cards, onTable.LowValue, 3),
            CombinationKind.Straight => HasStraightAbove(cards, onTable.LowValue, onTable.Length),
            CombinationKind.FourOfAKind => HasRankAbove(cards, onTable.LowValue, Card.SuitCount) || HasPairsInARow(cards, 4, Card.LowestRank, Card.TwoRank),
            CombinationKind.ThreePairStraight => HasPairsInARow(cards, 3, onTable.LowValue + 1, Card.AceRank)
                || HasFourPairsOn(cards, onTable.LowValue) || SamLocPrices.FoursOfAKindIn(cards) >= 1,
            CombinationKind.FourPairStraight => HasPairsInARow(cards, 4, onTable.LowValue + 1, Card.TwoRank),
            _ => false,
        };
    }

    // The most the twos and fours of a kind of one hand of a round played come to, at these prices for each: three twos and a
    // four, or one two and two fours (MaximumBillInCards says why there is nothing more).
    private static int MostHeldOrChopped(int perTwo, int perFour) =>
        Math.Max((MostTwosOfAPlayedHand * perTwo) + perFour, perTwo + (2 * perFour));

    /// <summary>
    /// Why four pairs in a row from <paramref name="low"/> may not go on three pairs in a row from <paramref name="tableLow"/>
    /// though they would chop them, or null when they may. On three pairs the client suggests the first higher three pairs inside
    /// four pairs, from below, before the four pairs themselves (SamLocRemakeRecommendCardsHelper.ts:23-30,
    /// SamLocRemakeGetCardsHeigherHelper.ts:168-187); the cards of no suggestion stay dark and are never picked
    /// (SamLocRemakeController.ts:734-749, GameCardSprite.ts:413). Two four pairs keep a pair dark that way:
    /// Q-Q-K-K-A-A-2-2 on three pairs below Q-Q-K-K-A-A — its twos (<see cref="MoveRefusal.FourPairStraightWithTwosOnLowerThreePairs"/>) —,
    /// and four pairs below it from the table's own lowest pair — that pair (<see cref="MoveRefusal.FourPairStraightFromTheTablesLowestPair"/>).
    /// </summary>
    private static MoveRefusal? Hidden(int low, int tableLow) =>
        low == FourPairsWithTwosLow && tableLow < FourPairsWithTwosLow ? MoveRefusal.FourPairStraightWithTwosOnLowerThreePairs
        : low == tableLow && low < FourPairsWithTwosLow ? MoveRefusal.FourPairStraightFromTheTablesLowestPair
        : null;

    // Four pairs in a row that may go on three pairs in a row from `tableLow`.
    private static bool HasFourPairsOn(CardSet cards, int tableLow)
    {
        for (var low = Card.LowestRank; low <= FourPairsWithTwosLow; low++)
        {
            if (Hidden(low, tableLow) is null && HasPairsInARow(cards, 4, low, low + 3))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsBomb(Combination play) =>
        play.Kind is CombinationKind.FourOfAKind or CombinationKind.ThreePairStraight or CombinationKind.FourPairStraight;

    private static bool TopPairIsTwos(Combination play) => play.LowValue + ThreePairsTopToLow == Card.TwoRank;

    // Two or more cards of each of `pairs` ranks in a row, starting at `lowest` or above and ending at `highest` or below.
    private static bool HasPairsInARow(CardSet cards, int pairs, int lowest, int highest)
    {
        for (var start = lowest; start + pairs - 1 <= highest; start++)
        {
            var whole = true;
            for (var rank = start; rank < start + pairs && whole; rank++)
            {
                whole = cards.CountOfRank(rank) >= 2;
            }

            if (whole)
            {
                return true;
            }
        }

        return false;
    }
}
