using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Performance;

/// <summary>
/// Listens on a channel of the benchmark database, as the outbox relay does in a host, and counts what arrives: the
/// NOTIFY rate a measurement ran with — none at all when the wake-up loop is off (risk P4-R2).
/// </summary>
internal sealed class NotificationCounter : IAsyncDisposable
{
    private readonly NpgsqlConnection _connection;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _waiting;
    private long _count;

    private NotificationCounter(NpgsqlConnection connection)
    {
        _connection = connection;
        _connection.Notification += (_, _) => Interlocked.Increment(ref _count);
        _waiting = WaitAsync();
    }

    public long Count => Interlocked.Read(ref _count);

    public static async Task<NotificationCounter> ListenAsync(TestDatabase db, string channel, CancellationToken cancellationToken)
    {
        var connection = await db.Admin.OpenConnectionAsync(cancellationToken);
        await using (var listen = new NpgsqlCommand($"LISTEN {channel}", connection))
        {
            await listen.ExecuteNonQueryAsync(cancellationToken);
        }

        return new NotificationCounter(connection);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _waiting;
        await _connection.DisposeAsync();
        _stop.Dispose();
    }

    private async Task WaitAsync()
    {
        try
        {
            while (true)
            {
                await _connection.WaitAsync(_stop.Token);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            // Disposed.
        }
    }
}
