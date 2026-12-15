using Games.Slots.ThanTai;
using Games.Slots.ThanTai.Classic;

namespace Games.Slots.Tests;

/// <summary>The pick bonus and X2 of the big slots (docs/THIET-KE-SLOT-LON.md Q9, Q11), on Thần Tài's tables.</summary>
public sealed class PickBonusTests
{
    private static readonly PickBonus Treasure = ThanTaiGrid.LuckyCatTreasure;

    [Fact]
    public void The_multipliers_are_the_three_the_client_offers_for_the_bonus_symbols()
    {
        Assert.Empty(Treasure.MultipliersFor(2));
        Assert.Equal([1, 2, 3], Treasure.MultipliersFor(3));
        Assert.Equal([2, 3, 4], Treasure.MultipliersFor(4));
        Assert.Equal([3, 4, 5], Treasure.MultipliersFor(5));
        Assert.Equal([3, 4, 5], Treasure.MultipliersFor(9));
    }

    [Fact]
    public void The_table_lists_every_item_and_the_lamp_last()
    {
        Assert.Equal([(1, 1), (2, 2), (3, 3), (4, 5), (5, 10), (0, 0)], Treasure.Table.Select(entry => ((int)entry.Item, entry.Prize)));
        Assert.Equal(0, Treasure.PrizeOf(Treasure.Lamp));
        Assert.Null(Treasure.PrizeOf(9));
    }

    [Fact]
    public void A_round_opens_its_prizes_then_the_lamp()
    {
        var random = new SeededRandom(2043);
        var multipliers = new HashSet<int>();
        var lengths = new HashSet<int>();
        for (var i = 0; i < 20_000; i++)
        {
            var symbols = 3 + (i % 4);
            var round = Treasure.Draw(random, symbols);
            Assert.True(Treasure.Holds(round, symbols));
            Assert.Contains(round.Multiplier, Treasure.MultipliersFor(symbols));
            Assert.Equal(Treasure.Lamp, round.Items[^1]);
            Assert.All(round.Items.Take(round.Items.Count - 1), item => Assert.True(Treasure.PrizeOf(item) > 0));
            multipliers.Add(round.Multiplier);
            lengths.Add(round.Items.Count - 1);
        }

        // Every multiplier of 1 to 5 and every round of 2 to 8 prizes comes up.
        Assert.Equal([1, 2, 3, 4, 5], multipliers.Order());
        Assert.Equal([2, 3, 4, 5, 6, 7, 8], lengths.Order());
    }

    [Fact]
    public void The_draws_go_multiplier_then_length_then_each_prize()
    {
        // Multiplier: the second of {2,3,4}. Length: bag index 0 is a round of 2. Prizes: bag index 0 is item 1, index 99 item 5.
        var round = Treasure.Draw(new Scripted(1, 0, 0, 99), 4);
        Assert.Equal(3, round.Multiplier);
        Assert.Equal([1, 5, 0], round.Items.Select(item => (int)item));
    }

    [Fact]
    public void A_round_pays_the_clients_own_sum()
    {
        // Items 1 (holds 1) and 4 (holds 5), then the lamp: (1 + 5) × total bet 2,500 × 3.
        var round = new PickBonusRound(3, [1, 4, 0]);
        Assert.Equal(6 * 2_500 * 3, Treasure.Pays(round, 100, 25));
        Assert.Equal(6 * 1_000 * 10 * 3, Treasure.Pays(round, 1_000, 10));

        // The prefab's sample, "500,000 X 3 = 1,500,000": the sum of the prizes times the total bet, then the multiplier.
        var fifty = new PickBonusRound(3, [.. Enumerable.Repeat((short)5, 20), Treasure.Lamp]);
        Assert.Equal(1_500_000, Treasure.Pays(fifty, 100, 25));
        Assert.Throws<ArgumentException>(() => Treasure.Pays(new PickBonusRound(1, [9, 0]), 100, 25));
    }

    [Fact]
    public void Holds_refuses_a_round_the_bonus_cannot_draw()
    {
        Assert.True(Treasure.Holds(new PickBonusRound(2, [1, 1, 0]), 3));
        Assert.False(Treasure.Holds(new PickBonusRound(4, [1, 1, 0]), 3));
        Assert.False(Treasure.Holds(new PickBonusRound(2, [1, 1]), 3));
        Assert.False(Treasure.Holds(new PickBonusRound(2, [1, 0, 1, 0]), 3));
        Assert.False(Treasure.Holds(new PickBonusRound(2, [1, 7, 0]), 3));
        Assert.False(Treasure.Holds(new PickBonusRound(2, [0]), 3));
        Assert.False(Treasure.Holds(new PickBonusRound(2, [.. Enumerable.Repeat((short)1, 9), 0]), 3));
        Assert.False(Treasure.Holds(new PickBonusRound(2, [1, 1, 0]), 2));
    }

    [Fact]
    public void A_bonus_table_must_make_sense()
    {
        int[][] sets = [[1]];
        Assert.Throws<ArgumentException>(() => new PickBonus(PickBonusBasis.TotalBet, 0, [(0, 1, 1)], [(1, 1)], 3, sets));
        Assert.Throws<ArgumentException>(() => new PickBonus(PickBonusBasis.TotalBet, 0, [(1, 0, 1)], [(1, 1)], 3, sets));
        Assert.Throws<ArgumentException>(() => new PickBonus(PickBonusBasis.TotalBet, 0, [(1, 1, 1)], [(0, 1)], 3, sets));
        Assert.Throws<ArgumentException>(() => new PickBonus(PickBonusBasis.TotalBet, 0, [(1, 1, 1)], [(1, 1)], 3, [[0]]));
    }

    [Fact]
    public void A_line_stake_basis_multiplies_the_stake_alone()
    {
        var perLine = new PickBonus(PickBonusBasis.LineStake, 0, [(1, 2, 1)], [(1, 1)], 3, [[4]]);
        Assert.Equal(2 * 100 * 4, perLine.Pays(new PickBonusRound(4, [1, 0]), 100, 20));
    }

    [Fact]
    public void An_x2_win_keeps_198_per_hundred_rounded_down()
    {
        // thantai_bangthuong_4.png: WIN 1,200, X2 2,376.
        Assert.Equal(2_376, Gamble.Next(1_200));
        Assert.Equal(199, Gamble.Next(101));
        Assert.Equal(1, Gamble.Next(1));
        Assert.Equal(0, Gamble.Next(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Gamble.Next(-1));
        Assert.Equal(5, ThanTaiClassicMachine.X2.MostPicks);
    }

    [Fact]
    public void Only_a_credit_a_win_would_grow_is_gambled()
    {
        const long Most = 9_007_199_254_740_991;
        Assert.False(Gamble.CanGamble(1, Most));
        Assert.True(Gamble.CanGamble(2, Most));
        Assert.True(Gamble.CanGamble(Most / 2, Most));
        Assert.False(Gamble.CanGamble((Most / 2) + 1, Most));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Gamble(0));
    }

    [Fact]
    public void Half_the_picks_win()
    {
        var random = new SeededRandom(2044);
        var wins = 0;
        const int Picks = 200_000;
        for (var i = 0; i < Picks; i++)
        {
            wins += Gamble.Wins(random) ? 1 : 0;
        }

        Assert.InRange(wins / (double)Picks, 0.497, 0.503);
        Assert.True(Gamble.Wins(new Scripted(0)));
        Assert.False(Gamble.Wins(new Scripted(1)));
    }
}
