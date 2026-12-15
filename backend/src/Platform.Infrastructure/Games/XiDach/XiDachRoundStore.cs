using System.Data;
using Games.XiDach;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.XiDach;

/// <summary>
/// Xì Dách's tables, seats and rounds in the database — the round IS its rows (docs/THIET-KE-XI-HOANG-GIA.md §5-7). Any host takes a
/// player's command and one host drives the clock; both write the same way: the accounts locked first, by id ascending (the ledger),
/// then the table's row, then the round read and moved by conditional UPDATEs checked to touch one row (CLAUDE.md rules 11, 18), the
/// rules (<see cref="BetRules"/>, <see cref="DealerPlan"/>, <see cref="Settlement"/>) asked on what was read under those locks, and
/// everything one transaction. Every change a narrator must tell moves the table's <c>seq</c> in that transaction: no frame can say what
/// did not commit (rule 19).
/// </summary>
/// <param name="configuration">
/// Where the lab gate is read: while public sign-up is closed the admin's levers choose the dealer's cards at the deal and the plan
/// (docs/THIET-KE-XI-HOANG-GIA.md §18). Null (tests of the plain game) is the fair draw, always.
/// </param>
/// <param name="logger">Where a lever the database or the rules refused is told: the dealer's cards are then the fair draw's.</param>
public sealed partial class XiDachRoundStore(
    NpgsqlDataSource dataSource, PostgresLedger ledger, short gameId, IConfiguration? configuration = null, ILogger? logger = null)
{
    /// <summary>The lease's statements and the short reads: one row by its key, bounded as the other games' are.</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>A seat not refreshed for this long, with nothing at stake, ends: its socket and its host are gone (THIET-KE §7.4).</summary>
    public static readonly TimeSpan SeatKept = TimeSpan.FromSeconds(60);

    /// <summary>Rounds a seat may sit out in a row without any stake — not one bet, a cross bet counting (owner 2026-11-06, Q15: "Không cược").</summary>
    public const int IdleRoundsKept = 5;

    /// <summary>From this many rounds without any stake, the seat is warned (<c>le.wnb</c>, Q15).</summary>
    public const int IdleWarningFrom = 2;

    /// <summary>The most gates one request may name: a main, two pairs and four cross bets; a solo table's three hands and their pairs.</summary>
    public const int MostAsks = 8;

    /// <summary>A solo table's limits (THIET-KE §4.3, Q12: the solo frame "1K–200M"): made with the table, kept after.</summary>
    public static readonly TableLimits SoloLimits = new(1_000, 200_000_000, 1_000, 20_000_000, HandKey.SoloHands);

    /// <summary>What it takes to sit at a solo table.</summary>
    public const long SoloEntry = 2_000;

    /// <summary>
    /// The Xì Dách version whose tables these are (<see cref="XiDachVariants"/>): its values — the highest "chống non", the phases'
    /// lengths — are the store's. An id that names no version THROWS here, before anything is read or written.
    /// </summary>
    public XiDachVariant Variant { get; } = XiDachVariants.Of(gameId);

    /// <summary>The version's canonical game id: its tables', rounds', lease's and switch's rows.</summary>
    public short GameId => Variant.GameId;

    /// <summary>A command on the transaction at hand: the ledger's, or a plain one for what moves no money.</summary>
    private delegate NpgsqlCommand Sql(string text);

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The lease, when it has run out, is this host's already, or was offered.</summary>
    public async Task<XiDachLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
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
            ? new XiDachLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(XiDachLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            "UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(XiDachLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            "UPDATE game.lease AS l SET offered = true WHERE l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2 AND l.expires_at > clock_timestamp()",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Smallint(GameId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Tables and seats
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The player's solo table: made at its first visit with <see cref="SoloLimits"/>, kept after.</summary>
    public async Task<long> EnsureSoloTableAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO game.xidach_table (game_id, kind, owner_id, stake, entry, main_most, side_least, side_most, capacity)
            VALUES ($1, 2, $2, $3, $4, $5, $6, $7, 1)
            ON CONFLICT (game_id, owner_id) WHERE kind = 2 DO NOTHING
            """,
            connection))
        {
            insert.Parameters.Add(Smallint(GameId));
            insert.Parameters.Add(Bigint(playerId));
            insert.Parameters.Add(Bigint(SoloLimits.Stake));
            insert.Parameters.Add(Bigint(SoloEntry));
            insert.Parameters.Add(Bigint(SoloLimits.MainMost));
            insert.Parameters.Add(Bigint(SoloLimits.SideLeast));
            insert.Parameters.Add(Bigint(SoloLimits.SideMost));
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var read = new NpgsqlCommand("SELECT id FROM game.xidach_table WHERE game_id = $1 AND kind = 2 AND owner_id = $2", connection);
        read.Parameters.Add(Smallint(GameId));
        read.Parameters.Add(Bigint(playerId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?
            ?? throw new InvalidOperationException($"Xi Dach: player {playerId} has no solo table after making one.");
    }

    /// <summary>
    /// Sits a player at a table (THIET-KE §7.4): the game open, the wallet at least the table's entry, a seat free, and — a solo table —
    /// its owner. A seat the player keeps at another table ends first, unless its money stands in that table's live round: then the
    /// answer is <see cref="XiDachRefusal.Elsewhere"/> and <paramref name="elsewhere"/> names that table. Sitting where it sits already
    /// is done. <paramref name="wallet"/> is the balance the host read: no money moves here, every bet checks the wallet again under lock.
    /// A player has one live seat in the whole family (<c>uq_xidach_seat_player</c>, V260; docs/cong/THIET-KE-XI-DACH-DOI-B.md §8.7) but this
    /// store sees only its version's seats: a seat at another version's table — or one a concurrent sit wrote first — is
    /// <see cref="XiDachRefusal.Elsewhere"/> with no table named, and everything this transaction wrote rolls back with it.
    /// </summary>
    public async Task<(XiDachAnswer Answer, long? Elsewhere)> SitAsync(long tableId, long playerId, long wallet, CancellationToken cancellationToken)
    {
        // The seat the player keeps now, to lock its table with this one in ascending order; read again under the locks.
        var kept = await PlainAsync((sql, token) => ReadSeatTableAsync(sql, playerId, token), cancellationToken).ConfigureAwait(false);
        try
        {
            return await SitUnderLocksAsync(tableId, playerId, wallet, kept, cancellationToken).ConfigureAwait(false);
        }
        catch (RefusedException refused)
        {
            return (refused.Answer, null);
        }
        catch (PostgresException taken) when (taken is { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: OneSeatInTheFamily })
        {
            return (XiDachAnswer.Refused(XiDachRefusal.Elsewhere), null);
        }
    }

    /// <summary>One live seat a player in the whole family (V260): the only unique violation a sit is answered for.</summary>
    private const string OneSeatInTheFamily = "uq_xidach_seat_player";

    private Task<(XiDachAnswer Answer, long? Elsewhere)> SitUnderLocksAsync(long tableId, long playerId, long wallet, long? kept, CancellationToken cancellationToken) =>
        PlainAsync<(XiDachAnswer, long?)>(
            async (sql, token) =>
            {
                var tables = await LockTablesAsync(sql, kept is { } other && other != tableId ? [tableId, other] : [tableId], token).ConfigureAwait(false);
                if (!tables.TryGetValue(tableId, out var table) || table.GameId != GameId)
                {
                    return (XiDachAnswer.Refused(XiDachRefusal.BadRequest), null);
                }

                var seatedAt = await ReadSeatTableAsync(sql, playerId, token).ConfigureAwait(false);
                if (seatedAt == tableId)
                {
                    await TouchAsync(sql, [playerId], token).ConfigureAwait(false);
                    return (XiDachAnswer.Done, null);
                }

                if (seatedAt is { } at && !tables.ContainsKey(at))
                {
                    // It moved to a third table since the first read: the locks do not cover it.
                    return (XiDachAnswer.Refused(XiDachRefusal.Elsewhere), at);
                }

                if (!await SwitchOpenAsync(sql, token).ConfigureAwait(false))
                {
                    return (XiDachAnswer.Refused(XiDachRefusal.SwitchClosed), null);
                }

                if (table.Solo && table.OwnerId != playerId)
                {
                    return (XiDachAnswer.Refused(XiDachRefusal.BadRequest), null);
                }

                if (wallet < table.Entry)
                {
                    return (XiDachAnswer.Refused(XiDachRefusal.NotEnoughMoney), null);
                }

                if (seatedAt is { } old)
                {
                    if (await HasStakeAsync(sql, old, playerId, token).ConfigureAwait(false))
                    {
                        return (XiDachAnswer.Refused(XiDachRefusal.Elsewhere), old);
                    }

                    await EndSeatAsync(sql, old, playerId, token).ConfigureAwait(false);
                }

                // A guest gives its seat up to a player when it can (docs/THIET-KE-XI-HOANG-GIA.md §19.3); a guest still in the live round keeps
                // it, and counts as a seat taken.
                if (!table.Solo)
                {
                    await MakeRoomForAPlayerAsync(sql, table, token).ConfigureAwait(false);
                }

                await using (var insert = sql(
                    """
                    INSERT INTO game.xidach_seat (table_id, player_id, joined_at, last_seen_at)
                    SELECT $1, $2, clock_timestamp(), clock_timestamp()
                     WHERE (SELECT count(*) FROM game.xidach_seat AS s WHERE s.table_id = $1 AND s.left_at IS NULL)
                         + (SELECT count(*) FROM game.xidach_guest AS g WHERE g.table_id = $1 AND g.left_at IS NULL) < $3
                    """))
                {
                    insert.Parameters.Add(Bigint(tableId));
                    insert.Parameters.Add(Bigint(playerId));
                    insert.Parameters.Add(Integer(table.Capacity));
                    if (await insert.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                    {
                        throw new RefusedException(XiDachAnswer.Refused(XiDachRefusal.Full));
                    }
                }

                await BumpAsync(sql, tableId, token).ConfigureAwait(false);
                return (XiDachAnswer.Done, null);
            },
            cancellationToken);

    /// <summary>The player leaves the table — refused while its money stands in the table's live round. Not seated there: done.</summary>
    public Task<XiDachAnswer> LeaveAsync(long tableId, long playerId, CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                await LockTablesAsync(sql, [tableId], token).ConfigureAwait(false);
                if (await HasStakeAsync(sql, tableId, playerId, token).ConfigureAwait(false))
                {
                    return XiDachAnswer.Refused(XiDachRefusal.HasStake);
                }

                await EndSeatAsync(sql, tableId, playerId, token).ConfigureAwait(false);
                return XiDachAnswer.Done;
            },
            cancellationToken);

    /// <summary>The table where the player sits, if it sits.</summary>
    public Task<long?> ReadSeatTableAsync(long playerId, CancellationToken cancellationToken) =>
        PlainAsync((sql, token) => ReadSeatTableAsync(sql, playerId, token), cancellationToken);

    /// <summary>Seats watched by a socket of this host: still there.</summary>
    public Task TouchSeatsAsync(IReadOnlyCollection<long> players, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(players);
        return players.Count == 0
            ? Task.CompletedTask
            : PlainAsync(
                async (sql, token) =>
                {
                    await TouchAsync(sql, players, token).ConfigureAwait(false);
                    return true;
                },
                cancellationToken);
    }

    /// <summary>
    /// Ends the seats nobody watched for <see cref="SeatKept"/> whose money stands in no live round: the driver's sweep. The tables are
    /// locked first, in ascending order, so that no bet slips in between the check and the end.
    /// </summary>
    public Task<int> EndStaleSeatsAsync(CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                long[] tables;
                await using (var stale = sql(
                    """
                    SELECT t.id FROM game.xidach_table AS t
                     WHERE t.game_id = $1
                       AND EXISTS (SELECT 1 FROM game.xidach_seat AS s
                                    WHERE s.table_id = t.id AND s.left_at IS NULL AND s.last_seen_at < clock_timestamp() - $2 * interval '1 millisecond')
                     ORDER BY t.id
                       FOR UPDATE
                    """))
                {
                    stale.Parameters.Add(Smallint(GameId));
                    stale.Parameters.Add(Bigint(Milliseconds(SeatKept)));
                    tables = await ReadLongsAsync(stale, token).ConfigureAwait(false);
                }

                if (tables.Length == 0)
                {
                    return 0;
                }

                long[] ended;
                await using (var end = sql(
                    """
                    UPDATE game.xidach_seat AS s SET left_at = clock_timestamp()
                     WHERE s.table_id = ANY ($1) AND s.left_at IS NULL AND s.last_seen_at < clock_timestamp() - $2 * interval '1 millisecond'
                       AND NOT EXISTS (SELECT 1 FROM game.xidach_round AS r JOIN game.xidach_round_player AS p ON p.round_id = r.id
                                        WHERE r.table_id = s.table_id AND r.status IN (1, 2, 3) AND p.player_id = s.player_id)
                    RETURNING s.table_id
                    """))
                {
                    end.Parameters.Add(Bigints(tables));
                    end.Parameters.Add(Bigint(Milliseconds(SeatKept)));
                    ended = await ReadLongsAsync(end, token).ConfigureAwait(false);
                }

                foreach (var table in ended.Distinct())
                {
                    await BumpAsync(sql, table, token).ConfigureAwait(false);
                }

                return ended.Length;
            },
            cancellationToken);

    /// <summary>
    /// The player's "chống non" setting for this version (<c>client-setting-auto-draw-card-request</c>; a row per player and version, V720):
    /// kept across tables; its table is told. A score outside 16 to the version's highest is refused, and nothing is written.
    /// </summary>
    public async Task<XiDachAnswer> SetAutoDrawAsync(long playerId, bool enabled, int score, CancellationToken cancellationToken)
    {
        if (score < AutoDraw.LeastTarget || score > Variant.AutoDrawMost)
        {
            return XiDachAnswer.Refused(XiDachRefusal.BadRequest);
        }

        try
        {
            return await WriteAutoDrawAsync(playerId, enabled, score, cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException first) when (first is { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: OneSettingAPlayer })
        {
            // Only while V720's window key stands (V721 drops it with this catch): it is not the upsert's arbiter, so two first writes of
            // one player at once may meet on it instead. The other committed: written again, the upsert finds its row and updates it —
            // the same values, so once more is harmless. A row of another version (none can exist while 2422 is closed) fails again.
            return await WriteAutoDrawAsync(playerId, enabled, score, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>V720's key on the player alone, kept for the deploy's window: the hosts of the code before V720 upsert on it.</summary>
    private const string OneSettingAPlayer = "uq_xidach_setting_player";

    private Task<XiDachAnswer> WriteAutoDrawAsync(long playerId, bool enabled, int score, CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                var table = await ReadSeatTableAsync(sql, playerId, token).ConfigureAwait(false);
                if (table is { } seated)
                {
                    await LockTablesAsync(sql, [seated], token).ConfigureAwait(false);
                }

                await using (var write = sql(
                    """
                    INSERT INTO game.xidach_setting (player_id, game_id, auto_draw, auto_draw_score, updated_at) VALUES ($1, $2, $3, $4, clock_timestamp())
                    ON CONFLICT (player_id, game_id)
                    DO UPDATE SET auto_draw = EXCLUDED.auto_draw, auto_draw_score = EXCLUDED.auto_draw_score, updated_at = EXCLUDED.updated_at
                    """))
                {
                    write.Parameters.Add(Bigint(playerId));
                    write.Parameters.Add(Smallint(GameId));
                    write.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = enabled });
                    write.Parameters.Add(Smallint((short)score));
                    await write.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                if (table is { } told)
                {
                    await BumpAsync(sql, told, token).ConfigureAwait(false);
                }

                return XiDachAnswer.Done;
            },
            cancellationToken);

    /// <summary>
    /// The player's "chống non" setting for this version: off at 16 when it never set one (the client's <c>adc</c> "",
    /// PlayerViewPublic3966.ts:1624-1645).
    /// </summary>
    public Task<(bool Enabled, int Score)> ReadAutoDrawAsync(long playerId, CancellationToken cancellationToken) =>
        PlainAsync<(bool, int)>(
            async (sql, token) =>
            {
                await using var read = sql("SELECT auto_draw, auto_draw_score FROM game.xidach_setting WHERE player_id = $1 AND game_id = $2");
                read.Parameters.Add(Bigint(playerId));
                read.Parameters.Add(Smallint(GameId));
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                return await reader.ReadAsync(token).ConfigureAwait(false) ? (reader.GetBoolean(0), reader.GetInt16(1)) : (false, AutoDraw.LeastTarget);
            },
            cancellationToken);

    /// <summary>The lobby's list (<c>tl</c>): the public tables in their order, each with its seats taken — its guests' too (§19).</summary>
    public Task<IReadOnlyList<(XiDachTableRow Table, int Seated)>> ReadPublicTablesAsync(CancellationToken cancellationToken) =>
        PlainAsync<IReadOnlyList<(XiDachTableRow, int)>>(
            async (sql, token) =>
            {
                await using var read = sql(
                    $"""
                    SELECT {TableColumns}, ((SELECT count(*) FROM game.xidach_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL)
                                          + (SELECT count(*) FROM game.xidach_guest AS g WHERE g.table_id = t.id AND g.left_at IS NULL))::integer
                      FROM game.xidach_table AS t
                     WHERE t.game_id = $1 AND t.kind = 1
                     ORDER BY t.stake, t.id
                    """);
                read.Parameters.Add(Smallint(GameId));
                var tables = new List<(XiDachTableRow, int)>();
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    tables.Add((ReadTable(reader), reader.GetInt32(TableColumnCount)));
                }

                return tables;
            },
            cancellationToken);

    // ---------------------------------------------------------------------------------------------------------------------
    // Reads for the narrators and the driver
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A table, its seats, the seated players' settings and its newest round — every hand and card of it — in one snapshot, with the
    /// database's clock. What a narrator builds each viewer's frames from: it holds the dealer's hidden cards, so it never leaves the host.
    /// </summary>
    public async Task<XiDachTableRead?> ReadTableAsync(long tableId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
        Sql sql = text => new NpgsqlCommand(text, connection, transaction);

        XiDachTableRow table;
        DateTimeOffset clock;
        await using (var read = sql($"SELECT {TableColumns}, clock_timestamp() FROM game.xidach_table AS t WHERE t.id = $1 AND t.game_id = $2"))
        {
            read.Parameters.Add(Bigint(tableId));
            read.Parameters.Add(Smallint(GameId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            table = ReadTable(reader);
            clock = reader.GetFieldValue<DateTimeOffset>(TableColumnCount);
        }

        var seats = new List<XiDachSeatRow>();
        await using (var read = sql(
            "SELECT s.player_id, s.joined_at, s.last_seen_at, s.idle_rounds FROM game.xidach_seat AS s WHERE s.table_id = $1 AND s.left_at IS NULL ORDER BY s.joined_at, s.id"))
        {
            read.Parameters.Add(Bigint(tableId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                seats.Add(new XiDachSeatRow(reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetFieldValue<DateTimeOffset>(2), reader.GetInt16(3)));
            }
        }

        long? roundId;
        await using (var read = sql("SELECT max(r.id) FROM game.xidach_round AS r WHERE r.table_id = $1"))
        {
            read.Parameters.Add(Bigint(tableId));
            roundId = await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
        }

        var round = roundId is { } id ? (await ReadRoundAsync(sql, id, cancellationToken).ConfigureAwait(false)).Round : null;
        var guests = table.Solo ? [] : await ReadGuestsAsync(sql, tableId, cancellationToken).ConfigureAwait(false);
        var people = seats.Select(seat => seat.PlayerId)
            .Concat(guests.Select(guest => guest.PlayerId))
            .Concat(round?.Positions.Select(position => position.PlayerId) ?? [])
            .Concat(round?.Hands.Select(hand => hand.Key.PlayerId) ?? [])
            .Concat(round?.GuestBets.Select(bet => bet.PlayerId) ?? [])
            .Distinct()
            .ToArray();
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
        return new XiDachTableRead(clock, table, seats, round, names) { Guests = guests };
    }

    /// <summary>The tables' counters (<c>seq</c>) and the database's clock: what a narrator looks at each tick before reading a table whole.</summary>
    public Task<(IReadOnlyDictionary<long, long> Seqs, DateTimeOffset Clock)> ReadSeqsAsync(IReadOnlyCollection<long> tableIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tableIds);
        return PlainAsync<(IReadOnlyDictionary<long, long>, DateTimeOffset)>(
            async (sql, token) =>
            {
                var seqs = new Dictionary<long, long>();
                await using (var read = sql("SELECT id, seq FROM game.xidach_table WHERE id = ANY ($1) AND game_id = $2"))
                {
                    read.Parameters.Add(Bigints(tableIds));
                    read.Parameters.Add(Smallint(GameId));
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        seqs[reader.GetInt64(0)] = reader.GetInt64(1);
                    }
                }

                return (seqs, await ReadClockAsync(sql, token).ConfigureAwait(false));
            },
            cancellationToken);
    }

    /// <summary>A round by its id, everything of it, with the database's clock.</summary>
    public Task<(XiDachRoundRow? Round, DateTimeOffset Clock)> ReadRoundAsync(long roundId, CancellationToken cancellationToken) =>
        PlainAsync((sql, token) => ReadRoundAsync(sql, roundId, token), cancellationToken);

    /// <summary>
    /// The driver's look at the tables. A table's newest round is its live round when it has one (at most one a table,
    /// uq_xidach_round_live), else the one the table names (<c>latest_round_id</c>, written where a round opens, V501) — each read by an
    /// index: a LATERAL "newest round of the table" walked the rounds of the table that always plays for every other table (104 ms a look
    /// on production, docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #2). The live round first, so that a round opened by code that does not name it
    /// is still found and driven: a host of the code before V501 during a deploy — and "Ván mới" (<see cref="OpenNextSoloAsync"/>) opens
    /// without the lease, so it can do so after a driver took the lease and caught the tables up (<see cref="CatchUpNewestRoundsAsync"/>).
    /// An id compaction deleted reads as no round.
    /// </summary>
    internal const string LookAtTablesSql =
        """
        SELECT t.id, t.kind, t.always_on,
               (SELECT count(*) FROM game.xidach_seat AS s
                 WHERE s.table_id = t.id AND s.left_at IS NULL AND s.last_seen_at > clock_timestamp() - $2 * interval '1 millisecond')::integer,
               r.id, r.status, r.closes_at, r.auto_draw_at, r.turn_ends_at, r.host_at, r.finish_at, r.ends_at, clock_timestamp()
          FROM game.xidach_table AS t
          LEFT JOIN game.xidach_round AS live ON live.table_id = t.id AND live.status IN (1, 2, 3)
          LEFT JOIN game.xidach_round AS r ON r.id = coalesce(live.id, t.latest_round_id)
         WHERE t.game_id = $1
           AND (t.kind = 1 OR r.status IN (1, 2, 3) OR EXISTS (SELECT 1 FROM game.xidach_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL))
         ORDER BY t.id
        """;

    /// <summary>
    /// Once, as a driver takes the lease and before it drives under it: every table names its newest round again (<c>latest_round_id</c>).
    /// A host of the code before V501 opens rounds without naming them, and during a deploy it drives on after the migration's backfill,
    /// until it gives the lease up. The tables are locked first, in order (rule 11): an open still in flight holds its table until it
    /// commits, and the newest is then read in the next statement's snapshot. A table that catches up tells its narrators (its seq), as the
    /// table's trigger asks of every change. How many tables had to catch up.
    /// </summary>
    public Task<int> CatchUpNewestRoundsAsync(CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                await using (var tables = sql("SELECT id FROM game.xidach_table WHERE game_id = $1 ORDER BY id FOR UPDATE"))
                {
                    tables.Parameters.Add(Smallint(GameId));
                    await tables.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                await using var update = sql(
                    """
                    UPDATE game.xidach_table AS t SET latest_round_id = m.id, seq = t.seq + 1
                      FROM (SELECT o.table_id, max(o.id) AS id FROM game.xidach_round AS o WHERE o.game_id = $1 GROUP BY o.table_id) AS m
                     WHERE t.game_id = $1 AND t.id = m.table_id AND m.id > coalesce(t.latest_round_id, 0)
                    """);
                update.Parameters.Add(Smallint(GameId));
                return await update.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            },
            cancellationToken);

    /// <summary>
    /// What the driver needs of every table worth a look — the public ones, and the solo ones someone sits at or whose round is live:
    /// seats alive, and the newest round's status and next times.
    /// </summary>
    public Task<XiDachTablesLook> LookAtTablesAsync(CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                await using var read = sql(LookAtTablesSql);
                read.Parameters.Add(Smallint(GameId));
                read.Parameters.Add(Bigint(Milliseconds(SeatKept)));
                var looks = new List<XiDachTableLook>();
                var clock = DateTimeOffset.MinValue;
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    looks.Add(new XiDachTableLook(
                        reader.GetInt64(0),
                        (XiDachTableKind)reader.GetInt16(1),
                        reader.GetBoolean(2),
                        reader.GetInt32(3),
                        reader.IsDBNull(4) ? null : reader.GetInt64(4),
                        reader.IsDBNull(5) ? null : (XiDachRoundStatus)reader.GetInt16(5),
                        AtOrNull(reader, 6),
                        AtOrNull(reader, 7),
                        AtOrNull(reader, 8),
                        AtOrNull(reader, 9),
                        AtOrNull(reader, 10),
                        AtOrNull(reader, 11)));
                    clock = reader.GetFieldValue<DateTimeOffset>(12);
                }

                await reader.DisposeAsync().ConfigureAwait(false);
                if (looks.Count == 0)
                {
                    clock = await ReadClockAsync(sql, token).ConfigureAwait(false);
                }

                return new XiDachTablesLook(clock, looks);
            },
            cancellationToken);

    // ---------------------------------------------------------------------------------------------------------------------
    // Shared
    // ---------------------------------------------------------------------------------------------------------------------

    private const string TableColumns =
        "t.id, t.game_id, t.kind, t.owner_id, t.stake, t.entry, t.main_most, t.side_least, t.side_most, t.capacity, t.always_on, t.seq";

    private const int TableColumnCount = 12;

    private static XiDachTableRow ReadTable(NpgsqlDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetInt16(1),
        (XiDachTableKind)reader.GetInt16(2),
        reader.IsDBNull(3) ? null : reader.GetInt64(3),
        reader.GetInt64(4),
        reader.GetInt64(5),
        reader.GetInt64(6),
        reader.GetInt64(7),
        reader.GetInt64(8),
        reader.GetInt16(9),
        reader.GetBoolean(10),
        reader.GetInt64(11));

    /// <summary>The tables' rows locked, in ascending id order (CLAUDE.md rule 11), and read.</summary>
    private static async Task<Dictionary<long, XiDachTableRow>> LockTablesAsync(Sql sql, IReadOnlyCollection<long> tableIds, CancellationToken cancellationToken)
    {
        await using var command = sql($"SELECT {TableColumns} FROM game.xidach_table AS t WHERE t.id = ANY ($1) ORDER BY t.id FOR UPDATE");
        command.Parameters.Add(Bigints(tableIds));
        var tables = new Dictionary<long, XiDachTableRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var table = ReadTable(reader);
            tables[table.Id] = table;
        }

        return tables;
    }

    /// <summary>The round's table row locked and read: every command and step of a round takes its turn there. Null: no such round of this game.</summary>
    private async Task<XiDachTableRow?> LockRoundTableAsync(Sql sql, long roundId, CancellationToken cancellationToken)
    {
        await using var command = sql(
            $"SELECT {TableColumns} FROM game.xidach_table AS t WHERE t.id = (SELECT r.table_id FROM game.xidach_round AS r WHERE r.id = $1) AND t.game_id = $2 FOR UPDATE");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadTable(reader) : null;
    }

    /// <summary>
    /// A round opened at the table, in this transaction: what the narrators must tell moved (the table's counter), and the round is the
    /// table's newest (<c>latest_round_id</c>, V501), what <see cref="LookAtTablesAsync"/> reads.
    /// </summary>
    private static async Task BumpOpenedAsync(Sql sql, long tableId, long roundId, CancellationToken cancellationToken)
    {
        await using var command = sql("UPDATE game.xidach_table SET seq = seq + 1, latest_round_id = $2 WHERE id = $1");
        command.Parameters.Add(Bigint(tableId));
        command.Parameters.Add(Bigint(roundId));
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Xi Dach table {tableId} is gone.");
        }
    }

    /// <summary>What the narrators must tell moved: the table's counter, in this transaction.</summary>
    private static async Task BumpAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        await using var command = sql("UPDATE game.xidach_table SET seq = seq + 1 WHERE id = $1");
        command.Parameters.Add(Bigint(tableId));
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Xi Dach table {tableId} is gone.");
        }
    }

    /// <summary>
    /// The table of this version where the player sits, if it sits at one. A seat at another version's table is not this store's: it is
    /// never read, kept alive or ended here (docs/cong/THIET-KE-XI-DACH-DOI-B.md §8.7).
    /// </summary>
    private async Task<long?> ReadSeatTableAsync(Sql sql, long playerId, CancellationToken cancellationToken)
    {
        await using var read = sql(
            """
            SELECT s.table_id FROM game.xidach_seat AS s JOIN game.xidach_table AS t ON t.id = s.table_id
             WHERE s.player_id = $1 AND s.left_at IS NULL AND t.game_id = $2
            """);
        read.Parameters.Add(Bigint(playerId));
        read.Parameters.Add(Smallint(GameId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
    }

    /// <summary>The players' seats at this version's tables: still there.</summary>
    private async Task TouchAsync(Sql sql, IReadOnlyCollection<long> players, CancellationToken cancellationToken)
    {
        await using var command = sql(
            """
            UPDATE game.xidach_seat AS s SET last_seen_at = clock_timestamp()
              FROM game.xidach_table AS t
             WHERE t.id = s.table_id AND t.game_id = $2 AND s.player_id = ANY ($1) AND s.left_at IS NULL
            """);
        command.Parameters.Add(Bigints(players));
        command.Parameters.Add(Smallint(GameId));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether the player's money stands in the table's live round.</summary>
    private static async Task<bool> HasStakeAsync(Sql sql, long tableId, long playerId, CancellationToken cancellationToken)
    {
        await using var command = sql(
            """
            SELECT EXISTS (SELECT 1 FROM game.xidach_round AS r JOIN game.xidach_round_player AS p ON p.round_id = r.id
                            WHERE r.table_id = $1 AND r.status IN (1, 2, 3) AND p.player_id = $2)
            """);
        command.Parameters.Add(Bigint(tableId));
        command.Parameters.Add(Bigint(playerId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>Ends the player's seat at the table, if it has one, and tells the table.</summary>
    private static async Task EndSeatAsync(Sql sql, long tableId, long playerId, CancellationToken cancellationToken)
    {
        await using var command = sql("UPDATE game.xidach_seat SET left_at = clock_timestamp() WHERE table_id = $1 AND player_id = $2 AND left_at IS NULL");
        command.Parameters.Add(Bigint(tableId));
        command.Parameters.Add(Bigint(playerId));
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1)
        {
            await BumpAsync(sql, tableId, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<bool> SwitchOpenAsync(Sql sql, CancellationToken cancellationToken)
    {
        await using var command = sql($"SELECT {GameSwitchStore.IsOpen("$1")}");
        command.Parameters.Add(Smallint(GameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>The lease holds now, in this transaction: what every step of the driver checks before it writes.</summary>
    private async Task<bool> LeaseHeldAsync(Sql sql, XiDachLease lease, CancellationToken cancellationToken)
    {
        await using var command = sql($"SELECT {HeldBy()}");
        AddLease(command, lease);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>The lease holds, read by this store's game in the statement; parameters $1 holder and $2 epoch.</summary>
    private string HeldBy() =>
        $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {GameId} AND held.holder_id = $1 AND held.epoch = $2 AND held.expires_at > clock_timestamp())
        """;

    /// <summary>What moves no money: one transaction of its own. An exception out of the work rolls it back (the transaction is disposed uncommitted).</summary>
    private async Task<T> PlainAsync<T>(Func<Sql, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        var result = await work(text => new NpgsqlCommand(text, connection, transaction), cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return result;
    }

    /// <summary>A command of a player that moves no money: <see cref="RefusedException"/> rolls everything back and is the answer.</summary>
    private async Task<XiDachAnswer> CommandAsync(Func<Sql, CancellationToken, Task<XiDachAnswer>> work, CancellationToken cancellationToken)
    {
        try
        {
            return await PlainAsync(work, cancellationToken).ConfigureAwait(false);
        }
        catch (RefusedException refused)
        {
            return refused.Answer;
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

    private static async Task<long[]> ReadLongsAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var values = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            values.Add(reader.GetInt64(0));
        }

        return [.. values];
    }

    private static DateTimeOffset? AtOrNull(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

    private static void AddLease(NpgsqlCommand command, XiDachLease lease)
    {
        command.Parameters.Add(Uuid(lease.HolderId));
        command.Parameters.Add(Bigint(lease.Epoch));
    }

    private static long Milliseconds(TimeSpan span) => checked((long)span.TotalMilliseconds);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Uuid(Guid value) => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value };

    private static NpgsqlParameter At(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter AtOrNull(DateTimeOffset? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value is { } at ? at : DBNull.Value };

    private static NpgsqlParameter Bigints(IEnumerable<long> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = values.ToArray() };

    private static NpgsqlParameter Cards(IEnumerable<Card> cards) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = cards.Select(card => (short)card.Index).ToArray() };

    /// <summary>A command refused under the locks: the work rolls back, the ledger applies nothing, and the caller is told why.</summary>
    private sealed class RefusedException(XiDachAnswer answer) : Exception($"Refused: {answer.Refusal} {answer.Rule}.")
    {
        public XiDachAnswer Answer { get; } = answer;
    }

    /// <summary>A bet request whose every total is taken already: nothing to write, nothing to post.</summary>
    private sealed class UnchangedException() : Exception("Every total asked is taken already.");

    /// <summary>A transition of the driver did not apply: the round is not where it was seen, or the lease is not held. Nothing is written.</summary>
    private sealed class TransitionRefusedException() : Exception("The Xi Dach round transition did not apply.");

    /// <summary>The round names a player the money's locks did not cover: everything rolls back and the driver reads it again.</summary>
    private sealed class LockListOutdatedException() : Exception("The Xi Dach round changed after its accounts to lock were read.");
}
