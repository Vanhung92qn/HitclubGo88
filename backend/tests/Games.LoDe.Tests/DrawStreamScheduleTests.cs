using Platform.Core.Time;

namespace Games.LoDe.Tests;

/// <summary>Lô Đề Nhanh's draw streams on the business day of Vietnam (CLAUDE.md rule 14), across midnight.</summary>
public sealed class DrawStreamScheduleTests
{
    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
    private static readonly DrawStreamSchedule OneMinute = new(60);

    private static DateTimeOffset Local(int day, int hour, int minute, int second = 0, int millisecond = 0) =>
        new(2026, 10, day, hour, minute, second, millisecond, TimeSpan.FromHours(7));

    [Fact]
    public void The_first_draw_of_a_day_closes_a_period_after_midnight_in_vietnam()
    {
        var draw = OneMinute.OpenAt(Vietnam, Local(28, 0, 0));

        Assert.Equal("20261028-0001", draw.Key);
        Assert.Equal(Local(28, 0, 1), draw.ClosesAt);
    }

    [Fact]
    public void At_the_instant_a_draw_closes_the_next_one_is_open()
    {
        Assert.Equal("20261028-0001", OneMinute.OpenAt(Vietnam, Local(28, 0, 0, 59, 999)).Key);
        Assert.Equal("20261028-0002", OneMinute.OpenAt(Vietnam, Local(28, 0, 1)).Key);
        Assert.Equal("20261028-0755", OneMinute.OpenAt(Vietnam, Local(28, 12, 34, 56)).Key);
    }

    [Fact]
    public void The_last_draw_of_a_day_closes_at_the_next_midnight()
    {
        var last = OneMinute.OpenAt(Vietnam, Local(28, 23, 59, 30));
        var first = OneMinute.OpenAt(Vietnam, Local(29, 0, 0));

        Assert.Equal("20261028-1440", last.Key);
        Assert.Equal(Local(29, 0, 0), last.ClosesAt);
        Assert.Equal("20261029-0001", first.Key);
        Assert.Equal(first, OneMinute.Next(Vietnam, last));
        Assert.Equal(last, OneMinute.Previous(Vietnam, first));
    }

    [Fact]
    public void Midnight_in_vietnam_is_five_in_the_afternoon_utc()
    {
        // 2026-10-28 00:00 +07:00 = 2026-10-27 17:00 UTC: the day is Vietnam's, not UTC's.
        var draw = OneMinute.OpenAt(Vietnam, new DateTimeOffset(2026, 10, 27, 17, 0, 30, TimeSpan.Zero));

        Assert.Equal("20261028-0001", draw.Key);
    }

    [Theory]
    [InlineData(60, 1_440)]
    [InlineData(180, 480)]
    [InlineData(300, 288)]
    public void Each_stream_has_a_whole_number_of_draws_a_day(int period, int draws)
    {
        var schedule = new DrawStreamSchedule(period);
        var day = new DateOnly(2026, 10, 28);

        Assert.Equal(Local(29, 0, 0), schedule.Draw(Vietnam, day, draws).ClosesAt);
        Assert.Throws<ArgumentOutOfRangeException>(() => schedule.Draw(Vietnam, day, draws + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => schedule.Draw(Vietnam, day, 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-60)]
    [InlineData(7)]   // 86,400 is not a multiple of 7
    public void A_period_must_divide_a_day(int period) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new DrawStreamSchedule(period));

    [Fact]
    public void A_draw_id_reads_back_as_the_client_sends_it()
    {
        Assert.True(DrawStreamSchedule.TryParseKey("20261028-0755", out var day, out var sequence));
        Assert.Equal((new DateOnly(2026, 10, 28), 755), (day, sequence));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("20261028-755")]
    [InlineData("202610280755")]
    [InlineData("20261028_0755")]
    [InlineData("20261328-0001")]   // month 13
    [InlineData("20261028-0000")]   // draws count from 1
    [InlineData("20261028-+755")]
    [InlineData("20261028- 755")]
    public void Anything_else_is_not_a_draw_id(string? key) =>
        Assert.False(DrawStreamSchedule.TryParseKey(key, out _, out _));
}
