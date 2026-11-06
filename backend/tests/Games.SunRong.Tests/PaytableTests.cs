namespace Games.SunRong.Tests;

/// <summary>The paytable is the client's rules picture, and every colour gives the house the same edge.</summary>
public sealed class PaytableTests
{
    /// <summary>"TỶ LỆ TRẢ THƯỞNG" of hd_sdb.png: N times the stake back, the stake included.</summary>
    [Theory]
    [InlineData(Gem.Yellow, 36)]
    [InlineData(Gem.Pink, 36)]
    [InlineData(Gem.Red, 18)]
    [InlineData(Gem.Purple, 12)]
    [InlineData(Gem.Blue, 9)]
    [InlineData(Gem.Green, 4)]
    [InlineData(Gem.White, 2)]
    public void Each_colour_returns_the_odds_the_rules_picture_prints(Gem gem, int multiple)
    {
        Assert.Equal(multiple, Paytable.ReturnMultiple(gem));
        Assert.Equal(multiple, Paytable.ReturnMultiple(gem, gem));
    }

    /// <summary>
    /// A coin on one colour at each of the 38 stops gets back exactly 36 coins, whatever the colour: RTP 36/38 for every colour,
    /// checked in whole coins over the wheel itself, not with a fraction typed in.
    /// </summary>
    [Fact]
    public void Every_colour_returns_36_coins_of_38_over_the_wheel()
    {
        foreach (var gem in Gems.All)
        {
            var returned = 0;
            for (var segment = 0; segment < Wheel.Segments; segment++)
            {
                returned += Paytable.ReturnMultiple(gem, Wheel.GemAt(segment));
            }

            Assert.Equal(Paytable.ReturnOverTheWheel, returned);
        }
    }

    [Fact]
    public void A_colour_the_wheel_did_not_stop_on_returns_nothing()
    {
        foreach (var bet in Gems.All)
        {
            foreach (var stop in Gems.All.Where(stop => stop != bet))
            {
                Assert.Equal(0, Paytable.ReturnMultiple(bet, stop));
            }
        }
    }

    [Fact]
    public void The_highest_return_is_the_rarest_colours()
    {
        Assert.Equal(Paytable.HighestReturn, Gems.All.Max(gem => Paytable.ReturnMultiple(gem)));
    }
}
