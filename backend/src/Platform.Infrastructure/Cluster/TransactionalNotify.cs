using Npgsql;
using NpgsqlTypes;
using Platform.Core.Cluster;

namespace Platform.Infrastructure.Cluster;

/// <summary>
/// Bus events sent INSIDE the caller's transaction: <c>pg_notify</c> on its connection, on the channel and in the payloads of
/// <see cref="PostgresClusterBus"/>. PostgreSQL holds a NOTIFY until the commit and drops it with a rollback, so the event
/// exists exactly when the change it tells of does — no gap between a commit and a publish, no event of a change that never
/// committed (docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4). Never inside a money transaction: a NOTIFY takes a cluster-wide lock at
/// COMMIT (the bus sends its own in transactions of their own for that reason). Not counted in the bus's metrics: they count
/// what the bus itself sends.
/// </summary>
internal static class TransactionalNotify
{
    public static async Task SendAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, IReadOnlyList<ClusterEvent> events, CancellationToken cancellationToken)
    {
        foreach (var payload in ClusterEventCodec.Pack(events))
        {
            await using var notify = new NpgsqlCommand("SELECT pg_notify($1, $2)", connection, transaction);
            notify.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = PostgresClusterBus.Channel });
            notify.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = payload.Text });
            await notify.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
