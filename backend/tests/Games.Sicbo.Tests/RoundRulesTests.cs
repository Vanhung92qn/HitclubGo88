using Platform.Core.Ledger;

namespace Games.Sicbo.Tests;

/// <summary>
/// Settling against the house: worked examples computed by hand from the rules image, then properties over 20,000 random
/// rounds whose expected returns come from the paytable oracle's arithmetic, never from the settlement itself.
/// </summary>
public sealed class RoundRulesTests
{
    private const long PlayerA = 11;
    private const long PlayerB = 22;
    private const long PlayerC = 33;

    private static readonly Dice TwoTwoFive = new(2, 5, 2);

    private static readonly PlacedBet[] MixedBets =
    [
        new(1, PlayerA, 4, 10_000),  // Xỉu: 9 → back 2×
        new(2, PlayerA, 3, 5_000),   // Tài: lost
        new(3, PlayerB, 6, 1_000),   // Đôi 2: two 2s → back 11×
        new(4, PlayerB, 44, 2_000),  // Tổng 9 → back 7×
        new(5, PlayerC, 34, 3_000),  // 1 mặt 2: on two dice → back 3×
        new(6, PlayerC, 13, 1_000),  // Bộ ba 2: lost
    ];

    [Fact]
    public void Each_bet_gets_back_its_stake_times_the_rate_of_its_gate_and_a_loser_nothing()
    {
        var outcome = RoundRules.Settle(MixedBets, TwoTwoFive, null);

        Assert.Equal([20_000, 0, 11_000, 14_000, 9_000, 0], outcome.Bets.Select(bet => bet.Returned));
        Assert.Equal(
            [new PlayerOutcome(PlayerA, 15_000, 20_000), new PlayerOutcome(PlayerB, 3_000, 25_000), new PlayerOutcome(PlayerC, 4_000, 9_000)],
            outcome.Players);
        Assert.Equal(22_000, outcome.TotalStake);
        Assert.Equal(54_000, outcome.TotalReturned);
        Assert.Equal(-32_000, outcome.HouseNet);
        Assert.Equal([2, 4, 6, 25, 34, 37, 44], outcome.WinningGates);
    }

    [Fact]
    public void The_bonus_multiplies_only_the_bets_on_its_gate()
    {
        // Tổng 9 ×10: 2,000 × 7 × 10 = 140,000 (the image's formula: stake × rate × multiplier).
        var outcome = RoundRules.Settle(MixedBets, TwoTwoFive, new RoundBonus(44, 10));

        Assert.Equal([20_000, 0, 11_000, 140_000, 9_000, 0], outcome.Bets.Select(bet => bet.Returned));
        Assert.Equal(180_000, outcome.TotalReturned);
        Assert.Equal(-158_000, outcome.HouseNet);
        Assert.Equal(new RoundBonus(44, 10), outcome.Bonus);
    }

    [Fact]
    public void The_rules_images_example_pays_two_hundred_thousand()
    {
        // help_info_nhanthuong.png: 10K on Tài, Tài wins with ×10 ⇒ 10K × 2 × 10 = 200K.
        var outcome = RoundRules.Settle([new PlacedBet(1, PlayerA, 3, 10_000)], new Dice(6, 5, 3), new RoundBonus(3, 10));
        Assert.Equal(200_000, outcome.TotalReturned);
    }

    [Fact]
    public void A_bonus_on_a_gate_the_dice_do_not_win_is_refused()
    {
        Assert.Throws<ArgumentException>(() => RoundRules.Settle(MixedBets, TwoTwoFive, new RoundBonus(3, 2)));
    }

