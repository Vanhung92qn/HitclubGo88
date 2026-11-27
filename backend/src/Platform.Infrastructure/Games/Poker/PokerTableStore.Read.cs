using System.Collections.Immutable;
using System.Data;
using Npgsql;

namespace Platform.Infrastructure.Games.Poker;

/// <summary>
/// A table read whole at one moment — its sittings (with their stacks), its last hand with every card of it, the names it shows, the
/// database's clock. What a narrator builds each viewer's frames from: it holds the holes and the board, so it never leaves the host.
/// </summary>
public sealed record PokerTableRead(
    DateTimeOffset Clock,
    PokerTableRow Table,
    ImmutableArray<PokerSeatRow> Seats,
    PokerHandRow? Hand,
    IReadOnlyDictionary<long, string> Names);

/// <summary>What the driver needs of one open table to know its next step.</summary>
public sealed record PokerTableLook(
    long TableId,
    int Seated,
    DateTimeOffset CreatedAt,
    long? HandId,
    PokerHandStatus? Status,
    short? TurnSeat,
    DateTimeOffset? TurnEndsAt,
    DateTimeOffset? ConfirmAt,
    DateTimeOffset? EndsAt,
    long? TurnPlayer = null,
    bool TurnMachine = false);

/// <summary>What a player played at these tables (the client's player popup, GameWriter7985.ts:1141-1169).</summary>
public sealed record PokerPlayerStats(string? Name, long Sittings, long Hands, long Won, long Showdowns);

