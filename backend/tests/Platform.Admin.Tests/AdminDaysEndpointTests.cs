using System.Globalization;
using System.Net;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin pages that read raw rows, over HTTP through the real admin host and database (docs/THIET-KE-VONG-DOI-DU-LIEU.md §12 step 11):
/// each answers a span from the oldest business day the compaction leaves whole — 30 before today, today the business calendar's — and
/// refuses the day before it with 400; that day turns at midnight in Vietnam, not in UTC. The pages that read the daily statistics keep
/// their own reach. A day before the oldest is asked alone too: a span to today from it is also one day too long, and would be refused
/// for that alone.
/// </summary>
public sealed class AdminDaysEndpointTests(PostgresFixture fixture)
{
    // 23:59:59 on 26/11 in Vietnam; a second later it is 27/11 there, and still 26/11 in UTC.
    private static readonly DateTimeOffset LastSecondOfTheDay = new(2026, 11, 26, 16, 59, 59, TimeSpan.Zero);

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // Each page of raw rows, group by group, and what it answers a span it takes on an empty database: a player's page finds no such player.
    private static readonly (string Page, HttpStatusCode Taken)[] RawPages =
    [
        ("/api/admin/ban-ca/sessions?game=400", HttpStatusCode.OK),
        ("/api/admin/ban-ca/stats?game=400", HttpStatusCode.OK),
        ("/api/admin/ban-ca/players?game=400", HttpStatusCode.OK),
        ("/api/admin/ban-ca/sessions?game=2400", HttpStatusCode.OK),
        ("/api/admin/ban-ca/stats?game=2400", HttpStatusCode.OK),
        ("/api/admin/ban-ca/players?game=2400", HttpStatusCode.OK),
        ("/api/admin/card-stats", HttpStatusCode.OK),
        ("/api/admin/card-players", HttpStatusCode.OK),
        ("/api/admin/cc30-slots/421/board", HttpStatusCode.OK),
        ("/api/admin/games/302/lode-board", HttpStatusCode.OK),
        ("/api/admin/games/303/lode-board", HttpStatusCode.OK),
        ("/api/admin/slots/199/board", HttpStatusCode.OK),
        ("/api/admin/slot/plays", HttpStatusCode.OK),
        ("/api/admin/slot/players", HttpStatusCode.OK),
        ("/api/admin/slot/players/987654321", HttpStatusCode.NotFound),
        ("/api/admin/slot/jackpots", HttpStatusCode.OK),
    ];

    // The pages of the daily statistics: Sicbo's and Trên Dưới's periods and the mini slots' watch reach 92 days, the Slot section's statistics 367.
    private static readonly string[] StatisticsPages =
    [
        "/api/admin/games/407/sicbo-period",
        "/api/admin/tren-duoi/period",
        "/api/admin/slots/watch",
        "/api/admin/slot/stats",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_page_of_raw_rows_answers_from_the_oldest_whole_day_and_refuses_the_day_before()
    {
        var clock = new FakeTimeProvider(LastSecondOfTheDay);
        await using var admin = new AdminOverDatabase(await fixture.CreateDatabaseAsync(), clock);
        using var client = await admin.SignedInAsync(Ct);
        var today = AdminDays.Today(Calendar, clock);
        Assert.Equal(new DateOnly(2026, 11, 26), today);

        var wrong = new List<string>();
        foreach (var (page, taken) in RawPages)
        {
            await ExpectAsync(client, page, today.AddDays(-30), today, taken, wrong);
            await ExpectAsync(client, page, today.AddDays(-31), today.AddDays(-31), HttpStatusCode.BadRequest, wrong);
            await ExpectAsync(client, page, today.AddDays(-31), today, HttpStatusCode.BadRequest, wrong);
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    [Fact]
    public async Task The_oldest_whole_day_moves_on_at_midnight_in_Vietnam_not_in_UTC()
    {
        var clock = new FakeTimeProvider(LastSecondOfTheDay);
        await using var admin = new AdminOverDatabase(await fixture.CreateDatabaseAsync(), clock);
        using var client = await admin.SignedInAsync(Ct);
        var yesterday = AdminDays.Today(Calendar, clock);

        // 00:00 on 27/11 in Vietnam: a new business day, the same UTC date as a second before.
        clock.Advance(TimeSpan.FromSeconds(1));
        var today = AdminDays.Today(Calendar, clock);
        Assert.Equal(yesterday.AddDays(1), today);
        Assert.Equal(DateOnly.FromDateTime(LastSecondOfTheDay.UtcDateTime), DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));

        var wrong = new List<string>();
        foreach (var (page, taken) in RawPages)
        {
            await ExpectAsync(client, page, today.AddDays(-30), today.AddDays(-30), taken, wrong);
            await ExpectAsync(client, page, yesterday.AddDays(-30), yesterday.AddDays(-30), HttpStatusCode.BadRequest, wrong);
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    [Fact]
    public async Task The_pages_of_the_daily_statistics_keep_their_reach()
    {
        var clock = new FakeTimeProvider(LastSecondOfTheDay);
        await using var admin = new AdminOverDatabase(await fixture.CreateDatabaseAsync(), clock);
        using var client = await admin.SignedInAsync(Ct);
        var today = AdminDays.Today(Calendar, clock);

        var wrong = new List<string>();
        foreach (var page in StatisticsPages)
        {
            await ExpectAsync(client, page, today.AddDays(-60), today, HttpStatusCode.OK, wrong);
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    private static async Task ExpectAsync(HttpClient client, string page, DateOnly from, DateOnly to, HttpStatusCode expected, List<string> wrong)
    {
        var query = $"{page}{(page.Contains('?', StringComparison.Ordinal) ? '&' : '?')}from={from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}&to={to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        using var response = await client.GetAsync(new Uri(query, UriKind.Relative), Ct);
        if (response.StatusCode != expected)
        {
            wrong.Add($"{query}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}, {(int)expected} expected");
        }
    }
}
