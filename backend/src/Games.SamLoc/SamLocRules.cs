using System.Collections.Immutable;
using System.Numerics;
using Platform.Core.Ledger;

namespace Games.SamLoc;

/// <summary>
/// Who a chop of a chop pays: the seat chopped first owes its price to its own chopper, or to the last chopper of the chain
/// (<see cref="Chop.ChopsAChop"/>), as the variant's rules say.
/// </summary>
public enum ChainedChopPayee
{
    /// <summary>Every chop is paid to the seat that made it, chain or not.</summary>
    EachChopper = 1,

    /// <summary>
    /// "A không hoàn": a chain of chops is paid to its last chopper. Every seat chopped in it owes the price of its own play to
    /// that seat, and a seat that chopped and was chopped back receives nothing for its own chop.
    /// </summary>
    LastChopper = 2,
}

/// <summary>
/// The rules a round of Sâm is played under, where the variants differ: what the seats may play and what beats what — the
/// table of plays —, and what the round costs (<see cref="Prices"/>). A round is started with them (<see cref="Round.Start"/>),
/// carries them to its end, and its outcome is settled by them (<see cref="RoundOutcome.Rules"/>) — so a round cannot be
/// judged by one variant's table and priced by another's list. The variants are in their folders
/// (FoursOnly/FoursOnlyRules.cs); this level names none, and only this assembly makes one.
/// </summary>
public abstract class SamLocRules
{
    private protected SamLocRules(SamLocPrices prices, ChainedChopPayee chainedChops)
    {
        ArgumentNullException.ThrowIfNull(prices);
        if (!Enum.IsDefined(chainedChops))
        {
            throw new ArgumentOutOfRangeException(nameof(chainedChops), chainedChops, "Every chop to its chopper, or a chain to its last chopper.");
        }

        Prices = prices;
        ChainedChops = chainedChops;
    }

    /// <summary>What the round costs, in cards, and the hold.</summary>
    public SamLocPrices Prices { get; }

    /// <summary>Who a chain of chops pays (<see cref="Chop.ChopsAChop"/>).</summary>
    public ChainedChopPayee ChainedChops { get; }

    /// <summary>The shape these cards make under the variant, or null when it plays no such shape (no card at all included).</summary>
    public abstract Combination? Classify(CardSet cards);

    /// <summary>Whether <paramref name="play"/> may open a trick.</summary>
    public abstract bool CanLead(Combination play);

    /// <summary>Whether <paramref name="play"/> may be played on <paramref name="onTable"/>.</summary>
    public abstract bool Beats(Combination play, Combination onTable);

    /// <summary>
    /// Why <paramref name="play"/>, which does not <see cref="Beats"/> <paramref name="onTable"/>, is refused:
    /// <see cref="MoveRefusal.DoesNotBeat"/>, or a reason of the variant's own that names what its client never sends.
    /// </summary>
    internal virtual MoveRefusal RefusalOn(Combination play, Combination onTable) => MoveRefusal.DoesNotBeat;

    /// <summary>
    /// Whether playing <paramref name="play"/> on <paramref name="onTable"/> is a chop: the seat that played
    /// <paramref name="onTable"/> then owes the chopper <see cref="ChopPriceInCards"/> of it. Only a play that
    /// <see cref="Beats"/> it, and never in a round where a seat declared Sâm (<see cref="Round"/>).
    /// </summary>
    public abstract bool IsChopOf(Combination play, Combination onTable);

    /// <summary>
    /// What the seat that played <paramref name="play"/> owes the seat that chops it, in cards: zero for a chop that costs
    /// nothing; null for a play nothing chops under these rules.
    /// </summary>
    public abstract int? ChopPriceInCards(Combination play);

    /// <summary>
    /// Whether <paramref name="cards"/>, another seat's hand, hold a play that <see cref="Beats"/> <paramref name="onTable"/>.
    /// A variant answers it faster than by asking of every part of the hand; what it answers is what that asking would
    /// (<see cref="HasPlayOnBySubsets"/>).
    /// </summary>
    public virtual bool HasPlayOn(CardSet cards, Combination onTable) => HasPlayOnBySubsets(cards, onTable);

