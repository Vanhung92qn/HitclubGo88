namespace Games.SunRong.Tests;

/// <summary>Auto-lose stops the wheel on the colour that keeps the house the most, then turns it like any turn of that colour.</summary>
public sealed class AutoLoseTests
{
    [Fact]
    public void It_never_gives_the_colour_everyone_backed()
    {
        PlacedBet[] bets = [new(1, 10, Gem.White, 50_000)];

        // Every other colour keeps the whole stake: their 20 segments, Vàng's first, in code order.
        for (var draw = 0; draw < Wheel.Segments - Wheel.CountOf(Gem.White); draw++)
        {
            var spin = AutoLose.Worst(bets, new Scripted(draw, 0, 0));
            Assert.NotEqual(Gem.White, spin.Gem);
            Assert.Equal(50_000, RoundRules.Settle(bets, spin.Gem).HouseNet);
        }

        Assert.Equal(Gem.Yellow, AutoLose.Worst(bets, new Scripted(0, 0, 0)).Gem);
        Assert.Equal(Gem.Green, AutoLose.Worst(bets, new Scripted(19, 0, 0)).Gem);
    }

    [Fact]
    public void An_even_spread_loses_on_the_colour_paying_least()
    {
        PlacedBet[] bets = [.. Gems.All.Select((gem, index) => new PlacedBet(index + 1, 10, gem, 1_000))];

        var spin = AutoLose.Worst(bets, new Scripted(17, 0, 0));

        Assert.Equal(Gem.White, spin.Gem);
        Assert.Equal(Wheel.SegmentsOf(Gem.White)[17], spin.Segment);
    }

    [Fact]
    public void No_colour_keeps_the_house_more()
    {
        var source = new Seeded(507);
        for (var trial = 0; trial < 2_000; trial++)
        {
            var bets = new List<PlacedBet>();
            var count = source.NextBelow(9);
            for (var bet = 0; bet < count; bet++)
            {
                bets.Add(new PlacedBet(bet + 1, 10 + source.NextBelow(3), Gems.Of(source.NextBelow(Gems.Count) + 1), 1_000L * (1 + source.NextBelow(500))));
            }

            var forced = RoundRules.Settle(bets, AutoLose.Worst(bets, source).Gem).HouseNet;
            Assert.All(Gems.All, gem => Assert.True(RoundRules.Settle(bets, gem).HouseNet <= forced));
        }
    }

    /// <summary>No bets: every colour keeps the house 0, and the forced turn is a plain turn — Trắng 18 segments in 38.</summary>
    [Fact]
    public void A_tie_between_every_colour_turns_the_wheel_as_a_plain_turn_would()
    {
        var byGem = new int[Gems.Count + 1];
        for (var draw = 0; draw < Wheel.Segments; draw++)
        {
            byGem[(int)AutoLose.Worst([], new Scripted(draw, 0, 0)).Gem]++;
        }

        foreach (var gem in Gems.All)
        {
            Assert.Equal(Wheel.CountOf(gem), byGem[(int)gem]);
        }
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-5, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(150, 99, true)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    public void A_round_is_forced_as_often_as_the_percentage_says(int percent, int roll, bool strikes)
    {
        Assert.Equal(strikes, AutoLose.Strikes(percent, roll));
    }
}
