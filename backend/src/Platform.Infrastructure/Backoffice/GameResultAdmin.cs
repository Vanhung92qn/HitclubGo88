using System.Data;
using System.Net;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>A pending admin set-result override (chỉnh cầu), as the admin panel shows it.</summary>
public sealed record GameResultOverrideRow(short GameId, int Die1, int Die2, int Die3, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

public enum GameResultSetResult
{
    Ok,
    BlockedByRealBettor,
    Disabled,
}

/// <summary>The outcome of a set: Ok with the new pending override, or BlockedByRealBettor with nothing written.</summary>
public sealed record GameResultSetOutcome(GameResultSetResult Result, GameResultOverrideRow? Pending);

/// <summary>
/// The admin panel's set-result (chỉnh cầu, P8 level 2) for Tài Xỉu (gid 100), connected as backoffice_app. A SET is
/// refused — through the narrow SECURITY DEFINER gate <c>game.live_round_has_real_bettor</c>, so the role never reads the
/// bet tables itself — while a real player (kind 1) holds a position on the live round; otherwise it replaces any pending
/// override. The game host applies a pending override when it closes the next round (TaiXiuRoundStore.CloseAsync), behind
/// its own lock-time check. Clearing cancels a pending override. Every set, refusal and clear writes an audit.event row in
/// the same transaction.
/// </summary>
public sealed class GameResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>The pending override for a game, or null.</summary>
    public async Task<GameResultOverrideRow?> PendingAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            """
            SELECT game_id, die1, die2, die3, created_by, created_at, note
              FROM game.taixiu_result_override
             WHERE game_id = $1 AND status = 1
            """,
            connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The live Tài Xỉu table as the admin panel shows it — the current round, per-side totals, bettors, recent history
    /// and the pending override — as one JSON document built by the read-only SECURITY DEFINER gate, so this role reads
    /// the round and bet tables only through it, never directly. Beside it, <c>jackpot</c>: the virtual jackpot's pool and
    /// newest asks (game.taixiu_admin_jackpot, V577) and <c>on</c>, whether it runs — its switch as the game's host reads it
    /// (<see cref="JackpotSwitch"/>): off, the page shows "Tắt" and its pop buttons are locked.
    /// </summary>
    public async Task<string> TableAsync(short gameId, CancellationToken cancellationToken)
    {
        var on = JackpotSwitch.Read(configuration, gameId).On;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            """
            SELECT (game.taixiu_admin_table($1)
                    || jsonb_build_object('jackpot', jsonb_build_object('on', $2) || coalesce(game.taixiu_admin_jackpot($1), '{}'::jsonb)))::text
            """,
            connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = on });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>Sets (or replaces) the dice the game's next close is forced to, unless a real player holds a position now.</summary>
    public async Task<GameResultSetOutcome> SetAsync(
        short gameId, int die1, int die2, int die3, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var by = $"admin:{actorUsername}";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        // The lab gate, fail-closed: set-result runs only while public sign-up is explicitly closed, so a forced road is
        // never set while anybody can sign up and watch.
        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "game.result.set.refused", $"game:{gameId}",
                $"{{\"die1\":{die1},\"die2\":{die2},\"die3\":{die3},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new GameResultSetOutcome(GameResultSetResult.Disabled, null);
        }

        // The command-time real-bettor gate, through the SECURITY DEFINER function so this role never reads the bet tables itself.
        if (await RealBettorPresentAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "game.result.set.refused", $"game:{gameId}",
                $"{{\"die1\":{die1},\"die2\":{die2},\"die3\":{die3},\"reason\":\"real_bettor\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new GameResultSetOutcome(GameResultSetResult.BlockedByRealBettor, null);
        }

        // Replace any pending override (the partial unique index allows only one): cancel then insert, in one transaction.
        await CancelPendingAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.taixiu_result_override (game_id, die1, die2, die3, created_by, note) VALUES ($1, $2, $3, $4, $5, $6)",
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
            connection, transaction, actorUserId, "game.result.set", $"game:{gameId}",
            $"{{\"die1\":{die1},\"die2\":{die2},\"die3\":{die3}}}", ip, cancellationToken).ConfigureAwait(false);

        // The pending row, read in the same transaction before it commits: exactly what was just written.
        GameResultOverrideRow? pending;
        await using (var read = new NpgsqlCommand(
            "SELECT game_id, die1, die2, die3, created_by, created_at, note FROM game.taixiu_result_override WHERE game_id = $1 AND status = 1",
            connection,
            transaction))
        {
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            pending = await ReadRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new GameResultSetOutcome(GameResultSetResult.Ok, pending);
    }

    /// <summary>Cancels a pending override. True when one was cancelled.</summary>
    public async Task<bool> ClearAsync(short gameId, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        var cancelled = await CancelPendingAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "game.result.clear", $"game:{gameId}", null, ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    private static async Task<int> CancelPendingAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.taixiu_result_override SET status = 3 WHERE game_id = $1 AND status = 1", connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> RealBettorPresentAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT game.live_round_has_real_bettor($1)", connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private static async Task<GameResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new GameResultOverrideRow(
            reader.GetInt16(0), reader.GetInt16(1), reader.GetInt16(2), reader.GetInt16(3),
            reader.GetString(4), reader.GetFieldValue<DateTimeOffset>(5),
            await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(6));
    }
}
