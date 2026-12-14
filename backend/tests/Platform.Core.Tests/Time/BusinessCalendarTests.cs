using Platform.Core.Time;

namespace Platform.Core.Tests.Time;

public sealed class BusinessCalendarTests
{
    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    [Fact]
    public void Last_millisecond_before_17_00_utc_belongs_to_the_previous_business_day()
    {
        var instant = new DateTimeOffset(2026, 10, 5, 16, 59, 59, 999, TimeSpan.Zero);

        Assert.Equal(new DateOnly(2026, 10, 5), Vietnam.BusinessDayOf(instant));
    }

    [Fact]
    public void Midnight_in_Vietnam_is_17_00_utc_and_starts_the_next_business_day()
    {
        var instant = new DateTimeOffset(2026, 10, 5, 17, 0, 0, TimeSpan.Zero);

        Assert.Equal(new DateOnly(2026, 10, 6), Vietnam.BusinessDayOf(instant));
    }

    [Fact]
    public void Offset_of_the_input_does_not_change_the_business_day()
    {
        var utc = new DateTimeOffset(2026, 10, 5, 17, 0, 0, TimeSpan.Zero);
        var sameInstantInNewYork = utc.ToOffset(TimeSpan.FromHours(-4));

        Assert.Equal(Vietnam.BusinessDayOf(utc), Vietnam.BusinessDayOf(sameInstantInNewYork));
    }

    [Fact]
    public void A_business_day_starts_at_17_00_utc_the_day_before_and_holds_what_its_instants_are_in()
    {
        var start = Vietnam.StartOf(new DateOnly(2026, 10, 9));

        Assert.Equal(new DateTimeOffset(2026, 10, 8, 17, 0, 0, TimeSpan.Zero), start);
        Assert.Equal(new DateOnly(2026, 10, 9), Vietnam.BusinessDayOf(start));
        Assert.Equal(new DateOnly(2026, 10, 8), Vietnam.BusinessDayOf(start.AddTicks(-1)));
    }

    [Theory]
    [InlineData(2026, 12, 14, 2026, 12, 14)] // a Monday is its own week's first day
    [InlineData(2026, 12, 20, 2026, 12, 14)] // the Sunday after it closes that week
    [InlineData(2026, 12, 21, 2026, 12, 21)] // the next Monday opens the next one
    [InlineData(2026, 12, 17, 2026, 12, 14)]
    [InlineData(2027, 1, 2, 2026, 12, 28)] // across a year's end
    public void A_business_week_begins_on_the_monday_of_its_days(int year, int month, int day, int mondayYear, int mondayMonth, int mondayDay)
    {
        Assert.Equal(new DateOnly(mondayYear, mondayMonth, mondayDay), BusinessCalendar.WeekStartOf(new DateOnly(year, month, day)));
    }

    [Fact]
    public void A_business_week_turns_at_00_00_in_vietnam_not_at_00_00_utc()
    {
        // Sunday 2026-12-20 23:59:59 in Vietnam is 16:59:59 UTC: still the week of Monday the 14th; a second later, the 21st's.
        var lastSecond = new DateTimeOffset(2026, 12, 20, 16, 59, 59, TimeSpan.Zero);
        Assert.Equal(new DateOnly(2026, 12, 14), BusinessCalendar.WeekStartOf(Vietnam.BusinessDayOf(lastSecond)));
        Assert.Equal(new DateOnly(2026, 12, 21), BusinessCalendar.WeekStartOf(Vietnam.BusinessDayOf(lastSecond.AddSeconds(1))));
        Assert.Equal(lastSecond.AddSeconds(1), Vietnam.StartOf(new DateOnly(2026, 12, 21)));
    }

    [Fact]
    public void Unknown_time_zone_refuses_to_start()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => BusinessCalendar.FromTimeZoneId("Mars/Olympus_Mons"));

        Assert.Contains("refusing to run", error.Message, StringComparison.Ordinal);
    }
}
