using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Retention;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Retention;

/// <summary>
/// Data retention over real PostgreSQL (docs/THIET-KE-VONG-DOI-DU-LIEU.md §6.1, §12 step 9; V504): the Tài Xỉu chat after 7 days, the
/// Dealers' rounds and the result-page reads after 30 — deleted only through their SECURITY DEFINER functions, a bounded batch at a time,
/// never inside a hold, never a Dealer's round something still names nor one a game's table shows; a dry run counts exactly what a real
/// pass deletes; one pass at a time; the first table that fails stops the pass. Every pass is written to report.retention_run.
/// </summary>
public sealed class DataRetentionTests(PostgresFixture fixture)
{
    private const string By = "the tests";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("game.prune_chat_message", 7)]
    [InlineData("game.prune_live_round", 30)]
    [InlineData("game.prune_lode_sheet_fetch", 30)]
    [InlineData("report.prune_host_sample", 7)]
    public async Task A_cutoff_inside_its_hold_or_a_batch_out_of_bounds_is_refused_by_the_database(string function, int holdDays)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var now = await ClockAsync(db);
        var inside = now.AddDays(-holdDays).AddMinutes(1);
        var outside = now.AddDays(-holdDays).AddMinutes(-1);

        Assert.Equal("22023", (await Assert.ThrowsAsync<PostgresException>(() => CallAsync(db, function, inside, 10, false))).SqlState);
        Assert.Equal("22023", (await Assert.ThrowsAsync<PostgresException>(() => CallAsync(db, function, outside, 0, false))).SqlState);
        Assert.Equal("22023", (await Assert.ThrowsAsync<PostgresException>(() => CallAsync(db, function, outside, 5_001, false))).SqlState);
        Assert.Equal("22023", (await Assert.ThrowsAsync<PostgresException>(() => CallAsync(db, function, outside, 10, null))).SqlState);

        // Within its bounds the call runs, as the runtime role: nothing to delete here, nothing to count.
        Assert.Equal(0L, await CallAsync(db, function, outside, 5_000, false));
        Assert.Equal(0L, await CallAsync(db, function, outside, 5_000, true));
    }

    [Fact]
    public async Task The_holds_the_worker_cuts_at_are_the_ones_the_database_keeps()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        Assert.Equal(["chat_message", "live_round", "lode_sheet_fetch", "host_sample"], DataRetention.Families.Select(f => f.Name));
        foreach (var family in DataRetention.Families)
        {
            var now = await ClockAsync(db);
            await CallAsync(db, family.Function, now - family.Hold, 10, true);
            Assert.Equal("22023", (await Assert.ThrowsAsync<PostgresException>(
                () => CallAsync(db, family.Function, now - family.Hold + TimeSpan.FromMinutes(1), 10, true))).SqlState);
        }
    }

    [Fact]
    public async Task The_runtime_role_deletes_these_rows_no_other_way_and_their_pruner_can_do_nothing_else()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        foreach (var table in new[] { "game.chat_message", "game.live_round", "game.lode_sheet_fetch", "report.host_sample" })
        {
            await using var delete = db.App.CreateCommand($"DELETE FROM {table}");
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_auth_members AS m WHERE m.member = 'retention_pruner'::regrole OR m.roleid = 'retention_pruner'::regrole"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_roles WHERE rolname = 'retention_pruner'
               AND (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls OR rolinherit)
            """));
        Assert.Equal(3L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_proc AS p
             WHERE p.proname IN ('prune_chat_message', 'prune_live_round', 'prune_lode_sheet_fetch')
               AND p.pronamespace = 'game'::regnamespace AND p.prosecdef AND p.proowner = 'retention_pruner'::regrole
            """));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_proc AS p
             WHERE p.proname = 'prune_host_sample' AND p.pronamespace = 'report'::regnamespace AND p.prosecdef
               AND p.proowner = 'retention_pruner'::regrole
            """));
        Assert.False(await db.ScalarAsync<bool>(
            """
            SELECT has_table_privilege('retention_pruner', 'game.chat_message', 'INSERT')
                OR has_table_privilege('retention_pruner', 'game.live_round', 'UPDATE')
                OR has_table_privilege('retention_pruner', 'game.live_bet_round', 'DELETE')
                OR has_table_privilege('retention_pruner', 'ledger.account', 'SELECT')
                OR has_table_privilege('retention_pruner', 'report.host_sample', 'INSERT')
                OR has_table_privilege('retention_pruner', 'report.host_check', 'DELETE')
                OR has_function_privilege('backoffice_app', 'game.prune_live_round(timestamptz, integer, boolean)', 'EXECUTE')
            """));
    }

    [Fact]
    public async Task Chat_past_its_seven_days_goes_in_batches_and_a_dry_run_counts_exactly_what_goes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        await SeedChatAsync(db, player.Id, count: 7, daysOld: 8);
        await SeedChatAsync(db, player.Id, count: 2, daysOld: 6);
        var retention = Retention(db, batch: 3);

        var dry = await retention.RunAsync(By, dryRun: true, Ct);
        Assert.Equal(RetentionVerdict.Done, dry.Verdict);
        Assert.Equal((7L, 0), Of(dry, "chat_message"));
        Assert.Equal(9L, await CountAsync(db, "game.chat_message"));

        var real = await retention.RunAsync(By, dryRun: false, Ct);
        Assert.Equal(RetentionVerdict.Done, real.Verdict);
        Assert.Equal((7L, 3), Of(real, "chat_message"));
        Assert.Equal(2L, await CountAsync(db, "game.chat_message"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.chat_message WHERE created_at < clock_timestamp() - interval '7 days'"));

        // Each pass is a row a table: the dry run's counted, the real one's deleted in three batches of at most three.
        Assert.Equal(
            ["true 7 0 the tests", "false 7 3 the tests"],
            await RunsAsync(db, "chat_message"));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM report.retention_run WHERE family = 'lode_sheet_fetch' AND rows = 0 AND failed IS NULL"));
    }

    [Fact]
    public async Task A_line_exactly_at_the_cutoff_stays_and_a_batch_deletes_no_more_than_it_is_asked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        var cutoff = (await ClockAsync(db)).AddDays(-8);
        await SeedChatAtAsync(db, player.Id, cutoff);
        await SeedChatAtAsync(db, player.Id, cutoff.AddTicks(-10));
        await SeedChatAsync(db, player.Id, count: 6, daysOld: 9);

        // Seven lines before the cutoff, one at it: a batch of three takes three, the next three, the last one — never the one at it.
        Assert.Equal(7L, await CallAsync(db, "game.prune_chat_message", cutoff, 3, true));
        Assert.Equal(3L, await CallAsync(db, "game.prune_chat_message", cutoff, 3, false));
        Assert.Equal(3L, await CallAsync(db, "game.prune_chat_message", cutoff, 3, false));
        Assert.Equal(1L, await CallAsync(db, "game.prune_chat_message", cutoff, 3, false));
        Assert.Equal(0L, await CallAsync(db, "game.prune_chat_message", cutoff, 3, false));
        Assert.Equal(1L, await CountAsync(db, "game.chat_message"));
    }

    [Fact]
    public async Task Dealer_rounds_past_thirty_days_go_but_those_still_named_and_each_games_road_stay()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);

        // Tài Xỉu Live: 260 rounds with a result, 40 days old, sessions 1..260 — but session 10, whose result never came.
        await SeedDealerRoundsAsync(db, 305, 1, 260, daysOld: 40);
        await AsOwnerAsync(db, "UPDATE game.live_round SET phase = 1, result_raw = NULL, result = NULL, result_at = NULL, result_recorded_at = NULL WHERE game_id = 305 AND session_id = 10");
        // Five of the old ones still named: our round on it (not compacted yet), a jackpot pop decided on it, Sunwin's word that it
        // popped, a result that disagreed with it, guests still waiting on its pop.
        var at = (await ClockAsync(db)).AddDays(-40);
        await AsOwnerAsync(db, $$"""
            INSERT INTO game.live_bet_round (game_id, session_id, status, opens_at, closes_at, dealer_closes_at, closed_at, settled_at, result_raw, rake_bp)
            VALUES (305, 5, 3, '{{Iso(at)}}', '{{Iso(at.AddSeconds(10))}}', '{{Iso(at.AddSeconds(13))}}', '{{Iso(at.AddSeconds(10))}}', '{{Iso(at.AddSeconds(20))}}', '345', 0);
            INSERT INTO game.live_jackpot_pop (game_id, session_id, round_id, gates, result_raw, jackpot_raw, staked, paid, reason)
            VALUES (305, 6, 900001, '{1}', '345', '1,1', 0, 0, 2);
            INSERT INTO game.live_sunwin_pop (game_id, session_id, popped_at, result_raw, jackpot_raw, gates)
            VALUES (305, 7, '{{Iso(at)}}', '345', '1,1', '{1}');
            INSERT INTO game.live_round_conflict (game_id, session_id, incoming_raw, stored_raw) VALUES (305, 8, '346', '345');
            INSERT INTO game.live_guest_close (round_id, game_id, session_id, known) VALUES (900002, 305, 9, true);
            """);
        // Xóc Đĩa Live: ten old rounds — fewer than its road holds, so all stay. Bầu Cua Live: young ones.
        await SeedDealerRoundsAsync(db, 306, 1, 10, daysOld: 40);
        await SeedDealerRoundsAsync(db, 323, 1, 5, daysOld: 5);
        var retention = Retention(db, batch: 20);

        // Below 305's road (the 200 newest with a result: 61..260) the 60 rounds may go but the five still named: 55.
        var dry = await retention.RunAsync(By, dryRun: true, Ct);
        Assert.Equal((55L, 0), Of(dry, "live_round"));
        var real = await retention.RunAsync(By, dryRun: false, Ct);
        Assert.Equal((55L, 3), Of(real, "live_round"));

        Assert.Equal(205L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_round WHERE game_id = 305"));
        Assert.Equal([5L, 6L, 7L, 8L, 9L], await SessionsAsync(db, "SELECT session_id FROM game.live_round WHERE game_id = 305 AND session_id < 61 ORDER BY session_id"));
        Assert.Equal(10L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_round WHERE game_id = 306"));
        Assert.Equal(5L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_round WHERE game_id = 323"));

        // The table still draws its road: its 200 newest results, as it reads them.
        var road = await world.Store.ReadResultsAsync(305, 200, Ct);
        Assert.Equal(200, road.Count);
        Assert.Equal((61L, 260L), (road.Min(r => r.SessionId), road.Max(r => r.SessionId)));
    }

    [Fact]
    public async Task Result_page_reads_past_thirty_days_go()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await AsOwnerAsync(db, """
            INSERT INTO game.lode_sheet_fetch (source, region, fetched_at, http_status, sheets, problems)
            SELECT 1, 1, clock_timestamp() - interval '31 days', 200, 1, '{}' FROM generate_series(1, 4);
            INSERT INTO game.lode_sheet_fetch (source, region, fetched_at, http_status, sheets, problems)
            SELECT 2, 3, clock_timestamp() - interval '29 days', 200, 1, '{}' FROM generate_series(1, 2);
            """);

        var real = await Retention(db, batch: 3).RunAsync(By, dryRun: false, Ct);
        Assert.Equal((4L, 2), Of(real, "lode_sheet_fetch"));
        Assert.Equal(2L, await CountAsync(db, "game.lode_sheet_fetch"));
    }

    [Fact]
    public async Task A_second_pass_is_refused_while_one_runs()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        await SeedChatAsync(db, player.Id, count: 3, daysOld: 8);
        await using var holder = await db.Admin.OpenConnectionAsync(Ct);
        await using (var hold = new NpgsqlCommand($"SELECT pg_advisory_lock({DataRetention.LockKey})", holder))
        {
            await hold.ExecuteNonQueryAsync(Ct);
        }

        var summary = await Retention(db, batch: 3).RunAsync(By, dryRun: false, Ct);
        Assert.Equal(RetentionVerdict.Busy, summary.Verdict);
        Assert.Empty(summary.Families);
        Assert.Equal(3L, await CountAsync(db, "game.chat_message"));
        Assert.Equal(0L, await CountAsync(db, "report.retention_run"));
    }

    /// <summary>
    /// A table that fails stops alone (B3): its row says failed, the tables after it are still done, and the pass says it failed — by its
    /// verdict and by the command's exit code and error stream.
    /// </summary>
    [Fact]
    public async Task A_table_that_fails_stops_alone_the_others_are_done_and_the_pass_says_it_failed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        await SeedChatAsync(db, player.Id, count: 7, daysOld: 8);
        await AsOwnerAsync(db, """
            INSERT INTO game.lode_sheet_fetch (source, region, fetched_at, http_status, sheets, problems)
            SELECT 1, 1, clock_timestamp() - interval '31 days', 200, 1, '{}' FROM generate_series(1, 4);
            """);

        // The Dealers' rounds held by another transaction: the pass waits its lock_timeout, then gives that table up — that table alone.
        await using var locker = await db.Admin.OpenConnectionAsync(Ct);
        await using var held = await locker.BeginTransactionAsync(Ct);
        await using (var lockThem = new NpgsqlCommand("LOCK TABLE game.live_round IN ACCESS EXCLUSIVE MODE", locker, held))
        {
            await lockThem.ExecuteNonQueryAsync(Ct);
        }

        var output = new StringWriter();
        var errors = new StringWriter();
        var code = await RetentionCommand.RunAsync(Retention(db, batch: 3), ["--by", By], output, errors, Ct);
        await held.RollbackAsync(Ct);

        Assert.Equal(RetentionCommand.Failed, code);
        var line = System.Text.Json.Nodes.JsonNode.Parse(output.ToString().Trim())!;
        Assert.Equal(
            ["chat_message ", "live_round 55P03", "lode_sheet_fetch ", "host_sample "],
            line["families"]!.AsArray().Select(f => $"{(string)f!["family"]!} {(string?)f["failed"]}"));
        Assert.Contains("live_round failed (55P03) after 0 rows; the other tables were done", errors.ToString(), StringComparison.Ordinal);
        Assert.Equal(0L, await CountAsync(db, "game.chat_message"));
        // The table after it was done all the same: its reads past their hold went.
        Assert.Equal(0L, await CountAsync(db, "game.lode_sheet_fetch"));
        Assert.Equal(["chat_message ", "live_round 55P03", "lode_sheet_fetch ", "host_sample "], await FamiliesWrittenAsync(db));
    }

    [Fact]
    public async Task The_command_says_its_pass_in_one_json_line_and_refuses_what_it_cannot_read()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        await SeedChatAsync(db, player.Id, count: 4, daysOld: 8);
        var retention = Retention(db, batch: 3);

        // The lead's first pass: a dry run, then the real one.
        var output = new StringWriter();
        var errors = new StringWriter();
        Assert.Equal(RetentionCommand.Done, await RetentionCommand.RunAsync(retention, ["--by", "lead", "--dry-run"], output, errors, Ct));
        var line = System.Text.Json.Nodes.JsonNode.Parse(output.ToString().Trim())!;
        Assert.Equal(("data-retention", "lead", true, "done"), ((string)line["command"]!, (string)line["by"]!, (bool)line["dryRun"]!, (string)line["outcome"]!));
        Assert.Equal(4L, (long)line["families"]![0]!["rows"]!);
        Assert.Equal(4L, await CountAsync(db, "game.chat_message"));

        output = new StringWriter();
        Assert.Equal(RetentionCommand.Done, await RetentionCommand.RunAsync(retention, ["--by", "lead"], output, errors, Ct));
        Assert.Equal(0L, await CountAsync(db, "game.chat_message"));
        Assert.Equal(string.Empty, errors.ToString());

        // No name, an unknown word, a name too long: nothing runs.
        string[][] wrongs = [[], ["--dry-run"], ["--by", "lead", "--now"], ["--by", new string('x', 101)]];
        foreach (var wrong in wrongs)
        {
            Assert.Equal(RetentionCommand.CouldNotRun, await RetentionCommand.RunAsync(retention, wrong, new StringWriter(), new StringWriter(), Ct));
        }
    }

    [Fact]
    public void The_daily_pass_is_off_unless_turned_on_and_clear_of_the_compaction()
    {
        var options = new RetentionOptions();
        Assert.False(options.ScheduleEnabled);
        Assert.Equal(new TimeOnly(5, 15), options.ScheduleLocalTime);
        Assert.Equal(5_000, options.BatchSize);
        options.BatchSize = 5_001;
        Assert.Throws<InvalidOperationException>(options.Validate);
    }

    private static DataRetention Retention(TestDatabase db, int batch) =>
        new(db.App, Options.Create(new RetentionOptions { BatchSize = batch, PauseBetweenBatches = TimeSpan.Zero }), TimeProvider.System, NullLogger<DataRetention>.Instance);

    private static (long Rows, int Batches) Of(RetentionSummary summary, string family)
    {
        var result = summary.Families.Single(f => f.Family == family);
        Assert.Null(result.Failed);
        return (result.Rows, result.Batches);
    }

    private static async Task<long> CallAsync(TestDatabase db, string function, DateTimeOffset before, int batch, bool? countOnly)
    {
        await using var command = db.App.CreateCommand($"SELECT {function}($1, $2, $3)");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = before.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = batch });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = (object?)countOnly ?? DBNull.Value });
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<DateTimeOffset> ClockAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand("SELECT clock_timestamp()");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return reader.GetFieldValue<DateTimeOffset>(0);
    }

    private static Task<long> CountAsync(TestDatabase db, string table) => db.ScalarAsync<long>($"SELECT count(*) FROM {table}");

    private static async Task SeedChatAsync(TestDatabase db, long player, int count, int daysOld) =>
        await AsOwnerAsync(db, $"""
            INSERT INTO game.chat_message (game_id, player_id, body, created_at)
            SELECT 100, {player}, 'line ' || g, clock_timestamp() - interval '{daysOld} days' - g * interval '1 second'
              FROM generate_series(1, {count}) AS g
            """);

    private static async Task SeedChatAtAsync(TestDatabase db, long player, DateTimeOffset at) =>
        await AsOwnerAsync(db, $"INSERT INTO game.chat_message (game_id, player_id, body, created_at) VALUES (100, {player}, 'at', '{Iso(at)}')");

    private static async Task SeedDealerRoundsAsync(TestDatabase db, int game, long from, long to, int daysOld) =>
        await AsOwnerAsync(db, $"""
            INSERT INTO game.live_round (game_id, session_id, phase, result_raw, result_at, result_recorded_at, first_seen_at, updated_at)
            SELECT {game}, s, 2, '345', c.at, c.at, c.at, c.at
              FROM generate_series({from}, {to}) AS s, (SELECT clock_timestamp() - interval '{daysOld} days' AS at) AS c
            """);

    private static async Task<List<long>> SessionsAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var sessions = new List<long>();
        while (await reader.ReadAsync(Ct))
        {
            sessions.Add(reader.GetInt64(0));
        }

        return sessions;
    }

    private static async Task<List<string>> RunsAsync(TestDatabase db, string family)
    {
        await using var command = db.Admin.CreateCommand(
            $"SELECT dry_run::text || ' ' || rows || ' ' || batches || ' ' || ran_by FROM report.retention_run WHERE family = '{family}' ORDER BY id");
        return await ReadStringsAsync(command);
    }

    private static async Task<List<string>> FamiliesWrittenAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand("SELECT family || ' ' || coalesce(failed, '') FROM report.retention_run ORDER BY id");
        return await ReadStringsAsync(command);
    }

    private static async Task<List<string>> ReadStringsAsync(NpgsqlCommand command)
    {
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var lines = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            lines.Add(reader.GetString(0));
        }

        return lines;
    }

    /// <summary>Statements as the owner with the triggers off: a test's way to lay out what the code would have written over weeks.</summary>
    private static async Task AsOwnerAsync(TestDatabase db, string statements)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(statements, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    private static string Iso(DateTimeOffset at) => at.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss.ffffff+00", System.Globalization.CultureInfo.InvariantCulture);
}
