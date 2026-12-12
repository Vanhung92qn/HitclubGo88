using Platform.Core.Ledger;

namespace Games.TienLen;

/// <summary>
/// What a variant of Tiến Lên charges, in UNITS of the stake: a unit is the stake divided by <see cref="UnitsPerStake"/> —
/// the whole stake when cards are counted ("Mỗi lá bài là 1 lần tiền cược": a unit is a card, <see cref="CardCountPrices"/>),
/// half of it when the places are paid in multiples of the stake ("Heo đen: 1/2 lần tiền cược", <see cref="PlacePrices"/>).
/// Every variant prices the same things the same way, each with its own numbers: a two still held or chopped, by its colour,
/// and the bombs held or chopped ("thối"; "giá chặt = giá thối"). How a round is settled is the variant's algorithm. Units
/// become money in ONE place, <see cref="AmountOf"/>.
/// <para>
/// <see cref="MaximumBillInUnits"/> is STATED, not derived: the most a seat can owe under these numbers, which the
/// variant's own tests prove on every hand and every chop (MaximumLossTests for LightBombs, HeavyBombsMaximumLossTests for
/// HeavyBombs, StakeMultiplesMaximumLossTests for StakeMultiples). The server holds it at the deal (<see cref="MaximumLoss"/>),
/// and a seat that would owe more cannot be built (<see cref="SeatSettlement"/>): new numbers without their proof stop at
/// the settlement, before any money moves.
/// </para>
/// </summary>
public abstract record TienLenPrices
{
    private static readonly CardSet RedTwos = CardSet.Of(Card.Of(Card.TwoRank, Suit.Diamonds), Card.Of(Card.TwoRank, Suit.Hearts));

    private static readonly CardSet BlackTwos = CardSet.Of(Card.Of(Card.TwoRank, Suit.Spades), Card.Of(Card.TwoRank, Suit.Clubs));

    /// <param name="redTwo">A red two held, or chopped.</param>
    /// <param name="blackTwo">A black two held, or chopped.</param>
    /// <param name="threePairStraight">Three pair-straights held, or chopped.</param>
    /// <param name="fourOfAKind">A four of a kind held, or chopped.</param>
    /// <param name="fourPairStraight">Four pair-straights held, or chopped.</param>
    /// <param name="maximumBillInUnits">The most a seat can owe in a round under these numbers, as the variant's tests prove it.</param>
    /// <param name="unitsPerStake">How many units make one stake: 1 or 2.</param>
    private protected TienLenPrices(
        int redTwo, int blackTwo, int threePairStraight, int fourOfAKind, int fourPairStraight, int maximumBillInUnits, int unitsPerStake)
    {
        RedTwo = Positive(redTwo, nameof(redTwo));
        BlackTwo = Positive(blackTwo, nameof(blackTwo));
        ThreePairStraight = Positive(threePairStraight, nameof(threePairStraight));
        FourOfAKind = Positive(fourOfAKind, nameof(fourOfAKind));
        FourPairStraight = Positive(fourPairStraight, nameof(fourPairStraight));
        MaximumBillInUnits = Positive(maximumBillInUnits, nameof(maximumBillInUnits));
        UnitsPerStake = unitsPerStake is 1 or 2
            ? unitsPerStake
            : throw new ArgumentOutOfRangeException(nameof(unitsPerStake), unitsPerStake, "A unit is a whole stake or half of it.");
    }

    public int RedTwo { get; }

    public int BlackTwo { get; }

    public int ThreePairStraight { get; }

    public int FourOfAKind { get; }

    public int FourPairStraight { get; }

    /// <summary>When a round priced by these numbers ends: the settlement is worked out for that ending alone.</summary>
    public abstract RoundEnding RoundEnding { get; }

    /// <summary>How many units make one stake: 1 when cards are counted, 2 when half a stake is the smallest amount charged.</summary>
    public int UnitsPerStake { get; }

    /// <summary>
    /// The most a seat can OWE in a round, in units — its end-of-round bill and its chop debts together — whatever is dealt
    /// and however the round is played.
    /// </summary>
    public int MaximumBillInUnits { get; }

