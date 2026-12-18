using System.Data;
using System.Globalization;
using Games.XocDia;
using Games.XocDia.SevenGates;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia.SevenGates;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.XocDia;

/// <summary>
/// Xóc Đĩa's rounds in the database — the round IS its row (docs/THIET-KE-XOC-DIA.md §4.3–4.6), on the pattern of Sicbo's and
/// Tài Xỉu's stores: every transition is an UPDATE conditional on the status it leaves, checked to touch one row
/// (CLAUDE.md rule 18), fenced by the lease epoch the driver holds; transitions that move money do it in the same ledger
/// transaction (<see cref="PostgresLedger.PostWithinLockedAsync"/>). The result is in the row from the OPEN (the MD5 shown
/// before the bets commits to it, V023's CHECK); the money is computed at the settlement with <see cref="RoundRules.Settle"/>.
/// One store per Xóc Đĩa version (CLAUDE.md, a game's family and its versions): its <paramref name="gameId"/> is the client's
/// gid and the rounds' game_id, its <paramref name="rooms"/> the rooms it plays — by their index, the room part of a round's
/// identity. One lease of that game drives all its rooms.
/// </summary>
/// <remarks>
/// Unlike Sicbo the client sends bet INCREMENTS, not totals, and no request number: a request is taken whole against the
/// player's locked balance (<see cref="BetAdmission"/>), charged as-is; its request id is the ledger's idempotency on retry.
/// The owner set no bet limit — the only ceiling is the JavaScript-safe range, inside admission. Times are the database's.
/// </remarks>
/// <param name="gameId">The version's gid: the rounds' game_id, and its rows in game.lease and game.game_switch.</param>
/// <param name="rooms">The version's rooms, indexes 0 to <paramref name="rooms"/> − 1 of game.xocdia_round.room.</param>
/// <param name="slotRandom">
/// Where 2009's Phoenix slot cells are drawn from (<see cref="CloseWithJackpotAsync"/>): the cryptographic source unless a test scripts
/// it (CLAUDE.md rule 15).
/// </param>
public sealed class XocDiaRoundStore(
    NpgsqlDataSource dataSource, PostgresLedger ledger, TimeProvider time, short gameId, short rooms, IConfiguration? configuration = null, IRandomSource? slotRandom = null)
    : IXocDiaRoundStore
{
    /// <summary>The lease's statements and the driver's reads: one row by its key, bounded (two seconds).</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>The version's gid: the rounds' game_id, and its rows in game.lease and game.game_switch.</summary>
    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    /// <summary>How many rooms the version plays: indexes 0 to Rooms − 1.</summary>
    public short Rooms { get; } = rooms > 0 ? rooms : throw new ArgumentOutOfRangeException(nameof(rooms), rooms, "A version plays one room at least.");

    /// <summary>The cryptographic source for admin auto-thua — its percentage roll and its tie-break (CLAUDE.md rule 15).</summary>
    private static readonly CryptoRandomSource AutoLoseRandom = new();

    private readonly IRandomSource _slotRandom = slotRandom ?? new CryptoRandomSource();

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease (shared by the version's rooms)
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<XocDiaLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.lease AS l
               SET holder_host = $2, holder_id = $3, epoch = l.epoch + 1,
                   acquired_at = CASE WHEN l.holder_id = $3 THEN l.acquired_at ELSE clock.at END,
                   expires_at = clock.at + $4 * interval '1 millisecond', offered = false
              FROM clock
             WHERE l.game_id = $1
               AND (l.expires_at <= clock.at OR l.holder_host = $2 OR (l.offered AND {NoCloseOverdue}))
            RETURNING l.epoch
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Text(host));
        command.Parameters.Add(Uuid(holderId));
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long epoch
            ? new XocDiaLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(XocDiaLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE {OwnLeaseRow}",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(XocDiaLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand($"UPDATE game.lease AS l SET offered = true WHERE {LeaseRow}", QuickStatement);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading rounds
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<XocDiaLeaseStanding> ReadLeaseStandingAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT l.holder_host, l.holder_id, l.epoch, l.acquired_at, l.expires_at, l.offered, clock_timestamp() FROM game.lease AS l WHERE l.game_id = $1",
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Game {GameId} has no lease row: the migration that brings a version in inserts it (V585 for game 2009).");
        }

        var holder = reader.IsDBNull(0) ? null : new XocDiaLease(reader.GetString(0), reader.GetGuid(1), reader.GetInt64(2));
        return new XocDiaLeaseStanding(
            holder,
            reader.GetFieldValue<DateTimeOffset>(3),
            reader.GetFieldValue<DateTimeOffset>(4),
            reader.GetBoolean(5),
            reader.GetFieldValue<DateTimeOffset>(6));
    }

    public async Task<XocDiaRoundSeen> ReadLatestRoundSeenAsync(short room, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT latest.*, clock.at
              FROM (SELECT clock_timestamp() AS at) AS clock
              LEFT JOIN LATERAL ({SelectRound} WHERE r.game_id = $1 AND r.room = $2 ORDER BY r.gn DESC LIMIT 1) AS latest ON true
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(room));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new XocDiaRoundSeen(reader.IsDBNull(0) ? null : ReadRound(reader), reader.GetFieldValue<DateTimeOffset>(RoundColumnCount));
    }

    /// <remarks>
    /// The version that keeps a jackpot (Tứ Linh's Hoàng Kim Long — LAB ONLY) reads it in the same statement: the pool, and the
    /// jackpot room's newest round's pop when it popped, with its results and every share (<see cref="XocDiaJackpotSeen"/>).
    /// The pop is decided in the transaction that closes the round, so a round read closed is read with its decision.
    /// </remarks>
    public async Task<XocDiaRoomsSeen> ReadLatestRoundsSeenAsync(CancellationToken cancellationToken)
    {
        var jackpot = GameId == XocDiaJackpotRoom.GameId;
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT latest.*, clock.at{(jackpot ? JackpotColumns : string.Empty)}
              FROM (SELECT clock_timestamp() AS at) AS clock
             CROSS JOIN (VALUES {string.Join(", ", Enumerable.Range(0, Rooms).Select(room => $"({room}::smallint)"))}) AS rooms (room)
              LEFT JOIN LATERAL ({SelectRound} WHERE r.game_id = $1 AND r.room = rooms.room ORDER BY r.gn DESC LIMIT 1) AS latest ON true
              {(jackpot ? JackpotJoins : string.Empty)}
             ORDER BY rooms.room
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        var rounds = new Dictionary<short, XocDiaRoundRecord?>();
        DateTimeOffset clock = default;
        XocDiaJackpotSeen? seen = null;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        for (short room = 0; await reader.ReadAsync(cancellationToken).ConfigureAwait(false); room++)
        {
            rounds[room] = reader.IsDBNull(0) ? null : ReadRound(reader);
            clock = reader.GetFieldValue<DateTimeOffset>(RoundColumnCount);
            if (jackpot && room == XocDiaJackpotRoom.Room && !reader.IsDBNull(RoundColumnCount + 1))
            {
                seen = new XocDiaJackpotSeen(reader.GetInt64(RoundColumnCount + 1), ReadPopSeen(reader, RoundColumnCount + 2));
            }
        }

        return new XocDiaRoomsSeen(rounds, clock, seen);
    }

    // The jackpot room's pool, and its newest round's pop when it popped: the round, the gate, the amount, the results, every
    // share (player and won, the largest first) — on the jackpot room's row alone.
    private const string JackpotColumns = ", pool.amount, pop.round_id, pop.gate, pop.amount, pop.results, pop.share_ids, pop.share_wons";

    private static readonly string JackpotJoins =
        $"""
         LEFT JOIN game.jackpot_pool AS pool ON pool.game_id = $1 AND rooms.room = {XocDiaJackpotRoom.Room}
          LEFT JOIN LATERAL (SELECT p.round_id, p.gate, p.amount, p.results,
                                    (SELECT array_agg(s.player_id ORDER BY s.won DESC, s.player_id) FROM game.jackpot_share AS s WHERE s.pop_id = p.id) AS share_ids,
                                    (SELECT array_agg(s.won ORDER BY s.won DESC, s.player_id) FROM game.jackpot_share AS s WHERE s.pop_id = p.id) AS share_wons
                               FROM game.jackpot_pop AS p
                              WHERE p.game_id = $1 AND p.round_id = latest.id AND p.status = 2) AS pop ON rooms.room = {XocDiaJackpotRoom.Room}
        """;

    private static XocDiaJackpotPopSeen? ReadPopSeen(NpgsqlDataReader reader, int first)
    {
        if (reader.IsDBNull(first))
        {
            return null;
        }

        var ids = reader.IsDBNull(first + 4) ? [] : reader.GetFieldValue<long[]>(first + 4);
        var wons = reader.IsDBNull(first + 5) ? [] : reader.GetFieldValue<long[]>(first + 5);
        return new XocDiaJackpotPopSeen(
            reader.GetInt64(first),
            reader.GetInt16(first + 1),
            reader.GetInt64(first + 2),
            [.. reader.GetFieldValue<short[]>(first + 3).Select(face => (int)face)],
            [.. ids.Zip(wons)]);
    }

    public async Task<XocDiaRoundRecord?> ReadLatestRoundAsync(short room, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.game_id = $1 AND r.room = $2 ORDER BY r.gn DESC LIMIT 1", QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(room));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<XocDiaRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.id = $1 AND r.game_id = $2");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<XocDiaRoundRecord>> ReadShownRoundsAsync(short room, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            {SelectRound}
             WHERE r.game_id = $1 AND r.room = $2 AND r.status IN ({(short)XocDiaRoundStatus.Settled}, {(short)XocDiaRoundStatus.Voided})
             ORDER BY r.gn DESC
             LIMIT $3
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(room));
        command.Parameters.Add(Integer(limit));
        var rounds = new List<XocDiaRoundRecord>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rounds.Add(ReadRound(reader));
        }

        return rounds;
    }

    public async Task<IReadOnlyList<XocDiaCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken)
    {
        // The crowd's identities as Tài Xỉu's crowd reads them (TaiXiuClassicCrowdStore.ReadIdentitiesAsync), with the names shown:
        // CrowdNames knows no pool — its caller leaves Tài Xỉu's two pools out (docs/THIET-KE-BOT-CHUNG.md §2.1), and any test account.
        await using var command = dataSource.CreateCommand(
            """
            SELECT p.id, p.created_at, p.display_name
              FROM identity.player AS p
             WHERE p.kind = 3
               AND NOT p.is_test_account
               AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
             ORDER BY p.id
            """,
            QuickStatement);
        var names = new List<XocDiaCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new XocDiaCrowdName(reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetString(2)));
        }

        return names;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Transitions
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens the next round of a room WITH its result: game number one above the room's last, the schedule from the
    /// database's clock, the coins and the MD5 of them (V023's CHECK holds them together). Null when it cannot: the lease is
    /// not held, the switch is closed, the room's newest round is still live, or it was settled and its end has not come.
    /// No escrow account is opened here: the first bet batch opens it.
    /// </summary>
    public async Task<XocDiaRoundRecord?> OpenAsync(XocDiaLease lease, short room, RoundSchedule schedule, long minimumStake, RoundDraw draw, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumStake, 1);

        var times = schedule.TimesFrom(DateTimeOffset.UnixEpoch);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        await using (var insert = new NpgsqlCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            INSERT INTO game.xocdia_round (game_id, room, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                           coin1, coin2, coin3, coin4, result_key, md5)
            SELECT $4, $5, coalesce((SELECT max(p.gn) FROM game.xocdia_round AS p WHERE p.game_id = $4 AND p.room = $5), 0) + 1, $6,
                   clock.at, clock.at + $7 * interval '1 millisecond', clock.at + $8 * interval '1 millisecond',
                   clock.at + $9 * interval '1 millisecond', clock.at + $10 * interval '1 millisecond',
                   clock.at + $11 * interval '1 millisecond',
                   $12, $13, $14, $15, $16, $17
              FROM clock
             WHERE {HeldBy(null, "$1", "$2", "$3")}
               AND {GameSwitchStore.IsOpen("$4")}
               AND NOT EXISTS (SELECT 1
                                 FROM (SELECT p.status, p.ends_at
                                         FROM game.xocdia_round AS p
                                        WHERE p.game_id = $4 AND p.room = $5
                                        ORDER BY p.gn DESC
                                        LIMIT 1) AS last
                                WHERE last.status IN ({(short)XocDiaRoundStatus.Open}, {(short)XocDiaRoundStatus.Closed}, {(short)XocDiaRoundStatus.Voiding})
                                   OR (last.status = {(short)XocDiaRoundStatus.Settled} AND clock.at < last.ends_at))
            ON CONFLICT DO NOTHING
            RETURNING id
            """,
            connection,
            transaction))
        {
            AddLease(insert, lease);
            insert.Parameters.Add(Smallint(GameId));
            insert.Parameters.Add(Smallint(room));
            insert.Parameters.Add(Bigint(minimumStake));
            insert.Parameters.Add(Integer(Milliseconds(times.BettingStarts - times.Opens)));
            insert.Parameters.Add(Integer(Milliseconds(times.Closes - times.Opens)));
            insert.Parameters.Add(Integer(Milliseconds(times.Reveals - times.Opens)));
            insert.Parameters.Add(Integer(Milliseconds(times.Settles - times.Opens)));
            insert.Parameters.Add(Integer(Milliseconds(times.Ends - times.Opens)));
            insert.Parameters.Add(Smallint((short)draw.Coins.First));
            insert.Parameters.Add(Smallint((short)draw.Coins.Second));
            insert.Parameters.Add(Smallint((short)draw.Coins.Third));
            insert.Parameters.Add(Smallint((short)draw.Coins.Fourth));
            insert.Parameters.Add(Text(draw.Key));
            insert.Parameters.Add(Text(draw.Md5));
            if (await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long id)
            {
                return null;
            }

            roundId = id;
        }

        XocDiaRoundRecord opened;
        await using (var read = new NpgsqlCommand($"{SelectRound} WHERE r.id = $1", connection, transaction))
        {
            read.Parameters.Add(Bigint(roundId));
            opened = await ReadRoundAsync(read, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Xóc Đĩa round {roundId} is not in the transaction that inserted it.");
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return opened;
    }

    /// <summary>
    /// Closes betting (1 → 2) at the close time. No ledger money moves (the settlement is separate); the result is the
    /// row's since the open UNLESS the admin forces it HERE — set-cầu or auto-thua, finalised at this close while sign-up
    /// is closed (docs/THIET-KE-ADMIN-CAN-THIEP.md). False when not open, not yet due, the lease is not held, or it was
    /// taken only after the close time (the round is refunded). Tests without config take the plain single-UPDATE close.
    /// </summary>
    public async Task<bool> CloseAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        if (configuration is null)
        {
            await using var command = dataSource.CreateCommand(
                $"""
                UPDATE game.xocdia_round AS r
                   SET status = {(short)XocDiaRoundStatus.Closed}, closed_at = clock_timestamp()
                 WHERE r.id = $4 AND r.status = {(short)XocDiaRoundStatus.Open} AND r.closes_at <= clock_timestamp()
                   AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
                """);
            AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        if (!(await CloseWithinAsync(connection, transaction, lease, roundId, cancellationToken).ConfigureAwait(false)).Closed)
        {
            return false;
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Closes the jackpot room's round (1 → 2) as the plain close does, and in the SAME transaction counts it into the game's
    /// jackpot and decides its ask (the shared core's <see cref="JackpotStore.CloseRoundWithinAsync"/> — LAB ONLY): after the
    /// UPDATE, which waited for every bet batch and ask holding the round FOR SHARE, its positions are read afresh — every
    /// wallet's stake there — and a narrator that reads the round closed reads what its jackpot came to. No money moves, and
    /// the round's row keeps its coins: the jackpot is no ledger's, its slot machine no part of the round.
    /// </summary>
    public async Task<bool> CloseAsync(XocDiaLease lease, long roundId, JackpotClose jackpot, Func<int, IReadOnlyList<int>> resultsOf, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(jackpot);
        ArgumentNullException.ThrowIfNull(resultsOf);
        if (GameId != XocDiaJackpotRoom.GameId)
        {
            throw new NotSupportedException($"Xóc Đĩa game {GameId} keeps no jackpot.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        var outcome = await CloseWithinAsync(connection, transaction, lease, roundId, cancellationToken).ConfigureAwait(false);
        if (!outcome.Closed)
        {
            return false;
        }

        // The jackpot pops only on an EMPTY round, and never when the admin forced a result (the forced coins win; the
        // ask waits for a later empty round) — so a forced result counts as "not empty" here.
        await JackpotStore.CloseRoundWithinAsync(
                connection, transaction, GameId, roundId, outcome.Gn, outcome.WalletStake, outcome.AnyWallet || outcome.Forced is not null, jackpot, resultsOf, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Closes a round of 2009's Phoenix room (1 → 2) with its jackpot, "Hũ Phụng" (docs/cong/go88/HOP-DONG-XOC-DIA.md "Hũ Phụng"; the
    /// lead 2026-12-18 — LAB ONLY), in ONE transaction: the round locked and its result final as the plain close makes it — set-cầu,
    /// then auto-thua —; on that bowl, its figure (the white coins) and the figure's gate; everyone on that gate — the names the virtual
    /// table showed there (<paramref name="jackpot"/>) and every account's bets there, read after the lock —; the round's ask, if any;
    /// then the four cells (<see cref="XocDiaSevenGatesSlot.Draw"/>, from the store's random source): three or four alike the bowl when
    /// the ask makes the round pop and someone stands on the gate, fewer than three when nobody does, free otherwise. The cells are laid
    /// with the close; the jackpot core then adds the round to the pool and decides the ask on the bowl's gate — popped there, it takes
    /// that gate in the same UPDATE —, or the cells pop it by the game's rule (origin 2); shared to everyone on the gate by stake. A pop
    /// that is not the cells' — or cells that pop without one — is refused here and at COMMIT (V803). The real players' shares are
    /// paid at the settlement (<see cref="JackpotStore.PayWalletSharesAsync"/>).
    /// </summary>
    public async Task<XocDiaSevenGatesClose> CloseWithJackpotAsync(XocDiaLease lease, long roundId, JackpotClose jackpot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(jackpot);
        if (GameId != XocDiaSevenGatesJackpotRoom.GameId)
        {
            throw new NotSupportedException($"Xóc Đĩa game {GameId} draws no jackpot slot.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<int, IReadOnlyList<JackpotStake>> wallets = new Dictionary<int, IReadOnlyList<JackpotStake>>();
        IReadOnlyList<int> cells = [];
        var figure = 0;
        var gate = 0;
        var outcome = await CloseWithinAsync(
                connection,
                transaction,
                lease,
                roundId,
                cancellationToken,
                async (room, bowl, token) =>
                {
                    if (room != XocDiaSevenGatesJackpotRoom.Room)
                    {
                        throw new InvalidOperationException($"Xóc Đĩa round {roundId} is of room {room}: only room {XocDiaSevenGatesJackpotRoom.Room} draws the jackpot's slot.");
                    }

                    figure = bowl.WhiteCount;
                    gate = (int)XocDiaSevenGatesSlot.GateOf(figure);
                    wallets = await ReadWalletsByGateAsync(connection, transaction, roundId, token).ConfigureAwait(false);
                    var standing = (jackpot.NamesByGate.GetValueOrDefault(gate) ?? []).Concat(wallets.GetValueOrDefault(gate) ?? []);
                    var ask = await JackpotStore.ReadAskedWithinAsync(connection, transaction, GameId, roundId, token).ConfigureAwait(false);
                    var draw = !standing.Any(stake => stake.Amount > 0) ? SlotDraw.NotPopping
                        : ask is not null ? SlotDraw.Popping
                        : SlotDraw.Free;
                    cells = XocDiaSevenGatesSlot.Draw(figure, draw, _slotRandom);
                    return cells;
                })
            .ConfigureAwait(false);
        if (!outcome.Closed)
        {
            return XocDiaSevenGatesClose.NotClosed;
        }

        var pops = XocDiaSevenGatesSlot.Pops(cells, figure);
        var decided = await JackpotStore.CloseRoundWithinAsync(
                connection,
                transaction,
                GameId,
                roundId,
                outcome.Gn,
                outcome.WalletStake,
                wallets,
                forced: false,
                jackpot,
                _ => cells,
                pops ? new JackpotByRule(gate, cells) : null,
                askGate: gate,
                cancellationToken)
            .ConfigureAwait(false);
        if ((decided is { Status: JackpotPopStatus.Popped }) != pops)
        {
            throw new InvalidOperationException(
                $"Xóc Đĩa round {roundId}: its cells {string.Join(",", cells)} on a bowl of {figure} {(pops ? "pop" : "do not pop")}, and the jackpot {(pops ? "did not pop" : "popped")}.");
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new XocDiaSevenGatesClose(true, cells, decided);
    }

    // Every account's bets in the round by gate, with its display name — read after the close's lock, none can follow —: each a real
    // player's stake on its gate, sharing a pop there beside the virtual table's names (Bầu Cua 2012's read, on Xóc Đĩa's bets).
    private static async Task<IReadOnlyDictionary<int, IReadOnlyList<JackpotStake>>> ReadWalletsByGateAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, CancellationToken cancellationToken)
    {
        await using var bets = new NpgsqlCommand(
            """
            SELECT b.gate, b.player_id, pl.display_name, sum(b.amount)::bigint
              FROM game.xocdia_bet AS b
              JOIN identity.player AS pl ON pl.id = b.player_id
             WHERE b.round_id = $1
             GROUP BY b.gate, b.player_id, pl.display_name
             ORDER BY b.gate, b.player_id
            """,
            connection,
            transaction);
        bets.Parameters.Add(Bigint(roundId));
        await using var reader = await bets.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var byGate = new Dictionary<int, List<JackpotStake>>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var gate = (int)reader.GetInt16(0);
            if (!byGate.TryGetValue(gate, out var stakes))
            {
                byGate[gate] = stakes = [];
            }

            stakes.Add(new JackpotStake(reader.GetInt64(1), reader.GetString(2), reader.GetInt64(3), Wallet: true));
        }

        return byGate.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<JackpotStake>)pair.Value);
    }

    /// <summary>
    /// Closes a round (1 → 2) WITHIN an open transaction, finalising the admin result control for its room: the round is
    /// locked FOR UPDATE (that waits for every bet batch holding it FOR SHARE, and none can follow), its positions are
    /// read, then — while sign-up is closed — a pending set-cầu override (precedence) or auto-thua forces the four coins,
    /// their commitment key's md5 kept consistent (V090 lets the result change at this 1 → 2 close). Returns whether it
    /// closed, the number, the wallet stake and whether any wallet bet, and the forced coins if any. The caller commits
    /// (and, for the jackpot room, decides the jackpot in the same transaction).
    /// </summary>
    private async Task<(bool Closed, long Gn, long WalletStake, bool AnyWallet, Coins? Forced)> CloseWithinAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        XocDiaLease lease,
        long roundId,
        CancellationToken cancellationToken,
        Func<short, Coins, CancellationToken, Task<IReadOnlyList<int>>>? cellsOf = null)
    {
        long gn;
        short room;
        Coins drawn;
        await using (var locking = new NpgsqlCommand(
            $"""
            SELECT r.gn, r.room, r.coin1, r.coin2, r.coin3, r.coin4
              FROM game.xocdia_round AS r
             WHERE r.id = $4 AND r.status = {(short)XocDiaRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
               FOR UPDATE OF r
            """,
            connection,
            transaction))
        {
            AddLease(locking, lease);
            locking.Parameters.Add(Bigint(roundId));
            await using var reader = await locking.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return (false, 0, 0, false, null);
            }

            gn = reader.GetInt64(0);
            room = reader.GetInt16(1);
            drawn = new Coins((CoinFace)reader.GetInt16(2), (CoinFace)reader.GetInt16(3), (CoinFace)reader.GetInt16(4), (CoinFace)reader.GetInt16(5));
        }

        // A fresh statement: every batch the lock waited for has committed, and none can follow it.
        long walletStake;
        bool anyWallet;
        await using (var positions = new NpgsqlCommand(
            "SELECT count(*), coalesce(sum(p.stake), 0)::bigint FROM game.xocdia_round_player AS p WHERE p.round_id = $1", connection, transaction))
        {
            positions.Parameters.Add(Bigint(roundId));
            await using var reader = await positions.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            anyWallet = reader.GetInt64(0) > 0;
            walletStake = reader.GetInt64(1);
        }

        var (forced, overrideId) = await ForceAtCloseAsync(connection, transaction, room, roundId, anyWallet, cancellationToken).ConfigureAwait(false);

        // 2009's Phoenix slot: drawn on the bowl as it is final — set-cầu and auto-thua done —, laid with the close.
        var cells = cellsOf is null ? null : await cellsOf(room, forced ?? drawn, cancellationToken).ConfigureAwait(false);
        var laid = forced is null
            ? string.Empty
            : ", coin1 = $5, coin2 = $6, coin3 = $7, coin4 = $8, md5 = md5($5::text || '-' || $6::text || '-' || $7::text || '-' || $8::text || '|' || r.result_key)";
        if (cells is not null)
        {
            var first = forced is null ? 5 : 9;
            laid += string.Create(CultureInfo.InvariantCulture, $", slot1 = ${first}, slot2 = ${first + 1}, slot3 = ${first + 2}, slot4 = ${first + 3}");
        }
        await using (var close = new NpgsqlCommand(
            $"""
            UPDATE game.xocdia_round AS r
               SET status = {(short)XocDiaRoundStatus.Closed}, closed_at = clock_timestamp(){laid}
             WHERE r.id = $4 AND r.status = {(short)XocDiaRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
            """,
            connection,
            transaction))
        {
            AddLease(close, lease);
            close.Parameters.Add(Bigint(roundId));
            if (forced is { } f)
            {
                close.Parameters.Add(Smallint((short)(int)f.First));
                close.Parameters.Add(Smallint((short)(int)f.Second));
                close.Parameters.Add(Smallint((short)(int)f.Third));
                close.Parameters.Add(Smallint((short)(int)f.Fourth));
            }

            foreach (var cell in cells ?? [])
            {
                close.Parameters.Add(Smallint(checked((short)cell)));
            }

            if (await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Xóc Đĩa round {roundId} was locked to close and did not close.");
            }
        }

        if (overrideId is { } id)
        {
            await using var mark = new NpgsqlCommand(
                "UPDATE game.xocdia_result_override SET status = 2, applied_round_id = $2, applied_at = clock_timestamp() WHERE id = $1",
                connection,
                transaction);
            mark.Parameters.Add(Bigint(id));
            mark.Parameters.Add(Bigint(roundId));
            await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return (true, gn, walletStake, anyWallet, forced);
    }

    /// <summary>
    /// The admin result control for a room at the close (docs/THIET-KE-ADMIN-CAN-THIEP.md), finalised HERE before the
    /// client is shown anything and only while sign-up is closed: a pending set-cầu override (precedence), else auto-thua
    /// — the four coins that keep the house the most over the bets — and only with wallet bets on the table (never an
    /// empty round, so it never races a jackpot pop). Any trouble reading the dial leaves the roll (CLAUDE.md rule 16).
    /// </summary>
    private async Task<(Coins? Forced, long? OverrideId)> ForceAtCloseAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short room, long roundId, bool anyWallet, CancellationToken cancellationToken)
    {
        if (configuration is null || !IdentityOptions.RegistrationClosed(configuration))
        {
            return (null, null);
        }

        Coins? forced = null;
        long? overrideId = null;
        await using (var pending = new NpgsqlCommand(
            "SELECT id, coin1, coin2, coin3, coin4 FROM game.xocdia_result_override WHERE game_id = $1 AND room = $2 AND status = 1 FOR UPDATE SKIP LOCKED",
            connection,
            transaction))
        {
            pending.Parameters.Add(Smallint(GameId));
            pending.Parameters.Add(Smallint(room));
            await using var row = await pending.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await row.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                overrideId = row.GetInt64(0);
                forced = new Coins((CoinFace)row.GetInt16(1), (CoinFace)row.GetInt16(2), (CoinFace)row.GetInt16(3), (CoinFace)row.GetInt16(4));
            }
        }

        if (forced is null && anyWallet)
        {
            int percent;
            await using (var control = new NpgsqlCommand(
                "SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = $1), 0)", connection, transaction))
            {
                control.Parameters.Add(Smallint(GameId));
                // coalesce(smallint, 0) comes back as int4 (the literal 0 is int4), so unbox it as int, not short.
                percent = (int)(await control.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
            }

            if (AutoLose.Strikes(percent, AutoLoseRandom.NextBelow(100)))
            {
                var bets = new List<PlacedBet>();
                await using var betCommand = new NpgsqlCommand(
                    "SELECT b.id, b.player_id, b.gate, b.amount FROM game.xocdia_bet AS b WHERE b.round_id = $1 ORDER BY b.id", connection, transaction);
                betCommand.Parameters.Add(Bigint(roundId));
                await using var reader = await betCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    bets.Add(new PlacedBet(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt16(2), reader.GetInt64(3)));
                }

                forced = AutoLose.Worst(bets, AutoLoseRandom);
            }
        }

        return (forced, overrideId);
    }

    /// <summary>Freezes an open round to void it (1 → 5) when the game stops with nobody to hand it to, while NOT yet due to close.</summary>
    public async Task<bool> FreezeForVoidAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.xocdia_round AS r
               SET status = {(short)XocDiaRoundStatus.Voiding}, closed_at = clock.at
              FROM clock
             WHERE r.id = $4 AND r.status = {(short)XocDiaRoundStatus.Open} AND r.closes_at > clock.at
               AND {HeldBy("r", "$1", "$2", "$3")}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>Freezes an open round whose close was MISSED (1 → 5): the lease was taken after the close time; refunded, never played late.</summary>
    public async Task<bool> FreezeMissedCloseAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.xocdia_round AS r
               SET status = {(short)XocDiaRoundStatus.Voiding}, closed_at = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)XocDiaRoundStatus.Open} AND {HeldBy("r", "$1", "$2", "$3", AbsentAtClose)}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Settles a closed round (2 → 3) at its settlement time, in ONE ledger transaction: the escrow pays every winning
    /// position its floored return, house_capital takes what is left or pays what is missing, and each player's result is
    /// written (<see cref="RoundRules.Settle"/>, after checking the escrow holds every stake). True when this call — or an
    /// earlier attempt under the same key — settled it; false when it is not closed, not due, the lease is not held, or the
    /// round's players changed after this call first looked.
    /// </summary>
    public Task<bool> SettleAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: true, cancellationToken);

    /// <summary>Refunds every stake of a frozen round (5 → 4) in ONE ledger transaction, with the same escrow check.</summary>
    public Task<bool> VoidAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: false, cancellationToken);

    private async Task<bool> PayOutAsync(XocDiaLease lease, long roundId, bool settle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var (from, to) = settle ? (XocDiaRoundStatus.Closed, XocDiaRoundStatus.Settled) : (XocDiaRoundStatus.Voiding, XocDiaRoundStatus.Voided);
        var stampColumn = settle ? "settled_at" : "voided_at";

        if (settle && await NotYetDueAsync(roundId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // 2009's Phoenix pop (docs/THIET-KE-HU.md §6, version 2): its real players' shares are paid first, keyed by the pop — sent
        // again, applied once —, and the round settles only once they are, so the 907 reads their balances with the shares in them
        // (as Bầu Cua 2012's and Tài Xỉu's). Whatever the switch says now: a pop the close laid is paid. A round that did not pop pays
        // nothing (one indexed read); only room 9's rounds ever pop (V803).
        if (settle && GameId == XocDiaSevenGatesJackpotRoom.GameId)
        {
            await JackpotStore.PayWalletSharesAsync(dataSource, ledger, GameId, roundId, cancellationToken).ConfigureAwait(false);
        }

        var seen = await ReadPlayersOfRoundAsync(roundId, cancellationToken).ConfigureAwait(false);
        var transition = $"""
            UPDATE game.xocdia_round AS r
               SET status = {(short)to}, {stampColumn} = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)from} AND {HeldBy("r", "$1", "$2", "$3")}
               {(settle ? "AND r.settles_at <= clock_timestamp()" : string.Empty)}
            """;

        if (seen.Count == 0)
        {
            await using var command = dataSource.CreateCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.xocdia_round_player AS p WHERE p.round_id = r.id)");
            AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, seen, cancellationToken).ConfigureAwait(false);
        if (mains.Count != seen.Count)
        {
            throw new InvalidOperationException(
                $"Xóc Đĩa round {roundId}: players without a main account: {string.Join(", ", seen.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.XocDiaRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = settle ? await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false) : (AccountId?)null;
        var toLock = mains.Values.Append(escrow).ToList();
        if (house is { } houseAccount)
        {
            toLock.Add(houseAccount);
        }

        var round = roundId.ToString(CultureInfo.InvariantCulture);
        var key = IdempotencyKey.From($"xd:{(settle ? "settle" : "void")}:{round}");
        var reference = new LedgerReference(LedgerReferenceKind.XocDiaRound, roundId);
        var intent = $"xocdia round {round} {(settle ? "settle" : "void")}";

        try
        {
            await ledger.PostWithinLockedAsync(
                    key,
                    settle ? TransactionKind.Settle : TransactionKind.VoidRefund,
                    reference,
                    intent,
                    toLock,
                    async (context, balances, ct) =>
                    {
                        await using (var command = context.CreateCommand(transition))
                        {
                            AddLease(command, lease);
                            command.Parameters.Add(Bigint(roundId));
                            if (await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
                            {
                                throw new TransitionRefusedException();
                            }
                        }

                        var positions = await ReadPositionsAsync(context, roundId, ct).ConfigureAwait(false);
                        foreach (var player in positions.Keys)
                        {
                            if (!mains.ContainsKey(player))
                            {
                                throw new LockListOutdatedException();
                            }
                        }

                        var staked = positions.Values.Sum();
                        if (balances[escrow] != staked)
                        {
                            throw new XocDiaEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked");
                        }

                        return settle
                            ? await SettlementPostingsAsync(context, roundId, positions, mains, escrow, house ?? throw new InvalidOperationException("A settlement locks the house capital."), ct).ConfigureAwait(false)
                            : VoidPostings(positions, mains, escrow);
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception refused) when (refused is TransitionRefusedException or LockListOutdatedException)
        {
            return false;
        }
    }

    private static async Task<IEnumerable<Posting>> SettlementPostingsAsync(
        LedgerTransactionContext context,
        long roundId,
        Dictionary<long, long> positions,
        IReadOnlyDictionary<long, AccountId> mains,
        AccountId escrow,
        AccountId house,
        CancellationToken cancellationToken)
    {
        XocDiaRoundRecord round;
        await using (var command = context.CreateCommand($"{SelectRound} WHERE r.id = $1"))
        {
            command.Parameters.Add(Bigint(roundId));
            round = await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Xóc Đĩa round {roundId} does not exist.");
        }

        var bets = await ReadBetsAsync(context, roundId, cancellationToken).ConfigureAwait(false);
        var outcome = RoundRules.Settle(bets, round.Draw.Coins);

        if (outcome.Players.Count != positions.Count
            || outcome.Players.Any(player => !positions.TryGetValue(player.PlayerId, out var stake) || stake != player.Stake))
        {
            throw new XocDiaEscrowMismatchException(roundId, "the bets and the positions do not hold the same stakes");
        }

        await using (var write = context.CreateCommand(
            """
            UPDATE game.xocdia_round_player AS p
               SET returned = v.returned
              FROM unnest($2::bigint[], $3::bigint[]) AS v(player_id, returned)
             WHERE p.round_id = $1 AND p.player_id = v.player_id
            """))
        {
            write.Parameters.Add(Bigint(roundId));
            write.Parameters.Add(Bigints(outcome.Players.Select(p => p.PlayerId)));
            write.Parameters.Add(Bigints(outcome.Players.Select(p => p.Returned)));
            var written = await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (written != outcome.Players.Count)
            {
                throw new InvalidOperationException($"Xóc Đĩa round {roundId}: {written} results written for {outcome.Players.Count} players.");
            }
        }

        var postings = new List<Posting>(outcome.Players.Count + 2) { new(escrow, -outcome.TotalStake) };
        postings.AddRange(outcome.Players.Where(p => p.Returned > 0).Select(p => new Posting(mains[p.PlayerId], p.Returned)));
        if (outcome.HouseNet != 0)
        {
            // What the round did not pay out goes to the house; what it paid beyond its stakes comes from the house.
            postings.Add(new Posting(house, outcome.HouseNet));
        }

        return postings;
    }

    private static List<Posting> VoidPostings(Dictionary<long, long> positions, IReadOnlyDictionary<long, AccountId> mains, AccountId escrow)
    {
        var postings = positions.Select(p => new Posting(mains[p.Key], p.Value)).ToList();
        postings.Add(new Posting(escrow, -positions.Values.Sum()));
        return postings;
    }

    private async Task<bool> NotYetDueAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT EXISTS (SELECT 1 FROM game.xocdia_round AS r WHERE r.id = $1 AND r.game_id = $2 AND r.status = {(short)XocDiaRoundStatus.Closed} AND r.settles_at > clock_timestamp())");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets (increments)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Posts a batch of increment requests as ONE ledger transaction: the players' main accounts and the round's escrow are
    /// locked; the round is read FOR SHARE (a close waits for this batch, or this batch for the close) and must be betting on
    /// the database's clock. <see cref="BetAdmission"/> decides each request whole on the locked balances; what is taken
    /// moves from the players to the escrow with the bets, gate totals and positions. A batch that takes nothing applies
    /// nothing. Resend a batch whose outcome was not known with the SAME key: what the first attempt applied is read back.
    /// </summary>
    public async Task<XocDiaBetBatchOutcome> PostBetBatchAsync(XocDiaBetBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Requests.Count == 0)
        {
            throw new ArgumentException("A batch holds at least one request.", nameof(batch));
        }

        if (batch.Requests.Select(r => r.RequestId).Distinct().Count() != batch.Requests.Count)
        {
            throw new ArgumentException("A batch holds a request id once.", nameof(batch));
        }

        var players = batch.Requests.Select(r => r.PlayerId).Distinct().ToList();
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, players, cancellationToken).ConfigureAwait(false);
        if (mains.Count != players.Count)
        {
            throw new InvalidOperationException($"Players without a main account: {string.Join(", ", players.Where(p => !mains.ContainsKey(p)))}.");
        }

        // Ensured before the round is read (the ledger's lock list names it), so a batch naming the family's OTHER version's round —
        // refused in TakeBetsAsync, nothing written, no coin moved — may make that round's escrow first. That is harmless: the
        // account is keyed by the round id, unique across the family's versions, so it is the very account the round's own game
        // makes at its first bet, empty; no other state changes (the lead's review of V027, 2026-10-16; IXocDiaRoundStore).
        var escrow = await ledger.EnsureAccountAsync(AccountKind.XocDiaRoundEscrow, batch.RoundId, cancellationToken).ConfigureAwait(false);
        var playerOfAccount = mains.ToDictionary(m => m.Value, m => m.Key);
        var key = IdempotencyKey.From($"xd:bet:{batch.RoundId.ToString(CultureInfo.InvariantCulture)}:{batch.Key}");
        var now = time.GetUtcNow();
        XocDiaBetBatchOutcome? decided = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.XocDiaRound, batch.RoundId),
                    $"xocdia round {batch.RoundId.ToString(CultureInfo.InvariantCulture)} bet {batch.Key}",
                    mains.Values.Append(escrow).ToList(),
                    async (context, balances, ct) =>
                    {
                        decided = null;
                        var (postings, outcome) = await TakeBetsAsync(context, GameId, batch, now, escrow, playerOfAccount, balances, ct).ConfigureAwait(false);
                        decided = outcome;
                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            return result.Status == PostingStatus.Applied
                ? decided ?? throw new InvalidOperationException("An applied batch left no answers.")
                : await ReadBatchAsync(batch, refuseTheRest: true, cancellationToken).ConfigureAwait(false)
                  ?? throw new InvalidOperationException($"Xóc Đĩa round {batch.RoundId} does not exist in game {GameId}.");
        }
        catch (NothingTakenException refused)
        {
            return refused.Outcome;
        }
    }

    private static async Task<(IEnumerable<Posting> Postings, XocDiaBetBatchOutcome Outcome)> TakeBetsAsync(
        LedgerTransactionContext context,
        short gameId,
        XocDiaBetBatch batch,
        DateTimeOffset now,
        AccountId escrow,
        Dictionary<AccountId, long> playerOfAccount,
        IReadOnlyDictionary<AccountId, long> balances,
        CancellationToken cancellationToken)
    {
        bool open;
        long minimumStake;
        await using (var round = context.CreateCommand(
            $"""
            SELECT r.status = {(short)XocDiaRoundStatus.Open} AND clock_timestamp() >= r.betting_at AND clock_timestamp() < r.closes_at, r.min_stake
              FROM game.xocdia_round AS r
             WHERE r.id = $1 AND r.game_id = $2
               FOR SHARE
            """))
        {
            round.Parameters.Add(Bigint(batch.RoundId));
            round.Parameters.Add(Smallint(gameId));
            await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Xóc Đĩa round {batch.RoundId} does not exist in game {gameId}.");
            }

            open = reader.GetBoolean(0);
            minimumStake = reader.GetInt64(1);
        }

        var players = batch.Requests.Select(r => r.PlayerId).Distinct().ToList();
        var held = new Dictionary<(long PlayerId, int GateId), long>();
        foreach (var (player, stakes) in await ReadPlayerStakesAsync(context, gameId, batch.RoundId, players, cancellationToken).ConfigureAwait(false))
        {
            foreach (var (gate, amount) in stakes)
            {
                held[(player, gate)] = amount;
            }
        }

        var live = new Dictionary<long, long>();
        await using (var logins = context.CreateCommand(
            $"""
            SELECT l.id, l.player_id
              FROM identity.login AS l
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE l.id = ANY($1) AND {LoginStateSql.IsLive("$2", "$3")}
            """))
        {
            logins.Parameters.Add(Bigints(batch.Requests.Select(r => r.LoginId).Distinct()));
            logins.Parameters.Add(Timestamp(now));
            logins.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
            await using var reader = await logins.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                live.Add(reader.GetInt64(0), reader.GetInt64(1));
            }
        }

        var balancesByPlayer = balances.Where(b => b.Key != escrow).ToDictionary(b => playerOfAccount[b.Key], b => b.Value);
        var decisions = BetAdmission.Decide(batch.Requests, open, minimumStake, live, held, balancesByPlayer);
        var taken = decisions.Where(d => d.Accepted).ToList();
        var refused = decisions.Where(d => !d.Accepted).ToDictionary(d => d.Request.RequestId, d => d.Refusal);

        if (taken.Count > 0)
        {
            await WriteTakenAsync(context, batch.RoundId, taken, cancellationToken).ConfigureAwait(false);
        }

        var standing = await ReadPlayerStakesAsync(context, gameId, batch.RoundId, players, cancellationToken).ConfigureAwait(false);
        var balanceAfter = balancesByPlayer.ToDictionary(
            b => b.Key,
            b => b.Value - taken.Where(d => d.Request.PlayerId == b.Key).Sum(d => d.Taken));
        var answers = new Dictionary<Guid, XocDiaBetAnswer>(batch.Requests.Count);
        foreach (var request in batch.Requests)
        {
            answers[request.RequestId] = refused.TryGetValue(request.RequestId, out var refusal)
                ? new XocDiaBetAnswer(XocDiaBetFate.Refused, refusal, Empty, balanceAfter.GetValueOrDefault(request.PlayerId))
                : new XocDiaBetAnswer(
                    XocDiaBetFate.Taken,
                    null,
                    standing.TryGetValue(request.PlayerId, out var stakes) ? stakes : Empty,
                    balanceAfter.GetValueOrDefault(request.PlayerId));
        }

        var outcome = new XocDiaBetBatchOutcome(answers);
        if (taken.Count == 0)
        {
            throw new NothingTakenException(outcome);
        }

        var mainOf = playerOfAccount.ToDictionary(p => p.Value, p => p.Key);
        var byPlayer = taken.GroupBy(d => d.Request.PlayerId).Select(g => (Player: g.Key, Stake: g.Sum(d => d.Taken))).ToList();
        var postings = byPlayer
            .Select(p => new Posting(mainOf[p.Player], -p.Stake))
            .Append(new Posting(escrow, byPlayer.Sum(p => p.Stake)))
            .ToList();
        return (postings, outcome);
    }

    /// <summary>What the taken requests put down: one bet row per increment, the per-gate totals and the per-player positions.</summary>
    private static async Task WriteTakenAsync(LedgerTransactionContext context, long roundId, List<BetDecision> taken, CancellationToken cancellationToken)
    {
        var byPlayer = taken.GroupBy(d => d.Request.PlayerId).Select(g => (Player: g.Key, Stake: g.Sum(d => d.Taken))).ToList();
        await using (var positions = context.CreateCommand(
            """
            INSERT INTO game.xocdia_round_player AS p (round_id, player_id, stake)
            SELECT $1, v.player_id, v.stake FROM unnest($2::bigint[], $3::bigint[]) AS v(player_id, stake)
            ON CONFLICT (round_id, player_id) DO UPDATE SET stake = p.stake + EXCLUDED.stake
            """))
        {
            positions.Parameters.Add(Bigint(roundId));
            positions.Parameters.Add(Bigints(byPlayer.Select(p => p.Player)));
            positions.Parameters.Add(Bigints(byPlayer.Select(p => p.Stake)));
            var written = await positions.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (written != byPlayer.Count)
            {
                throw new InvalidOperationException($"Xóc Đĩa round {roundId}: {written} positions written for {byPlayer.Count} players.");
            }
        }

        var byGate = taken.SelectMany(d => d.Request.Increments).GroupBy(i => i.GateId).Select(g => (Gate: (short)g.Key, Stake: g.Sum(i => i.Amount))).ToList();
        await using (var gates = context.CreateCommand(
            """
            INSERT INTO game.xocdia_round_gate AS g (round_id, gate, stake)
            SELECT $1, v.gate, v.stake FROM unnest($2::smallint[], $3::bigint[]) AS v(gate, stake)
            ON CONFLICT (round_id, gate) DO UPDATE SET stake = g.stake + EXCLUDED.stake
            """))
        {
            gates.Parameters.Add(Bigint(roundId));
            gates.Parameters.Add(Smallints(byGate.Select(g => g.Gate)));
            gates.Parameters.Add(Bigints(byGate.Select(g => g.Stake)));
            await gates.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var rows = taken.SelectMany(d => d.Request.Increments.Select(i => (d.Request, Increment: i))).ToList();
        await using var bets = context.CreateCommand(
            """
            INSERT INTO game.xocdia_bet (request_id, round_id, player_id, login_id, gate, amount)
            SELECT v.request_id, $1, v.player_id, v.login_id, v.gate, v.amount
              FROM unnest($2::uuid[], $3::bigint[], $4::bigint[], $5::smallint[], $6::bigint[])
                   WITH ORDINALITY AS v(request_id, player_id, login_id, gate, amount, arrival)
             ORDER BY v.arrival
            """);
        bets.Parameters.Add(Bigint(roundId));
        bets.Parameters.Add(Uuids(rows.Select(r => r.Request.RequestId)));
        bets.Parameters.Add(Bigints(rows.Select(r => r.Request.PlayerId)));
        bets.Parameters.Add(Bigints(rows.Select(r => r.Request.LoginId)));
        bets.Parameters.Add(Smallints(rows.Select(r => (short)r.Increment.GateId)));
        bets.Parameters.Add(Bigints(rows.Select(r => r.Increment.Amount)));
        await bets.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The fate of a batch whose outcome is not known, once it is SEALED: null while the round is still open; from
    /// then on which of its requests are in the round (by request id), with the stakes as they stand; the others not taken.</summary>
    public Task<XocDiaBetBatchOutcome?> ReadBetBatchFateAsync(XocDiaBetBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        return ReadBatchAsync(batch, refuseTheRest: false, cancellationToken);
    }

    private async Task<XocDiaBetBatchOutcome?> ReadBatchAsync(XocDiaBetBatch batch, bool refuseTheRest, CancellationToken cancellationToken)
    {
        XocDiaRoundStatus status;
        await using (var command = dataSource.CreateCommand("SELECT r.status FROM game.xocdia_round AS r WHERE r.id = $1 AND r.game_id = $2"))
        {
            command.Parameters.Add(Bigint(batch.RoundId));
            command.Parameters.Add(Smallint(GameId));
            if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not short raw)
            {
                return null;
            }

            status = (XocDiaRoundStatus)raw;
        }

        if (!refuseTheRest && status == XocDiaRoundStatus.Open)
        {
            return null;
        }

        var present = new HashSet<Guid>();
        await using (var command = dataSource.CreateCommand(
            "SELECT DISTINCT b.request_id FROM game.xocdia_bet AS b WHERE b.round_id = $1 AND b.request_id = ANY($2)"))
        {
            command.Parameters.Add(Bigint(batch.RoundId));
            command.Parameters.Add(Uuids(batch.Requests.Select(r => r.RequestId)));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                present.Add(reader.GetGuid(0));
            }
        }

        var players = batch.Requests.Select(r => r.PlayerId).Distinct().ToList();
        var stakes = await ReadPlayerStakesAsync(batch.RoundId, players, cancellationToken).ConfigureAwait(false);

        var answers = new Dictionary<Guid, XocDiaBetAnswer>(batch.Requests.Count);
        foreach (var request in batch.Requests)
        {
            answers[request.RequestId] = present.Contains(request.RequestId)
                ? new XocDiaBetAnswer(XocDiaBetFate.Taken, null, stakes.TryGetValue(request.PlayerId, out var held) ? held : Empty)
                : new XocDiaBetAnswer(XocDiaBetFate.Refused, null, Empty);
        }

        return new XocDiaBetBatchOutcome(answers);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading stakes and bets
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(players);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return ToStakes(await ReadPlayerGateStakesAsync(new NpgsqlCommand(PlayerStakesSql, connection), GameId, roundId, players, cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"SELECT g.gate, g.stake FROM game.xocdia_round_gate AS g WHERE g.round_id = $1 AND {OfTheGame("$1", "$2")}");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        var totals = new Dictionary<int, long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            totals[reader.GetInt16(0)] = reader.GetInt64(1);
        }

        return totals;
    }

    public Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken) =>
        ReadBetsAfterAsync(roundId, 0, cancellationToken);

    public async Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT b.id, b.player_id, b.gate, b.amount FROM game.xocdia_bet AS b WHERE b.round_id = $1 AND b.id > $2 AND {OfTheGame("$1", "$3")} ORDER BY b.id");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Bigint(afterBetId));
        command.Parameters.Add(Smallint(GameId));
        var bets = new List<PlacedBet>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bets.Add(new PlacedBet(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt16(2), reader.GetInt64(3)));
        }

        return bets;
    }

    public async Task<IReadOnlyList<XocDiaNamedBet>> ReadNamedBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT b.id, b.player_id, p.display_name, b.gate, b.amount
              FROM game.xocdia_bet AS b
              JOIN identity.player AS p ON p.id = b.player_id
             WHERE b.round_id = $1 AND b.id > $2 AND {OfTheGame("$1", "$3")}
             ORDER BY b.id
            """);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Bigint(afterBetId));
        command.Parameters.Add(Smallint(GameId));
        var bets = new List<XocDiaNamedBet>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bets.Add(new XocDiaNamedBet(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2), reader.GetInt16(3), reader.GetInt64(4)));
        }

        return bets;
    }

    public async Task<IReadOnlyList<XocDiaRoundPlayer>> ReadRoundPlayersAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT rp.player_id, p.display_name, rp.stake, rp.returned
              FROM game.xocdia_round_player AS rp
              JOIN identity.player AS p ON p.id = rp.player_id
             WHERE rp.round_id = $1 AND {OfTheGame("$1", "$2")}
             ORDER BY rp.player_id
            """);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        var players = new List<XocDiaRoundPlayer>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            players.Add(new XocDiaRoundPlayer(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), reader.IsDBNull(3) ? null : reader.GetInt64(3)));
        }

        return players;
    }

    public async Task<IReadOnlyList<XocDiaHistoryRound>> ReadPlayerHistoryAsync(short room, long playerId, int limit, int skip, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(skip);

        // The result is computed HERE and only for a settled round: the coins of a round in play never leave the database
        // by this read (a history row is sent to the client, which shows "waiting" for one in play — but sends it on).
        var rounds = new List<(long Id, XocDiaHistoryRound Round)>(limit);
        await using (var command = dataSource.CreateCommand(
            $"""
            SELECT r.id, r.gn, r.status, r.opens_at, p.stake, p.returned,
                   CASE WHEN r.status = {(short)XocDiaRoundStatus.Settled} THEN (r.coin1 + r.coin2 + r.coin3 + r.coin4)::integer END
              FROM game.xocdia_round_player AS p
              JOIN game.xocdia_round AS r ON r.id = p.round_id
             WHERE p.player_id = $1 AND r.game_id = $2 AND r.room = $3
             ORDER BY p.round_id DESC
             LIMIT $4 OFFSET $5
            """,
            QuickStatement))
        {
            command.Parameters.Add(Bigint(playerId));
            command.Parameters.Add(Smallint(GameId));
            command.Parameters.Add(Smallint(room));
            command.Parameters.Add(Integer(limit));
            command.Parameters.Add(Integer(skip));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds.Add((reader.GetInt64(0), new XocDiaHistoryRound(
                    reader.GetInt64(1),
                    (XocDiaRoundStatus)reader.GetInt16(2),
                    reader.GetFieldValue<DateTimeOffset>(3),
                    reader.GetInt64(4),
                    reader.IsDBNull(5) ? null : reader.GetInt64(5),
                    reader.IsDBNull(6) ? null : reader.GetInt32(6),
                    Empty)));
            }
        }

        if (rounds.Count == 0)
        {
            return [];
        }

        var gates = new Dictionary<long, Dictionary<int, long>>();
        await using (var command = dataSource.CreateCommand(
            """
            SELECT b.round_id, b.gate, sum(b.amount)::bigint
              FROM game.xocdia_bet AS b
             WHERE b.player_id = $1 AND b.round_id = ANY ($2)
             GROUP BY b.round_id, b.gate
            """,
            QuickStatement))
        {
            command.Parameters.Add(Bigint(playerId));
            command.Parameters.Add(Bigints(rounds.Select(round => round.Id)));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!gates.TryGetValue(reader.GetInt64(0), out var ofRound))
                {
                    ofRound = [];
                    gates[reader.GetInt64(0)] = ofRound;
                }

                ofRound[reader.GetInt16(1)] = reader.GetInt64(2);
            }
        }

        return [.. rounds.Select(round => round.Round with { Gates = gates.TryGetValue(round.Id, out var ofRound) ? ofRound : Empty })];
    }

    public async Task<IReadOnlyList<XocDiaTopBettor>> ReadTopBettorsAsync(
        short room, DateTimeOffset openedFrom, DateTimeOffset openedUntil, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // No index on opens_at: the window's rounds are found by the room's numbers, as Sicbo's ranking finds its own — `b`
        // walks the (game_id, room, gn) index down to the newest round that opened before the start, and the rounds from it
        // on are an index range.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT w.player_id, pl.display_name, w.total
              FROM (SELECT p.player_id, sum(p.stake)::bigint AS total
                      FROM game.xocdia_round AS r
                      JOIN game.xocdia_round_player AS p ON p.round_id = r.id
                     WHERE r.game_id = $1 AND r.room = $2
                       AND r.gn >= coalesce((SELECT b.gn
                                               FROM game.xocdia_round AS b
                                              WHERE b.game_id = $1 AND b.room = $2 AND b.opens_at < $3
                                              ORDER BY b.gn DESC
                                              LIMIT 1), 0)
                       AND r.opens_at >= $3 AND r.opens_at < $4
                       AND r.status IN ({(short)XocDiaRoundStatus.Open}, {(short)XocDiaRoundStatus.Closed}, {(short)XocDiaRoundStatus.Settled})
                       AND NOT EXISTS (SELECT FROM identity.player AS t
                                        WHERE t.id = p.player_id AND (t.is_test_account OR t.kind = 3 OR t.status = 3))
                     GROUP BY p.player_id) AS w
              JOIN identity.player AS pl ON pl.id = w.player_id
             ORDER BY w.total DESC, w.player_id
             LIMIT $5
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(room));
        command.Parameters.Add(Timestamp(openedFrom));
        command.Parameters.Add(Timestamp(openedUntil));
        command.Parameters.Add(Integer(count));
        var bettors = new List<XocDiaTopBettor>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bettors.Add(new XocDiaTopBettor(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return bettors;
    }

    private static async Task<List<PlacedBet>> ReadBetsAsync(LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            "SELECT b.id, b.player_id, b.gate, b.amount FROM game.xocdia_bet AS b WHERE b.round_id = $1 ORDER BY b.id");
        command.Parameters.Add(Bigint(roundId));
        var bets = new List<PlacedBet>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bets.Add(new PlacedBet(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt16(2), reader.GetInt64(3)));
        }

        return bets;
    }

    private static readonly string PlayerStakesSql =
        $"SELECT b.player_id, b.gate, sum(b.amount) FROM game.xocdia_bet AS b WHERE b.round_id = $1 AND b.player_id = ANY($2) AND {OfTheGame("$1", "$3")} GROUP BY b.player_id, b.gate";

    private static async Task<List<(long Player, int Gate, long Amount)>> ReadPlayerGateStakesAsync(
        NpgsqlCommand command, short gameId, long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken)
    {
        var rows = new List<(long, int, long)>();
        if (players.Count == 0)
        {
            return rows;
        }

        await using (command)
        {
            command.Parameters.Add(Bigint(roundId));
            command.Parameters.Add(Bigints(players));
            command.Parameters.Add(Smallint(gameId));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rows.Add((reader.GetInt64(0), reader.GetInt16(1), reader.GetInt64(2)));
            }
        }

        return rows;
    }

    private static async Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(
        LedgerTransactionContext context, short gameId, long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken) =>
        ToStakes(await ReadPlayerGateStakesAsync(context.CreateCommand(PlayerStakesSql), gameId, roundId, players, cancellationToken).ConfigureAwait(false));

    private static Dictionary<long, IReadOnlyDictionary<int, long>> ToStakes(List<(long Player, int Gate, long Amount)> rows)
    {
        var stakes = new Dictionary<long, IReadOnlyDictionary<int, long>>();
        foreach (var group in rows.GroupBy(r => r.Player))
        {
            stakes[group.Key] = group.ToDictionary(r => r.Gate, r => r.Amount);
        }

        return stakes;
    }

    private async Task<List<long>> ReadPlayersOfRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT p.player_id FROM game.xocdia_round_player AS p WHERE p.round_id = $1 AND {OfTheGame("$1", "$2")}", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        var players = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            players.Add(reader.GetInt64(0));
        }

        return players;
    }

    private static async Task<Dictionary<long, long>> ReadPositionsAsync(LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand("SELECT p.player_id, p.stake FROM game.xocdia_round_player AS p WHERE p.round_id = $1");
        command.Parameters.Add(Bigint(roundId));
        var positions = new Dictionary<long, long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            positions.Add(reader.GetInt64(0), reader.GetInt64(1));
        }

        return positions;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading a round row
    // ---------------------------------------------------------------------------------------------------------------------

    private const string RoundColumns =
        """
        r.id, r.room, r.gn, r.status, r.min_stake, r.opens_at, r.betting_at, r.closes_at, r.reveals_at, r.settles_at,
        r.ends_at, r.closed_at, r.settled_at, r.voided_at, r.coin1, r.coin2, r.coin3, r.coin4, r.result_key,
        r.slot1, r.slot2, r.slot3, r.slot4
        """;

    private const string SelectRound = $"SELECT {RoundColumns} FROM game.xocdia_round AS r";

    private const int RoundColumnCount = 23;

    private static async Task<XocDiaRoundRecord?> ReadRoundAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRound(reader) : null;
    }

    private static XocDiaRoundRecord ReadRound(NpgsqlDataReader reader)
    {
        DateTimeOffset At(int ordinal) => reader.GetFieldValue<DateTimeOffset>(ordinal);
        DateTimeOffset? MaybeAt(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

        var coins = new Coins((CoinFace)reader.GetInt16(14), (CoinFace)reader.GetInt16(15), (CoinFace)reader.GetInt16(16), (CoinFace)reader.GetInt16(17));
        return new XocDiaRoundRecord(
            reader.GetInt64(0),
            reader.GetInt16(1),
            reader.GetInt64(2),
            (XocDiaRoundStatus)reader.GetInt16(3),
            reader.GetInt64(4),
            new RoundTimes(At(5), At(6), At(7), At(8), At(9), At(10)),
            MaybeAt(11),
            MaybeAt(12),
            MaybeAt(13),
            new RoundDraw(coins, reader.GetString(18)),
            reader.IsDBNull(19) ? null : [reader.GetInt16(19), reader.GetInt16(20), reader.GetInt16(21), reader.GetInt16(22)]);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The fence and parameters
    // ---------------------------------------------------------------------------------------------------------------------

    private static string HeldBy(string? round, string holder, string epoch, string game, string? and = null) => $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {(round is null ? game : $"{round}.game_id")} AND held.game_id = {game}
                   AND held.holder_id = {holder} AND held.epoch = {epoch} AND held.expires_at > clock_timestamp(){(and is null ? "" : $" AND {and}")})
        """;

    /// <summary>
    /// That the round <paramref name="round"/> names is one of the store's game (<paramref name="game"/>): what binds a statement
    /// that names a round by its id to the store's version — a round of the family's other version is, to this store, a round
    /// that does not exist. A transition needs none: <see cref="HeldBy"/> asks the round's game to be the lease's and the store's.
    /// </summary>
    private static string OfTheGame(string round, string game) =>
        $"EXISTS (SELECT 1 FROM game.xocdia_round AS own WHERE own.id = {round} AND own.game_id = {game})";

    private const string PresentAtClose = "held.acquired_at <= r.closes_at";

    private const string AbsentAtClose = "held.acquired_at > r.closes_at";

    private const string NoCloseOverdue =
        "NOT EXISTS (SELECT 1 FROM game.xocdia_round AS due WHERE due.game_id = l.game_id AND due.status = 1 AND due.closes_at < clock.at)";

    private const string OwnLeaseRow = "l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2";

    private const string LeaseRow = $"{OwnLeaseRow} AND l.expires_at > clock_timestamp()";

    private static readonly IReadOnlyDictionary<int, long> Empty = new Dictionary<int, long>();

    /// <summary>$1 holder, $2 epoch, $3 game: the parameters <see cref="HeldBy"/> and the lease rows name.</summary>
    private void AddLease(NpgsqlCommand command, XocDiaLease lease)
    {
        command.Parameters.Add(Uuid(lease.HolderId));
        command.Parameters.Add(Bigint(lease.Epoch));
        command.Parameters.Add(Smallint(GameId));
    }

    private static int Milliseconds(TimeSpan span) => checked((int)span.TotalMilliseconds);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Uuid(Guid value) => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter Bigints(IEnumerable<long> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = values.ToArray() };

    private static NpgsqlParameter Smallints(IEnumerable<short> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = values.ToArray() };

    private static NpgsqlParameter Uuids(IEnumerable<Guid> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid, Value = values.ToArray() };

    private sealed class TransitionRefusedException() : Exception("The xocdia round transition did not apply.");

    private sealed class LockListOutdatedException() : Exception("The xocdia round changed after its accounts to lock were read.");

    private sealed class NothingTakenException(XocDiaBetBatchOutcome outcome) : Exception("No request of the batch was taken.")
    {
        public XocDiaBetBatchOutcome Outcome { get; } = outcome;
    }
}
