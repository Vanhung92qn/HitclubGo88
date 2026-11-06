using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// Every host, every <see cref="BanCaOptions.SweepEvery"/>: the sessions nobody holds any more — a ticket never used, a socket
/// gone past its grace, a host that died — closed, their bullets in flight refunded and their escrow paid back to the main
/// account (docs/THIET-KE-BAN-CA.md §8). Two hosts closing one session meet on its close's key: it pays back once.
/// </summary>
internal sealed partial class BanCaSweeper(
    BanCaSessionStore store,
    DatabaseWork database,
    BanCaOptions options,
    TimeProvider time,
    ILogger<BanCaSweeper> logger) : BackgroundService
{
    /// <summary>Sessions closed in one turn at most: the next turn takes the rest.</summary>
    private const int TurnSize = 50;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(options.SweepEvery, time, stoppingToken).ConfigureAwait(false);
                await TurnAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Nothing is lost: the sessions stay open, held by no one, and the next turn finds them again. A loop that throws
                // would stop the host, every game of it.
                Log.TurnFailed(logger, ex.GetType().Name, DatabaseWork.Describe(ex));
            }
        }
    }

    private async Task TurnAsync(CancellationToken cancellationToken)
    {
        var abandoned = await database.BackgroundAsync(ct => store.ReadAbandonedAsync(TurnSize, ct), cancellationToken).ConfigureAwait(false);
        foreach (var sessionId in abandoned)
        {
            var closed = await database.BackgroundAsync(ct => store.CloseAsync(sessionId, ct), cancellationToken).ConfigureAwait(false);
            if (!closed.ClosedBefore)
            {
                Log.Closed(logger, sessionId, closed.CashedOut, closed.Refunded.Count);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Bắn Cá: session {SessionId}, held by no one, closed — {CashedOut} paid back, {Refunded} bullet(s) refunded")]
        public static partial void Closed(ILogger logger, long sessionId, long cashedOut, int refunded);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Bắn Cá: a sweep of abandoned sessions failed ({Kind}: {Reason}); the next turn tries again")]
        public static partial void TurnFailed(ILogger logger, string kind, string reason);
    }
}
