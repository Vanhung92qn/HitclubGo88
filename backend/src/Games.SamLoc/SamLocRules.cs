using System.Collections.Immutable;
using Platform.Core.Ledger;

namespace Games.SamLoc;

/// <summary>
/// The rules a round of Sâm is played under, where the variants differ: what the seats may play and what beats what — the
/// table of plays —, and what the round costs (<see cref="Prices"/>). A round is started with them (<see cref="Round.Start"/>),
/// carries them to its end, and its outcome is settled by them (<see cref="RoundOutcome.Rules"/>) — so a round cannot be
/// judged by one variant's table and priced by another's list. The variants are in their folders
/// (FoursOnly/FoursOnlyRules.cs); this level names none, and only this assembly makes one.
/// </summary>
public abstract class SamLocRules
{
    private protected SamLocRules(SamLocPrices prices)
    {
        ArgumentNullException.ThrowIfNull(prices);
        Prices = prices;
    }

    /// <summary>What the round costs, in cards, and the hold.</summary>
    public SamLocPrices Prices { get; }

    /// <summary>The shape these cards make under the variant, or null when it plays no such shape (no card at all included).</summary>
    public abstract Combination? Classify(CardSet cards);

    /// <summary>Whether <paramref name="play"/> may open a trick.</summary>
    public abstract bool CanLead(Combination play);

    /// <summary>Whether <paramref name="play"/> may be played on <paramref name="onTable"/>.</summary>
    public abstract bool Beats(Combination play, Combination onTable);

    /// <summary>
    /// Whether playing <paramref name="play"/> on <paramref name="onTable"/> is a chop: the seat that played
    /// <paramref name="onTable"/> then owes the chopper <see cref="SamLocPrices.ChopPriceInCards"/> of it. Only a play that
    /// <see cref="Beats"/> it, and never in a round where a seat declared Sâm (<see cref="Round"/>).
    /// </summary>
    public abstract bool IsChopOf(Combination play, Combination onTable);

    /// <summary>What the server holds of each seat at the deal (<see cref="SamLocPrices.MaximumLoss"/>).</summary>
    public long MaximumLoss(long stake, int players) => Prices.MaximumLoss(stake, players);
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
    /// <param name="cardsPerChoppedTwo">Each two chopped, owed by the seat that played it to the chopper.</param>
    /// <param name="wentOutOnTwoCards">What the seat that went out on a two pays each other seat.</param>
    /// <param name="gatekeeperCards">What the gatekeeper pays for each loser ("Báo 1").</param>
    /// <param name="samCards">A declaration that went through, from each other seat; as much for each other seat from a declarer that is blocked.</param>
    /// <param name="instantWinCards">A win at the deal, from each other seat.</param>
    /// <param name="maximumBillInCards">The most a seat can owe for two, three, four and five seats, in that order, as the variant's tests prove it.</param>
    public SamLocPrices(
        int neverPlayedCards,
        int cardsPerHeldTwo,
        int cardsPerChoppedTwo,
        int wentOutOnTwoCards,
        int gatekeeperCards,
        int samCards,
        int instantWinCards,
        ImmutableArray<int> maximumBillInCards)
    {
        NeverPlayedCards = Positive(neverPlayedCards, nameof(neverPlayedCards));
        CardsPerHeldTwo = Positive(cardsPerHeldTwo, nameof(cardsPerHeldTwo));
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

    /// <summary>What the seat whose twos are chopped owes the chopper, in cards: <see cref="CardsPerChoppedTwo"/> for each two.</summary>
    public int ChopPriceInCards(Combination chopped)
    {
        ArgumentNullException.ThrowIfNull(chopped);
        if (!chopped.IsSingleTwo && !chopped.IsPairOfTwos)
        {
            throw new ArgumentException($"Only a two or a pair of twos is chopped, not {chopped.Cards}.", nameof(chopped));
        }

        return chopped.Length * CardsPerChoppedTwo;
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
}
