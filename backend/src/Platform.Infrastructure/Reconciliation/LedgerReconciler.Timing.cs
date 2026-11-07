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
    /// needs longer still ends the run, which is then reported as one that could not run — never as clean.
    /// </summary>
    public static readonly TimeSpan StatementTimeout = TimeSpan.FromMinutes(2);

    /// <summary>How many of the slowest checks the run's last timing line names.</summary>
    public const int SlowestNamed = 5;

    // SET takes no parameter: the number is this class's own constant, in milliseconds.
    private static readonly string StatementTimeoutSql = string.Create(
        CultureInfo.InvariantCulture,
        $"SET LOCAL statement_timeout = {(long)StatementTimeout.TotalMilliseconds}");

    private const string CountsLabel = "counts";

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

        Log.RunTook(logger, clock.Milliseconds, clock.Checks.Count, clock.Slowest, clock.CommandTimeout, clock.StatementTimeout);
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

        public void Allowed(int commandTimeout, string statementTimeout)
        {
            CommandTimeout = commandTimeout;
            StatementTimeout = statementTimeout;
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
            Message = "Reconciliation timing: the run took {Milliseconds} ms over {Checks} checks, the slowest {Slowest}; a statement may run {CommandTimeout} s on its connection and {StatementTimeout} on the server")]
        public static partial void RunTook(ILogger logger, long milliseconds, int checks, string slowest, int commandTimeout, string statementTimeout);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Reconciliation timing: the run stopped in {Check}, {CheckMilliseconds} ms into it and {Milliseconds} ms into the run, after {Checks} checks; the slowest {Slowest}")]
        public static partial void RunStoppedIn(ILogger logger, string check, long checkMilliseconds, long milliseconds, int checks, string slowest);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Reconciliation timing: the run stopped outside its checks, {Milliseconds} ms into it, after {Checks} checks; the slowest {Slowest}")]
        public static partial void RunStoppedOutside(ILogger logger, long milliseconds, int checks, string slowest);
    }
}
