using System.Buffers;
using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Tables;

// Who sits where (docs/THIET-KE-P6.md §5.8): single statements. A seat is ADDED database first — "one table per account"
// and "one player per place" are the unique indexes of game.card_seat, not a check made first — and ENDED by its row's id.
public sealed partial class CardTableStore
{
    /// <summary>Notices one read of a player's standing carries at most, oldest first: the rest come with the next read.</summary>
    public const int MostNoticesARead = 32;

    /// <summary>The most tables one read of a game's open tables names (<see cref="ReadTablesAsync"/>): the lobby lists no more.</summary>
    public const int MostTablesListed = 300;

    public async Task<TableOpening> OpenTableAsync(SlotClaim claim, int gameId, long stake, int seats, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentOutOfRangeException.ThrowIfLessThan(stake, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(stake, MoneyLimits.MaxAbsoluteAmount);
        ArgumentOutOfRangeException.ThrowIfLessThan(seats, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(seats, MostSeats);

        // Asked for apart from the statement: a connection that could not be had means nothing was sent — and so does a
        // caller that has stopped waiting by now (a pooled connection is handed over without a look at the token).
        NpgsqlConnection connection;
        try
        {
            connection = await OpenToSendAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsNoAnswer(ex, cancellationToken))
        {
            return new TableOpening.Unavailable();
        }

        await using (connection.ConfigureAwait(false))
        {
            try
            {
                await using var command = new NpgsqlCommand(
                    $"""
                    INSERT INTO game.card_table (game_id, host_slot, host_epoch, stake, seats)
                    SELECT $4, $1, $2, $5, $6
                     WHERE {Fence("$1", "$2", "$3")}
                    RETURNING id
                    """,
                    connection)
                {
                    CommandTimeout = Seconds(Quick),
                };
                AddClaim(command.Parameters, claim);
                command.Parameters.Add(Smallint(gameId));
                command.Parameters.Add(Bigint(stake));
                command.Parameters.Add(Smallint(seats));
                return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long id
                    ? new TableOpening.Opened(id)
                    : new TableOpening.Fenced();
            }
            catch (PostgresException ex) when (RefusedTheStatement(ex))
            {
                return new TableOpening.Unavailable();
            }
            catch (Exception ex) when (IsNoAnswer(ex, cancellationToken))
            {
                // Sent, and no answer: the row may or may not exist, and nobody knows its id.
                return new TableOpening.Unknown();
            }
        }
    }

    public async Task<Seating> SeatAsync(SlotClaim claim, SeatKey seat, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentOutOfRangeException.ThrowIfNegative(seat.Seat);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(seat.Seat, MostSeats);

        NpgsqlConnection connection;
        try
        {
            // The player's table stack, before the row: an account opened for a seat that is then refused is an empty
            // account, a row written without its account would be a seat no hold can take.
            await EnsureTableStackAsync(seat.PlayerId, cancellationToken).ConfigureAwait(false);
            connection = await OpenToSendAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsNoAnswer(ex, cancellationToken))
        {
            return new Seating.Unavailable();
        }

        await using (connection.ConfigureAwait(false))
        {
            try
            {
                await using var command = new NpgsqlCommand(SeatSql, connection) { CommandTimeout = Seconds(Quick) };
                AddClaim(command.Parameters, claim);
                command.Parameters.Add(Bigint(seat.TableId));
                command.Parameters.Add(Smallint(seat.Seat));
                command.Parameters.Add(Bigint(seat.PlayerId));
                return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long row
                    ? new Seating.Seated(row)
                    : new Seating.TableNotOpen();
            }
            catch (PostgresException ex) when (ex is { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "uq_card_seat_player" })
            {
                return new Seating.SeatedElsewhere();
            }
            catch (PostgresException ex) when (ex is { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "uq_card_seat_place" })
            {
                return new Seating.PlaceTaken();
            }
            catch (PostgresException ex) when (RefusedTheStatement(ex))
            {
                return new Seating.Unavailable();
            }
            catch (Exception ex) when (IsNoAnswer(ex, cancellationToken))
            {
                return new Seating.Unknown();
            }
        }
    }

    /// <summary>
    /// A connection for a statement that is NOT idempotent, with the caller still waiting at the last instant before the
    /// statement is sent: a failure here — the connection, or a token cancelled meanwhile (a socket that ended) — is
    /// "nothing was sent", told as "unavailable"; from the statement on, every lost answer is "unknown".
    /// </summary>
    private async Task<NpgsqlConnection> OpenToSendAsync(CancellationToken cancellationToken)
    {
        var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }

        return connection;
    }

    // $1 slot · $2 epoch · $3 incarnation · $4 table · $5 seat · $6 player. The table's row is read FOR SHARE, as a hold
    // reads it: whoever closes the table waits for this seat, and every seat after the close finds the table closed — a
    // sweep that closes a slot's tables and then ends their seats leaves no seat behind.
    private static readonly string SeatSql = $"""
        INSERT INTO game.card_seat (table_id, seat, player_id)
        SELECT open.id, $5, $6
          FROM (SELECT t.id
                  FROM game.card_table AS t
                 WHERE t.id = $4 AND t.status = 1 AND t.host_slot = $1 AND t.host_epoch = $2
                   FOR SHARE) AS open
         WHERE {Fence("$1", "$2", "$3")}
        RETURNING id
        """;

    /// <summary>
    /// The server ANSWERED the statement with a failure that passes — a lock it could not have, a statement that ran out
    /// of time, a deadlock: an ERROR, raised while the statement ran, so its one implicit transaction wrote nothing. Not a
    /// session that was ended under it (FATAL): the server says that right after a commit became durable, too.
    /// </summary>
    private static bool RefusedTheStatement(PostgresException exception) =>
        DatabaseErrors.IsTransient(exception) && exception.InvariantSeverity == "ERROR";

    /// <summary>The player's table stack exists: found by one read, and opened (with 0, idempotent) the first time the player ever sits down.</summary>
    private async Task EnsureTableStackAsync(long playerId, CancellationToken cancellationToken)
    {
        await using (var find = dataSource.CreateCommand(PostgresLedger.AccountLookupSql(PostgresLedger.AccountColumn.Id, playerId), Quick))
        {
            PostgresLedger.AddAccountLookupParameters(find, AccountKind.PlayerTableStack, playerId);
            if (await find.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long)
            {
                return;
            }
        }

        await ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, playerId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<StoreAnswer<bool>> EndSeatAsync(long seatRowId, CancellationToken cancellationToken)
    {
        // ONE statement ends a sitting of the hold model. A sitting of the table stack it only READS — open, and whose: it
        // ends with its cash-out, in the ledger transaction that moves its chips (T4, docs/THIET-KE-VI-BAN.md §3).
        var read = await AskAsync(
            EndSeatSql,
            Quick,
            parameters => parameters.Add(Bigint(seatRowId)),
            async (reader, token) => await reader.ReadAsync(token).ConfigureAwait(false)
                ? (Ended: reader.GetBoolean(0), StackOpen: reader.GetBoolean(1), Player: reader.GetInt64(2))
                : (Ended: false, StackOpen: false, Player: 0L),
            cancellationToken).ConfigureAwait(false);
        return read switch
        {
            StoreAnswer<(bool Ended, bool StackOpen, long Player)>.Done { Value.StackOpen: true } sitting =>
                await EndStackSittingAsync(seatRowId, sitting.Value.Player, cancellationToken).ConfigureAwait(false),
            StoreAnswer<(bool Ended, bool StackOpen, long Player)>.Done sitting => new StoreAnswer<bool>.Done(sitting.Value.Ended),
            _ => new StoreAnswer<bool>.Unavailable(),
        };
    }

    // $1 sitting. Ended here when its table is of the hold model; only read — open, and whose — when of the table stack.
    private static readonly string EndSeatSql = $"""
        WITH sitting AS (
            SELECT s.id, s.player_id, s.left_at IS NULL AS is_open, g.money_model
              FROM game.card_seat AS s
              JOIN game.card_table AS t ON t.id = s.table_id
              JOIN game.card_game AS g ON g.game_id = t.game_id
             WHERE s.id = $1
        ), ended AS (
            UPDATE game.card_seat AS s
               SET left_at = clock_timestamp()
              FROM sitting
             WHERE s.id = sitting.id AND s.left_at IS NULL AND sitting.money_model = {(short)CardMoneyModel.HoldPerRound}
            RETURNING s.id
        )
        SELECT EXISTS (SELECT 1 FROM ended), sitting.is_open AND sitting.money_model = {(short)CardMoneyModel.TableStack}, sitting.player_id
          FROM sitting
        """;

    /// <summary>Ends the row alone: a sitting of the table stack whose cash-out has nothing to move, or nothing YET.</summary>
    private Task<StoreAnswer<bool>> EndRowAsync(long seatRowId, CancellationToken cancellationToken) =>
        AskAsync(
            "UPDATE game.card_seat AS s SET left_at = clock_timestamp() WHERE s.id = $1 AND s.left_at IS NULL RETURNING s.id",
            Quick,
            parameters => parameters.Add(Bigint(seatRowId)),
            async (reader, token) => await reader.ReadAsync(token).ConfigureAwait(false),
            cancellationToken);

    public Task<StoreAnswer<bool>> CloseTableAsync(long tableId, CancellationToken cancellationToken) =>
        AskAsync(
            "UPDATE game.card_table AS t SET status = 2, closed_at = clock_timestamp() WHERE t.id = $1 AND t.status = 1 RETURNING t.id",
            Quick,
            parameters => parameters.Add(Bigint(tableId)),
            async (reader, token) => await reader.ReadAsync(token).ConfigureAwait(false),
            cancellationToken);

    public Task<StoreAnswer<long>> RecordReportAsync(TableReport report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        return AskAsync(
            "INSERT INTO game.card_report (table_id, round_id, reporter_id, seated) VALUES ($1, $2, $3, $4) RETURNING id",
            Quick,
            parameters =>
            {
                parameters.Add(Bigint(report.TableId));
                parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint, Value = report.RoundId is { } round ? round : DBNull.Value });
                parameters.Add(Bigint(report.ReporterId));
                parameters.Add(Json(EncodeSeated(report.Seated)));
            },
            ReadLongAsync,
            cancellationToken);
    }

