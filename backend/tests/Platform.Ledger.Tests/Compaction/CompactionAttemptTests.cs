using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// The compaction's attempts (V514, docs/THIET-KE-VONG-DOI-DU-LIEU.md §14): every attempt ends with ONE row of report.compaction_attempt —
/// planned, done with a run or with nothing due, refused for the lock or for the books, done partly, failed — written on the connection that
/// held the lock, after what it committed. A row that cannot be written changes nothing but the log: the verdict, the command's exit code
/// and the exception an attempt throws are its own (the lead, 2026-11-26). The role that writes them can do nothing else.
/// </summary>
public sealed class CompactionAttemptTests(PostgresFixture fixture)
{
    private const string RecordFunction = "report.record_compaction_attempt(bigint, text, boolean, smallint, smallint, text, bigint)";

    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A dry run, a run that compacts, a run with nothing due, a run and a dry run refused because another session holds the lock: five
    /// attempts, five rows, in order — who asked (trimmed), the verdict, why it was refused, the run (only the one that compacted).
    /// </summary>
    [Fact]
    public async Task Every_attempt_writes_one_row_of_what_it_was()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);

        var planned = await world.Compactor().RunAsync("  the tests  ", dryRun: true, Ct);
        var done = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);
        var nothing = await world.Compactor().RunAsync("by hand", dryRun: false, Ct);
        CompactionSummary refused;
        CompactionSummary refusedDry;
        await using (var holder = await db.App.OpenConnectionAsync(Ct))
        {
            await using (var hold = new NpgsqlCommand($"SELECT pg_advisory_lock({LedgerCompactor.LockKey})", holder))
            {
                await hold.ExecuteNonQueryAsync(Ct);
            }

            refused = await world.Compactor().RunAsync("the schedule", dryRun: false, Ct);
            refusedDry = await world.Compactor().RunAsync("by hand", dryRun: true, Ct);
        }

        Assert.Equal(
            new[] { CompactionVerdict.Planned, CompactionVerdict.Done, CompactionVerdict.Done, CompactionVerdict.Refused, CompactionVerdict.Refused },
            new[] { planned.Verdict, done.Verdict, nothing.Verdict, refused.Verdict, refusedDry.Verdict });
        Assert.NotNull(done.RunId);
        Assert.Null(nothing.RunId);
        Assert.Equal(CompactionRefusalKind.LockHeld, refused.RefusedFor);
        Assert.All(new[] { planned, done, nothing, refused, refusedDry }, s => Assert.True(s.AttemptRecorded));
        Assert.Equal(
            new[]
            {
                "the tests|true|5|||",
                $"the tests|false|1|||{done.RunId}",
                "by hand|false|1|||",
                $"the schedule|false|3|1|{refused.Refusal}|",
                $"by hand|true|3|1|{refusedDry.Refusal}|",
            },
            await RowsAsync(db));
        Assert.Contains(LedgerCompactor.LockKey.ToString(CultureInfo.InvariantCulture), refused.Refusal, StringComparison.Ordinal);
        // Written after the run's finish, on the database's clock; each took what its stopwatch said, no less than nothing.
        Assert.True(await db.ScalarAsync<bool>(
            $"SELECT a.ended_at >= r.finished_at FROM report.compaction_attempt AS a JOIN ledger.compaction_run AS r ON r.id = a.run_id WHERE r.id = {done.RunId}"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM report.compaction_attempt WHERE took_ms < 0 OR ended_at > clock_timestamp()"));
    }

    /// <summary>
    /// The row is written by the session that holds the compaction's lock, while it holds it: on the connection the attempt took its lock
    /// on — never on another one from the pool (P1) — and before the lock is let go. A trigger of the test's own notes, as each row goes in,
    /// whether the inserting session holds COMPACT1.
    /// </summary>
    [Fact]
    public async Task The_row_is_written_by_the_session_that_holds_the_lock()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);
        await NoteTheSessionsAsync(world);

        var planned = await world.Compactor().RunAsync("the tests", dryRun: true, Ct);
        var done = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);
        var nothing = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal((CompactionVerdict.Planned, CompactionVerdict.Done, CompactionVerdict.Done), (planned.Verdict, done.Verdict, nothing.Verdict));
        Assert.NotNull(done.RunId);
        Assert.Equal("true,true,true", await SessionsHeldAsync(db));
    }

    /// <summary>Books that do not reconcile refuse the attempt — refusal 2, saying how many violations — and nothing of the compaction is written.</summary>
    [Fact]
    public async Task Books_that_do_not_reconcile_refuse_the_attempt_and_say_so()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);
        await world.AsOwnerAsync(
            $"UPDATE game.round_player SET payout = payout + 1 WHERE round_id = {world.TaiXiuSettled} AND player_id = {world.Tai.Id}");

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal((CompactionVerdict.Refused, CompactionRefusalKind.BooksNotClean), (summary.Verdict, summary.RefusedFor));
        Assert.StartsWith("the books do not reconcile (", summary.Refusal, StringComparison.Ordinal);
        Assert.Equal(new[] { $"the tests|false|3|2|{summary.Refusal}|" }, await RowsAsync(db));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT (SELECT count(*) FROM report.rollup_day) + (SELECT count(*) FROM ledger.compaction_run)"));
    }

    /// <summary>The card tables stopped (their indexes missing): done partly, its run named, and what stopped them said.</summary>
    [Fact]
    public async Task A_compaction_done_partly_says_what_stopped_its_card_tables()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ClosedCardTables.PlayAsync(db, holdModelToo: false);
        await world.AsOwnerAsync("DROP INDEX game.ix_card_seat_table");

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.DonePartly, summary.Verdict);
        Assert.NotNull(summary.RunId);
        var row = Assert.Single(await RowsAsync(db));
        Assert.StartsWith("the tests|false|4||card tables: a batch was not asked: the card tables' indexes are not ready — ", row, StringComparison.Ordinal);
        Assert.Contains("ix_card_seat_table", row, StringComparison.Ordinal);
        Assert.EndsWith(string.Create(CultureInfo.InvariantCulture, $"|{summary.RunId}"), row, StringComparison.Ordinal);
    }

    /// <summary>
    /// An attempt that throws after it opened its run: one row, failed, naming the error's kind and code (never its message) and the run —
    /// and the caller gets the very exception it threw; the lock is let go.
    /// </summary>
    [Fact]
    public async Task An_attempt_that_throws_writes_a_failed_row_and_throws_what_it_threw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);
        await world.AsOwnerAsync("REVOKE EXECUTE ON FUNCTION ledger.finish_compaction(bigint) FROM platform_app");
        await NoteTheSessionsAsync(world);

        var thrown = await Assert.ThrowsAsync<PostgresException>(() => world.Compactor().RunAsync("the tests", dryRun: false, Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, thrown.SqlState);
        Assert.Contains("finish_compaction", thrown.MessageText, StringComparison.Ordinal);
        var run = await db.ScalarAsync<long>("SELECT max(id) FROM ledger.compaction_run WHERE finished_at IS NULL");
        Assert.Equal(new[] { string.Create(CultureInfo.InvariantCulture, $"the tests|false|6||PostgresException 42501|{run}") }, await RowsAsync(db));
        Assert.Equal("true", await SessionsHeldAsync(db));
        Assert.False(await LockHeldAsync(db));
    }

    /// <summary>
    /// The caller stops the attempt after its first batch (the worker stopping, a deploy): the very cancellation flies on, and one row says
    /// it failed, with its run — written although the attempt's own token is cancelled, by the session that holds the lock; the lock is let go.
    /// </summary>
    [Fact]
    public async Task An_attempt_stopped_by_its_caller_writes_a_failed_row_and_the_cancellation_flies_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);
        await NoteTheSessionsAsync(world);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var logger = new StoppingLogger(stop);

        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Compactor(world, logger).RunAsync("the tests", dryRun: false, stop.Token));

        Assert.True(stop.IsCancellationRequested && logger.Batches == 1, $"stopped {stop.IsCancellationRequested}, batches {logger.Batches}");
        var run = await db.ScalarAsync<long>("SELECT max(id) FROM ledger.compaction_run WHERE finished_at IS NULL");
        Assert.Equal(new[] { string.Create(CultureInfo.InvariantCulture, $"the tests|false|6||{thrown.GetType().Name}|{run}") }, await RowsAsync(db));
        Assert.Equal("true", await SessionsHeldAsync(db));
        Assert.False(await LockHeldAsync(db));
    }

    /// <summary>
    /// The row cannot be written (the runtime role may not call its function): the attempt's verdict, and the command's exit code, are what
    /// they would have been — done, refused — and the log says the row is missing, with what kept it out.
    /// </summary>
    [Fact]
    public async Task An_attempt_whose_row_cannot_be_written_keeps_its_verdict_and_its_exit_code_and_logs_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);
        await world.AsOwnerAsync($"REVOKE EXECUTE ON FUNCTION {RecordFunction} FROM platform_app");
        var logger = new RecordingLogger<LedgerCompactor>();

        var summary = await Compactor(world, logger).RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Done, summary.Verdict);
        Assert.NotNull(summary.RunId);
        Assert.False(summary.AttemptRecorded);
        var missing = Assert.Single(logger.Records, r => r.Message.Contains("could not be written", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Error, missing.Level);
        Assert.Contains("(done)", missing.Message, StringComparison.Ordinal);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, Assert.IsType<PostgresException>(missing.Exception).SqlState);

        // The command has no log: it says so on its standard error — and exits as the verdict says.
        var errors = new StringWriter();
        Assert.Equal(CompactionCommand.Done, await CompactionCommand.RunAsync(Compactor(world, logger), ["--by", "the tests"], new StringWriter(), errors, Ct));
        Assert.Contains("its row of report.compaction_attempt could not be written", errors.ToString(), StringComparison.Ordinal);
        await using (var holder = await db.App.OpenConnectionAsync(Ct))
        {
            await using (var hold = new NpgsqlCommand($"SELECT pg_advisory_lock({LedgerCompactor.LockKey})", holder))
            {
                await hold.ExecuteNonQueryAsync(Ct);
            }

            Assert.Equal(CompactionCommand.Refused, await CompactionCommand.RunAsync(Compactor(world, logger), ["--by", "the tests"], new StringWriter(), new StringWriter(), Ct));
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM report.compaction_attempt"));
        Assert.Equal(3, logger.Records.Count(r => r.Message.Contains("could not be written", StringComparison.Ordinal)));
    }

    /// <summary>
    /// What keeps the row out need not be the database's: who asked ends with half a character, which the driver will not send as UTF-8 —
    /// an encoder's exception, not an NpgsqlException. Nothing else of this attempt names who asked (nothing was due): it is done, its row
    /// alone is missing, and the log says why. The command's standard error says so too, and nothing changes its exit code.
    /// </summary>
    [Fact]
    public async Task A_row_the_driver_will_not_send_is_logged_and_the_attempt_stands()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);
        Assert.Equal(CompactionVerdict.Done, (await world.Compactor().RunAsync("the tests", dryRun: false, Ct)).Verdict);
        var logger = new RecordingLogger<LedgerCompactor>();

        var summary = await Compactor(world, logger).RunAsync("the tests \uD800", dryRun: false, Ct);

        Assert.Equal((CompactionVerdict.Done, (long?)null, false), (summary.Verdict, summary.RunId, summary.AttemptRecorded));
        var missing = Assert.Single(logger.Records, r => r.Message.Contains("could not be written", StringComparison.Ordinal));
        Assert.True(missing.Exception is { } thrown && thrown is not NpgsqlException, missing.Exception?.GetType().FullName);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM report.compaction_attempt"));
        Assert.False(await LockHeldAsync(db));
    }

    /// <summary>An attempt that throws, and whose row cannot be written either: the caller gets the attempt's exception, not the row's.</summary>
    [Fact]
    public async Task A_failure_whose_row_cannot_be_written_still_throws_what_it_threw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        await world.AgeAsync(Forty);
        await world.AsOwnerAsync(
            $"REVOKE EXECUTE ON FUNCTION ledger.finish_compaction(bigint) FROM platform_app; REVOKE EXECUTE ON FUNCTION {RecordFunction} FROM platform_app");
        var logger = new RecordingLogger<LedgerCompactor>();

        var thrown = await Assert.ThrowsAsync<PostgresException>(() => Compactor(world, logger).RunAsync("the tests", dryRun: false, Ct));

        Assert.Contains("finish_compaction", thrown.MessageText, StringComparison.Ordinal);
        Assert.DoesNotContain("record_compaction_attempt", thrown.MessageText, StringComparison.Ordinal);
        var missing = Assert.Single(logger.Records, r => r.Message.Contains("could not be written", StringComparison.Ordinal));
        Assert.Contains("(failed)", missing.Message, StringComparison.Ordinal);
        Assert.Contains("record_compaction_attempt", Assert.IsType<PostgresException>(missing.Exception).MessageText, StringComparison.Ordinal);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM report.compaction_attempt"));
        Assert.False(await LockHeldAsync(db));
    }

    /// <summary>
    /// compaction_reporter logs in nowhere, is in no role and has no member, holds no right on anything of the ledger, and may only insert
    /// the attempt's columns (and read back its id); its function is a definer with a fixed search path, run by the runtime role alone; the
    /// runtime role cannot write the table itself; the page's role reads it.
    /// </summary>
    [Fact]
    public async Task The_reporter_role_can_do_nothing_but_write_attempts()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal(
            "false false false false false false false 0",
            await db.ScalarAsync<string>(
                """
                SELECT concat_ws(' ', r.rolcanlogin::text, r.rolsuper::text, r.rolinherit::text, r.rolcreaterole::text, r.rolcreatedb::text,
                                 r.rolreplication::text, r.rolbypassrls::text,
                                 (SELECT count(*) FROM pg_catalog.pg_auth_members AS m WHERE m.member = r.oid OR m.roleid = r.oid)::text)
                  FROM pg_catalog.pg_roles AS r
                 WHERE r.rolname = 'compaction_reporter'
                """));
        Assert.Equal(
            0L,
            await db.ScalarAsync<long>(
                """
                SELECT (SELECT count(*)
                          FROM pg_catalog.pg_class AS c
                          JOIN pg_catalog.pg_namespace AS n ON n.oid = c.relnamespace
                         WHERE n.nspname = 'ledger'
                           AND CASE WHEN c.relkind IN ('r', 'p', 'v', 'm', 'f')
                                    THEN has_table_privilege('compaction_reporter', c.oid, 'SELECT, INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER')
                                         OR has_any_column_privilege('compaction_reporter', c.oid, 'SELECT, INSERT, UPDATE, REFERENCES')
                                    WHEN c.relkind = 'S'
                                    THEN has_sequence_privilege('compaction_reporter', c.oid, 'USAGE, SELECT, UPDATE')
                                    ELSE false
                               END)
                     + (SELECT count(*)
                          FROM pg_catalog.pg_proc AS p
                          JOIN pg_catalog.pg_namespace AS n ON n.oid = p.pronamespace
                          CROSS JOIN LATERAL aclexplode(p.proacl) AS a
                         WHERE n.nspname = 'ledger' AND a.grantee = 'compaction_reporter'::regrole)
                     + (SELECT count(*)
                          FROM pg_catalog.pg_class AS c
                          JOIN pg_catalog.pg_namespace AS n ON n.oid = c.relnamespace
                         WHERE n.nspname = 'report' AND c.relname <> 'compaction_attempt'
                           AND CASE WHEN c.relkind IN ('r', 'p', 'v', 'm', 'f')
                                    THEN has_table_privilege('compaction_reporter', c.oid, 'SELECT, INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER')
                                         OR has_any_column_privilege('compaction_reporter', c.oid, 'SELECT, INSERT, UPDATE, REFERENCES')
                                    WHEN c.relkind = 'S'
                                    THEN has_sequence_privilege('compaction_reporter', c.oid, 'USAGE, SELECT, UPDATE')
                                    ELSE false
                               END)
                """));
        // Not even USAGE on the ledger's schema: nothing in it — a function PUBLIC may run among them — is within its reach.
        Assert.False(await db.ScalarAsync<bool>("SELECT has_schema_privilege('compaction_reporter', 'ledger', 'USAGE')"));
        // On its own table: the columns an attempt writes, and its id read back — no other column, no other right.
        Assert.Equal(
            "false false false false false true true false false",
            await db.ScalarAsync<string>(
                """
                SELECT concat_ws(' ',
                       has_table_privilege('compaction_reporter', 'report.compaction_attempt', 'SELECT')::text,
                       has_table_privilege('compaction_reporter', 'report.compaction_attempt', 'UPDATE')::text,
                       has_table_privilege('compaction_reporter', 'report.compaction_attempt', 'DELETE')::text,
                       has_table_privilege('compaction_reporter', 'report.compaction_attempt', 'TRUNCATE')::text,
                       has_table_privilege('compaction_reporter', 'report.compaction_attempt', 'INSERT')::text,
                       has_column_privilege('compaction_reporter', 'report.compaction_attempt', 'why', 'INSERT')::text,
                       has_column_privilege('compaction_reporter', 'report.compaction_attempt', 'id', 'SELECT')::text,
                       has_column_privilege('compaction_reporter', 'report.compaction_attempt', 'why', 'SELECT')::text,
                       has_column_privilege('compaction_reporter', 'report.compaction_attempt', 'ended_at', 'INSERT')::text)
                """));
        Assert.Equal(
            "compaction_reporter true search_path=pg_catalog, pg_temp compaction_reporter,platform_app",
            await db.ScalarAsync<string>(
                $"""
                SELECT concat_ws(' ', p.proowner::regrole::text, p.prosecdef::text, array_to_string(p.proconfig, ';'),
                                 (SELECT string_agg(a.grantee::regrole::text, ',' ORDER BY a.grantee::regrole::text)
                                    FROM aclexplode(p.proacl) AS a
                                   WHERE a.privilege_type = 'EXECUTE'))
                  FROM pg_catalog.pg_proc AS p
                 WHERE p.oid = '{RecordFunction}'::regprocedure
                """));
        Assert.Equal(
            "true false",
            await db.ScalarAsync<string>(
                $"""
                SELECT concat_ws(' ', has_table_privilege('backoffice_app', 'report.compaction_attempt', 'SELECT')::text,
                                 has_function_privilege('backoffice_app', '{RecordFunction}', 'EXECUTE')::text)
                """));

        string[] refused =
        [
            "INSERT INTO report.compaction_attempt (took_ms, asked_by, dry_run, verdict) VALUES (0, 'x', false, 1)",
            "UPDATE report.compaction_attempt SET why = 'x'",
            "DELETE FROM report.compaction_attempt",
        ];
        foreach (var sql in refused)
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => AppAsync(db, sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }
    }

    /// <summary>
    /// V514 refuses compaction_reporter with a member or as a member, both ways — its check run again inside a transaction that grants one
    /// and is rolled back, so no other database migrating at the same time ever sees the grant (roles are the cluster's).
    /// </summary>
    [Theory]
    [InlineData("GRANT compaction_reporter TO compaction_reporter_probe")]
    [InlineData("GRANT compaction_reporter_probe TO compaction_reporter")]
    public async Task The_migration_refuses_compaction_reporter_with_a_member_or_as_one(string grant)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var sql = EmbeddedSql.Read("V514_compaction_attempt.sql");
        var start = sql.IndexOf("DO $$", StringComparison.Ordinal);
        var check = sql[start..(sql.IndexOf("$$;", start + 5, StringComparison.Ordinal) + 3)];

        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        foreach (var step in new[] { "CREATE ROLE compaction_reporter_probe NOLOGIN", grant })
        {
            await using var command = new NpgsqlCommand(step, connection, transaction);
            await command.ExecuteNonQueryAsync(Ct);
        }

        await using var run = new NpgsqlCommand(check, connection, transaction);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => run.ExecuteNonQueryAsync(Ct));
        Assert.Contains("compaction_reporter must not be a member of any role, nor have members", refused.MessageText, StringComparison.Ordinal);
        await transaction.RollbackAsync(Ct);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_roles WHERE rolname = 'compaction_reporter_probe'"));
    }

    /// <summary>
    /// Through its function, as the runtime role: a row its CHECKs refuse is refused — planned but not dry, a dry run with a run, a refusal
    /// without one, a why too long, nobody who asked — and a run that is not there is the foreign key's error, checked without any right of
    /// compaction_reporter on the ledger; a good row is written.
    /// </summary>
    [Fact]
    public async Task The_function_writes_only_what_the_table_allows()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var run = await db.ScalarAsync<long>(
            "INSERT INTO ledger.compaction_run (started_by, cutoff) VALUES ('x', clock_timestamp() - interval '31 days') RETURNING id");

        (string Call, string State)[] wrongs =
        [
            ("10, 'x', false, 5::smallint, NULL, NULL, NULL", PostgresErrorCodes.CheckViolation),
            (string.Create(CultureInfo.InvariantCulture, $"10, 'x', true, 1::smallint, NULL, NULL, {run}"), PostgresErrorCodes.CheckViolation),
            ("10, 'x', false, 1::smallint, 1::smallint, NULL, NULL", PostgresErrorCodes.CheckViolation),
            ("10, 'x', false, 3::smallint, NULL, 'x', NULL", PostgresErrorCodes.CheckViolation),
            ("10, 'x', false, 3::smallint, 3::smallint, 'x', NULL", PostgresErrorCodes.CheckViolation),
            // Each refused by one CHECK half alone: a dry run that is done, or done partly; a refusal that names a run.
            ("10, 'x', true, 1::smallint, NULL, NULL, NULL", PostgresErrorCodes.CheckViolation),
            ("10, 'x', true, 4::smallint, NULL, 'x', NULL", PostgresErrorCodes.CheckViolation),
            (string.Create(CultureInfo.InvariantCulture, $"10, 'x', false, 3::smallint, 1::smallint, 'x', {run}"), PostgresErrorCodes.CheckViolation),
            ("10, 'x', false, 6::smallint, NULL, repeat('x', 501), NULL", PostgresErrorCodes.CheckViolation),
            ("10, '  ', false, 1::smallint, NULL, NULL, NULL", PostgresErrorCodes.CheckViolation),
            ("-1, 'x', false, 1::smallint, NULL, NULL, NULL", PostgresErrorCodes.CheckViolation),
            ("10, NULL, false, 1::smallint, NULL, NULL, NULL", PostgresErrorCodes.NotNullViolation),
            (string.Create(CultureInfo.InvariantCulture, $"10, 'x', false, 1::smallint, NULL, NULL, {run + 1000}"), PostgresErrorCodes.ForeignKeyViolation),
        ];
        foreach (var (call, state) in wrongs)
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => AppAsync(db, $"SELECT report.record_compaction_attempt({call})"));
            Assert.True(error.SqlState == state, $"{call}: {error.SqlState} {error.MessageText}");
        }

        await AppAsync(db, string.Create(CultureInfo.InvariantCulture, $"SELECT report.record_compaction_attempt(10, ' x ', false, 1::smallint, NULL, NULL, {run})"));
        Assert.Equal(new[] { string.Create(CultureInfo.InvariantCulture, $"x|false|1|||{run}") }, await RowsAsync(db));
    }

    [Fact]
    public void An_attempt_says_its_failure_by_kind_and_code_and_cuts_a_long_why()
    {
        var postgres = new PostgresException("anything at all, even a player's name", "ERROR", "ERROR", "40P01");
        Assert.Equal(new CompactionAttemptRecord(CompactionAttempts.Failed, null, "PostgresException 40P01"), CompactionAttempts.Of(null, postgres));
        Assert.Equal(new CompactionAttemptRecord(CompactionAttempts.Failed, null, "OperationCanceledException"), CompactionAttempts.Of(null, new OperationCanceledException("x")));
        Assert.Equal(new CompactionAttemptRecord(CompactionAttempts.Failed, null, "ended without a verdict"), CompactionAttempts.Of(null, null));

        var tables = Enumerable.Range(1, 12).Select(t => (long)t).ToList();
        var partly = Summary(CompactionVerdict.DonePartly) with
        {
            Tables = new CompactedTables(1, 0, 0, 0, 0, new Dictionary<string, long>(), TimeSpan.Zero,
                new CardTablesFailure(tables, new string('w', 600), CardTablesFailureKind.Refused)),
        };
        var record = CompactionAttempts.Of(partly, null);
        Assert.Equal((CompactionAttempts.DonePartly, (short?)null), (record.Verdict, record.Refusal));
        Assert.Equal(CompactionAttempts.MostWhy, record.Why!.Length);
        Assert.StartsWith("card tables: a batch was NOT compacted (refused: rolled back) — www", record.Why, StringComparison.Ordinal);
        Assert.EndsWith("…", record.Why, StringComparison.Ordinal);
        var unknown = CompactionAttempts.Of(partly with { Tables = partly.Tables! with { Failed = new CardTablesFailure(tables, "x", CardTablesFailureKind.Unknown) } }, null);
        Assert.EndsWith("— x (tables 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, …)", unknown.Why, StringComparison.Ordinal);
        // Kinds of round that stopped (V557), each with what the database said, before the card tables.
        var kinds = CompactionAttempts.Of(Summary(CompactionVerdict.DonePartly) with
        {
            Compacted =
            [
                new CompactedRounds(15, "slots", 2, 10, 10, 20, new Dictionary<string, long>(), TimeSpan.Zero),
                new CompactedRounds(16, "trenduoi", 1, 3, 3, 6, new Dictionary<string, long>(), TimeSpan.Zero) { Failed = "P0001 broken" },
                new CompactedRounds(19, "x2", 0, 0, 0, 0, new Dictionary<string, long>(), TimeSpan.Zero) { Failed = "57014 canceling statement due to statement timeout" },
            ],
            Tables = partly.Tables! with { Failed = new CardTablesFailure([7], "y", CardTablesFailureKind.Refused) },
        }, null);
        Assert.Equal(
            new CompactionAttemptRecord(CompactionAttempts.DonePartly, null,
                "trenduoi rounds stopped after 1 batches — P0001 broken; x2 rounds stopped after 0 batches — 57014 canceling statement due to statement timeout; " +
                "card tables: a batch was NOT compacted (refused: rolled back) — y (tables 7)"),
            kinds);
        // A cut never falls between the two halves of a character beyond 16 bits: half of one is not UTF-8 (the row would not be written).
        var astral = CompactionAttempts.Of(Summary(CompactionVerdict.Refused) with
        {
            Refusal = string.Concat(new string('w', CompactionAttempts.MostWhy - 2), "\U0001F600", "tail"),
            RefusedFor = CompactionRefusalKind.LockHeld,
        }, null).Why!;
        Assert.Equal(string.Concat(new string('w', CompactionAttempts.MostWhy - 2), "…"), astral);
        Assert.Equal(CompactionAttempts.MostWhy - 1, astral.Length);

        Assert.Equal(new CompactionAttemptRecord(CompactionAttempts.Done, null, null), CompactionAttempts.Of(Summary(CompactionVerdict.Done), null));
        Assert.Equal(new CompactionAttemptRecord(CompactionAttempts.Planned, null, null), CompactionAttempts.Of(Summary(CompactionVerdict.Planned), null));
        Assert.Equal(
            new CompactionAttemptRecord(CompactionAttempts.Refused, CompactionAttempts.LockHeld, "held"),
            CompactionAttempts.Of(Summary(CompactionVerdict.Refused) with { Refusal = "held", RefusedFor = CompactionRefusalKind.LockHeld }, null));
        Assert.Equal(
            new CompactionAttemptRecord(CompactionAttempts.Refused, CompactionAttempts.BooksNotClean, "dirty"),
            CompactionAttempts.Of(Summary(CompactionVerdict.Refused) with { Refusal = "dirty", RefusedFor = CompactionRefusalKind.BooksNotClean }, null));
        var notClean = CompactionAttempts.Of(
            Summary(CompactionVerdict.DoneNotClean) with { After = new CompactionReconciliation(3, 2, TimeSpan.Zero, ["a: b", "c: d"]) }, null);
        Assert.Equal((CompactionAttempts.DoneNotClean, "2 violations of the books after it: a: b; c: d"), (notClean.Verdict, notClean.Why));
    }

    private static CompactionSummary Summary(CompactionVerdict verdict) => new(verdict, null, [], null, null, null, [], null, null, TimeSpan.Zero);

    /// <summary>Stops the attempt — cancels its caller's token — once it says its first batch is done.</summary>
    private sealed class StoppingLogger(CancellationTokenSource stop) : ILogger<LedgerCompactor>
    {
        public int Batches { get; private set; }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (formatter(state, exception).StartsWith("Compaction: batch ", StringComparison.Ordinal) && ++Batches == 1)
            {
                stop.Cancel();
            }
        }
    }

    private static LedgerCompactor Compactor(CompactionWorld world, ILogger<LedgerCompactor> logger) =>
        new(world.Db.App, world.Reconciler(), CompactionWorld.Calendar, Options.Create(new CompactionOptions { PauseBetweenBatches = TimeSpan.Zero }), logger);

    /// <summary>Every attempt, oldest first: who asked, dry, verdict, refusal, why, run.</summary>
    private static async Task<List<string>> RowsAsync(TestDatabase db)
    {
        var rows = new List<string>();
        await using var command = db.Admin.CreateCommand(
            """
            SELECT format('%s|%s|%s|%s|%s|%s', a.asked_by, a.dry_run::text, a.verdict, a.refusal, a.why, a.run_id)
              FROM report.compaction_attempt AS a
             ORDER BY a.id
            """);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    /// <summary>Whether a session holds COMPACT1 in THIS database: the other compaction suites, running at the same time, hold it in theirs.</summary>
    private static Task<bool> LockHeldAsync(TestDatabase db) => db.ScalarAsync<bool>(
        string.Create(CultureInfo.InvariantCulture,
            $"""
            SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_locks
                            WHERE locktype = 'advisory' AND classid::bigint = {LedgerCompactor.LockKey >> 32} AND objid::bigint = {LedgerCompactor.LockKey & 0xFFFF_FFFF}
                              AND objsubid = 1 AND database = (SELECT oid FROM pg_catalog.pg_database WHERE datname = current_database()))
            """));

    /// <summary>
    /// A trigger of the test's own on report.compaction_attempt: as each row goes in, whether the session inserting it holds COMPACT1
    /// (public.attempt_session; <see cref="SessionsHeldAsync"/>).
    /// </summary>
    private static Task NoteTheSessionsAsync(CompactionWorld world) => world.AsOwnerAsync(string.Create(CultureInfo.InvariantCulture,
        $"""
        CREATE TABLE public.attempt_session (attempt_id bigint PRIMARY KEY, held boolean NOT NULL);
        CREATE FUNCTION public.note_attempt_session() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $$
        BEGIN
            INSERT INTO public.attempt_session (attempt_id, held)
            VALUES (NEW.id, EXISTS (SELECT 1 FROM pg_catalog.pg_locks AS l
                                     WHERE l.pid = pg_backend_pid() AND l.locktype = 'advisory' AND l.granted
                                       AND l.classid::bigint = {LedgerCompactor.LockKey >> 32} AND l.objid::bigint = {LedgerCompactor.LockKey & 0xFFFF_FFFF}
                                       AND l.objsubid = 1));
            RETURN NULL;
        END
        $$;
        CREATE TRIGGER note_attempt_session AFTER INSERT ON report.compaction_attempt FOR EACH ROW EXECUTE FUNCTION public.note_attempt_session();
        """));

    /// <summary>For each row, oldest first: whether the session that wrote it held COMPACT1.</summary>
    private static Task<string> SessionsHeldAsync(TestDatabase db) =>
        db.ScalarAsync<string>("SELECT string_agg(held::text, ',' ORDER BY attempt_id) FROM public.attempt_session");

    private static async Task AppAsync(TestDatabase db, string sql)
    {
        await using var command = db.App.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
