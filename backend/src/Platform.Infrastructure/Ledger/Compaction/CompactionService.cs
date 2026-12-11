using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Core.Time;

namespace Platform.Infrastructure.Ledger.Compaction;

/// <summary>
/// The worker's daily compaction (docs/THIET-KE-P7B.md §8): at <see cref="CompactionOptions.ScheduleLocalTime"/> in the
/// business time zone, one <see cref="LedgerCompactor"/> run — the day before rolled up, what is over 30 days compacted.
/// OFF unless <see cref="CompactionOptions.ScheduleEnabled"/>: it then says so once and does nothing. A run that fails is
/// logged and tried again the next day; the one-shot command <c>ledger-compact</c> is there for a person meanwhile.
/// </summary>
public sealed partial class CompactionService(
    LedgerCompactor compactor,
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
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var now = timeProvider.GetUtcNow();
            var next = NextRun(now, calendar, settings.ScheduleLocalTime);
            Log.Next(logger, next);
            try
            {
                await Task.Delay(next - now, timeProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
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
    }
}