    private static string EncodeSeated(ImmutableArray<SeatKey> seated)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartArray();
            foreach (var seat in seated.IsDefault ? [] : seated)
            {
                json.WriteStartObject();
                json.WriteNumber("seat", seat.Seat);
                json.WriteNumber("player", seat.PlayerId);
                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public Task<StoreAnswer<PlayerStanding>> ReadStandingAsync(long playerId, CancellationToken cancellationToken) =>
        AskAsync(
            StandingSql,
            Read,
            parameters =>
            {
                parameters.Add(Bigint(playerId));
                parameters.Add(Integer(MostNoticesARead));
            },
            async (reader, token) =>
            {
                if (!await reader.ReadAsync(token).ConfigureAwait(false)
                    || await reader.IsDBNullAsync(0, token).ConfigureAwait(false)
                    || await reader.IsDBNullAsync(2, token).ConfigureAwait(false))
                {
                    // Sign-up opens the main account and the safe with the player, in one transaction.
                    throw new LedgerInvariantViolationException($"Player {playerId} has no main account or no safe: where it stands with the tables cannot be told.");
                }

                var balances = new PlayerBalances(playerId, reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3));
                var seat = await reader.IsDBNullAsync(5, token).ConfigureAwait(false)
                    ? null
                    : new SeatRow(
                        reader.GetInt64(5),
                        new SeatKey(reader.GetInt64(6), reader.GetInt16(7), playerId),
                        reader.GetInt16(8),
                        reader.GetInt64(9),
                        reader.GetInt16(10),
                        reader.GetInt16(11),
                        reader.GetInt64(12));
                var ids = await reader.IsDBNullAsync(13, token).ConfigureAwait(false) ? [] : await reader.GetFieldValueAsync<long[]>(13, token).ConfigureAwait(false);
                var bodies = await reader.IsDBNullAsync(14, token).ConfigureAwait(false) ? [] : await reader.GetFieldValueAsync<string[]>(14, token).ConfigureAwait(false);
                return new PlayerStanding(balances, reader.GetInt64(4), seat, [.. ids.Zip(bodies, (id, body) => new PlayerNotice(id, body))]);
            },
            cancellationToken);

