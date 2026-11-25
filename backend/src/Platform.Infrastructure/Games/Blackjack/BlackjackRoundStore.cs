using System.Data;
using System.Text.Json;
using Games.Blackjack;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Blackjack;

/// <summary>
/// Blackjack's rooms, seats and rounds in the database — the round IS its rows (docs/THIET-KE-BLACKJACK.md §4-6). Any host takes a
/// player's command and one host drives the clock; both write the same way: the accounts locked first, by id ascending, then the
/// room's row, then the round read and moved by a conditional UPDATE checked to touch one row (CLAUDE.md rules 11, 18), its rules
/// (<see cref="Round"/>) asked on what was read under those locks, and everything — the rows, what is told, the ledger's entries —
/// one transaction. What the room is told is a row of that transaction: no frame can say what did not commit (rule 19).
/// </summary>
public sealed partial class BlackjackRoundStore(NpgsqlDataSource dataSource, PostgresLedger ledger, short gameId)
{
    /// <summary>The lease's statements and the short reads: one row by its key, bounded as the other games' are.</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>A seat not refreshed for this long, with nothing at stake, ends: its socket and its host are gone.</summary>
    public static readonly TimeSpan SeatKept = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>The Blackjack version whose rounds these are: the client's gid.</summary>
    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    /// <summary>A command on the transaction at hand: the ledger's, or a plain one for what moves no money.</summary>
    private delegate NpgsqlCommand Sql(string text);

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The lease, when it has run out, is this host's already, or was offered.</summary>
    public async Task<BlackjackLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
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
            ? new BlackjackLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(BlackjackLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            "UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(BlackjackLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            "UPDATE game.lease AS l SET offered = true WHERE l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2 AND l.expires_at > clock_timestamp()",
            QuickStatement);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Seats
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Sits a player at a room — the seat it already has there, or the lowest free one. Null when the table is full, or when the
    /// player is at another room with money still in its round; a seat elsewhere with nothing at stake ends first.
    /// </summary>
    public Task<int?> SitAsync(short room, long playerId, string displayName, long gold, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(displayName);
        return PlainAsync<int?>(
            async (sql, token) =>
            {
                // 🔴 Both rooms, ascending, before anything is decided: a bet holds its room until it commits, so with that room's lock what it has at stake is known, and
                // a bet that comes after finds the seat gone. With this room's alone, a bet under way was not seen and its player lost the seat under it.
                var (seen, _) = await ReadSeatOfAsync(sql, playerId, token).ConfigureAwait(false);
                foreach (var locked in new[] { room, seen ?? room }.Distinct().Order())
                {
                    await LockRoomAsync(sql, locked, token).ConfigureAwait(false);
                }

                var (otherRoom, seat) = await ReadSeatOfAsync(sql, playerId, token).ConfigureAwait(false);
                if (otherRoom is { } moved && moved != room && moved != seen)
                {
                    // Its other socket sat elsewhere meanwhile: this join does not win that.
                    return null;
                }

                if (otherRoom == room)
                {
                    await using var touch = sql("UPDATE game.blackjack_seat SET last_seen_at = clock_timestamp() WHERE game_id = $1 AND player_id = $2 AND left_at IS NULL");
                    touch.Parameters.Add(Smallint(GameId));
                    touch.Parameters.Add(Bigint(playerId));
                    await touch.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    return seat;
                }

                if (otherRoom is { } elsewhere)
                {
                    // A sitting there that ends tells that room.
                    if (await HasStakeAsync(sql, elsewhere, playerId, token).ConfigureAwait(false))
                    {
                        return null;
                    }

                    await EndSeatAsync(sql, elsewhere, playerId, token).ConfigureAwait(false);
                }

                short? free = null;
                await using (var places = sql(
                    """
                    SELECT min(place)
                      FROM generate_series(0, 4) AS place
                     WHERE NOT EXISTS (SELECT 1 FROM game.blackjack_seat AS s
                                        WHERE s.game_id = $1 AND s.room = $2 AND s.seat = place AND s.left_at IS NULL)
                    """))
                {
                    places.Parameters.Add(Smallint(GameId));
                    places.Parameters.Add(Smallint(room));
                    if (await places.ExecuteScalarAsync(token).ConfigureAwait(false) is int place)
                    {
                        free = (short)place;
                    }
                }

                if (free is not { } taken)
                {
                    return null;
                }

                await using (var insert = sql("INSERT INTO game.blackjack_seat (game_id, room, seat, player_id, display_name) VALUES ($1, $2, $3, $4, $5)"))
                {
                    insert.Parameters.Add(Smallint(GameId));
                    insert.Parameters.Add(Smallint(room));
                    insert.Parameters.Add(Smallint(taken));
                    insert.Parameters.Add(Bigint(playerId));
                    insert.Parameters.Add(Text(displayName));
                    await insert.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                await TellAsync(sql, room, new BlackjackTold(BlackjackToldKind.PlayerJoined) { PlayerId = playerId, DisplayName = displayName, Gold = gold, Seat = taken }, token).ConfigureAwait(false);
                return taken;
            },
            cancellationToken);
    }

    /// <summary>A leave: false while the player's money is in the room's round (the sitting stays), true once its sitting is over.</summary>
    public Task<bool> LeaveAsync(short room, long playerId, CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                await LockRoomAsync(sql, room, token).ConfigureAwait(false);
                if (await HasStakeAsync(sql, room, playerId, token).ConfigureAwait(false))
                {
                    return false;
                }

                await EndSeatAsync(sql, room, playerId, token).ConfigureAwait(false);
                return true;
            },
            cancellationToken);

