namespace Games.Sicbo.Tests;

/// <summary>The round's instants and phases, as the live game plays them (docs/HOP-DONG-SICBO.md §7).</summary>
public sealed class RoundScheduleTests
{
    private static readonly DateTimeOffset Open = new(2026, 10, 11, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_round_lasts_58_05_seconds_or_70_05_with_a_bonus()
    {
        var plain = RoundSchedule.Measured.TimesFrom(Open, hasBonus: false);
        Assert.Equal(Open.AddSeconds(5), plain.Betting);
        Assert.Equal(Open.AddSeconds(37), plain.Closes);
        Assert.Equal(Open.AddMilliseconds(40_050), plain.Reveals);
        Assert.Equal(Open.AddMilliseconds(50_050), plain.Settles);
        Assert.Equal(Open.AddMilliseconds(58_050), plain.Ends);

        var bonused = RoundSchedule.Measured.TimesFrom(Open, hasBonus: true);
        Assert.Equal(Open.AddMilliseconds(62_050), bonused.Settles);
        Assert.Equal(Open.AddMilliseconds(70_050), bonused.Ends);
    }

    [Fact]
    public void Each_phase_is_told_with_the_end_the_client_counts_down_to()
    {
        var schedule = RoundSchedule.Measured;
        var times = schedule.TimesFrom(Open, hasBonus: false);

        Assert.Equal(new PhaseWindow(SicboPhase.Start, Open, times.Betting), times.PhaseAt(Open, schedule));
        Assert.Equal(new PhaseWindow(SicboPhase.Betting, times.Betting, times.Betting.AddSeconds(35)), times.PhaseAt(times.Betting, schedule));
        Assert.Equal(SicboPhase.Betting, times.PhaseAt(times.Closes.AddTicks(-1), schedule).Phase);
        Assert.Equal(new PhaseWindow(SicboPhase.EndBetting, times.Closes, times.Closes.AddSeconds(8)), times.PhaseAt(times.Closes, schedule));
        Assert.Equal(new PhaseWindow(SicboPhase.ShowResult, times.Reveals, times.Settles), times.PhaseAt(times.Reveals, schedule));
        Assert.Equal(new PhaseWindow(SicboPhase.Finish, times.Settles, times.Ends), times.PhaseAt(times.Settles, schedule));
        Assert.Equal(SicboPhase.Finish, times.PhaseAt(times.Ends.AddMinutes(1), schedule).Phase);
    }

    [Fact]
    public void A_schedule_out_of_shape_is_refused()
    {
        var second = TimeSpan.FromSeconds(1);
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundSchedule(TimeSpan.Zero, second, second, second, second, second, second, second));
        Assert.Throws<ArgumentException>(() => new RoundSchedule(second, second * 2, second, second, second, second, second, second));
        Assert.Throws<ArgumentException>(() => new RoundSchedule(second, second, second, second * 2, second, second, second, second));
    }
}
