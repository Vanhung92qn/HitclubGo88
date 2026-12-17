namespace Games.TamHoa.Tests;

/// <summary>The fair draws: the wheel's result at the open, the jackpot's reels at the close (docs/cong/go88/HOP-DONG-TAM-HOA.md §7, §8.3).</summary>
public sealed class DrawTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    public void The_result_is_one_draw_over_the_three_gates(int drawn, int gate)
    {
        var source = new ScriptedSource(drawn);

        Assert.Equal(gate, Wheel.Draw(source));
        Assert.Equal([3], source.Bounds);
    }

    [Fact]
    public void Over_many_rounds_each_gate_comes_about_a_third_of_the_time()
    {
        var random = new SeededSource(602);
        var seen = new int[4];
        for (var round = 0; round < 30_000; round++)
        {
            seen[Wheel.Draw(random)]++;
        }

        Assert.Equal(0, seen[0]);
        Assert.All(seen[1..], count => Assert.InRange(count, 9_500, 10_500));
    }

    [Fact]
    public void The_reels_are_drawn_again_whole_while_the_four_agree()
    {
        // [2, 2, 2, 2] (a gate's pattern), then [4, 4, 4, 4] (the grey coin's), then [1, 2, 1, 1].
        var source = new ScriptedSource(1, 1, 1, 1, 3, 3, 3, 3, 0, 1, 0, 0);

        var reels = JackpotReels.Draw(source);

        Assert.Equal([1, 2, 1, 1], reels.Symbols);
        Assert.False(reels.AllAgree);
        Assert.Equal(12, source.Asked);
        Assert.All(source.Bounds, bound => Assert.Equal(4, bound));
    }

    [Fact]
    public void A_fair_draw_reaches_every_one_of_the_252_patterns_that_do_not_agree_and_none_that_do()
    {
        var seen = new HashSet<string>();
        var random = new SeededSource(89);
        for (var round = 0; round < 20_000; round++)
        {
            var reels = JackpotReels.Draw(random);
            Assert.False(reels.AllAgree);
            Assert.All(reels.Symbols, symbol => Assert.InRange(symbol, 1, 4));
            seen.Add(reels.ToString());
        }

        Assert.Equal(JackpotReels.NormalCount, seen.Count);
        Assert.Equal(256 - 4, JackpotReels.NormalCount);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_jackpot_pattern_of_a_gate_is_its_coin_on_the_four_reels(int gate)
    {
        var reels = JackpotReels.Jackpot(gate);

        Assert.Equal([gate, gate, gate, gate], reels.Symbols);
        Assert.True(reels.AllAgree);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void The_grey_coin_and_numbers_out_of_1_to_3_are_no_gate_to_pop(int gate)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => JackpotReels.Jackpot(gate));
    }

    [Fact]
    public void Reels_are_four_symbols_of_1_to_4()
    {
        Assert.Throws<ArgumentException>(() => JackpotReels.Of([1, 2, 3]));
        Assert.Throws<ArgumentOutOfRangeException>(() => JackpotReels.Of([1, 2, 3, 5]));
        Assert.Throws<ArgumentOutOfRangeException>(() => JackpotReels.Of([0, 2, 3, 4]));
        Assert.Equal(JackpotReels.Of([4, 3, 2, 1]), JackpotReels.Of([4, 3, 2, 1]));
    }
}
