using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Platform.Infrastructure.Persistence;

/// <summary>
/// Applies the pending migrations BESIDE THE RUNNING GAME (docs/VAN-HANH.md, "Migration chạy bên cạnh game đang sống"):
/// on every deploy the migrator runs while the old colour of the game host serves, takes bets and drives a round. A
/// statement that waits for a lock makes every statement that asks for a conflicting lock after it wait too — the
/// game's included. So a migration never waits long: it takes its locks under <see cref="LockTimeout"/> and gives way
/// to whoever holds them; a migration that could not have a lock (55P03), or was the victim of a deadlock (40P01), is
/// rolled back whole and tried again after <see cref="Pause"/>, <see cref="Attempts"/> times at most. Then the migrator
/// fails, saying what to do — and a failed migrator stops the rollout before any service that serves players is
/// recreated: deploy/scripts/rollout.sh brings the database up, then runs the migrator ALONE to its end, and goes on to
/// the api, the worker, Caddy and the game host only on its exit code 0. Shown on real Compose, on staging (main
/// 20e5709, 2026-10-10): <c>tools/vps.sh migrator-drill</c> — the migrator gave way 59 times over 119 s and gave up;
/// the api and the worker were the same containers, running and answering, at every look; the game host's colour and
/// Caddy untouched: 7 of 7 — and <c>--old-order</c>, the one <c>up</c> of before, failing exactly its three checks.
/// </summary>
/// <remarks>
/// <para><b>What a retry repeats.</b> EF Core applies each pending migration in a transaction of its own, committed with
/// its row of the history table (10.0: Migrator.MigrateImplementationAsync gives every migration's command list
/// commitTransaction; MigrationCommandExecutor commits at the end of each — read in its sources, and shown by
/// LiveMigrationTests on PostgreSQL). A migration that gives way is rolled back alone: the ones before it stay applied,
/// and the next attempt goes on from the one that gave way. One that suppresses its transaction would not be rolled
/// back whole: every statement of such a migration must be safe to run twice. V507 and V508 (game.card_seat (table_id),
/// game.card_round (table_id), 2026-11-25) are the first: CREATE INDEX CONCURRENTLY runs in no transaction, a command a
/// statement, each build after a DROP INDEX CONCURRENTLY IF EXISTS of the INVALID index one that gave way leaves; the
/// attempts are the whole run's, not each migration's (LiveMigrationTests: a build that gives way, then completes).</para>
/// <para><b>Nothing pending, nothing locked.</b> A run with nothing to apply — most deploys — asks for no lock at all:
/// EF Core takes the history table ACCESS EXCLUSIVE before it looks for work, and would give way to a backup (pg_dump
/// holds every table until it ends) sixty times over, to do nothing. So MigrateAsync is not called then — nor is what
/// it checks first, that the model has no change without a migration: the context has no model of its own (every
/// table is a hand-written script), and the test suites' fixtures run MigrateAsync on this context at every run.</para>
/// <para><b>What the timeout does not do.</b> It bounds the WAIT for a lock, not how long a lock is held: a migration
/// whose statement rewrites or scans a large table holds that table for as long as it runs, and the game's statements
/// on it wait (the runtime role gives up after 5 s, and tries again). Such a migration is not one for a deploy beside
/// the running game.</para>
/// </remarks>
public static partial class LiveMigration
{
    /// <summary>
    /// What one statement of a migration may wait for a lock. Half a second:
    /// <list type="bullet">
    /// <item>far below what the game notices — the round driver gives a lease renewal 2 s and takes no step once it has
    ///   had none for 6 s (LeaseTiming); the runtime role's own statements give up a lock after 5 s (V002);</item>
    /// <item>below the server's deadlock_timeout (1 s by default; nothing under deploy/ sets it). PostgreSQL looks for
    ///   a deadlock from the session that has WAITED deadlock_timeout, and ends that session's transaction. A migration
    ///   that holds one of the game's tables and waits for another, against a transaction of the game that took the two
    ///   in the other order (the close writes game.bet, then game.round_player; V009 guards them the other way round),
    ///   has given way before its own check runs — and the game's transaction, which then goes on, is the victim only
    ///   if ITS check runs while the two wait for each other: when it had already waited for the migration between half
    ///   a second and a second before the migration asked for its lock. So: not while the migration asks for its next
    ///   lock within half a second of taking the last one. Statements of a script usually do — but not "never": one
    ///   statement may itself wait just under half a second for a lock that has nothing to do with the game, get it,
    ///   and the next one too, and the game's transaction has by then waited past its half second and can be the
    ///   victim; a statement that works on a large table in between has the same effect. The game's transaction is
    ///   then rolled back whole and repeated a second later (the driver's turn; the ledger's own retry for a bet
    ///   batch): no round and no coin is lost by it.</item>
    /// </list>
    /// </summary>
    public static readonly TimeSpan LockTimeout = TimeSpan.FromMilliseconds(500);