    /// <summary>
    /// The money of <paramref name="units"/> at this stake: the one place where units become money. The stake is a whole
    /// number of units — an even stake when a unit is half of it: no amount is rounded, and no coin is lost.
    /// </summary>
    public long AmountOf(int units, long stake)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(units);
        RequireWholeUnits(stake);
        return checked(units * (stake / UnitsPerStake));
    }

    /// <summary>
    /// The most a player can lose in one round at this stake — what the server holds at the deal so that everything a seat
    /// owes is paid. It is <see cref="MaximumBillInUnits"/> units, and the same for two, three and four players: what a seat
    /// owes is bounded by its own cards, never by how many seats there are. What a seat RECEIVES is not counted against
    /// it: the hold covers the worst case.
    /// </summary>
    public long MaximumLoss(long stake, int players)
    {
        RequireStake(stake, players);
        return AmountOf(MaximumBillInUnits, stake);
    }

    /// <summary>
    /// What the seat whose cards are chopped owes for them, in units. One principle, no exception: "giá chặt = giá thối của
    /// đúng những lá đó" — the price of what is chopped is the penalty the same cards would cost if they were still held at
    /// the end. Each two by its colour, and the bomb the cards make when they make one: four twos are a four of a kind AND
    /// four twos.
    /// <para>
    /// ONE price list, not two: the twos by their colour and the bombs the cards are charged for, with these numbers and
    /// the split of a held hand. The proof that a seat never owes more than <see cref="MaximumBillInUnits"/> rests on it (the
    /// variants' maximum-loss tests, which also check the equality on every combination that can be chopped): a price of
    /// its own for a chop would have to be proved again.
    /// </para>
    /// </summary>
    public int ChopPriceInUnits(Combination chopped)
    {
        ArgumentNullException.ThrowIfNull(chopped);
        if (!chopped.CanBeChopped)
        {
            throw new ArgumentException($"Only a two, a pair of twos or a bomb can be chopped, not {chopped.Cards}.", nameof(chopped));
        }

        // Each two by its colour ("đôi heo tính từng con"), and the bomb the cards make when they make one.
        var (red, black) = TwosOf(chopped.Cards);
        return (red * RedTwo) + (black * BlackTwo) + UnitsOf(CostliestBombs(chopped.Cards));
    }

    /// <summary>What the bombs cost together, in units.</summary>
    public int UnitsOf(HeldBombs bombs) =>
        (bombs.ThreePairStraights * ThreePairStraight) + (bombs.FoursOfAKind * FourOfAKind) + (bombs.FourPairStraights * FourPairStraight);

    /// <summary>
    /// The bombs a loser is charged for: the split of its cards into three pair-straights, fours of a kind and four
    /// pair-straights — a card in one bomb at most — that costs the most at these prices. Equal costs: the split with more
    /// fours of a kind, then with more four pair-straights.
    /// </summary>
    public HeldBombs CostliestBombs(CardSet hand)
    {
        Span<int> counts = stackalloc int[Card.RankCount];
        for (var rank = Card.LowestRank; rank <= Card.TwoRank; rank++)
        {
            counts[rank - Card.LowestRank] = hand.CountOfRank(rank);
        }

        return CostliestBombs(counts, firstBomb: 0);
    }

    /// <summary>The red twos and the black twos of a hand.</summary>
    internal static (int Red, int Black) TwosOf(CardSet hand) => (hand.Intersect(RedTwos).Count, hand.Intersect(BlackTwos).Count);

    /// <summary>The round settled by this variant's algorithm, at these numbers.</summary>
    internal abstract RoundSettlement Settle(RoundOutcome outcome, long stake, int rakeBasisPoints);

    // A stake so large that the bills of a table could not be paid in JavaScript-safe amounts is a configuration error, and
    // so is a stake that is no whole number of units.
    internal void RequireStake(long stake, int players)
    {
        if (players is < Deal.MinimumPlayers or > Deal.MaximumPlayers)
        {
            throw new ArgumentOutOfRangeException(nameof(players), players, $"A round has {Deal.MinimumPlayers} to {Deal.MaximumPlayers} players.");
        }

        RequireWholeUnits(stake);

        // stake × MaximumBillInUnits / UnitsPerStake × (players − 1) ≤ the largest safe amount, worked out without rounding.
        if ((Int128)stake * MaximumBillInUnits * (players - 1) > (Int128)MoneyLimits.MaxAbsoluteAmount * UnitsPerStake)
        {
            throw new ArgumentOutOfRangeException(
                nameof(stake), stake, $"The stake is small enough for {players - 1} bills of {MaximumBillInUnits} units to stay JavaScript-safe.");
        }
    }

    private void RequireWholeUnits(long stake)
    {
        if (stake < 1 || stake % UnitsPerStake != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(stake), stake, $"The stake is at least 1 and a multiple of {UnitsPerStake}: a whole number of units.");
        }
    }

    private static int Positive(int units, string name) =>
        units >= 1 ? units : throw new ArgumentOutOfRangeException(name, units, "A price is at least one unit.");

    // Tries every bomb that the cards left can still make, never going back to an earlier one, so each split is seen once.
    private HeldBombs CostliestBombs(Span<int> counts, int firstBomb)
    {
        var best = default(HeldBombs);
        for (var bomb = firstBomb; bomb < HeldBombCatalogue.Count; bomb++)
        {
            if (!HeldBombCatalogue.Take(bomb, counts))
            {
                continue;
            }

            var candidate = CostliestBombs(counts, bomb).With(HeldBombCatalogue.KindOf(bomb));
            HeldBombCatalogue.PutBack(bomb, counts);
            if (IsCostlier(candidate, best))
            {
                best = candidate;
            }
        }

        return best;
    }

    private bool IsCostlier(HeldBombs bombs, HeldBombs other) =>
        (UnitsOf(bombs), bombs.FoursOfAKind, bombs.FourPairStraights).CompareTo((UnitsOf(other), other.FoursOfAKind, other.FourPairStraights)) > 0;
}
