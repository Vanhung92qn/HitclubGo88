using System.Data;
using System.Net;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// The admin panel's "auto thua" dial (P8), a page of its own apart from set-result (chỉnh cầu): a per-game standing
/// percentage in game.result_control.auto_lose_percent (0–100), connected as backoffice_app. When above zero, the game
/// host forces that share of rounds onto the least-money result while sign-up is closed (TaiXiuRoundStore.CloseAsync;
/// docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2) — 0 off, 100 every round, in between a gentle long-term house lean. The toggle
/// may be set any time; it has no effect while sign-up is open. Reading changes nothing; a set upserts the percentage
/// (and the legacy boolean auto_lose = percent > 0, for the blue/green overlap) and writes an audit.event row in the same
/// transaction.
/// </summary>
public sealed class GameAutoLoseAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>The auto-lose percentage for a game (0 when it has no row).</summary>
    public async Task<int> GetAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            "SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = $1), 0)", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        // coalesce(smallint, 0) comes back as int4 (the literal 0 is int4), so unbox it as int, not short.
        return (int)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>Sets the auto-lose percentage for a game (clamped 0–100, upsert) and audits it. Returns the stored value.</summary>
    public async Task<int> SetAsync(
        short gameId, int percent, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        percent = Math.Clamp(percent, 0, 100);
        var by = $"admin:{actorUsername}";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        await using (var upsert = new NpgsqlCommand(
            """
            INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES ($1, $2, $3, $4)
            ON CONFLICT (game_id) DO UPDATE
               SET auto_lose = EXCLUDED.auto_lose, auto_lose_percent = EXCLUDED.auto_lose_percent,
                   updated_by = EXCLUDED.updated_by, updated_at = now()
            """,
            connection,
            transaction))
        {
            upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = percent > 0 });
            upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)percent });
            upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            await upsert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "game.autolose.set", $"game:{gameId}",
            $"{{\"percent\":{percent}}}", ip, cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return percent;
    }
}
