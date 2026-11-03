using Platform.Core.Ledger;

namespace Games.Roulette.Tests;

/// <summary>Settling a round against the house, to the coin.</summary>
public sealed class RoundRulesTests
{
    private static PlacedBet Bet(long id, long player, int gate, long amount) => new(id, player, gate, amount);

    [Theory]
    [InlineData(GateGroup.Straight, 35)]
    [InlineData(GateGroup.Split, 17)]
    [InlineData(GateGroup.Street, 11)]
    [InlineData(GateGroup.Corner, 8)]
    [InlineData(GateGroup.Line, 5)]
    [InlineData(GateGroup.Column, 2)]
    [InlineData(GateGroup.Dozen, 2)]
    [InlineData(GateGroup.RedBlack, 1)]
    [InlineData(GateGroup.OddEven, 1)]
    [InlineData(GateGroup.LowHigh, 1)]
    public void The_owners_table_is_the_european_one(GateGroup group, int odds)
    {
        Assert.Equal(odds, Paytable.Odds(group));
        Assert.Equal(odds + 1, Paytable.ReturnMultiple(group));
    }

    [Fact]
    public void Every_gate_returns_exactly_36_of_every_37_it_takes()
    {
        // The exact odds, by listing every number: the stake comes back on Numbers.Count of 37 pockets.
        foreach (var gate in Gates.All)
        {
            var returned = Enumerable.Range(0, Wheel.Pockets)
                .Sum(number => RoundRules.Settle([Bet(1, 7, gate.Id, 1_000)], number).TotalReturned);
            Assert.Equal(36_000, returned);
        }
    }

    [Fact]
    public void A_straight_win_pays_thirty_five_and_the_stake()
    {
        var outcome = RoundRules.Settle([Bet(1, 7, Gates.StraightOf(17), 10_000)], 17);
        Assert.Equal(360_000, outcome.TotalReturned);
        Assert.Equal(350_000, outcome.Players.Single().Net);
        Assert.Equal(-350_000, outcome.HouseNet);
    }

    [Fact]
    public void Zero_loses_every_outside_bet()
    {
        int[] outside = [149, 150, 151, 152, 153, 154, 155, 156, 157, 158, 159, 160];
        var outcome = RoundRules.Settle([.. outside.Select((gate, i) => Bet(i + 1, 7, gate, 1_000))], 0);
        Assert.Equal(0, outcome.TotalReturned);
        Assert.Equal(12_000, outcome.HouseNet);
    }

    [Fact]
    public void A_bet_on_each_side_of_a_number_is_paid_by_each_gate_alone()
    {
        // 17 is black, odd, low: split 16-17 (gate 52), second dozen, black.
        var outcome = RoundRules.Settle(
            [Bet(1, 7, 52, 2_000), Bet(2, 7, 153, 3_000), Bet(3, 7, 156, 4_000), Bet(4, 8, 155, 5_000)],
            17);
        Assert.Equal(2_000 * 18, outcome.Bets[0].Returned);
        Assert.Equal(3_000 * 3, outcome.Bets[1].Returned);
        Assert.Equal(4_000 * 2, outcome.Bets[2].Returned);
        Assert.Equal(0, outcome.Bets[3].Returned);
        Assert.Equal(2_000 * 18 + 3_000 * 3 + 4_000 * 2 - 9_000, outcome.Players[0].Net);
        Assert.Equal(-5_000, outcome.Players[1].Net);
    }

    [Fact]
    public void Ten_thousand_random_rounds_balance_to_the_coin()
    {
        var random = new SeededSource(427);
        for (var round = 0; round < 10_000; round++)
        {
            var bets = new List<PlacedBet>();
            var count = random.NextBelow(40);
            for (var i = 0; i < count; i++)
            {
                var gate = Gates.All[random.NextBelow(Gates.Count)];
                bets.Add(Bet(i + 1, random.NextBelow(5), gate.Id, (random.NextBelow(500) + 1) * RoundRules.StakeUnit));
            }

            var number = Wheel.Spin(random);
            var outcome = RoundRules.Settle(bets, number);
            Assert.Equal(bets.Sum(bet => bet.Amount), outcome.TotalStake);
            Assert.Equal(outcome.Bets.Sum(bet => bet.Returned), outcome.TotalReturned);
            Assert.Equal(outcome.TotalStake, outcome.TotalReturned + outcome.HouseNet);
            Assert.Equal(outcome.TotalStake, outcome.Players.Sum(player => player.Stake));
            Assert.Equal(outcome.TotalReturned, outcome.Players.Sum(player => player.Returned));
            Assert.All(outcome.Bets, bet =>
            {
                var gate = Gates.Of(bet.GateId);
                var expected = gate.Numbers.Contains(number) ? bet.Amount * (Paytable.Odds(gate.Group) + 1) : 0;
                Assert.Equal(expected, bet.Returned);
            });
        }
    }

    [Theory]
    [InlineData(999)]
    [InlineData(1_500)]
    [InlineData(0)]
    public void An_amount_that_is_not_a_whole_number_of_chips_is_refused_loudly(long amount) =>
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([Bet(1, 7, 1, amount)], 0));

    [Fact]
    public void A_bet_on_a_gate_that_does_not_exist_is_refused_loudly() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundRules.Settle([Bet(1, 7, 38, 1_000)], 0));

    [Fact]
    public void Bets_out_of_order_are_refused() =>
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([Bet(2, 7, 1, 1_000), Bet(1, 7, 2, 1_000)], 0));

    [Fact]
    public void A_number_off_the_wheel_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundRules.Settle([], 37));

    [Fact]
    public void A_round_past_the_javascript_range_is_refused()
    {
        var huge = MoneyLimits.MaxAbsoluteAmount / 2 / RoundRules.StakeUnit * RoundRules.StakeUnit;
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([Bet(1, 7, 155, huge), Bet(2, 7, 156, huge), Bet(3, 7, 157, huge)], 1));
    }
}
