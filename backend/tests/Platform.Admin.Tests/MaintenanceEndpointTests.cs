using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// Hệ thống › Bảo trì over HTTP, through the real admin host and database (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 15): the page reads
/// the nightly host reports (V512) and the newest compaction, reconciliation and retention runs (V212, V504, V513) as backoffice_app, says
/// their numbers as they were written, and warns as MaintenanceVerdict says — a host report older than 26 hours turns the page red. Every
/// row is stamped by the database's clock, as the real ones are; the admin's own clock only signs the session in.
/// </summary>
public sealed class MaintenanceEndpointTests(PostgresFixture fixture)
{
    private const string Page = "/api/admin/maintenance";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_page_needs_a_session()
    {
        await using var admin = new AdminOverDatabase(await fixture.CreateDatabaseAsync(), new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = admin.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        using var answer = await client.GetAsync(Page, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
    }

    [Fact]
    public async Task A_night_on_time_is_calm_and_says_its_numbers_as_they_were_written()
    {
        var db = await fixture.CreateDatabaseAsync();
        await SeedCalmAsync(db);
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);

        using var view = await ReadAsync(client);
        var root = view.RootElement;

        Assert.Empty(root.GetProperty("alerts").EnumerateArray());
        var host = root.GetProperty("host");
        Assert.Equal(92487929856, host.GetProperty("diskBytes").GetInt64());
        Assert.Equal(32600000000, host.GetProperty("buildCacheReclaimableBytes").GetInt64());
        Assert.Equal(44.5, host.GetProperty("diskPercent").GetDouble());
        Assert.Equal(["sport-cap"], host.GetProperty("removed").EnumerateArray().Select(n => n.GetString()));
        Assert.Equal(2, root.GetProperty("hosts").GetArrayLength());
        // 5.38 GB now against 5.20 GB a day before (each row's clock_timestamp() a few microseconds apart).
        Assert.InRange(root.GetProperty("dbGrowthPerDay").GetInt64(), 179_990_000, 180_010_000);
        Assert.True(root.GetProperty("dbBytes").GetInt64() > 0);
        Assert.Equal("scheduled", root.GetProperty("compaction").GetProperty("startedBy").GetString());
        Assert.True(root.GetProperty("reconcile").GetProperty("clean").GetBoolean());
        Assert.Equal(3, root.GetProperty("retention").GetArrayLength());
    }

    [Theory]
    [InlineData("25 hours 59 minutes", false)]
    [InlineData("26 hours 1 minute", true)]
    public async Task A_host_report_older_than_twenty_six_hours_turns_the_page_red(string age, bool red)
    {
        var db = await fixture.CreateDatabaseAsync();
        await SeedCalmAsync(db);
        await ExecuteAsync(db, $"UPDATE report.host_check SET checked_at = clock_timestamp() - interval '{age}' WHERE id = (SELECT max(id) FROM report.host_check)");
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);

        using var view = await ReadAsync(client);
        var alerts = view.RootElement.GetProperty("alerts").EnumerateArray().ToList();

        if (red)
        {
            var stale = Assert.Single(alerts);
            Assert.Equal(("urgent", "stale_report"), (stale.GetProperty("level").GetString(), stale.GetProperty("kind").GetString()));
        }
        else
        {
            Assert.Empty(alerts);
        }
    }

    [Fact]
    public async Task A_dry_run_is_shown_but_neither_restarts_a_clock_nor_hides_a_failure()
    {
        var db = await fixture.CreateDatabaseAsync();
        await SeedCalmAsync(db);
        await ExecuteAsync(db,
            """
            UPDATE report.host_check SET checked_at = clock_timestamp() - interval '27 hours' WHERE id = (SELECT max(id) FROM report.host_check);
            INSERT INTO report.host_check (checked_at, dry_run, disk_bytes, disk_used_bytes, disk_free_bytes, images_bytes, containers_bytes,
                                           volumes_bytes, build_cache_bytes, build_cache_reclaimable_bytes, db_bytes, removed, unmeasured)
            VALUES (clock_timestamp() - interval '5 minutes', true, 92487929856, 73748566016, 18722586624, 1, 1, 1, 1, 0, 5390000000, '{}', '{}');
            UPDATE report.retention_run SET failed = 'timeout' WHERE family = 'live_round';
            INSERT INTO report.retention_run (family, dry_run, cutoff, rows, batches, started_at, finished_at, ran_by)
            VALUES ('live_round', true, clock_timestamp() - interval '30 days', 40, 0, clock_timestamp() - interval '1 minute', clock_timestamp(), 'hung');
            """);
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);

        using var view = await ReadAsync(client);
        var root = view.RootElement;
        var alerts = root.GetProperty("alerts").EnumerateArray().Select(a => (a.GetProperty("kind").GetString(), a.GetProperty("subject").GetString())).ToList();

