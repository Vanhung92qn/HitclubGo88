using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler, run as the runtime role, against real PostgreSQL. Each invariant gets its own corruption, made as
/// the database OWNER with triggers off — the only way such a state can arise — and must be reported exactly: the
/// right check, the right subject, nothing spurious. These corruptions are the mutation tests of the reconciler.
/// </summary>
public sealed class LedgerReconcilerTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Clean_ledger_reports_no_violation_and_what_it_examined()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await SeedAsync(db);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, Describe(report));
        Assert.Equal(await db.ScalarAsync<long>("SELECT count(*) FROM ledger.account"), report.AccountsExamined);
        Assert.True(report.AccountsExamined >= 3, "The issuance account and both players must have been examined.");
        Assert.Equal(3, report.TransactionsExamined);
        Assert.Equal(6, report.EntriesExamined);
        Assert.Equal(3, report.Outbox.PendingCount); // no relay runs in this test
        Assert.DoesNotContain(log.Records, r => r.Level >= LogLevel.Warning);
        Assert.Contains(
            log.Records,
            r => r.Level == LogLevel.Information && r.Message.StartsWith("Reconciliation clean", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Balance_changed_outside_the_ledger_is_reported_with_the_broken_zero_sum()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var seed = await SeedAsync(db);
        await CorruptAsync(db, $"UPDATE ledger.account SET balance = balance + 1 WHERE id = {seed.Alice.Value}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        // Balances summing to zero follows from the two per-row invariants, so it cannot break alone: it is
        // reported together with its cause.
        AssertViolations(
            report,
            log,
            (ReconciliationCheck.BalancesSumToZeroPerAsset, 1),
            (ReconciliationCheck.BalanceEqualsSumOfEntries, seed.Alice.Value));
    }

    [Fact]
    public async Task Balances_moved_between_accounts_outside_the_ledger_are_reported_per_account()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var seed = await SeedAsync(db);
        await CorruptAsync(
            db,
            $"UPDATE ledger.account SET balance = balance + 100 WHERE id = {seed.Alice.Value}",
            $"UPDATE ledger.account SET balance = balance - 100 WHERE id = {seed.Bob.Value}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertViolations(
            report,
            log,
            (ReconciliationCheck.BalanceEqualsSumOfEntries, seed.Alice.Value),
            (ReconciliationCheck.BalanceEqualsSumOfEntries, seed.Bob.Value));
    }

    [Fact]
    public async Task Rewritten_entries_are_reported_as_unbalanced_transactions()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var seed = await SeedAsync(db);

        // Alice's two entries are shifted in opposite directions: her balance still equals her entries and the
        // balances still sum to zero, but neither transaction balances any more.
        await CorruptAsync(
            db,
            $"UPDATE ledger.entry SET amount = amount + 100 WHERE transaction_id = {seed.FundAlice} AND account_id = {seed.Alice.Value}",
            $"UPDATE ledger.entry SET amount = amount - 100 WHERE transaction_id = {seed.Transfer} AND account_id = {seed.Alice.Value}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertViolations(
            report,
            log,
            (ReconciliationCheck.TransactionSumsToZeroPerAsset, seed.FundAlice),
            (ReconciliationCheck.TransactionSumsToZeroPerAsset, seed.Transfer));
    }

    [Fact]
    public async Task Transaction_without_entries_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await SeedAsync(db);
        var empty = (long)(await CorruptAsync(
            db,
            "INSERT INTO ledger.transaction (idempotency_key, kind, intent_hash) "
            + "VALUES ('corrupt:no-entries:0001', 1, decode(repeat('00', 32), 'hex')) RETURNING id"))!;
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertViolations(report, log, (ReconciliationCheck.TransactionHasAtLeastTwoEntries, empty));
        Assert.Equal(4, report.TransactionsExamined);
    }

    [Fact]
    public async Task Negative_balance_is_judged_by_the_kind_not_by_the_flag_copied_on_the_account()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var seed = await SeedAsync(db);
        var carol = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 3, Ct);

        // The copy of allow_negative on carol's row now lies; the CHECK on the row trusts it, so a perfectly
        // balanced posting through the ledger drives a player account below zero.
        await CorruptAsync(db, $"UPDATE ledger.account SET allow_negative = true WHERE id = {carol.Value}");
        await db.Ledger.PostAsync(Transfer("transfer:reconcile:negative", carol, seed.Bob, 300), Ct);
        Assert.Equal(-300, await db.Ledger.GetBalanceAsync(carol, Ct));
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertViolations(report, log, (ReconciliationCheck.NegativeBalanceAllowedByKind, carol.Value));
    }

    [Fact]
    public async Task Outbox_lag_above_the_threshold_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await SeedAsync(db);
        await ExecuteAsync(
            db.Admin,
            "INSERT INTO outbox.message (topic, payload, created_at, available_at) "
            + "VALUES ('test.stuck', '{}', now() - interval '1 hour', now() - interval '1 hour')");
        var (reconciler, log) = CreateReconciler(db, outboxLagThreshold: TimeSpan.FromMinutes(10));

        var report = await reconciler.RunAsync(Ct);

        AssertViolations(report, log, (ReconciliationCheck.OutboxLagWithinThreshold, null));
        Assert.Equal(4, report.Outbox.PendingCount);
        Assert.True(report.Outbox.OldestPendingAge >= TimeSpan.FromHours(1));
    }

    /// <summary>A capped listing must never hide how many violations there are.</summary>
    [Fact]
    public async Task Violations_beyond_the_listing_cap_are_still_counted()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await CorruptAsync(
            db,
            "INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id, balance) "
            + "SELECT 1, false, false, n, 1 FROM generate_series(1000, 1100) AS n");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        var perAccount = report.Violations.Where(v => v.Check == ReconciliationCheck.BalanceEqualsSumOfEntries).ToList();
        Assert.Equal(LedgerReconciler.MaxListedPerCheck, perAccount.Count(v => v.Subject is not null));
        var rest = Assert.Single(perAccount, v => v.Subject is null);
        Assert.StartsWith("1 more violations", rest.Detail, StringComparison.Ordinal);
        Assert.Single(report.Violations, v => v.Check == ReconciliationCheck.BalancesSumToZeroPerAsset);
    }

    [Fact]
    public async Task Reconciler_that_sees_no_ledger_never_reports_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await CorruptAsync(db, "DELETE FROM ledger.account");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertViolations(report, log, (ReconciliationCheck.LedgerVisible, null));
        Assert.Equal(0, report.AccountsExamined);
    }

    [Fact]
    public async Task Job_reconciles_at_startup_and_then_every_interval()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await SeedAsync(db);
        var (reconciler, log) = CreateReconciler(db);
        var options = new ReconciliationOptions { Interval = TimeSpan.FromMilliseconds(200), FirstRunDelay = TimeSpan.Zero };
        var serviceLog = new RecordingLogger<ReconciliationService>();

        using (var service = new ReconciliationService(reconciler, Options.Create(options), TimeProvider.System, serviceLog))
        {
            await service.StartAsync(Ct);
            await EventuallyAsync(
                () => log.Records.Count(r => r.Message.StartsWith("Reconciliation clean", StringComparison.Ordinal)) >= 3,
                "three reconciliation runs",
                // A run reads every table of every game; on a machine that builds beside the tests three took more than the default 15 s.
                TimeSpan.FromSeconds(90));
            await service.StopAsync(Ct);
        }

        Assert.Empty(serviceLog.Records);
    }

    private sealed record Seeded(AccountId Alice, AccountId Bob, long FundAlice, long FundBob, long Transfer);

    /// <summary>Three balanced transactions: two coin issues and a transfer between the two players.</summary>
    private static async Task<Seeded> SeedAsync(TestDatabase db)
    {
        var fundAlice = await IssueAsync(db, "issue:reconcile:alice", 1, 1_000);
        var fundBob = await IssueAsync(db, "issue:reconcile:bob", 2, 500);
        var alice = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var bob = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 2, Ct);
        var transfer = await db.Ledger.PostAsync(Transfer("transfer:reconcile:0001", alice, bob, 200), Ct);
        return new Seeded(alice, bob, fundAlice.TransactionId, fundBob.TransactionId, transfer.TransactionId);
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(
        TestDatabase db,
        TimeSpan? outboxLagThreshold = null)
    {
        var options = new ReconciliationOptions { OutboxLagThreshold = outboxLagThreshold ?? TimeSpan.FromMinutes(5) };
        var log = new RecordingLogger<LedgerReconciler>();
        return (new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), log), log);
    }

    /// <summary>
    /// Runs the statements as the database owner, in one transaction with triggers (and the foreign keys they
    /// implement) switched off. Returns the scalar result of the last statement.
    /// </summary>
    private static async Task<object?> CorruptAsync(TestDatabase db, params string[] statements)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        object? last = null;
        foreach (var sql in statements)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            last = await command.ExecuteScalarAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
        return last;
    }

    /// <summary>
    /// Exactly the expected (check, subject) pairs, each logged at error level with its evidence, plus the summary.
    /// </summary>
    private static void AssertViolations(
        ReconciliationReport report,
        RecordingLogger<LedgerReconciler> log,
        params (ReconciliationCheck Check, long? Subject)[] expected)
    {
        Assert.False(report.IsClean);
        Assert.Equal(
            expected.Select(e => $"{e.Check} {e.Subject}").Order(StringComparer.Ordinal),
            report.Violations.Select(v => $"{v.Check} {v.Subject}").Order(StringComparer.Ordinal));

        foreach (var violation in report.Violations)
        {
            Assert.Contains(
                log.Records,
                r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal));
        }

        Assert.Contains(
            log.Records,
            r => r.Level == LogLevel.Error && r.Message.StartsWith("Reconciliation NOT clean", StringComparison.Ordinal));
    }

    private static string Describe(ReconciliationReport report) =>
        string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}"));
}
