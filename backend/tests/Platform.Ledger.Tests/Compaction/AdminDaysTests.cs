using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// The days an admin page of raw rows answers (AdminDays, docs/THIET-KE-VONG-DOI-DU-LIEU.md §12 step 11): from the oldest business day the
/// compaction leaves whole — 30 before today, today the business calendar's — and not a day before; that day turns at midnight in
/// Vietnam, and it is where a compaction run cuts.
/// </summary>
public sealed class AdminDaysTests(PostgresFixture fixture)
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_page_of_raw_rows_answers_from_the_oldest_whole_day_and_not_a_day_before()
    {
        // 26/11, 10:00 in Vietnam.
        var today = AdminDays.Today(Calendar, new SetClock(new DateTimeOffset(2026, 11, 26, 3, 0, 0, TimeSpan.Zero)));

        Assert.Equal(new DateOnly(2026, 11, 26), today);
        Assert.Equal(new DateOnly(2026, 10, 27), AdminDays.OldestWhole(today));
        Assert.Equal(LedgerCompactor.DetailDays + 1, AdminDays.MostDays);
        Assert.True(AdminDays.Answers(today.AddDays(-30), today, today));
        Assert.True(AdminDays.Answers(today.AddDays(-30), today.AddDays(-30), today));
        Assert.True(AdminDays.Answers(today, today, today));
        Assert.False(AdminDays.Answers(today.AddDays(-31), today, today));
        Assert.False(AdminDays.Answers(today.AddDays(-31), today.AddDays(-31), today));
        Assert.False(AdminDays.Answers(today, today.AddDays(-1), today));
        Assert.False(AdminDays.Answers(today.AddDays(-30), today.AddDays(1), today));
    }

    [Fact]
    public void Today_is_the_business_calendars_so_the_oldest_day_turns_at_midnight_in_Vietnam()
    {
        // 23:59:59 on 26/11 in Vietnam, then 00:00 on 27/11: 16:59:59 and 17:00 in UTC, the same UTC date.
        var before = AdminDays.Today(Calendar, new SetClock(new DateTimeOffset(2026, 11, 26, 16, 59, 59, TimeSpan.Zero)));
        var after = AdminDays.Today(Calendar, new SetClock(new DateTimeOffset(2026, 11, 26, 17, 0, 0, TimeSpan.Zero)));

        Assert.Equal((new DateOnly(2026, 11, 26), new DateOnly(2026, 11, 27)), (before, after));
        Assert.True(AdminDays.Answers(new DateOnly(2026, 10, 27), before, before));
        Assert.False(AdminDays.Answers(new DateOnly(2026, 10, 27), after, after));
        Assert.True(AdminDays.Answers(new DateOnly(2026, 10, 28), after, after));
    }

    [Fact]
    public async Task The_oldest_whole_day_starts_where_a_compaction_run_cuts()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);

        // A run cuts by the database's clock: read on both sides of it, a run across midnight in Vietnam has two days it may cut at.
        var before = await DatabaseNowAsync(db);
        var plan = await world.Compactor().RunAsync("the tests", dryRun: true, Ct);
        var after = await DatabaseNowAsync(db);

        Assert.Equal(CompactionVerdict.Planned, plan.Verdict);
        var cuts = new[] { before, after }
            .Select(at => CompactionWorld.Calendar.StartOf(AdminDays.OldestWhole(AdminDays.Today(CompactionWorld.Calendar, new SetClock(at)))))
            .Distinct()
            .ToArray();
        Assert.Contains(plan.Cutoff!.Value, cuts);
    }

    private static async Task<DateTimeOffset> DatabaseNowAsync(TestDatabase db) =>
        new(DateTime.SpecifyKind(await db.ScalarAsync<DateTime>("SELECT clock_timestamp()"), DateTimeKind.Utc));

    private sealed class SetClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
