namespace Games.SunRong.Tests;

/// <summary>A turn of the wheel: where it stops, how, and the gems — plain, forced onto a colour, or popping the jackpot.</summary>
public sealed class SpinTests
{
    [Fact]
    public void A_plain_turn_draws_the_segment_then_the_style_then_the_gems()
    {
        var source = new Scripted(19, 16, 0);

        var spin = Spin.Draw(source);

        Assert.True(source.Spent);
        Assert.Equal(19, spin.Segment);
        Assert.Equal(Gem.Pink, spin.Gem);
        Assert.Equal(StopStyles.All[16], spin.StopStyle);
        Assert.Equal(JackpotGems.UnalikeAt(0), spin.Gems);
        Assert.False(spin.PopsJackpot);
    }

    [Fact]
    public void A_forced_turn_stops_on_every_segment_of_its_colour_and_on_no_other()
    {
        foreach (var gem in Gems.All)
        {
            var landed = new List<int>();
            for (var draw = 0; draw < Wheel.CountOf(gem); draw++)
            {
                var spin = Spin.Forced(gem, new Scripted(draw, 0, 0));
                Assert.Equal(gem, spin.Gem);
                Assert.False(spin.PopsJackpot);
                landed.Add(spin.Segment);
            }

            Assert.Equal(Wheel.SegmentsOf(gem), landed);
        }
    }

    [Fact]
    public void A_popping_turn_stops_on_its_colour_and_shows_three_of_it()
    {
        foreach (var gem in Gems.All)
        {
            var spin = Spin.Jackpot(gem, new Scripted(Wheel.CountOf(gem) - 1, 0));
            Assert.Equal(gem, spin.Gem);
            Assert.True(spin.PopsJackpot);
            Assert.Equal(JackpotGems.Of(gem), spin.Gems);
        }
    }

    [Fact]
    public void Three_alike_gems_of_another_colour_than_the_wheels_are_refused()
    {
        // Segment 0 is Vàng.
        Assert.Throws<ArgumentException>(() => new Spin(0, 1, JackpotGems.Of(Gem.White)));
        Assert.True(new Spin(0, 1, JackpotGems.Of(Gem.Yellow)).PopsJackpot);
    }

    [Fact]
    public void The_peg_stops_are_never_drawn()
    {
        int[] drawn = [.. Enumerable.Range(1, 13), 16, 17, 18, 19];
        Assert.Equal(drawn, StopStyles.All);
        foreach (var style in new[] { 0, 14, 15, 20 })
        {
            Assert.False(StopStyles.IsValid(style));
            Assert.Throws<ArgumentOutOfRangeException>(() => new Spin(0, style, JackpotGems.UnalikeAt(0)));
        }
    }

    [Fact]
    public void The_wheel_turns_as_long_as_the_client_turns_it()
    {
        foreach (var style in StopStyles.All)
        {
            var expected = style < 10 ? TimeSpan.FromSeconds(27) : TimeSpan.FromSeconds(24.5);
            Assert.Equal(expected, StopStyles.SpinOf(style));
        }
    }

    /// <summary>
    /// A million plain turns from a seeded generator: every colour within five standard deviations of its share of the wheel, no
    /// three alike gems, every style drawn. The odds are exact by construction (one uniform draw over the 38 segments); this
    /// guards the wiring of the draws.
    /// </summary>
    [Fact]
    public void A_million_plain_turns_show_each_colour_as_often_as_the_wheel_has_it()
    {
        const int Turns = 1_000_000;
        var source = new Seeded(501);
        var byGem = new int[Gems.Count + 1];
        var styles = new HashSet<int>();
        for (var turn = 0; turn < Turns; turn++)
        {
            var spin = Spin.Draw(source);
            byGem[(int)spin.Gem]++;
            styles.Add(spin.StopStyle);
            Assert.False(spin.PopsJackpot);
        }

        foreach (var gem in Gems.All)
        {
            var p = Wheel.CountOf(gem) / (double)Wheel.Segments;
            var expected = Turns * p;
            var deviation = Math.Sqrt(Turns * p * (1 - p));
            Assert.InRange(byGem[(int)gem], expected - (5 * deviation), expected + (5 * deviation));
        }

        Assert.Equal(StopStyles.All.ToHashSet(), styles);
    }
}
