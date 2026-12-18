using System.Data;
using System.Net;
using Games.XocDia;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>A pending Xóc Đĩa admin set-cầu override: four coins (0 red / 1 white), for a (game, room).</summary>
public sealed record XocDiaResultOverrideRow(short GameId, short Room, int Coin1, int Coin2, int Coin3, int Coin4, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

public enum XocDiaResultSetResult
{
    Ok,
    Disabled,
}

public sealed record XocDiaResultSetOutcome(XocDiaResultSetResult Result, XocDiaResultOverrideRow? Pending);

/// <summary>
/// The admin panel's set-cầu (chỉnh cầu, P8) for Xóc Đĩa, connected as backoffice_app, per (game, ROOM). The game host
/// applies a pending override at the CLOSE of the room's next round (XocDiaRoundStore close, with precedence over
/// auto-thua). A SET replaces any pending override for that room; it is refused while public sign-up is open (the lab
/// gate). Clearing cancels a pending override. Every set, refusal and clear writes an audit.event row in the same
/// transaction. Mirrors <see cref="BauCuaResultAdmin"/>, keyed by room and carrying four coins.
/// </summary>
public sealed class XocDiaResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>
    /// The highest room of <paramref name="gameId"/> the page steers: 2009's ten, its six tables then its house rooms Long, Hổ, Sư, Phụng
    /// (V800; docs/cong/go88/HOP-DONG-XOC-DIA.md §2.1); any other game's 0 to 5, as the set-cầu's CHECK keeps them (ck_xro_room).
    /// </summary>
    public static short MostRoomOf(int gameId) => gameId == XocDiaVariants.SevenGatesGameId ? (short)9 : (short)5;

    /// <summary>The live Xóc Đĩa board for a room, as one JSON document built by the read-only V092 gate.</summary>
    public async Task<string> TableAsync(short gameId, short room, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.xocdia_admin_table($1, $2)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = room });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    public async Task<XocDiaResultOverrideRow?> PendingAsync(short gameId, short room, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            "SELECT game_id, room, coin1, coin2, coin3, coin4, created_by, created_at, note FROM game.xocdia_result_override WHERE game_id = $1 AND room = $2 AND status = 1",
            connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = room });
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sets (or replaces) the four coins the room's next close is forced to. Refused while sign-up is open.</summary>
    public async Task<XocDiaResultSetOutcome> SetAsync(
        short gameId, short room, int coin1, int coin2, int coin3, int coin4, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var by = $"admin:{actorUsername}";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "xocdia.result.set.refused", $"game:{gameId}:room:{room}",
                $"{{\"room\":{room},\"coins\":[{coin1},{coin2},{coin3},{coin4}],\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new XocDiaResultSetOutcome(XocDiaResultSetResult.Disabled, null);
        }

        await CancelPendingAsync(connection, transaction, gameId, room, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.xocdia_result_override (game_id, room, coin1, coin2, coin3, coin4, created_by, note) VALUES ($1, $2, $3, $4, $5, $6, $7, $8)",
            connection,
            transaction))
        {
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = room });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)coin1 });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)coin2 });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)coin3 });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)coin4 });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "xocdia.result.set", $"game:{gameId}:room:{room}",
            $"{{\"room\":{room},\"coins\":[{coin1},{coin2},{coin3},{coin4}]}}", ip, cancellationToken).ConfigureAwait(false);

        XocDiaResultOverrideRow? pending;
        await using (var read = new NpgsqlCommand(
            "SELECT game_id, room, coin1, coin2, coin3, coin4, created_by, created_at, note FROM game.xocdia_result_override WHERE game_id = $1 AND room = $2 AND status = 1",
            connection,
            transaction))
        {
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = room });
            pending = await ReadRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new XocDiaResultSetOutcome(XocDiaResultSetResult.Ok, pending);
    }

    public async Task<bool> ClearAsync(short gameId, short room, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        var cancelled = await CancelPendingAsync(connection, transaction, gameId, room, cancellationToken).ConfigureAwait(false);
        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "xocdia.result.clear", $"game:{gameId}:room:{room}", null, ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    private static async Task<int> CancelPendingAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, short room, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.xocdia_result_override SET status = 3 WHERE game_id = $1 AND room = $2 AND status = 1", connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = room });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<XocDiaResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new XocDiaResultOverrideRow(
            reader.GetInt16(0), reader.GetInt16(1), reader.GetInt16(2), reader.GetInt16(3), reader.GetInt16(4), reader.GetInt16(5),
            reader.GetString(6), reader.GetFieldValue<DateTimeOffset>(7),
            await reader.IsDBNullAsync(8, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(8));
    }
}
