using System.Net;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// Appends one row to the append-only audit.event, shared by the admin services. occurred_at is never passed: it defaults
/// to the server's now() (backoffice_app has no grant to set it), so no entry can be backdated.
/// </summary>
internal static class BackofficeAudit
{
    public static async Task WriteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        long? actorUserId,
        string action,
        string? target,
        string? detailJson,
        IPAddress? ip,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "INSERT INTO audit.event (actor_user_id, action, target, detail, client_ip) VALUES ($1, $2, $3, $4, $5)",
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter { Value = actorUserId.HasValue ? actorUserId.Value : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        command.Parameters.Add(new NpgsqlParameter { Value = action });
        command.Parameters.Add(new NpgsqlParameter { Value = target ?? (object)DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        command.Parameters.Add(new NpgsqlParameter { Value = detailJson ?? (object)DBNull.Value, NpgsqlDbType = NpgsqlDbType.Jsonb });
        command.Parameters.Add(new NpgsqlParameter { Value = ip ?? (object)DBNull.Value, NpgsqlDbType = NpgsqlDbType.Inet });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
