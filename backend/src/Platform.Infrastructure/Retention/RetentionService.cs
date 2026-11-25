using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Core.Time;

namespace Platform.Infrastructure.Retention;

/// <summary>
/// The worker's daily data retention (docs/THIET-KE-VONG-DOI-DU-LIEU.md §6.1): at <see cref="RetentionOptions.ScheduleLocalTime"/> in
/// the business time zone, one <see cref="DataRetention"/> pass. OFF unless <see cref="RetentionOptions.ScheduleEnabled"/>: it then says
/// so once and does nothing. A pass that fails is logged and tried again the next day; the one-shot command <c>data-retention</c> is
/// there for a person meanwhile.
/// </summary>
public sealed partial class RetentionService(
    DataRetention retention,
    IOptions<RetentionOptions> options,
    BusinessCalendar calendar,
    TimeProvider timeProvider,
    ILogger<RetentionService> logger) : BackgroundService
{
    /// <summary>Who the schedule's passes are written as.</summary>
    public const string ScheduleName = "worker-schedule";

    /// <summary>The next start after <paramref name="now"/>: today's <paramref name="at"/> in the business time zone, or tomorrow's.</summary>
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
                var summary = await retention.RunAsync(ScheduleName, dryRun: false, stoppingToken).ConfigureAwait(false);
                if (summary.Verdict == RetentionVerdict.Done)
                {
                    var rows = summary.Families.Sum(f => f.Rows);
                    Log.Done(logger, rows, summary.Elapsed);
                }

                // Busy and Failed are said by the pass itself, table by table.
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Batches committed before the failure stay committed, whole; the next pass goes on from them.
                Log.Failed(logger, ex);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Data retention: the daily schedule is OFF (Retention:ScheduleEnabled); the data-retention command still runs by hand")]
        public static partial void Off(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Data retention: next scheduled pass at {Next:o}")]
        public static partial void Next(ILogger logger, DateTimeOffset next);

        [LoggerMessage(Level = LogLevel.Information, Message = "Data retention done: {Rows} rows past their hold deleted in {Elapsed}")]
        public static partial void Done(ILogger logger, long rows, TimeSpan elapsed);

        [LoggerMessage(Level = LogLevel.Error, Message = "Data retention failed; tried again at the next scheduled pass")]
        public static partial void Failed(ILogger logger, Exception exception);
    }
}
