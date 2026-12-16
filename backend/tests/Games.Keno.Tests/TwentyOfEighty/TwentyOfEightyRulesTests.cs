using Games.Keno.TwentyOfEighty;

namespace Games.Keno.Tests.TwentyOfEighty;

/// <summary>Keno 2415's draw, gates, wire names, stakes, settlement and the admin's auto-lose lever.</summary>
public sealed class TwentyOfEightyRulesTests
{
    [Fact]
    public void A_fair_draw_is_twenty_different_balls_of_one_to_eighty()
    {
        var source = new TwentyOfEightySeededSource(2415);
        var seen = new int[TwentyOfEightyBalls.Count + 1];
        for (var round = 0; round < 2_000; round++)
        {
            var draw = TwentyOfEightyDraw.Random(source);
            Assert.Equal(TwentyOfEightyBalls.Drawn, draw.Order.Count);
            Assert.Equal(TwentyOfEightyBalls.Drawn, draw.Order.Distinct().Count());
            Assert.All(draw.Order, ball => Assert.InRange(ball, 1, TwentyOfEightyBalls.Count));
            Assert.Equal(draw.Order.Sum(), draw.Total);
            Assert.Equal(draw.Order.Count(b => b <= 40), draw.LowCount);
            foreach (var ball in draw.Order)
            {
                seen[ball]++;
            }
        }

        // 40,000 balls drawn: every one of the eighty turns up (about 500 times each).
        Assert.All(seen.Skip(1), count => Assert.InRange(count, 350, 650));
    }

    [Fact]
    public void The_draw_takes_its_balls_from_the_source_in_order()
    {
        // Always the first of what is left: 1, 2, … 20 in that order.
        var first = TwentyOfEightyDraw.Random(new TwentyOfEightyScriptedSource(new int[20]));
        Assert.Equal(Enumerable.Range(1, 20), first.Order);
        Assert.Equal(210, first.Total);

        // Always the last of what is left: 80 first; its swap leaves 1 last, which comes next and leaves 2 there, and so on.
        var last = TwentyOfEightyDraw.Random(new TwentyOfEightyScriptedSource([.. Enumerable.Range(0, 20).Select(i => 79 - i)]));
        Assert.Equal([80, .. Enumerable.Range(1, 19)], last.Order);
    }

