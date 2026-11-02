namespace Games.Aviator.Tests;

public sealed class RoundScheduleTests
{
    [Fact]
    public void The_default_is_the_clients_own_count_and_the_owners_second()
    {
        var schedule = RoundSchedule.Default;
        Assert.Equal(TimeSpan.FromSeconds(8), schedule.Betting);
        Assert.Equal(TimeSpan.FromSeconds(3), schedule.TakeOff);
        Assert.Equal(TimeSpan.FromSeconds(1), schedule.CrashToEnd);
        Assert.Equal(TimeSpan.FromSeconds(3), schedule.Rest);
    }

    [Fact]
    public void A_part_of_no_time_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundSchedule(TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)));
}
