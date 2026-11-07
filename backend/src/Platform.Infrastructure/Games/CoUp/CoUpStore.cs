using System.Data;
using Games.CoUp;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;

namespace Platform.Infrastructure.Games.CoUp;

/// <summary>
/// Cờ Úp's tables, seats and rounds in the database — the round IS its rows (docs/THIET-KE-CO-UP.md §6–§8). Any host takes a
/// player's command and one host drives the clock; both write the same way: the accounts locked first, by id ascending (the ledger),
/// then the table's row, then the round read and moved by conditional UPDATEs checked to touch one row (CLAUDE.md rules 11, 18), the
/// rules (<see cref="Round"/>, <see cref="CoUpPayout"/>, <see cref="CoUpClock"/>) asked on what was read under those locks, and
/// everything one transaction. Every change a narrator must tell moves the table's <c>seq</c> in that transaction: no frame can say
/// what did not commit (rule 19). The arrangement of a round's face-down pieces is read here and nowhere else (§9).
/// </summary>
/// <param name="random">Draws the arrangement, who moves first in a new pairing and a private table's code (cryptographic in a host).</param>
public sealed partial class CoUpStore(NpgsqlDataSource dataSource, PostgresLedger ledger, short gameId, IRandomSource random)
{
    /// <summary>The lease's statements and the short reads.</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>The Cờ Úp version whose tables these are: the client's gid.</summary>
    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    private const string TableColumns = "t.id, t.kind, t.code, t.stake, t.minutes, t.phase, t.phase_at, t.phase_until, t.next_red, t.seq";

    private const string SeatColumns = "s.id, s.player_id, s.host, s.ready, s.confirmed, s.rematch, s.auto_rematch, s.joined_at, s.last_seen_at";

    /// <summary>A command on the transaction at hand: the ledger's, or a plain one for what moves no money.</summary>
    private delegate NpgsqlCommand Sql(string text);

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The lease, when it has run out, is this host's already, or was offered.</summary>
    public async Task<CoUpLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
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
            ? new CoUpLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(CoUpLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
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

    public async Task<bool> OfferLeaseAsync(CoUpLease lease, CancellationToken cancellationToken)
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
    // Sitting down: a lobby group, quick play, a private table
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A row of the lobby picked (<c>client-join-table-by-group-info</c>): the player sits at the group's oldest table waiting for one
    /// opponent, or at a new table of the group that waits for one. A player already seated is told its table.
    /// </summary>
    public Task<CoUpAnswer> SitInGroupAsync(long playerId, CoUpGroup group, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                if (await ReadSeatTableAsync(sql, playerId, token).ConfigureAwait(false) is { } seated)
                {
                    return CoUpAnswer.At(seated);
                }

                if (!CoUpGroup.IsListed(group.Stake, group.Minutes))
                {
                    return CoUpAnswer.Refused(CoUpRefusal.BadRequest);
                }

                await RefuseUnlessAbleAsync(sql, playerId, group.Entry, token).ConfigureAwait(false);
                var table = await LockWaitingAsync(sql, [group], playerId, token).ConfigureAwait(false)
                            ?? await OpenTableAsync(sql, CoUpTableKind.Public, null, group, token).ConfigureAwait(false);
                await SitAtAsync(sql, table, playerId, token).ConfigureAwait(false);
                return CoUpAnswer.At(table.Id);
            },
            cancellationToken);

