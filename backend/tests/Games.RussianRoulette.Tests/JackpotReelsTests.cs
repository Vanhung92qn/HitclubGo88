namespace Games.RussianRoulette.Tests;

/// <summary>
/// The three reels (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §8.4; docs/THIET-KE-HU.md §2): only the admin's command lays the
/// pattern, so an ordinary round can never show one.
/// </summary>
public sealed class JackpotReelsTests
{
    [Fact]
    public void An_ordinary_round_never_shows_the_three_the_same()
    {
        var source = new SeededSource(20261227);

        for (var round = 0; round < 50_000; round++)
        {
            var reels = JackpotReels.Draw(source);

            Assert.False(reels.AllAgree);
            Assert.Equal(JackpotReels.Count, reels.Values.Count);
            Assert.All(reels.Values, value => Assert.InRange(value, 1, JackpotReels.Symbols));
        }
    }

    [Fact]
    public void A_draw_that_comes_up_a_pattern_is_thrown_away_and_drawn_again()
    {
        // Three 5s, then three 5s again, then 5-5-6: the first two are patterns and must not be returned.
        var source = new ScriptedSource(4, 4, 4, 4, 4, 4, 4, 4, 5);

        var reels = JackpotReels.Draw(source);

        Assert.Equal([5, 5, 6], reels.Values);
        Assert.Equal(9, source.Asked);
        Assert.All(source.Bounds, bound => Assert.Equal(JackpotReels.Symbols, bound));
    }

    [Fact]
    public void A_pop_lays_the_rounds_own_picture_on_all_three_reels()
    {
        foreach (var outcome in Outcome.All)
        {
            var reels = JackpotReels.Pop(outcome);

            Assert.True(reels.AllAgree);
            Assert.Equal(
                new[] { outcome.JackpotSymbol, outcome.JackpotSymbol, outcome.JackpotSymbol },
                reels.Values);
        }
    }

    [Fact]
    public void There_are_twelve_pictures_and_1716_patterns_that_do_not_pop()
    {
        Assert.Equal(12, JackpotReels.Symbols);
        Assert.Equal(3, JackpotReels.Count);
        Assert.Equal(1_716, JackpotReels.NormalCount);
        Assert.Equal((12 * 12 * 12) - 12, JackpotReels.NormalCount);
    }

    [Fact]
    public void Every_pattern_but_the_twelve_can_come_up()
    {
        // The draw is uniform over the 1,716, so a long run sees them all: a check that "found no pattern" because it looked at a
        // handful would pass without this.
        var source = new SeededSource(611);
        var seen = new HashSet<(int, int, int)>();

        for (var round = 0; round < 100_000; round++)
        {
            var values = JackpotReels.Draw(source).Values;
            seen.Add((values[0], values[1], values[2]));
        }

        Assert.Equal(JackpotReels.NormalCount, seen.Count);
    }

    [Theory]
    [InlineData(0, 1, 2)]
    [InlineData(1, 13, 2)]
    [InlineData(1, 2, -1)]
    public void A_reel_outside_the_twelve_pictures_is_refused(int first, int second, int third)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => JackpotReels.Of([first, second, third]));
    }

    [Fact]
    public void A_pattern_of_the_wrong_length_is_refused()
    {
        Assert.Throws<ArgumentException>(() => JackpotReels.Of([1, 2]));
        Assert.Throws<ArgumentException>(() => JackpotReels.Of([1, 2, 3, 4]));
    }

    [Fact]
    public void Two_patterns_with_the_same_reels_are_the_same_value()
    {
        Assert.Equal(JackpotReels.Of([1, 2, 3]), JackpotReels.Of([1, 2, 3]));
        Assert.NotEqual(JackpotReels.Of([1, 2, 3]), JackpotReels.Of([3, 2, 1]));
        Assert.Equal(JackpotReels.Of([4, 4, 4]).GetHashCode(), JackpotReels.Pop(Outcome.Of(Entries.Green, 4)).GetHashCode());
    }
}