    /// <summary>The room the player sits at, or null.</summary>
    public async Task<short?> ReadSeatRoomAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT room FROM game.blackjack_seat WHERE game_id = $1 AND player_id = $2 AND left_at IS NULL", QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Bigint(playerId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is short room ? room : null;
    }

    /// <summary>The room's live round, or null: what a command names. Whether the command applies to it is decided under the locks, on the round itself.</summary>
    public async Task<long?> ReadLiveRoundAsync(short room, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT id FROM game.blackjack_round WHERE game_id = $1 AND room = $2 AND status NOT IN (6, 8) ORDER BY id DESC LIMIT 1",
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(room));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long id ? id : null;
    }

    /// <summary>The players this host still watches: their seats stay.</summary>
    public async Task TouchSeatsAsync(IReadOnlyCollection<long> players, CancellationToken cancellationToken)
    {
        if (players.Count == 0)
        {
            return;
        }

        await using var command = dataSource.CreateCommand(
            "UPDATE game.blackjack_seat SET last_seen_at = clock_timestamp() WHERE game_id = $1 AND player_id = ANY ($2) AND left_at IS NULL",
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Bigints(players));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The driver: the room's seats nobody has watched for <see cref="SeatKept"/>, with nothing at stake, end.</summary>
    public Task<int> EndStaleSeatsAsync(short room, CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                await LockRoomAsync(sql, room, token).ConfigureAwait(false);
                var stale = new List<long>();
                await using (var read = sql("SELECT player_id FROM game.blackjack_seat WHERE game_id = $1 AND room = $2 AND left_at IS NULL AND last_seen_at < clock_timestamp() - $3 * interval '1 millisecond'"))
                {
                    read.Parameters.Add(Smallint(GameId));
                    read.Parameters.Add(Smallint(room));
                    read.Parameters.Add(Bigint(Milliseconds(SeatKept)));
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        stale.Add(reader.GetInt64(0));
                    }
                }

                var ended = 0;
                foreach (var player in stale)
                {
                    if (!await HasStakeAsync(sql, room, player, token).ConfigureAwait(false))
                    {
                        await EndSeatAsync(sql, room, player, token).ConfigureAwait(false);
                        ended++;
                    }
                }

                return ended;
            },
            cancellationToken);

    // ---------------------------------------------------------------------------------------------------------------------
    // Chat and what is told
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>A chat line written at a room: told like everything else there, in its order.</summary>
    public Task PostChatAsync(short room, long playerId, string line, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(line);
        return PlainAsync(
            async (sql, token) =>
            {
                await TellAsync(sql, room, new BlackjackTold(BlackjackToldKind.Chat) { PlayerId = playerId, Words = line }, token).ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    /// <summary>What is told at <paramref name="room"/> after <paramref name="afterSeq"/>, in order.</summary>
    public async Task<IReadOnlyList<BlackjackToldRow>> ReadToldAsync(short room, long afterSeq, int limit, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT seq, body::text FROM game.blackjack_event WHERE game_id = $1 AND room = $2 AND seq > $3 ORDER BY seq LIMIT $4",
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(room));
        command.Parameters.Add(Bigint(afterSeq));
        command.Parameters.Add(Integer(limit));
        var rows = new List<BlackjackToldRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new BlackjackToldRow(reader.GetInt64(0), Read(reader.GetString(1))));
        }

        return rows;
    }

    /// <summary>The driver: what was told this long ago is no use to anybody; the rounds' own rows are their record.</summary>
    public async Task<int> ForgetToldAsync(TimeSpan olderThan, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "DELETE FROM game.blackjack_event WHERE game_id = $1 AND at < clock_timestamp() - $2 * interval '1 millisecond'",
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Bigint(Milliseconds(olderThan)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Rooms
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The look at the rooms. A room's newest round is its live round when it has one (at most one a room, uq_blackjack_round_live), else
    /// the one the room names (<c>latest_round_id</c>, written by <see cref="OpenAsync"/>, V500) — each read by an index, never by walking the
    /// rounds: a LATERAL "newest round of the room" walked the whole table for each empty room (615 ms a look on production,
    /// docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #1). The live round first, so that a round opened by code that does not name it (a host of the
    /// code before V500, during a deploy) is still found and driven; the room catches up when a driver takes the lease
    /// (<see cref="CatchUpNewestRoundsAsync"/>). An id compaction deleted reads as no round, as the walk did.
    /// </summary>
    internal const string LookAtRoomsSql =
        """
        SELECT r.room, r.stake, r.seq,
               (SELECT count(*)::int FROM game.blackjack_seat AS s WHERE s.game_id = r.game_id AND s.room = r.room AND s.left_at IS NULL),
               (SELECT count(*)::int FROM game.blackjack_seat AS s WHERE s.game_id = r.game_id AND s.room = r.room AND s.left_at IS NULL
                                                                    AND s.last_seen_at > clock_timestamp() - $2 * interval '1 millisecond'),
               latest.id, latest.status, latest.phase_ends_at <= clock_timestamp(),
               latest.id IS NULL OR coalesce(latest.ends_at <= clock_timestamp(), false),
               clock_timestamp()
          FROM game.blackjack_room AS r
          LEFT JOIN game.blackjack_round AS live ON live.game_id = r.game_id AND live.room = r.room AND live.status NOT IN (6, 8)
          LEFT JOIN game.blackjack_round AS latest ON latest.id = coalesce(live.id, r.latest_round_id)
         WHERE r.game_id = $1
         ORDER BY r.room
        """;

    /// <summary>
    /// Once, as a driver takes the lease and before it drives under it: every room names its newest round again (<c>latest_round_id</c>).
    /// A host of the code before V500 opens rounds without naming them, and during a deploy it drives on after the migration's backfill,
    /// until it gives the lease up. The rooms are locked first, in order (rule 11): an open still in flight under the old lease holds its
    /// room until it commits, and the newest is then read in the next statement's snapshot; an open that comes later finds the lease gone
    /// (its HeldBy). How many rooms had to catch up.
    /// </summary>
    public Task<int> CatchUpNewestRoundsAsync(CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                await using (var rooms = sql("SELECT room FROM game.blackjack_room WHERE game_id = $1 ORDER BY room FOR UPDATE"))
                {
                    rooms.Parameters.Add(Smallint(GameId));
                    await rooms.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                await using var update = sql(
                    """
                    UPDATE game.blackjack_room AS r SET latest_round_id = m.id
                      FROM (SELECT o.room, max(o.id) AS id FROM game.blackjack_round AS o WHERE o.game_id = $1 GROUP BY o.room) AS m
                     WHERE r.game_id = $1 AND r.room = m.room AND m.id > coalesce(r.latest_round_id, 0)
                    """);
                update.Parameters.Add(Smallint(GameId));
                return await update.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            },
            cancellationToken);

    /// <summary>Every room and its newest round, with the database's clock: the driver's and the narrator's one statement a tick.</summary>
    public async Task<BlackjackRoomsLook> LookAtRoomsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(LookAtRoomsSql, QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Bigint(Milliseconds(SeatKept)));
        var rooms = new List<BlackjackRoomLook>();
        var clock = DateTimeOffset.MinValue;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var hasRound = !reader.IsDBNull(5);
            rooms.Add(new BlackjackRoomLook(
                reader.GetInt16(0),
                reader.GetInt64(1),
                reader.GetInt64(2),
                reader.GetInt32(3),
                reader.GetInt32(4),
                hasRound ? reader.GetInt64(5) : null,
                hasRound ? (BlackjackRoundStatus)reader.GetInt16(6) : null,
                hasRound && reader.GetBoolean(7),
                reader.GetBoolean(8)));
            clock = reader.GetFieldValue<DateTimeOffset>(9);
        }

        return new BlackjackRoomsLook(rooms, clock);
    }

    /// <summary>
    /// A room as a socket joins it (202), in one snapshot of the database. 🔴 The round's statement reads <c>dealer_cards[1]</c> and no
    /// other: what is not read cannot be told.
    /// </summary>
    public async Task<BlackjackTableRead> ReadTableAsync(short room, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
        NpgsqlCommand Command(string text)
        {
            var command = new NpgsqlCommand(text, connection, transaction);
            command.CommandTimeout = (int)QuickStatement.TotalSeconds;
            return command;
        }

        long seq;
        long stake;
        await using (var read = Command("SELECT seq, stake FROM game.blackjack_room WHERE game_id = $1 AND room = $2"))
        {
            read.Parameters.Add(Smallint(GameId));
            read.Parameters.Add(Smallint(room));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Blackjack has no room {room}.");
            }

            seq = reader.GetInt64(0);
            stake = reader.GetInt64(1);
        }

        var seats = new List<BlackjackSeatRow>();
        await using (var read = Command("SELECT player_id, display_name, seat FROM game.blackjack_seat WHERE game_id = $1 AND room = $2 AND left_at IS NULL ORDER BY seat"))
        {
            read.Parameters.Add(Smallint(GameId));
            read.Parameters.Add(Smallint(room));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                seats.Add(new BlackjackSeatRow(reader.GetInt64(0), reader.GetString(1), reader.GetInt16(2)));
            }
        }

        long? roundId = null;
        BlackjackRoundStatus? status = null;
        var remaining = TimeSpan.Zero;
        int? dealerUp = null;
        int? turnSeat = null;
        await using (var read = Command(
            """
            SELECT r.id, r.status, greatest(0, extract(epoch FROM (CASE WHEN r.status = 6 THEN r.ends_at ELSE r.phase_ends_at END) - clock_timestamp()) * 1000)::bigint,
                   CASE WHEN r.deal_told THEN r.dealer_cards[1] END, r.turn_seat
              FROM game.blackjack_round AS r
             WHERE r.game_id = $1 AND r.room = $2 AND (r.status NOT IN (6, 8) OR r.ends_at > clock_timestamp())
             ORDER BY r.id DESC LIMIT 1
            """))
        {
            read.Parameters.Add(Smallint(GameId));
            read.Parameters.Add(Smallint(room));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                roundId = reader.GetInt64(0);
                status = (BlackjackRoundStatus)reader.GetInt16(1);
                remaining = TimeSpan.FromMilliseconds(reader.GetInt64(2));
                dealerUp = reader.IsDBNull(3) ? null : reader.GetInt16(3);
                turnSeat = reader.IsDBNull(4) ? null : reader.GetInt16(4);
            }
        }

        var players = new List<BlackjackPlayerRow>();
        var pairs = new List<BlackjackPairRow>();
        if (roundId is { } round && status is not (BlackjackRoundStatus.Settled or BlackjackRoundStatus.Voided))
        {
            var hands = new Dictionary<long, List<BlackjackHandRow>>();
            await using (var read = Command("SELECT player_id, hand_no, cards, bet, done FROM game.blackjack_hand WHERE round_id = $1 ORDER BY player_id, hand_no"))
            {
                read.Parameters.Add(Bigint(round));
                await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var player = reader.GetInt64(0);
                    if (!hands.TryGetValue(player, out var list))
                    {
                        hands[player] = list = [];
                    }

                    list.Add(new BlackjackHandRow(reader.GetInt16(1), [.. reader.GetFieldValue<short[]>(2).Select(card => (int)card)], reader.GetInt64(3), reader.GetBoolean(4)));
                }
            }

            await using (var read = Command("SELECT player_id, seat, bet, insurance, exit FROM game.blackjack_round_player WHERE round_id = $1 ORDER BY seat"))
            {
                read.Parameters.Add(Bigint(round));
                await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var player = reader.GetInt64(0);
                    players.Add(new BlackjackPlayerRow(player, reader.GetInt16(1), reader.GetInt64(2), reader.GetInt64(3), (SeatExit)reader.GetInt16(4), hands.TryGetValue(player, out var theirs) ? theirs : []));
                }
            }

            await using (var read = Command("SELECT bettor_id, target_id, amount FROM game.blackjack_pair_bet WHERE round_id = $1 ORDER BY bettor_id, target_id"))
            {
                read.Parameters.Add(Bigint(round));
                await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    pairs.Add(new BlackjackPairRow(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2)));
                }
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new BlackjackTableRead(seq, stake, seats, roundId, status, remaining, dealerUp, turnSeat, players, pairs);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Shared
    // ---------------------------------------------------------------------------------------------------------------------

    private async Task LockRoomAsync(Sql sql, short room, CancellationToken cancellationToken)
    {
        await using var command = sql("SELECT seq FROM game.blackjack_room WHERE game_id = $1 AND room = $2 FOR UPDATE");
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(room));
        if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long)
        {
            throw new InvalidOperationException($"Blackjack has no room {room}.");
        }
    }

    /// <summary>Told at the room: the room's next number, in this transaction. Its row must be locked or lockable by now: this takes it.</summary>
    private async Task TellAsync(Sql sql, short room, BlackjackTold told, CancellationToken cancellationToken)
    {
        await using var command = sql(
            """
            WITH next AS (UPDATE game.blackjack_room SET seq = seq + 1 WHERE game_id = $1 AND room = $2 RETURNING seq)
            INSERT INTO game.blackjack_event (game_id, room, seq, body) SELECT $1, $2, next.seq, $3 FROM next
            """);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(room));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Jsonb, Value = Write(told) });
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Blackjack room {room} did not take what it was told.");
        }
    }

    /// <summary>Whether the player's money stands in the room's live round: its bets before the deal, its hands after, unless it has left the round.</summary>
    private async Task<bool> HasStakeAsync(Sql sql, short room, long playerId, CancellationToken cancellationToken)
    {
        await using var command = sql(
            """
            SELECT EXISTS (SELECT 1
                             FROM game.blackjack_round AS r
                             JOIN game.blackjack_round_player AS p ON p.round_id = r.id
                            WHERE r.game_id = $1 AND r.room = $2 AND r.status NOT IN (6, 8) AND p.player_id = $3 AND p.exit = 0)
            """);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(room));
        command.Parameters.Add(Bigint(playerId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private async Task<(short? Room, short? Seat)> ReadSeatOfAsync(Sql sql, long playerId, CancellationToken cancellationToken)
    {
        await using var read = sql("SELECT room, seat FROM game.blackjack_seat WHERE game_id = $1 AND player_id = $2 AND left_at IS NULL");
        read.Parameters.Add(Smallint(GameId));
        read.Parameters.Add(Bigint(playerId));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? (reader.GetInt16(0), reader.GetInt16(1)) : (null, null);
    }

    private async Task EndSeatAsync(Sql sql, short room, long playerId, CancellationToken cancellationToken)
    {
        await using var command = sql("UPDATE game.blackjack_seat SET left_at = clock_timestamp() WHERE game_id = $1 AND room = $2 AND player_id = $3 AND left_at IS NULL");
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(room));
        command.Parameters.Add(Bigint(playerId));
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1)
        {
            await TellAsync(sql, room, new BlackjackTold(BlackjackToldKind.PlayerLeft) { PlayerId = playerId }, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>What moves no money: one transaction of its own. <see cref="RefusedException"/> rolls it back and answers.</summary>
    private async Task<T> PlainAsync<T>(Func<Sql, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        var result = await work(text => new NpgsqlCommand(text, connection, transaction), cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return result;
    }

    private void AddLease(NpgsqlCommand command, BlackjackLease lease)
    {
        command.Parameters.Add(Uuid(lease.HolderId));
        command.Parameters.Add(Bigint(lease.Epoch));
        command.Parameters.Add(Smallint(GameId));
    }

    private static string Write(BlackjackTold told) => JsonSerializer.Serialize(told, Json);

    private static BlackjackTold Read(string body) =>
        JsonSerializer.Deserialize<BlackjackTold>(body, Json) ?? throw new InvalidOperationException("A told row holds nothing.");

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

    /// <summary>A command refused under the locks: the work rolls back, the ledger applies nothing, and the caller is told why.</summary>
    private sealed class RefusedException(BlackjackRefusal refusal) : Exception($"Refused: {refusal}.")
    {
        public BlackjackRefusal Refusal { get; } = refusal;
    }

    /// <summary>A transition of the driver did not apply: the round is not where it was seen, or the lease is not held. Nothing is written.</summary>
    private sealed class TransitionRefusedException() : Exception("The Blackjack round transition did not apply.");

    /// <summary>The frozen round names a player the money's locks did not cover: everything rolls back and the driver reads it again.</summary>
    private sealed class LockListOutdatedException() : Exception("The Blackjack round changed after its accounts to lock were read.");
}
