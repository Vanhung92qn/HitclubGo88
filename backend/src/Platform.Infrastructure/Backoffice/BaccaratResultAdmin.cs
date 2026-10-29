using System.Data;
using System.Globalization;
using System.Net;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// A pending Baccarat admin set-result (chỉnh cầu): a class of coup — who wins (1 Player, 2 Banker, 3 Tie) and whether each
/// hand opens on a pair.
/// </summary>
public sealed record BaccaratResultOverrideRow(short GameId, int Winner, bool PlayerPair, bool BankerPair, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

public enum BaccaratResultSetResult
{
    Ok,
    Disabled,
}

public sealed record BaccaratResultSetOutcome(BaccaratResultSetResult Result, BaccaratResultOverrideRow? Pending);

/// <summary>
/// The admin panel's set-result (chỉnh cầu, P8) for Baccarat, connected as backoffice_app. The game host lays a coup of the
/// pending class at the CLOSE of the next round (BaccaratRoundStore.CloseAsync, with precedence over auto-lose) — searched off
/// fresh shoes, so always one the tableau deals. A SET replaces any pending one; it is refused while public sign-up is open
/// (the lab gate). Clearing cancels a pending one. Every set, refusal and clear writes an audit.event row in the same
/// transaction. Mirrors <see cref="BauCuaResultAdmin"/>.
/// </summary>
public sealed class BaccaratResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    private const string PendingSql =
        "SELECT game_id, winner, player_pair, banker_pair, created_by, created_at, note FROM game.baccarat_result_override WHERE game_id = $1 AND status = 1";

    /// <summary>
    /// The chỉnh cầu page's board (game.baccarat_admin_table, V152): the newest round — its cards only once closed —, its gates and
    /// real bettors, the last settled rounds for the roads, the pending set result; JSON as the function writes it.
    /// </summary>
    public async Task<string> TableAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.baccarat_admin_table($1)::text", connection);
        command.Parameters.Add(Smallint(gameId));
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    public async Task<BaccaratResultOverrideRow?> PendingAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(PendingSql, connection);
        command.Parameters.Add(Smallint(gameId));
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sets (or replaces) the class of coup the game's next close lays. Refused while sign-up is open.</summary>
    public async Task<BaccaratResultSetOutcome> SetAsync(
        short gameId, int winner, bool playerPair, bool bankerPair, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(winner, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(winner, 3);
        var by = $"admin:{actorUsername}";
        var detail = string.Create(
            CultureInfo.InvariantCulture,
            $"\"winner\":{winner},\"playerPair\":{(playerPair ? "true" : "false")},\"bankerPair\":{(bankerPair ? "true" : "false")}");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "baccarat.result.set.refused", $"game:{gameId}",
                $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new BaccaratResultSetOutcome(BaccaratResultSetResult.Disabled, null);
        }

        await CancelPendingAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.baccarat_result_override (game_id, winner, player_pair, banker_pair, created_by, note) VALUES ($1, $2, $3, $4, $5, $6)",
            connection,
            transaction))
        {
            insert.Parameters.Add(Smallint(gameId));
            insert.Parameters.Add(Smallint((short)winner));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = playerPair });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = bankerPair });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "baccarat.result.set", $"game:{gameId}", $"{{{detail}}}", ip, cancellationToken).ConfigureAwait(false);

        BaccaratResultOverrideRow? pending;
        await using (var read = new NpgsqlCommand(PendingSql, connection, transaction))
        {
            read.Parameters.Add(Smallint(gameId));
            pending = await ReadRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new BaccaratResultSetOutcome(BaccaratResultSetResult.Ok, pending);
    }

    public async Task<bool> ClearAsync(short gameId, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        var cancelled = await CancelPendingAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "baccarat.result.clear", $"game:{gameId}", null, ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    private static async Task<int> CancelPendingAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.baccarat_result_override SET status = 3 WHERE game_id = $1 AND status = 1", connection, transaction);
        command.Parameters.Add(Smallint(gameId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<BaccaratResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new BaccaratResultOverrideRow(
            reader.GetInt16(0), reader.GetInt16(1), reader.GetBoolean(2), reader.GetBoolean(3),
            reader.GetString(4), reader.GetFieldValue<DateTimeOffset>(5),
            await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(6));
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };
}
