using System.Data;
using System.Net;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games;

namespace Platform.Infrastructure.Backoffice;

/// <summary>One game's switch for the admin list, with the two signals the UI (and the API) gate "open" on.</summary>
/// <param name="TableHosted">Hosted by its tables (game.card_game) — the card games; opening the switch does not serve them.</param>
/// <param name="Driven">Its lease has been taken at least once (epoch &gt;= 1): a host drives it. Epoch never resets, so this is stable.</param>
/// <param name="LastDealerRoundAt">When the newest Dealer round of a Live game was first seen (game.live_round); null for any other game, and for one never seen.</param>
public sealed record GameAdminRow(
    short GameId, bool Open, DateTimeOffset ChangedAt, string ChangedBy, string? Note, bool TableHosted, bool Driven, DateTimeOffset? LastDealerRoundAt = null);

public enum GameSwitchResult
{
    Ok,
    NotFound,
    NotOpenable,
}

/// <summary>The outcome of an open/close. Row is the switch after; Reason is set only for <see cref="GameSwitchResult.NotOpenable"/>.</summary>
public sealed record GameSwitchOutcome(GameSwitchResult Result, GameSwitchRow? Row, bool Changed, string? Reason);

/// <summary>
/// The admin panel's game open/close (P8 Phase 3), connected as backoffice_app. Open and close go through the SAME
/// statement the worker's tooling uses (<see cref="GameSwitchStore.ToggleAsync"/>) — one code path — with an audit row in
/// the same transaction. The RULE the API enforces (not only the SPA): opening a game that is table-hosted or has never
/// had a driver does nothing or worse, so it is REFUSED with no change; closing is always allowed.
/// </summary>
public sealed class GameAdmin(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<GameAdminRow>> ListAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            """
            SELECT s.game_id, s.open, s.changed_at, s.changed_by, s.note,
                   COALESCE(l.epoch, 0) >= 1 OR EXISTS (SELECT 1 FROM game.session_game AS g WHERE g.game_id = s.game_id) AS driven,
                   EXISTS (SELECT 1 FROM game.card_game c WHERE c.game_id = s.game_id) AS table_hosted,
                   d.first_seen_at AS last_dealer_round_at
              FROM game.game_switch AS s
              LEFT JOIN game.lease AS l ON l.game_id = s.game_id
              LEFT JOIN LATERAL (
                  SELECT r.first_seen_at FROM game.live_round AS r WHERE r.game_id = s.game_id ORDER BY r.session_id DESC LIMIT 1) AS d ON true
             ORDER BY s.game_id
            """,
            connection);

        var rows = new List<GameAdminRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new GameAdminRow(
                reader.GetInt16(0),
                reader.GetBoolean(1),
                reader.GetFieldValue<DateTimeOffset>(2),
                reader.GetString(3),
                await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(4),
                TableHosted: reader.GetBoolean(6),
                Driven: reader.GetBoolean(5),
                LastDealerRoundAt: await reader.IsDBNullAsync(7, cancellationToken).ConfigureAwait(false) ? null : reader.GetFieldValue<DateTimeOffset>(7)));
        }

        return rows;
    }

    /// <summary>Opens or closes a game as the admin, audited. Refuses opening a game with no driver (409 at the endpoint).</summary>
    public async Task<GameSwitchOutcome> SetAsync(
        short gameId, bool open, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var by = $"admin:{actorUsername}";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        // The security gate is the API's, not the SPA's: in the same transaction, an OPEN of a game that is table-hosted
        // or has never had a driver (lease epoch 0) is refused with no change. (epoch only ever increments, so this cannot
        // race into a false allow.) CLOSE is always allowed.
        if (open)
        {
            var readiness = await ReadReadinessAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
            if (readiness is null)
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                return new GameSwitchOutcome(GameSwitchResult.NotFound, null, false, null);
            }

            var (tableHosted, driven) = readiness.Value;
            if (tableHosted || !driven)
            {
                var reason = tableHosted ? "table_hosted" : "no_driver";
                await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "game.open.refused", $"game_switch:{gameId}", $"{{\"reason\":\"{reason}\"}}", ip, cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
                return new GameSwitchOutcome(GameSwitchResult.NotOpenable, null, false, reason);
            }
        }

        var toggled = await GameSwitchStore.ToggleAsync(connection, transaction, gameId, open, by, note, cancellationToken).ConfigureAwait(false);
        if (toggled is null)
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return new GameSwitchOutcome(GameSwitchResult.NotFound, null, false, null);
        }

        var (_, after, changed) = toggled.Value;
        if (changed)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, open ? "game.open" : "game.close", $"game_switch:{gameId}",
                $"{{\"open\":{(open ? "true" : "false")}}}", ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new GameSwitchOutcome(GameSwitchResult.Ok, after, changed, null);
    }

    private static async Task<(bool TableHosted, bool Driven)?> ReadReadinessAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT EXISTS (SELECT 1 FROM game.game_switch WHERE game_id = $1),
                   EXISTS (SELECT 1 FROM game.card_game WHERE game_id = $1),
                   COALESCE((SELECT epoch FROM game.lease WHERE game_id = $1), 0) >= 1 OR EXISTS (SELECT 1 FROM game.session_game WHERE game_id = $1)
            """,
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return reader.GetBoolean(0) ? (reader.GetBoolean(1), reader.GetBoolean(2)) : null;
    }
}
