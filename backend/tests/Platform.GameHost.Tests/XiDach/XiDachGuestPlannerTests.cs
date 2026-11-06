using Games.XiDach;
using Platform.GameHost.Games.XiDach;
using Platform.Infrastructure.Games.XiDach;

namespace Platform.GameHost.Tests.XiDach;

/// <summary>
/// What a public table's guests do at its next opening (docs/THIET-KE-XI-HOANG-GIA.md §19.3, the owner's Q24 and Q26): none without a player, one
/// to three by the hour within the free seats, a name no longer held or too poor leaves, the newest go first, the names held and seated nowhere
/// come, and the bets are 1 to 20 stakes the wallet holds, shown 2 to 12 s into the betting.
/// </summary>
public sealed class XiDachGuestPlannerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 7, 13, 0, 0, TimeSpan.Zero);

    private static readonly XiDachTableRow Table = new(7, 422, XiDachTableKind.Public, null, 1_000, 2_000, 200_000, 1_000, 20_000, 5, false, 0);

    private static XiDachGuestSight Sight(int players, IReadOnlyList<XiDachGuestRow> seated, params long[] elsewhere) =>
        new(Table, players, seated, elsewhere.ToHashSet(), Now);

    private static XiDachGuestRow Guest(long id, long wallet = 10_000_000) => new(id, Now, wallet);

    [Fact]
    public void A_table_without_a_player_sends_every_guest_away()
    {
        var plan = XiDachGuestPlanner.Plan(Sight(0, [Guest(1), Guest(2)]), new HashSet<long> { 1, 2, 3 }, 1, new SeededSource(1));

        Assert.Equal([1L, 2L], plan.Leaving);
        Assert.Empty(plan.Coming);
        Assert.Empty(plan.Bets);
    }

    [Theory]
    [InlineData(0.28, 1)]
    [InlineData(0.50, 2)]
    [InlineData(0.80, 2)]
    [InlineData(1.00, 3)]
    public void The_hour_wants_one_to_three_guests(double fullness, int wanted) => Assert.Equal(wanted, XiDachGuestPlanner.Wanted(fullness));

    [Fact]
    public void Names_held_and_seated_nowhere_come_up_to_the_hour_and_the_free_seats()
    {
        // One player at the peak: three seats for guests. Name 9 sits at another table, names 1 and 2 here already.
        var plan = XiDachGuestPlanner.Plan(Sight(1, [Guest(1), Guest(2)], 9), new HashSet<long> { 1, 2, 3, 4, 9 }, 1, new SeededSource(2));

        Assert.Empty(plan.Leaving);
        var coming = Assert.Single(plan.Coming);
        Assert.Contains(coming.PlayerId, new long[] { 3, 4 });
        Assert.InRange(coming.WalletShown, 2_000_000, 20_000_000);
        Assert.Equal(0, coming.WalletShown % 1_000);

        // Three players leave room for one guest: the newest goes.
        var crowded = XiDachGuestPlanner.Plan(Sight(3, [Guest(1), Guest(2)]), new HashSet<long> { 1, 2, 3 }, 1, new SeededSource(3));
        Assert.Equal([2L], crowded.Leaving);
        Assert.Empty(crowded.Coming);
    }

    [Fact]
    public void A_guest_whose_stay_is_over_or_whose_wallet_ran_low_leaves()
    {
        var plan = XiDachGuestPlanner.Plan(Sight(1, [Guest(1), Guest(2, wallet: 9_999), Guest(3)]), new HashSet<long> { 2, 3 }, 1, new SeededSource(4));

        Assert.Equal([1L, 2L], plan.Leaving);
    }

    [Fact]
    public void Guests_bet_one_to_twenty_stakes_their_wallets_hold_shown_two_to_twelve_seconds_in()
    {
        var random = new SeededSource(422);
        var bets = new List<XiDachGuestBetPlan>();
        var rounds = 400;
        for (var round = 0; round < rounds; round++)
        {
            bets.AddRange(XiDachGuestPlanner.Plan(Sight(1, [Guest(1), Guest(2, wallet: 15_000)]), new HashSet<long> { 1, 2 }, 1, random).Bets);
        }

        // About 85 % of the rounds of each guest — the poorer one never beyond the 15,000 its wallet holds.
        Assert.InRange(bets.Count, (int)(2 * rounds * 0.78), (int)(2 * rounds * 0.92));
        Assert.All(bets, bet => Assert.InRange(bet.ShownAfter, XiDachGuestPlanner.EarliestShown, XiDachGuestPlanner.LatestShown));
        Assert.All(bets, bet => Assert.Equal(0, bet.Amount % 1_000));
        Assert.All(bets.Where(bet => bet.PlayerId == 1), bet => Assert.InRange(bet.Amount, 1_000, 20_000));
        Assert.All(bets.Where(bet => bet.PlayerId == 2), bet => Assert.InRange(bet.Amount, 1_000, 15_000));
        Assert.Contains(bets, bet => bet.Amount == 20_000);
    }

    [Theory]
    [InlineData(1_000, 2_000_000, 20_000_000)]
    [InlineData(100_000, 50_000_000, 500_000_000)]
    [InlineData(1_000_000, 500_000_000, 5_000_000_000)]
    public void A_guest_comes_with_a_wallet_of_its_table_s_tier(long stake, long least, long most)
    {
        var random = new SeededSource(7);
        var wallets = Enumerable.Range(0, 300).Select(_ => XiDachGuestPlanner.Wallet(stake, random)).ToList();

        Assert.All(wallets, wallet => Assert.InRange(wallet, least, most));
        Assert.Contains(wallets, wallet => wallet < least * 2);
        Assert.Contains(wallets, wallet => wallet > most / 2);
    }

    /// <summary>A seeded source (tests only).</summary>
    private sealed class SeededSource(int seed) : IRandomSource
    {
        private readonly Random _random = new(seed);

        public int NextBelow(int exclusiveMax) => _random.Next(exclusiveMax);
    }
}
