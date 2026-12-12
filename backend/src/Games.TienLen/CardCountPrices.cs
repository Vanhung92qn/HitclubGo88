namespace Games.TienLen;

/// <summary>
/// The numbers of one variant of the card-count rules ("đếm lá", "Mỗi lá bài là 1 lần tiền cược"), in cards — a card is
/// this table's unit, one stake: what a loser pays for each two and each bomb it still holds ("thối"), for never having
/// played ("cóng"), for an instant win — and, by the same list, what a chopped two or bomb costs
/// (<see cref="TienLenPrices.ChopPriceInUnits"/>). How a round is settled is one algorithm for every variant that counts
/// cards (<see cref="CardCountSettlement"/>); a variant is its numbers (LightBombs/LightBombsRules.cs,
/// HeavyBombs/HeavyBombsRules.cs).
/// </summary>
public sealed record CardCountPrices : TienLenPrices
{
    /// <param name="redTwo">A red two held, or chopped.</param>
    /// <param name="blackTwo">A black two held, or chopped.</param>
    /// <param name="threePairStraight">Three pair-straights held, or chopped.</param>
    /// <param name="fourOfAKind">A four of a kind held, or chopped.</param>
    /// <param name="fourPairStraight">Four pair-straights held, or chopped.</param>
    /// <param name="neverPlayed">A loser that never played a card, in place of its thirteen.</param>
    /// <param name="instantWin">Each loser of a round won at the deal, and nothing else.</param>
    /// <param name="maximumBillInCards">The most a seat can owe in a round under these numbers, as the variant's tests prove it.</param>
    public CardCountPrices(
        int redTwo, int blackTwo, int threePairStraight, int fourOfAKind, int fourPairStraight, int neverPlayed, int instantWin, int maximumBillInCards)
        : base(redTwo, blackTwo, threePairStraight, fourOfAKind, fourPairStraight, maximumBillInCards, unitsPerStake: 1)
    {
        NeverPlayed = neverPlayed >= 1 ? neverPlayed : throw new ArgumentOutOfRangeException(nameof(neverPlayed), neverPlayed, "A price is at least one card.");
        InstantWin = instantWin >= 1 ? instantWin : throw new ArgumentOutOfRangeException(nameof(instantWin), instantWin, "A price is at least one card.");
    }

    public int NeverPlayed { get; }

    public int InstantWin { get; }

    /// <summary><see cref="TienLenPrices.MaximumBillInUnits"/>, which is in cards here: a card is this table's unit.</summary>
    public int MaximumBillInCards => MaximumBillInUnits;

    /// <summary>Cards are counted when the first seat goes out: every other seat still holds what it is charged for.</summary>
    public override RoundEnding RoundEnding => RoundEnding.FirstOut;

    internal override RoundSettlement Settle(RoundOutcome outcome, long stake, int rakeBasisPoints) =>
        CardCountSettlement.Settle(outcome, stake, rakeBasisPoints);
}
