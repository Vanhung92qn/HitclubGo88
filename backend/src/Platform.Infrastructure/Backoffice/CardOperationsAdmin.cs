using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Backoffice;

/// <summary>A table server's slot: what the deployment means it to do (0 stopped · 1 serving · 2 retiring), its heartbeat, and its open tables and rounds now.</summary>
/// <param name="HeartbeatAt">Null for a slot that never beat.</param>
public sealed record CardHostLine(
    short Slot, short State, long Epoch, DateTimeOffset? HeartbeatAt, DateTimeOffset? ReadyAt, DateTimeOffset? RetireBy, DateTimeOffset? SuspectAt, long OpenTables, long RoundsInPlay);

/// <summary>A switch of the serving slot (game.card_host_switch).</summary>
public sealed record CardHostSwitchLine(long Id, DateTimeOffset SwitchedAt, short? FromSlot, short ToSlot, long RetireLimitMs, DateTimeOffset? RetireBy, string SwitchedBy, short[] Stopped);

/// <summary>
/// A round that needs a look: quarantined (it waits for an operator), playing under a CLOSED table (in doubt: the worker's
/// resolver ends it within its grace), or playing for long.
/// </summary>
/// <param name="Why">"quarantined" · "in_doubt" · "long".</param>
public sealed record CardStuckRound(long RoundId, short GameId, long TableId, long Stake, short Status, short Dealt, DateTimeOffset HeldAt, DateTimeOffset? QuarantinedAt, short HostSlot, string Why);

/// <summary>A player's table stack that holds chips: at an open seat, or — no seat open — stranded until the worker's cash-out takes it home.</summary>
public sealed record CardStackLine(long PlayerId, string Username, string DisplayName, short Kind, long Balance, long? TableId, short? GameId, DateTimeOffset? SeatedAt, DateTimeOffset? LeftAt);

/// <summary>A buy-in's answer (game.card_buy_in): which sitting, its number, applied or refused (BuyInRefusal), when.</summary>
public sealed record CardBuyInLine(long SeatRowId, int N, bool Applied, short? Refusal, DateTimeOffset AnsweredAt, long PlayerId, string DisplayName, short Kind, long TableId, short GameId, long Stake);

/// <summary>A "báo quây" report: recorded, nothing else (the owner's decision of 2026-10-09). <paramref name="Seated"/>: who sat where then, as JSON.</summary>
public sealed record CardReportLine(long Id, long TableId, short GameId, long? RoundId, long ReporterId, string Reporter, string Seated, DateTimeOffset CreatedAt);

/// <summary>An audited act of the card games' admin pages (audit.event, action "card.*").</summary>
public sealed record CardAuditLine(long Id, DateTimeOffset OccurredAt, string? Actor, string Action, string? Target, string? Detail);

/// <summary>A reconciliation run as the worker kept it (report.reconcile_run, V212). <paramref name="Violations"/>, <paramref name="Notices"/>: JSON arrays.</summary>
public sealed record ReconcileRunLine(long Id, DateTimeOffset RanAt, bool Clean, long Accounts, long Transactions, long Entries, string Violations, string Notices, string? Failed);

/// <summary>Everything the "Vận hành" page shows, from one snapshot.</summary>
public sealed record CardOperations(
    DateTimeOffset At,
    IReadOnlyList<CardHostLine> Hosts,
    IReadOnlyList<CardHostSwitchLine> Switches,
    IReadOnlyList<CardStuckRound> Stuck,
    IReadOnlyList<CardStackLine> Stacks,
    IReadOnlyList<CardBuyInLine> BuyIns,
    IReadOnlyList<CardReportLine> Reports,
    IReadOnlyList<CardAuditLine> Audit,
    IReadOnlyList<ReconcileRunLine> Runs);

