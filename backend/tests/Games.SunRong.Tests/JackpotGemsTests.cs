namespace Games.SunRong.Tests;

/// <summary>A round that does not pop never shows three alike gems; every other combination is as likely as the next.</summary>
public sealed class JackpotGemsTests
{
    [Fact]
    public void Every_draw_is_a_different_combination_and_none_is_three_alike()
    {
        var seen = new HashSet<JackpotGems>();
        for (var index = 0; index < JackpotGems.Unalike; index++)
        {
            var gems = JackpotGems.Draw(new Scripted(index));
            Assert.False(gems.AreAlike, $"Draw {index} showed three alike: {gems}.");
            Assert.True(seen.Add(gems), $"Draw {index} repeated {gems}.");
        }

        // Every combination of three colours but the seven alike: nothing missing, so each is drawn once in 336.
        Assert.Equal((Gems.Count * Gems.Count * Gems.Count) - Gems.Count, seen.Count);
    }

    [Fact]
    public void The_draws_count_the_combinations_in_order_skipping_the_alike()
    {
        Assert.Equal(new JackpotGems(Gem.Yellow, Gem.Yellow, Gem.Pink), JackpotGems.UnalikeAt(0));
        Assert.Equal(new JackpotGems(Gem.Yellow, Gem.Pink, Gem.Yellow), JackpotGems.UnalikeAt(6));
        Assert.Equal(new JackpotGems(Gem.White, Gem.White, Gem.Green), JackpotGems.UnalikeAt(JackpotGems.Unalike - 1));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(JackpotGems.Unalike)]
    public void There_is_no_combination_past_the_count(int index)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => JackpotGems.UnalikeAt(index));
    }

    [Fact]
    public void A_pop_shows_three_of_its_colour()
    {
        foreach (var gem in Gems.All)
        {
            var gems = JackpotGems.Of(gem);
            Assert.True(gems.AreAlike);
            Assert.Equal(gem, gems.First);
        }
    }

    [Fact]
    public void An_undefined_gem_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new JackpotGems((Gem)0, Gem.Red, Gem.Red));
        Assert.Throws<ArgumentOutOfRangeException>(() => new JackpotGems(Gem.Red, Gem.Red, (Gem)8));
    }
}
