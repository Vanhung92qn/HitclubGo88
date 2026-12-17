namespace Games.Aviator.Tests;

public sealed class RoundScheduleTests
{
    [Fact]
    public void A_part_of_no_time_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundSchedule(TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)));
}