    /// <summary>Between two attempts: the transaction the migration gave way to ends, and what queued behind the migration clears.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Attempts at most. How long that is at the worst depends on the migration: each attempt lasts the lock waits it
    /// gets through before it gives way — every one of them up to <see cref="LockTimeout"/> — and then the
    /// <see cref="Pause"/>: Attempts × (k × 0.5 s + 1 s) for a migration that gives way at its k-th lock, so a minute
    /// and a half when it is the first (the history table, as against a backup), and more for one that gives way
    /// later. A transaction of the game ends within seconds; what holds a lock for longer is a backup, or a session
    /// somebody left open — and whether to wait for those is the operator's call.
    /// </summary>
    public const int Attempts = 60;

    private static readonly string SetLockTimeout =
        $"SET lock_timeout = '{((long)LockTimeout.TotalMilliseconds).ToString(CultureInfo.InvariantCulture)}ms'";

    /// <summary>Applies every pending migration of the base stream; returns how many attempts it took (0: nothing was pending).</summary>
    /// <exception cref="InvalidOperationException">The migration gave way <see cref="Attempts"/> times.</exception>
    public static Task<int> ApplyAsync(IServiceScopeFactory scopes, TimeProvider time, ILogger logger, CancellationToken cancellationToken) =>
        ApplyAsync(scopes, time, logger, Attempts, cancellationToken);

    /// <summary>
    /// Applies every pending migration of a line's stream (<see cref="LineMigrations"/>), the same way: under the lock timeout, giving
    /// way and trying again, <see cref="Attempts"/> times its own; returns how many attempts it took (0: nothing was pending).
    /// </summary>
    /// <exception cref="InvalidOperationException">The migration gave way <see cref="Attempts"/> times.</exception>
    public static Task<int> ApplyAsync(IServiceScopeFactory scopes, LineMigrations line, TimeProvider time, ILogger logger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(line);
        return ApplyAsync(scopes, line.ContextType, time, logger, Attempts, cancellationToken);
    }

    /// <param name="attempts">How many attempts at most: <see cref="Attempts"/>, but for the tests of giving up.</param>
    internal static Task<int> ApplyAsync(IServiceScopeFactory scopes, TimeProvider time, ILogger logger, int attempts, CancellationToken cancellationToken) =>
        ApplyAsync(scopes, typeof(PlatformDbContext), time, logger, attempts, cancellationToken);

    /// <param name="context">The stream's context: <see cref="PlatformDbContext"/> for the base stream, a line's for its stream.</param>
    /// <param name="attempts">How many attempts at most: <see cref="Attempts"/>, but for the tests of giving up.</param>
    internal static async Task<int> ApplyAsync(IServiceScopeFactory scopes, Type context, TimeProvider time, ILogger logger, int attempts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await ApplyOnceAsync(scopes, context, cancellationToken).ConfigureAwait(false) ? attempt : 0;
            }
            catch (Exception ex) when (GaveWay(ex) is { } why)
            {
                if (attempt >= attempts)
                {
                    // The last sentence is true of the ROLLOUT (rollout.sh runs this alone, before it recreates anything:
                    // the summary above, and the staging drill). Under a plain `compose up` the dependent services were
                    // stopped first and stay stopped — Platform.Migrator/Program.cs says both.
                    throw new InvalidOperationException(
                        $"The migration gave way {attempt} times to sessions that hold what it must lock; the last time: {why.SqlState} {why.MessageText}. "
                        + "The migration that gave way is not applied (those before it are). Something holds a lock for minutes: a backup "
                        + "(pg_dump holds every table until it ends) or a session left open in a transaction. Find it — SELECT pid, usename, "
                        + "state, xact_start, left(query, 80) FROM pg_stat_activity WHERE xact_start < now() - interval '1 minute' — let it "
                        + "end, and deploy again. The services that were running go on running on the schema they know.",
                        ex);
                }

                Log.GaveWay(logger, attempt, attempts, why.SqlState, why.MessageText, Pause);
            }

            await Task.Delay(Pause, time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The lock that could not be had, or the deadlock lost, somewhere in what an attempt threw; null for anything else —
    /// which is not a reason to try again.
    /// </summary>
    internal static PostgresException? GaveWay(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.DeadlockDetected } gaveWay)
            {
                return gaveWay;
            }
        }

        return null;
    }

    /// <summary>One attempt, on a context of its own: false when nothing was pending.</summary>
    private static async Task<bool> ApplyOnceAsync(IServiceScopeFactory scopes, Type context, CancellationToken cancellationToken)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var db = (DbContext)scope.ServiceProvider.GetRequiredService(context);
            if (!(await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Any())
            {
                return false;
            }

            // Opened here, the connection stays this attempt's own through every statement of the run (EF Core closes only
            // what it opened itself): the setting is the session's, and holds for each of them.
            await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var set = db.Database.GetDbConnection().CreateCommand();
                await using (set.ConfigureAwait(false))
                {
                    set.CommandText = SetLockTimeout;
                    await set.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
            finally
            {
                await db.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "The migration gave way to a session that holds what it must lock (attempt {Attempt} of {Attempts}): {SqlState} {Reason}; it is rolled back, and tried again in {Pause}")]
        public static partial void GaveWay(ILogger logger, int attempt, int attempts, string sqlState, string reason, TimeSpan pause);
    }
}
