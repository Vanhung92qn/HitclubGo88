using System.Data;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>A pending Bầu Cua admin set-result override (chỉnh cầu): three animals (eid 0..5).</summary>
public sealed record BauCuaResultOverrideRow(short GameId, int Die1, int Die2, int Die3, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

public enum BauCuaResultSetResult
{
    Ok,
    Disabled,
}

public sealed record BauCuaResultSetOutcome(BauCuaResultSetResult Result, BauCuaResultOverrideRow? Pending);

/// <summary>
/// The admin panel's set-result (chỉnh cầu, P8) for Bầu Cua, connected as backoffice_app. The game host applies a pending
/// override at the CLOSE of the next round (BauCuaRoundStore.CloseAsync, with precedence over auto-lose). A SET replaces any
/// pending override; it is refused while public sign-up is open (the lab gate). Clearing cancels a pending override. Every
/// set, refusal and clear writes an audit.event row in the same transaction. Mirrors <see cref="GameResultAdmin"/>.
/// </summary>
public sealed class BauCuaResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>
    /// The board the chỉnh-cầu page shows, as one JSON document built by the read-only V982 gate; its jackpot says whether it runs
    /// (<c>on</c>: JackpotSwitch, the setting the jackpot ask reads), so the page offers no ask the ask would refuse.
    /// </summary>
    public async Task<string> TableAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.baucua_admin_table($1)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        var text = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (text is null || JsonNode.Parse(text) is not JsonObject board)
        {
            return text ?? "null";
        }

        if (board["jackpot"] is JsonObject jackpot)
        {
            jackpot["on"] = JackpotSwitch.Read(configuration, gameId).On;
        }

        return board.ToJsonString();
    }

    /// <summary>The rounds that ended since <paramref name="since"/> — the business day's start —, their money by gate and by player (V982).</summary>
    public async Task<string> DayAsync(short gameId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.baucua_admin_day($1, $2)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since.ToUniversalTime() });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>Round <paramref name="gn"/> as the page opens it (V982): its bettors, its pop, who set it; null when there is none.</summary>
    public async Task<string?> RoundAsync(short gameId, long gn, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.baucua_admin_round($1, $2)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = gn });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    public async Task<BauCuaResultOverrideRow?> PendingAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            "SELECT game_id, die1, die2, die3, created_by, created_at, note FROM game.baucua_result_override WHERE game_id = $1 AND status = 1",
            connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sets (or replaces) the three animals the game's next close is forced to. Refused while sign-up is open.</summary>
    public async Task<BauCuaResultSetOutcome> SetAsync(
        short gameId, int die1, int die2, int die3, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var by = $"admin:{actorUsername}";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "baucua.result.set.refused", $"game:{gameId}",
                $"{{\"die1\":{die1},\"die2\":{die2},\"die3\":{die3},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new BauCuaResultSetOutcome(BauCuaResultSetResult.Disabled, null);
        }

        await CancelPendingAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.baucua_result_override (game_id, die1, die2, die3, created_by, note) VALUES ($1, $2, $3, $4, $5, $6)",
            connection,
            transaction))
        {
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)die1 });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)die2 });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)die3 });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "baucua.result.set", $"game:{gameId}",
            $"{{\"die1\":{die1},\"die2\":{die2},\"die3\":{die3}}}", ip, cancellationToken).ConfigureAwait(false);

        BauCuaResultOverrideRow? pending;
        await using (var read = new NpgsqlCommand(
            "SELECT game_id, die1, die2, die3, created_by, created_at, note FROM game.baucua_result_override WHERE game_id = $1 AND status = 1",
            connection,
            transaction))
        {
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            pending = await ReadRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new BauCuaResultSetOutcome(BauCuaResultSetResult.Ok, pending);
    }

    public async Task<bool> ClearAsync(short gameId, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        var cancelled = await CancelPendingAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "baucua.result.clear", $"game:{gameId}", null, ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    private static async Task<int> CancelPendingAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.baucua_result_override SET status = 3 WHERE game_id = $1 AND status = 1", connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<BauCuaResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new BauCuaResultOverrideRow(
            reader.GetInt16(0), reader.GetInt16(1), reader.GetInt16(2), reader.GetInt16(3),
            reader.GetString(4), reader.GetFieldValue<DateTimeOffset>(5),
            await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(6));
    }
}