public sealed partial class PokerTableStore
{
    /// <summary>A player's name and its record at this game's tables: sittings bought in, settled hands dealt, hands won, showdowns reached.</summary>
    public Task<PokerPlayerStats> ReadPlayerStatsAsync(long playerId, CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                await using var read = sql(
                    """
                    SELECT (SELECT display_name FROM identity.player WHERE id = $1),
                           (SELECT count(*) FROM game.poker_seat AS s WHERE s.player_id = $1 AND s.game_id = $2 AND s.bought_in),
                           count(h.id), count(h.id) FILTER (WHERE hs.net > 0), count(h.id) FILTER (WHERE h.showdown AND hs.action = 1)
                      FROM game.poker_hand_seat AS hs
                      JOIN game.poker_hand AS h ON h.id = hs.hand_id AND h.game_id = $2 AND h.status = 3
                     WHERE hs.player_id = $1
                    """);
                read.Parameters.Add(Bigint(playerId));
                read.Parameters.Add(Smallint(GameId));
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                await reader.ReadAsync(token).ConfigureAwait(false);
                return new PokerPlayerStats(
                    reader.IsDBNull(0) ? null : reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4));
            },
            cancellationToken);

    /// <summary>The table, its sittings and its last hand in one snapshot, with the database's clock; null: not one of this game's.</summary>
    public async Task<PokerTableRead?> ReadTableSnapshotAsync(long tableId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
        Sql sql = text => new NpgsqlCommand(text, connection, transaction);
        var clock = await ReadClockAsync(sql, cancellationToken).ConfigureAwait(false);
        if ((await ReadTablesAsync(sql, [tableId], locked: false, cancellationToken).ConfigureAwait(false)).GetValueOrDefault(tableId) is not { } table)
        {
            return null;
        }

        var seats = await ReadOpenSeatsAsync(sql, tableId, cancellationToken).ConfigureAwait(false);
        var (hand, _) = await ReadLiveHandAsync(sql, tableId, cancellationToken).ConfigureAwait(false);
        var people = seats.Select(s => s.PlayerId).Concat(hand?.Seats.Select(s => s.PlayerId) ?? []).Distinct().ToArray();
        var names = new Dictionary<long, string>();
        if (people.Length > 0)
        {
            await using var read = sql("SELECT id, display_name FROM identity.player WHERE id = ANY ($1)");
            read.Parameters.Add(Bigints(people));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                names[reader.GetInt64(0)] = reader.GetString(1);
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new PokerTableRead(clock, table, seats, hand, names);
    }

    /// <summary>The tables' counters (<c>seq</c>) and the database's clock: what a narrator looks at each tick before reading a table whole.</summary>
    public Task<(IReadOnlyDictionary<long, long> Seqs, DateTimeOffset Clock)> ReadSeqsAsync(IReadOnlyCollection<long> tableIds, CancellationToken cancellationToken) =>
        PlainAsync<(IReadOnlyDictionary<long, long>, DateTimeOffset)>(
            async (sql, token) =>
            {
                var seqs = new Dictionary<long, long>();
                await using (var read = sql("SELECT id, seq FROM game.poker_table WHERE id = ANY ($1)"))
                {
                    read.Parameters.Add(Bigints(tableIds));
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        seqs[reader.GetInt64(0)] = reader.GetInt64(1);
                    }
                }

                return (seqs, await ReadClockAsync(sql, token).ConfigureAwait(false));
            },
            cancellationToken);

    /// <summary>
    /// The driver's look at the open tables. A table's last hand is its live hand when it has one (at most one a table, uq_poker_hand_live),
    /// else the one the table names (<c>latest_hand_id</c>, written where the hand is dealt, V502) — each read by an index; the LATERAL
    /// "newest hand of the table" this replaces is the shape that walked whole round tables on production for Blackjack and Xì Dách
    /// (docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #2b). The live hand first, so that a hand dealt by code that does not name it (a host of the
    /// code before V502, during a deploy) is still found and driven; the tables catch up when a driver takes the lease
    /// (<see cref="CatchUpLatestHandsAsync"/>).
    /// </summary>
    internal const string LookSql =
        """
        SELECT t.id, (SELECT count(*) FROM game.poker_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL AND s.bought_in),
               t.created_at, h.id, h.status, h.turn_seat, h.turn_ends_at, h.confirm_at, h.ends_at, turn.player_id, coalesce(turn.machine, false)
          FROM game.poker_table AS t
          LEFT JOIN game.poker_hand AS live ON live.table_id = t.id AND live.status IN (1, 2)
          LEFT JOIN game.poker_hand AS h ON h.id = coalesce(live.id, t.latest_hand_id)
          LEFT JOIN game.poker_hand_seat AS turn ON turn.hand_id = h.id AND turn.seat_no = h.turn_seat
         WHERE t.game_id = $1 AND t.status = 1
         ORDER BY t.id
        """;

    /// <summary>
    /// Once, as a driver takes the lease and before it drives under it: every open table names its last hand again (<c>latest_hand_id</c>).
    /// A host of the code before V502 deals hands without naming them, and during a deploy it drives on after the migration's backfill,
    /// until it gives the lease up. The open tables are locked first, in order (rule 11): a deal still in flight holds its table until it
    /// commits, and the newest is then read in the next statement's snapshot. Only open tables: a closed one may change no more (V310), and
    /// no table closes while this holds its row. How many tables had to catch up.
    /// </summary>
    public Task<int> CatchUpLatestHandsAsync(CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                await using (var tables = sql("SELECT id FROM game.poker_table WHERE game_id = $1 AND status = 1 ORDER BY id FOR UPDATE"))
                {
                    tables.Parameters.Add(Smallint(GameId));
                    await tables.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                await using var update = sql(
                    """
                    UPDATE game.poker_table AS t SET latest_hand_id = m.id
                      FROM (SELECT h.table_id, max(h.id) AS id FROM game.poker_hand AS h WHERE h.game_id = $1 GROUP BY h.table_id) AS m
                     WHERE t.game_id = $1 AND t.status = 1 AND t.id = m.table_id AND m.id > coalesce(t.latest_hand_id, 0)
                    """);
                update.Parameters.Add(Smallint(GameId));
                return await update.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            },
            cancellationToken);

    /// <summary>Every open table of the game with its last hand's state, and the database's clock: the driver's look each tick.</summary>
    public Task<(ImmutableArray<PokerTableLook> Tables, DateTimeOffset Clock)> LookAsync(CancellationToken cancellationToken) =>
        PlainAsync<(ImmutableArray<PokerTableLook>, DateTimeOffset)>(
            async (sql, token) =>
            {
                var tables = ImmutableArray.CreateBuilder<PokerTableLook>();
                await using (var read = sql(LookSql))
                {
                    read.Parameters.Add(Smallint(GameId));
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        tables.Add(new PokerTableLook(
                            reader.GetInt64(0),
                            (int)reader.GetInt64(1),
                            reader.GetFieldValue<DateTimeOffset>(2),
                            reader.IsDBNull(3) ? null : reader.GetInt64(3),
                            reader.IsDBNull(4) ? null : (PokerHandStatus)reader.GetInt16(4),
                            ShortOrNull(reader, 5),
                            AtOrNull(reader, 6),
                            AtOrNull(reader, 7),
                            AtOrNull(reader, 8),
                            reader.IsDBNull(9) ? null : reader.GetInt64(9),
                            reader.GetBoolean(10)));
                    }
                }

                return (tables.ToImmutable(), await ReadClockAsync(sql, token).ConfigureAwait(false));
            },
            cancellationToken);

    /// <summary>
    /// The sittings due to end at a table between its hands (the driver, THIET-KE §4.3): those that asked to leave, those sitting out longer
    /// than <see cref="SittingOutKept"/>, those nobody watched for <see cref="SeatKept"/>, those the admin banned from the game (part B2 of
    /// docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §4.5: as a leave after the hand, its stack back to the wallet) — none of them in a live hand.
    /// </summary>
    public Task<ImmutableArray<(long SeatId, PokerLeft Why)>> SittingsDueToEndAsync(long tableId, CancellationToken cancellationToken) =>
        PlainAsync<ImmutableArray<(long, PokerLeft)>>(
            async (sql, token) =>
            {
                await using var read = sql(
                    $"""
                    SELECT s.id,
                           CASE WHEN s.leave_after_hand OR NOT {Identity.PlayerRestrictionSql.MayPlay("s.player_id", "$4", "clock_timestamp()")} THEN {(short)PokerLeft.LeftTable}
                                WHEN NOT s.bought_in THEN {(short)PokerLeft.BuyInRefused}
                                WHEN s.sitting_out_since < clock_timestamp() - $2 * interval '1 millisecond' THEN {(short)PokerLeft.SatOutTooLong}
                                ELSE {(short)PokerLeft.Unwatched} END
                      FROM game.poker_seat AS s
                     WHERE s.table_id = $1 AND s.left_at IS NULL
                       AND (s.leave_after_hand
                            OR NOT {Identity.PlayerRestrictionSql.MayPlay("s.player_id", "$4", "clock_timestamp()")}
                            OR (NOT s.bought_in AND s.sat_at < clock_timestamp() - $3 * interval '1 millisecond')
                            OR s.sitting_out_since < clock_timestamp() - $2 * interval '1 millisecond'
                            OR (NOT s.machine AND s.last_seen_at < clock_timestamp() - $3 * interval '1 millisecond'))
                       AND NOT EXISTS (SELECT 1 FROM game.poker_hand_seat AS hs JOIN game.poker_hand AS h ON h.id = hs.hand_id
                                        WHERE hs.seat_id = s.id AND h.status IN (1, 2))
                     ORDER BY s.id
                    """);
                read.Parameters.Add(Bigint(tableId));
                read.Parameters.Add(Bigint(Milliseconds(SittingOutKept)));
                read.Parameters.Add(Bigint(Milliseconds(SeatKept)));
                read.Parameters.Add(Smallint(GameId));
                var due = ImmutableArray.CreateBuilder<(long, PokerLeft)>();
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    due.Add((reader.GetInt64(0), (PokerLeft)reader.GetInt32(1)));
                }

                return due.ToImmutable();
            },
            cancellationToken);

    /// <summary>The most settled hands one history pages through (the client shows at most 100 pages, PopupHistory7985.ts:164).</summary>
    public const int MaxHistoryHands = 100;

    /// <summary>
    /// The player's settled hands at this game's tables, newest first — at one table when <paramref name="tableId"/> is given — the page
    /// asked (<paramref name="skip"/>, <paramref name="take"/>), how many there are (at most <see cref="MaxHistoryHands"/>), and the names
    /// of the players of the hands read.
    /// </summary>
    public async Task<(int Total, ImmutableArray<PokerHandRow> Hands, IReadOnlyDictionary<long, string> Names)> ReadPlayerHandsAsync(
        long playerId, long? tableId, int skip, int take, CancellationToken cancellationToken)
    {
        var (total, ids) = await PlainAsync<(int, long[])>(
            async (sql, token) =>
            {
                await using var read = sql(
                    """
                    SELECT h.id, count(*) OVER ()
                      FROM game.poker_hand_seat AS hs
                      JOIN game.poker_hand AS h ON h.id = hs.hand_id AND h.game_id = $2 AND h.status = 3
                     WHERE hs.player_id = $1 AND ($3::bigint IS NULL OR h.table_id = $3)
                     ORDER BY h.id DESC
                     LIMIT $5 OFFSET $4
                    """);
                read.Parameters.Add(Bigint(playerId));
                read.Parameters.Add(Smallint(GameId));
                read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint, Value = tableId is { } table ? table : DBNull.Value });
                read.Parameters.Add(Bigint(Math.Max(0, skip)));
                read.Parameters.Add(Bigint(Math.Clamp(take, 1, MaxHistoryHands)));
                var found = new List<long>();
                var count = 0L;
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    found.Add(reader.GetInt64(0));
                    count = reader.GetInt64(1);
                }

                return ((int)Math.Min(count, MaxHistoryHands), found.ToArray());
            },
            cancellationToken).ConfigureAwait(false);
        var hands = ImmutableArray.CreateBuilder<PokerHandRow>();
        foreach (var id in ids)
        {
            if (await ReadHandAsync(id, cancellationToken).ConfigureAwait(false) is { } hand)
            {
                hands.Add(hand);
            }
        }

        var people = hands.SelectMany(h => h.Seats.Select(s => s.PlayerId)).Distinct().ToArray();
        var names = await PlainAsync<IReadOnlyDictionary<long, string>>(
            async (sql, token) =>
            {
                var named = new Dictionary<long, string>();
                if (people.Length > 0)
                {
                    await using var read = sql("SELECT id, display_name FROM identity.player WHERE id = ANY ($1)");
                    read.Parameters.Add(Bigints(people));
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        named[reader.GetInt64(0)] = reader.GetString(1);
                    }
                }

                return named;
            },
            cancellationToken).ConfigureAwait(false);
        return (total, hands.ToImmutable(), names);
    }

    /// <summary>Why a sitting ended; null while it is open (or when it is not one of this game's).</summary>
    public Task<PokerLeft?> ReadLeftWhyAsync(long seatId, CancellationToken cancellationToken) =>
        PlainAsync<PokerLeft?>(
            async (sql, token) =>
            {
                await using var read = sql("SELECT left_why FROM game.poker_seat WHERE id = $1 AND game_id = $2");
                read.Parameters.Add(Bigint(seatId));
                read.Parameters.Add(Smallint(GameId));
                return await read.ExecuteScalarAsync(token).ConfigureAwait(false) is short why ? (PokerLeft)why : null;
            },
            cancellationToken);

    /// <summary>
    /// Closes the open tables nobody sits at for <see cref="EmptyTableKept"/>, but the oldest of each group (the lobby always has one to
    /// send a newcomer to). How many it closed.
    /// </summary>
    // An empty table that can close ($1 the game, $2 how long it is kept): nobody sits, no live hand, none ended lately, an older open table
    // of its group stays.
    private const string EmptyTableSql =
        """
        t.created_at < clock_timestamp() - $2 * interval '1 millisecond'
        AND NOT EXISTS (SELECT 1 FROM game.poker_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL)
        AND NOT EXISTS (SELECT 1 FROM game.poker_hand AS h WHERE h.table_id = t.id AND h.status IN (1, 2))
        AND NOT EXISTS (SELECT 1 FROM game.poker_hand AS h WHERE h.table_id = t.id AND h.ends_at > clock_timestamp() - $2 * interval '1 millisecond')
        AND EXISTS (SELECT 1 FROM game.poker_table AS older
                     WHERE older.game_id = t.game_id AND older.level = t.level AND older.capacity = t.capacity
                       AND older.status = 1 AND older.id < t.id)
        """;

    public Task<int> CloseEmptyTablesAsync(CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                // One statement would re-check a table a sit-down just took against its own old snapshot of the seats (READ COMMITTED
                // re-reads the locked row only), and close it under a new sitting. The candidates are locked first — a table a sit-down
                // holds is skipped —, then each is checked again by a statement of its own, whose snapshot sees every seat committed.
                var candidates = new List<long>();
                await using (var pick = sql(
                    $"""
                    SELECT t.id FROM game.poker_table AS t
                     WHERE t.game_id = $1 AND t.status = 1 AND {EmptyTableSql}
                     ORDER BY t.id
                       FOR UPDATE OF t SKIP LOCKED
                    """))
                {
                    pick.Parameters.Add(Smallint(GameId));
                    pick.Parameters.Add(Bigint(Milliseconds(EmptyTableKept)));
                    await using var reader = await pick.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        candidates.Add(reader.GetInt64(0));
                    }
                }

                var closed = 0;
                foreach (var tableId in candidates)
                {
                    await using var close = sql(
                        $"""
                        UPDATE game.poker_table AS t SET status = 2, closed_at = clock_timestamp(), seq = t.seq + 1
                         WHERE t.id = $3 AND t.game_id = $1 AND t.status = 1 AND {EmptyTableSql}
                        """);
                    close.Parameters.Add(Smallint(GameId));
                    close.Parameters.Add(Bigint(Milliseconds(EmptyTableKept)));
                    close.Parameters.Add(Bigint(tableId));
                    closed += await close.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                return closed;
            },
            cancellationToken);
}
