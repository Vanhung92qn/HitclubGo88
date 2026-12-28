using System.Globalization;
using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// How long a run takes, check by check, and how long its statements may take (2026-11-07: the first run after the Bắn Cá deploy
/// was cut at thirty seconds — "Timeout during reading attempt" — and no line said which check had been running).
/// </summary>
public sealed partial class LedgerReconciler
{
    /// <summary>
    /// How long one statement of the reconciliation may run — on the reconciliation's own connection, and nowhere else. The thirty
    /// seconds that cut it were two limits, both everybody's default: Npgsql's command timeout, which the platform's pool keeps
    /// (<see cref="Persistence.DatabaseServiceCollectionExtensions.WithPlatformDefaults"/>), and the runtime role's
    /// statement_timeout (V002). The reconciliation has a pool of its own with this for its command timeout
    /// (<see cref="ReconciliationServiceCollectionExtensions.ReconciliationConnectionString"/>), and its transaction runs with this
    /// for its statement_timeout (SET LOCAL, which ends with the transaction): no other statement's limit moves. A statement that
    /// needs longer still ends the run, which is then reported as one that could not run — never as clean. Every run's, the one
    /// exception the operator's catch-up (<see cref="CatchUpLimit"/>, a reconciler of its own: <see cref="StatementLimit"/>).
    /// </summary>
    public static readonly TimeSpan StatementTimeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// What one sort of the run may hold in memory before it writes to disk, a hash twice that — in the run's transaction alone (SET LOCAL):
    /// the server's own 4 MB holds for every other statement. It has to fit a portal's Postgres, a container of 512 MB with about 140 MB to
    /// spare while the games run (deploy/compose.portal.yml): the 256 MB it was until 2026-12-28 came from a server of 6 GB. Every statement
    /// of a run measured on both portals that day (EXPLAIN ANALYZE, read only): no slower than at 32 MB, at most 87 MB in all the sorts and
    /// hashes of a statement (144 MB at 32), ~385 MB of temporary files a run.
    /// </summary>
    public const string WorkMem = "16MB";

    /// <summary>
    /// One process a statement, in the run's transaction (SET LOCAL). The table of a parallel hash join lies in the server's shared memory,
    /// /dev/shm, 64 MB in a portal's Postgres: on 2026-12-28 the ledger outgrew it ("could not resize shared memory segment … No space left
    /// on device", <see cref="ReconciliationCheck.CardStackMovesOnlyAtTheTables"/>) and no run of either portal reached its end for two hours.
    /// That statement takes 1.4 s in one process, its table in the process's own memory.
    /// </summary>
    public const int ParallelWorkers = 0;

    /// <summary>
    /// No JIT compilation in the run's transaction (SET LOCAL). Its checks are long reads planned once a run: compiling them cost
    /// ~4.5 s of a ~62 s run on production (2026-11-25), 2.2 s of a 3.5 s check alone, and saved nothing measurable on the rest.
    /// </summary>
    public const string Jit = "off";

    /// <summary>How many of the slowest checks the run's last timing line names.</summary>
    public const int SlowestNamed = 5;

    // SET takes no parameter: the numbers are this class's own (the timeout in milliseconds: StatementTimeout, or the operator's
    // catch-up's CatchUpLimit — StatementLimit).
    private static string TransactionSettingsSqlFor(TimeSpan statementTimeout) => string.Create(
        CultureInfo.InvariantCulture,
        $"SET LOCAL statement_timeout = {(long)statementTimeout.TotalMilliseconds}; SET LOCAL work_mem = '{WorkMem}'; SET LOCAL jit = {Jit}; SET LOCAL max_parallel_workers_per_gather = {ParallelWorkers}");

    // Whole milliseconds, as SET writes it, and at least a second: below it, the connection's command timeout (whole seconds) would be 0,
    // which Npgsql reads as no limit.
    private static TimeSpan WholeSecondOrMore(TimeSpan limit) =>
        limit >= TimeSpan.FromSeconds(1) && limit.Ticks % TimeSpan.TicksPerMillisecond == 0
            ? limit
            : throw new ArgumentOutOfRangeException(nameof(limit), limit, "a run's statement timeout is whole milliseconds, at least one second");

    internal const string CountsLabel = "counts";

    /// <summary>What the server says the run's transaction runs under: its statement_timeout, its work_mem, jit, and its parallel workers.</summary>
    private readonly record struct ServerSettings(string StatementTimeout, string WorkMem, string Jit, string ParallelWorkers);

    /// <summary>One line a check, then the run's: what it took, its slowest checks, and what its statements were allowed.</summary>
    private void LogTimings(CheckClock clock)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        foreach (var check in clock.Checks)
        {
            Log.CheckTook(logger, check.Check, check.Milliseconds, check.Rows);
        }

