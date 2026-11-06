using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using Games.Chan;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Chan;

/// <summary>
/// Chắn's lobby, tables, seats and rounds in the database — the round IS its rows: a setup and a numbered list of moves that
/// <see cref="Round"/> replays (docs/THIET-KE-CHAN.md §2, §6). Any host takes a player's command and one host drives the clock; both
/// write the same way: the round's row locked (and, when money moves, the accounts first, by id ascending — the ledger), the round
/// replayed and moved by the pure rules, the move appended and the row moved by conditional UPDATEs checked to touch one row
/// (CLAUDE.md rules 11, 18), everything one transaction. Every change a narrator must tell moves the table's <c>seq</c> in that
/// transaction: no frame can say what did not commit (rule 19).
/// </summary>
public sealed partial class ChanRoundStore(NpgsqlDataSource dataSource, PostgresLedger ledger, short gameId)
{
    /// <summary>The lease's statements and the short reads.</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>Phế: 2 % of each seat's gain (help picture IMG-TT).</summary>
    public const int RakeBasisPoints = 200;

    /// <summary>A private table's code: four digits (the lobby's soft keypad, Lobby7992.ts).</summary>
    private const int Codes = 10_000;

    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    /// <summary>A command on the transaction at hand.</summary>
    private delegate NpgsqlCommand Sql(string text);

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The lease, when it has run out, is this host's already, or was offered.</summary>
    public async Task<ChanLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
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
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Text(host));
        command.Parameters.Add(Uuid(holderId));
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long epoch
            ? new ChanLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(ChanLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            "UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2",
            QuickStatement);
        command.Parameters.Add(Uuid(lease.HolderId));
        command.Parameters.Add(Bigint(lease.Epoch));
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(ChanLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            "UPDATE game.lease AS l SET offered = true WHERE l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2 AND l.expires_at > clock_timestamp()",
            QuickStatement);
        command.Parameters.Add(Uuid(lease.HolderId));
        command.Parameters.Add(Bigint(lease.Epoch));
        command.Parameters.Add(Smallint(GameId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The lobby
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>Every hall entry with the rules it offers and its stakes (the client's <c>rl</c>, <c>bln</c>, <c>hiln</c>).</summary>
    public async Task<IReadOnlyList<ChanHall>> ReadHallsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rules = new Dictionary<short, List<ChanHallRule>>();
        await using (var read = new NpgsqlCommand(
            "SELECT hall_id, rule, capacity, most_points, least_points, entry_least, entry_most FROM game.chan_hall_rule ORDER BY hall_id, rule, capacity",
            connection))
        await using (var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var hall = reader.GetInt16(0);
                (rules.TryGetValue(hall, out var list) ? list : rules[hall] = []).Add(new ChanHallRule(
                    (WinRule)reader.GetInt16(1), reader.GetInt16(2), reader.GetInt16(3), reader.GetInt16(4), reader.GetInt16(5), reader.GetInt16(6)));
            }
        }

        var stakes = new Dictionary<short, List<long>>();
        await using (var read = new NpgsqlCommand("SELECT hall_id, stake FROM game.chan_hall_stake ORDER BY hall_id, stake", connection))
        await using (var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var hall = reader.GetInt16(0);
                (stakes.TryGetValue(hall, out var list) ? list : stakes[hall] = []).Add(reader.GetInt64(1));
            }
        }

        var halls = new List<ChanHall>();
        await using (var read = new NpgsqlCommand("SELECT id, hall_type, den_lang, enabled FROM game.chan_hall ORDER BY id", connection))
        await using (var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetInt16(0);
                halls.Add(new ChanHall(id, reader.GetInt16(1), reader.GetInt16(2), reader.GetBoolean(3), rules.GetValueOrDefault(id) ?? [], stakes.GetValueOrDefault(id) ?? []));
            }
        }

        return halls;
    }

    /// <summary>Every table group (the lobby's tiles, <c>grn</c>) with the players seated at its open tables.</summary>
    public async Task<IReadOnlyList<ChanGroup>> ReadGroupsAsync(CancellationToken cancellationToken)
    {
        await using var read = dataSource.CreateCommand(
            """
            SELECT g.id, g.hall_id, h.hall_type, h.den_lang, g.rule, g.capacity, g.stake, r.entry_least, r.entry_most,
                   g.enabled AND h.enabled,
                   (SELECT count(*) FROM game.chan_seat AS s JOIN game.chan_table AS t ON t.id = s.table_id
                     WHERE t.group_id = g.id AND t.closed_at IS NULL AND s.left_at IS NULL)::int,
                   (SELECT count(*) FROM game.chan_table AS t WHERE t.group_id = g.id AND t.closed_at IS NULL)::int
              FROM game.chan_group AS g
              JOIN game.chan_hall AS h ON h.id = g.hall_id
              JOIN game.chan_hall_rule AS r ON r.hall_id = g.hall_id AND r.rule = g.rule AND r.capacity = g.capacity
             ORDER BY g.id
            """);
        var groups = new List<ChanGroup>();
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            groups.Add(new ChanGroup(
                reader.GetInt64(0), reader.GetInt16(1), reader.GetInt16(2), reader.GetInt16(3), (WinRule)reader.GetInt16(4), reader.GetInt16(5),
                reader.GetInt64(6), reader.GetInt16(7), reader.GetInt16(8), reader.GetBoolean(9), reader.GetInt32(10), reader.GetInt32(11)));
        }

        return groups;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Joining and leaving
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>cjt</c>: a seat in the group — at its open table with the most players and a free seat, or at a new table of the group. The
    /// wallet must cover the group's entry (a gate only: the deal decides on the wallet under its lock).
    /// </summary>
    public Task<ChanAnswer> JoinGroupAsync(long groupId, long playerId, long wallet, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                ChanTableRow? terms;
                await using (var read = sql(
                    """
                    SELECT 0::bigint, 1::smallint, g.id, NULL::text, g.hall_id, h.hall_type, g.rule, h.den_lang, g.stake, g.capacity,
                           r.most_points, r.least_points, r.entry_least, r.entry_most, 0::bigint, NULL::timestamptz
                      FROM game.chan_group AS g
                      JOIN game.chan_hall AS h ON h.id = g.hall_id
                      JOIN game.chan_hall_rule AS r ON r.hall_id = g.hall_id AND r.rule = g.rule AND r.capacity = g.capacity
                     WHERE g.id = $1 AND g.enabled AND h.enabled
                    """))
                {
                    read.Parameters.Add(Bigint(groupId));
                    terms = await ReadTableRowAsync(read, token).ConfigureAwait(false);
                }

                if (terms is null)
                {
                    throw new RefusedException(ChanRefusal.NoTable);
                }

                await CheckOpenAsync(sql, token).ConfigureAwait(false);
                if (wallet < terms.Entry)
                {
                    throw new RefusedException(ChanRefusal.NotEnoughMoney);
                }

                if (await SeatTableAsync(sql, playerId, token).ConfigureAwait(false) is { } seatedAt)
                {
                    return await SameGroupAsync(sql, seatedAt, groupId, token).ConfigureAwait(false)
                        ? ChanAnswer.At(seatedAt)
                        : throw new RefusedException(ChanRefusal.SeatedElsewhere);
                }

                // The group's open tables, locked in id order; the fullest one with a free seat.
                var tables = new List<(long Id, int Seated)>();
                await using (var read = sql(
                    """
                    SELECT t.id, (SELECT count(*) FROM game.chan_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL)::int
                      FROM game.chan_table AS t
                     WHERE t.group_id = $1 AND t.closed_at IS NULL
                     ORDER BY t.id
                       FOR UPDATE OF t
                    """))
                {
                    read.Parameters.Add(Bigint(groupId));
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        tables.Add((reader.GetInt64(0), reader.GetInt32(1)));
                    }
                }

                var table = tables.Where(table => table.Seated < terms.Capacity).OrderByDescending(table => table.Seated).ThenBy(table => table.Id)
                    .Select(table => (long?)table.Id).FirstOrDefault()
                    ?? await InsertTableAsync(sql, terms with { Kind = ChanTableRow.Public }, code: null, token).ConfigureAwait(false)
                    ?? throw new InvalidOperationException($"Chan group {groupId}: no table made.");
                await SitLockedAsync(sql, table, playerId, token).ConfigureAwait(false);
                return ChanAnswer.At(table);
            },
            cancellationToken);

    /// <summary><c>cct</c>: a private table of the hall's rule, size and stake, joined by a fresh four-digit code; its maker sits at it.</summary>
    public Task<ChanAnswer> CreatePrivateAsync(short hallId, WinRule rule, short capacity, long stake, long playerId, long wallet, IRandomSource random, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(random);
        return CommandAsync(
            async (sql, token) =>
            {
                ChanTableRow? terms;
                await using (var read = sql(
                    """
                    SELECT 0::bigint, 2::smallint, NULL::bigint, NULL::text, h.id, h.hall_type, r.rule, h.den_lang, s.stake, r.capacity,
                           r.most_points, r.least_points, r.entry_least, r.entry_most, 0::bigint, NULL::timestamptz
                      FROM game.chan_hall AS h
                      JOIN game.chan_hall_rule AS r ON r.hall_id = h.id
                      JOIN game.chan_hall_stake AS s ON s.hall_id = h.id
                     WHERE h.id = $1 AND h.enabled AND r.rule = $2 AND r.capacity = $3 AND s.stake = $4
                    """))
                {
                    read.Parameters.Add(Smallint(hallId));
                    read.Parameters.Add(Smallint((short)rule));
                    read.Parameters.Add(Smallint(capacity));
                    read.Parameters.Add(Bigint(stake));
                    terms = await ReadTableRowAsync(read, token).ConfigureAwait(false);
                }

                if (terms is null)
                {
                    throw new RefusedException(ChanRefusal.BadRequest);
                }

                await CheckOpenAsync(sql, token).ConfigureAwait(false);
                if (wallet < terms.Entry)
                {
                    throw new RefusedException(ChanRefusal.NotEnoughMoney);
                }

                if (await SeatTableAsync(sql, playerId, token).ConfigureAwait(false) is not null)
                {
                    throw new RefusedException(ChanRefusal.SeatedElsewhere);
                }

                for (var attempt = 0; attempt < 50; attempt++)
                {
                    var code = random.NextBelow(Codes).ToString("D4", CultureInfo.InvariantCulture);
                    if (await InsertTableAsync(sql, terms, code, token).ConfigureAwait(false) is { } table)
                    {
                        await SitLockedAsync(sql, table, playerId, token).ConfigureAwait(false);
                        return ChanAnswer.At(table);
                    }
                }

                throw new InvalidOperationException("Chan: no free private table code after 50 draws.");
            },
            cancellationToken);
    }

    /// <summary><c>cjtc</c>: a seat at the open private table of this code.</summary>
    public async Task<ChanAnswer> JoinCodeAsync(string code, long playerId, long wallet, CancellationToken cancellationToken) =>
        await FindCodeAsync(code, cancellationToken).ConfigureAwait(false) is { } table
            ? await JoinTableAsync(table.Id, playerId, wallet, cancellationToken).ConfigureAwait(false)
            : ChanAnswer.Refused(ChanRefusal.NoTable);

    /// <summary><c>cjti</c> (an invitation) or a code: a seat at this table.</summary>
    public Task<ChanAnswer> JoinTableAsync(long tableId, long playerId, long wallet, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                var table = await LockTableAsync(sql, tableId, token).ConfigureAwait(false);
                if (table is null || table.ClosedAt is not null)
                {
                    throw new RefusedException(ChanRefusal.NoTable);
                }

                await CheckOpenAsync(sql, token).ConfigureAwait(false);
                if (await SeatTableAsync(sql, playerId, token).ConfigureAwait(false) is { } seatedAt)
                {
                    return seatedAt == tableId ? ChanAnswer.At(tableId) : throw new RefusedException(ChanRefusal.SeatedElsewhere);
                }

                if (wallet < table.Entry)
                {
                    throw new RefusedException(ChanRefusal.NotEnoughMoney);
                }

                await SitLockedAsync(sql, tableId, playerId, token).ConfigureAwait(false);
                return ChanAnswer.At(tableId);
            },
            cancellationToken);

    /// <summary>The open private table of a code.</summary>
    public async Task<ChanTableRow?> FindCodeAsync(string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(code);
        await using var read = dataSource.CreateCommand(
            $"{TableColumns} FROM game.chan_table AS t WHERE t.game_id = $1 AND t.kind = 2 AND t.code = $2 AND t.closed_at IS NULL",
            QuickStatement);
        read.Parameters.Add(Smallint(GameId));
        read.Parameters.Add(Text(code));
        return await ReadTableRowAsync(read, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>clt</c>: the seat ends — refused while the player is dealt in a round still in play. A table nobody sits at closes (a public
    /// group makes a new one when somebody joins it).
    /// </summary>
    public Task<ChanAnswer> LeaveAsync(long playerId, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                if (await SeatTableAsync(sql, playerId, token).ConfigureAwait(false) is not { } tableId)
                {
                    throw new RefusedException(ChanRefusal.NotSeated);
                }

                _ = await LockTableAsync(sql, tableId, token).ConfigureAwait(false);
                if (await InPlayAsync(sql, tableId, playerId, token).ConfigureAwait(false))
                {
                    throw new RefusedException(ChanRefusal.InRound);
                }

                await using (var leave = sql("UPDATE game.chan_seat SET left_at = clock_timestamp() WHERE player_id = $1 AND left_at IS NULL"))
                {
                    leave.Parameters.Add(Bigint(playerId));
                    _ = await leave.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                await CloseIfEmptyAsync(sql, tableId, token).ConfigureAwait(false);
                await BumpAsync(sql, tableId, token).ConfigureAwait(false);
                return ChanAnswer.At(tableId);
            },
            cancellationToken);

    /// <summary>
    /// The game ends a seat (docs/THIET-KE-CHAN.md §8): <paramref name="reason"/> is the code its player is told (51 not ready, 52 the owner
    /// did not start, 53 alone too long, 56 watched two rounds), or null to release the seat of a player whose sockets are gone. Never a
    /// seat dealt in a round still in play. A table nobody sits at closes. False when the seat was not there, or is in play.
    /// </summary>
    public Task<bool> EndSeatAsync(long tableId, long playerId, short? reason, CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                _ = await LockTableAsync(sql, tableId, token).ConfigureAwait(false);
                if (await InPlayAsync(sql, tableId, playerId, token).ConfigureAwait(false))
                {
                    return false;
                }

                await using (var leave = sql(
                    "UPDATE game.chan_seat SET left_at = clock_timestamp(), left_reason = $3 WHERE table_id = $1 AND player_id = $2 AND left_at IS NULL"))
                {
                    leave.Parameters.Add(Bigint(tableId));
                    leave.Parameters.Add(Bigint(playerId));
                    leave.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = reason is { } code ? code : DBNull.Value });
                    if (await leave.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                    {
                        return false;
                    }
                }

                await CloseIfEmptyAsync(sql, tableId, token).ConfigureAwait(false);
                await BumpAsync(sql, tableId, token).ConfigureAwait(false);
                return true;
            },
            cancellationToken);

    /// <summary>Why the player's last seat at the table ended, when the game ended it (<see cref="EndSeatAsync"/>); null otherwise.</summary>
    public async Task<short?> ReadLeftReasonAsync(long tableId, long playerId, CancellationToken cancellationToken)
    {
        await using var read = dataSource.CreateCommand(
            """
            SELECT left_reason FROM game.chan_seat
             WHERE table_id = $1 AND player_id = $2 AND left_at IS NOT NULL
             ORDER BY left_at DESC, id DESC LIMIT 1
            """,
            QuickStatement);
        read.Parameters.Add(Bigint(tableId));
        read.Parameters.Add(Bigint(playerId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is short reason ? reason : null;
    }

    /// <summary>The open tables: the lobby's tables in play (<c>ts</c>), and the driver's tables to look at.</summary>
    public async Task<IReadOnlyList<ChanOpenTable>> ReadOpenTablesAsync(CancellationToken cancellationToken)
    {
        await using var read = dataSource.CreateCommand(
            """
            SELECT t.id, t.group_id, t.kind,
                   (SELECT count(*) FROM game.chan_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL)::int,
                   EXISTS (SELECT 1 FROM game.chan_round AS r WHERE r.table_id = t.id AND r.status = 1)
              FROM game.chan_table AS t
             WHERE t.game_id = $1 AND t.closed_at IS NULL
             ORDER BY t.id
            """,
            QuickStatement);
        read.Parameters.Add(Smallint(GameId));
        var tables = new List<ChanOpenTable>();
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tables.Add(new ChanOpenTable(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1), reader.GetInt16(2), reader.GetInt32(3), reader.GetBoolean(4)));
        }

        return tables;
    }

    /// <summary><c>pr</c>: ready for the next round — refused while the player is dealt in a round in play.</summary>
    public Task<ChanAnswer> ReadyAsync(long playerId, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                if (await SeatTableAsync(sql, playerId, token).ConfigureAwait(false) is not { } tableId)
                {
                    throw new RefusedException(ChanRefusal.NotSeated);
                }

                _ = await LockTableAsync(sql, tableId, token).ConfigureAwait(false);
                if (await InPlayAsync(sql, tableId, playerId, token).ConfigureAwait(false))
                {
                    throw new RefusedException(ChanRefusal.InRound);
                }

                await using (var ready = sql("UPDATE game.chan_seat SET ready = true, ready_at = clock_timestamp() WHERE player_id = $1 AND left_at IS NULL AND NOT ready"))
                {
                    ready.Parameters.Add(Bigint(playerId));
                    if (await ready.ExecuteNonQueryAsync(token).ConfigureAwait(false) == 1)
                    {
                        await BumpAsync(sql, tableId, token).ConfigureAwait(false);
                    }
                }

                return ChanAnswer.At(tableId);
            },
            cancellationToken);

    /// <summary>The seats of these players are watched by a socket now.</summary>
    public async Task TouchAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playerIds);
        if (playerIds.Count == 0)
        {
            return;
        }

        await using var touch = dataSource.CreateCommand(
            "UPDATE game.chan_seat SET last_seen_at = clock_timestamp() WHERE player_id = ANY ($1) AND left_at IS NULL", QuickStatement);
        touch.Parameters.Add(Bigints(playerIds));
        _ = await touch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The table a player sits at, if any.</summary>
    public async Task<long?> SeatTableOfAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var read = dataSource.CreateCommand("SELECT table_id FROM game.chan_seat WHERE player_id = $1 AND left_at IS NULL", QuickStatement);
        read.Parameters.Add(Bigint(playerId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reads
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A table as one snapshot (REPEATABLE READ): what it is, who sits, and its live round — or, when none plays, its last round — replayed
    /// from its moves. Every card is in it: it never leaves the host.
    /// </summary>
    public async Task<ChanTableRead?> ReadTableAsync(long tableId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
        NpgsqlCommand Sql(string text) => new(text, connection, transaction);

        ChanTableRow? table;
        await using (var read = Sql($"{TableColumns} FROM game.chan_table AS t WHERE t.id = $1 AND t.game_id = $2"))
        {
            read.Parameters.Add(Bigint(tableId));
            read.Parameters.Add(Smallint(GameId));
            table = await ReadTableRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        if (table is null)
        {
            return null;
        }

        var seats = await ReadSeatsAsync(Sql, tableId, cancellationToken).ConfigureAwait(false);
        long? roundId;
        await using (var read = Sql("SELECT id FROM game.chan_round WHERE table_id = $1 ORDER BY (status = 1) DESC, id DESC LIMIT 1"))
        {
            read.Parameters.Add(Bigint(tableId));
            roundId = await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
        }

        var round = roundId is { } id ? await ReadRoundAsync(Sql, id, cancellationToken).ConfigureAwait(false) : null;
        var clock = await ReadClockAsync(Sql, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new ChanTableRead(table, seats, round, clock);
    }

    /// <summary>The <c>seq</c> of these tables: a narrator reads a table again when its seq moved.</summary>
    public async Task<IReadOnlyDictionary<long, long>> ReadSeqsAsync(IReadOnlyCollection<long> tableIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tableIds);
        var seqs = new Dictionary<long, long>();
        if (tableIds.Count == 0)
        {
            return seqs;
        }

        await using var read = dataSource.CreateCommand("SELECT id, seq FROM game.chan_table WHERE id = ANY ($1)", QuickStatement);
        read.Parameters.Add(Bigints(tableIds));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            seqs[reader.GetInt64(0)] = reader.GetInt64(1);
        }

        return seqs;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Shared
    // ---------------------------------------------------------------------------------------------------------------------

    private const string TableColumns =
        """
        SELECT t.id, t.kind, t.group_id, t.code, t.hall_id, t.hall_type, t.rule, t.den_lang, t.stake, t.capacity,
               t.most_points, t.least_points, t.entry_least, t.entry_most, t.seq, t.closed_at
        """;

    private static async Task<ChanTableRow?> ReadTableRowAsync(NpgsqlCommand read, CancellationToken cancellationToken)
    {
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new ChanTableRow(
            reader.GetInt64(0), reader.GetInt16(1), reader.IsDBNull(2) ? null : reader.GetInt64(2), reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.GetInt16(4), reader.GetInt16(5), (WinRule)reader.GetInt16(6), reader.GetInt16(7), reader.GetInt64(8), reader.GetInt16(9),
            reader.GetInt16(10), reader.GetInt16(11), reader.GetInt16(12), reader.GetInt16(13), reader.GetInt64(14),
            reader.IsDBNull(15) ? null : reader.GetFieldValue<DateTimeOffset>(15));
    }

    private async Task<ChanTableRow?> LockTableAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        await using var read = sql($"{TableColumns} FROM game.chan_table AS t WHERE t.id = $1 AND t.game_id = $2 FOR UPDATE");
        read.Parameters.Add(Bigint(tableId));
        read.Parameters.Add(Smallint(GameId));
        return await ReadTableRowAsync(read, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A new table of these terms (and, for a private one, this code); null when the code is taken.</summary>
    private async Task<long?> InsertTableAsync(Sql sql, ChanTableRow terms, string? code, CancellationToken cancellationToken)
    {
        await using var insert = sql(
            """
            INSERT INTO game.chan_table (game_id, kind, group_id, code, hall_id, hall_type, rule, den_lang, stake, capacity, most_points,
                                         least_points, entry_least, entry_most)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14)
            ON CONFLICT (game_id, code) WHERE kind = 2 AND closed_at IS NULL DO NOTHING
            RETURNING id
            """);
        insert.Parameters.Add(Smallint(GameId));
        insert.Parameters.Add(Smallint(code is null ? ChanTableRow.Public : ChanTableRow.Private));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = code is null ? terms.GroupId! : DBNull.Value });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = code is null ? DBNull.Value : code });
        insert.Parameters.Add(Smallint(terms.HallId));
        insert.Parameters.Add(Smallint(terms.HallType));
        insert.Parameters.Add(Smallint((short)terms.Rule));
        insert.Parameters.Add(Smallint(terms.DenLang));
        insert.Parameters.Add(Bigint(terms.Stake));
        insert.Parameters.Add(Smallint(terms.Capacity));
        insert.Parameters.Add(Smallint(terms.MostPoints));
        insert.Parameters.Add(Smallint(terms.LeastPoints));
        insert.Parameters.Add(Smallint(terms.EntryLeast));
        insert.Parameters.Add(Smallint(terms.EntryMost));
        return await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
    }

    /// <summary>Seats the player at the lowest free seat number of a table locked by the caller; refused when it is full.</summary>
    private static async Task SitLockedAsync(Sql sql, long tableId, long playerId, CancellationToken cancellationToken)
    {
        short capacity;
        await using (var read = sql("SELECT capacity FROM game.chan_table WHERE id = $1"))
        {
            read.Parameters.Add(Bigint(tableId));
            capacity = (short)(await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var taken = new HashSet<short>();
        await using (var read = sql("SELECT seat_no FROM game.chan_seat WHERE table_id = $1 AND left_at IS NULL"))
        {
            read.Parameters.Add(Bigint(tableId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                taken.Add(reader.GetInt16(0));
            }
        }

        var free = Enumerable.Range(1, capacity).Select(seat => (short)seat).Where(seat => !taken.Contains(seat)).ToList();
        if (free.Count == 0)
        {
            throw new RefusedException(ChanRefusal.TableFull);
        }

        await using (var sit = sql(
            "INSERT INTO game.chan_seat (table_id, player_id, seat_no, joined_at, last_seen_at) VALUES ($1, $2, $3, clock_timestamp(), clock_timestamp())"))
        {
            sit.Parameters.Add(Bigint(tableId));
            sit.Parameters.Add(Bigint(playerId));
            sit.Parameters.Add(Smallint(free[0]));
            try
            {
                _ = await sit.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation && ex.ConstraintName == "uq_chan_seat_player")
            {
                throw new RefusedException(ChanRefusal.SeatedElsewhere);
            }
        }

        await BumpAsync(sql, tableId, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<long?> SeatTableAsync(Sql sql, long playerId, CancellationToken cancellationToken)
    {
        await using var read = sql("SELECT table_id FROM game.chan_seat WHERE player_id = $1 AND left_at IS NULL");
        read.Parameters.Add(Bigint(playerId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
    }

    private static async Task<bool> SameGroupAsync(Sql sql, long tableId, long groupId, CancellationToken cancellationToken)
    {
        await using var read = sql("SELECT group_id = $2 FROM game.chan_table WHERE id = $1");
        read.Parameters.Add(Bigint(tableId));
        read.Parameters.Add(Bigint(groupId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>Whether the player is dealt in a round of the table whose play has not ended.</summary>
    private static async Task<bool> InPlayAsync(Sql sql, long tableId, long playerId, CancellationToken cancellationToken)
    {
        await using var read = sql("SELECT EXISTS (SELECT 1 FROM game.chan_round WHERE table_id = $1 AND status = 1 AND ended_at IS NULL AND $2 = ANY (player_ids))");
        read.Parameters.Add(Bigint(tableId));
        read.Parameters.Add(Bigint(playerId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private async Task CheckOpenAsync(Sql sql, CancellationToken cancellationToken)
    {
        await using var read = sql("SELECT open FROM game.game_switch WHERE game_id = $1");
        read.Parameters.Add(Smallint(GameId));
        if (await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
        {
            throw new RefusedException(ChanRefusal.GameClosed);
        }
    }

    private static async Task<IReadOnlyList<ChanSeatRow>> ReadSeatsAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        await using var read = sql(
            """
            SELECT s.id, s.player_id, s.seat_no, s.joined_at, s.last_seen_at, s.ready, s.ready_at, s.watched_rounds, p.display_name
              FROM game.chan_seat AS s
              JOIN identity.player AS p ON p.id = s.player_id
             WHERE s.table_id = $1 AND s.left_at IS NULL
             ORDER BY s.seat_no
            """);
        read.Parameters.Add(Bigint(tableId));
        var seats = new List<ChanSeatRow>();
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            seats.Add(new ChanSeatRow(
                reader.GetInt64(0), reader.GetInt64(1), reader.GetInt16(2), reader.GetFieldValue<DateTimeOffset>(3), reader.GetFieldValue<DateTimeOffset>(4),
                reader.GetBoolean(5), reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6), reader.GetInt16(7), reader.GetString(8)));
        }

        return seats;
    }

    /// <summary>Closes a table nobody sits at and no round plays at.</summary>
    private static async Task CloseIfEmptyAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        await using var close = sql(
            """
            UPDATE game.chan_table AS t SET closed_at = clock_timestamp()
             WHERE t.id = $1 AND t.closed_at IS NULL
               AND NOT EXISTS (SELECT 1 FROM game.chan_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL)
               AND NOT EXISTS (SELECT 1 FROM game.chan_round AS r WHERE r.table_id = t.id AND r.status = 1)
            """);
        close.Parameters.Add(Bigint(tableId));
        _ = await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task BumpAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        await using var command = sql("UPDATE game.chan_table SET seq = seq + 1 WHERE id = $1");
        command.Parameters.Add(Bigint(tableId));
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Chan table {tableId} is gone.");
        }
    }

    private static async Task<DateTimeOffset> ReadClockAsync(Sql sql, CancellationToken cancellationToken)
    {
        await using var read = sql("SELECT clock_timestamp()");
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? reader.GetFieldValue<DateTimeOffset>(0)
            : throw new InvalidOperationException("The database has no clock.");
    }

    /// <summary>The database clock in milliseconds: the time every move of a round is stamped with.</summary>
    private static async Task<long> ReadClockMsAsync(Sql sql, CancellationToken cancellationToken)
    {
        await using var read = sql("SELECT floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint");
        return (long)(await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private async Task<T> PlainAsync<T>(Func<Sql, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        var result = await work(text => new NpgsqlCommand(text, connection, transaction), cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return result;
    }

    /// <summary>A command that moves no money: <see cref="RefusedException"/> rolls everything back and is the answer.</summary>
    private async Task<ChanAnswer> CommandAsync(Func<Sql, CancellationToken, Task<ChanAnswer>> work, CancellationToken cancellationToken)
    {
        try
        {
            return await PlainAsync(work, cancellationToken).ConfigureAwait(false);
        }
        catch (RefusedException refused)
        {
            return ChanAnswer.Refused(refused.Refusal);
        }
    }

    private static long Milliseconds(TimeSpan span) => checked((long)span.TotalMilliseconds);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Uuid(Guid value) => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value };

    private static NpgsqlParameter Bigints(IEnumerable<long> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = values.ToArray() };

    private static NpgsqlParameter Smallints(IEnumerable<short> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = values.ToArray() };

    private static NpgsqlParameter Booleans(IEnumerable<bool> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Boolean, Value = values.ToArray() };

    /// <summary>A command refused under the locks: the work rolls back and the caller is told why.</summary>
    private sealed class RefusedException(ChanRefusal refusal) : Exception($"Refused: {refusal}.")
    {
        public ChanRefusal Refusal { get; } = refusal;
    }
}
