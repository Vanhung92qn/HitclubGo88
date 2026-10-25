using System.Diagnostics;
using Npgsql;

namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>
/// Reads <c>pg_stat_database.deadlocks</c> of a test database EXACTLY. This is the only reliable deadlock signal:
/// <c>PostgresLedger</c> retries a deadlock on its own, so the caller of a deadlocked posting usually sees success.
/// </summary>
/// <remarks>
/// A backend keeps its statistics pending and flushes them at most once a second while busy, after about ten seconds
/// while idle, and always when it exits. Closing every pooled connection of the database and waiting until their
/// backends are gone leaves nothing pending, so the counter read afterwards is complete.
/// </remarks>
internal static class DeadlockCounter
{
    private static readonly TimeSpan BackendExitTimeout = TimeSpan.FromSeconds(30);

    /// <param name="ledgerPool">The load test's own runtime-role pool, closed along with the fixture's pools.</param>
    public static async Task<long> ReadSettledAsync(TestDatabase db, NpgsqlDataSource ledgerPool, CancellationToken cancellationToken)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(cancellationToken);
        var waited = Stopwatch.StartNew();
        while (true)
        {
            // Cleared on every pass: a pool can open a new session after a clear (the outbox wake-up loop does).
            ledgerPool.Clear();
            db.App.Clear();
            db.Admin.Clear();
            var others = await ScalarAsync(
                connection,
                """
                SELECT count(*)
                  FROM pg_stat_activity
                 WHERE datname = current_database()
                   AND backend_type = 'client backend'
                   AND pid <> pg_backend_pid()
                """,
                cancellationToken);
            if (others == 0)
            {
                break;
            }

            if (waited.Elapsed > BackendExitTimeout)
            {
                throw new TimeoutException("Backends of the test database did not exit; their statistics would be incomplete.");
            }

            await Task.Delay(50, cancellationToken);
        }

        return await ScalarAsync(
            connection,
            "SELECT deadlocks FROM pg_stat_database WHERE datname = current_database()",
            cancellationToken);
    }

    /// <summary>
    /// Causes exactly one deadlock in the test database: two sessions take two advisory locks in opposite order.
    /// A test that asserts "no new deadlock" first proves with this that the counter can see one at all.
    /// </summary>
    public static async Task ProvokeOneAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        await using var first = await db.Admin.OpenConnectionAsync(cancellationToken);
        await using var second = await db.Admin.OpenConnectionAsync(cancellationToken);
        await using var firstTransaction = await first.BeginTransactionAsync(cancellationToken);
        await using var secondTransaction = await second.BeginTransactionAsync(cancellationToken);

        await ExecuteAsync(first, "SELECT pg_advisory_xact_lock(1)", cancellationToken);
        await ExecuteAsync(second, "SELECT pg_advisory_xact_lock(2)", cancellationToken);

        // Each session now waits for the other; after deadlock_timeout the server aborts exactly one of them.
        var outcomes = await Task.WhenAll(
            SqlStateOfAsync(first, "SELECT pg_advisory_xact_lock(2)", cancellationToken),
            SqlStateOfAsync(second, "SELECT pg_advisory_xact_lock(1)", cancellationToken));

        if (outcomes.Count(state => state == PostgresErrorCodes.DeadlockDetected) != 1
            || outcomes.Count(state => state is null) != 1)
        {
            throw new InvalidOperationException(
                $"Expected exactly one deadlock victim, got outcomes [{string.Join(", ", outcomes.Select(o => o ?? "ok"))}].");
        }
    }

    private static async Task<long> ScalarAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<string?> SqlStateOfAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        try
        {
            await ExecuteAsync(connection, sql, cancellationToken);
            return null;
        }
        catch (PostgresException ex)
        {
            return ex.SqlState;
        }
    }
}