/// <summary>
/// The card games' operations page (docs/THIET-KE-ADMIN-GAME-BAI.md §8), connected as backoffice_app and reading only (V210,
/// V212): the table servers and their switches, the rounds that need a look, the table stacks that hold chips, the newest
/// buy-ins, reports and audited acts, and the newest reconciliation runs. One snapshot for all of it.
/// </summary>
public sealed class CardOperationsAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>A round that plays this long is listed as one to look at: a staged round held for a person lasts up to half an hour and some.</summary>
    public static readonly TimeSpan LongRound = TimeSpan.FromMinutes(45);

    public async Task<CardOperations> ReadAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);

        var at = (await ReadAsync(connection, transaction, "SELECT clock_timestamp()", null, reader => reader.GetFieldValue<DateTimeOffset>(0), cancellationToken).ConfigureAwait(false))[0];

        var hosts = await ReadAsync(
            connection, transaction,
            """
            SELECT h.slot, h.state, h.epoch, CASE WHEN h.heartbeat_at = '-infinity' THEN NULL ELSE h.heartbeat_at END, h.ready_at, h.retire_by, h.suspect_at,
                   (SELECT count(*) FROM game.card_table AS t WHERE t.host_slot = h.slot AND t.status = 1),
                   (SELECT count(*) FROM game.card_round AS r WHERE r.host_slot = h.slot AND r.status = 1)
              FROM game.card_host AS h
             ORDER BY h.slot
            """,
            null,
            reader => new CardHostLine(
                reader.GetInt16(0), reader.GetInt16(1), reader.GetInt64(2),
                NullableAt(reader, 3), NullableAt(reader, 4), NullableAt(reader, 5), NullableAt(reader, 6),
                reader.GetInt64(7), reader.GetInt64(8)),
            cancellationToken).ConfigureAwait(false);

        var switches = await ReadAsync(
            connection, transaction,
            """
            SELECT s.id, s.switched_at, s.from_slot, s.to_slot, s.retire_limit_ms, s.retire_by, s.switched_by, s.stopped
              FROM game.card_host_switch AS s
             ORDER BY s.id DESC
             LIMIT 20
            """,
            null,
            reader => new CardHostSwitchLine(
                reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.IsDBNull(2) ? null : reader.GetInt16(2), reader.GetInt16(3),
                reader.GetInt64(4), NullableAt(reader, 5), reader.GetString(6), reader.GetFieldValue<short[]>(7)),
            cancellationToken).ConfigureAwait(false);

        var stuck = await ReadAsync(
            connection, transaction,
            """
            SELECT r.id, r.game_id, r.table_id, r.stake, r.status, r.dealt, r.held_at, r.quarantined_at, r.host_slot,
                   CASE WHEN r.status = 4 THEN 'quarantined' WHEN t.status = 2 THEN 'in_doubt' ELSE 'long' END
              FROM game.card_round AS r
              JOIN game.card_table AS t ON t.id = r.table_id
             WHERE r.status = 4
                OR (r.status = 1 AND (t.status = 2 OR r.held_at < clock_timestamp() - $1))
             ORDER BY r.held_at
             LIMIT 200
            """,
            command => command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = LongRound }),
            reader => new CardStuckRound(
                reader.GetInt64(0), reader.GetInt16(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt16(4), reader.GetInt16(5),
                reader.GetFieldValue<DateTimeOffset>(6), NullableAt(reader, 7), reader.GetInt16(8), reader.GetString(9)),
            cancellationToken).ConfigureAwait(false);

        // A player's table stack is ledger.account kind 3 (AccountKind.PlayerTableStack), owned by the player.
        var stacks = await ReadAsync(
            connection, transaction,
            """
            SELECT a.owner_id, p.username, p.display_name, p.kind, a.balance, s.table_id, t.game_id, s.seated_at, s.left_at
              FROM ledger.account AS a
              JOIN identity.player AS p ON p.id = a.owner_id
              LEFT JOIN LATERAL (SELECT cs.table_id, cs.seated_at, cs.left_at
                                   FROM game.card_seat AS cs
                                  WHERE cs.player_id = a.owner_id
                                  ORDER BY cs.seated_at DESC
                                  LIMIT 1) AS s ON true
              LEFT JOIN game.card_table AS t ON t.id = s.table_id
             WHERE a.kind = 3 AND a.balance <> 0
             ORDER BY (s.left_at IS NULL), a.balance DESC
             LIMIT 200
            """,
            null,
            reader => new CardStackLine(
                reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetInt16(3), reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetInt64(5), reader.IsDBNull(6) ? null : reader.GetInt16(6), NullableAt(reader, 7), NullableAt(reader, 8)),
            cancellationToken).ConfigureAwait(false);

        var buyIns = await ReadAsync(
            connection, transaction,
            """
            SELECT b.seat_row_id, b.n, b.applied, b.refusal, b.answered_at, p.id, p.display_name, p.kind, t.id, t.game_id, t.stake
              FROM game.card_buy_in AS b
              JOIN game.card_seat AS s ON s.id = b.seat_row_id
              JOIN game.card_table AS t ON t.id = s.table_id
              JOIN identity.player AS p ON p.id = s.player_id
             ORDER BY b.answered_at DESC
             LIMIT 100
            """,
            null,
            reader => new CardBuyInLine(
                reader.GetInt64(0), reader.GetInt32(1), reader.GetBoolean(2), reader.IsDBNull(3) ? null : reader.GetInt16(3), reader.GetFieldValue<DateTimeOffset>(4),
                reader.GetInt64(5), reader.GetString(6), reader.GetInt16(7), reader.GetInt64(8), reader.GetInt16(9), reader.GetInt64(10)),
            cancellationToken).ConfigureAwait(false);

        var reports = await ReadAsync(
            connection, transaction,
            """
            SELECT c.id, c.table_id, t.game_id, c.round_id, c.reporter_id, p.display_name, c.seated::text, c.created_at
              FROM game.card_report AS c
              JOIN game.card_table AS t ON t.id = c.table_id
              JOIN identity.player AS p ON p.id = c.reporter_id
             ORDER BY c.id DESC
             LIMIT 50
            """,
            null,
            reader => new CardReportLine(
                reader.GetInt64(0), reader.GetInt64(1), reader.GetInt16(2), reader.IsDBNull(3) ? null : reader.GetInt64(3), reader.GetInt64(4),
                reader.GetString(5), reader.GetString(6), reader.GetFieldValue<DateTimeOffset>(7)),
            cancellationToken).ConfigureAwait(false);

        var audit = await ReadAsync(
            connection, transaction,
            """
            SELECT e.id, e.occurred_at, u.username, e.action, e.target, e.detail::text
              FROM audit.event AS e
              LEFT JOIN backoffice.admin_user AS u ON u.id = e.actor_user_id
             WHERE e.action LIKE 'card.%'
             ORDER BY e.id DESC
             LIMIT 50
            """,
            null,
            reader => new CardAuditLine(
                reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5)),
            cancellationToken).ConfigureAwait(false);

        var runs = await ReadAsync(
            connection, transaction,
            """
            SELECT r.id, r.ran_at, r.clean, r.accounts, r.transactions, r.entries, r.violations::text, r.notices::text, r.failed
              FROM report.reconcile_run AS r
             ORDER BY r.id DESC
             LIMIT 12
            """,
            null,
            reader => new ReconcileRunLine(
                reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetBoolean(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5),
                reader.GetString(6), reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetString(8)),
            cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new CardOperations(at, hosts, switches, stuck, stacks, buyIns, reports, audit, runs);
    }

    private static DateTimeOffset? NullableAt(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

    private static async Task<List<T>> ReadAsync<T>(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        Action<NpgsqlCommand>? parameters,
        Func<NpgsqlDataReader, T> row,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        parameters?.Invoke(command);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(row(reader));
        }

        return rows;
    }
}
