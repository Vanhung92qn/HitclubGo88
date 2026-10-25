using Npgsql;

namespace Platform.Infrastructure.Outbox;

/// <summary>Reads the outbox backlog from the database: how many messages wait, and how old the oldest one is.</summary>
public sealed class OutboxMonitor(NpgsqlDataSource dataSource)
{
    public async Task<OutboxBacklog> ReadBacklogAsync(CancellationToken cancellationToken)
    {
        // Ages are computed by the database clock, the same clock that stamped created_at.
        await using var command = dataSource.CreateCommand(
            """
            SELECT count(*),
                   count(*) FILTER (WHERE m.attempts > 0),
                   coalesce(now() - min(m.created_at), interval '0')
              FROM outbox.message AS m
             WHERE m.processed_at IS NULL
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The outbox backlog query returned no row.");
        }

        return new OutboxBacklog(reader.GetInt64(0), reader.GetInt64(1), reader.GetFieldValue<TimeSpan>(2));
    }
}

/// <param name="PendingCount">Messages not processed yet: due now, or waiting for a retry.</param>
/// <param name="FailingCount">Pending messages whose delivery already failed at least once.</param>
/// <param name="OldestPendingAge">
/// Age of the oldest pending message by the database clock — the relay's lag. Zero when nothing is pending.
/// </param>
public sealed record OutboxBacklog(long PendingCount, long FailingCount, TimeSpan OldestPendingAge);
