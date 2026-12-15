using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The operator's catch-up (step M5c, the worker's reconcile-catch-up; CatchUpReconciliation): one run of the same checks and windows,
/// allowed <see cref="LedgerReconciler.CatchUpLimit"/>, kept in report.reconcile_run. On the aged breaks of ReconciliationWindowTests (a
/// round of each window, three hours old, the last run that completed four hours ago): kept as completed, it moves the windows — the run
/// after reads its two hours alone; given up at its limit, it is kept as failed and moves nothing; its row not known kept, it says so in
/// an exit code of its own. Its limit and the row written after it stay under the shortest window, which the windows' invariant needs.
/// </summary>
public sealed class CatchUpReconciliationTests(PostgresFixture fixture)
{
    private const string WindowNotice = "the windows of the round checks";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_catch_up_reads_back_to_the_last_run_that_completed_keeps_its_row_and_the_run_after_reads_its_two_hours_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (md5, settled, crowd) = await ReconciliationWindowTests.AgedBreaksAsync(db);
        var hoursAgo = await ReconcileRunRows.CompletedAsync(db, "4 hours");
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var exit = await CatchUpReconciliation.RunAsync(CatchUp(db.App), new ReconcileRunStore(db.App), TimeProvider.System, output, errors, Ct);

        // It reads back what no run read: both breaks, the window notice naming the last run that completed, and its own notice.
        Assert.Equal(OneShotReconciliation.NotClean, exit);
        Assert.StartsWith("Reconciliation NOT clean: ", Assert.Single(Lines(output)), StringComparison.Ordinal);
        var said = Lines(errors);
        Assert.Contains(said, line => line.StartsWith($"Reconciliation violation of {ReconciliationCheck.CrowdShownAsItBet} (subject {crowd}): ", StringComparison.Ordinal));
        Assert.Contains(said, line => line.StartsWith($"Reconciliation violation of {ReconciliationCheck.Md5BookIsItsBets} (subject {settled}): ", StringComparison.Ordinal));
        Assert.Contains(said, line => line.StartsWith($"Reconciliation notice (subject {hoursAgo}): {WindowNotice} ", StringComparison.Ordinal));
        var runBy = CatchUpReconciliation.RunByNotice(LedgerReconciler.CatchUpLimit);
        Assert.Contains($"Reconciliation notice (subject ): {runBy}", said);
        Assert.Equal(
            "run by the worker's reconcile-catch-up, an operator's one run: it, and each of its statements, allowed 01:40:00 (a run every 5 minutes allows each statement 00:02:00)",
            runBy);
        // Its notice is no window notice (the lead counts those after a deploy), and the slot page does not show it.
        Assert.DoesNotContain(WindowNotice, runBy, StringComparison.Ordinal);
        Assert.DoesNotContain("slot", runBy, StringComparison.OrdinalIgnoreCase);

        // Kept as a run that completed — with violations, its notices the window's and its own — after the one four hours ago.
        Assert.Equal(
            "2|t|f|f|1|1",
            await db.ScalarAsync<string>(
                $"""
                SELECT concat_ws('|', (SELECT count(*) FROM report.reconcile_run), r.failed IS NULL, r.clean, r.id = {hoursAgo},
                                 (SELECT count(*) FROM jsonb_array_elements(r.notices) AS n WHERE n ->> 'detail' = '{runBy.Replace("'", "''", StringComparison.Ordinal)}'),
                                 (SELECT count(*) FROM jsonb_array_elements(r.notices) AS n WHERE (n ->> 'subject')::bigint = {hoursAgo}))
                  FROM report.reconcile_run AS r
                 ORDER BY r.id DESC
                 LIMIT 1
                """));

