using Games.Slots.Avenger;

namespace Games.Slots.Tests;

/// <summary>
/// "Bonus Game" (docs/THIET-KE-SLOT-LON.md §17, AV7): three to six items, each a price of 1, 2, 3, 5 or 8 line stakes and its own id; rate ×1 on four
/// bonus symbols, ×2 on five or more; the client's own sum, rate × the line's stake × Σ prices, never past 5 times the total bet.
/// </summary>
public sealed class StoneBonusTests
{
    private static readonly StoneBonus Stones = AvengerMachine.Stones;

    [Theory]
    [InlineData(4, 1)]
    [InlineData(5, 2)]
    [InlineData(9, 2)]
    public void A_round_holds_three_to_six_priced_items_at_the_rate_of_its_bonus_symbols(int bonusSymbols, int rate)
    {
        var random = new SeededRandom(bonusSymbols);
        var counts = new HashSet<int>();
        var prices = new HashSet<short>();
        for (var i = 0; i < 4_000; i++)
        {
            var round = Stones.Draw(random, bonusSymbols);
            Assert.InRange(round.Items.Count, 3, StoneBonus.Stones);
            Assert.Equal(rate, round.Multiplier);
            Assert.True(Stones.Holds(round, bonusSymbols));
            counts.Add(round.Items.Count);
            foreach (var item in round.Items)
            {
                prices.Add(item);
            }
        }

        Assert.Equal([3, 4, 5, 6], counts.Order());
        Assert.Equal([1, 2, 3, 5, 8], prices.Order().Select(price => (int)price));
        Assert.Throws<ArgumentOutOfRangeException>(() => Stones.Draw(random, 3));
    }

    [Fact]
    public void A_round_pays_the_clients_own_sum_and_its_table_is_its_prices()
    {
        // Five bonus symbols, ×2: items of 8, 1 and 5 line stakes at a stake of 1,000.
        var round = new PickBonusRound(2, [8, 1, 5]);

        Assert.Equal((8 + 1 + 5) * 1_000L * 2, Stones.Pays(round, 1_000, AvengerMachine.LineCount));
        Assert.Equal([((short)1, 1), ((short)2, 2), ((short)3, 3), ((short)5, 5), ((short)8, 8)], Stones.TableOf(round));
        Assert.Throws<ArgumentException>(() => Stones.Pays(new PickBonusRound(1, [4, 1, 1]), 100, AvengerMachine.LineCount));
    }

    [Fact]
    public void Its_largest_round_pays_within_five_times_the_total_bet()
    {
        // avenger_bangthuong_3.png: "có thể lên gấp 5 lần tổng tiền cược" - 100 line stakes on the 20 lines.
        var most = Stones.Counts.Weights.Max(count => count.Symbol) * Stones.Prices.Weights.Max(price => price.Symbol) * Stones.RateFor(int.MaxValue);
        Assert.Equal(96, most);
        Assert.True(most <= 5 * AvengerMachine.LineCount);
    }

    [Fact]
    public void A_round_this_bonus_never_draws_is_not_one_it_holds()
    {
        Assert.False(Stones.Holds(new PickBonusRound(1, [1, 2, 3]), 5));
        Assert.False(Stones.Holds(new PickBonusRound(2, [1, 2, 3]), 4));
        Assert.False(Stones.Holds(new PickBonusRound(1, [1, 2]), 4));
        Assert.False(Stones.Holds(new PickBonusRound(1, [1, 1, 1, 1, 1, 1, 1]), 4));
        Assert.False(Stones.Holds(new PickBonusRound(1, [1, 4, 1]), 4));
        Assert.False(Stones.Holds(new PickBonusRound(1, [1, 0, 1]), 4));
        Assert.False(Stones.Holds(new PickBonusRound(1, [1, 2, 3]), 3));
    }

    [Fact]
    public void A_bonus_that_could_show_more_items_than_stones_or_an_empty_one_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new StoneBonus(new WeightedSymbols((7, 1)), new WeightedSymbols((1, 1)), 4, 5));
        Assert.Throws<ArgumentException>(() => new StoneBonus(new WeightedSymbols((3, 1)), new WeightedSymbols((0, 1)), 4, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new StoneBonus(new WeightedSymbols((3, 1)), new WeightedSymbols((1, 1)), 4, 4));
    }
}
