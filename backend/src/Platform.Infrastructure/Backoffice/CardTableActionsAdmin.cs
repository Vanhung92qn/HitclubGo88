using System.Net;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// A table as the admin's live view reads it: whether it is open, and the round in play there as its host last wrote it (its
/// record so far, every hand of it), with the database's clock of the read — how fresh that record is.
/// </summary>
/// <param name="RoundId">The round in play as the host last wrote it; null when nothing is written (no round plays, or the host has not written yet).</param>
/// <param name="Parameters">That round's parameters, as JSON text (Tiến Lên: whether it is the table's opening round); "{}" when none.</param>
public sealed record CardLiveView(long TableId, bool Open, short? GameId, long? RoundId, DateTimeOffset? WrittenAt, DateTimeOffset At, short? RecordFormat, byte[]? Record, string Parameters);

/// <summary>An order of a round's void, as the worker answered it.</summary>
/// <param name="Status">0 waiting · 1 voided · 2 refused.</param>
/// <param name="GameId">The round's game and table; null once compaction removed the round.</param>
public sealed record CardVoidOrderLine(long RoundId, string AskedBy, string Note, DateTimeOffset AskedAt, short Status, string? Answer, int Tries, DateTimeOffset? AnsweredAt, short? GameId, long? TableId);

/// <summary>What opening or closing a card game did.</summary>
/// <param name="Result">"opened" / "closed" / "unchanged" — or a refusal: "not_a_card_game", "no_host" (no table server serves).</param>
public sealed record CardSwitchOutcome(string Result, GameSwitchRow? Row);

/// <summary>
/// The admin's actions over the card tables (docs/THIET-KE-ADMIN-GAME-BAI.md §7, V211), connected as backoffice_app: a table
/// watched live, a table closed, a round's void ordered, a card game opened or closed. Every action leaves an audit.event
/// row in the same transaction; none moves money here — a close is done by the table's own host (it voids and refunds a round
/// still playing), a void by the worker's operator void.
/// </summary>
public sealed class CardTableActionsAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>The watch of a table asked again now (so its host writes its live record), and what its host wrote last.</summary>
    public async Task<CardLiveView> WatchAsync(long tableId, string actorUsername, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        bool open;
        await using (var watch = new NpgsqlCommand("SELECT game.admin_watch_card_table($1, $2)", connection, transaction))
        {
            watch.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = tableId });
            watch.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = $"admin:{actorUsername}" });
            open = (bool)(await watch.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? false);
        }

        CardLiveView view;
        await using (var read = new NpgsqlCommand(
            """
            SELECT l.round_id, l.written_at, l.record_format, l.record, clock_timestamp(), t.game_id, coalesce(r.parameters::text, '{}')
              FROM (SELECT 1) AS one
              LEFT JOIN game.card_table AS t ON t.id = $1
              LEFT JOIN game.card_table_live AS l ON l.table_id = $1
              LEFT JOIN game.card_round AS r ON r.id = l.round_id
            """,
            connection,
            transaction))
        {
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = tableId });
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            view = new CardLiveView(
                tableId,
                open,
                reader.IsDBNull(5) ? null : reader.GetInt16(5),
                reader.IsDBNull(0) ? null : reader.GetInt64(0),
                reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1),
                reader.GetFieldValue<DateTimeOffset>(4),
                reader.IsDBNull(2) ? null : reader.GetInt16(2),
                reader.IsDBNull(3) ? null : reader.GetFieldValue<byte[]>(3),
                reader.GetString(6));
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return view;
    }

    /// <summary>Asks a table's host to close it: "asking" (this call asked), "asked" (an ask was there), "closed", "none".</summary>
    public async Task<string> CloseTableAsync(long tableId, string? note, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        string result;
        await using (var close = new NpgsqlCommand("SELECT game.admin_close_card_table($1)", connection, transaction))
        {
            close.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = tableId });
            result = (string?)await close.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "none";
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, result == "asking" ? "card.table.close" : "card.table.close.refused", $"card_table:{tableId}",
            JsonSerializer.Serialize(new { result, note }), ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return result;
    }

    /// <summary>Orders the worker's void of a round: "ordered", "waiting" (an order waits already), "settled", "voided", "none".</summary>
    public async Task<string> OrderVoidAsync(long roundId, string note, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(note);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        string result;
        await using (var order = new NpgsqlCommand("SELECT game.admin_order_card_void($1, $2, $3)", connection, transaction))
        {
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = $"admin:{actorUsername}" });
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = note.Trim() });
            result = (string?)await order.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "none";
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, result == "ordered" ? "card.round.void.order" : "card.round.void.order.refused", $"card_round:{roundId}",
            JsonSerializer.Serialize(new { result, note }), ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return result;
    }

    /// <summary>The newest void orders, newest first, with what the worker answered.</summary>
    public async Task<IReadOnlyList<CardVoidOrderLine>> VoidOrdersAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT o.round_id, o.asked_by, o.note, o.asked_at, o.status, o.answer, o.tries, o.answered_at, r.game_id, r.table_id
              FROM game.card_void_order AS o
              LEFT JOIN game.card_round AS r ON r.id = o.round_id
             ORDER BY o.asked_at DESC
             LIMIT 50
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<CardVoidOrderLine>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new CardVoidOrderLine(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetFieldValue<DateTimeOffset>(3),
                reader.GetInt16(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetInt32(6),
                reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7),
                reader.IsDBNull(8) ? null : reader.GetInt16(8),
                reader.IsDBNull(9) ? null : reader.GetInt64(9)));
        }

        return rows;
    }

    /// <summary>
    /// Opens or closes a CARD game's switch (game.game_switch, the statement the worker's game-switch runs): closed, its tables
    /// deal no new round — a round in play plays on. Opening needs a table server that serves (game.card_host state 1, ready).
    /// </summary>
    public async Task<CardSwitchOutcome> SetSwitchAsync(short gameId, bool open, string? note, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        bool cardGame, served;
        await using (var read = new NpgsqlCommand(
            """
            SELECT EXISTS (SELECT 1 FROM game.card_game AS g WHERE g.game_id = $1),
                   EXISTS (SELECT 1 FROM game.card_host AS h WHERE h.state = 1 AND h.ready_at IS NOT NULL)
            """,
            connection,
            transaction))
        {
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            (cardGame, served) = (reader.GetBoolean(0), reader.GetBoolean(1));
        }

        var refusal = !cardGame ? "not_a_card_game" : open && !served ? "no_host" : null;
        if (refusal is not null)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, open ? "card.game.open.refused" : "card.game.close.refused", $"game_switch:{gameId}",
                JsonSerializer.Serialize(new { reason = refusal }), ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new CardSwitchOutcome(refusal, null);
        }

        var toggled = await GameSwitchStore.ToggleAsync(connection, transaction, gameId, open, $"admin:{actorUsername}", note, cancellationToken).ConfigureAwait(false);
        if (toggled is not { } done)
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return new CardSwitchOutcome("not_a_card_game", null);
        }

        if (done.Changed)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, open ? "card.game.open" : "card.game.close", $"game_switch:{gameId}",
                JsonSerializer.Serialize(new { open, note }), ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new CardSwitchOutcome(done.Changed ? (open ? "opened" : "closed") : "unchanged", done.After);
    }
}
