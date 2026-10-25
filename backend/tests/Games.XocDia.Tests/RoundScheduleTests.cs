namespace Games.XocDia.Tests;

public sealed class RoundScheduleTests
{
    private static readonly DateTimeOffset Opens = new(2026, 10, 15, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_default_schedule_bets_for_twenty_seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(20), RoundSchedule.Default.Betting);
        Assert.Equal(TimeSpan.FromSeconds(3), RoundSchedule.Default.Shaking);
    }

    [Fact]
    public void The_instants_follow_the_phase_lengths_in_order()
    {
        var times = RoundSchedule.Default.TimesFrom(Opens);

        Assert.Equal(Opens, times.Opens);
        Assert.Equal(Opens.AddSeconds(3), times.BettingStarts);
        Assert.Equal(Opens.AddSeconds(23), times.Closes);
        Assert.Equal(Opens.AddSeconds(25), times.Reveals);
        Assert.Equal(Opens.AddSeconds(30), times.Settles);
        Assert.Equal(Opens.AddSeconds(33), times.Ends);
    }

    [Theory]
    [InlineData(0, XocDiaPhase.Shaking)]
    [InlineData(2, XocDiaPhase.Shaking)]
    [InlineData(3, XocDiaPhase.Betting)]
    [InlineData(22, XocDiaPhase.Betting)]
    [InlineData(23, XocDiaPhase.Locked)]
    [InlineData(24, XocDiaPhase.Locked)]
    [InlineData(25, XocDiaPhase.Revealing)]
    [InlineData(29, XocDiaPhase.Revealing)]
    [InlineData(30, XocDiaPhase.Finished)]
    [InlineData(100, XocDiaPhase.Finished)]
    public void The_phase_at_a_moment_is_the_window_it_falls_in(int second, XocDiaPhase phase)
    {
        var times = RoundSchedule.Default.TimesFrom(Opens);
        Assert.Equal(phase, times.PhaseAt(Opens.AddSeconds(second)));
    }

    [Theory]
    [InlineData(2, false)]  // shaking
    [InlineData(3, true)]   // betting opens
    [InlineData(22, true)]
    [InlineData(23, false)] // betting closed
    public void Bets_are_taken_only_in_the_betting_window(int second, bool taken)
    {
        var times = RoundSchedule.Default.TimesFrom(Opens);
        Assert.Equal(taken, times.TakesBetsAt(Opens.AddSeconds(second)));
    }

    [Fact]
    public void A_phase_must_last_some_time() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundSchedule(
            TimeSpan.Zero, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(3)));
}