    [Fact]
    public void Bets_out_of_order_or_out_of_range_are_refused()
    {
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new(2, PlayerA, 1, 1_000), new(1, PlayerA, 1, 1_000)], TwoTwoFive, null));
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new(1, PlayerA, 1, 1_000), new(1, PlayerA, 2, 1_000)], TwoTwoFive, null));
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new(1, PlayerA, 1, 0)], TwoTwoFive, null));
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new(1, PlayerA, 1, MoneyLimits.MaxAbsoluteAmount + 1)], TwoTwoFive, null));
        Assert.ThrowsAny<ArgumentException>(() => RoundRules.Settle([new(1, PlayerA, 53, 1_000)], TwoTwoFive, null));
    }

    [Fact]
    public void A_return_beyond_the_javascript_safe_range_is_refused_not_wrapped()
    {
        var amount = (MoneyLimits.MaxAbsoluteAmount / 181) + 1;
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new(1, PlayerA, 12, amount)], new Dice(1, 1, 1), null));
        Assert.Equal(MoneyLimits.MaxAbsoluteAmount / 181 * 181, RoundRules.Settle([new(1, PlayerA, 12, amount - 1)], new Dice(1, 1, 1), null).TotalReturned);
        // Beyond long itself: 2^53 − 1 × 181 × 88 must be refused, never wrapped round into a small or negative return.
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([new(1, PlayerA, 12, MoneyLimits.MaxAbsoluteAmount)], new Dice(1, 1, 1), new RoundBonus(12, 88)));
        Assert.Equal((Int128)1_000 * 181 * 88, RoundRules.MostReturned(12, 1_000));
        Assert.Equal((Int128)1_000 * 4 * 88, RoundRules.MostReturned(33, 1_000));
    }

    [Fact]
    public void Random_rounds_balance_to_the_coin_and_pay_each_bet_its_rate()
    {
        var random = new Random(407);
        for (var round = 0; round < 20_000; round++)
        {
            var dice = new Dice(random.Next(1, 7), random.Next(1, 7), random.Next(1, 7));
            var winning = Gates.Winning(dice);
            RoundBonus? bonus = random.Next(3) == 0 ? new RoundBonus(winning[random.Next(winning.Count)], BonusMultipliers.All[random.Next(4)]) : null;
            var bets = Enumerable.Range(1, random.Next(0, 40))
                .Select(id => new PlacedBet(id, random.Next(1, 6), random.Next(1, 53), random.Next(1, 1_000_000)))
                .ToArray();

            var outcome = RoundRules.Settle(bets, dice, bonus);

            Assert.Equal(outcome.TotalStake, outcome.TotalReturned + outcome.HouseNet);
            Assert.Equal(bets.Sum(bet => bet.Amount), outcome.TotalStake);
            Assert.Equal(outcome.TotalStake, outcome.Players.Sum(player => player.Stake));
            Assert.Equal(outcome.TotalReturned, outcome.Players.Sum(player => player.Returned));
            foreach (var result in outcome.Bets)
            {
                var multiple = Paytable.ReturnMultiple(Gates.Of(result.GateId), dice);
                var bonusMultiplier = bonus is { } given && given.GateId == result.GateId ? given.Multiplier : 1;
                Assert.Equal(result.Amount * multiple * bonusMultiplier, result.Returned);
                Assert.Equal(winning.Contains(result.GateId), result.Returned > 0);
            }
        }
    }

    [Fact]
    public void A_raised_gate_pays_the_rate_the_round_stored_and_a_losing_one_still_pays_nothing()
    {
        // Đôi 2 (gate 6) raised 11 → 33, Bộ ba 2 (gate 13) raised 181 → 362 but the dice do not make it.
        RaisedGate[] raised =
        [
            new(6, 11, 33, GateBonusBadge.Tripled),
            new(13, 181, 362, GateBonusBadge.Doubled),
        ];

        var outcome = RoundRules.Settle(MixedBets, TwoTwoFive, null, raised);

        Assert.Equal([20_000, 0, 33_000, 14_000, 9_000, 0], outcome.Bets.Select(bet => bet.Returned));
        Assert.Equal(raised, outcome.Raised);
        Assert.NotSame(raised, outcome.Raised);
        Assert.Equal(22_000, outcome.TotalStake);
        Assert.Equal(76_000, outcome.TotalReturned);
    }

    [Fact]
    public void Settling_reads_the_stored_rate_even_when_it_is_not_what_the_table_would_draw_today()
    {
        // A round stored at the close keeps its own numbers: 11 → 17 is the ladder's smallest step, and settlement pays
        // 17 because the ROUND says so, not because anything recomputes it.
        var bets = new PlacedBet[] { new(1, PlayerA, 6, 1_000) };

        Assert.Equal(17_000, RoundRules.Settle(bets, TwoTwoFive, null, [new RaisedGate(6, 11, 17, GateBonusBadge.None)]).Bets[0].Returned);
        Assert.Equal(11_000, RoundRules.Settle(bets, TwoTwoFive, null).Bets[0].Returned);
        Assert.Empty(RoundRules.Settle(bets, TwoTwoFive, null).Raised);
    }

    [Fact]
    public void A_round_carries_one_bonus_or_the_other_never_both_and_never_raises_a_gate_twice()
    {
        RaisedGate[] one = [new(6, 11, 22, GateBonusBadge.Doubled)];

        Assert.Throws<ArgumentException>(() => RoundRules.Settle(MixedBets, TwoTwoFive, new RoundBonus(6, 10), one));
        Assert.Throws<ArgumentException>(() => RoundRules.Settle(MixedBets, TwoTwoFive, null, [.. one, new RaisedGate(6, 11, 33, GateBonusBadge.Tripled)]));

        // Out of order too: a store that reads its rows unsorted is caught here, not in the ledger.
        Assert.Throws<ArgumentException>(
            () => RoundRules.Settle(MixedBets, TwoTwoFive, null, [new RaisedGate(13, 181, 362, GateBonusBadge.Doubled), .. one]));

        // "Cược một mặt" pays 2, 3 or 4 by how many dice show the face: one raised rate cannot say which rung.
        Assert.Throws<ArgumentException>(() => RoundRules.Settle(MixedBets, TwoTwoFive, null, [new RaisedGate(34, 2, 4, GateBonusBadge.Doubled)]));
    }

    [Fact]
    public void The_most_a_gate_can_return_follows_the_versions_own_bonus_and_the_table_holds_for_every_version()
    {
        // Bộ ba at Dragon's ceiling: 2,500,000 × 181. Tài Phú's toad multiplies it by 88, Super's raise by 3, and a
        // version with no bonus leaves it alone — the limits table itself is checked against the worst of them.
        const long stake = 2_500_000;

        Assert.Equal((Int128)stake * 181, RoundRules.MostReturned(12, stake, 1));
        Assert.Equal((Int128)stake * 181 * 3, RoundRules.MostReturned(12, stake, GateBonusSteps.HighestMultiple));
        Assert.Equal((Int128)stake * 181 * 88, RoundRules.MostReturned(12, stake, BonusMultipliers.Highest));
        Assert.Equal(88, RoundRules.HighestBonusMultiple);
        Assert.Equal(RoundRules.MostReturned(12, stake, 88), RoundRules.MostReturned(12, stake));
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundRules.MostReturned(12, stake, 0));

        // A single face still returns four at best, whatever the bonus: the ladder's top rung.
        Assert.Equal((Int128)stake * 4 * 3, RoundRules.MostReturned(34, stake, 3));
    }

    [Fact]
    public void The_rich_gates_are_drawn_without_the_dice_so_no_result_can_steer_them()
    {
        // The draw's signature takes no Dice at all: the same source gives the same gates whatever the round rolls,
        // including a round whose result an admin set. Proven here over every roll, with the draw made once.
        var raised = GateBonusDraw.Draw(GateBonusOdds.Super, new BonusTests.ScriptedSource([.. Scripted()]));
        Assert.NotEmpty(raised);

        var checkedRolls = 0;
        foreach (var dice in PaytableTests.AllRolls())
        {
            var again = GateBonusDraw.Draw(GateBonusOdds.Super, new BonusTests.ScriptedSource([.. Scripted()]));
            Assert.Equal(raised, again);
            // And settling the very same stored gates under this roll never changes what was raised.
            Assert.Equal(raised, RoundRules.Settle([new PlacedBet(1, PlayerA, 6, 1_000)], dice, null, raised).Raised);
            checkedRolls++;
        }

        Assert.Equal(216, checkedRolls);

        static IEnumerable<int> Scripted()
        {
            // Gate 5 rises on the middle step, every other gate that can rise misses.
            yield return 0;
            yield return 50;
            for (var i = 0; i < 41; i++)
            {
                yield return 9_999;
            }
        }
    }
}
