using Games.Slots.ThuyCung;

namespace Games.Slots.Tests;

/// <summary>
/// "Kho báu" (docs/THIET-KE-SLOT-LON.md TC5, §16.1): a round's items as the client opens them, its multiplier 1 + its compasses,
/// one pot at the most, its count in its size's own range; the client's own sum Σ held × line stake × multiplier; a table told
/// again from the round alone.
/// </summary>
public sealed class TreasureBonusTests
{
    private static readonly TreasureBonus Treasure = ThuyCungMachine.Treasure;

    [Theory]
    [InlineData(3, 3, 5)]
    [InlineData(4, 6, 9)]
    [InlineData(5, 10, 14)]
    public void A_round_of_each_size_holds_its_count_its_compasses_one_pot_at_most_and_its_multiplier(int run, int least, int most)
    {
        var random = new SeededRandom(run);
        var compassesSeen = new HashSet<int>();
        var potsSeen = 0;
        for (var i = 0; i < 5_000; i++)
        {
            var round = Treasure.Draw(random, run);
            var compasses = round.Items.Count(item => item == TreasureBonus.Compass);
            var pots = round.Items.Count(item => item >= 1);
            Assert.InRange(round.Items.Count, least, most);
            Assert.InRange(compasses, 0, Math.Min(3, round.Items.Count - 1));
            Assert.InRange(pots, 0, 1);
            Assert.All(round.Items, item => Assert.InRange(item, (short)-1, (short)6));
            Assert.Equal(1 + compasses, round.Multiplier);
            Assert.True(Treasure.Holds(round, run));
            compassesSeen.Add(compasses);
            potsSeen += pots;
        }

        Assert.Equal([0, 1, 2, 3], compassesSeen.Order());
        Assert.InRange(potsSeen / 5_000.0, run switch { 3 => 0.55, 4 => 0.75, _ => 1.0 }, run switch { 3 => 0.65, 4 => 0.85, _ => 1.0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => Treasure.Draw(random, 2));
    }

    [Fact]
    public void A_round_pays_the_clients_own_sum_and_tells_its_table_from_its_items()
    {
        // Four items: a round of three bottles, so a pearl holds 5; pot 3 holds 120; one compass: × 2.
        var round = new PickBonusRound(2, [TreasureBonus.Pearl, TreasureBonus.Compass, 3, TreasureBonus.Pearl]);

        Assert.True(Treasure.Holds(round, 3));
        Assert.Equal((5 + 0 + 120 + 5) * 100L * 2, Treasure.Pays(round, 100, 20));
        Assert.Equal(
            [(TreasureBonus.Compass, 0), (TreasureBonus.Pearl, 5), ((short)1, 60), ((short)2, 100), ((short)3, 120), ((short)4, 180), ((short)5, 250), ((short)6, 400)],
            Treasure.TableOf(round));

        // A round of four bottles: its pearl holds 8; of five, 10 - the line count never matters, the line stake does.
        Assert.Equal(8, Treasure.TableOf(new PickBonusRound(1, [.. Enumerable.Repeat(TreasureBonus.Pearl, 7)])).Single(entry => entry.Item == TreasureBonus.Pearl).Prize);
        Assert.Equal(10L * 12 * 1_000, Treasure.Pays(new PickBonusRound(1, [.. Enumerable.Repeat(TreasureBonus.Pearl, 12)]), 1_000, 1));
    }

    [Fact]
    public void A_round_this_bonus_never_draws_is_not_one_it_holds()
    {
        Assert.False(Treasure.Holds(new PickBonusRound(1, [TreasureBonus.Pearl, TreasureBonus.Compass, TreasureBonus.Pearl]), 3));
        Assert.False(Treasure.Holds(new PickBonusRound(1, [TreasureBonus.Pearl, 1, 2]), 3));
        Assert.False(Treasure.Holds(new PickBonusRound(1, [TreasureBonus.Pearl, 7, TreasureBonus.Pearl]), 3));
        Assert.False(Treasure.Holds(new PickBonusRound(1, [TreasureBonus.Pearl, TreasureBonus.Pearl]), 3));
        Assert.False(Treasure.Holds(new PickBonusRound(1, [.. Enumerable.Repeat(TreasureBonus.Pearl, 6)]), 3));
        Assert.False(Treasure.Holds(new PickBonusRound(5, [TreasureBonus.Compass, TreasureBonus.Compass, TreasureBonus.Compass, TreasureBonus.Compass, TreasureBonus.Pearl, TreasureBonus.Pearl]), 4));

        // Five bottles always bring a pot (100%): a round of them without one is never drawn (review C9).
        Assert.False(Treasure.Holds(new PickBonusRound(1, [.. Enumerable.Repeat(TreasureBonus.Pearl, 10)]), 5));
        Assert.True(Treasure.Holds(new PickBonusRound(1, [.. Enumerable.Repeat(TreasureBonus.Pearl, 9), 6]), 5));
        Assert.Throws<ArgumentException>(() => Treasure.Pays(new PickBonusRound(1, [TreasureBonus.Pearl, 9, TreasureBonus.Pearl]), 100, 20));
    }

    [Fact]
    public void Sizes_whose_counts_meet_are_refused()
    {
        Assert.Throws<ArgumentException>(() => new TreasureBonus(
            [new TreasureBonus.Size(3, new WeightedSymbols((3, 1), (4, 1)), 5, 50), new TreasureBonus.Size(4, new WeightedSymbols((4, 1)), 8, 50)],
            [60],
            [1]));
        Assert.Throws<ArgumentException>(() => new TreasureBonus([new TreasureBonus.Size(3, new WeightedSymbols((1, 1)), 5, 50)], [60], [1]));
        Assert.Throws<ArgumentException>(() => new TreasureBonus([new TreasureBonus.Size(3, new WeightedSymbols((3, 1)), 5, 50)], [60], [0, 1]));
    }
}
