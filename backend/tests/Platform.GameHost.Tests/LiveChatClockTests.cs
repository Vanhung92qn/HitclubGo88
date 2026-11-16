using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.GameHost.Games.Live.Chat;

namespace Platform.GameHost.Tests;

/// <summary>
/// The part of the day the live games' bot chatters read (the owner, 2026-11-16): the hour in Vietnam, through the one time zone place
/// (<see cref="BusinessCalendar"/>) and the injected clock — never the machine's local time.
/// </summary>
public sealed class LiveChatClockTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    [Theory]
    [InlineData(0, DayPart.LateNight)]
    [InlineData(4, DayPart.LateNight)]
    [InlineData(5, DayPart.Morning)]
    [InlineData(10, DayPart.Morning)]
    [InlineData(11, DayPart.Noon)]
    [InlineData(12, DayPart.Noon)]
    [InlineData(13, DayPart.Afternoon)]
    [InlineData(17, DayPart.Afternoon)]
    [InlineData(18, DayPart.Evening)]
    [InlineData(23, DayPart.Evening)]
    public void The_part_is_read_from_the_hour_in_vietnam(int vietnamHour, DayPart expected)
    {
        // An instant whose +7 offset IS the Vietnam wall-clock hour: the clock converts it back to the same hour there.
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 16, vietnamHour, 30, 0, TimeSpan.FromHours(7)));
        var clock = new LiveChatClock(time, Calendar);

        Assert.Equal(expected, clock.NowPart());
    }

    [Fact]
    public void A_utc_instant_is_read_in_vietnam_not_in_utc()
    {
        // 23:30 UTC on the 15th is 06:30 in Vietnam on the 16th — Morning there, not LateNight as UTC would read it.
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 15, 23, 30, 0, TimeSpan.Zero));
        Assert.Equal(DayPart.Morning, new LiveChatClock(time, Calendar).NowPart());
    }
}
