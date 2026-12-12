using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Maintenance;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Retention;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Infrastructure.Maintenance.BackgroundAction;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// The page "Tác vụ nền" over real PostgreSQL (V560, docs/THIET-KE-VONG-DOI-DU-LIEU.md §20): an order of the admin under the request id the
/// page made — sent again, the first answer; another order under its id, refused — audited with the admin of the session; a second click
/// merged into the order waiting; a pause or resume applied once. The worker claims an order with FOR UPDATE SKIP LOCKED, expires one no
/// worker took within 10 minutes, finds lost one whose worker went away (no session holds its task's lock), deletes the ended ones after 30
/// days, and runs each through its task's own door, written as the admin who ordered it — refused by the task when another run holds its
/// lock, failed when the worker stops it. A paused schedule skips its turns, and skips them when the pause cannot be read (closed). Each
/// role does what V560 says and nothing more.
/// </summary>
public sealed class BackgroundTaskTests(PostgresFixture fixture)
{
    // The tasks by their names alone (the tests' own namespaces Compaction and Retention would hide a using static).
    private const BackgroundTask Compaction = BackgroundTask.Compaction;
    private const BackgroundTask Retention = BackgroundTask.Retention;

    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.21");
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>10:00 on 11 December in Vietnam: the compaction's 04:30 and the retention's 05:15 are the next morning's.</summary>
    private static readonly DateTimeOffset Morning = new(2026, 12, 11, 3, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<BackgroundTask> BothTasks => new() { Compaction, Retention };

    [Fact]
    public async Task An_order_sent_again_is_answered_as_the_first_time_and_another_order_under_its_request_is_refused()
    {
        await using var w = await World.CreateAsync(fixture);
        var request = Guid.NewGuid();

        var first = await w.OrderAsync(Retention, DryRun, request, "  thử trước  ");
        Assert.Equal(BackgroundOrderOutcome.Ordered, first.Outcome);
        var order = first.Order!;
        Assert.Equal(("retention", "dry-run", "waiting", "thử trước", "taskadmin"), (order.Task, order.Action, order.Status, order.Note, order.OrderedBy));
        Assert.Null(order.FinishedAt);

        var again = await w.OrderAsync(Retention, DryRun, request, "thử trước");
        Assert.Equal((BackgroundOrderOutcome.Replayed, order.Id, "waiting"), (again.Outcome, again.Order!.Id, again.Order.Status));

        // Another order under its id — another action, task, note, admin — refused, nothing written.
        Assert.Equal(BackgroundOrderOutcome.Conflict, (await w.OrderAsync(Retention, Run, request, "thử trước")).Outcome);
        Assert.Equal(BackgroundOrderOutcome.Conflict, (await w.OrderAsync(Compaction, DryRun, request, "thử trước")).Outcome);
        Assert.Equal(BackgroundOrderOutcome.Conflict, (await w.OrderAsync(Retention, DryRun, request, null)).Outcome);
        Assert.Equal(BackgroundOrderOutcome.Conflict, (await w.OrderAsync(Retention, DryRun, request, "thử trước", w.Other)).Outcome);
        Assert.Equal(1L, await w.Db.ScalarAsync<long>("SELECT count(*) FROM report.background_order"));

        // One audit row, the order's: by the admin of the session, saying what it was. The replay and the refusals wrote none.
        Assert.Equal([$"{w.Admin.UserId}|background_task:retention|{order.Id}|dry-run|waiting|{request}|thử trước"], await AuditAsync(w.Db));

        // The database's own word, under the page's: BGT01.
        await using var call = w.Backoffice.CreateCommand("SELECT * FROM report.admin_order_background($1, 'taskadmin', $2, 2::smallint, 2::smallint, 'thử trước')");
        call.Parameters.Add(new NpgsqlParameter<long> { TypedValue = w.Admin.UserId });
        call.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = request });
        Assert.Equal("BGT01", (await Assert.ThrowsAsync<PostgresException>(() => call.ExecuteNonQueryAsync(Ct))).SqlState);
    }

    [Fact]
    public async Task A_second_click_while_an_order_waits_is_merged_into_it_and_a_pause_or_a_resume_is_applied_once()
    {
        await using var w = await World.CreateAsync(fixture);

        var run = (await w.OrderAsync(Compaction, Run)).Order!;
        var twice = (await w.OrderAsync(Compaction, Run)).Order!;
        Assert.Equal(("merged", (long?)run.Id), (twice.Status, twice.MergedInto));
        Assert.NotNull(twice.FinishedAt);
        // Another action, another task: orders of their own.
        Assert.Equal("waiting", (await w.OrderAsync(Compaction, DryRun)).Order!.Status);
        Assert.Equal("waiting", (await w.OrderAsync(Retention, Run)).Order!.Status);
        // Claimed, it no longer waits: a click now is an order of its own.
        Assert.Equal(run.Id, (await w.Store.ClaimAsync(Compaction, "test-worker", Ct))!.Id);
        Assert.Equal("waiting", (await w.OrderAsync(Compaction, Run)).Order!.Status);

        Assert.Equal("done", (await w.OrderAsync(Retention, Pause, note: "đang soát dữ liệu")).Order!.Status);
        Assert.True(await w.Store.IsPausedAsync(Retention, Ct));
        Assert.False(await w.Store.IsPausedAsync(Compaction, Ct));
        Assert.Equal("unchanged", (await w.OrderAsync(Retention, Pause, by: w.Other)).Order!.Status);
        var paused = (await w.Page.ReadAsync(Ct)).Tasks.Single(t => t.Task == "retention");
        Assert.Equal(("taskadmin", "đang soát dữ liệu"), (paused.PausedBy, paused.PauseNote));
        Assert.NotNull(paused.PausedAt);

        Assert.Equal("done", (await w.OrderAsync(Retention, Resume)).Order!.Status);
        Assert.False(await w.Store.IsPausedAsync(Retention, Ct));
        Assert.Equal("unchanged", (await w.OrderAsync(Retention, Resume)).Order!.Status);
        var resumed = (await w.Page.ReadAsync(Ct)).Tasks.Single(t => t.Task == "retention");
        Assert.Null(resumed.PausedAt);
        Assert.Null(resumed.PausedBy);
        Assert.Null(resumed.PauseNote);

        Assert.Equal(
            ["waiting", "merged", "waiting", "waiting", "waiting", "done", "unchanged", "done", "unchanged"],
            (await AuditAsync(w.Db)).Select(line => line.Split('|')[4]));
    }

    [Fact]
    public async Task A_note_over_two_hundred_characters_is_refused_before_anything_is_written_and_a_blank_one_is_none()
    {
        await using var w = await World.CreateAsync(fixture);

        Assert.Equal(BackgroundOrderOutcome.BadNote, (await w.OrderAsync(Retention, Pause, note: new string('x', 201))).Outcome);
        Assert.Equal(0L, await w.Db.ScalarAsync<long>("SELECT count(*) FROM report.background_order"));
        Assert.Empty(await AuditAsync(w.Db));
        Assert.False(await w.Store.IsPausedAsync(Retention, Ct));

        Assert.Equal(new string('x', 200), (await w.OrderAsync(Retention, DryRun, note: new string('x', 200))).Order!.Note);
        Assert.Null((await w.OrderAsync(Compaction, DryRun, note: "   ")).Order!.Note);

        // The database's own limit, under the page's.
        await using var call = w.Backoffice.CreateCommand("SELECT * FROM report.admin_order_background($1, 'taskadmin', $2, 1::smallint, 2::smallint, $3)");
        call.Parameters.Add(new NpgsqlParameter<long> { TypedValue = w.Admin.UserId });
        call.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = Guid.NewGuid() });
        call.Parameters.Add(new NpgsqlParameter<string> { TypedValue = new string('x', 201) });
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => call.ExecuteNonQueryAsync(Ct))).SqlState);
    }

    [Fact]
    public async Task The_roles_can_do_what_V560_says_and_nothing_more()
    {
        await using var w = await World.CreateAsync(fixture);
        const string Function = "report.admin_order_background(bigint, text, uuid, smallint, smallint, text)";

        Assert.Equal(0L, await w.Db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_auth_members AS m WHERE m.member = 'background_task_admin'::regrole OR m.roleid = 'background_task_admin'::regrole"));
        Assert.Equal(0L, await w.Db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_roles WHERE rolname = 'background_task_admin'
               AND (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls OR rolinherit)
            """));
        Assert.Equal(1L, await w.Db.ScalarAsync<long>(
            $"""
            SELECT count(*) FROM pg_proc AS p
             WHERE p.oid = '{Function}'::regprocedure AND p.prosecdef AND p.proowner = 'background_task_admin'::regrole
               AND p.proconfig = ARRAY['search_path=pg_catalog, pg_temp']
            """));
        Assert.Equal(
            "true|false|false",
            await w.Db.ScalarAsync<string>(
                $"""
                SELECT has_function_privilege('backoffice_app', '{Function}', 'EXECUTE') || '|'
                    || has_function_privilege('platform_app', '{Function}', 'EXECUTE') || '|'
                    || has_function_privilege('public', '{Function}', 'EXECUTE')
                """));

        // The admin host reads and writes through the function alone; the worker never writes an order's content, nor the pause; the
        // function's owner writes an order and the pause, nothing else.
        Assert.False(await w.Db.ScalarAsync<bool>(
            """
            SELECT has_table_privilege('backoffice_app', 'report.background_order', 'INSERT')
                OR has_table_privilege('backoffice_app', 'report.background_order', 'UPDATE')
                OR has_table_privilege('backoffice_app', 'report.background_order', 'DELETE')
                OR has_table_privilege('backoffice_app', 'report.background_task', 'UPDATE')
                OR has_table_privilege('platform_app', 'report.background_order', 'INSERT')
                OR has_column_privilege('platform_app', 'report.background_order', 'request_id', 'UPDATE')
                OR has_column_privilege('platform_app', 'report.background_order', 'task', 'UPDATE')
                OR has_column_privilege('platform_app', 'report.background_order', 'action', 'UPDATE')
                OR has_column_privilege('platform_app', 'report.background_order', 'note', 'UPDATE')
                OR has_column_privilege('platform_app', 'report.background_order', 'ordered_by', 'UPDATE')
                OR has_column_privilege('platform_app', 'report.background_order', 'ordered_by_name', 'UPDATE')
                OR has_column_privilege('platform_app', 'report.background_order', 'merged_into', 'UPDATE')
                OR has_column_privilege('platform_app', 'report.background_task', 'paused_at', 'UPDATE')
                OR has_column_privilege('platform_app', 'report.background_task', 'paused_by', 'UPDATE')
                OR has_column_privilege('platform_app', 'report.background_task', 'pause_note', 'UPDATE')
                OR has_table_privilege('platform_app', 'report.background_task', 'INSERT')
                OR has_table_privilege('platform_app', 'report.background_task', 'DELETE')
                OR has_table_privilege('background_task_admin', 'report.background_order', 'DELETE')
                OR has_column_privilege('background_task_admin', 'report.background_order', 'status', 'UPDATE')
                OR has_column_privilege('background_task_admin', 'report.background_task', 'next_run_at', 'UPDATE')
                OR has_table_privilege('background_task_admin', 'report.background_task', 'DELETE')
                OR has_table_privilege('background_task_admin', 'ledger.account', 'SELECT')
                OR has_table_privilege('background_task_admin', 'audit.event', 'INSERT')
            """));
        Assert.True(await w.Db.ScalarAsync<bool>(
            """
            SELECT has_column_privilege('platform_app', 'report.background_order', 'status', 'UPDATE')
               AND has_table_privilege('platform_app', 'report.background_order', 'DELETE')
               AND has_column_privilege('platform_app', 'report.background_task', 'next_run_at', 'UPDATE')
               AND has_table_privilege('backoffice_app', 'report.background_order', 'SELECT')
               AND has_table_privilege('backoffice_app', 'report.background_task', 'SELECT')
            """));

        // As statements: the worker cannot pause; the admin host cannot write an order by hand.
        await using var pause = w.Db.App.CreateCommand("UPDATE report.background_task SET paused_at = now(), paused_by = 1 WHERE task = 1");
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => pause.ExecuteNonQueryAsync(Ct))).SqlState);
        await using var insert = w.Backoffice.CreateCommand(
            "INSERT INTO report.background_order (request_id, task, action, ordered_by, ordered_by_name, status) VALUES (gen_random_uuid(), 1, 2, 1, 'x', 0)");
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(Ct))).SqlState);
    }

    [Fact]
    public async Task A_claim_skips_an_order_another_worker_is_claiming_without_waiting_and_takes_it_once_and_only_once()
    {
        await using var w = await World.CreateAsync(fixture);
        var order = (await w.OrderAsync(Retention, DryRun)).Order!;
        Assert.Null(await w.Store.ClaimAsync(Compaction, "w1", Ct));

        await using (var other = await w.Db.App.OpenConnectionAsync(Ct))
        {
            await using var claiming = await other.BeginTransactionAsync(Ct);
            await using (var row = new NpgsqlCommand($"SELECT id FROM report.background_order WHERE id = {order.Id} FOR UPDATE", other, claiming))
            {
                await row.ExecuteScalarAsync(Ct);
            }

            // Skipped, not waited on: a worker held up here would be canceled.
            using var quick = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            quick.CancelAfter(TimeSpan.FromSeconds(5));
            Assert.Null(await w.Store.ClaimAsync(Retention, "w2", quick.Token));
            await claiming.RollbackAsync(Ct);
        }

        var claimed = await w.Store.ClaimAsync(Retention, "w2", Ct);
        Assert.Equal((order.Id, DryRun, "taskadmin", "admin:taskadmin", true), (claimed!.Id, claimed.Action, claimed.OrderedByName, claimed.By, claimed.DryRun));
        Assert.Null(await w.Store.ClaimAsync(Retention, "w3", Ct));
        Assert.Equal("running|w2|true", await w.Db.ScalarAsync<string>(
            $"SELECT CASE status WHEN 1 THEN 'running' END || '|' || worker || '|' || (claimed_at IS NOT NULL) FROM report.background_order WHERE id = {order.Id}"));

        // Two workers at once: one order, one claim.
        var next = (await w.OrderAsync(Compaction, Run)).Order!;
        var claims = await Task.WhenAll(w.Store.ClaimAsync(Compaction, "a", Ct), w.Store.ClaimAsync(Compaction, "b", Ct));
        Assert.Equal(next.Id, Assert.Single(claims, c => c is not null)!.Id);
    }

    [Fact]
    public async Task An_order_waiting_past_ten_minutes_expires_and_a_run_whose_worker_went_away_is_lost_unless_it_runs_or_its_lock_is_held()
    {
        await using var w = await World.CreateAsync(fixture);
        var stale = (await w.OrderAsync(Retention, DryRun)).Order!;
        var fresh = (await w.OrderAsync(Compaction, DryRun)).Order!;
        await w.AsOwnerAsync($"UPDATE report.background_order SET ordered_at = now() - interval '10 minutes 5 seconds' WHERE id = {stale.Id}");
        await w.AsOwnerAsync($"UPDATE report.background_order SET ordered_at = now() - interval '9 minutes 55 seconds' WHERE id = {fresh.Id}");

        Assert.Equal(1, await w.Store.ExpireAsync(Ct));
        Assert.Equal(["expired", "waiting"], new[] { await w.StatusAsync(stale.Id), await w.StatusAsync(fresh.Id) });
        Assert.Null(await w.Store.ClaimAsync(Retention, "gone", Ct));

        var compaction = (await w.Store.ClaimAsync(Compaction, "gone", Ct))!;
        var retention = (await w.OrderAsync(Retention, Run)).Order!;
        Assert.Equal(retention.Id, (await w.Store.ClaimAsync(Retention, "gone", Ct))!.Id);
        await w.AsOwnerAsync("UPDATE report.background_order SET claimed_at = now() - interval '1 minute 55 seconds' WHERE status = 1");
        Assert.Empty(await w.Store.MarkLostAsync([], Ct));

        await w.AsOwnerAsync("UPDATE report.background_order SET claimed_at = now() - interval '2 minutes 5 seconds' WHERE status = 1");
        // Running here: not lost, whatever the locks.
        Assert.Empty(await w.Store.MarkLostAsync([compaction.Id, retention.Id], Ct));
        await using (var holder = await w.Db.Admin.OpenConnectionAsync(Ct))
        {
            await ExecuteAsync(holder, $"SELECT pg_advisory_lock({LedgerCompactor.LockKey})");
            // A session holds the compaction's lock: its run goes on somewhere. The retention's lock is free: its run is lost.
            Assert.Equal([retention.Id], await w.Store.MarkLostAsync([], Ct));
            await ExecuteAsync(holder, $"SELECT pg_advisory_unlock({LedgerCompactor.LockKey})");
        }

        Assert.Equal([compaction.Id], await w.Store.MarkLostAsync([], Ct));
        Assert.Equal(["lost", "lost"], new[] { await w.StatusAsync(compaction.Id), await w.StatusAsync(retention.Id) });

        // Lost, and then ended after all: what it said overwrites the lost. Ended already, or never run: nothing changes.
        Assert.True(await w.Store.FinishAsync(compaction.Id, new JsonObject { ["verdict"] = "planned" }, null, Ct));
        Assert.False(await w.Store.FinishAsync(compaction.Id, null, "PostgresException 57014", Ct));
        Assert.False(await w.Store.FinishAsync(stale.Id, null, "PostgresException 57014", Ct));
        Assert.True(await w.Store.FinishAsync(retention.Id, null, "PostgresException 57014", Ct));
        Assert.Equal("2|planned", await w.Db.ScalarAsync<string>($"SELECT status || '|' || (outcome ->> 'verdict') FROM report.background_order WHERE id = {compaction.Id}"));
        Assert.Equal("3|PostgresException 57014", await w.Db.ScalarAsync<string>($"SELECT status || '|' || error FROM report.background_order WHERE id = {retention.Id}"));
        await Assert.ThrowsAsync<ArgumentException>(() => w.Store.FinishAsync(retention.Id, null, null, Ct));
    }

    [Fact]
    public async Task Ended_orders_older_than_thirty_days_are_deleted_and_one_merged_into_a_deleted_order_loses_its_link()
    {
        await using var w = await World.CreateAsync(fixture);
        var first = (await w.OrderAsync(Retention, Run)).Order!;
        var merged = (await w.OrderAsync(Retention, Run)).Order!;
        Assert.Equal(first.Id, (await w.Store.ClaimAsync(Retention, "w", Ct))!.Id);
        Assert.True(await w.Store.FinishAsync(first.Id, new JsonObject { ["verdict"] = "done" }, null, Ct));
        var pause = (await w.OrderAsync(Compaction, Pause)).Order!;
        var waiting = (await w.OrderAsync(Compaction, DryRun)).Order!;
        var young = (await w.OrderAsync(Compaction, Resume)).Order!;
        await w.AsOwnerAsync($"UPDATE report.background_order SET ordered_at = now() - interval '30 days 1 minute' WHERE id IN ({first.Id}, {pause.Id}, {waiting.Id})");
        await w.AsOwnerAsync($"UPDATE report.background_order SET ordered_at = now() - interval '29 days 23 hours' WHERE id = {merged.Id}");

        Assert.Equal(2, await w.Store.PruneAsync(Ct));
        Assert.Equal(
            [$"{merged.Id}|6|", $"{waiting.Id}|0|", $"{young.Id}|2|"],
            await StringsAsync(w.Db, "SELECT id || '|' || status || '|' || coalesce(merged_into::text, '') FROM report.background_order ORDER BY id"));
        Assert.Equal(0, await w.Store.PruneAsync(Ct));
    }

    [Fact]
    public async Task An_ordered_run_goes_through_its_task_s_own_door_written_as_the_admin_who_ordered_it()
    {
        await using var w = await World.CreateAsync(fixture);
        var player = await new TaiXiuWorld(w.Db).PlayerAsync(1_000, Ct);
        await SeedChatAsync(w.Db, player.Id, count: 3, daysOld: 8);
        using var service = w.Service();

        var retentionDry = (await w.OrderAsync(Retention, DryRun)).Order!;
        var compactionDry = (await w.OrderAsync(Compaction, DryRun)).Order!;
        await service.PassAsync(Ct);
        await service.IdleAsync();

        var orders = (await w.Page.ReadAsync(Ct)).Orders;
        var retentionOrder = orders.Single(o => o.Id == retentionDry.Id);
        Assert.Equal(("done", "done", 3L), (retentionOrder.Status, Verdict(retentionOrder), retentionOrder.Outcome!.Value.GetProperty("rows").GetInt64()));
        Assert.NotNull(retentionOrder.ClaimedAt);
        Assert.Equal(3L, await CountAsync(w.Db, "game.chat_message"));
        var compactionOrder = orders.Single(o => o.Id == compactionDry.Id);
        Assert.Equal(("done", "planned"), (compactionOrder.Status, Verdict(compactionOrder)));

        // Written as the admin, by the tasks' own records.
        Assert.Equal(["admin:taskadmin|true"], await StringsAsync(w.Db, "SELECT asked_by || '|' || dry_run FROM report.compaction_attempt ORDER BY id"));
        Assert.Equal(
            Enumerable.Repeat("admin:taskadmin|true", DataRetention.Families.Length),
            await StringsAsync(w.Db, "SELECT ran_by || '|' || dry_run FROM report.retention_run ORDER BY id"));

        // A run now deletes; the page shows what it said.
        var run = (await w.OrderAsync(Retention, Run, by: w.Other)).Order!;
        await service.PassAsync(Ct);
        await service.IdleAsync();
        var done = (await w.Page.ReadAsync(Ct)).Orders.Single(o => o.Id == run.Id);
        Assert.Equal(("done", "done", 3L), (done.Status, Verdict(done), done.Outcome!.Value.GetProperty("rows").GetInt64()));
        Assert.Equal(0L, await CountAsync(w.Db, "game.chat_message"));
        Assert.Equal(DataRetention.Families.Length, (await StringsAsync(w.Db, "SELECT ran_by FROM report.retention_run WHERE NOT dry_run AND ran_by = 'admin:otheradmin'")).Count);
    }

    [Fact]
    public async Task An_ordered_run_that_meets_its_task_s_lock_is_refused_by_the_task_and_the_order_says_so()
    {
        await using var w = await World.CreateAsync(fixture);
        using var service = w.Service();
        await using var holder = await w.Db.Admin.OpenConnectionAsync(Ct);
        await ExecuteAsync(holder, $"SELECT pg_advisory_lock({LedgerCompactor.LockKey}), pg_advisory_lock({DataRetention.LockKey})");
        Assert.All((await w.Page.ReadAsync(Ct)).Tasks, t => Assert.True(t.LockHeld));

        var compaction = (await w.OrderAsync(Compaction, Run)).Order!;
        var retention = (await w.OrderAsync(Retention, Run)).Order!;
        await service.PassAsync(Ct);
        await service.IdleAsync();

        var orders = (await w.Page.ReadAsync(Ct)).Orders;
        var refused = orders.Single(o => o.Id == compaction.Id);
        Assert.Equal(("done", "refused", "lock_held"), (refused.Status, Verdict(refused), refused.Outcome!.Value.GetProperty("refusal").GetString()));
        var busy = orders.Single(o => o.Id == retention.Id);
        Assert.Equal(("done", "busy"), (busy.Status, Verdict(busy)));

        await ExecuteAsync(holder, "SELECT pg_advisory_unlock_all()");
        Assert.All((await w.Page.ReadAsync(Ct)).Tasks, t => Assert.False(t.LockHeld));
    }

    [Fact]
    public async Task A_run_stopped_by_the_worker_s_shutdown_ends_failed_and_keeps_the_batches_it_committed()
    {
        await using var w = await World.CreateAsync(fixture);
        var player = await new TaiXiuWorld(w.Db).PlayerAsync(1_000, Ct);
        await SeedChatAsync(w.Db, player.Id, count: 3, daysOld: 8);
        // A line a batch, a minute between two: the run is mid-way when the worker stops.
        using var service = w.Service(w.Retention(batch: 1, pause: TimeSpan.FromMinutes(1)));
        var order = (await w.OrderAsync(Retention, Run)).Order!;

        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await service.PassAsync(stopping.Token);
        await UntilAsync(async () => await CountAsync(w.Db, "game.chat_message") == 2, "the first batch");
        await stopping.CancelAsync();
        await service.IdleAsync();

        Assert.Equal("3|Stopped: the worker shut down mid-run", await w.Db.ScalarAsync<string>($"SELECT status || '|' || error FROM report.background_order WHERE id = {order.Id}"));
        Assert.Equal(2L, await CountAsync(w.Db, "game.chat_message"));
    }

    /// <summary>
    /// A paused schedule: its hour comes, the turn is skipped and the next start said; resumed, the next hour runs it, as the schedule.
    /// The clock moves from one wait of the schedule to the next: it says when the schedule waits on it.
    /// </summary>
    [Theory]
    [MemberData(nameof(BothTasks))]
    public async Task A_paused_schedule_skips_its_turns_and_runs_again_once_resumed(BackgroundTask task)
    {
        await using var w = await World.CreateAsync(fixture);
        var clock = new WaitedClock(Morning);
        using var schedule = w.Schedule(task, clock, NullLoggerFactory.Instance);
        Assert.Equal("done", (await w.OrderAsync(task, Pause, note: "soát lại")).Order!.Status);
        var first = FirstStart(task);

        await schedule.StartAsync(Ct);
        try
        {
            await clock.WaitedAsync();
            var said = (await w.Page.ReadAsync(Ct)).Tasks.Single(t => t.Task == BackgroundTasks.NameOf(task));
            Assert.Equal((true, task == Compaction ? "04:30" : "05:15", (DateTimeOffset?)first), (said.ScheduleOn, said.ScheduleAt, said.NextRunAt));

            clock.Advance(first - clock.GetUtcNow());
            await clock.WaitedAsync();
            Assert.Equal(first.AddDays(1), await w.NextRunAsync(task));
            Assert.Equal(0L, await w.ScheduledRunsAsync(task));

            Assert.Equal("done", (await w.OrderAsync(task, Resume)).Order!.Status);
            clock.Advance(first.AddDays(1) - clock.GetUtcNow());
            await clock.WaitedAsync();
            Assert.Equal(first.AddDays(2), await w.NextRunAsync(task));
            Assert.Equal(task == Compaction ? 1L : DataRetention.Families.Length, await w.ScheduledRunsAsync(task));
        }
        finally
        {
            await schedule.StopAsync(Ct);
        }
    }

    /// <summary>
    /// The pause cannot be read (here: the worker may read the task's number but not its pause): the turn is skipped — a schedule that
    /// deletes runs only when it knows it may (rule 16) — said once in the log, and the next start said.
    /// </summary>
    [Theory]
    [MemberData(nameof(BothTasks))]
    public async Task A_schedule_that_cannot_read_its_pause_skips_its_turn(BackgroundTask task)
    {
        await using var w = await World.CreateAsync(fixture);
        await w.AsOwnerAsync("REVOKE SELECT ON report.background_task FROM platform_app; GRANT SELECT (task) ON report.background_task TO platform_app");
        var clock = new WaitedClock(Morning);
        var logs = new ListLoggerFactory();
        using var schedule = w.Schedule(task, clock, logs);
        var first = FirstStart(task);

        await schedule.StartAsync(Ct);
        try
        {
            await clock.WaitedAsync();
            Assert.Equal(first, await w.NextRunAsync(task));
            clock.Advance(first - clock.GetUtcNow());
            await clock.WaitedAsync();
            Assert.Equal(first.AddDays(1), await w.NextRunAsync(task));
            Assert.Equal(0L, await w.ScheduledRunsAsync(task));
            Assert.Single(logs.Lines, line => line.Contains("could not be read: this turn is skipped (closed)", StringComparison.Ordinal));
        }
        finally
        {
            await schedule.StopAsync(Ct);
        }
    }

    private static DateTimeOffset FirstStart(BackgroundTask task) =>
        task == Compaction ? new DateTimeOffset(2026, 12, 11, 21, 30, 0, TimeSpan.Zero) : new DateTimeOffset(2026, 12, 11, 22, 15, 0, TimeSpan.Zero);

    private static string? Verdict(BackgroundOrderLine order) => order.Outcome?.GetProperty("verdict").GetString();

    private static async Task<List<string>> AuditAsync(TestDatabase db) => await StringsAsync(db,
        """
        SELECT e.actor_user_id || '|' || e.target || '|' || (e.detail::jsonb ->> 'order') || '|' || (e.detail::jsonb ->> 'action') || '|'
            || (e.detail::jsonb ->> 'status') || '|' || (e.detail::jsonb ->> 'request') || '|' || coalesce(e.detail::jsonb ->> 'note', '')
          FROM audit.event AS e
         WHERE e.action = 'background.order'
         ORDER BY e.id
        """);

    private static Task<long> CountAsync(TestDatabase db, string table) => db.ScalarAsync<long>($"SELECT count(*) FROM {table}");

    private static async Task<List<string>> StringsAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var lines = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            lines.Add(reader.GetString(0));
        }

        return lines;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        var waited = Stopwatch.StartNew();
        while (!await condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), $"never: {what}");
            await Task.Delay(20, Ct);
        }
    }

    // Tài Xỉu chat lines, as the owner with the triggers off (DataRetentionTests' way).
    private static async Task SeedChatAsync(TestDatabase db, long player, int count, int daysOld)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var insert = new NpgsqlCommand(
            $"""
            INSERT INTO game.chat_message (game_id, player_id, body, created_at)
            SELECT 100, {player}, 'line ' || g, clock_timestamp() - interval '{daysOld} days' - g * interval '1 second'
              FROM generate_series(1, {count}) AS g
            """,
            connection,
            transaction))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>A fake clock that says when a timer is made on it: a schedule waits on one between two turns.</summary>
    private sealed class WaitedClock(DateTimeOffset start) : FakeTimeProvider(start)
    {
        private readonly Channel<bool> _made = Channel.CreateUnbounded<bool>();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            _made.Writer.TryWrite(true);
            return timer;
        }

        /// <summary>Until the next timer is made on it (a minute at the most).</summary>
        public async Task WaitedAsync()
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            limit.CancelAfter(TimeSpan.FromMinutes(1));
            await _made.Reader.ReadAsync(limit.Token);
        }
    }

    /// <summary>Every line of every logger it makes.</summary>
    private sealed class ListLoggerFactory : ILoggerFactory
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _lines = new();

        public IReadOnlyList<string> Lines => [.. _lines];

        public ILogger CreateLogger(string categoryName) => new LineLogger(_lines);

        public void AddProvider(ILoggerProvider provider) => throw new NotSupportedException();

        public void Dispose()
        {
        }

        private sealed class LineLogger(System.Collections.Concurrent.ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                lines.Enqueue(formatter(state, exception));
        }
    }

    /// <summary>A migrated database, two admins, the page's service as the admin host's role, the worker's store as the runtime role.</summary>
    private sealed class World : IAsyncDisposable
    {
        private World(TestDatabase db, AdminPrincipal admin, AdminPrincipal other)
        {
            Db = db;
            Admin = admin;
            Other = other;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            Page = new BackgroundTaskAdmin(Backoffice);
            Store = new BackgroundTaskStore(db.App);
        }

        public TestDatabase Db { get; }

        public AdminPrincipal Admin { get; }

        public AdminPrincipal Other { get; }

        public NpgsqlDataSource Backoffice { get; }

        public BackgroundTaskAdmin Page { get; }

        public BackgroundTaskStore Store { get; }

        public static async Task<World> CreateAsync(PostgresFixture fixture)
        {
            var db = await fixture.CreateDatabaseAsync();
            return new World(db, await AdminAsync(db, "taskadmin"), await AdminAsync(db, "otheradmin"));
        }

        public Task<BackgroundOrderResult> OrderAsync(
            BackgroundTask task, BackgroundAction action, Guid? request = null, string? note = null, AdminPrincipal? by = null) =>
            Page.OrderAsync(task, action, request ?? Guid.NewGuid(), note, by ?? Admin, Ip, Ct);

        public async Task<string> StatusAsync(long id) =>
            BackgroundTasks.NameOf((BackgroundOrderStatus)await Db.ScalarAsync<short>($"SELECT status FROM report.background_order WHERE id = {id}"));

        public async Task<DateTimeOffset?> NextRunAsync(BackgroundTask task)
        {
            await using var command = Db.Admin.CreateCommand($"SELECT next_run_at FROM report.background_task WHERE task = {(short)task}");
            await using var reader = await command.ExecuteReaderAsync(Ct);
            Assert.True(await reader.ReadAsync(Ct));
            return reader.IsDBNull(0) ? null : reader.GetFieldValue<DateTimeOffset>(0);
        }

        /// <summary>The runs the schedule made, by the task's own record.</summary>
        public Task<long> ScheduledRunsAsync(BackgroundTask task) => Db.ScalarAsync<long>(task == Compaction
            ? $"SELECT count(*) FROM report.compaction_attempt WHERE asked_by = '{CompactionService.ScheduleName}' AND NOT dry_run"
            : $"SELECT count(*) FROM report.retention_run WHERE ran_by = '{RetentionService.ScheduleName}' AND NOT dry_run");

        public async Task AsOwnerAsync(string sql)
        {
            await using var command = Db.Admin.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Ct);
        }

        public LedgerCompactor Compactor() => new(
            Db.App,
            new LedgerReconciler(Db.App, new OutboxMonitor(Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                NullLogger<LedgerReconciler>.Instance),
            Calendar,
            Options.Create(new CompactionOptions { PauseBetweenBatches = TimeSpan.Zero }),
            NullLogger<LedgerCompactor>.Instance);

        public DataRetention Retention(int batch = 5_000, TimeSpan? pause = null) => new(
            Db.App, Options.Create(new RetentionOptions { BatchSize = batch, PauseBetweenBatches = pause ?? TimeSpan.Zero }), TimeProvider.System,
            NullLogger<DataRetention>.Instance);

        public BackgroundOrderService Service(DataRetention? retention = null) =>
            new(Store, Compactor(), retention ?? Retention(), TimeProvider.System, NullLogger<BackgroundOrderService>.Instance);

        /// <summary>A task's daily schedule, on, on <paramref name="clock"/>.</summary>
        public BackgroundService Schedule(BackgroundTask task, TimeProvider clock, ILoggerFactory logs) => task == Compaction
            ? new CompactionService(
                Compactor(), Store, Options.Create(new CompactionOptions { ScheduleEnabled = true, PauseBetweenBatches = TimeSpan.Zero }), Calendar, clock,
                logs.CreateLogger<CompactionService>())
            : new RetentionService(
                Retention(), Store, Options.Create(new RetentionOptions { ScheduleEnabled = true, PauseBetweenBatches = TimeSpan.Zero }), Calendar, clock,
                logs.CreateLogger<RetentionService>());

        public async ValueTask DisposeAsync()
        {
            await Backoffice.DisposeAsync();
            await Db.DisposeAsync();
        }

        private static async Task<AdminPrincipal> AdminAsync(TestDatabase db, string username)
        {
            await using var insert = db.Admin.CreateCommand(
                $"""
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
                VALUES ('{username}', '{username}', 'AQAAAAIAAYagAAAAEPlaceholderHashForGameTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
                RETURNING id
                """);
            return new AdminPrincipal((long)(await insert.ExecuteScalarAsync(Ct))!, username, username, IsSuperadmin: true);
        }
    }
}
