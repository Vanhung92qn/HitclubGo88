using Platform.Core.Ledger;

namespace Games.XocDia.Tests;

public sealed class RoundRulesTests
{
    [Fact]
    public void The_round_balances_to_the_coin_over_every_result()
    {
        // Several increments, some on the same (player, gate), some on different — aggregation and flooring both in play.
        var bets = new List<PlacedBet>
        {
            new(1, 1, (int)Gate.Even, 101),
            new(2, 1, (int)Gate.Even, 101),
            new(3, 1, (int)Gate.FourRed, 100),
            new(4, 2, (int)Gate.Odd, 200),
            new(5, 2, (int)Gate.DoublePair, 333),
        };

        foreach (var coins in AllResults.Outcomes())
        {
            var outcome = RoundRules.Settle(bets, coins);

            // Σ stake − Σ returned = HouseNet, exactly, in integers: no coin appears or disappears.
            Assert.Equal(outcome.TotalStake, outcome.TotalReturned + outcome.HouseNet);
            Assert.Equal(bets.Sum(b => b.Amount), outcome.TotalStake);
            Assert.Equal(outcome.Positions.Sum(p => p.Returned), outcome.TotalReturned);
            Assert.Equal(outcome.Positions.Sum(p => p.Stake), outcome.TotalStake);
        }
    }

    [Fact]
    public void Increments_on_a_gate_are_one_position_floored_once()
    {
        // Two 101 chips on Chẵn at rt=0 (Chẵn wins): the position is 202, floored once → 399. Flooring each increment
        // would pay 199 + 199 = 398 and quietly keep a coin from the player.
        var bets = new List<PlacedBet>
        {
            new(1, 7, (int)Gate.Even, 101),
            new(2, 7, (int)Gate.Even, 101),
            new(3, 7, (int)Gate.FourRed, 100),
        };

        var outcome = RoundRules.Settle(bets, WithWhiteCount(0));

        // Positions sorted by gate eid: FourRed(0) then Even(2); the two 101 chips on Even folded into one 202.
        Assert.Equal(
            [new GateResult(7, (int)Gate.FourRed, 100, 1584), new GateResult(7, (int)Gate.Even, 202, 399)],
            outcome.Positions);
        Assert.Equal(302, outcome.TotalStake);
        Assert.Equal(1983, outcome.TotalReturned);
        Assert.Equal(-1681, outcome.HouseNet);
        var player = Assert.Single(outcome.Players);
        Assert.Equal(new PlayerOutcome(7, 302, 1983), player);
        Assert.Equal(1681, player.Net);
    }

    [Fact]
    public void A_winning_position_returns_floored_and_a_losing_one_nothing()
    {
        var coins = WithWhiteCount(2); // Chẵn and Sấp Đôi win; everything else loses.
        var bets = new List<PlacedBet>
        {
            new(1, 1, (int)Gate.Even, 1000),       // 1000 × 1.98 = 1980
            new(2, 1, (int)Gate.DoublePair, 1000), // 1000 × 2.64 = 2640
            new(3, 1, (int)Gate.Odd, 1000),        // loses
            new(4, 1, (int)Gate.FourRed, 1000),    // loses
        };

        var outcome = RoundRules.Settle(bets, coins);

        // Positions are sorted by gate eid: FourRed(0) lose, Even(2) win 1980, Odd(5) lose, DoublePair(6) win 2640.
        Assert.Equal([(int)Gate.FourRed, (int)Gate.Even, (int)Gate.Odd, (int)Gate.DoublePair], outcome.Positions.Select(p => p.GateId));
        Assert.Equal([0, 1980, 0, 2640], outcome.Positions.Select(p => p.Returned));
        Assert.Equal([(int)Gate.Even, (int)Gate.DoublePair], outcome.WinningGates);
        Assert.Equal(4000, outcome.TotalStake);
        Assert.Equal(4620, outcome.TotalReturned);
        Assert.Equal(-620, outcome.HouseNet);
    }

    [Theory]
    [InlineData(100, 198)]   // 100 × 1.98 = 198.00 → 198, no remainder
    [InlineData(101, 199)]   // 101 × 1.98 = 199.98 → 199, 0.98 stays with the house
    [InlineData(1, 1)]       // 1 × 1.98 = 1.98 → 1
    [InlineData(50, 99)]     // 50 × 1.98 = 99.00 → 99
    public void The_rounding_remainder_stays_with_the_house(long stake, long returned)
    {
        var outcome = RoundRules.Settle([new PlacedBet(1, 1, (int)Gate.Even, stake)], WithWhiteCount(0));

        Assert.Equal(returned, outcome.Positions[0].Returned);
        Assert.Equal(stake - returned, outcome.HouseNet);
        // Flooring never pays more than the exact fraction: returned × 10000 ≤ stake × bps.
        Assert.True(returned * Paytable.BasisPointScale <= stake * Paytable.WinningReturnBasisPoints(Gate.Even));
    }