    /// <summary>What <see cref="HasPlayOn"/> answers, by asking of every part of the hand: what a variant's faster answer is held to.</summary>
    internal bool HasPlayOnBySubsets(CardSet cards, Combination onTable)
    {
        ArgumentNullException.ThrowIfNull(onTable);
        if (cards.Count > Deal.HandSize)
        {
            throw new ArgumentException($"A hand is {Deal.HandSize} cards at most, not {cards.Count}.", nameof(cards));
        }

        Card[] held = [.. cards];
        for (var mask = 1; mask < 1 << held.Length; mask++)
        {
            var part = CardSet.Empty;
            for (var bits = (uint)mask; bits != 0; bits &= bits - 1)
            {
                part = part.Union(CardSet.Of(held[BitOperations.TrailingZeroCount(bits)]));
            }

            if (Classify(part) is { } play && Beats(play, onTable))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What the server holds of each seat at the deal (<see cref="SamLocPrices.MaximumLoss"/>).</summary>
    public long MaximumLoss(long stake, int players) => Prices.MaximumLoss(stake, players);

    /// <summary>Whether <paramref name="cards"/> hold <paramref name="count"/> cards of one rank above <paramref name="rank"/>.</summary>
    private protected static bool HasRankAbove(CardSet cards, int rank, int count)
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

    /// <summary>
    /// Whether <paramref name="cards"/> hold a straight of <paramref name="length"/> cards starting at a value above
    /// <paramref name="lowValue"/>. Values as a straight reads them: the two is 2, right after the ace read low (1), and the ace
    /// is 14 above the king; a straight above a value of 1 or more starts at 2 at the lowest, so it never holds the ace read low.
    /// </summary>
    private protected static bool HasStraightAbove(CardSet cards, int lowValue, int length)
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

/// <summary>
/// What a variant of Sâm charges, in cards ("Mỗi lá bài được tính bằng 1 lần tiền cược"): the family's settlement
/// (<see cref="Settlement"/>) reads its numbers. <see cref="MaximumBillInCards"/> is STATED, not derived: the most a seat
/// can owe under these numbers and the variant's table of plays, which the variant's own tests prove on every way to owe
/// (MaximumLossTests for FoursOnly). The server holds it at the deal (<see cref="MaximumLoss"/>), and a seat that would owe
/// more cannot be built (<see cref="SeatSettlement"/>): new numbers without their proof stop at the settlement, before any
/// money moves.
/// </summary>
public sealed record SamLocPrices
{
    /// <param name="neverPlayedCards">A loser that never played ("Cóng"), in place of its cards left.</param>
    /// <param name="cardsPerHeldTwo">Each two a loser still holds, on top of its count ("Thối 2").</param>
    /// <param name="cardsPerHeldTwoNeverPlayed">Each two a loser that never played holds, on top of <paramref name="neverPlayedCards"/>.</param>
    /// <param name="cardsPerHeldFour">Each four of a kind a loser still holds, on top of its count; zero where a four held costs nothing.</param>
    /// <param name="cardsPerHeldFourNeverPlayed">Each four of a kind a loser that never played holds, on top of <paramref name="neverPlayedCards"/>; zero where it costs nothing.</param>
    /// <param name="cardsPerChoppedTwo">Each two chopped, owed by the seat that played it to the chopper.</param>
    /// <param name="wentOutOnTwoCards">What the seat that went out on a two pays each other seat.</param>
    /// <param name="gatekeeperCards">What the gatekeeper pays for each loser ("Báo 1").</param>
    /// <param name="samCards">A declaration that went through, from each other seat; as much for each other seat from a declarer that is blocked.</param>
    /// <param name="instantWinCards">A win at the deal, from each other seat.</param>
    /// <param name="maximumBillInCards">The most a seat can owe for two, three, four and five seats, in that order, as the variant's tests prove it.</param>
    public SamLocPrices(
        int neverPlayedCards,
        int cardsPerHeldTwo,
        int cardsPerHeldTwoNeverPlayed,
        int cardsPerHeldFour,
        int cardsPerHeldFourNeverPlayed,
        int cardsPerChoppedTwo,
        int wentOutOnTwoCards,
        int gatekeeperCards,
        int samCards,
        int instantWinCards,
        ImmutableArray<int> maximumBillInCards)
    {
        NeverPlayedCards = Positive(neverPlayedCards, nameof(neverPlayedCards));
        CardsPerHeldTwo = Positive(cardsPerHeldTwo, nameof(cardsPerHeldTwo));
        CardsPerHeldTwoNeverPlayed = Positive(cardsPerHeldTwoNeverPlayed, nameof(cardsPerHeldTwoNeverPlayed));
        CardsPerHeldFour = NotNegative(cardsPerHeldFour, nameof(cardsPerHeldFour));
        CardsPerHeldFourNeverPlayed = NotNegative(cardsPerHeldFourNeverPlayed, nameof(cardsPerHeldFourNeverPlayed));
        CardsPerChoppedTwo = Positive(cardsPerChoppedTwo, nameof(cardsPerChoppedTwo));
        WentOutOnTwoCards = Positive(wentOutOnTwoCards, nameof(wentOutOnTwoCards));
        GatekeeperCards = Positive(gatekeeperCards, nameof(gatekeeperCards));
        SamCards = Positive(samCards, nameof(samCards));
        InstantWinCards = Positive(instantWinCards, nameof(instantWinCards));
        if (maximumBillInCards.IsDefault || maximumBillInCards.Length != Deal.MaximumPlayers - Deal.MinimumPlayers + 1 || maximumBillInCards.Any(cards => cards < 1))
        {
            throw new ArgumentException($"One maximum bill above zero for each number of seats from {Deal.MinimumPlayers} to {Deal.MaximumPlayers}.", nameof(maximumBillInCards));
        }

        MaximumBills = maximumBillInCards;
    }

    public int NeverPlayedCards { get; }

    public int CardsPerHeldTwo { get; }

    public int CardsPerHeldTwoNeverPlayed { get; }

    public int CardsPerHeldFour { get; }

    public int CardsPerHeldFourNeverPlayed { get; }

    public int CardsPerChoppedTwo { get; }

    public int WentOutOnTwoCards { get; }

    public int GatekeeperCards { get; }

    public int SamCards { get; }

    public int InstantWinCards { get; }

    private ImmutableArray<int> MaximumBills { get; }

    /// <summary>
    /// The most a seat can OWE in a round of <paramref name="players"/> seats, in cards — its end-of-round bill and its chop
    /// debts together — whatever is dealt and however the round is played.
    /// </summary>
    public int MaximumBillInCards(int players)
    {
        RequirePlayers(players);
        return MaximumBills[players - Deal.MinimumPlayers];
    }

    /// <summary>
    /// The most a player can lose in one round of <paramref name="players"/> seats at this stake — what the server holds at
    /// the deal so that everything a seat owes is paid: <see cref="MaximumBillInCards"/> stakes. What a seat RECEIVES is
    /// not counted against it: the hold covers the worst case.
    /// </summary>
    public long MaximumLoss(long stake, int players)
    {
        RequireStake(stake, players);
        return MaximumBillInCards(players) * stake;
    }

    /// <summary>
    /// What a loser's twos and fours of a kind cost on top of its count, or on top of <see cref="NeverPlayedCards"/> when it
    /// <paramref name="neverPlayed"/>: <see cref="CardsPerHeldTwo"/> and <see cref="CardsPerHeldFour"/> for each, or their
    /// never-played prices. Four twos win at the deal, so a hand of a round played holds no four of twos.
    /// </summary>
    public int HeldExtraInCards(CardSet hand, bool neverPlayed)
    {
        var perFour = neverPlayed ? CardsPerHeldFourNeverPlayed : CardsPerHeldFour;
        return (hand.CountOfRank(Card.TwoRank) * (neverPlayed ? CardsPerHeldTwoNeverPlayed : CardsPerHeldTwo))
            + (perFour == 0 ? 0 : FoursOfAKindIn(hand) * perFour);
    }

    /// <summary>How many fours of a kind <paramref name="hand"/> holds.</summary>
    public static int FoursOfAKindIn(CardSet hand)
    {
        var fours = 0;
        for (var rank = Card.LowestRank; rank <= Card.TwoRank; rank++)
        {
            fours += hand.CountOfRank(rank) == Card.SuitCount ? 1 : 0;
        }

        return fours;
    }

    internal static void RequirePlayers(int players)
    {
        if (players is < Deal.MinimumPlayers or > Deal.MaximumPlayers)
        {
            throw new ArgumentOutOfRangeException(nameof(players), players, $"A round has {Deal.MinimumPlayers} to {Deal.MaximumPlayers} players.");
        }
    }

    // A stake so large that the bills of a table could not be paid in JavaScript-safe amounts is a configuration error.
    internal void RequireStake(long stake, int players)
    {
        RequirePlayers(players);
        if (stake < 1 || stake > MoneyLimits.MaxAbsoluteAmount / (MaximumBillInCards(players) * (players - 1)))
        {
            throw new ArgumentOutOfRangeException(
                nameof(stake), stake, $"The stake is at least 1 and small enough for {players - 1} bills of {MaximumBillInCards(players)} cards to stay JavaScript-safe.");
        }
    }

    private static int Positive(int cards, string name) =>
        cards > 0 ? cards : throw new ArgumentOutOfRangeException(name, cards, "A price is above zero.");

    private static int NotNegative(int cards, string name) =>
        cards >= 0 ? cards : throw new ArgumentOutOfRangeException(name, cards, "A price is zero or above.");
}
