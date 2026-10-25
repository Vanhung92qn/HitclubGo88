using System.Diagnostics;
using Npgsql;

namespace Platform.Ledger.Tests.Correctness;

/// <summary>Observing and killing PostgreSQL sessions from the owner connection.</summary>
internal static class Backends
{
    /// <summary>
    /// Bounded below the runtime role's lock_timeout: sessions blocked while a test waits must not time out because
    /// the test itself waited too long.
    /// </summary>
    private static readonly TimeSpan BlockedWaitLimit = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Polls until at least <paramref name="atLeast"/> sessions wait on a lock held by <paramref name="blockerProcessId"/>
    /// (or the limit passes) and returns the most it saw. A concurrency test in which nobody ever waited proves nothing,
    /// so callers assert on the number.
    /// </summary>
    public static async Task<long> WaitForBlockedAsync(
        NpgsqlDataSource owner,
        int blockerProcessId,
        int atLeast,
        CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        long most = 0;
        while (true)
        {
            await using (var command = owner.CreateCommand(
                "SELECT count(*) FROM pg_stat_activity AS s WHERE $1 = ANY (pg_blocking_pids(s.pid))"))
            {
                command.Parameters.Add(new NpgsqlParameter { Value = blockerProcessId });
                most = Math.Max(most, (long)(await command.ExecuteScalarAsync(cancellationToken))!);
            }

            if (most >= atLeast || watch.Elapsed >= BlockedWaitLimit)
            {
                return most;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(10), cancellationToken);
        }
    }

    /// <summary>
    /// Terminates a backend the way an operator or a fast shutdown does, and waits until it has EXITED: the caller's next
    /// statement meets a dead session, not a dying one. Returns whether the backend is gone.
    /// </summary>
    public static async Task<bool> TerminateAsync(NpgsqlDataSource owner, int processId, CancellationToken cancellationToken)
    {
        await using var command = owner.CreateCommand("SELECT pg_terminate_backend($1, 10000)");
        command.Parameters.Add(new NpgsqlParameter { Value = processId });
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
