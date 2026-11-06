namespace Games.Qilin.Tests;

public sealed class RoundScheduleTests
{
    [Fact]
    public void The_owners_round_bets_28_seconds_settles_13_and_a_half_later_and_rests_6()
    {
        var opens = new DateTimeOffset(2026, 11, 6, 12, 0, 0, TimeSpan.Zero);
        var times = RoundSchedule.Default.TimesFrom(opens);
        Assert.Equal(opens.AddSeconds(28), times.Closes);
        Assert.Equal(opens.AddSeconds(41.5), times.Settles);
        Assert.Equal(opens.AddSeconds(47.5), times.Ends);
    }

    [Fact]
    public void A_pop_rests_three_seconds_longer()
    {
        var closed = new DateTimeOffset(2026, 11, 6, 12, 0, 30, TimeSpan.Zero);
        Assert.Equal((closed.AddSeconds(13.5), closed.AddSeconds(19.5)), RoundSchedule.Default.AfterClose(closed, jackpot: false));
        Assert.Equal((closed.AddSeconds(13.5), closed.AddSeconds(22.5)), RoundSchedule.Default.AfterClose(closed, jackpot: true));
    }

    [Fact]
    public void A_part_of_no_length_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RoundSchedule(TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.Zero));
}