    [Fact]
    public void A_four_of_a_kind_pays_fifteen_point_eight_four_times_floored()
    {
        Assert.Equal(15, RoundRules.Settle([new PlacedBet(1, 1, (int)Gate.FourWhite, 1)], WithWhiteCount(4)).Positions[0].Returned);
        Assert.Equal(1584, RoundRules.Settle([new PlacedBet(1, 1, (int)Gate.FourRed, 100)], WithWhiteCount(0)).Positions[0].Returned);
    }

    [Fact]
    public void Every_gate_in_one_round_settles_against_the_result()
    {
        var coins = WithWhiteCount(2);
        var bets = Gates.All.Select((gate, i) => new PlacedBet(i + 1, 1, (int)gate, 1000)).ToList();
        var outcome = RoundRules.Settle(bets, coins);

        Assert.Equal(Gates.Count, outcome.Positions.Count);
        foreach (var position in outcome.Positions)
        {
            var wins = Gates.Wins(Gates.Of(position.GateId), 2);
            Assert.Equal(wins ? (long)RoundRules.MostReturned(position.GateId, 1000) : 0, position.Returned);
        }

        Assert.Equal(1980L + 2640, outcome.TotalReturned);
    }

    [Fact]
    public void Players_and_positions_are_sorted_and_aggregated()
    {
        var coins = WithWhiteCount(0); // 4 Đỏ and Chẵn win.
        var bets = new List<PlacedBet>
        {
            new(1, 9, (int)Gate.Even, 100),    // player 9: 100 × 1.98 = 198
            new(2, 7, (int)Gate.FourRed, 100), // player 7: 100 × 15.84 = 1584
            new(3, 7, (int)Gate.FourRed, 50),  // player 7: same gate, position 150 → 2376
            new(4, 7, (int)Gate.Odd, 200),     // player 7: loses
        };

        var outcome = RoundRules.Settle(bets, coins);

        // Positions sorted by (player, gate); player 7's two FourRed chips folded into one position of 150.
        Assert.Equal(
            [
                new GateResult(7, (int)Gate.FourRed, 150, 2376),
                new GateResult(7, (int)Gate.Odd, 200, 0),
                new GateResult(9, (int)Gate.Even, 100, 198),
            ],
            outcome.Positions);
        Assert.Equal([new PlayerOutcome(7, 350, 2376), new PlayerOutcome(9, 100, 198)], outcome.Players);
    }

    [Fact]
    public void Bets_must_be_in_placement_order()
    {
        var bets = new List<PlacedBet> { new(2, 1, (int)Gate.Even, 100), new(1, 1, (int)Gate.Odd, 100) };
        Assert.Throws<ArgumentException>(() => RoundRules.Settle(bets, WithWhiteCount(0)));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-5L)]
    [InlineData(MoneyLimits.MaxAbsoluteAmount + 1)]
    public void An_amount_out_of_range_is_rejected(long amount) =>
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new PlacedBet(1, 1, (int)Gate.Even, amount)], WithWhiteCount(0)));

    [Theory]
    [InlineData(-1)]
    [InlineData(7)]
    public void A_gate_out_of_range_is_rejected(int gateId) =>
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new PlacedBet(1, 1, gateId, 100)], WithWhiteCount(0)));

    [Fact]
    public void A_return_over_the_javascript_safe_range_is_rejected()
    {
        // The stake is safe, but 1.98 × it is not — the win would be unrepresentable on the wire.
        var huge = MoneyLimits.MaxAbsoluteAmount;
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new PlacedBet(1, 1, (int)Gate.Even, huge)], WithWhiteCount(0)));
    }

    [Fact]
    public void Most_returned_is_the_winning_return_floored()
    {
        Assert.Equal(15, (long)RoundRules.MostReturned((int)Gate.FourRed, 1));
        Assert.Equal(1980, (long)RoundRules.MostReturned((int)Gate.Even, 1000));
        Assert.Equal(264, (long)RoundRules.MostReturned((int)Gate.DoublePair, 100));
    }

    [Fact]
    public void An_empty_round_returns_and_keeps_nothing()
    {
        var outcome = RoundRules.Settle([], WithWhiteCount(2));
        Assert.Equal(0, outcome.TotalStake);
        Assert.Equal(0, outcome.TotalReturned);
        Assert.Equal(0, outcome.HouseNet);
        Assert.Empty(outcome.Players);
        Assert.Empty(outcome.Positions);
        Assert.Equal([(int)Gate.Even, (int)Gate.DoublePair], outcome.WinningGates);
    }

    private static Coins WithWhiteCount(int rt)
    {
        var faces = new CoinFace[4];
        for (var i = 0; i < 4; i++)
        {
            faces[i] = i < rt ? CoinFace.White : CoinFace.Red;
        }

        return new Coins(faces[0], faces[1], faces[2], faces[3]);
    }
}