    // $1 player · $2 notices at most. ONE statement — one snapshot for the two balances, the table stack, the open seat
    // (at most one: uq_card_seat_player) and the notices not shown yet, oldest first.
    private static readonly string StandingSql = $"""
        SELECT a.main, a.main_seq, a.safe, a.safe_seq, coalesce(a.stack, 0),
               s.id, s.table_id, s.seat, t.game_id, t.stake, t.seats, t.host_slot, t.host_epoch,
               n.ids, n.bodies
          FROM (SELECT max(acc.balance) FILTER (WHERE acc.kind = {(short)AccountKind.PlayerMain}) AS main,
                       max(acc.entry_seq) FILTER (WHERE acc.kind = {(short)AccountKind.PlayerMain}) AS main_seq,
                       max(acc.balance) FILTER (WHERE acc.kind = {(short)AccountKind.PlayerSafe}) AS safe,
                       max(acc.entry_seq) FILTER (WHERE acc.kind = {(short)AccountKind.PlayerSafe}) AS safe_seq,
                       max(acc.balance) FILTER (WHERE acc.kind = {(short)AccountKind.PlayerTableStack}) AS stack
                  FROM ledger.account AS acc
                 WHERE acc.kind IN ({(short)AccountKind.PlayerMain}, {(short)AccountKind.PlayerSafe}, {(short)AccountKind.PlayerTableStack})
                   AND acc.owner_id = $1 AND acc.asset = 1) AS a
          LEFT JOIN (game.card_seat AS s JOIN game.card_table AS t ON t.id = s.table_id)
                 ON s.player_id = $1 AND s.left_at IS NULL
          LEFT JOIN LATERAL (SELECT array_agg(pending.id ORDER BY pending.id) AS ids, array_agg(pending.body ORDER BY pending.id) AS bodies
                               FROM (SELECT p.id, p.body
                                       FROM game.player_notice AS p
                                      WHERE p.player_id = $1 AND p.shown_at IS NULL
                                      ORDER BY p.id
                                      LIMIT $2) AS pending) AS n ON true
        """;

