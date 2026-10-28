using Platform.Infrastructure.Identity;

namespace Platform.Identity.Tests;

/// <summary>
/// The card-game bots' starting wallets (<see cref="BotGrants"/>, docs/THIET-KE-BOT-GAME-BAI.md §4.4): evenly spread on a log
/// scale, whole thousands, never outside their bounds — so a table never shows three bots with the same round number.
/// </summary>
public sealed class BotGrantsTests
{
    [Fact]
    public void Grants_lie_between_the_bounds_in_whole_thousands_and_spread_evenly_on_a_log_scale()
    {
        const long least = 20_000_000;
        const long most = 500_000_000;
        var grants = Enumerable.Range(0, 3_000).Select(_ => BotGrants.Spread(least, most)).ToArray();

        Assert.All(grants, grant => Assert.InRange(grant, least, most));
        Assert.All(grants, grant => Assert.Equal(0, grant % BotGrants.Step));

        // Each fifth of the log scale holds about a fifth of them (±8 standard deviations at 3,000 draws).
        var ratio = (double)most / least;
        for (var fifth = 0; fifth < 5; fifth++)
        {
            var low = least * Math.Pow(ratio, fifth / 5.0);
            var high = least * Math.Pow(ratio, (fifth + 1) / 5.0);
            var share = grants.Count(grant => grant >= low && (fifth == 4 ? grant <= most : grant < high)) / (double)grants.Length;
            Assert.InRange(share, 0.14, 0.26);
        }

        // Not one sum for all: a reserve of 300 is hundreds of different wallets.
        Assert.True(grants.Take(300).Distinct().Count() > 280);
    }

    [Fact]
    public void One_sum_for_both_bounds_is_that_sum()
    {
        Assert.Equal(123_456_789, BotGrants.Spread(123_456_789, 123_456_789));
    }

    [Theory]
    [InlineData(0L, 10L)]
    [InlineData(10L, 9L)]
    [InlineData(1L, IdentityOptions.MaxSignupGrant + 1)]
    public void Bounds_out_of_range_are_refused(long least, long most)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BotGrants.Spread(least, most));
    }
}
