using Platform.Api.Dialects.SimmsJson;

namespace Platform.Identity.Tests;

/// <summary>
/// The day Aviator Classic's ranking shows for the day its picker asks (docs/cong/go88/HOP-DONG-AVIATOR.md §10.1): today and the six business
/// days before it, the day asked read strictly as <c>dd/MM/yyyy</c> (the form the client sends, PXH:559-565), anything else today; no next
/// day on today, no day before on the first, so the picker's buttons never leave the range.
/// </summary>
public sealed class AviatorClassicRankingDayTests
{
    private static readonly DateOnly Today = new(2026, 12, 16);

    [Fact]
    public void No_day_asked_or_today_asked_is_today_with_no_next_day()
    {
        var today = new SimmsJsonRest.RankingDay(Today, null, new DateOnly(2026, 12, 15));
        Assert.Equal(today, DayOf(null));
        Assert.Equal(today, DayOf(""));
        Assert.Equal(today, DayOf("16/12/2026"));
    }

    [Fact]
    public void A_day_inside_the_range_is_that_day_between_its_neighbours_and_its_first_has_no_day_before()
    {
        Assert.Equal(new SimmsJsonRest.RankingDay(new(2026, 12, 13), new(2026, 12, 14), new(2026, 12, 12)), DayOf("13/12/2026"));
        Assert.Equal(new SimmsJsonRest.RankingDay(new(2026, 12, 10), new(2026, 12, 11), null), DayOf("10/12/2026"));
        // Across a month and a year: the range is days, not dates of one month.
        Assert.Equal(new SimmsJsonRest.RankingDay(new(2026, 12, 31), new(2027, 1, 1), new(2026, 12, 30)), SimmsJsonRest.AviatorClassicRankingDayOf("31/12/2026", new(2027, 1, 3)));
    }

    [Theory]
    [InlineData("09/12/2026")] // the day before the range's first
    [InlineData("17/12/2026")] // tomorrow: a client clock past its midnight before ours
    [InlineData("16/12/2025")]
    [InlineData("01/01/0001")]
    [InlineData("31/12/9999")]
    public void A_day_out_of_the_range_is_today(string asked) => Assert.Equal(Today, DayOf(asked).Day);

    [Theory]
    [InlineData("16-12-2026")]
    [InlineData("2026/12/16")]
    [InlineData("2026-12-16")]
    [InlineData("6/12/2026")]
    [InlineData("13/12/26")]
    [InlineData("13/12/2026 ")]
    [InlineData(" 13/12/2026")]
    [InlineData("12/13/2026")]
    [InlineData("31/02/2026")]
    [InlineData("13/12/2026&x")]
    [InlineData("hôm nay")]
    public void A_day_in_any_other_form_is_today(string asked) => Assert.Equal(Today, DayOf(asked).Day);

    [Fact]
    public void The_pickers_buttons_walk_the_seven_days_and_stop_at_both_ends()
    {
        var walked = new List<DateOnly>();
        for (DateOnly? day = Today; day is { } at; day = DayOf(Text(at)).Prev)
        {
            walked.Add(DayOf(Text(at)).Day);
        }

        Assert.Equal(Enumerable.Range(0, SimmsJsonRest.AviatorClassicRankingDays).Select(back => Today.AddDays(-back)), walked);

        walked.Clear();
        for (DateOnly? day = Today.AddDays(1 - SimmsJsonRest.AviatorClassicRankingDays); day is { } at; day = DayOf(Text(at)).Next)
        {
            walked.Add(at);
        }

        Assert.Equal(SimmsJsonRest.AviatorClassicRankingDays, walked.Count);
        Assert.Equal(Today, walked[^1]);
    }

    private static SimmsJsonRest.RankingDay DayOf(string? asked) => SimmsJsonRest.AviatorClassicRankingDayOf(asked, Today);

    private static string Text(DateOnly day) => day.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
}
