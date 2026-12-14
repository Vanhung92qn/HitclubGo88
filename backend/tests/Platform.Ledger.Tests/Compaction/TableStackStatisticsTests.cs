using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// The card tables' TABLE-STACK rounds in the statistics (V505, docs/THIET-KE-P7B-BAN-BAI.md part (a); the owner, 2026-11-25), on real
/// PostgreSQL as the runtime role: a day the worker of the release before rolled up without them is completed once by
/// StatisticsSupplement — at the worker's start, before its first reconciliation, and at each compaction run — and a day this
/// release rolls up has them in the same transaction. The reconciliation counts them (N2), holds a game of the table stack to its
/// net (N3), and names a day without them.
/// </summary>
public sealed class TableStackStatisticsTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Twenty = TimeSpan.FromDays(20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The worker of the release before rolls up every day over, on the migrated database, without the table stack's rounds: the
    /// reconciliation names each day so, and nothing else — not a row the statistics lack (N2), not N3 — and every lifetime is what
    /// the rounds come to. The supplement adds Ann's and Bob's rows, marks every day, and the books reconcile; asked again, it finds
    /// nothing to do, and a day asked directly is answered NULL and left as it was.
    /// </summary>
    [Fact]
    public async Task A_day_the_release_before_rolled_up_gets_its_table_stack_rounds_from_the_supplement_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TableStackDays.PlayAsync(db);
        var lifetimes = await world.LifetimesAsync();
        await world.AgeAsync(Twenty);

        var days = await world.RollUpBeforeV505Async();

        Assert.NotEmpty(days);
        Assert.Equal(string.Empty, await world.StatisticsAsync(world.Ann, CardTableStackWorld.Game));
        Assert.Equal(TableStackDays.CidsHold, await world.StatisticsAsync(world.Cid, 1));
        Assert.Equal(lifetimes, await world.LifetimesAsync());
        Assert.Equal(
            days.Select(_ => $"{ReconciliationCheck.RolledUpDayHasItsTableStacks} "),
            await world.BooksViolationsAsync());
        // A dry run says which days a run would supplement first, writes nothing, and plans: what a run heals before it
        // reconciles is no fault of the books it would see.
        var planned = await world.Compactor().RunAsync("the tests", dryRun: true, Ct);
        Assert.Equal(CompactionVerdict.Planned, planned.Verdict);
        Assert.Equal(days, planned.Supplemented.Select(s => s.Day));
        Assert.All(planned.Supplemented, s => Assert.Null(s.Rows));
        Assert.True(planned.Before is { BooksClean: true } before && before.Violations >= days.Count, string.Join(" | ", planned.Before?.FirstBooksViolations ?? []));
        Assert.Equal(0L, await world.CountAsync("report.rollup_supplement"));

        var supplemented = await StatisticsSupplement.RunAsync(db.App, "the tests", NullLogger.Instance, Ct);

        Assert.Equal(days, supplemented.Select(s => s.Day));
        Assert.Equal(2, supplemented.Sum(s => s.Rows));
        Assert.Equal(TableStackDays.AnnsStacks, await world.StatisticsAsync(world.Ann, CardTableStackWorld.Game));
        Assert.Equal(TableStackDays.BobsStacks, await world.StatisticsAsync(world.Bob, CardTableStackWorld.Game));
        Assert.Equal(TableStackDays.CidsHold, await world.StatisticsAsync(world.Cid, 1));
        Assert.Equal(TableStackDays.DansHold, await world.StatisticsAsync(world.Dan, 1));
        Assert.Equal((long)days.Count, await world.CountAsync("report.rollup_supplement WHERE supplemented_by = 'the tests'"));
        Assert.Equal(lifetimes, await world.LifetimesAsync());
        Assert.Empty(await world.BooksViolationsAsync());

        var marks = await db.ScalarAsync<string>("SELECT string_agg(business_day || ':' || positions || ':' || supplemented_at, ',' ORDER BY business_day) FROM report.rollup_supplement");
        Assert.Empty(await StatisticsSupplement.RunAsync(db.App, "the tests", NullLogger.Instance, Ct));
        await using (var command = db.App.CreateCommand("SELECT report.supplement_day($1, 'once more')"))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = days[0] });
            Assert.Equal(DBNull.Value, await command.ExecuteScalarAsync(Ct));
        }

        Assert.Equal(marks, await db.ScalarAsync<string>("SELECT string_agg(business_day || ':' || positions || ':' || supplemented_at, ',' ORDER BY business_day) FROM report.rollup_supplement"));
        Assert.Equal(TableStackDays.AnnsStacks, await world.StatisticsAsync(world.Ann, CardTableStackWorld.Game));
    }

    /// <summary>
    /// A day this release rolls up counts its table-stack rounds from the start: its statistics and its supplement are written by one
    /// transaction (the same xmin), and the run's summary says how many of each.
    /// </summary>
    [Fact]
    public async Task A_day_this_release_rolls_up_has_its_table_stack_rounds_in_the_same_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TableStackDays.PlayAsync(db);
        var lifetimes = await world.LifetimesAsync();
        await world.AgeAsync(Twenty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Done, summary.Verdict);
        Assert.Null(summary.RunId);
        Assert.Empty(summary.Supplemented);
        Assert.NotEmpty(summary.RolledUp);
        Assert.Equal(2, summary.RolledUp.Sum(day => day.Rows));
        Assert.Equal(2, summary.RolledUp.Sum(day => day.TableStackRows));
        Assert.Equal(TableStackDays.AnnsStacks, await world.StatisticsAsync(world.Ann, CardTableStackWorld.Game));
        Assert.Equal(TableStackDays.BobsStacks, await world.StatisticsAsync(world.Bob, CardTableStackWorld.Game));
        Assert.Equal(
            $"{summary.RolledUp.Count} {summary.RolledUp.Count}",
            await db.ScalarAsync<string>(
                """
                SELECT count(*) || ' ' || count(*) FILTER (WHERE d.xmin = s.xmin AND s.supplemented_by = 'the tests')
                  FROM report.rollup_day AS d JOIN report.rollup_supplement AS s ON s.business_day = d.business_day
                """));
        Assert.Equal(lifetimes, await world.LifetimesAsync());
        Assert.Empty(await world.BooksViolationsAsync());
    }

    /// <summary>
    /// A compaction run heals a day left without its supplement before it reconciles — a day so is a fault of the books, and would
    /// refuse it.
    /// </summary>
    [Fact]
    public async Task A_compaction_run_supplements_the_days_left_before_it_reconciles()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TableStackDays.PlayAsync(db);
        await world.AgeAsync(Twenty);
        var days = await world.RollUpBeforeV505Async();

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.Equal(CompactionVerdict.Done, summary.Verdict);
        Assert.True(summary.Before is { BooksClean: true }, string.Join(" | ", summary.Before?.FirstBooksViolations ?? []));
        Assert.Equal(days, summary.Supplemented.Select(s => s.Day));
        Assert.Equal(2, summary.Supplemented.Sum(s => s.Rows));
        // Yesterday too, should the business day's grace have passed since the days were rolled up: no round in it.
        Assert.All(summary.RolledUp, day => Assert.Equal((0, 0), (day.Rows, day.TableStackRows)));
        Assert.Equal(TableStackDays.AnnsStacks, await world.StatisticsAsync(world.Ann, CardTableStackWorld.Game));
    }

    /// <summary>
    /// The worker's start supplements the days the release before rolled up BEFORE the reconciliation's first run — the periodic job
    /// does it first, holding up nothing else — in a real host built as the worker builds it (AddPlatformDatabase,
    /// AddLedgerReconciliation): that run, kept for the admin's page, does not name a day without its table stacks.
    /// </summary>
    [Fact]
    public async Task The_worker_start_supplements_the_days_left_before_its_first_reconciliation()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TableStackDays.PlayAsync(db);
        await world.AgeAsync(Twenty);
        var days = await world.RollUpBeforeV505Async();

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{DatabaseServiceCollectionExtensions.ConnectionStringName}"] = db.AppConnectionString,
            ["Reconciliation:Interval"] = "01:00:00",
            ["Reconciliation:FirstRunDelay"] = "00:00:00",
        });
        builder.Services.AddLogging();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddPlatformDatabase(builder.Configuration);
        builder.Services.AddLedgerReconciliation(builder.Configuration);
        using (var host = builder.Build())
        {
            await host.StartAsync(Ct);
            var deadline = DateTime.UtcNow.AddMinutes(2);
            while (await world.CountAsync("report.reconcile_run") == 0)
            {
                Assert.True(DateTime.UtcNow < deadline, "the reconciliation's first run was not kept within two minutes");
                await Task.Delay(100, Ct);
            }

            await host.StopAsync(Ct);
        }

        Assert.Equal((long)days.Count, await world.CountAsync($"report.rollup_supplement WHERE supplemented_by = '{StatisticsSupplementAtStart.By}'"));
        Assert.Equal(TableStackDays.AnnsStacks, await world.StatisticsAsync(world.Ann, CardTableStackWorld.Game));
        var first = await db.ScalarAsync<string>("SELECT violations::text FROM report.reconcile_run ORDER BY id LIMIT 1");
        Assert.DoesNotContain(nameof(ReconciliationCheck.RolledUpDayHasItsTableStacks), first, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(ReconciliationCheck.StatisticsMatchRoundRows), first, StringComparison.Ordinal);
    }

    /// <summary>
    /// report.player_lifetime is read once a bettor on the admin's boards, through report.uncounted_stack_positions: the table stack's
    /// rounds of the days without their supplement are read only while such a day exists. Its part for them sits under ONE one-time
    /// test (an InitPlan): with such a day, what is under it runs; once every day has its supplement, nothing under it does — not a
    /// second pass over the player's whole card history on every call. The lifetime is the same either way.
    /// </summary>
    [Fact]
    public async Task The_uncounted_positions_read_the_days_without_a_supplement_only_while_there_is_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TableStackDays.PlayAsync(db);
        await world.AgeAsync(Twenty);
        await world.RollUpBeforeV505Async();
        var before = await world.LifetimesAsync();

        Assert.Equal((1, true), await GatedAsync(db, world.Ann));
        await StatisticsSupplement.RunAsync(db.App, "the tests", NullLogger.Instance, Ct);
        Assert.Equal((1, false), await GatedAsync(db, world.Ann));
        Assert.Equal(before, await world.LifetimesAsync());
    }

    /// <summary>The writer belongs to ledger_compactor and runs as it, with its search path pinned; the runtime role may call it, nobody else.</summary>
    [Fact]
    public async Task The_supplement_is_ledger_compactors_to_run_and_the_runtime_roles_to_ask()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        Assert.Equal(
            "ledger_compactor true {\"search_path=pg_catalog, pg_temp\"} false true",
            await db.ScalarAsync<string>(
                """
                SELECT p.proowner::regrole::text || ' ' || p.prosecdef::text || ' ' || p.proconfig::text || ' '
                       || has_function_privilege('public', p.oid, 'EXECUTE')::text || ' ' || has_function_privilege('platform_app', p.oid, 'EXECUTE')::text
                  FROM pg_proc AS p WHERE p.oid = 'report.supplement_day(date, text)'::regprocedure
                """));
    }

    /// <summary>The start's supplement never stops the worker: a database it cannot reach is logged, and the reconciliation goes on.</summary>
    [Fact]
    public async Task The_worker_start_serves_on_when_the_supplement_cannot_run()
    {
        await using var unreachable = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=1");
        await new StatisticsSupplementAtStart(unreachable, NullLogger<StatisticsSupplementAtStart>.Instance).RunAsync(Ct);
    }

    /// <summary>
    /// Two supplements of one day at once — two hosts' starts, a start and a run: the second waits for the first's commit, then
    /// finds its mark and writes nothing. The day's rows are added once.
    /// </summary>
    [Fact]
    public async Task Two_supplements_of_one_day_at_once_add_its_rows_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TableStackDays.PlayAsync(db);
        await world.AgeAsync(Twenty);
        await world.RollUpBeforeV505Async();
        var day = await db.ScalarAsync<DateTime>($"SELECT max(business_day)::timestamp FROM report.player_day WHERE game_id = 1");
        var played = DateOnly.FromDateTime(day);

        await using var first = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await first.BeginTransactionAsync(Ct);
        await using (var command = new NpgsqlCommand("SELECT report.supplement_day($1, 'first')", first, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = played });
            Assert.Equal(2, await command.ExecuteScalarAsync(Ct));
        }

        var second = Task.Run(async () =>
        {
            await using var command = db.App.CreateCommand("SELECT report.supplement_day($1, 'second')");
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = played });
            return await command.ExecuteScalarAsync(Ct);
        });
        await LockWaits.UntilOneAsync(db, Ct);
        Assert.False(second.IsCompleted);
        await transaction.CommitAsync(Ct);

        Assert.Equal(DBNull.Value, await second);
        Assert.Equal("first:2", await db.ScalarAsync<string>(string.Create(CultureInfo.InvariantCulture, $"SELECT supplemented_by || ':' || positions FROM report.rollup_supplement WHERE business_day = '{played:yyyy-MM-dd}'")));
        Assert.Equal(TableStackDays.AnnsStacks, await world.StatisticsAsync(world.Ann, CardTableStackWorld.Game));
    }

    /// <summary>
    /// A table-stack round that ended before the first day rolled up would never be counted: that day's supplement is refused, nothing
    /// is written, and the days after it wait — named by the reconciliation.
    /// </summary>
    [Fact]
    public async Task A_table_stack_round_before_the_first_day_rolled_up_stops_the_supplement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TableStackDays.PlayAsync(db, holdModelToo: false);
        await world.AgeAsync(Twenty);
        var calendar = CompactionWorld.Calendar;
        var played = calendar.BusinessDayOf(await db.ScalarAsync<DateTime>("SELECT max(ended_at) FROM game.card_round"));
        // Rolled up from the day after the rounds: report.roll_up_day's own first-day rule knows only the hold model's rounds.
        var days = await world.RollUpBeforeV505Async(from: played.AddDays(1));
        Assert.NotEmpty(days);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => StatisticsSupplement.RunAsync(db.App, "the tests", NullLogger.Instance, Ct));

        Assert.Equal("LDG07", refused.SqlState);
        Assert.Contains("table-stack rounds ended before it", refused.MessageText, StringComparison.Ordinal);
        Assert.Equal(0L, await world.CountAsync("report.rollup_supplement"));
        Assert.Equal(0L, await world.CountAsync($"report.player_day WHERE game_id = {CardTableStackWorld.Game}"));
        Assert.Contains($"{ReconciliationCheck.RolledUpDayHasItsTableStacks} ", await world.BooksViolationsAsync());
    }

    /// <summary>
    /// N2 counts a supplemented day's table-stack rows: a coin edited into one is found against its rounds (and against the ledger,
    /// N3); a supplement's mark taken away is named, with the rows its day holds beyond what its roll-up wrote.
    /// </summary>
    [Fact]
    public async Task The_statistics_checks_count_a_days_table_stack_rows()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TableStackDays.PlayAsync(db);
        await world.AgeAsync(Twenty);
        Assert.Equal(CompactionVerdict.Done, (await world.Compactor().RunAsync("the tests", dryRun: false, Ct)).Verdict);

        await world.AsOwnerAsync($"UPDATE report.player_day SET won = won + 1 WHERE player_id = {world.Ann.Id} AND game_id = {CardTableStackWorld.Game}");
        Assert.Equal(
            [$"{ReconciliationCheck.StatisticsMatchCompactedLedger} {world.Ann.Id}", $"{ReconciliationCheck.StatisticsMatchRoundRows} {world.Ann.Id}"],
            await world.BooksViolationsAsync());
        await world.AsOwnerAsync($"UPDATE report.player_day SET won = won - 1 WHERE player_id = {world.Ann.Id} AND game_id = {CardTableStackWorld.Game}");
        Assert.Empty(await world.BooksViolationsAsync());

        await world.AsOwnerAsync(
            $"DELETE FROM report.rollup_supplement WHERE business_day = (SELECT business_day FROM report.player_day WHERE player_id = {world.Ann.Id} AND game_id = {CardTableStackWorld.Game})");
        var books = await world.BooksAsync();
        Assert.Single(books, v => v.Check == ReconciliationCheck.RolledUpDayHasItsTableStacks);
        Assert.Contains(books, v => v.Check == ReconciliationCheck.StatisticsMatchRoundRows && v.Subject is null
                                    && v.Detail.Contains("the roll-up wrote 2 rows and the table stacks' supplement 0, report.player_day holds 4", StringComparison.Ordinal));
    }

    /// <summary>
    /// N3 holds a game of the table stack to its NET, and the table stacks to zero: a closed table compacted whole (simulated here, as
    /// the owner: its settled round's rows gone, what a compaction records of it written) moved Ann's main account by her buy-ins and
    /// her cash-out — 60,000 and 69,800 — which the hold model's identity (debited = staked 50,000) would call wrong, and her stack
    /// by nothing in all. A coin on either is found.
    /// </summary>
    [Fact]
    public async Task N3_holds_a_table_stack_game_to_its_net_and_the_compacted_stacks_to_zero()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TableStackDays.PlayAsync(db);
        await world.AgeAsync(Twenty);
        Assert.Equal(CompactionVerdict.Done, (await world.Compactor().RunAsync("the tests", dryRun: false, Ct)).Verdict);

        // The settled round leaves; its statistics stay.
        await world.AsOwnerAsync(
            $"""
            SET session_replication_role = replica;
            DELETE FROM game.card_round_seat WHERE round_id = {world.Settled};
            DELETE FROM game.card_round WHERE id = {world.Settled};
            SET session_replication_role = origin;
            """);
        Assert.Equal(
            [$"{ReconciliationCheck.StatisticsMatchCompactedLedger} {world.Ann.Id}", $"{ReconciliationCheck.StatisticsMatchCompactedLedger} {world.Bob.Id}"],
            (await world.BooksViolationsAsync()).Where(v => v.StartsWith(nameof(ReconciliationCheck.StatisticsMatchCompactedLedger), StringComparison.Ordinal)));

        // What a compaction of the closed table records: each main account its buy-ins and its cash-out, each stack those and the
        // round's net, the pending rake its 200.
        var accounts = await db.ScalarAsync<string>(
            $"""
            SELECT string_agg(a.kind || ':' || a.owner_id || ':' || a.id, ',' ORDER BY a.id) FROM ledger.account AS a
             WHERE (a.kind = {(short)AccountKind.PlayerMain} AND a.owner_id IN ({world.Ann.Id}, {world.Bob.Id}))
                OR (a.kind = {(short)AccountKind.PlayerTableStack} AND a.owner_id IN ({world.Ann.Id}, {world.Bob.Id}))
            """);
        long Account(short kind, long owner) => long.Parse(accounts.Split(',').Single(x => x.StartsWith($"{kind}:{owner}:", StringComparison.Ordinal)).Split(':')[2], CultureInfo.InvariantCulture);
        var (annMain, bobMain) = (Account((short)AccountKind.PlayerMain, world.Ann.Id), Account((short)AccountKind.PlayerMain, world.Bob.Id));
        var (annStack, bobStack) = (Account((short)AccountKind.PlayerTableStack, world.Ann.Id), Account((short)AccountKind.PlayerTableStack, world.Bob.Id));
        var game = CardTableStackWorld.Game;
        await world.AsOwnerAsync(
            $"""
            WITH run AS (INSERT INTO ledger.compaction_run (started_by, cutoff) VALUES ('the tests', clock_timestamp() - interval '31 days') RETURNING id),
            batch AS (INSERT INTO ledger.compaction_batch (run_id, reference_kind, rounds, first_round_id, last_round_id, ended_from, ended_until,
                                                           transactions, entries, escrow_entries, escrows, rows_deleted)
                      SELECT run.id, 3, 1, {world.Settled}, {world.Settled}, clock_timestamp() - interval '21 days', clock_timestamp() - interval '19 days',
                             4, 12, 0, 0, jsonb_build_object()
                        FROM run RETURNING id)
            INSERT INTO ledger.compaction_account (batch_id, account_id, game_id, debited, credited, entries, first_seq, last_seq)
            SELECT batch.id, x.account, {game}, x.debited, x.credited, x.entries, 1, x.entries
              FROM batch, (VALUES ({annMain}, 60000, 69800, 3), ({bobMain}, 30000, 20000, 2),
                                  ({annStack}, 69800, 69800, 4), ({bobStack}, 30000, 30000, 3)) AS x(account, debited, credited, entries);
            """);
        Assert.DoesNotContain(
            await world.BooksViolationsAsync(),
            v => v.StartsWith(nameof(ReconciliationCheck.StatisticsMatchCompactedLedger), StringComparison.Ordinal)
                 || v.StartsWith(nameof(ReconciliationCheck.CompactedTableStacksNetToZero), StringComparison.Ordinal));

        await world.AsOwnerAsync($"UPDATE ledger.compaction_account SET credited = credited + 1 WHERE account_id = {annStack}");
        await world.AsOwnerAsync($"UPDATE ledger.compaction_account SET credited = credited + 1 WHERE account_id = {bobMain}");
        var broken = await world.BooksViolationsAsync();
        Assert.Contains($"{ReconciliationCheck.CompactedTableStacksNetToZero} {world.Ann.Id}", broken);
        Assert.Contains($"{ReconciliationCheck.StatisticsMatchCompactedLedger} {world.Bob.Id}", broken);
        Assert.DoesNotContain($"{ReconciliationCheck.StatisticsMatchCompactedLedger} {world.Ann.Id}", broken);
    }

    /// <summary>
    /// report.uncounted_stack_positions for a player as EXPLAIN ANALYZE runs it: how many of its parts a one-time test gates, and whether
    /// anything under a gate ran — a node the plan never ran shows 0 loops; the gate's own InitPlans, which compute the test, set aside.
    /// </summary>
    private static async Task<(int Gates, bool Ran)> GatedAsync(TestDatabase db, TestPlayer player)
    {
        await using var command = db.App.CreateCommand("EXPLAIN (ANALYZE, FORMAT JSON) SELECT * FROM report.uncounted_stack_positions(ARRAY[$1]::bigint[])");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player.Id });
        using var plan = System.Text.Json.JsonDocument.Parse(Convert.ToString(await command.ExecuteScalarAsync(Ct), CultureInfo.InvariantCulture)!);
        var gates = Nodes(plan.RootElement[0].GetProperty("Plan")).Where(n => n.TryGetProperty("One-Time Filter", out _)).ToList();
        return (gates.Count, gates.Any(gate => Children(gate).Where(c => !IsInitPlan(c)).SelectMany(Nodes).Any(n => n.GetProperty("Actual Loops").GetDouble() > 0)));

        static IEnumerable<System.Text.Json.JsonElement> Nodes(System.Text.Json.JsonElement node) => [node, .. Children(node).SelectMany(Nodes)];
        static IEnumerable<System.Text.Json.JsonElement> Children(System.Text.Json.JsonElement node) =>
            node.TryGetProperty("Plans", out var plans) ? plans.EnumerateArray() : [];
        static bool IsInitPlan(System.Text.Json.JsonElement node) =>
            node.TryGetProperty("Parent Relationship", out var relation) && relation.GetString() == "InitPlan";
    }
}
