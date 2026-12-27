using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// Hệ thống › Bảo trì over HTTP, through the real admin host and database (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 15): the page reads
/// the nightly host reports (V512) and the newest compaction, reconciliation and retention runs (V212, V504, V513) as backoffice_app, says
/// their numbers as they were written, and warns as MaintenanceVerdict says — a host report older than 26 hours turns the page red. The
/// compaction's attempts (V514, §14) are listed, the real ones not refused for the lock judged; whether a session holds its lock is read
/// from pg_locks, as backoffice_app. Every row is stamped by the database's clock, as the real ones are; the admin's own clock only signs
/// the session in.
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
        Assert.Equal(4, root.GetProperty("retention").GetArrayLength());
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
        // 54 minutes: the reconciliation's own pause, its first-run delay and two runs of nine minutes (MaintenanceVerdict.ReconcileStale).
        Assert.Equal((26.0, 54.0, 500_000_000L), (thresholds.GetProperty("reportStaleHours").GetDouble(), thresholds.GetProperty("reconcileStaleMinutes").GetDouble(),
            thresholds.GetProperty("dbGrowthWarningBytesPerDay").GetInt64()));
        Assert.Equal((1.0, 26.0, 2.0), (thresholds.GetProperty("compactionStuckHours").GetDouble(), thresholds.GetProperty("compactionStaleHours").GetDouble(),
            thresholds.GetProperty("compactionDeadAfterMinutes").GetDouble()));
        Assert.Equal(["chat_message", "live_round", "lode_sheet_fetch", "host_sample"], view.RootElement.GetProperty("retentionFamilies").EnumerateArray().Select(f => f.GetString()));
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
            ["no_report", "compaction_stale", "reconcile_stale", "retention_stale", "retention_stale", "retention_stale", "retention_stale"],
            root.GetProperty("alerts").EnumerateArray().Select(a => a.GetProperty("kind").GetString()));
    }

    /// <summary>
    /// The attempts, newest first, every kind — a dry run, one refused for the lock — and what is judged of them: the dry run that failed a
    /// minute ago says nothing, the refusal for the lock between them says nothing, and the two real ones done partly in a row are urgent.
    /// </summary>
    [Fact]
    public async Task The_attempts_are_listed_and_only_the_real_ones_not_refused_for_the_lock_are_judged()
    {
        var db = await fixture.CreateDatabaseAsync();
        await SeedCalmAsync(db);
        await ExecuteAsync(db,
            """
            INSERT INTO report.compaction_attempt (ended_at, took_ms, asked_by, dry_run, verdict, refusal, why, run_id) VALUES
              (clock_timestamp() - interval '30 hours', 61000, 'scheduled', false, 1, NULL, NULL, NULL),
              (clock_timestamp() - interval '20 hours', 62000, 'scheduled', false, 4, NULL, 'card tables: a batch was NOT compacted (refused: rolled back) — x (tables 7)', NULL),
              (clock_timestamp() - interval '10 hours', 3, 'by hand', false, 3, 1, 'another compaction is running (advisory lock 1 is held)', NULL),
              (clock_timestamp() - interval '5 hours', 63000, 'scheduled', false, 4, NULL, 'card tables: a batch was NOT compacted (refused: rolled back) — y (tables 8)', (SELECT max(id) FROM ledger.compaction_run)),
              (clock_timestamp() - interval '1 minute', 900, 'by hand', true, 6, NULL, 'PostgresException 57014', NULL);
            """);
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);

        using var view = await ReadAsync(client);
        var root = view.RootElement;

        var partly = Assert.Single(root.GetProperty("alerts").EnumerateArray());
        Assert.Equal(("urgent", "compaction_partly", 2.0), (partly.GetProperty("level").GetString(), partly.GetProperty("kind").GetString(), partly.GetProperty("amount").GetDouble()));
        Assert.Equal("card tables: a batch was NOT compacted (refused: rolled back) — y (tables 8)", partly.GetProperty("subject").GetString());
        var attempts = root.GetProperty("attempts").EnumerateArray().ToList();
        Assert.Equal(
            ["failed by hand true  ", "done_partly scheduled false  run", "refused by hand false lock_held ", "done_partly scheduled false  ", "done scheduled false  "],
            attempts.Select(a => string.Join(' ', a.GetProperty("verdict").GetString(), a.GetProperty("askedBy").GetString(), a.GetProperty("dryRun").GetBoolean() ? "true" : "false",
                a.GetProperty("refusal").GetString(), a.GetProperty("runId").ValueKind == JsonValueKind.Number ? "run" : string.Empty)));
        Assert.Equal((900L, "PostgresException 57014"), (attempts[0].GetProperty("tookMs").GetInt64(), attempts[0].GetProperty("why").GetString()));
        // The newest one judged, as the server read it: the real one done partly 5 hours ago, not the dry run.
        var lastJudged = root.GetProperty("lastJudged");
        Assert.Equal((attempts[1].GetProperty("id").GetInt64(), "done_partly"), (lastJudged.GetProperty("id").GetInt64(), lastJudged.GetProperty("verdict").GetString()));
        Assert.False(root.GetProperty("compactionLockHeld").GetBoolean());
    }

    /// <summary>
    /// A refusal for the lock is not red — and does not count as a compaction that ran: with the newest that ran 27 hours old, the page is
    /// red for it, whatever was refused an hour ago.
    /// </summary>
    [Fact]
    public async Task A_refusal_for_the_lock_is_not_red_nor_a_compaction_that_ran()
    {
        var db = await fixture.CreateDatabaseAsync();
        await SeedCalmAsync(db);
        await ExecuteAsync(db,
            """
            INSERT INTO report.compaction_attempt (ended_at, took_ms, asked_by, dry_run, verdict, refusal, why) VALUES
              (clock_timestamp() - interval '27 hours', 61000, 'scheduled', false, 1, NULL, NULL),
              (clock_timestamp() - interval '1 hour', 4, 'scheduled', false, 3, 1, 'another compaction is running (advisory lock 1 is held)');
            """);
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);

        using var view = await ReadAsync(client);

        var stale = Assert.Single(view.RootElement.GetProperty("alerts").EnumerateArray());
        Assert.Equal(("urgent", "compaction_stale", 27.0, "attempts"),
            (stale.GetProperty("level").GetString(), stale.GetProperty("kind").GetString(), stale.GetProperty("amount").GetDouble(), stale.GetProperty("subject").GetString()));
        Assert.Equal("done", view.RootElement.GetProperty("lastJudged").GetProperty("verdict").GetString());
    }

    /// <summary>
    /// The newest attempt done partly, alone: urgent at once when a kind of round stopped in it — its run ended partly (V557), which the page
    /// reads from the run the attempt names — a warning when the card tables alone did, its run finished. The run that ended partly is shown
    /// for what it was, and no death of it is told.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_kind_of_round_that_stopped_is_urgent_at_once_the_card_tables_alone_a_warning(bool kindStopped)
    {
        var db = await fixture.CreateDatabaseAsync();
        await SeedCalmAsync(db);
        var why = kindStopped
            ? "trenduoi rounds stopped after 0 batches — LDG08 x"
            : "card tables: a batch was NOT compacted (refused: rolled back) — y (tables 8)";
        var run = await db.ScalarAsync<long>(kindStopped
            ? """
              INSERT INTO ledger.compaction_run (started_at, started_by, cutoff, ended_at, ended_as, failed_kinds)
              VALUES (clock_timestamp() - interval '2 hours', 'scheduled', clock_timestamp() - interval '30 days', clock_timestamp() - interval '1 hour', 1, '{trenduoi}')
              RETURNING id
              """
            : """
              INSERT INTO ledger.compaction_run (started_at, started_by, cutoff, finished_at, compacted_until)
              VALUES (clock_timestamp() - interval '2 hours', 'scheduled', clock_timestamp() - interval '30 days', clock_timestamp() - interval '1 hour',
                      clock_timestamp() - interval '31 days')
              RETURNING id
              """);
        await ExecuteAsync(db, $"""
            INSERT INTO report.compaction_attempt (ended_at, took_ms, asked_by, dry_run, verdict, why, run_id)
            VALUES (clock_timestamp() - interval '1 hour', 3600000, 'scheduled', false, 4, '{why}', {run})
            """);
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);

        using var view = await ReadAsync(client);
        var root = view.RootElement;

        var partly = Assert.Single(root.GetProperty("alerts").EnumerateArray());
        Assert.Equal(
            (kindStopped ? "urgent" : "warning", "compaction_partly", why, 1.0),
            (partly.GetProperty("level").GetString(), partly.GetProperty("kind").GetString(), partly.GetProperty("subject").GetString(), partly.GetProperty("amount").GetDouble()));
        var compaction = root.GetProperty("compaction");
        string[] failed = kindStopped ? ["trenduoi"] : [];
        Assert.Equal((run, kindStopped ? "partly" : null), (compaction.GetProperty("id").GetInt64(), compaction.GetProperty("endedAs").GetString()));
        Assert.Equal(failed, compaction.GetProperty("failedKinds").EnumerateArray().Select(kind => kind.GetString()));
    }

    /// <summary>
    /// A run not finished, 10 minutes old: with no session on the compaction's lock it died — urgent; with one (the runtime role, as the
    /// worker), it runs — nothing to say yet. The page reads the lock itself, as backoffice_app — of its own database: a compaction of
    /// another database on the cluster holds COMPACT1 all along, and says nothing of this one.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_run_not_finished_died_when_no_session_holds_its_lock_and_runs_when_one_does(bool held)
    {
        var db = await fixture.CreateDatabaseAsync();
        await SeedCalmAsync(db);
        await ExecuteAsync(db,
            "INSERT INTO ledger.compaction_run (started_at, started_by, cutoff) VALUES (clock_timestamp() - interval '10 minutes', 'scheduled', clock_timestamp() - interval '30 days')");
        await using var other = await fixture.CreateDatabaseAsync();
        await using var elsewhere = await other.App.OpenConnectionAsync(Ct);
        await using (var holdElsewhere = new NpgsqlCommand($"SELECT pg_advisory_lock({LedgerCompactor.LockKey})", elsewhere))
        {
            await holdElsewhere.ExecuteNonQueryAsync(Ct);
        }

        await using var holder = await db.App.OpenConnectionAsync(Ct);
        if (held)
        {
            await using var hold = new NpgsqlCommand($"SELECT pg_advisory_lock({LedgerCompactor.LockKey})", holder);
            await hold.ExecuteNonQueryAsync(Ct);
        }

        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);

        using var view = await ReadAsync(client);
        var root = view.RootElement;

        Assert.Equal(held, root.GetProperty("compactionLockHeld").GetBoolean());
        var kinds = root.GetProperty("alerts").EnumerateArray().Select(a => (a.GetProperty("level").GetString(), a.GetProperty("kind").GetString())).ToList();
        if (held)
        {
            Assert.Empty(kinds);
        }
        else
        {
            Assert.Equal([("urgent", "compaction_died")], kinds);
        }
    }

    /// <summary>
    /// The page reads the compaction's lock BEFORE its snapshot: a run finishes — its finish committed, then its lock let go — while the page
    /// is held after its snapshot (another session locks report.retention_run, the page's last read). The page says what it saw: the run not
    /// finished and the lock held — it runs, nothing of a death. Read after the snapshot, the lock would be free, and the run "dead".
    /// </summary>
    [Fact]
    public async Task A_run_that_finishes_while_the_page_reads_is_not_said_to_have_died()
    {
        var db = await fixture.CreateDatabaseAsync();
        await SeedCalmAsync(db);
        var run = await db.ScalarAsync<long>(
            "INSERT INTO ledger.compaction_run (started_at, started_by, cutoff) VALUES (clock_timestamp() - interval '10 minutes', 'scheduled', clock_timestamp() - interval '30 days') RETURNING id");
        await using var compaction = await db.App.OpenConnectionAsync(Ct);
        await OnAsync(compaction, null, $"SELECT pg_advisory_lock({LedgerCompactor.LockKey})");
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);
        await using var stall = await db.Admin.OpenConnectionAsync(Ct);
        await using var stalling = await stall.BeginTransactionAsync(Ct);
        await OnAsync(stall, stalling, "LOCK TABLE report.retention_run IN ACCESS EXCLUSIVE MODE");

        var reading = ReadAsync(client);
        // The page waits for report.retention_run: its snapshot is taken (its first statement), the lock read before it.
        for (var tries = 0; !await db.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_locks WHERE relation = 'report.retention_run'::regclass AND NOT granted)"); tries++)
        {
            Assert.True(tries < 600, "the page never came to report.retention_run");
            await Task.Delay(50, Ct);
        }

        // The run finishes, then lets go of its lock — in that order, as LedgerCompactor does.
        await ExecuteAsync(db, $"UPDATE ledger.compaction_run SET finished_at = clock_timestamp(), compacted_until = clock_timestamp() - interval '31 days' WHERE id = {run}");
        await OnAsync(compaction, null, $"SELECT pg_advisory_unlock({LedgerCompactor.LockKey})");
        await stalling.CommitAsync(Ct);

        using var view = await reading;
        var root = view.RootElement;
        Assert.True(root.GetProperty("compactionLockHeld").GetBoolean());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("compaction").GetProperty("finishedAt").ValueKind);
        Assert.Empty(root.GetProperty("alerts").EnumerateArray());
    }

    private static async Task OnAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(Ct);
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
          FROM unnest(ARRAY['chat_message', 'live_round', 'lode_sheet_fetch', 'host_sample']) AS f;
        """);

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
