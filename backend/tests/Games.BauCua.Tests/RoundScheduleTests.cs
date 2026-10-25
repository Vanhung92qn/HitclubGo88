namespace Games.BauCua.Tests;

public sealed class RoundScheduleTests
{
    private static readonly DateTimeOffset Open = new(2026, 10, 15, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_default_schedule_has_a_twenty_second_bet_window()
    {
        Assert.Equal(TimeSpan.FromSeconds(20), RoundSchedule.Default.Betting);
    }

    [Fact]
    public void The_default_schedule_takes_bets_from_when_the_client_starts_counting()
    {
        // BauCuaController.startGame: the dish shakes 3 s, betting off, before startCountDown(20).
        Assert.Equal(TimeSpan.FromSeconds(3), RoundSchedule.Default.Start);
    }

    [Fact]
    public void Times_run_strictly_forward()
    {
        var t = RoundSchedule.Default.TimesFrom(Open);

        Assert.True(t.Opens < t.Betting);
        Assert.True(t.Betting < t.Closes);
        Assert.True(t.Closes < t.Reveals);
        Assert.True(t.Reveals < t.Settles);
        Assert.True(t.Settles < t.Ends);
        Assert.Equal(Open, t.Opens);
        Assert.Equal(Open + TimeSpan.FromSeconds(3), t.Betting);
        Assert.Equal(t.Betting + TimeSpan.FromSeconds(20), t.Closes);
        Assert.Equal(Open + TimeSpan.FromSeconds(32), t.Ends);
    }

    [Fact]
    public void The_default_schedule_is_the_live_tables_result_at_the_countdowns_end_then_the_payment_two_seconds_on()
    {
        // The live table, measured 2026-10-15 (docs/THIET-KE-BAU-CUA.md §11): result 23.0 s, payment 25.1 s, 32.1 s a round.
        var t = RoundSchedule.Default.TimesFrom(Open);

        Assert.Equal(Open + TimeSpan.FromSeconds(23.5), t.Reveals);
        Assert.Equal(Open + TimeSpan.FromSeconds(25.5), t.Settles);
        Assert.Equal(TimeSpan.FromSeconds(32), t.Ends - t.Opens);
    }

    [Theory]
    [InlineData(0.5, BauCuaPhase.Start)]
    [InlineData(2.9, BauCuaPhase.Start)]
    [InlineData(3, BauCuaPhase.Betting)]
    [InlineData(22.9, BauCuaPhase.Betting)]
    [InlineData(23.2, BauCuaPhase.Locked)]
    [InlineData(24, BauCuaPhase.Result)]
    [InlineData(31, BauCuaPhase.Finish)]
    public void PhaseAt_names_the_phase_of_the_moment(double secondsAfterOpen, BauCuaPhase expected)
    {
        var t = RoundSchedule.Default.TimesFrom(Open);
        Assert.Equal(expected, t.PhaseAt(Open + TimeSpan.FromSeconds(secondsAfterOpen)).Phase);
    }

    [Fact]
    public void A_phase_lasting_no_time_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RoundSchedule(TimeSpan.Zero, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(2)));
    }
}