    public Task<StoreAnswer<int>> MarkNoticesShownAsync(ImmutableArray<long> noticeIds, CancellationToken cancellationToken) =>
        noticeIds.IsDefaultOrEmpty
            ? Task.FromResult<StoreAnswer<int>>(new StoreAnswer<int>.Done(0))
            : AskAsync(
                """
                WITH shown AS (
                    UPDATE game.player_notice AS p SET shown_at = clock_timestamp() WHERE p.id = ANY($1) AND p.shown_at IS NULL RETURNING p.id
                )
                SELECT count(*) FROM shown
                """,
                Quick,
                parameters => parameters.Add(Bigints(noticeIds)),
                async (reader, token) => checked((int)await ReadLongAsync(reader, token).ConfigureAwait(false)),
                cancellationToken);

    public Task<StoreAnswer<ImmutableArray<TableCount>>> ReadTablesAsync(int gameId, CancellationToken cancellationToken) =>
        AskAsync(
            $"""
            SELECT t.id, t.stake, t.seats, t.host_slot, count(s.id)
              FROM game.card_table AS t
              LEFT JOIN game.card_seat AS s ON s.table_id = t.id AND s.left_at IS NULL
             WHERE t.status = 1 AND t.game_id = $1
             GROUP BY t.id
             ORDER BY t.stake, t.id
             LIMIT {MostTablesListed}
            """,
            Read,
            parameters => parameters.Add(Smallint(gameId)),
            async (reader, token) =>
            {
                var tables = ImmutableArray.CreateBuilder<TableCount>();
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    tables.Add(new TableCount(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt16(2), reader.GetInt16(3), checked((int)reader.GetInt64(4))));
                }

                return tables.ToImmutable();
            },
            cancellationToken);

    public Task<StoreAnswer<ImmutableArray<PoolCount>>> ReadPoolsAsync(int gameId, CancellationToken cancellationToken) =>
        AskAsync(
            """
            SELECT t.stake, t.seats, count(*)
              FROM game.card_seat AS s
              JOIN game.card_table AS t ON t.id = s.table_id
             WHERE s.left_at IS NULL AND t.status = 1 AND t.game_id = $1
             GROUP BY t.stake, t.seats
             ORDER BY t.stake, t.seats
            """,
            Read,
            parameters => parameters.Add(Smallint(gameId)),
            async (reader, token) =>
            {
                var pools = ImmutableArray.CreateBuilder<PoolCount>();
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    pools.Add(new PoolCount(reader.GetInt64(0), reader.GetInt16(1), checked((int)reader.GetInt64(2))));
                }

                return pools.ToImmutable();
            },
            cancellationToken);
}