    [Theory]
    [InlineData(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19 })]
    [InlineData(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21 })]
    [InlineData(new[] { 1, 1, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 })]
    [InlineData(new[] { 0, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 })]
    [InlineData(new[] { 81, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 })]
    public void Anything_but_twenty_different_balls_is_no_draw(int[] balls)
    {
        Assert.False(TwentyOfEightyDraw.TryFromOrder(balls, out _));
        Assert.Throws<ArgumentException>(() => TwentyOfEightyDraw.FromOrder(balls));
    }

    [Fact]
    public void A_set_result_keeps_its_balls_and_draws_their_order()
    {
        var balls = Enumerable.Range(41, 20).ToArray();
        var draw = TwentyOfEightyDraw.Shuffled(balls, new TwentyOfEightySeededSource(7));
        Assert.Equal(balls, draw.Order.Order());
        Assert.NotEqual(balls, draw.Order);
        Assert.Equal(0, draw.LowCount);
        Assert.Throws<ArgumentException>(() => TwentyOfEightyDraw.Shuffled(balls[..19], new TwentyOfEightySeededSource(7)));
    }

    [Theory]
    [InlineData(810, TwentyOfEightyBetType.Small, TwentyOfEightyBetType.Even, TwentyOfEightyBetType.SmallEven)]
    [InlineData(811, TwentyOfEightyBetType.Big, TwentyOfEightyBetType.Odd, TwentyOfEightyBetType.BigOdd)]
    [InlineData(809, TwentyOfEightyBetType.Small, TwentyOfEightyBetType.Odd, TwentyOfEightyBetType.SmallOdd)]
    [InlineData(812, TwentyOfEightyBetType.Big, TwentyOfEightyBetType.Even, TwentyOfEightyBetType.BigEven)]
    public void Tai_starts_at_811(int total, TwentyOfEightyBetType bigSmall, TwentyOfEightyBetType evenOdd, TwentyOfEightyBetType combination)
    {
        var outcome = TwentyOfEightyOutcome.Of(total, 10);
        Assert.Equal(bigSmall, outcome.BigSmall);
        Assert.Equal(evenOdd, outcome.EvenOdd);
        Assert.Equal(combination, outcome.Combination);
    }

    [Theory]
    // The digits of total % 100: 639 → 3 against 9, Hổ (the rules image's own example); 1,100 → 0 and 0, Hòa; 1,091 → 9 against 1, Rồng.
    [InlineData(639, TwentyOfEightyBetType.Tiger)]
    [InlineData(1_100, TwentyOfEightyBetType.DragonTigerTie)]
    [InlineData(1_091, TwentyOfEightyBetType.Dragon)]
    [InlineData(855, TwentyOfEightyBetType.DragonTigerTie)]
    [InlineData(210, TwentyOfEightyBetType.Dragon)]
    public void Dragon_and_tiger_weigh_the_last_two_digits(int total, TwentyOfEightyBetType expected) =>
        Assert.Equal(expected, TwentyOfEightyOutcome.Of(total, 10).DragonTiger);

    [Theory]
    [InlineData(11, TwentyOfEightyBetType.Up)]
    [InlineData(10, TwentyOfEightyBetType.UpDownTie)]
    [InlineData(9, TwentyOfEightyBetType.Down)]
    [InlineData(20, TwentyOfEightyBetType.Up)]
    [InlineData(0, TwentyOfEightyBetType.Down)]
    public void Up_counts_the_balls_of_one_to_forty(int lowCount, TwentyOfEightyBetType expected) =>
        Assert.Equal(expected, TwentyOfEightyOutcome.Of(800, lowCount).UpDown);

    [Theory]
    [InlineData(695, TwentyOfEightyBetType.Gold)]
    [InlineData(696, TwentyOfEightyBetType.Wood)]
    [InlineData(763, TwentyOfEightyBetType.Wood)]
    [InlineData(764, TwentyOfEightyBetType.Water)]
    [InlineData(855, TwentyOfEightyBetType.Water)]
    [InlineData(856, TwentyOfEightyBetType.Fire)]
    [InlineData(923, TwentyOfEightyBetType.Fire)]
    [InlineData(924, TwentyOfEightyBetType.Earth)]
    [InlineData(1_410, TwentyOfEightyBetType.Earth)]
    [InlineData(210, TwentyOfEightyBetType.Gold)]
    public void The_five_elements_split_the_totals(int total, TwentyOfEightyBetType expected) =>
        Assert.Equal(expected, TwentyOfEightyOutcome.Of(total, 10).FiveElements);

    [Fact]
    public void A_tie_loses_both_sides_of_its_group()
    {
        var outcome = TwentyOfEightyOutcome.Of(1_100, 10);
        Assert.True(outcome.Wins(TwentyOfEightyBetType.DragonTigerTie));
        Assert.False(outcome.Wins(TwentyOfEightyBetType.Dragon));
        Assert.False(outcome.Wins(TwentyOfEightyBetType.Tiger));
        Assert.True(outcome.Wins(TwentyOfEightyBetType.UpDownTie));
        Assert.False(outcome.Wins(TwentyOfEightyBetType.Up));
        Assert.False(outcome.Wins(TwentyOfEightyBetType.Down));
    }

    [Fact]
    public void Every_gate_has_the_clients_name_and_back()
    {
        string[] names = ["big", "small", "odd", "even", "dragon", "dt_tie", "tiger", "up", "tie", "down", "big_odd", "small_odd", "big_even",
            "small_even", "gold", "wood", "water", "fire", "earth"];
        Assert.Equal(names, TwentyOfEightyBetTypes.All.Select(TwentyOfEightyBetTypes.WireName));
        Assert.Equal(Enumerable.Range(1, 19).Select(i => (short)i), TwentyOfEightyBetTypes.All.Select(t => (short)t));
        foreach (var type in TwentyOfEightyBetTypes.All)
        {
            Assert.True(TwentyOfEightyBetTypes.TryParse(TwentyOfEightyBetTypes.WireName(type), out var back));
            Assert.Equal(type, back);
        }

        Assert.False(TwentyOfEightyBetTypes.TryParse("Big", out _));
        Assert.False(TwentyOfEightyBetTypes.TryParse("ticket_1", out _));
        Assert.False(TwentyOfEightyBetTypes.TryParse(null, out _));
    }

    [Fact]
    public void Every_stake_comes_back_a_whole_number_of_coins()
    {
        var win = TwentyOfEightyOutcome.Of(811, 11);
        foreach (var type in win.Winners)
        {
            var rate = TwentyOfEightyPaytable.RateHundredths(type);
            for (var units = TwentyOfEightyRules.LeastStakeUnits; units <= TwentyOfEightyRules.MostStakeUnits; units++)
            {
                var stake = TwentyOfEightyRules.CoinsOf(units);
                var back = TwentyOfEightyRules.ReturnOf(new(1, type, stake, rate), win);
                Assert.Equal(units * rate * 10, back);
            }
        }

        // 67 K on a 1.92 gate: 128,640 coins (docs/cong/go88/HOP-DONG-KENO.md §8 K1).
        Assert.Equal(128_640, TwentyOfEightyRules.ReturnOf(new(1, TwentyOfEightyBetType.Big, 67_000, 192), win));
        Assert.Equal(0, TwentyOfEightyRules.ReturnOf(new(1, TwentyOfEightyBetType.Small, 67_000, 192), win));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50_001)]
    [InlineData(-1)]
    public void A_stake_out_of_range_is_refused(long units)
    {
        Assert.False(TwentyOfEightyRules.IsStakeUnits(units));
        Assert.Throws<ArgumentOutOfRangeException>(() => TwentyOfEightyRules.CoinsOf(units));
    }

    [Fact]
    public void The_settlement_sums_each_players_returns_at_the_rate_each_bet_was_taken()
    {
        // Twenty balls 41..60 and 1..? : 41..60 is all high, total 1,010: Tài, Chẵn, Tài Chẵn, Rồng (1 against 0), Dưới, Thổ.
        var draw = TwentyOfEightyDraw.FromOrder(Enumerable.Range(41, 20));
        Assert.Equal(1_010, draw.Total);
        TwentyOfEightyPlacedBet[] bets =
        [
            new(1, TwentyOfEightyBetType.Big, 10_000, 192),
            new(1, TwentyOfEightyBetType.Small, 5_000, 192),
            new(2, TwentyOfEightyBetType.Earth, 3_000, 918),
            new(2, TwentyOfEightyBetType.Down, 1_000, 241),
            new(3, TwentyOfEightyBetType.Up, 50_000_000, 241),
            new(2, TwentyOfEightyBetType.Dragon, 2_000, 250),
        ];

        var settlement = TwentyOfEightyRules.Settle(draw, bets);
        Assert.Equal(19_200, settlement.ReturnedByPlayer[1]);
        Assert.Equal(27_540 + 2_410 + 5_000, settlement.ReturnedByPlayer[2]);
        Assert.Equal(0, settlement.ReturnedByPlayer[3]);
        Assert.Equal(bets.Sum(b => b.Amount), settlement.Staked);
        Assert.Equal(19_200 + 27_540 + 2_410 + 5_000, settlement.Paid);
        Assert.Equal(settlement.Staked - settlement.Paid, settlement.HouseNet);
    }

    [Fact]
    public void A_bet_the_rules_cannot_settle_throws()
    {
        var outcome = TwentyOfEightyOutcome.Of(800, 10);
        Assert.Throws<ArgumentOutOfRangeException>(() => TwentyOfEightyRules.ReturnOf(new(1, TwentyOfEightyBetType.Big, 1_500, 192), outcome));
        Assert.Throws<ArgumentOutOfRangeException>(() => TwentyOfEightyRules.ReturnOf(new(1, TwentyOfEightyBetType.Big, 0, 192), outcome));
        Assert.Throws<ArgumentOutOfRangeException>(() => TwentyOfEightyRules.ReturnOf(new(1, TwentyOfEightyBetType.Big, 1_000, 100), outcome));
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-5, 0, false)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    [InlineData(100, 99, true)]
    [InlineData(150, 99, true)]
    public void Auto_lose_strikes_below_its_percentage(int percent, int roll, bool strikes) =>
        Assert.Equal(strikes, TwentyOfEightyAutoLose.Strikes(percent, roll));

    [Fact]
    public void Auto_lose_lays_the_draw_the_house_keeps_most_on()
    {
        TwentyOfEightyPlacedBet[] bets =
        [
            new(1, TwentyOfEightyBetType.Big, 10_000_000, 192),
            new(2, TwentyOfEightyBetType.Up, 5_000_000, 241),
            new(3, TwentyOfEightyBetType.Water, 1_000_000, 247),
        ];

        var worst = TwentyOfEightyAutoLose.Worst(bets, TwentyOfEightyAutoLose.Candidates, new TwentyOfEightySeededSource(11));

        // The same candidates again: none of them keeps more for the house.
        var again = new TwentyOfEightySeededSource(11);
        var best = Enumerable.Range(0, TwentyOfEightyAutoLose.Candidates)
            .Select(_ => TwentyOfEightyRules.Settle(TwentyOfEightyDraw.Random(again), bets).HouseNet)
            .Max();
        Assert.Equal(best, TwentyOfEightyRules.Settle(worst, bets).HouseNet);
        // On these bets the house keeps everything on some draw among 2,000 (Xỉu, Dưới or Giữa, not Thủy).
        Assert.Equal(16_000_000, best);
    }
}
