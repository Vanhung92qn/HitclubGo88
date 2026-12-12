using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Core.Time;
using Platform.Infrastructure.Maintenance;

namespace Platform.Infrastructure.Retention;

/// <summary>
/// The worker's daily data retention (docs/THIET-KE-VONG-DOI-DU-LIEU.md §6.1): at <see cref="RetentionOptions.ScheduleLocalTime"/> in
/// the business time zone, one <see cref="DataRetention"/> pass. OFF unless <see cref="RetentionOptions.ScheduleEnabled"/>: it then says
/// so once and does nothing. A pass that fails is logged and tried again the next day; the page "Tác vụ nền" (V560) runs one now
/// meanwhile, as the one-shot command <c>data-retention</c> does. The schedule is said there (on or off, the next start), and a turn is
/// skipped while the admin paused it there — or while that cannot be read (closed).
/// </summary>
public sealed partial class RetentionService(
    DataRetention retention,
    BackgroundTaskStore tasks,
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

    /// <summary>
    /// Says the schedule on the page "Tác vụ nền" (V560): on or off, at what hour, the next start. Not said, the page shows the last one it
    /// knows: logged, and the schedule goes on.
    /// </summary>
    private async Task SayAsync(bool on, TimeOnly at, DateTimeOffset? next, CancellationToken cancellationToken)
    {
        try
        {
            await tasks.SayScheduleAsync(BackgroundTask.Retention, on, at, next, cancellationToken).ConfigureAwait(false);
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
            if (!await tasks.IsPausedAsync(BackgroundTask.Retention, cancellationToken).ConfigureAwait(false))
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Data retention: the daily schedule is OFF (Retention:ScheduleEnabled); the data-retention command still runs by hand")]
        public static partial void Off(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Data retention: next scheduled pass at {Next:o}")]
        public static partial void Next(ILogger logger, DateTimeOffset next);

        [LoggerMessage(Level = LogLevel.Information, Message = "Data retention done: {Rows} rows past their hold deleted in {Elapsed}")]
        public static partial void Done(ILogger logger, long rows, TimeSpan elapsed);

        [LoggerMessage(Level = LogLevel.Error, Message = "Data retention failed; tried again at the next scheduled pass")]
        public static partial void Failed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Data retention: the schedule is PAUSED on the page Tác vụ nền: this turn is skipped (a run ordered there still runs)")]
        public static partial void Paused(ILogger logger);

        [LoggerMessage(Level = LogLevel.Error, Message = "Data retention: whether the schedule is paused could not be read: this turn is skipped (closed)")]
        public static partial void PauseUnknown(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Data retention: the schedule could not be said on the page Tác vụ nền; it goes on")]
        public static partial void NotSaid(ILogger logger, Exception exception);
    }
}
