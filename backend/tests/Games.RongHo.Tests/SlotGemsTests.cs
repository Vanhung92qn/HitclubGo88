namespace Games.RongHo.Tests;

/// <summary>The decorative gems: every combination of five colours but the five alike, over every draw the source can make.</summary>
public sealed class SlotGemsTests
{
    [Fact]
    public void Every_draw_shows_one_to_five_and_never_five_alike()
    {
        var seen = new HashSet<(int, int, int, int, int)>();
        var draws = 0;
        for (var a = 0; a < 5; a++)
        {
            for (var b = 0; b < 5; b++)
            {
                for (var c = 0; c < 5; c++)
                {
                    for (var d = 0; d < 5; d++)
                    {
                        var alike = a == b && b == c && c == d;
                        for (var e = 0; e < (alike ? 4 : 5); e++)
                        {
                            var gems = SlotGems.Draw(new Scripted(a, b, c, d, e));
                            Assert.False(gems.AreAlike);
                            seen.Add((gems.First, gems.Second, gems.Third, gems.Fourth, gems.Fifth));
                            draws++;
                        }
                    }
                }
            }
        }

        // 5^5 combinations less the five alike, each reached by exactly one draw.
        Assert.Equal((5 * 5 * 5 * 5 * 5) - 5, seen.Count);
        Assert.Equal(seen.Count, draws);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void A_gem_outside_one_to_five_cannot_exist(int gem)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SlotGems(1, 2, gem, 4, 5));
    }

    [Fact]
    public void Five_alike_is_the_jackpots_sign()
    {
        Assert.True(new SlotGems(4, 4, 4, 4, 4).AreAlike);
        Assert.False(new SlotGems(4, 4, 4, 4, 5).AreAlike);
    }
}
