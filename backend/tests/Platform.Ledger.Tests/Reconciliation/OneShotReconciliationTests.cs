using Games.TaiXiu;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciliation a command line runs once (the worker's <c>reconcile</c>, from deploy/scripts/load.sh): one line on
/// the output, the violations on the error stream, and an exit code that tells clean from not clean from "could not run" —
/// the three a script must never confuse.
/// </summary>
public sealed class OneShotReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_clean_ledger_exits_0_with_one_line_saying_what_was_examined()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await Accounts.PlayerAsync(db, 1, 1_000, Ct);
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var exit = await OneShotReconciliation.RunAsync(ReconcilerOver(db.App), output, errors, Ct);

        Assert.Equal(OneShotReconciliation.Clean, exit);
        var line = Assert.Single(Lines(output));
        Assert.StartsWith("Reconciliation clean: examined ", line, StringComparison.Ordinal);
        // It saw the ledger: the issue that funded the player, and its two entries.
        Assert.Contains(" accounts, 1 transactions, 2 entries; outbox 1 pending, oldest ", line, StringComparison.Ordinal);
        Assert.Empty(Lines(errors));
    }

    [Fact]
    public async Task A_ledger_with_violations_exits_1_names_each_on_the_error_stream_and_counts_them_in_its_one_line()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await Accounts.PlayerAsync(db, 1, 1_000, Ct);
        await CorruptAsync(db, $"UPDATE ledger.account SET balance = balance + 1 WHERE id = {player.Value}");
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var exit = await OneShotReconciliation.RunAsync(ReconcilerOver(db.App), output, errors, Ct);

        Assert.Equal(OneShotReconciliation.NotClean, exit);
        // A balance changed outside the ledger breaks the zero sum and its own account: two violations.
        var line = Assert.Single(Lines(output));
        Assert.StartsWith("Reconciliation NOT clean: 2 violations after examining ", line, StringComparison.Ordinal);
        var violations = Lines(errors);
        Assert.Equal(2, violations.Count);
        Assert.Contains(violations, v => v.StartsWith($"Reconciliation violation of {ReconciliationCheck.BalancesSumToZeroPerAsset} ", StringComparison.Ordinal));
        Assert.Contains(
            violations,
            v => v.StartsWith($"Reconciliation violation of {ReconciliationCheck.BalanceEqualsSumOfEntries} (subject {player.Value}): ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A notice — a game closed by its switch for more than an hour (review P5.6 round 4, M4-3) — is not a violation:
    /// the run is clean, exits 0 and says so in its one line, which is what the load tooling reads; the notice goes to
    /// the error stream, where a person, or a log, finds it. The game has played a round: one that never has is not
    /// told (round 5: RoundReconciliationTests).
    /// </summary>
    [Fact]
    public async Task A_notice_goes_to_the_error_stream_and_leaves_the_run_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await Accounts.PlayerAsync(db, 1, 1_000, Ct);
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, new Dice(2, 5, 6), Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        await CorruptAsync(db, "UPDATE game.game_switch SET open = false, changed_at = now() - interval '3 hours', changed_by = 'hung' WHERE game_id = 100");
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var exit = await OneShotReconciliation.RunAsync(ReconcilerOver(db.App), output, errors, Ct);

        Assert.Equal(OneShotReconciliation.Clean, exit);
        Assert.StartsWith("Reconciliation clean: examined ", Assert.Single(Lines(output)), StringComparison.Ordinal);
        var notice = Assert.Single(Lines(errors));
        Assert.StartsWith("Reconciliation notice (subject 100): game 100 has been closed by its switch for 03:00:0", notice, StringComparison.Ordinal);
        Assert.EndsWith("; it opens no round until it is opened again (game-switch 100 open)", notice, StringComparison.Ordinal);
    }

    /// <summary>
    /// The load tooling's and the drills' run keeps no row, as before step M5c: it moves no window of the round checks, and shows on no admin
    /// page. The operator's catch-up keeps its row (CatchUpReconciliationTests). With a row kept before, and one notice to keep.
    /// </summary>
    [Fact]
    public async Task A_run_keeps_no_row_in_report_reconcile_run()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await Accounts.PlayerAsync(db, 1, 1_000, Ct);
        await ReconcileRunRows.CompletedAsync(db, "4 hours");
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var exit = await OneShotReconciliation.RunAsync(ReconcilerOver(db.App), output, errors, Ct);

        Assert.Equal(OneShotReconciliation.Clean, exit);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM report.reconcile_run"));
        Assert.DoesNotContain(Lines(output).Concat(Lines(errors)), line => line.Contains(CatchUpReconciliation.Name, StringComparison.Ordinal));
    }

    /// <summary>No database needed: nothing listens on port 1.</summary>
    [Fact]
    public async Task A_run_that_cannot_reach_the_database_exits_2_and_never_says_clean()
    {
        await using var dataSource = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Timeout=1;Pooling=false");
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var exit = await OneShotReconciliation.RunAsync(ReconcilerOver(dataSource), output, errors, Ct);

        Assert.Equal(OneShotReconciliation.CouldNotRun, exit);
        var line = Assert.Single(Lines(output));
        Assert.StartsWith("Reconciliation could not run, so the ledger is NOT known to be consistent: ", line, StringComparison.Ordinal);
        Assert.DoesNotContain("clean", line, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Lines(errors));
    }

    /// <summary>No database needed: the run is given up before it reaches one.</summary>
    [Fact]
    public async Task A_run_out_of_time_exits_2()
    {
        await using var dataSource = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Timeout=1;Pooling=false");
        using var output = new StringWriter();
        using var errors = new StringWriter();
        using var spent = new CancellationTokenSource();
        await spent.CancelAsync();

        var exit = await OneShotReconciliation.RunAsync(ReconcilerOver(dataSource), output, errors, spent.Token);

        Assert.Equal(OneShotReconciliation.CouldNotRun, exit);
        Assert.StartsWith("Reconciliation could not run", Assert.Single(Lines(output)), StringComparison.Ordinal);
    }

    private static LedgerReconciler ReconcilerOver(NpgsqlDataSource dataSource) => new(
        dataSource,
        new OutboxMonitor(dataSource),
        Options.Create(new ReconciliationOptions()),
        new RecordingLogger<LedgerReconciler>());

    private static List<string> Lines(StringWriter writer) =>
        [.. writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    /// <summary>As the database owner, with triggers off: the only way such a state arises (LedgerReconcilerTests).</summary>
    private static async Task CorruptAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }
}
