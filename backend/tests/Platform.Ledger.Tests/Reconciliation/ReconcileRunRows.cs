using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// Rows of report.reconcile_run as the worker writes them (ReconcileRunStore), dated back on the database's clock — written as the owner:
/// the runtime role may not write ran_at, which only its default sets.
/// </summary>
internal static class ReconcileRunRows
{
    private const string OneViolation = """[{"check":"Md5BookIsItsBets","subject":1,"detail":"a violation"}]""";

    /// <summary>A run that completed <paramref name="ago"/> (an interval), clean or with a violation.</summary>
    public static Task<long> CompletedAsync(TestDatabase db, string ago, bool clean = true) =>
        db.ScalarAsync<long>(
            $"""
            INSERT INTO report.reconcile_run (ran_at, clean, accounts, transactions, entries, violations, notices)
            VALUES (clock_timestamp() - interval '{ago}', {(clean ? "true" : "false")}, 10, 10, 20,
                    '{(clean ? "[]" : OneViolation)}', '[]')
            RETURNING id
            """);

    /// <summary>A run that could not happen, <paramref name="ago"/> (an interval): nothing counted, the kind of its failure.</summary>
    public static Task<long> FailedAsync(TestDatabase db, string ago) =>
        db.ScalarAsync<long>(
            $"""
            INSERT INTO report.reconcile_run (ran_at, clean, accounts, transactions, entries, violations, notices, failed)
            VALUES (clock_timestamp() - interval '{ago}', false, 0, 0, 0, '[]', '[]', 'NpgsqlException')
            RETURNING id
            """);
}
