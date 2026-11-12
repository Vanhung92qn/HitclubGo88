using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Games.Live.Chat;

/// <summary>
/// Hourly: deletes the live rooms' lines past their seven days (<see cref="LivestreamChatStore.Kept"/>, V386; the owner, 2026-11-13). ONE
/// process runs it: the worker. Housekeeping only — a page's history is its room's newest lines.
/// </summary>
public sealed partial class LivestreamChatSweep(LivestreamChatStore store, TimeProvider time, ILogger<LivestreamChatSweep> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                var swept = await store.SweepAsync(time.GetUtcNow() - LivestreamChatStore.Kept, stoppingToken).ConfigureAwait(false);
                Log.Swept(logger, swept);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Housekeeping only: reported, and tried again at the next tick.
                Log.SweepFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Live chat housekeeping deleted {Lines} lines past their seven days")]
        public static partial void Swept(ILogger logger, int lines);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live chat housekeeping failed; retrying at the next tick")]
        public static partial void SweepFailed(ILogger logger, Exception exception);
    }
}
