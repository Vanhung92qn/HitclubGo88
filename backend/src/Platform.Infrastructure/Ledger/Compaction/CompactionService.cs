using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Core.Time;
using Platform.Infrastructure.Maintenance;

namespace Platform.Infrastructure.Ledger.Compaction;

/// <summary>
/// The worker's daily compaction (docs/THIET-KE-P7B.md §8): at <see cref="CompactionOptions.ScheduleLocalTime"/> in the
/// business time zone, one <see cref="LedgerCompactor"/> run — the day before rolled up, what is over 30 days compacted.
/// OFF unless <see cref="CompactionOptions.ScheduleEnabled"/>: it then says so once and does nothing. A run that fails is
/// logged and tried again the next day; the page "Tác vụ nền" (V560) runs one now meanwhile, as the one-shot command <c>ledger-compact</c>
/// does. The schedule is said there (on or off, the next start), and a turn is skipped while the admin paused it there — or while that
/// cannot be read (closed).
/// </summary>
public sealed partial class CompactionService(
    LedgerCompactor compactor,
    BackgroundTaskStore tasks,
    IOptions<CompactionOptions> options,
    BusinessCalendar calendar,
    TimeProvider timeProvider,
    ILogger<CompactionService> logger) : BackgroundService
{
    /// <summary>Who the schedule's runs are written as.</summary>
    public const string ScheduleName = "worker-schedule";

    /// <summary>
    /// The next start after <paramref name="now"/>: today's <paramref name="at"/> in the business time zone, or tomorrow's.
    /// (The business zone has no daylight saving; in one that has, a start falls an hour off on the two days it changes.)
    /// </summary>
    public static DateTimeOffset NextRun(DateTimeOffset now, BusinessCalendar calendar, TimeOnly at)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        var day = calendar.BusinessDayOf(now);
        var today = calendar.StartOf(day) + at.ToTimeSpan();
        return today > now ? today : calendar.StartOf(day.AddDays(1)) + at.ToTimeSpan();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.ScheduleEnabled)
        {
            Log.Off(logger);
            await SayAsync(on: false, settings.ScheduleLocalTime, next: null, stoppingToken).ConfigureAwait(false);
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var now = timeProvider.GetUtcNow();
            var next = NextRun(now, calendar, settings.ScheduleLocalTime);
            Log.Next(logger, next);
            await SayAsync(on: true, settings.ScheduleLocalTime, next, stoppingToken).ConfigureAwait(false);
            try
            {
                await Task.Delay(next - now, timeProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            if (await PausedAsync(stoppingToken).ConfigureAwait(false))
            {
                continue;
            }

            try
            {
                var summary = await compactor.RunAsync(ScheduleName, dryRun: false, stoppingToken).ConfigureAwait(false);
                switch (summary.Verdict)
                {
                    case CompactionVerdict.Done:
                        var rounds = summary.Compacted.Sum(c => c.Rounds) + (summary.Tables?.Rounds ?? 0);
                        var transactions = summary.Compacted.Sum(c => c.Transactions) + (summary.Tables?.Transactions ?? 0);
                        Log.Done(logger, summary.RolledUp.Count, rounds, summary.Tables?.Tables ?? 0, transactions, summary.Elapsed);
                        break;
                    case CompactionVerdict.DonePartly:
                        if (summary.FailedKinds.Count > 0)
                        {
                            Log.KindsFailed(logger, summary.RunId ?? 0, string.Join(", ", summary.FailedKinds.Select(k => k.Game)),
                                string.Join(" | ", summary.FailedKinds.Select(k => $"{k.Game}: {k.Failed}")));
                        }

                        if (summary.Tables?.Failed is { } tables)
                        {
                            Log.CardTablesFailed(logger, tables.Said, tables.Why, tables.Tables is { Count: > 0 } named ? string.Join(", ", named) : "none named");
                        }

                        break;
                    case CompactionVerdict.DoneNotClean:
                        Log.DoneNotClean(logger, summary.After?.BooksViolations ?? -1, string.Join(" | ", summary.After?.FirstBooksViolations ?? []));
                        break;
                    default:
                        Log.Refused(logger, summary.Refusal ?? "no reason given", string.Join(" | ", summary.Before?.FirstBooksViolations ?? []));
                        break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Batches committed before the failure stay committed, whole; the next run goes on from them.
                Log.Failed(logger, ex);
            }
        }
    }

    /// <summary>
    /// Says the schedule on the page "Tác vụ nền" (V560): on or off, at what hour, the next start. Not said, the page shows the last one it
    /// knows: logged, and the schedule goes on.
    /// </summary>
    private async Task SayAsync(bool on, TimeOnly at, DateTimeOffset? next, CancellationToken cancellationToken)
    {
        try
        {
            await tasks.SayScheduleAsync(BackgroundTask.Compaction, on, at, next, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.NotSaid(logger, ex);
        }
        catch (OperationCanceledException)
        {
            // Shutdown: the loop ends at its next wait.
        }
    }

    /// <summary>
    /// Whether the admin paused the schedule on the page "Tác vụ nền" — or that cannot be told: the turn of a task that deletes is skipped
    /// then (closed, rule 16), as a shutdown skips it. A run ordered on the page still runs.
    /// </summary>
    private async Task<bool> PausedAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!await tasks.IsPausedAsync(BackgroundTask.Compaction, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            Log.Paused(logger);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.PauseUnknown(logger, ex);
            return true;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Compaction: the daily schedule is OFF (Compaction:ScheduleEnabled); the ledger-compact command still runs by hand")]
        public static partial void Off(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Compaction: next scheduled run at {Next:o}")]
        public static partial void Next(ILogger logger, DateTimeOffset next);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Compaction done: {Days} days rolled up, {Rounds} rounds, {Tables} closed card tables and {Transactions} ledger transactions compacted in {Elapsed}; the books reconcile")]
        public static partial void Done(ILogger logger, int days, long rounds, long tables, long transactions, TimeSpan elapsed);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Compaction done and the books reconcile, but the closed card tables stopped: a batch {Said}: {Why} — its tables: {Tables}")]
        public static partial void CardTablesFailed(ILogger logger, string said, string why, string tables);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Compaction done PARTLY and the books reconcile: the rounds of {Kinds} stopped, run {Run} ended partly, not finished; tried again at the next run — {Why}")]
        public static partial void KindsFailed(ILogger logger, long run, string kinds, string why);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Compaction done, but the books do NOT reconcile after it: {Violations} violations, first: {First}")]
        public static partial void DoneNotClean(ILogger logger, int violations, string first);

        [LoggerMessage(Level = LogLevel.Error, Message = "Compaction refused: {Reason}. {First}")]
        public static partial void Refused(ILogger logger, string reason, string first);

        [LoggerMessage(Level = LogLevel.Error, Message = "Compaction failed; tried again at the next scheduled run")]
        public static partial void Failed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Compaction: the schedule is PAUSED on the page Tác vụ nền: this turn is skipped (a run ordered there still runs)")]
        public static partial void Paused(ILogger logger);

        [LoggerMessage(Level = LogLevel.Error, Message = "Compaction: whether the schedule is paused could not be read: this turn is skipped (closed)")]
        public static partial void PauseUnknown(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Compaction: the schedule could not be said on the page Tác vụ nền; it goes on")]
        public static partial void NotSaid(ILogger logger, Exception exception);
    }
}
