namespace Games.Baccarat.Tests;

/// <summary>A round's instants, and the phase the client is told at any moment.</summary>
public sealed class RoundScheduleTests
{
    private static readonly DateTimeOffset Opens = new(2026, 10, 28, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(4, 6, 51)]
    [InlineData(5, 9, 54)]
    [InlineData(6, 12, 57)]
    public void The_approved_schedule_shows_each_coup_as_long_as_the_client_needs(int cards, int reveal, int round)
    {
        var times = RoundSchedule.Approved.TimesFrom(Opens, cards);

        Assert.Equal(Opens.AddSeconds(9), times.Betting);
        Assert.Equal(Opens.AddSeconds(34), times.Closes);
        Assert.Equal(Opens.AddSeconds(37), times.Reveals);
        Assert.Equal(Opens.AddSeconds(37 + reveal), times.Settles);
        Assert.Equal(Opens.AddSeconds(round), times.Ends);
    }

    [Fact]
    public void Only_the_settle_and_the_end_depend_on_the_coup()
    {
        var four = RoundSchedule.Approved.TimesFrom(Opens, 4);
        var six = RoundSchedule.Approved.TimesFrom(Opens, 6);
        Assert.Equal((four.Opens, four.Betting, four.Closes, four.Reveals), (six.Opens, six.Betting, six.Closes, six.Reveals));
        Assert.NotEqual(four.Settles, six.Settles);
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundSchedule.Approved.TimesFrom(Opens, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundSchedule.Approved.TimesFrom(Opens, 7));
    }

    [Fact]
    public void Each_phase_is_told_with_its_real_end()
    {
        var times = RoundSchedule.Approved.TimesFrom(Opens, 5);

        Assert.Equal(new PhaseWindow(BaccaratPhase.Start, Opens, times.Betting), times.PhaseAt(Opens));
        Assert.Equal(new PhaseWindow(BaccaratPhase.Betting, times.Betting, times.Closes), times.PhaseAt(times.Betting));
        Assert.Equal(new PhaseWindow(BaccaratPhase.Betting, times.Betting, times.Closes), times.PhaseAt(times.Closes.AddTicks(-1)));
        Assert.Equal(new PhaseWindow(BaccaratPhase.EndBetting, times.Closes, times.Reveals), times.PhaseAt(times.Closes));
        Assert.Equal(new PhaseWindow(BaccaratPhase.ShowResult, times.Reveals, times.Settles), times.PhaseAt(times.Reveals));
        Assert.Equal(new PhaseWindow(BaccaratPhase.Finish, times.Settles, times.Ends), times.PhaseAt(times.Settles));
        Assert.Equal(BaccaratPhase.Finish, times.PhaseAt(times.Ends.AddSeconds(5)).Phase);
    }

    [Fact]
    public void A_phase_lasts_some_time()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundSchedule(TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.Zero, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundSchedule(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(-1), TimeSpan.FromSeconds(1)));
    }
}
