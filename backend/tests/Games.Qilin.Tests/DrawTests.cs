namespace Games.Qilin.Tests;

/// <summary>The draws: dice and minislot gems, with the cryptographic source a round uses.</summary>
public sealed class DrawTests
{
    [Fact]
    public void Three_dice_have_216_throws_six_of_them_triples()
    {
        Assert.Equal(216, Dice.All.Distinct().Count());
        Assert.Equal(6, Dice.All.Count(dice => dice.IsTriple));
        Assert.Equal(Enumerable.Range(3, 16), Dice.All.Select(dice => dice.Steps).Distinct().Order());
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(1, 7, 1)]
    public void A_die_shows_one_to_six(int d1, int d2, int d3) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Dice(d1, d2, d3));

    [Fact]
    public void A_fair_throw_draws_each_die_alone()
    {
        var source = new Scripted(0, 5, 2);
        Assert.Equal(new Dice(1, 6, 3), Dice.Throw(source));
        Assert.Equal(3, source.Used);
    }

    /// <summary>A million throws: each sum within six standard deviations of its fair count (a broken draw is far outside).</summary>
    [Fact]
    public void A_million_throws_land_each_sum_as_often_as_fair_dice_do()
    {
        const int Rounds = 1_000_000;
        var counts = new int[19];
        var source = new CryptoRandomSource();
        for (var round = 0; round < Rounds; round++)
        {
            counts[Dice.Throw(source).Steps]++;
        }

        for (var sum = 3; sum <= 18; sum++)
        {
            var p = Dice.All.Count(dice => dice.Steps == sum) / 216.0;
            var expected = Rounds * p;
            var deviation = Math.Sqrt(Rounds * p * (1 - p));
            Assert.InRange(counts[sum], expected - 6 * deviation, expected + 6 * deviation);
        }
    }

    [Fact]
    public void An_ordinary_round_never_shows_three_alike_and_shows_every_other_three()
    {
        Assert.Equal(336, SlotGems.OrdinaryCount);
        var seen = new HashSet<SlotGems>();
        for (var index = 0; index < SlotGems.OrdinaryCount; index++)
        {
            var gems = SlotGems.Ordinary(new Scripted(index));
            Assert.False(gems.AllAlike);
            Assert.Null(gems.Popped);
            seen.Add(gems);
        }

        Assert.Equal(336, seen.Count);
    }

    [Fact]
    public void A_hundred_thousand_ordinary_rounds_never_show_three_alike()
    {
        var source = new CryptoRandomSource();
        var firsts = new int[Gates.Count];
        for (var round = 0; round < 100_000; round++)
        {
            var gems = SlotGems.Ordinary(source);
            Assert.False(gems.AllAlike);
            firsts[(int)gems.First]++;
        }

        // Each gem leads 48 of the 336 threes: about 14,286 of 100,000.
        Assert.All(firsts, count => Assert.InRange(count, 13_000, 15_600));
    }

    [Fact]
    public void A_popping_round_shows_three_of_the_popped_gate()
    {
        foreach (var gate in Gates.All)
        {
            var gems = SlotGems.Jackpot(gate);
            Assert.True(gems.AllAlike);
            Assert.Equal(gate, gems.Popped);
        }
    }
}
