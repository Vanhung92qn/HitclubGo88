namespace Games.TienLen;

/// <summary>
/// The numbers of a variant whose round is played until every place is taken (<see cref="RoundEnding.AllPlaced"/>) and
/// whose places are paid in multiples of the stake ("Heo đen: 1/2 lần tiền cược"): a unit is HALF a stake, so the stake is
/// even and no amount is ever rounded. What the places pay, and how, is <see cref="PlaceSettlement"/>'s.
/// </summary>
public sealed record PlacePrices : TienLenPrices
{
    /// <param name="redTwo">A red two held by the seat that pays thối, or chopped.</param>
    /// <param name="blackTwo">A black two held, or chopped.</param>
    /// <param name="threePairStraight">Three pair-straights held, or chopped.</param>
    /// <param name="fourOfAKind">A four of a kind held, or chopped.</param>
    /// <param name="fourPairStraight">Four pair-straights held, or chopped.</param>
    /// <param name="lastPlace">What last place pays first place when it is no seat knocked out ("bét").</param>
    /// <param name="thirdPlace">What third place pays second place at a table of four ("ba").</param>
    /// <param name="neverPlayed">What a seat knocked out for never playing a card pays first place ("cóng"), before thối.</param>
    /// <param name="instantWin">What every other seat pays a seat that wins at the deal ("tới trắng"), before thối.</param>
    /// <param name="maximumBillInUnits">The most a seat can owe in a round under these numbers, as the variant's tests prove it.</param>
    public PlacePrices(
        int redTwo,
        int blackTwo,
        int threePairStraight,
        int fourOfAKind,
        int fourPairStraight,
        int lastPlace,
        int thirdPlace,
        int neverPlayed,
        int instantWin,
        int maximumBillInUnits)
        : base(redTwo, blackTwo, threePairStraight, fourOfAKind, fourPairStraight, maximumBillInUnits, unitsPerStake: 2)
    {
        LastPlace = Positive(lastPlace, nameof(lastPlace));
        ThirdPlace = Positive(thirdPlace, nameof(thirdPlace));
        NeverPlayed = Positive(neverPlayed, nameof(neverPlayed));
        InstantWin = Positive(instantWin, nameof(instantWin));
    }

    public int LastPlace { get; }

    public int ThirdPlace { get; }

    public int NeverPlayed { get; }

    public int InstantWin { get; }

    /// <summary>The places are paid once every place is taken.</summary>
    public override RoundEnding RoundEnding => RoundEnding.AllPlaced;

    internal override RoundSettlement Settle(RoundOutcome outcome, long stake, int rakeBasisPoints) =>
        PlaceSettlement.Settle(outcome, stake, rakeBasisPoints);

    private static int Positive(int units, string name) =>
        units >= 1 ? units : throw new ArgumentOutOfRangeException(name, units, "A price is at least one unit.");
}