        // The run after opens its windows at the catch-up's row: two hours, neither break, no window notice.
        var next = await md5.ReconcileAsync(Ct);
        Assert.Equal((false, false), ReconciliationWindowTests.Reported(next, crowd, settled));
        Assert.DoesNotContain(next.Notices, notice => notice.Detail.Contains(WindowNotice, StringComparison.Ordinal));
    }

    /// <summary>
    /// Deterministic, whatever the data or the machine: the owner holds the accounts its first statement reads, its statements may wait
    /// its 100 minutes, and its clock runs them at once — the run is given up by its own limit alone, before the runtime role's
    /// lock_timeout (5 s) could end it its own way, which would be kept as a PostgresException.
    /// </summary>
    [Fact]
    public async Task A_catch_up_at_its_limit_is_given_up_kept_as_failed_and_moves_no_window()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (md5, settled, crowd) = await ReconciliationWindowTests.AgedBreaksAsync(db);
        var hoursAgo = await ReconcileRunRows.CompletedAsync(db, "4 hours");
        var time = new FakeTimeProvider();
        using var output = new StringWriter();
        using var errors = new StringWriter();

        int exit;
        await using (var locker = await db.Admin.OpenConnectionAsync(Ct))
        await using (var held = await locker.BeginTransactionAsync(Ct))
        {
            await using (var lockThem = new NpgsqlCommand("LOCK TABLE ledger.account IN ACCESS EXCLUSIVE MODE", locker, held))
            {
                await lockThem.ExecuteNonQueryAsync(Ct);
            }

            var running = CatchUpReconciliation.RunAsync(CatchUp(db.App), new ReconcileRunStore(db.App), time, output, errors, Ct);
            time.Advance(LedgerReconciler.CatchUpLimit);
            exit = await running;
        }

        Assert.Equal(OneShotReconciliation.CouldNotRun, exit);
        Assert.StartsWith("Reconciliation could not run, so the ledger is NOT known to be consistent: ", Assert.Single(Lines(output)), StringComparison.Ordinal);
        Assert.Empty(Lines(errors));
        // Kept as a run that could not run — the kind of its failure: the limit's cancellation — after the one four hours ago.
        var kept = await db.ScalarAsync<string>(
            "SELECT concat_ws('|', (SELECT count(*) FROM report.reconcile_run), r.clean, r.failed) FROM report.reconcile_run AS r ORDER BY r.id DESC LIMIT 1");
        Assert.StartsWith("2|f|", kept, StringComparison.Ordinal);
        Assert.EndsWith("CanceledException", kept, StringComparison.Ordinal);

        // The windows did not move: the run after reads back to the run four hours ago, and says so.
        var next = await md5.ReconcileAsync(Ct);
        Assert.Equal((true, true), ReconciliationWindowTests.Reported(next, crowd, settled));
        Assert.Equal(hoursAgo, Assert.Single(next.Notices, notice => notice.Detail.Contains(WindowNotice, StringComparison.Ordinal)).Subject);
    }

    /// <summary>The row's database out of reach once the run has ended (nothing listens on port 1): the run is said, then that its row is not known kept.</summary>
    [Fact]
    public async Task A_catch_up_whose_row_is_not_known_written_exits_3_after_saying_its_run()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await Accounts.PlayerAsync(db, 1, 1_000, Ct);
        await using var nowhere = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Timeout=1;Pooling=false");
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var exit = await CatchUpReconciliation.RunAsync(CatchUp(db.App), new ReconcileRunStore(nowhere), TimeProvider.System, output, errors, Ct);

        Assert.Equal(CatchUpReconciliation.KeptNotKnown, exit);
        var lines = Lines(output);
        Assert.Equal(2, lines.Count);
        Assert.StartsWith("Reconciliation clean: examined ", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("Reconciliation catch-up: whether report.reconcile_run kept this run is NOT known (", lines[1], StringComparison.Ordinal);
        Assert.EndsWith("): the round checks' windows may not have moved — look for its row, or run it again", lines[1], StringComparison.Ordinal);
        Assert.Equal($"Reconciliation notice (subject ): {CatchUpReconciliation.RunByNotice(LedgerReconciler.CatchUpLimit)}", Assert.Single(Lines(errors)));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM report.reconcile_run"));
    }

    /// <summary>
    /// The windows' invariant (LedgerReconciler.Window.cs): a row that says "completed" was written less than the shortest window after
    /// its run's snapshot. The run is given up at its limit; the row after it is a statement of 30 s on the platform's pool.
    /// </summary>
    [Fact]
    public async Task The_catch_ups_limit_and_the_row_written_after_it_stay_under_the_shortest_window()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var shortest = await db.ScalarAsync<TimeSpan>(
            $"SELECT least(interval '{LedgerReconciler.CrowdCheckWindow}', interval '{LedgerReconciler.HouseFundCheckWindow}')");

        Assert.True(shortest > TimeSpan.Zero, $"{shortest}");
        Assert.True(LedgerReconciler.CatchUpLimit + TimeSpan.FromMinutes(15) < shortest, $"{LedgerReconciler.CatchUpLimit} and a quarter of an hour against {shortest}");
        Assert.Equal(LedgerReconciler.CatchUpLimit, CatchUp(db.App).StatementLimit);
    }

    private static LedgerReconciler CatchUp(NpgsqlDataSource dataSource) => new(
        dataSource,
        new OutboxMonitor(dataSource),
        Options.Create(new ReconciliationOptions()),
        new RecordingLogger<LedgerReconciler>(),
        statementTimeout: LedgerReconciler.CatchUpLimit);

    private static List<string> Lines(StringWriter writer) =>
        [.. writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
}