        // The night judged is the newest real one, 27 hours old; the dry run 5 minutes old is listed, first among the reports.
        Assert.Contains(("stale_report", null), alerts);
        Assert.False(root.GetProperty("host").GetProperty("dryRun").GetBoolean());
        Assert.True(root.GetProperty("hosts")[0].GetProperty("dryRun").GetBoolean());
        // live_round's real pass failed; a dry run since does not hide it.
        Assert.Contains(("retention_failed", "live_round"), alerts);
        Assert.Equal("timeout", root.GetProperty("retention").EnumerateArray().Single(r => r.GetProperty("family").GetString() == "live_round").GetProperty("failed").GetString());
    }

    [Fact]
    public async Task The_page_is_handed_the_thresholds_and_the_retention_tables_it_words()
    {
        await using var admin = new AdminOverDatabase(await fixture.CreateDatabaseAsync(), new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);

        using var view = await ReadAsync(client);
        var thresholds = view.RootElement.GetProperty("thresholds");

        Assert.Equal((70.0, 85.0, 90.0), (thresholds.GetProperty("diskWarningPercent").GetDouble(), thresholds.GetProperty("diskUrgentPercent").GetDouble(),
            thresholds.GetProperty("diskRawUrgentPercent").GetDouble()));
        Assert.Equal((26.0, 15.0, 500_000_000L), (thresholds.GetProperty("reportStaleHours").GetDouble(), thresholds.GetProperty("reconcileStaleMinutes").GetDouble(),
            thresholds.GetProperty("dbGrowthWarningBytesPerDay").GetInt64()));
        Assert.Equal(["chat_message", "live_round", "lode_sheet_fetch"], view.RootElement.GetProperty("retentionFamilies").EnumerateArray().Select(f => f.GetString()));
    }

    [Fact]
    public async Task A_full_disk_and_a_reconciliation_that_is_not_clean_are_urgent()
    {
        var db = await fixture.CreateDatabaseAsync();
        await SeedCalmAsync(db);
        await ExecuteAsync(db,
            """
            INSERT INTO report.host_check (checked_at, dry_run, disk_bytes, disk_used_bytes, disk_free_bytes, images_bytes, containers_bytes,
                                           volumes_bytes, build_cache_bytes, build_cache_reclaimable_bytes, db_bytes, removed, unmeasured)
            VALUES (clock_timestamp() - interval '10 minutes', false, 100000000000, 90000000000, 10000000000, 1, 1, 1, 1, 0, 5380000000, '{}', '{}');
            INSERT INTO report.reconcile_run (clean, accounts, transactions, entries, violations, notices)
            VALUES (false, 10, 10, 20, '[{"check": "x", "subject": "y", "detail": "z"}, {"check": "x", "subject": "w", "detail": "z"}]', '[]');
            """);
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);

        using var view = await ReadAsync(client);
        var alerts = view.RootElement.GetProperty("alerts").EnumerateArray()
            .Select(a => (a.GetProperty("level").GetString(), a.GetProperty("kind").GetString(), a.GetProperty("amount").ValueKind == JsonValueKind.Number ? a.GetProperty("amount").GetDouble() : (double?)null))
            .ToList();

        Assert.Equal([("urgent", "disk", null), ("urgent", "reconcile_dirty", 2.0)], alerts);
        Assert.Equal(90.0, view.RootElement.GetProperty("host").GetProperty("diskPercent").GetDouble());
    }

    [Fact]
    public async Task A_database_with_no_run_of_anything_says_each_of_them_has_not_run()
    {
        await using var admin = new AdminOverDatabase(await fixture.CreateDatabaseAsync(), new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);

        using var view = await ReadAsync(client);
        var root = view.RootElement;

        Assert.Equal(JsonValueKind.Null, root.GetProperty("host").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("dbGrowthPerDay").ValueKind);
        Assert.Equal(
            ["no_report", "compaction_stale", "reconcile_stale", "retention_stale", "retention_stale", "retention_stale"],
            root.GetProperty("alerts").EnumerateArray().Select(a => a.GetProperty("kind").GetString()));
    }

    private static async Task<JsonDocument> ReadAsync(HttpClient client)
    {
        using var answer = await client.GetAsync(Page, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return JsonDocument.Parse(await answer.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>Two nights of reports, a finished compaction, a clean reconciliation and a pass of each retention table, all on time.</summary>
    private static Task SeedCalmAsync(TestDatabase db) => ExecuteAsync(db,
        """
        INSERT INTO report.host_check (checked_at, dry_run, disk_bytes, disk_used_bytes, disk_free_bytes, images_bytes, containers_bytes,
                                       volumes_bytes, build_cache_bytes, build_cache_reclaimable_bytes, db_bytes, removed, unmeasured, revision)
        VALUES (clock_timestamp() - interval '25 hours', false, 92487929856, 73748566016, 18722586624, 10410000000, 168600000, 6040000000,
                39970000000, 32600000000, 5200000000, '{}', '{}', NULL),
               (clock_timestamp() - interval '1 hour', false, 92487929856, 73748566016, 18722586624, 10410000000, 168600000, 6040000000,
                39970000000, 32600000000, 5380000000, '{sport-cap}', '{}', '0123456789abcdef0123456789abcdef01234567');
        INSERT INTO ledger.compaction_run (started_at, started_by, cutoff, finished_at, compacted_until)
        VALUES (clock_timestamp() - interval '16 hours', 'scheduled', clock_timestamp() - interval '30 days',
                clock_timestamp() - interval '15 hours 58 minutes', clock_timestamp() - interval '31 days');
        INSERT INTO report.reconcile_run (clean, accounts, transactions, entries, violations, notices)
        VALUES (true, 10, 10, 20, '[]', '[]');
        INSERT INTO report.retention_run (family, dry_run, cutoff, rows, batches, started_at, finished_at, ran_by)
        SELECT f, false, clock_timestamp() - interval '30 days', 12, 1, clock_timestamp() - interval '15 hours', clock_timestamp() - interval '15 hours',
               'scheduled'
          FROM unnest(ARRAY['chat_message', 'live_round', 'lode_sheet_fetch']) AS f;
        """);

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
