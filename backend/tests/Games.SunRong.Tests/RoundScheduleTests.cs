namespace Games.SunRong.Tests;

/// <summary>A round bets, waits for the client's wheel to rest, shows the result, and opens the next — about a minute.</summary>
public sealed class RoundScheduleTests
{
    private static readonly DateTimeOffset Opens = new(2026, 11, 6, 2, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_round_opens_for_the_owners_betting_time_and_plans_the_slowest_spin()
    {
        var times = RoundSchedule.Default.TimesFrom(Opens);

        Assert.Equal(Opens, times.Opens);
        Assert.Equal(Opens.AddSeconds(25), times.Closes);
        Assert.Equal(times.Closes.AddSeconds(28.5), times.Settles);
        Assert.Equal(times.Settles.AddSeconds(7), times.Ends);
    }

    [Fact]
    public void The_close_fixes_the_settlement_where_the_clients_wheel_rests()
    {
        var closed = Opens.AddSeconds(25.3);

        // A second's wait, the style's spin, half a second's margin.
        Assert.Equal(closed.AddSeconds(28.5), RoundSchedule.Default.AfterClose(closed, 1, jackpot: false).Settles);
        Assert.Equal(closed.AddSeconds(26), RoundSchedule.Default.AfterClose(closed, 10, jackpot: false).Settles);
        Assert.Equal(closed.AddSeconds(26), RoundSchedule.Default.AfterClose(closed, 19, jackpot: false).Settles);
    }

    [Fact]
    public void A_pop_rests_ten_seconds_longer()
    {
        var closed = Opens.AddSeconds(25);
        var plain = RoundSchedule.Default.AfterClose(closed, 5, jackpot: false);
        var pop = RoundSchedule.Default.AfterClose(closed, 5, jackpot: true);

        Assert.Equal(plain.Settles, pop.Settles);
        Assert.Equal(plain.Ends.AddSeconds(10), pop.Ends);
        Assert.Equal(plain.Settles.AddSeconds(7), plain.Ends);
    }

    [Fact]
    public void No_style_settles_later_than_the_round_planned()
    {
        foreach (var style in StopStyles.All)
        {
            var times = RoundSchedule.Default.TimesFrom(Opens);
            Assert.True(RoundSchedule.Default.AfterClose(times.Closes, style, jackpot: false).Settles <= times.Settles);
        }
    }

    [Fact]
    public void A_part_of_a_round_lasts_some_time()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundSchedule(TimeSpan.Zero, TimeSpan.FromSeconds(7)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundSchedule(TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(-1)));
    }

    [Fact]
    public void A_style_the_server_never_draws_has_no_spin()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundSchedule.Default.AfterClose(Opens, 14, jackpot: false));
    }
}
