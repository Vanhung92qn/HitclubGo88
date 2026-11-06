using System.Collections.Immutable;
using System.Data;
using Games.Poker;
using Games.Poker.Aof;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;

namespace Platform.Infrastructure.Games.Poker;

/// <summary>
/// The Poker family's cc30 tables, sittings and hands in the database — the hand IS its rows (docs/THIET-KE-POKER-AOF.md §5–7). Any
/// host takes a player's command and one host drives the clock; both write the same way: the accounts locked first, by id ascending
/// (the ledger), then the table's row, then the hand read and moved by conditional UPDATEs checked to touch one row (CLAUDE.md rules
/// 11, 18), the rules (<see cref="AofHand"/>, <see cref="AofSettlement"/>) asked on what was read under those locks, and everything
/// one transaction. Every change a narrator must tell moves the table's <c>seq</c> in that transaction: no frame can say what did not
/// commit (rule 19). The table's row is where a table's commands queue: a money command of a seat and the deal of its table cannot
/// cross — whichever locks it second sees what the first did.
/// </summary>
/// <param name="gameId">The version whose tables these are: the client's gid (426 for AOF). The family's tables carry it.</param>
public sealed partial class PokerTableStore(NpgsqlDataSource dataSource, PostgresLedger ledger, short gameId)
{
    /// <summary>The lease's statements and the short reads: one row by its key.</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>A sitting not refreshed for this long, and in no live hand, ends: its socket and its host are gone (THIET-KE §4.3).</summary>
    public static readonly TimeSpan SeatKept = TimeSpan.FromSeconds(60);

    /// <summary>A sitting out this long ends: its stack goes back and the player is told (Q8, the client's <c>0019</c>).</summary>
    public static readonly TimeSpan SittingOutKept = TimeSpan.FromMinutes(3);

    /// <summary>An empty table, beyond the first of its group, closes after this long.</summary>
    public static readonly TimeSpan EmptyTableKept = TimeSpan.FromMinutes(5);

    /// <summary>The rules' version stored with a hand.</summary>
    public const short RulesVersion = 1;

    /// <summary>The version whose tables these are: the client's gid.</summary>
    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    /// <summary>A command on the transaction at hand: the ledger's, or a plain one for what moves no money.</summary>
    private delegate NpgsqlCommand Sql(string text);

    private const string TableColumns =
        "t.id, t.game_id, t.level, t.capacity, l.small_blind, l.big_blind, l.min_amount, l.rake_bp, t.status, t.seq, t.dealt, t.button";

