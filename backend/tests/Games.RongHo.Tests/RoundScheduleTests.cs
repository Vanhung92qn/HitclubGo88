namespace Games.RongHo.Tests;

public sealed class RoundScheduleTests
{
    private static readonly DateTimeOffset Open = new(2026, 10, 28, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The client counts 17 s from 2.5 s after START_GAME (RHViewController.ts:1180-1193): it stops at 19.5 s; the
    /// server takes bets from 2.5 s to 20 s, half a second past it.</summary>
    [Fact]
    public void The_default_schedule_takes_bets_while_the_client_counts_and_half_a_second_more()
    {
        var times = RoundSchedule.Default.TimesFrom(Open);
        Assert.Equal(TimeSpan.FromSeconds(2.5), times.Betting - Open);
        Assert.Equal(TimeSpan.FromSeconds(20), times.Closes - Open);
    }

    /// <summary>A table counts down to where a client counting from START_GAME stops: every client shows the same seconds.</summary>
    [Fact]
    public void The_countdown_ends_where_the_clients_own_count_stops_and_never_past_the_close()
    {
        Assert.Equal(TimeSpan.FromSeconds(19.5), RoundSchedule.Default.TimesFrom(Open).CountdownEnds - Open);

        var quick = new RoundSchedule(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        var times = quick.TimesFrom(Open);
        Assert.Equal(times.Closes, times.CountdownEnds);
    }

    [Fact]
    public void The_default_schedule_shows_the_cards_at_twenty_and_a_half_seconds_and_pays_four_seconds_later()
    {
        var times = RoundSchedule.Default.TimesFrom(Open);
        Assert.Equal(TimeSpan.FromSeconds(20.5), times.Reveals - Open);
        Assert.Equal(TimeSpan.FromSeconds(24.5), times.Settles - Open);
        Assert.Equal(TimeSpan.FromSeconds(32), times.Ends - Open);
        Assert.Equal(TimeSpan.FromSeconds(32), RoundSchedule.Default.Length);
    }

    [Fact]
    public void Times_run_strictly_forward()
    {
        var times = RoundSchedule.Default.TimesFrom(Open);
        Assert.True(times.Opens < times.Betting);
        Assert.True(times.Betting < times.Closes);
        Assert.True(times.Closes < times.Reveals);
        Assert.True(times.Reveals < times.Settles);
        Assert.True(times.Settles < times.Ends);
    }

    [Theory]
    [InlineData(0, RongHoPhase.Start)]
    [InlineData(2.4, RongHoPhase.Start)]
    [InlineData(2.5, RongHoPhase.Betting)]
    [InlineData(19.9, RongHoPhase.Betting)]
    [InlineData(20, RongHoPhase.Locked)]
    [InlineData(20.5, RongHoPhase.Result)]
    [InlineData(24.4, RongHoPhase.Result)]
    [InlineData(24.5, RongHoPhase.Finish)]
    [InlineData(40, RongHoPhase.Finish)]
    public void PhaseAt_names_the_phase_of_the_moment(double secondsAfterOpen, RongHoPhase expected)
    {
        var times = RoundSchedule.Default.TimesFrom(Open);
        Assert.Equal(expected, times.PhaseAt(Open + TimeSpan.FromSeconds(secondsAfterOpen)).Phase);
    }

    [Fact]
    public void A_phase_lasting_no_time_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RoundSchedule(TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RoundSchedule(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(-1)));
    }
}
