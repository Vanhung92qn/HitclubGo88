using Npgsql;

namespace Platform.Infrastructure.Persistence;

/// <summary>
/// Statements that must answer within SECONDS, and say so themselves: a command timeout of their own, in place of the
/// pool's 30 s. Decided once, for every user of the pool (review P5.6 round 3, D3-1; measured 2026-10-10 with Npgsql
/// 10.0.3, DeadConnectionMeasurements):
/// <list type="bullet">
/// <item>On a connection that DIED WITHOUT A RESET — everything sent is swallowed, nothing is closed — a caller's
///   token ends nothing: Npgsql performs no cancellation while what it sent ahead of the command is unanswered (a
///   pooled connection's reset goes out with its next command). What ends the statement is its command timeout, and
///   then Npgsql's own cancel request on a NEW connection, which is given the pool's connect timeout. With the
///   defaults that was 30 s + 15 s = 45 s — for a lease renewal as for anything else.</item>
/// <item>So the cost of a statement on such a connection is (its command timeout) + (the pool's connect timeout,
///   <see cref="DatabaseServiceCollectionExtensions.ConnectTimeout"/>, 3 s): 2 + 3 = 5 s for a statement bounded at
///   two seconds, and 30 + 3 = 33 s for one that keeps the pool's default. Less when the new connection is refused
///   at once (the timeout alone) or reaches a server that is there (the timeout, and up to Npgsql's "Cancellation
///   Timeout", 2 s). That is ONE statement on ONE dead connection: the next borrower of the pool is handed the next
///   idle connection, dead or not (measured with three dead connections: where new connections were served or
///   refused, three statements paid in a row; where they were swallowed, the first paid and every attempt after it
///   was a new connect, 3 s). What that means for the lease's keeper, which sends its statement a renewal period
///   after its last answer, is told where its timings are (LeaseTiming.RenewBudget).</item>
/// <item>On a server that is ALIVE and slow, the timeout ends the statement as a caller's token does: the server
///   cancels it, within milliseconds.</item>
/// </list>
/// What is NOT here, and why: a lower command timeout for the whole pool would cut statements that may rightly take
/// long (a settlement of a large round, the reconciler's checks, a migration); TCP keepalive finds a peer that is
/// gone only after the kernel's own count of probes (about ten seconds at the shortest settings Npgsql exposes), and
/// not at all a server that is frozen, whose kernel still answers; Npgsql's "Keepalive" waits its command timeout like
/// any command; "No Reset On Close" would let a token through for an autocommit statement, at the price of session
/// state kept between two users of a connection (the migrator's lock_timeout, the relay's LISTEN).
/// </summary>
public static class BoundedStatements
{
    /// <summary>
    /// A command on a pooled connection that gives up <paramref name="within"/> — whole seconds, at least one — whatever
    /// its caller's token does.
    /// </summary>
    public static NpgsqlCommand CreateCommand(this NpgsqlDataSource dataSource, string sql, TimeSpan within)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentOutOfRangeException.ThrowIfLessThan(within, TimeSpan.FromSeconds(1));
        var command = dataSource.CreateCommand(sql);
        command.CommandTimeout = checked((int)Math.Ceiling(within.TotalSeconds));
        return command;
    }
}