        Log.RunTook(logger, clock.Milliseconds, clock.Checks.Count, clock.Slowest, clock.CommandTimeout, clock.StatementTimeout, clock.WorkMem, clock.Jit, clock.ParallelWorkers);
    }

    /// <summary>The lines of the checks that ended, then where the run stopped.</summary>
    private void LogStopped(CheckClock clock)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        foreach (var check in clock.Checks)
        {
            Log.CheckTook(logger, check.Check, check.Milliseconds, check.Rows);
        }

        if (clock.Running is { } running)
        {
            Log.RunStoppedIn(logger, running.Check, running.Milliseconds, clock.Milliseconds, clock.Checks.Count, clock.Slowest);
        }
        else
        {
            Log.RunStoppedOutside(logger, clock.Milliseconds, clock.Checks.Count, clock.Slowest);
        }
    }

    private static long Milliseconds(TimeSpan span) => (long)span.TotalMilliseconds;

    /// <summary>
    /// One run's clock: how long each check took and how many rows it read — the rows a SQL check returns (its violations), what a check
    /// played again — in the order the checks began, a check of several statements once (their sum); the check running now, which is the
    /// one a run that stops stopped in; and what the run's statements were allowed.
    /// </summary>
    private sealed class CheckClock(TimeProvider time)
    {
        private readonly long _started = time.GetTimestamp();
        private readonly List<CheckTime> _checks = [];
        private readonly Dictionary<string, int> _positions = new(StringComparer.Ordinal);
        private Lap? _running;

        public List<CheckTime> Checks => _checks;

        /// <summary>How long the run has taken so far.</summary>
        public long Milliseconds => LedgerReconciler.Milliseconds(time.GetElapsedTime(_started));

        /// <summary>The check running now, and for how long; none between two checks.</summary>
        public (string Check, long Milliseconds)? Running =>
            _running is { } lap ? (lap.Check, LedgerReconciler.Milliseconds(time.GetElapsedTime(lap.At))) : null;

        /// <summary>The slowest checks, slowest first, with what each took.</summary>
        public string Slowest => string.Join(
            ", ",
            _checks.OrderByDescending(c => c.Took)
                .Take(SlowestNamed)
                .Select(c => string.Create(CultureInfo.InvariantCulture, $"{c.Check} {c.Milliseconds} ms")));

        /// <summary>The command timeout of the run's connection, in seconds.</summary>
        public int CommandTimeout { get; private set; }

        /// <summary>The statement_timeout the run's transaction ran under, as the server says it.</summary>
        public string StatementTimeout { get; private set; } = "unknown";

        /// <summary>The work_mem the run's transaction ran under, as the server says it.</summary>
        public string WorkMem { get; private set; } = "unknown";

        /// <summary>Whether the run's transaction could JIT-compile, as the server says it.</summary>
        public string Jit { get; private set; } = "unknown";

        /// <summary>How many parallel workers a statement of the run's transaction could have, as the server says it.</summary>
        public string ParallelWorkers { get; private set; } = "unknown";

        public void Allowed(int commandTimeout, ServerSettings server)
        {
            CommandTimeout = commandTimeout;
            (StatementTimeout, WorkMem, Jit, ParallelWorkers) = (server.StatementTimeout, server.WorkMem, server.Jit, server.ParallelWorkers);
        }

        public Lap Start(string check)
        {
            var lap = new Lap(check, time.GetTimestamp());
            _running = lap;
            return lap;
        }

        public void Stop(Lap lap, long rows)
        {
            var took = time.GetElapsedTime(lap.At);
            if (_positions.TryGetValue(lap.Check, out var at))
            {
                _checks[at] = _checks[at] with { Took = _checks[at].Took + took, Rows = _checks[at].Rows + rows };
            }
            else
            {
                _positions[lap.Check] = _checks.Count;
                _checks.Add(new CheckTime(lap.Check, took, rows));
            }

            _running = null;
        }

        /// <summary>A check that collects its violations itself: what it played again is its rows.</summary>
        public async Task TimeAsync(ReconciliationCheck check, Func<Task<int>> collect)
        {
            var lap = Start(check.ToString());
            var rows = await collect().ConfigureAwait(false);
            Stop(lap, rows);
        }
    }

    private readonly record struct Lap(string Check, long At);

    private sealed record CheckTime(string Check, TimeSpan Took, long Rows)
    {
        public long Milliseconds => LedgerReconciler.Milliseconds(Took);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Reconciliation timing: {Check} took {Milliseconds} ms, {Rows} rows")]
        public static partial void CheckTook(ILogger logger, string check, long milliseconds, long rows);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Reconciliation timing: the run took {Milliseconds} ms over {Checks} checks, the slowest {Slowest}; a statement may run {CommandTimeout} s on its connection and {StatementTimeout} on the server, with {WorkMem} to sort or hash, JIT {Jit} and {ParallelWorkers} parallel workers")]
        public static partial void RunTook(ILogger logger, long milliseconds, int checks, string slowest, int commandTimeout, string statementTimeout, string workMem, string jit, string parallelWorkers);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Reconciliation timing: the run stopped in {Check}, {CheckMilliseconds} ms into it and {Milliseconds} ms into the run, after {Checks} checks; the slowest {Slowest}")]
        public static partial void RunStoppedIn(ILogger logger, string check, long checkMilliseconds, long milliseconds, int checks, string slowest);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Reconciliation timing: the run stopped outside its checks, {Milliseconds} ms into it, after {Checks} checks; the slowest {Slowest}")]
        public static partial void RunStoppedOutside(ILogger logger, long milliseconds, int checks, string slowest);
    }
}
