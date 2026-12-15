using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// The reconciliation's runs, kept for a week in report.reconcile_run (V212) for the admin's "Vận hành" page
/// (docs/THIET-KE-ADMIN-GAME-BAI.md §8): each run's counts, violations and notices, or why it could not run. Written after the
/// run — by the periodic job (ReconciliationService), and by the operator's catch-up (CatchUpReconciliation, step M5c) — never by
/// the one-shot <c>reconcile</c>: a row that cannot be written changes nothing of the run. Read by the next runs for one thing (step M5b, which V212's header
/// predates): the newest run that completed opens the windows of the round checks (LedgerReconciler.Window.cs) — a row not written
/// makes the next window wider, never narrower.
/// </summary>
public sealed class ReconcileRunStore(NpgsqlDataSource dataSource)
{
    public static readonly TimeSpan Kept = TimeSpan.FromDays(7);

    public Task WriteAsync(ReconciliationReport report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        var violations = JsonSerializer.Serialize(report.Violations.Select(v => new { check = v.Check.ToString(), subject = v.Subject, detail = v.Detail }));
        var notices = JsonSerializer.Serialize(report.Notices.Select(n => new { subject = n.Subject, detail = n.Detail }));
        return InsertAsync(report.IsClean, report.AccountsExamined, report.TransactionsExamined, report.EntriesExamined, violations, notices, null, cancellationToken);
    }

    /// <summary>A run that could not happen: the kind of its failure alone (an exception's message may carry anything).</summary>
    public Task WriteFailedAsync(string failure, CancellationToken cancellationToken) =>
        InsertAsync(false, 0, 0, 0, "[]", "[]", failure, cancellationToken);

    private async Task InsertAsync(
        bool clean, long accounts, long transactions, long entries, string violations, string notices, string? failed, CancellationToken cancellationToken)
    {
        await using var batch = dataSource.CreateBatch();
        var insert = new NpgsqlBatchCommand(
            """
            INSERT INTO report.reconcile_run (clean, accounts, transactions, entries, violations, notices, failed)
            VALUES ($1, $2, $3, $4, $5, $6, $7)
            """);
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = clean });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = accounts });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = transactions });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = entries });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Jsonb, Value = violations });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Jsonb, Value = notices });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)failed ?? DBNull.Value });
        batch.BatchCommands.Add(insert);

        var prune = new NpgsqlBatchCommand("DELETE FROM report.reconcile_run AS r WHERE r.ran_at < clock_timestamp() - $1");
        prune.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = Kept });
        batch.BatchCommands.Add(prune);
        await batch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
