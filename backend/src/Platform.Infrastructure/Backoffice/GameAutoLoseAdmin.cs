using System.Data;
using System.Net;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// The admin panel's "auto thua" toggle (P8), a page of its own apart from set-result (chỉnh cầu): a per-game standing
/// flag in game.result_control, connected as backoffice_app. When on, the game host forces each close onto the
/// least-money result while sign-up is closed (TaiXiuRoundStore.CloseAsync; docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2) — the
/// toggle itself may be set any time, it simply has no effect while sign-up is open. Reading changes nothing; a set
/// upserts the flag and writes an audit.event row in the same transaction.
/// </summary>
public sealed class GameAutoLoseAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>Whether auto-lose is on for a game — false when the game has no row.</summary>
    public async Task<bool> GetAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            "SELECT coalesce((SELECT auto_lose FROM game.result_control WHERE game_id = $1), false)", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>Turns auto-lose on or off for a game (upsert) and audits it. Returns the flag as stored.</summary>
    public async Task<bool> SetAsync(
        short gameId, bool on, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        var by = $"admin:{actorUsername}";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        await using (var upsert = new NpgsqlCommand(
            """
            INSERT INTO game.result_control (game_id, auto_lose, updated_by) VALUES ($1, $2, $3)
            ON CONFLICT (game_id) DO UPDATE SET auto_lose = EXCLUDED.auto_lose, updated_by = EXCLUDED.updated_by, updated_at = now()
            """,
            connection,
            transaction))
        {
            upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = on });
            upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            await upsert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, on ? "game.autolose.on" : "game.autolose.off", $"game:{gameId}",
            null, ip, cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return on;
    }
}
