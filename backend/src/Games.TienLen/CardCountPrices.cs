using Platform.Core.Ledger;

namespace Games.TienLen;

/// <summary>
/// The numbers of one variant of the card-count rules ("đếm lá", "Mỗi lá bài là 1 lần tiền cược"), in cards: what a loser
/// pays for each two and each bomb it still holds ("thối"), for never having played ("cóng"), for an instant win — and,
/// by the same list, what a chopped two or bomb costs (<see cref="ChopPriceInCards"/>). How a round is settled is one
/// algorithm for every variant (<see cref="CardCountSettlement"/>); a variant is its numbers (LightBombs/LightBombsRules.cs).
/// <para>
/// <see cref="MaximumBillInCards"/> is STATED, not derived: the most a seat can owe under these numbers, which the
/// variant's own tests prove on every hand and every chop (MaximumLossTests for LightBombs, HeavyBombsMaximumLossTests for
/// HeavyBombs). The server holds it at the
/// deal (<see cref="MaximumLoss"/>), and a seat that would owe more cannot be built (<see cref="SeatSettlement"/>): new
/// numbers without their proof stop at the settlement, before any money moves.
/// </para>
/// </summary>
public sealed record CardCountPrices
{
    private static readonly CardSet RedTwos = CardSet.Of(Card.Of(Card.TwoRank, Suit.Diamonds), Card.Of(Card.TwoRank, Suit.Hearts));

    private static readonly CardSet BlackTwos = CardSet.Of(Card.Of(Card.TwoRank, Suit.Spades), Card.Of(Card.TwoRank, Suit.Clubs));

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
    {
        RedTwo = Positive(redTwo, nameof(redTwo));
        BlackTwo = Positive(blackTwo, nameof(blackTwo));
        ThreePairStraight = Positive(threePairStraight, nameof(threePairStraight));
        FourOfAKind = Positive(fourOfAKind, nameof(fourOfAKind));
        FourPairStraight = Positive(fourPairStraight, nameof(fourPairStraight));
        NeverPlayed = Positive(neverPlayed, nameof(neverPlayed));
        InstantWin = Positive(instantWin, nameof(instantWin));
        MaximumBillInCards = Positive(maximumBillInCards, nameof(maximumBillInCards));
    }

    public int RedTwo { get; }

    public int BlackTwo { get; }

    public int ThreePairStraight { get; }

    public int FourOfAKind { get; }

    public int FourPairStraight { get; }

    public int NeverPlayed { get; }

    public int InstantWin { get; }

    /// <summary>
    /// The most a seat can OWE in a round, in cards — its end-of-round bill and its chop debts together — whatever is dealt
    /// and however the round is played.
    /// </summary>
    public int MaximumBillInCards { get; }

    /// <summary>
    /// The most a player can lose in one round at this stake — what the server holds at the deal so that everything a seat
    /// owes is paid. It is <see cref="MaximumBillInCards"/> stakes and the same for two, three and four players: what a
    /// seat owes depends on its own cards, on how the winner went out and on the chops it suffered, never on how many
    /// seats there are. What a seat RECEIVES (chop money) is not counted against it: the hold covers the worst case.
    /// </summary>
    public long MaximumLoss(long stake, int players)
    {
        RequireStake(stake, players);
        return MaximumBillInCards * stake;
    }

    /// <summary>
    /// What the seat whose cards are chopped owes the chopper, in cards. One principle, no exception: "giá chặt = giá thối
    /// của đúng những lá đó" — the price of what is chopped is the penalty the same cards would cost if they were still held
    /// at the end. Each two by its colour, and the bomb the cards make when they make one: four twos are a four of a kind
    /// AND four twos.
    /// <para>
    /// ONE price list, not two: the twos by their colour and the bombs the cards are charged for, with these numbers and
    /// the split of a held hand. The proof that a seat never owes more than <see cref="MaximumBillInCards"/> rests on it
    /// (MaximumLossTests, which also checks the equality on every combination that can be chopped): a price of its own for
    /// a chop would have to be proved again.
    /// </para>
    /// </summary>
    public int ChopPriceInCards(Combination chopped)
    {
        ArgumentNullException.ThrowIfNull(chopped);
        if (!chopped.CanBeChopped)
        {
            throw new ArgumentException($"Only a two, a pair of twos or a bomb can be chopped, not {chopped.Cards}.", nameof(chopped));
        }

        // Each two by its colour ("đôi heo tính từng con"), and the bomb the cards make when they make one.
        var (red, black) = TwosOf(chopped.Cards);
        return (red * RedTwo) + (black * BlackTwo) + CardsOf(CostliestBombs(chopped.Cards));
    }

    /// <summary>What the bombs cost together, in cards.</summary>
    public int CardsOf(HeldBombs bombs) =>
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

    // A stake so large that the bills of a table could not be paid in JavaScript-safe amounts is a configuration error.
    internal void RequireStake(long stake, int players)
    {
        if (players is < Deal.MinimumPlayers or > Deal.MaximumPlayers)
        {
            throw new ArgumentOutOfRangeException(nameof(players), players, $"A round has {Deal.MinimumPlayers} to {Deal.MaximumPlayers} players.");
        }

        if (stake < 1 || stake > MoneyLimits.MaxAbsoluteAmount / (MaximumBillInCards * (players - 1)))
        {
            throw new ArgumentOutOfRangeException(
                nameof(stake), stake, $"The stake is at least 1 and small enough for {players - 1} bills of {MaximumBillInCards} cards to stay JavaScript-safe.");
        }
    }

    private static int Positive(int cards, string name) =>
        cards >= 1 ? cards : throw new ArgumentOutOfRangeException(name, cards, "A price is at least one card.");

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
        (CardsOf(bombs), bombs.FoursOfAKind, bombs.FourPairStraights).CompareTo((CardsOf(other), other.FoursOfAKind, other.FourPairStraights)) > 0;
}
