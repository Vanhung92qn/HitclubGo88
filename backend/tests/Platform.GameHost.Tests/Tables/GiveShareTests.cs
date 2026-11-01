using Platform.GameHost.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>The share of a game's deals its bots give away, as it follows the person's day (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F).</summary>
public sealed class GiveShareTests
{
    private const long Stake = 1_000;

    private static int Share(int percent, long stakes, int lost = 0, bool auto = true) =>
        GiveShare.PercentOf(new DealGive(percent, auto, stakes * Stake, lost, [0]), Stake);

    [Theory]
    [InlineData(25, 0, 25)] // Neither won nor lost today: the admin's number.
    [InlineData(25, 20, 12)] // Half way to well ahead: half of it.
    [InlineData(25, 39, 0)]
    [InlineData(25, 40, 0)] // Well ahead: nothing.
    [InlineData(25, 1_000, 0)]
    [InlineData(25, -100, 43)] // Half way to far behind.
    [InlineData(25, -200, 62)] // Far behind: two and a half times it.
    [InlineData(25, -5_000, 62)]
    [InlineData(60, -200, 90)] // Never above the most, by itself.
    [InlineData(0, -200, 0)] // Set to never: never.
    public void The_share_falls_as_the_person_gets_ahead_and_rises_as_the_person_falls_behind(int percent, long stakes, int expected)
    {
        Assert.Equal(expected, Share(percent, stakes));
    }

    [Theory]
    [InlineData(0, 25)]
    [InlineData(2, 25)]
    [InlineData(3, 30)] // The third round lost running on, each adds five points.
    [InlineData(5, 40)]
    [InlineData(8, 55)] // Thirty points at the most.
    [InlineData(50, 55)]
    public void Rounds_lost_running_add_to_the_share(int lost, int expected)
    {
        Assert.Equal(expected, Share(25, 0, lost));
    }

    [Fact]
    public void A_share_that_does_not_follow_the_day_stays_as_it_was_set()
    {
        Assert.Equal(25, Share(25, 1_000, auto: false));
        Assert.Equal(25, Share(25, -5_000, 9, auto: false));
        Assert.Equal(100, Share(100, 0, auto: false));
    }

    [Theory]
    [InlineData(new long[] { }, 0)]
    [InlineData(new long[] { 5 }, 0)]
    [InlineData(new long[] { -5, 0 }, 0)]
    [InlineData(new long[] { -5, 3, -1, -2 }, 2)]
    [InlineData(new long[] { -5, -4, -3 }, 3)]
    public void Rounds_lost_running_are_counted_from_the_last(long[] nets, int expected)
    {
        Assert.Equal(expected, GiveShare.LostInARow(nets));
    }
}