    /// <summary>
    /// "Chơi nhanh" (owner 2026-11-07, Q12): among the groups whose ten stakes the wallet holds, a table waiting for one opponent, the
    /// lowest stake first; none — a new waiting table at the lowest stake, five minutes (the owner changed it from the highest the wallet
    /// holds on 2026-11-07, after one tap on prod opened a 1,000,000 table).
    /// </summary>
    public Task<CoUpAnswer> QuickSitAsync(long playerId, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                if (await ReadSeatTableAsync(sql, playerId, token).ConfigureAwait(false) is { } seated)
                {
                    return CoUpAnswer.At(seated);
                }

                await RefuseUnlessAbleAsync(sql, playerId, CoUpGroup.All.Min(g => g.Entry), token).ConfigureAwait(false);
                var wallet = await MainBalanceAsync(sql, playerId, token).ConfigureAwait(false);
                var affordable = CoUpGroup.All.Where(g => g.Entry <= wallet).ToList();
                var table = await LockWaitingAsync(sql, affordable, playerId, token).ConfigureAwait(false)
                            // None waits: a table opens at the LOWEST stake (owner 2026-11-07, Q12) — at the highest the wallet covers, one tap
                            // would hold ten times the biggest stake.
                            ?? await OpenTableAsync(sql, CoUpTableKind.Public, null, new CoUpGroup(affordable.Min(g => g.Stake), 5), token).ConfigureAwait(false);
                await SitAtAsync(sql, table, playerId, token).ConfigureAwait(false);
                return CoUpAnswer.At(table.Id);
            },
            cancellationToken);

    /// <summary>"Tạo bàn": a private table behind a fresh four-digit code, its maker seated as host (KHÔNG ĐỦ TIỀN TẠO BÀN ⇒ <see cref="CoUpRefusal.NoMoney"/>).</summary>
    public async Task<CoUpAnswer> CreatePrivateAsync(long playerId, CoUpGroup group, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var code = random.NextBelow(10_000).ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
            try
            {
                return await CommandAsync(
                        async (sql, token) =>
                        {
                            if (await ReadSeatTableAsync(sql, playerId, token).ConfigureAwait(false) is { } seated)
                            {
                                return CoUpAnswer.At(seated);
                            }

                            if (!CoUpGroup.IsListed(group.Stake, group.Minutes))
                            {
                                return CoUpAnswer.Refused(CoUpRefusal.BadRequest);
                            }

                            await RefuseUnlessAbleAsync(sql, playerId, group.Entry, token).ConfigureAwait(false);
                            var table = await OpenTableAsync(sql, CoUpTableKind.Private, code, group, token).ConfigureAwait(false);
                            await SitAtAsync(sql, table, playerId, token).ConfigureAwait(false);
                            return CoUpAnswer.At(table.Id);
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (PostgresException taken) when (taken.SqlState == PostgresErrorCodes.UniqueViolation && taken.ConstraintName == "uq_coup_table_code")
            {
                // Another open table holds the code: draw another.
            }
        }

        throw new InvalidOperationException("Twenty codes in a row were taken: the private tables are full.");
    }

    /// <summary>A private table found by its code, for the lookup popup (<c>get-table-info-by-pass-request</c>); null when no open table has it.</summary>
    public async Task<CoUpPrivateTable?> FindPrivateAsync(string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(code);
        await using var command = dataSource.CreateCommand(
            """
            SELECT t.id, s.player_id, p.display_name, t.stake, t.minutes
              FROM game.coup_table AS t
              JOIN game.coup_seat AS s ON s.table_id = t.id AND s.left_at IS NULL AND s.host
              JOIN identity.player AS p ON p.id = s.player_id
             WHERE t.game_id = $1 AND t.kind = 2 AND t.code = $2 AND t.closed_at IS NULL
            """);
        command.CommandTimeout = (int)QuickStatement.TotalSeconds;
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Text(code));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new CoUpPrivateTable(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2), reader.GetInt64(3), reader.GetInt16(4))
            : null;
    }

    /// <summary>A private table joined by its code (<c>client-join-table-with-password-request</c>).</summary>
    public Task<CoUpAnswer> SitPrivateAsync(long playerId, string code, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                if (await ReadSeatTableAsync(sql, playerId, token).ConfigureAwait(false) is { } seated)
                {
                    return CoUpAnswer.At(seated);
                }

                await using var read = sql($"SELECT {TableColumns} FROM game.coup_table AS t WHERE t.game_id = $1 AND t.kind = 2 AND t.code = $2 AND t.closed_at IS NULL FOR UPDATE");
                read.Parameters.Add(Smallint(GameId));
                read.Parameters.Add(Text(code));
                CoUpTableRow? table;
                await using (var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false))
                {
                    table = await reader.ReadAsync(token).ConfigureAwait(false) ? ReadTable(reader) : null;
                }

                if (table is null)
                {
                    return CoUpAnswer.Refused(CoUpRefusal.NotFound);
                }

                await RefuseUnlessAbleAsync(sql, playerId, table.Entry, token).ConfigureAwait(false);
                await SitAtAsync(sql, table, playerId, token).ConfigureAwait(false);
                return CoUpAnswer.At(table.Id);
            },
            cancellationToken);

    // ---------------------------------------------------------------------------------------------------------------------
    // At the table: leaving, ready, confirming, playing again
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The player leaves its table (<c>client-leave-table-request</c>): refused while its round opens or is played (the client only
    /// asks when <c>ac</c> has <c>"lt"</c>); after a round it is a "no" to the next.
    /// </summary>
    public Task<CoUpAnswer> LeaveAsync(long playerId, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                var (table, seats, clock) = await LockSeatTableAsync(sql, playerId, token).ConfigureAwait(false);
                if (table.Phase is CoUpPhase.Preparing or CoUpPhase.Playing)
                {
                    return CoUpAnswer.Refused(CoUpRefusal.WrongPhase);
                }

                await LeaveSeatsAsync(sql, table, seats, [playerId], CoUpLeave.Asked, clock, token).ConfigureAwait(false);
                return CoUpAnswer.At(table.Id);
            },
            cancellationToken);

    /// <summary>"Sẵn sàng" (<c>client-ready-request</c>): only while the table waits.</summary>
    public Task<CoUpAnswer> ReadyAsync(long playerId, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                var (table, seats, clock) = await LockSeatTableAsync(sql, playerId, token).ConfigureAwait(false);
                if (table.Phase != CoUpPhase.Waiting)
                {
                    return CoUpAnswer.Refused(CoUpRefusal.WrongPhase);
                }

                await SetSeatAsync(sql, table.Id, playerId, "ready = true", token).ConfigureAwait(false);
                seats = await ReadSeatsAsync(sql, table.Id, token).ConfigureAwait(false);
                await ArrangeWaitingAsync(sql, table, seats, clock, restart: false, token).ConfigureAwait(false);
                return CoUpAnswer.At(table.Id);
            },
            cancellationToken);

    /// <summary>"Tự động sẵn sàng" (<c>client-auto-ready-request</c>): kept for the player; seated and waiting, it is ready at once.</summary>
    public Task<CoUpAnswer> SetAutoReadyAsync(long playerId, bool active, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                await using (var write = sql(
                    """
                    INSERT INTO game.coup_setting (player_id, auto_ready, updated_at) VALUES ($1, $2, clock_timestamp())
                    ON CONFLICT (player_id) DO UPDATE SET auto_ready = EXCLUDED.auto_ready, updated_at = EXCLUDED.updated_at
                    """))
                {
                    write.Parameters.Add(Bigint(playerId));
                    write.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = active });
                    await write.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                if (await ReadSeatTableAsync(sql, playerId, token).ConfigureAwait(false) is not { } tableId)
                {
                    return new CoUpAnswer(null);
                }

                var (table, seats, clock) = await LockSeatTableAsync(sql, playerId, token).ConfigureAwait(false);
                if (active && table.Phase == CoUpPhase.Waiting)
                {
                    await SetSeatAsync(sql, table.Id, playerId, "ready = true", token).ConfigureAwait(false);
                    seats = await ReadSeatsAsync(sql, table.Id, token).ConfigureAwait(false);
                    await ArrangeWaitingAsync(sql, table, seats, clock, restart: false, token).ConfigureAwait(false);
                }
                else
                {
                    await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                }

                return CoUpAnswer.At(tableId);
            },
            cancellationToken);

    /// <summary><c>confirm-ready</c>: the client says it is there; the driver opens the round once both did.</summary>
    public Task<CoUpAnswer> ConfirmAsync(long playerId, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                var (table, _, _) = await LockSeatTableAsync(sql, playerId, token).ConfigureAwait(false);
                if (table.Phase != CoUpPhase.Confirming)
                {
                    return CoUpAnswer.Refused(CoUpRefusal.WrongPhase);
                }

                await SetSeatAsync(sql, table.Id, playerId, "confirmed = true", token).ConfigureAwait(false);
                await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                return CoUpAnswer.At(table.Id);
            },
            cancellationToken);

    /// <summary>
    /// The answer to "Bạn có muốn tái đấu?" (<c>client-start-game-request</c>): yes — the next round opens once both said yes; no — the
    /// player leaves the table (its client goes back to the lobby).
    /// </summary>
    public Task<CoUpAnswer> RematchAsync(long playerId, bool again, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                var (table, seats, clock) = await LockSeatTableAsync(sql, playerId, token).ConfigureAwait(false);
                if (table.Phase is not (CoUpPhase.Result or CoUpPhase.Finished))
                {
                    return CoUpAnswer.Refused(CoUpRefusal.WrongPhase);
                }

                if (!again)
                {
                    await LeaveSeatsAsync(sql, table, seats, [playerId], CoUpLeave.Declined, clock, token).ConfigureAwait(false);
                    return CoUpAnswer.At(table.Id);
                }

                await SetSeatAsync(sql, table.Id, playerId, "rematch = 1", token).ConfigureAwait(false);
                await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                return CoUpAnswer.At(table.Id);
            },
            cancellationToken);

    /// <summary>"Tự động tái đấu" (<c>client-auto-replay-request</c>): kept on the seat; switched on while a result shows, it is a yes.</summary>
    public Task<CoUpAnswer> SetAutoRematchAsync(long playerId, bool active, CancellationToken cancellationToken) =>
        CommandAsync(
            async (sql, token) =>
            {
                var (table, _, _) = await LockSeatTableAsync(sql, playerId, token).ConfigureAwait(false);
                await SetSeatAsync(sql, table.Id, playerId, active ? "auto_rematch = true" : "auto_rematch = false", token).ConfigureAwait(false);
                if (active && table.Phase is CoUpPhase.Result or CoUpPhase.Finished)
                {
                    await SetSeatAsync(sql, table.Id, playerId, "rematch = 1", token).ConfigureAwait(false);
                }

                await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                return CoUpAnswer.At(table.Id);
            },
            cancellationToken);

    /// <summary>The players' sockets still watch: their seats are kept (a waiting seat nobody watches ends, §8.4).</summary>
    public async Task TouchAsync(IReadOnlyCollection<long> players, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(players);
        if (players.Count == 0)
        {
            return;
        }

        await using var command = dataSource.CreateCommand(
            "UPDATE game.coup_seat SET last_seen_at = clock_timestamp() WHERE player_id = ANY ($1) AND left_at IS NULL");
        command.CommandTimeout = (int)QuickStatement.TotalSeconds;
        command.Parameters.Add(Bigints(players));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reads
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>Everything a narrator tells of a table, in one transaction; null when the table is not this game's.</summary>
    public Task<CoUpTableRead?> ReadTableAsync(long tableId, CancellationToken cancellationToken) =>
        PlainAsync<CoUpTableRead?>(
            async (sql, token) =>
            {
                var clock = await ReadClockAsync(sql, token).ConfigureAwait(false);
                await using var read = sql($"SELECT {TableColumns} FROM game.coup_table AS t WHERE t.id = $1 AND t.game_id = $2");
                read.Parameters.Add(Bigint(tableId));
                read.Parameters.Add(Smallint(GameId));
                CoUpTableRow? table;
                await using (var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false))
                {
                    table = await reader.ReadAsync(token).ConfigureAwait(false) ? ReadTable(reader) : null;
                }

                if (table is null)
                {
                    return null;
                }

                var seats = await ReadSeatsAsync(sql, tableId, token).ConfigureAwait(false);
                var round = await ReadNewestRoundAsync(sql, tableId, token).ConfigureAwait(false);
                var ids = seats.Select(s => s.PlayerId).Concat(round is null ? [] : [round.RedPlayer, round.BlackPlayer]).Distinct().ToArray();
                var players = await ReadPlayersAsync(sql, ids, round, token).ConfigureAwait(false);
                return new CoUpTableRead(clock, table, seats, round, players);
            },
            cancellationToken);

    /// <summary>The lobby's groups, each with its waiting tables and its seated players.</summary>
    public Task<IReadOnlyList<CoUpGroupCount>> ReadGroupsAsync(CancellationToken cancellationToken) =>
        PlainAsync<IReadOnlyList<CoUpGroupCount>>(
            async (sql, token) =>
            {
                await using var read = sql(
                    """
                    SELECT t.stake, t.minutes,
                           count(*) FILTER (WHERE n.seated = 1 AND t.phase = 0) AS waiting,
                           coalesce(sum(n.seated), 0) AS players
                      FROM game.coup_table AS t
                      JOIN LATERAL (SELECT count(*)::int AS seated FROM game.coup_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL) AS n ON true
                     WHERE t.game_id = $1 AND t.kind = 1 AND t.closed_at IS NULL
                     GROUP BY t.stake, t.minutes
                    """);
                read.Parameters.Add(Smallint(GameId));
                var counts = new Dictionary<CoUpGroup, (int Waiting, int Players)>();
                await using (var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        counts[new CoUpGroup(reader.GetInt64(0), reader.GetInt16(1))] = ((int)reader.GetInt64(2), (int)reader.GetInt64(3));
                    }
                }

                return [.. CoUpGroup.All.Select(g => counts.TryGetValue(g, out var n) ? new CoUpGroupCount(g, n.Waiting, n.Players) : new CoUpGroupCount(g, 0, 0))];
            },
            cancellationToken);

    /// <summary>Where a player sits now — or, when it sits nowhere, the last table it left and why (its client is told once).</summary>
    public Task<CoUpSeatOf> ReadSeatOfAsync(long playerId, CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                if (await ReadSeatTableAsync(sql, playerId, token).ConfigureAwait(false) is { } tableId)
                {
                    return new CoUpSeatOf(tableId, null, null, null);
                }

                await using var read = sql(
                    "SELECT s.table_id, s.left_reason, s.left_at FROM game.coup_seat AS s WHERE s.player_id = $1 AND s.left_at IS NOT NULL ORDER BY s.left_at DESC LIMIT 1");
                read.Parameters.Add(Bigint(playerId));
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                return await reader.ReadAsync(token).ConfigureAwait(false)
                    ? new CoUpSeatOf(null, reader.GetInt64(0), (CoUpLeave)reader.GetInt16(1), reader.GetFieldValue<DateTimeOffset>(2))
                    : new CoUpSeatOf(null, null, null, null);
            },
            cancellationToken);

    /// <summary>The player's auto-ready setting (the client's default: on).</summary>
    public Task<bool> ReadAutoReadyAsync(long playerId, CancellationToken cancellationToken) =>
        PlainAsync((sql, token) => AutoReadyAsync(sql, playerId, token), cancellationToken);

    /// <summary>The tables' change counters, for the narrators.</summary>
    public async Task<IReadOnlyDictionary<long, long>> ReadSeqsAsync(IReadOnlyCollection<long> tableIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tableIds);
        var seqs = new Dictionary<long, long>();
        if (tableIds.Count == 0)
        {
            return seqs;
        }

        await using var command = dataSource.CreateCommand("SELECT id, seq FROM game.coup_table WHERE id = ANY ($1)");
        command.CommandTimeout = (int)QuickStatement.TotalSeconds;
        command.Parameters.Add(Bigints(tableIds));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            seqs[reader.GetInt64(0)] = reader.GetInt64(1);
        }

        return seqs;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Helpers: tables and seats
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The switch must be open and the wallet must hold ten stakes; otherwise the command is refused, nothing written.</summary>
    private async Task RefuseUnlessAbleAsync(Sql sql, long playerId, long entry, CancellationToken cancellationToken)
    {
        if (!await SwitchOpenAsync(sql, cancellationToken).ConfigureAwait(false))
        {
            throw new RefusedException(CoUpRefusal.SwitchClosed);
        }

        if (await MainBalanceAsync(sql, playerId, cancellationToken).ConfigureAwait(false) < entry)
        {
            throw new RefusedException(CoUpRefusal.NoMoney);
        }
    }

    /// <summary>The oldest public table of the groups waiting for one opponent — not the player's own — locked; tables being joined are skipped.</summary>
    private async Task<CoUpTableRow?> LockWaitingAsync(Sql sql, IReadOnlyList<CoUpGroup> groups, long playerId, CancellationToken cancellationToken)
    {
        foreach (var group in groups.OrderBy(g => g.Stake).ThenBy(g => g.Minutes))
        {
            await using var find = sql(
                $"""
                SELECT {TableColumns} FROM game.coup_table AS t
                 WHERE t.game_id = $1 AND t.kind = 1 AND t.stake = $2 AND t.minutes = $3 AND t.closed_at IS NULL AND t.phase = 0
                   AND (SELECT count(*) FROM game.coup_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL) = 1
                   AND NOT EXISTS (SELECT 1 FROM game.coup_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL AND s.player_id = $4)
                 ORDER BY t.id
                 LIMIT 1
                 FOR UPDATE SKIP LOCKED
                """);
            find.Parameters.Add(Smallint(GameId));
            find.Parameters.Add(Bigint(group.Stake));
            find.Parameters.Add(Smallint(group.Minutes));
            find.Parameters.Add(Bigint(playerId));
            CoUpTableRow? table;
            await using (var reader = await find.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                table = await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadTable(reader) : null;
            }

            // Locked now: what it holds is read again as committed — a table filled meanwhile is passed over.
            if (table is not null && (await ReadSeatsAsync(sql, table.Id, cancellationToken).ConfigureAwait(false)).Count == 1)
            {
                return table;
            }
        }

        return null;
    }

    private async Task<CoUpTableRow> OpenTableAsync(Sql sql, CoUpTableKind kind, string? code, CoUpGroup group, CancellationToken cancellationToken)
    {
        await using var insert = sql(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            INSERT INTO game.coup_table AS t (game_id, kind, code, stake, minutes, phase, phase_at, phase_until)
            SELECT $1, $2, $3, $4, $5, 0, clock.at, clock.at + $6 * interval '1 millisecond' FROM clock
            RETURNING {TableColumns}
            """);
        insert.Parameters.Add(Smallint(GameId));
        insert.Parameters.Add(Smallint((short)kind));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)code ?? DBNull.Value });
        insert.Parameters.Add(Bigint(group.Stake));
        insert.Parameters.Add(Smallint(group.Minutes));
        insert.Parameters.Add(Bigint(Milliseconds(CoUpTiming.WaitOf(kind))));
        await using var reader = await insert.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadTable(reader)
            : throw new InvalidOperationException("A Co Up table was not made.");
    }

    /// <summary>The player sits at the locked, waiting table: the first is its host; ready at once when its auto-ready is on.</summary>
    private static async Task SitAtAsync(Sql sql, CoUpTableRow table, long playerId, CancellationToken cancellationToken)
    {
        var seats = await ReadSeatsAsync(sql, table.Id, cancellationToken).ConfigureAwait(false);
        if (seats.Count >= 2 || table.Phase != CoUpPhase.Waiting)
        {
            throw new RefusedException(CoUpRefusal.Full);
        }

        var autoReady = await AutoReadyAsync(sql, playerId, cancellationToken).ConfigureAwait(false);
        await using (var insert = sql(
            """
            INSERT INTO game.coup_seat (table_id, player_id, host, ready, auto_rematch, joined_at, last_seen_at)
            VALUES ($1, $2, $3, $4, false, clock_timestamp(), clock_timestamp())
            """))
        {
            insert.Parameters.Add(Bigint(table.Id));
            insert.Parameters.Add(Bigint(playerId));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = seats.Count == 0 });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = autoReady });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var clock = await ReadClockAsync(sql, cancellationToken).ConfigureAwait(false);
        await ArrangeWaitingAsync(sql, table, await ReadSeatsAsync(sql, table.Id, cancellationToken).ConfigureAwait(false), clock,
            restart: seats.Count == 0, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A waiting table after its seats changed: nobody — it closes; one player — it waits for an opponent (the wait starts again when
    /// <paramref name="restart"/>); two — both ready, they confirm (phase 9); otherwise the not-ready one has the ready window.
    /// </summary>
    private static async Task ArrangeWaitingAsync(Sql sql, CoUpTableRow table, IReadOnlyList<CoUpSeatRow> seats, DateTimeOffset clock, bool restart, CancellationToken cancellationToken)
    {
        if (seats.Count == 0)
        {
            await using var close = sql("UPDATE game.coup_table SET seq = seq + 1, closed_at = clock_timestamp(), phase = 0, phase_until = NULL WHERE id = $1");
            close.Parameters.Add(Bigint(table.Id));
            await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        if (seats.Count == 2 && seats.All(s => s.Ready))
        {
            await using (var unconfirm = sql("UPDATE game.coup_seat SET confirmed = false WHERE table_id = $1 AND left_at IS NULL"))
            {
                unconfirm.Parameters.Add(Bigint(table.Id));
                await unconfirm.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await SetPhaseAsync(sql, table.Id, CoUpPhase.Confirming, clock, clock + CoUpTiming.Confirm, cancellationToken).ConfigureAwait(false);
            return;
        }

        var until = seats.Count == 2
            ? clock + CoUpTiming.ReadyWindow
            : restart || table.Phase != CoUpPhase.Waiting || table.PhaseUntil is null ? clock + CoUpTiming.WaitOf(table.Kind) : table.PhaseUntil.Value;
        await SetPhaseAsync(sql, table.Id, CoUpPhase.Waiting, table.Phase == CoUpPhase.Waiting && !restart && seats.Count == 1 ? table.PhaseAt : clock, until, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Ends the players' seats at the table with a reason; the one who stays becomes host and waits again.</summary>
    private static async Task LeaveSeatsAsync(Sql sql, CoUpTableRow table, IReadOnlyList<CoUpSeatRow> seats, IReadOnlyCollection<long> leaving, CoUpLeave reason,
        DateTimeOffset clock, CancellationToken cancellationToken)
    {
        await using (var end = sql("UPDATE game.coup_seat SET left_at = clock_timestamp(), left_reason = $3 WHERE table_id = $1 AND player_id = ANY ($2) AND left_at IS NULL"))
        {
            end.Parameters.Add(Bigint(table.Id));
            end.Parameters.Add(Bigints(leaving));
            end.Parameters.Add(Smallint((short)reason));
            await end.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var staying = seats.Where(s => !leaving.Contains(s.PlayerId)).ToList();
        if (staying.Count == 1 && !staying[0].Host)
        {
            await SetSeatAsync(sql, table.Id, staying[0].PlayerId, "host = true", cancellationToken).ConfigureAwait(false);
        }

        // Somebody new will sit: the one who stays is ready again by its own setting, and a new pairing draws who moves first.
        foreach (var seat in staying)
        {
            var ready = await AutoReadyAsync(sql, seat.PlayerId, cancellationToken).ConfigureAwait(false);
            await SetSeatAsync(sql, table.Id, seat.PlayerId, ready ? "ready = true, confirmed = false, rematch = 0" : "ready = false, confirmed = false, rematch = 0", cancellationToken)
                .ConfigureAwait(false);
        }

        await using (var clear = sql("UPDATE game.coup_table SET next_red = NULL, seq = seq + 1 WHERE id = $1 AND next_red IS NOT NULL"))
        {
            clear.Parameters.Add(Bigint(table.Id));
            await clear.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // The client goes from showing a result (5) only to finished (6): the one who stays sees it end there, then waits (the driver).
        if (table.Phase == CoUpPhase.Result && staying.Count > 0)
        {
            await SetPhaseAsync(sql, table.Id, CoUpPhase.Finished, clock, clock + CoUpTiming.Finish, cancellationToken).ConfigureAwait(false);
            return;
        }

        await ArrangeWaitingAsync(sql, table with { Phase = table.Phase is CoUpPhase.Waiting ? table.Phase : CoUpPhase.Result }, await ReadSeatsAsync(sql, table.Id, cancellationToken).ConfigureAwait(false),
            clock, restart: true, cancellationToken).ConfigureAwait(false);
    }

    private static async Task SetPhaseAsync(Sql sql, long tableId, CoUpPhase phase, DateTimeOffset at, DateTimeOffset? until, CancellationToken cancellationToken)
    {
        await using var update = sql("UPDATE game.coup_table SET phase = $2, phase_at = $3, phase_until = $4, seq = seq + 1 WHERE id = $1 AND closed_at IS NULL");
        update.Parameters.Add(Bigint(tableId));
        update.Parameters.Add(Smallint((short)phase));
        update.Parameters.Add(At(at));
        update.Parameters.Add(AtOrNull(until));
        if (await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Co Up table {tableId} is closed or gone.");
        }
    }

    private static async Task SetSeatAsync(Sql sql, long tableId, long playerId, string assignments, CancellationToken cancellationToken)
    {
        await using var update = sql($"UPDATE game.coup_seat SET {assignments} WHERE table_id = $1 AND player_id = $2 AND left_at IS NULL");
        update.Parameters.Add(Bigint(tableId));
        update.Parameters.Add(Bigint(playerId));
        if (await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new RefusedException(CoUpRefusal.NotSeated);
        }
    }

    /// <summary>The player's table locked, with its open seats and the database's clock; a player seated nowhere is refused.</summary>
    private async Task<(CoUpTableRow Table, IReadOnlyList<CoUpSeatRow> Seats, DateTimeOffset Clock)> LockSeatTableAsync(Sql sql, long playerId, CancellationToken cancellationToken)
    {
        var tableId = await ReadSeatTableAsync(sql, playerId, cancellationToken).ConfigureAwait(false) ?? throw new RefusedException(CoUpRefusal.NotSeated);
        var table = await LockTableAsync(sql, tableId, cancellationToken).ConfigureAwait(false) ?? throw new RefusedException(CoUpRefusal.NotSeated);
        var seats = await ReadSeatsAsync(sql, tableId, cancellationToken).ConfigureAwait(false);
        if (seats.All(s => s.PlayerId != playerId))
        {
            throw new RefusedException(CoUpRefusal.NotSeated);
        }

        return (table, seats, await ReadClockAsync(sql, cancellationToken).ConfigureAwait(false));
    }

    private async Task<CoUpTableRow?> LockTableAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        await using var read = sql($"SELECT {TableColumns} FROM game.coup_table AS t WHERE t.id = $1 AND t.game_id = $2 AND t.closed_at IS NULL FOR UPDATE");
        read.Parameters.Add(Bigint(tableId));
        read.Parameters.Add(Smallint(GameId));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadTable(reader) : null;
    }

    private async Task<long?> ReadSeatTableAsync(Sql sql, long playerId, CancellationToken cancellationToken)
    {
        await using var read = sql(
            "SELECT s.table_id FROM game.coup_seat AS s JOIN game.coup_table AS t ON t.id = s.table_id WHERE s.player_id = $1 AND s.left_at IS NULL AND t.game_id = $2");
        read.Parameters.Add(Bigint(playerId));
        read.Parameters.Add(Smallint(GameId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
    }

    private static async Task<IReadOnlyList<CoUpSeatRow>> ReadSeatsAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        await using var read = sql($"SELECT {SeatColumns} FROM game.coup_seat AS s WHERE s.table_id = $1 AND s.left_at IS NULL ORDER BY s.id");
        read.Parameters.Add(Bigint(tableId));
        var seats = new List<CoUpSeatRow>();
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            seats.Add(new CoUpSeatRow(
                reader.GetInt64(0), reader.GetInt64(1), reader.GetBoolean(2), reader.GetBoolean(3), reader.GetBoolean(4), reader.GetInt16(5),
                reader.GetBoolean(6), reader.GetFieldValue<DateTimeOffset>(7), reader.GetFieldValue<DateTimeOffset>(8)));
        }

        return seats;
    }

    private static async Task<bool> AutoReadyAsync(Sql sql, long playerId, CancellationToken cancellationToken)
    {
        await using var read = sql("SELECT auto_ready FROM game.coup_setting WHERE player_id = $1");
        read.Parameters.Add(Bigint(playerId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as bool? ?? true;
    }

    private static async Task<long> MainBalanceAsync(Sql sql, long playerId, CancellationToken cancellationToken)
    {
        await using var read = sql($"SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account WHERE kind = {(int)AccountKind.PlayerMain} AND owner_id = $1 AND asset = 1");
        read.Parameters.Add(Bigint(playerId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long balance ? balance : 0;
    }

    /// <summary>Names, main balances and what the table's live round holds of each player (ten stakes).</summary>
    private static async Task<IReadOnlyDictionary<long, CoUpPlayerRow>> ReadPlayersAsync(Sql sql, long[] ids, CoUpRoundRow? round, CancellationToken cancellationToken)
    {
        var players = new Dictionary<long, CoUpPlayerRow>();
        if (ids.Length == 0)
        {
            return players;
        }

        await using var read = sql(
            $"""
            SELECT p.id, p.display_name, coalesce((SELECT sum(a.balance) FROM ledger.account AS a WHERE a.kind = {(int)AccountKind.PlayerMain} AND a.owner_id = p.id AND a.asset = 1), 0)::bigint
              FROM identity.player AS p WHERE p.id = ANY ($1)
            """);
        read.Parameters.Add(Bigints(ids));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var id = reader.GetInt64(0);
            var held = round is { Status: CoUpRoundStatus.Playing or CoUpRoundStatus.Ended } && round.SideOf(id) is not null ? checked(10 * round.Stake) : 0;
            players[id] = new CoUpPlayerRow(id, reader.GetString(1), reader.GetInt64(2), held);
        }

        return players;
    }

    /// <summary>What the narrators must tell moved: the table's counter, in this transaction.</summary>
    private static async Task BumpAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        await using var command = sql("UPDATE game.coup_table SET seq = seq + 1 WHERE id = $1");
        command.Parameters.Add(Bigint(tableId));
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Co Up table {tableId} is gone.");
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
    private async Task<CoUpAnswer> CommandAsync(Func<Sql, CancellationToken, Task<CoUpAnswer>> work, CancellationToken cancellationToken)
    {
        try
        {
            return await PlainAsync(work, cancellationToken).ConfigureAwait(false);
        }
        catch (RefusedException refused)
        {
            return CoUpAnswer.Refused(refused.Refusal);
        }
    }

    private static async Task<DateTimeOffset> ReadClockAsync(Sql sql, CancellationToken cancellationToken)
    {
        await using var read = sql("SELECT clock_timestamp()");
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is DateTime at
            ? new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc))
            : throw new InvalidOperationException("The database has no clock.");
    }

    private static CoUpTableRow ReadTable(NpgsqlDataReader reader) => new(
        reader.GetInt64(0),
        (CoUpTableKind)reader.GetInt16(1),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        reader.GetInt64(3),
        reader.GetInt16(4),
        (CoUpPhase)reader.GetInt16(5),
        reader.GetFieldValue<DateTimeOffset>(6),
        reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7),
        reader.IsDBNull(8) ? null : reader.GetInt64(8),
        reader.GetInt64(9));

    private static void AddLease(NpgsqlCommand command, CoUpLease lease)
    {
        command.Parameters.Add(Uuid(lease.HolderId));
        command.Parameters.Add(Bigint(lease.Epoch));
    }

    private static long Milliseconds(TimeSpan span) => checked((long)span.TotalMilliseconds);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter BigintOrNull(long? value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value is { } v ? v : DBNull.Value };

    private static NpgsqlParameter SmallintOrNull(short? value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value is { } v ? v : DBNull.Value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter TextOrNull(string? value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Uuid(Guid value) => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value };

    private static NpgsqlParameter At(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter AtOrNull(DateTimeOffset? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value is { } at ? at : DBNull.Value };

    private static NpgsqlParameter Bigints(IEnumerable<long> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = values.ToArray() };

    /// <summary>A command refused under the locks: the work rolls back and the caller is told why.</summary>
    private sealed class RefusedException(CoUpRefusal refusal) : Exception($"Refused: {refusal}.")
    {
        public CoUpRefusal Refusal { get; } = refusal;
    }

    /// <summary>A transition of the driver did not apply: the table or round is not where it was seen, or the lease is not held. Nothing is written.</summary>
    private sealed class TransitionRefusedException() : Exception("The Co Up transition did not apply.");
}
