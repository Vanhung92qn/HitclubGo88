using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Platform.Infrastructure.Outbox;

/// <summary>
/// Writer side of the outbox wake-up. After COMMITTING outbox messages a writer calls <see cref="Signal"/>, which
/// never blocks and never throws; one loop per process turns pending signals into <c>NOTIFY</c> on
/// <see cref="OutboxRelay.Channel"/>, one at a time, each in its own short transaction:
/// <list type="bullet">
/// <item>The money path never waits for, nor holds, a second pooled session. (A posting that sent the NOTIFY itself
///   needed a second session while still holding its first, so postings that filled the pool all stalled for the
///   pool timeout.)</item>
/// <item>A burst of commits costs one notification, not one each: a transaction that issued NOTIFY takes a
///   cluster-wide lock at COMMIT.</item>
/// <item>Every commit is still followed by a notification sent AFTER it: a signal that arrives while one is being
///   sent queues exactly one more.</item>
/// </list>
/// Best effort: the relay also polls, so a lost or failed notification only delays delivery.
/// </summary>
public sealed partial class OutboxWakeUp(NpgsqlDataSource dataSource, ILogger<OutboxWakeUp> logger) : BackgroundService
{
    // A NOTIFY-only transaction still writes a commit record; nothing depends on it surviving a crash.
    private const string NotifySql = "SET LOCAL synchronous_commit = off; SELECT pg_notify('" + OutboxRelay.Channel + "', '')";

    // Capacity 1, DropWrite: while a signal is pending, more signals add nothing — the pending one has not been sent
    // yet, so it will be sent after their commits too.
    private readonly Channel<bool> _pending = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
    });

    /// <summary>Call after the COMMIT of a transaction that inserted outbox messages. Never blocks, never throws.</summary>
    public void Signal() => _pending.Writer.TryWrite(true);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (await _pending.Reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false))
        {
            // Taken BEFORE notifying: a commit that signals from here on queues another notification.
            _pending.Reader.TryRead(out _);
            try
            {
                await NotifyAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                Log.NotifyFailed(logger, ex);
            }
        }
    }

    private async Task NotifyAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var notify = new NpgsqlCommand(NotifySql, connection, transaction))
        {
            await notify.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Could not wake the outbox relay; committed messages wait for its next poll")]
        public static partial void NotifyFailed(ILogger logger, Exception exception);
    }
}