    // The player's table stack is read with the sitting: one account per player (a player sits at one table of the family at a time).
    private static readonly string SeatColumns =
        $"""
        s.id, s.table_id, s.seat_no, s.player_id, s.machine, s.sat_at, s.bought_in, s.last_seen_at, s.sitting_out_since, s.leave_after_hand,
        s.auto_cash_out, s.left_at, s.left_why,
        coalesce((SELECT a.balance FROM ledger.account AS a WHERE a.kind = {(short)AccountKind.PokerSeatStack} AND a.owner_id = s.player_id AND a.asset = 1), 0)
        """;

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The lease, when it has run out, is this host's already, or was offered.</summary>
    public async Task<PokerLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        await using var command = dataSource.CreateCommand(
            """
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.lease AS l
               SET holder_host = $2, holder_id = $3, epoch = l.epoch + 1,
                   acquired_at = CASE WHEN l.holder_id = $3 THEN l.acquired_at ELSE clock.at END,
                   expires_at = clock.at + $4 * interval '1 millisecond', offered = false
              FROM clock
             WHERE l.game_id = $1 AND (l.expires_at <= clock.at OR l.holder_host = $2 OR l.offered)
            RETURNING l.epoch
            """);
        command.CommandTimeout = (int)QuickStatement.TotalSeconds;
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Text(host));
        command.Parameters.Add(Uuid(holderId));
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long epoch
            ? new PokerLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(PokerLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            "UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2");
        command.CommandTimeout = (int)QuickStatement.TotalSeconds;
        AddLease(command, lease);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(PokerLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            "UPDATE game.lease AS l SET offered = true WHERE l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2 AND l.expires_at > clock_timestamp()");
        command.CommandTimeout = (int)QuickStatement.TotalSeconds;
        AddLease(command, lease);
        command.Parameters.Add(Smallint(GameId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Levels and tables
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The game's levels, by level then size: the lobby's groups.</summary>
    public Task<ImmutableArray<PokerLevelRow>> ReadLevelsAsync(CancellationToken cancellationToken) =>
        PlainAsync<ImmutableArray<PokerLevelRow>>(
            async (sql, token) =>
            {
                await using var read = sql(
                    "SELECT game_id, level, capacity, small_blind, big_blind, min_amount, rake_bp FROM game.poker_level WHERE game_id = $1 ORDER BY level, capacity");
                read.Parameters.Add(Smallint(GameId));
                var levels = ImmutableArray.CreateBuilder<PokerLevelRow>();
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    levels.Add(new PokerLevelRow(reader.GetInt16(0), reader.GetInt16(1), reader.GetInt16(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5), reader.GetInt16(6)));
                }

                return levels.ToImmutable();
            },
            cancellationToken);

    /// <summary>How many people sit at each group's open tables, bought in: the lobby's <c>totalPlayers</c>.</summary>
    public Task<ImmutableDictionary<(short Level, short Capacity), int>> ReadSeatedByGroupAsync(CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                await using var read = sql(
                    """
                    SELECT t.level, t.capacity, count(s.id)
                      FROM game.poker_table AS t
                      JOIN game.poker_seat AS s ON s.table_id = t.id AND s.left_at IS NULL AND s.bought_in
                     WHERE t.game_id = $1 AND t.status = 1
                     GROUP BY t.level, t.capacity
                    """);
                read.Parameters.Add(Smallint(GameId));
                var seated = ImmutableDictionary.CreateBuilder<(short, short), int>();
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    seated[(reader.GetInt16(0), reader.GetInt16(1))] = (int)reader.GetInt64(2);
                }

                return seated.ToImmutable();
            },
            cancellationToken);

    /// <summary>
    /// The table of a group a newcomer goes to (THIET-KE §4.3): an open one with a free place, the fullest first, the oldest of equals;
    /// none — a new table of the group. Not locked: two newcomers at once may open two tables (the driver closes an empty one that is not
    /// needed), or meet at one last place (the second is told <see cref="PokerRefusal.Full"/> and asks again). <paramref name="withoutPeople"/>:
    /// only a table where no person sits and two places at least are free (a bot that waits for a person, THIET-KE §10).
    /// </summary>
    public Task<long?> TableForAsync(short level, short capacity, CancellationToken cancellationToken) =>
        TableForAsync(level, capacity, withoutPeople: false, cancellationToken);

    /// <inheritdoc cref="TableForAsync(short, short, CancellationToken)"/>
    public Task<long?> TableForAsync(short level, short capacity, bool withoutPeople, CancellationToken cancellationToken) =>
        PlainAsync<long?>(
            async (sql, token) =>
            {
                await using (var group = sql("SELECT 1 FROM game.poker_level WHERE game_id = $1 AND level = $2 AND capacity = $3"))
                {
                    group.Parameters.Add(Smallint(GameId));
                    group.Parameters.Add(Smallint(level));
                    group.Parameters.Add(Smallint(capacity));
                    if (await group.ExecuteScalarAsync(token).ConfigureAwait(false) is null)
                    {
                        return null;
                    }
                }

                await using (var free = sql(
                    """
                    SELECT t.id
                      FROM game.poker_table AS t
                      LEFT JOIN game.poker_seat AS s ON s.table_id = t.id AND s.left_at IS NULL
                     WHERE t.game_id = $1 AND t.level = $2 AND t.capacity = $3 AND t.status = 1
                     GROUP BY t.id, t.capacity
                    HAVING count(s.id) < t.capacity AND (NOT $4 OR (count(s.id) FILTER (WHERE NOT s.machine) = 0 AND count(s.id) <= t.capacity - 2))
                     ORDER BY count(s.id) DESC, t.id
                     LIMIT 1
                    """))
                {
                    free.Parameters.Add(Smallint(GameId));
                    free.Parameters.Add(Smallint(level));
                    free.Parameters.Add(Smallint(capacity));
                    free.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = withoutPeople });
                    if (await free.ExecuteScalarAsync(token).ConfigureAwait(false) is long found)
                    {
                        return found;
                    }
                }

                await using var open = sql("INSERT INTO game.poker_table (game_id, level, capacity) VALUES ($1, $2, $3) RETURNING id");
                open.Parameters.Add(Smallint(GameId));
                open.Parameters.Add(Smallint(level));
                open.Parameters.Add(Smallint(capacity));
                return (long)(await open.ExecuteScalarAsync(token).ConfigureAwait(false))!;
            },
            cancellationToken);

    /// <summary>The table, with its level; null when it is not one of this game's.</summary>
    public Task<PokerTableRow?> ReadTableAsync(long tableId, CancellationToken cancellationToken) =>
        PlainAsync(async (sql, token) => (await ReadTablesAsync(sql, [tableId], locked: false, token).ConfigureAwait(false)).GetValueOrDefault(tableId), cancellationToken);

    // ---------------------------------------------------------------------------------------------------------------------
    // Sittings
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The player's open sitting at the family's tables, if any.</summary>
    public Task<PokerSeatRow?> ReadSittingAsync(long playerId, CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                await using var read = sql($"SELECT {SeatColumns} FROM game.poker_seat AS s WHERE s.player_id = $1 AND s.left_at IS NULL");
                read.Parameters.Add(Bigint(playerId));
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                return await reader.ReadAsync(token).ConfigureAwait(false) ? ReadSeat(reader) : null;
            },
            cancellationToken);

    /// <summary>The open sittings of a table, by place.</summary>
    public Task<ImmutableArray<PokerSeatRow>> ReadSeatsAsync(long tableId, CancellationToken cancellationToken) =>
        PlainAsync((sql, token) => ReadOpenSeatsAsync(sql, tableId, token), cancellationToken);

    /// <summary>Sittings watched by a socket of this host: still there.</summary>
    public Task TouchAsync(IReadOnlyCollection<long> players, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(players);
        return players.Count == 0
            ? Task.CompletedTask
            : PlainAsync(
                async (sql, token) =>
                {
                    await using var touch = sql("UPDATE game.poker_seat SET last_seen_at = clock_timestamp() WHERE player_id = ANY ($1) AND left_at IS NULL");
                    touch.Parameters.Add(Bigints(players));
                    return await touch.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                },
                cancellationToken);
    }

    /// <summary>"Quay lại": a sitting out comes back — dealt in from the next hand.</summary>
    public Task<PokerAnswer> ReturnSeatAsync(long playerId, CancellationToken cancellationToken) =>
        SeatChangeAsync(playerId, "sitting_out_since = NULL", "sitting_out_since IS NOT NULL", cancellationToken);

    /// <summary>The seat sits out: not dealt in from the next hand.</summary>
    public Task<PokerAnswer> SitOutAsync(long playerId, CancellationToken cancellationToken) =>
        SeatChangeAsync(playerId, "sitting_out_since = clock_timestamp()", "sitting_out_since IS NULL", cancellationToken);

    /// <summary>"Tự động rút khi tiền lớn hơn": registered at an amount (8 to 16 big blinds, the client's slider), or cleared (null).</summary>
    public Task<PokerAnswer> SetAutoCashOutAsync(long playerId, long? amount, CancellationToken cancellationToken)
    {
        if (amount is < 1)
        {
            return Task.FromResult(PokerAnswer.Refused(PokerRefusal.BadRequest));
        }

        return CommandAsync(
            async (sql, token) =>
            {
                var seat = await LockSittingAsync(sql, playerId, token).ConfigureAwait(false);
                if (amount is { } wanted && (wanted < seat.Table.Level.MinAmount || wanted > 2 * seat.Table.Level.MinAmount))
                {
                    return PokerAnswer.Refused(PokerRefusal.BadRequest);
                }

                await using var write = sql("UPDATE game.poker_seat SET auto_cash_out = $2 WHERE id = $1");
                write.Parameters.Add(Bigint(seat.Seat.Id));
                write.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = amount is { } value ? value : DBNull.Value });
                await write.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                await BumpAsync(sql, seat.Table.Id, token).ConfigureAwait(false);
                return PokerAnswer.Done;
            },
            cancellationToken);
    }

    /// <summary>The seat asks to leave once its live hand is settled (the client's "đăng ký rời"): the driver ends it then.</summary>
    public Task<PokerAnswer> LeaveAfterHandAsync(long playerId, bool leave, CancellationToken cancellationToken) =>
        SeatChangeAsync(playerId, $"leave_after_hand = {(leave ? "true" : "false")}", "true", cancellationToken);

    private Task<PokerAnswer> SeatChangeAsync(long playerId, string set, string when, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                var seat = await LockSittingAsync(sql, playerId, token).ConfigureAwait(false);
                await using var write = sql($"UPDATE game.poker_seat SET {set} WHERE id = $1 AND left_at IS NULL AND {when}");
                write.Parameters.Add(Bigint(seat.Seat.Id));
                if (await write.ExecuteNonQueryAsync(token).ConfigureAwait(false) == 1)
                {
                    await BumpAsync(sql, seat.Table.Id, token).ConfigureAwait(false);
                }

                return PokerAnswer.Done;
            },
            cancellationToken);

    /// <summary>The player's sitting and its table, the table locked; none ⇒ <see cref="PokerRefusal.BadRequest"/>.</summary>
    private async Task<(PokerTableRow Table, PokerSeatRow Seat)> LockSittingAsync(Sql sql, long playerId, CancellationToken cancellationToken)
    {
        long? tableId;
        await using (var find = sql("SELECT table_id FROM game.poker_seat WHERE player_id = $1 AND left_at IS NULL AND game_id = $2"))
        {
            find.Parameters.Add(Bigint(playerId));
            find.Parameters.Add(Smallint(GameId));
            tableId = await find.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
        }

        if (tableId is not { } id)
        {
            throw new RefusedException(PokerRefusal.BadRequest);
        }

        var table = await LockTableAsync(sql, id, cancellationToken).ConfigureAwait(false) ?? throw new RefusedException(PokerRefusal.BadRequest);
        var seat = (await ReadOpenSeatsAsync(sql, id, cancellationToken).ConfigureAwait(false)).FirstOrDefault(s => s.PlayerId == playerId)
            ?? throw new RefusedException(PokerRefusal.BadRequest);
        return (table, seat);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Shared reads and writes
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The table's row locked (every command of a table queues there) and read with its level; null: not one of this game's.</summary>
    private async Task<PokerTableRow?> LockTableAsync(Sql sql, long tableId, CancellationToken cancellationToken) =>
        (await ReadTablesAsync(sql, [tableId], locked: true, cancellationToken).ConfigureAwait(false)).GetValueOrDefault(tableId);

    private async Task<Dictionary<long, PokerTableRow>> ReadTablesAsync(Sql sql, IReadOnlyCollection<long> tableIds, bool locked, CancellationToken cancellationToken)
    {
        await using var command = sql(
            $"""
            SELECT {TableColumns}
              FROM game.poker_table AS t
              JOIN game.poker_level AS l ON l.game_id = t.game_id AND l.level = t.level AND l.capacity = t.capacity
             WHERE t.id = ANY ($1) AND t.game_id = $2
             ORDER BY t.id
            {(locked ? "FOR UPDATE OF t" : string.Empty)}
            """);
        command.Parameters.Add(Bigints(tableIds));
        command.Parameters.Add(Smallint(GameId));
        var tables = new Dictionary<long, PokerTableRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var level = new PokerLevelRow(reader.GetInt16(1), reader.GetInt16(2), reader.GetInt16(3), reader.GetInt64(4), reader.GetInt64(5), reader.GetInt64(6), reader.GetInt16(7));
            tables[reader.GetInt64(0)] = new PokerTableRow(
                reader.GetInt64(0), level, reader.GetInt16(8) == 1, reader.GetInt64(9), reader.GetInt64(10), reader.IsDBNull(11) ? null : reader.GetInt16(11));
        }

        return tables;
    }

    private static async Task<ImmutableArray<PokerSeatRow>> ReadOpenSeatsAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        await using var read = sql($"SELECT {SeatColumns} FROM game.poker_seat AS s WHERE s.table_id = $1 AND s.left_at IS NULL ORDER BY s.seat_no");
        read.Parameters.Add(Bigint(tableId));
        var seats = ImmutableArray.CreateBuilder<PokerSeatRow>();
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            seats.Add(ReadSeat(reader));
        }

        return seats.ToImmutable();
    }

    private static PokerSeatRow ReadSeat(NpgsqlDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetInt64(1),
        reader.GetInt16(2),
        reader.GetInt64(3),
        reader.GetBoolean(4),
        reader.GetFieldValue<DateTimeOffset>(5),
        reader.GetBoolean(6),
        reader.GetFieldValue<DateTimeOffset>(7),
        AtOrNull(reader, 8),
        reader.GetBoolean(9),
        reader.IsDBNull(10) ? null : reader.GetInt64(10),
        AtOrNull(reader, 11),
        reader.IsDBNull(12) ? null : (PokerLeft)reader.GetInt16(12),
        reader.GetInt64(13));

    /// <summary>Whether the sitting is dealt into a hand of its table that is not settled yet.</summary>
    private static async Task<bool> InLiveHandAsync(Sql sql, long seatId, CancellationToken cancellationToken)
    {
        await using var command = sql(
            "SELECT EXISTS (SELECT 1 FROM game.poker_hand_seat AS hs JOIN game.poker_hand AS h ON h.id = hs.hand_id WHERE hs.seat_id = $1 AND h.status IN (1, 2))");
        command.Parameters.Add(Bigint(seatId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>What the narrators must tell moved: the table's counter, in this transaction.</summary>
    private static async Task BumpAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        await using var command = sql("UPDATE game.poker_table SET seq = seq + 1 WHERE id = $1");
        command.Parameters.Add(Bigint(tableId));
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Poker table {tableId} is gone.");
        }
    }

    private async Task<bool> SwitchOpenAsync(Sql sql, CancellationToken cancellationToken)
    {
        await using var command = sql($"SELECT {GameSwitchStore.IsOpen("$1")}");
        command.Parameters.Add(Smallint(GameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>The lease holds, read by this store's game in the statement; parameters $1 holder and $2 epoch.</summary>
    private string HeldBy() =>
        $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {GameId} AND held.holder_id = $1 AND held.epoch = $2 AND held.expires_at > clock_timestamp())
        """;

    private async Task<bool> LeaseHeldAsync(Sql sql, PokerLease lease, CancellationToken cancellationToken)
    {
        await using var command = sql($"SELECT {HeldBy()}");
        AddLease(command, lease);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async Task<DateTimeOffset> ReadClockAsync(Sql sql, CancellationToken cancellationToken)
    {
        await using var read = sql("SELECT clock_timestamp()");
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? reader.GetFieldValue<DateTimeOffset>(0)
            : throw new InvalidOperationException("The database has no clock.");
    }

    /// <summary>What moves no money: one transaction of its own. An exception out of the work rolls it back.</summary>
    private async Task<T> PlainAsync<T>(Func<Sql, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        var result = await work(text => new NpgsqlCommand(text, connection, transaction), cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return result;
    }

    /// <summary>A command of a player that moves no money: <see cref="RefusedException"/> rolls everything back and is the answer.</summary>
    private async Task<PokerAnswer> CommandAsync(Func<Sql, CancellationToken, Task<PokerAnswer>> work, CancellationToken cancellationToken)
    {
        try
        {
            return await PlainAsync(work, cancellationToken).ConfigureAwait(false);
        }
        catch (RefusedException refused)
        {
            return PokerAnswer.Refused(refused.Refusal);
        }
    }

    private static DateTimeOffset? AtOrNull(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

    private static void AddLease(NpgsqlCommand command, PokerLease lease)
    {
        command.Parameters.Add(Uuid(lease.HolderId));
        command.Parameters.Add(Bigint(lease.Epoch));
    }

    private static long Milliseconds(TimeSpan span) => checked((long)span.TotalMilliseconds);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Boolean(bool value) => new() { NpgsqlDbType = NpgsqlDbType.Boolean, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Uuid(Guid value) => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value };

    private static NpgsqlParameter At(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter Bigints(IEnumerable<long> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = values.ToArray() };

    private static NpgsqlParameter Cards(IEnumerable<Card> cards) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = cards.Select(card => (short)card.Code).ToArray() };

    private static NpgsqlParameter SmallintOrNull(short? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value is { } v ? v : DBNull.Value };

    private static NpgsqlParameter AtOrNull(DateTimeOffset? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value is { } at ? at : DBNull.Value };

    /// <summary>A command refused under the locks: the work rolls back, the ledger applies nothing, and the caller is told why.</summary>
    private sealed class RefusedException(PokerRefusal refusal) : Exception($"Refused: {refusal}.")
    {
        public PokerRefusal Refusal { get; } = refusal;
    }

    /// <summary>A step of the driver did not apply: the hand or the table is not where it was seen, or the lease is not held.</summary>
    private sealed class TransitionRefusedException() : Exception("The poker transition did not apply.");

    /// <summary>A money move found nothing to move under its locks (a stack of 0, a cash-out no longer due).</summary>
    private sealed class NothingToMoveException() : Exception("Nothing to move.");
}
