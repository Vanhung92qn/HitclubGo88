using Games.TaiXiu.Md5;
using Platform.Core.Ledger;

namespace Games.TaiXiu.Tests.Md5;

/// <summary>
/// Tài Xỉu MD5 settles with no balancing (the owner, 2026-12-12): the house takes every side, a winning bet returns 1.98
/// times its stake, a losing one nothing. The return to player is exact over the 216 dice; a seeded simulation is the second
/// check, its tolerance five standard errors.
/// </summary>
public sealed class Md5SettlementTests
{
    [Fact]
    public void A_winning_bet_returns_198_percent_of_its_stake_and_a_losing_one_nothing()
    {
        var outcome = Md5Settlement.Resolve([Bet(1, 10, Side.Tai, 10_000), Bet(2, 11, Side.Xiu, 50_000)], new Dice(4, 4, 3));

        Assert.Equal(Side.Tai, outcome.Winner);
        Assert.Equal([19_800L, 0L], outcome.Bets.Select(bet => bet.Returned));
        Assert.Equal(60_000, outcome.TotalStake);
        Assert.Equal(19_800, outcome.TotalReturned);
        Assert.Equal(40_200, outcome.HouseNet);
        Assert.Equal([(10L, 9_800L), (11L, -50_000L)], outcome.Players.Select(player => (player.PlayerId, player.Net)));
    }

    [Fact]
    public void There_is_no_balancing_a_lone_winner_is_paid_in_full_by_the_house()
    {
        // TX 100 would refund the unmatched 1,000,000: here the house covers it and the round ends below zero for it.
        var outcome = Md5Settlement.Resolve([Bet(1, 10, Side.Xiu, 1_000_000)], new Dice(1, 2, 3));

        Assert.Equal(1_980_000, outcome.TotalReturned);
        Assert.Equal(-980_000, outcome.HouseNet);
    }

    [Fact]
    public void The_return_to_player_is_exactly_99_percent_on_each_side_over_the_216_dice()
    {
        const long stake = 1_000;
        foreach (var side in new[] { Side.Tai, Side.Xiu })
        {
            long returned = 0;
            var rounds = 0;
            foreach (var dice in AllDice())
            {
                returned += Md5Settlement.Resolve([Bet(1, 1, side, stake)], dice).TotalReturned;
                rounds++;
            }

            Assert.Equal(216, rounds);

            // 108 of the 216 dice win either side; 108 × 1,980 = 0.99 × 216 × 1,000.
            Assert.Equal(108 * 1_980, returned);
            Assert.Equal(99 * rounds * stake, returned * 100);
        }
    }

    [Fact]
    public void A_seeded_simulation_agrees_with_the_exact_return_within_five_standard_errors()
    {
        // Each round is 1.98 or 0 per unit with p = 1/2: standard deviation 0.99 per round.
        const int rounds = 100_000;
        const long stake = 10_000;
        var random = new Random(20261212);
        long returned = 0;
        for (var i = 0; i < rounds; i++)
        {
            var dice = new Dice(random.Next(1, 7), random.Next(1, 7), random.Next(1, 7));
            var side = random.Next(2) == 0 ? Side.Tai : Side.Xiu;
            returned += Md5Settlement.Resolve([Bet(1, 1, side, stake)], dice).TotalReturned;
        }

        var rtp = (double)returned / (rounds * stake);
        var standardError = 0.99 / Math.Sqrt(rounds);
        Assert.InRange(rtp, 0.99 - (5 * standardError), 0.99 + (5 * standardError));
    }

    [Fact]
    public void Each_bet_is_settled_alone_so_both_sides_of_one_player_add_up()
    {
        var outcome = Md5Settlement.Resolve([Bet(1, 10, Side.Tai, 1_000), Bet(2, 10, Side.Xiu, 1_000)], new Dice(6, 6, 6));

        var player = Assert.Single(outcome.Players);
        Assert.Equal(2_000, player.Stake);
        Assert.Equal(1_980, player.Returned);
        Assert.Equal(-20, player.Net);
    }

    [Fact]
    public void The_return_is_floored_and_the_remainder_stays_with_the_house_to_the_coin()
    {
        // 1.98 × 75 = 148.5: the bet returns 148 and the house keeps the half coin; nothing evaporates.
        var outcome = Md5Settlement.Resolve([Bet(1, 10, Side.Tai, 75), Bet(2, 11, Side.Tai, 1), Bet(3, 12, Side.Xiu, 33)], new Dice(5, 5, 5));

        Assert.Equal([148L, 1L, 0L], outcome.Bets.Select(bet => bet.Returned));
        Assert.Equal(outcome.TotalStake, outcome.TotalReturned + outcome.HouseNet);
    }

    [Fact]
    public void Bets_out_of_order_or_out_of_range_are_refused()
    {
        var dice = new Dice(1, 1, 1);
        Assert.Throws<ArgumentException>(() => Md5Settlement.Resolve([Bet(2, 1, Side.Tai, 1), Bet(1, 1, Side.Tai, 1)], dice));
        Assert.Throws<ArgumentException>(() => Md5Settlement.Resolve([Bet(1, 1, Side.Tai, 0)], dice));
        Assert.Throws<ArgumentException>(() => Md5Settlement.Resolve([Bet(1, 1, (Side)3, 1)], dice));

        // A return no wallet could hold: refused before any money moves.
        Assert.Throws<ArgumentException>(() => Md5Settlement.Resolve([Bet(1, 1, Side.Xiu, MoneyLimits.MaxAbsoluteAmount)], dice));
    }

    private static PlacedBet Bet(long id, long player, Side side, long amount) => new(id, player, side, amount);

    private static IEnumerable<Dice> AllDice()
    {
        for (var a = 1; a <= 6; a++)
        {
            for (var b = 1; b <= 6; b++)
            {
                for (var c = 1; c <= 6; c++)
                {
                    yield return new Dice(a, b, c);
                }
            }
        }
    }
}
