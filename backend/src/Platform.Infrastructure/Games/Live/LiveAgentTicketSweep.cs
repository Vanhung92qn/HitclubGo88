using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// Hourly: deletes the C5 live pages' agent tickets past their time (<see cref="LiveAgentTickets"/>, V359) — a page load issues one,
/// and a ticket lives 12 hours at most. A ticket of a login deleted by the identity housekeeping goes with it (ON DELETE CASCADE).
/// ONE process runs it: the worker, whatever <c>Live:Enabled</c> is — the Api issues tickets either way.
/// </summary>
public sealed partial class LiveAgentTicketSweep(LiveAgentTickets tickets, TimeProvider time, ILogger<LiveAgentTicketSweep> logger)
    : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                var swept = await tickets.SweepExpiredAsync(stoppingToken).ConfigureAwait(false);
                Log.Swept(logger, swept);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Housekeeping only (an expired ticket stands for nobody): reported, and tried again at the next tick.
                Log.SweepFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Live agent ticket housekeeping deleted {Tickets} expired tickets")]
        public static partial void Swept(ILogger logger, int tickets);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live agent ticket housekeeping failed; retrying at the next tick")]
        public static partial void SweepFailed(ILogger logger, Exception exception);
    }
}
