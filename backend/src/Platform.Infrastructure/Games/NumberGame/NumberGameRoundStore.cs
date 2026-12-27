using System.Data;
using System.Globalization;
using Games.NumberGame;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.NumberGame;

/// <summary>
/// Number Game 609's rounds in the database (V900; docs/cong/go88/HOP-DONG-NUMBER-GAME.md §3): a round is a row and so is each of its
/// three betting windows. Every transition is an UPDATE conditional on the status it leaves, checked to touch one row (CLAUDE.md §3.2
/// rule 18), fenced by the lease epoch the driver holds; transitions that move money do it in the same ledger transaction
/// (<see cref="PostgresLedger.PostWithinLockedAsync"/>). A transition that does not apply returns false and changes nothing: the caller
/// reads the round again and decides from what it finds.
/// </summary>
/// <remarks>
/// A house game: every bet stands alone against house_capital. A window holds no ball until its CLOSE draws one, and nothing changes
/// once betting has stopped: the close locks the segment FOR UPDATE, which waits for every bet in flight (a bet holds the row FOR SHARE)
/// and none can follow, so the levers see every bet. The money is computed at the settlement from the frozen bets with
/// <see cref="NumberGameRules.SettleSegment"/>, at the rate each bet was taken at — the SERVER's rate, never the one the client showed.
/// Everything a lever weighs is read from the database, so a host that restarts mid-round weighs the same thing (the lead, 2026-12-27).
/// Times that decide a round are the database's (<c>clock_timestamp()</c>).
/// </remarks>
public sealed partial class NumberGameRoundStore(
    NpgsqlDataSource dataSource,
    PostgresLedger ledger,
    TimeProvider time,
    IConfiguration? configuration = null,
    ILogger<NumberGameRoundStore>? logger = null) : INumberGameRoundStore
{
    /// <summary>The lease's statements and the driver's reads: a handful of rows by their key, bounded (two seconds).</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    private const short GameId = NumberGameGame.GameId;

    /// <summary>The cryptographic source of the balls and of the admin levers: the draw, the auto-lose roll, the tie among equal balls.</summary>
    private static readonly NumberGameCryptoRandomSource Drawer = new();

    /// <summary>The close's savepoint before the levers' statements: refused, they are undone and the close goes on with a fair draw.</summary>
    private const string LeverSavepoint = "levers";

    /// <summary>The line of levers the database refused, held back (<see cref="LeverLines"/>); none without a logger.</summary>
    private readonly LeverLines? _leverLines = logger is null ? null : new LeverLines(logger);

    /// <summary>The rhythm each table opens its rounds on: the tables' own, or a test's.</summary>
    public IReadOnlyDictionary<short, NumberGameSchedule>? Schedules { get; init; }

    /// <summary>The rhythm of a table.</summary>
    public NumberGameSchedule ScheduleOf(short tableId) =>
        Schedules is not null && Schedules.TryGetValue(tableId, out var own) ? own : NumberGameTable.ById(tableId).Schedule;

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease (this game's, over the rounds of all six of its tables)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes the lease when it is free — expired, offered by a draining holder while no open window is past its close, or held by this
    /// same host — and bumps the epoch. Asked again by the holder id the row still names, it keeps the stamp of its first acquisition.
    /// Null when another host holds it.
    /// </summary>
    public async Task<NumberGameLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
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
            ? new NumberGameLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(NumberGameLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE {OwnLeaseRow}",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(NumberGameLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand($"UPDATE game.lease AS l SET offered = true WHERE {LeaseRow}", QuickStatement);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading rounds
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<NumberGameStanding> ReadStandingAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT l.holder_host, l.holder_id, l.epoch, l.acquired_at, l.expires_at, l.offered, clock_timestamp() "
            + "FROM game.lease AS l WHERE l.game_id = $1",
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Game {GameId} has no lease row: V900 inserts it.");
        }

        var holder = reader.IsDBNull(0)
            ? null
            : new NumberGameLease(reader.GetString(0), reader.GetGuid(1), reader.GetInt64(2));
        return new NumberGameStanding(
            holder,
            reader.GetFieldValue<DateTimeOffset>(3),
            reader.GetFieldValue<DateTimeOffset>(4),
            reader.GetBoolean(5),
            reader.GetFieldValue<DateTimeOffset>(6));
    }

    public async Task<NumberGameRoundState?> ReadLatestRoundAsync(short tableId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            StateSql("WHERE q.game_id = $1 AND q.table_id = $2 ORDER BY q.counter DESC LIMIT 1"), QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(tableId));
        return await ReadStateAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<NumberGameRoundState?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(StateSql("WHERE q.id = $1 AND q.game_id = $2"), QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        return await ReadStateAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<NumberGameRoundState?> ReadRoundOfSegmentAsync(long segmentId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            StateSql("WHERE q.game_id = $2 AND q.id = (SELECT w.round_id FROM game.number_game_segment AS w WHERE w.id = $1)"),
            QuickStatement);
        command.Parameters.Add(Bigint(segmentId));
        command.Parameters.Add(Smallint(GameId));
        return await ReadStateAsync(command, cancellationToken).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Transitions
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens the table's next round: number one above its last, the rhythm laid on the database's clock, and its three windows written
    /// at once — the first open, the other two waiting their turn, each with the window it will take bets in. Null when it cannot: the
    /// lease is not held, the switch is closed, the newest round is still live, or it is done and its end has not come on the database's
    /// clock. No escrow account is opened here: the first bet opens it.
    /// </summary>
    public async Task<NumberGameRoundState?> OpenAsync(NumberGameLease lease, short tableId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var schedule = ScheduleOf(tableId);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at),
            opened AS (
                INSERT INTO game.number_game_round (game_id, table_id, counter, opens_at, segment_seconds, ends_at)
                SELECT $3, $4,
                       coalesce((SELECT max(p.counter) FROM game.number_game_round AS p WHERE p.game_id = $3 AND p.table_id = $4), 0) + 1,
                       clock.at, $5, clock.at + make_interval(secs => ($5 * {NumberGameGame.Segments} + $6)::double precision)
                  FROM clock
                 WHERE {HeldBy(null, "$1", "$2", "$3")}
                   AND {GameSwitchStore.IsOpen("$3")}
                   AND NOT EXISTS (SELECT 1
                                     FROM (SELECT p.status, p.ends_at
                                             FROM game.number_game_round AS p
                                            WHERE p.game_id = $3 AND p.table_id = $4
                                            ORDER BY p.counter DESC
                                            LIMIT 1) AS last
                                    WHERE last.status IN ({(short)NumberGameRoundStatus.Running}, {(short)NumberGameRoundStatus.Voiding})
                                       OR (last.status IN ({(short)NumberGameRoundStatus.Settled}, {(short)NumberGameRoundStatus.Voided})
                                           AND clock.at < last.ends_at))
                ON CONFLICT DO NOTHING
                RETURNING *),
            windows AS (
                INSERT INTO game.number_game_segment (round_id, table_id, segment, status, opens_at, closes_at)
                SELECT o.id, o.table_id, n,
                       CASE WHEN n = 1 THEN {(short)NumberGameSegmentStatus.Open} ELSE {(short)NumberGameSegmentStatus.Pending} END,
                       o.opens_at + make_interval(secs => ((n - 1) * o.segment_seconds)::double precision),
                       o.opens_at + make_interval(secs => (n * o.segment_seconds)::double precision)
                  FROM opened AS o, generate_series(1, {NumberGameGame.Segments}) AS n
                RETURNING round_id)
            SELECT {RoundColumns} FROM opened AS r WHERE EXISTS (SELECT 1 FROM windows)
            """);
        AddLease(command, lease);
        command.Parameters.Add(Smallint(tableId));
        command.Parameters.Add(Smallint(checked((short)schedule.Segment.TotalSeconds)));
        command.Parameters.Add(Integer(checked((int)schedule.Gap.TotalSeconds)));
        var opened = await ReadRoundOnlyAsync(command, cancellationToken).ConfigureAwait(false);
        return opened is null ? null : await ReadRoundAsync(opened.Id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Closes a window (1 → 2) and fixes its ball — no money moves. The segment is locked FOR UPDATE, which waits for every bet in
    /// flight (each holds the row FOR SHARE) and none can follow; the levers read its bets after it. While public sign-up is closed (the
    /// lab, docs/TINH-NANG-CHO-PHEP.md) the admin's levers run first: the ball the table's pending set result has for this window, else
    /// auto-lose (game.result_control, only with bets to settle here: of the balls still in the drum, one the house keeps most on).
    /// Otherwise — without a configuration (tests), or while sign-up is open — a fair draw out of the drum. A lever statement the
    /// database refuses rolls back to the savepoint and the window closes on a fair draw: a lever is never in the way of a close. Not
    /// closed when the window is not open, not yet due on the database's clock, or the lease is not held — or was taken only AFTER the
    /// close time: no driver was there, and the round is refunded (<see cref="FreezeMissedCloseAsync"/>).
    /// </summary>
    public async Task<NumberGameClose> CloseSegmentAsync(NumberGameLease lease, long segmentId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var levers = configuration is not null && IdentityOptions.RegistrationClosed(configuration);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        NumberGameRoundState state;
        await using (var locking = new NpgsqlCommand(
            $"""
            SELECT {SegmentColumns}
              FROM game.number_game_segment AS s
              JOIN game.number_game_round AS r ON r.id = s.round_id
             WHERE s.id = $4 AND r.game_id = $3 AND s.status = {(short)NumberGameSegmentStatus.Open}
               AND s.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
               FOR UPDATE OF s
            """,
            connection,
            transaction))
        {
            AddLease(locking, lease);
            locking.Parameters.Add(Bigint(segmentId));
            await using var row = await locking.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await row.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return new NumberGameClose(false, null, null);
            }
        }

        // Everything a draw or a lever needs, read from the database under that lock (the lead, 2026-12-27): a host that restarted
        // mid-round weighs exactly what one that did not would.
        var reading = new NpgsqlCommand(
            StateSql("WHERE q.id = (SELECT w.round_id FROM game.number_game_segment AS w WHERE w.id = $1)"), connection, transaction);
        reading.Parameters.Add(Bigint(segmentId));
        state = await ReadStateAsync(reading, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Number game 609 segment {segmentId} was locked to close and has no round.");
        var segment = state.Segments.Single(s => s.Id == segmentId);
        var pool = state.Pool;

        short? ball = null;
        NumberGameLever? lever = null;
        long? bindOverride = null;
        if (levers)
        {
            await transaction.SaveAsync(LeverSavepoint, cancellationToken).ConfigureAwait(false);
            try
            {
                (ball, lever, bindOverride) = await PullLeversAsync(connection, transaction, state, segment, pool, cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException error)
            {
                // Said, as Lô Đề's draw says it (LoDeDrawStore): a refusal that lasts (a grant lost) silences every lever of every round.
                await transaction.RollbackAsync(LeverSavepoint, cancellationToken).ConfigureAwait(false);
                (ball, lever, bindOverride) = (null, null, null);
                _leverLines?.Write(time, error, segment.RoundId, segment.Segment);
            }
        }

        ball ??= checked((short)NumberGameDraw.NextBall(pool, Drawer));
        await using (var close = new NpgsqlCommand(
            $"""
            UPDATE game.number_game_segment AS s
               SET status = {(short)NumberGameSegmentStatus.Closed}, closed_at = clock_timestamp(), ball = $5, steered = $6
             WHERE s.id = $4 AND s.status = {(short)NumberGameSegmentStatus.Open} AND s.closes_at <= clock_timestamp()
               AND EXISTS (SELECT 1 FROM game.number_game_round AS r
                            WHERE r.id = s.round_id AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)})
            """,
            connection,
            transaction))
        {
            AddLease(close, lease);
            close.Parameters.Add(Bigint(segmentId));
            close.Parameters.Add(Smallint(ball.Value));
            close.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = lever is not null });
            if (await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Number game 609 segment {segmentId} was locked to close and did not close.");
            }
        }

        if (bindOverride is { } overrideId)
        {
            await using var mark = new NpgsqlCommand(
                """
                UPDATE game.number_game_result_override
                   SET status = 2, applied_round_id = $2, applied_at = clock_timestamp()
                 WHERE id = $1 AND status = 1
                """,
                connection,
                transaction);
            mark.Parameters.Add(Bigint(overrideId));
            mark.Parameters.Add(Bigint(segment.RoundId));
            if (await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException(
                    $"Number game 609 round {segment.RoundId}: the set result {overrideId} it laid is no longer pending.");
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new NumberGameClose(true, ball, lever);
    }

    /// <summary>
    /// The admin's levers, in the close's transaction after the segment's lock: the ball this window's turn has in the table's set
    /// result, else the auto-lose dial (only with bets that settle here). Nothing: the window is drawn fairly.
    /// </summary>
    private static async Task<(short? Ball, NumberGameLever? Lever, long? BindOverride)> PullLeversAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        NumberGameRoundState state,
        NumberGameSegmentRecord segment,
        NumberGamePool pool,
        CancellationToken cancellationToken)
    {
        // The round's own set result if one is already bound to it; otherwise the table's pending one, which this close binds.
        await using (var pending = new NpgsqlCommand(
            """
            SELECT o.id, o.balls, o.status
              FROM game.number_game_result_override AS o
             WHERE (o.applied_round_id = $3 AND o.status = 2)
                OR (o.game_id = $1 AND o.table_id = $2 AND o.status = 1)
             ORDER BY o.status DESC
             LIMIT 1
               FOR UPDATE SKIP LOCKED
            """,
            connection,
            transaction))
        {
            pending.Parameters.Add(Smallint(GameId));
            pending.Parameters.Add(Smallint(state.Round.TableId));
            pending.Parameters.Add(Bigint(state.Round.Id));
            await using var row = await pending.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await row.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = row.GetInt64(0);
                var set = row.GetFieldValue<short[]>(1);
                var pendingStill = row.GetInt16(2) == 1;
                // The ball this window's turn has, if the admin laid one that far and it is still in the drum; a set result is bound to
                // the round at its FIRST close, whether or not it reaches as far as this window.
                var wanted = segment.Segment <= set.Length ? set[segment.Segment - 1] : (short?)null;
                if (wanted is { } laid && !pool.Holds(laid) && pool.Board.IsBall(laid))
                {
                    return (laid, NumberGameLever.SetResult, pendingStill ? id : null);
                }

                if (pendingStill)
                {
                    // Bound now even though this window draws fairly: the windows after it take the balls that follow.
                    return (null, null, id);
                }
            }
        }

        var bets = await ReadPlacedBetsAsync(new NpgsqlCommand(SegmentBetsSql, connection, transaction), segment.Id, cancellationToken).ConfigureAwait(false);
        if (bets.Count == 0)
        {
            return (null, null, null);
        }

        int percent;
        await using (var control = new NpgsqlCommand(
            "SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = $1), 0)", connection, transaction))
        {
            control.Parameters.Add(Smallint(GameId));
            // coalesce(smallint, 0) comes back as int4 (the literal 0 is int4).
            percent = Convert.ToInt32(await control.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        }

        return NumberGameAutoLose.Strikes(percent, Drawer.NextBelow(100))
            ? (checked((short)NumberGameAutoLose.Worst(pool, segment.Segment, bets, Drawer)), NumberGameLever.AutoLose, null)
            : (null, null, null);
    }

    /// <summary>Freezes a running round to void it (1 → 5) when the game stops with nobody to hand it to, while its window is NOT yet due.</summary>
    public Task<bool> FreezeForVoidAsync(NumberGameLease lease, long roundId, CancellationToken cancellationToken) =>
        FreezeAsync(lease, roundId, "s.closes_at > clock_timestamp()", PresentAtCloseOfOpenSegment, cancellationToken);

    /// <summary>Freezes a running round whose close was MISSED (1 → 5): the lease was taken after the close time; refunded, never played late.</summary>
    public Task<bool> FreezeMissedCloseAsync(NumberGameLease lease, long roundId, CancellationToken cancellationToken) =>
        FreezeAsync(lease, roundId, "true", AbsentAtCloseOfOpenSegment, cancellationToken);

    /// <summary>
    /// 1 → 5 on the round and 0/1 → 4 on every window of it that has not run, in one transaction. A window already closed (2) is not
    /// frozen: its ball is fixed and its money has to be settled, not thrown away.
    /// </summary>
    private async Task<bool> FreezeAsync(
        NumberGameLease lease, long roundId, string windowCondition, string leaseCondition, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        await using (var freeze = new NpgsqlCommand(
            $"""
            UPDATE game.number_game_round AS r
               SET status = {(short)NumberGameRoundStatus.Voiding}
             WHERE r.id = $4 AND r.game_id = $3 AND r.status = {(short)NumberGameRoundStatus.Running}
               AND {HeldBy("r", "$1", "$2", "$3", leaseCondition)}
               AND NOT EXISTS (SELECT 1 FROM game.number_game_segment AS c
                                WHERE c.round_id = r.id AND c.status = {(short)NumberGameSegmentStatus.Closed})
               AND EXISTS (SELECT 1 FROM game.number_game_segment AS s
                            WHERE s.round_id = r.id AND s.status = {(short)NumberGameSegmentStatus.Open} AND {windowCondition})
            """,
            connection,
            transaction))
        {
            AddLease(freeze, lease);
            freeze.Parameters.Add(Bigint(roundId));
            if (await freeze.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return false;
            }
        }

        await using (var windows = new NpgsqlCommand(
            $"""
            UPDATE game.number_game_segment AS s
               SET status = {(short)NumberGameSegmentStatus.Voided}
             WHERE s.round_id = $1
               AND s.status IN ({(short)NumberGameSegmentStatus.Pending}, {(short)NumberGameSegmentStatus.Open})
            """,
            connection,
            transaction))
        {
            windows.Parameters.Add(Bigint(roundId));
            if (await windows.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0)
            {
                throw new InvalidOperationException($"Number game 609 round {roundId} froze with no window left to void.");
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Paying: a window's settlement, and a frozen round's refund
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Settles a closed window (2 → 3) in ONE ledger transaction: the round's escrow pays every winning bet of this window its stake ×
    /// its rate, house_capital takes what is left or pays what is missing, each player's result for this window is written, and the next
    /// window opens — or, at the third, the round ends. The money is computed here from the frozen bets and the ball the row has held
    /// since its close, after checking that the escrow holds every stake the round has not paid out yet and that the bets and the
    /// positions agree player by player. True when this call — or an earlier attempt under the same key — settled it.
    /// </summary>
    public async Task<bool> SettleSegmentAsync(NumberGameLease lease, long segmentId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var state = await ReadRoundOfSegmentAsync(segmentId, cancellationToken).ConfigureAwait(false);
        if (state is null || state.Segments.SingleOrDefault(s => s.Id == segmentId) is not { Status: NumberGameSegmentStatus.Closed } segment)
        {
            return false;
        }

        var roundId = state.Round.Id;
        var transition = $"""
            UPDATE game.number_game_segment AS s
               SET status = {(short)NumberGameSegmentStatus.Settled}, settled_at = clock_timestamp()
             WHERE s.id = $4 AND s.status = {(short)NumberGameSegmentStatus.Closed}
               AND EXISTS (SELECT 1 FROM game.number_game_round AS r
                            WHERE r.id = s.round_id AND r.game_id = $3 AND {HeldBy("r", "$1", "$2", "$3")})
            """;

        // Which accounts to lock, read before and outside the transaction — nothing more: the transaction reads again.
        var seen = await ReadPlayersOfSegmentAsync(segmentId, cancellationToken).ConfigureAwait(false);
        if (seen.Count == 0)
        {
            // Nobody bet on this window: no money to move. The statement itself requires it, so one with a position never ends here.
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var plain = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
            await using (var command = new NpgsqlCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.number_game_round_player AS p WHERE p.segment_id = s.id)",
                connection,
                plain))
            {
                AddLease(command, lease);
                command.Parameters.Add(Bigint(segmentId));
                if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
                {
                    return false;
                }
            }

            await MoveOnAsync(sql => new NpgsqlCommand(sql, connection, plain), roundId, segment.Segment, cancellationToken).ConfigureAwait(false);
            await plain.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return true;
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, seen, cancellationToken).ConfigureAwait(false);
        if (mains.Count != seen.Count)
        {
            throw new InvalidOperationException(
                $"Number game 609 round {roundId}: players without a main account: {string.Join(", ", seen.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.NumberGameRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var toLock = mains.Values.Append(escrow).Append(house).ToList();
        var key = IdempotencyKey.From($"ng609:settle:{segmentId.ToString(CultureInfo.InvariantCulture)}");
        var reference = new LedgerReference(LedgerReferenceKind.NumberGameRound, roundId);
        var intent = string.Create(
            CultureInfo.InvariantCulture, $"number game 609 round {roundId} segment {segment.Segment} settle");

        try
        {
            await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Settle,
                    reference,
                    intent,
                    toLock,
                    async (context, balances, ct) =>
                    {
                        await using (var command = context.CreateCommand(transition))
                        {
                            AddLease(command, lease);
                            command.Parameters.Add(Bigint(segmentId));
                            if (await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
                            {
                                throw new TransitionRefusedException();
                            }
                        }

                        // The transition holds the segment row and it was closed before it: no bet can be written for it any more. THIS
                        // read is what the window ends with, and what is paid.
                        var positions = await ReadPositionsAsync(context, segmentId, ct).ConfigureAwait(false);
                        foreach (var player in positions.Keys)
                        {
                            if (!mains.ContainsKey(player))
                            {
                                throw new LockListOutdatedException();
                            }
                        }

                        // The escrow holds the stakes of every position of the round that has not been paid out — this window's among them.
                        var owed = await ReadUnpaidStakeAsync(context, roundId, ct).ConfigureAwait(false);
                        if (balances[escrow] != owed)
                        {
                            throw new NumberGameEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {owed} unpaid");
                        }

                        var postings = await SettlementPostingsAsync(context, state, segment, positions, mains, escrow, house, ct).ConfigureAwait(false);
                        await MoveOnAsync(context.CreateCommand, roundId, segment.Segment, ct).ConfigureAwait(false);
                        return postings;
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

    /// <summary>Refunds every stake of a frozen round that was never paid (5 → 4) in ONE ledger transaction, with the same escrow check.</summary>
    public async Task<bool> VoidAsync(NumberGameLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var transition = $"""
            UPDATE game.number_game_round AS r
               SET status = {(short)NumberGameRoundStatus.Voided}, voided_at = clock_timestamp()
             WHERE r.id = $4 AND r.game_id = $3 AND r.status = {(short)NumberGameRoundStatus.Voiding}
               AND {HeldBy("r", "$1", "$2", "$3")}
            """;

        var seen = await ReadUnpaidPlayersOfRoundAsync(roundId, cancellationToken).ConfigureAwait(false);
        if (seen.Count == 0)
        {
            await using var command = dataSource.CreateCommand(
                $"""
                {transition}
                  AND NOT EXISTS (SELECT 1
                                    FROM game.number_game_round_player AS p
                                    JOIN game.number_game_segment AS s ON s.id = p.segment_id
                                   WHERE s.round_id = r.id AND p.returned IS NULL)
                """);
            AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, seen, cancellationToken).ConfigureAwait(false);
        if (mains.Count != seen.Count)
        {
            throw new InvalidOperationException(
                $"Number game 609 round {roundId}: players without a main account: {string.Join(", ", seen.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.NumberGameRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var key = IdempotencyKey.From($"ng609:void:{roundId.ToString(CultureInfo.InvariantCulture)}");
        var intent = string.Create(CultureInfo.InvariantCulture, $"number game 609 round {roundId} void");

        try
        {
            await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.VoidRefund,
                    new LedgerReference(LedgerReferenceKind.NumberGameRound, roundId),
                    intent,
                    mains.Values.Append(escrow).ToList(),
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

                        var unpaid = await ReadUnpaidPositionsAsync(context, roundId, ct).ConfigureAwait(false);
                        foreach (var player in unpaid.Select(row => row.PlayerId))
                        {
                            if (!mains.ContainsKey(player))
                            {
                                throw new LockListOutdatedException();
                            }
                        }

                        var owed = unpaid.Sum(row => row.Stake);
                        if (balances[escrow] != owed)
                        {
                            throw new NumberGameEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {owed} unpaid");
                        }

                        await WriteResultsAsync(context, unpaid.Select(row => (row.SegmentId, row.PlayerId, row.Stake)).ToList(), ct).ConfigureAwait(false);
                        var postings = unpaid
                            .GroupBy(row => row.PlayerId)
                            .Select(player => new Posting(mains[player.Key], player.Sum(row => row.Stake)))
                            .ToList();
                        postings.Add(new Posting(escrow, -owed));
                        return postings;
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

    /// <summary>
    /// What a settled window pays, and the result written on each of its positions. The bets are read under the window's lock, settled
    /// by the rules at the rate each was taken at, and held against the positions: two records of one set of stakes.
    /// </summary>
    private static async Task<IEnumerable<Posting>> SettlementPostingsAsync(
        LedgerTransactionContext context,
        NumberGameRoundState state,
        NumberGameSegmentRecord segment,
        Dictionary<long, long> positions,
        IReadOnlyDictionary<long, AccountId> mains,
        AccountId escrow,
        AccountId house,
        CancellationToken cancellationToken)
    {
        var roundId = state.Round.Id;
        var balls = await ReadBallsAsync(context, roundId, cancellationToken).ConfigureAwait(false);
        var settled = NumberGamePool.After(NumberGameBoard.Of(state.Round.Table.Variant), balls);
        if (settled.Drawn.Count < segment.Segment)
        {
            throw new NumberGameEscrowMismatchException(roundId, $"segment {segment.Segment} has no ball to settle on");
        }

        var bets = await ReadPlacedBetsAsync(context.CreateCommand(SegmentBetsSql), segment.Id, cancellationToken).ConfigureAwait(false);
        var settlement = NumberGameRules.SettleSegment(
            NumberGamePool.After(settled.Board, settled.Drawn.Take(segment.Segment)), segment.Segment, bets);

        // The bets and the positions are two records of one set of stakes: they agree player by player, or nothing is paid.
        var stakes = bets.GroupBy(bet => bet.PlayerId).ToDictionary(player => player.Key, player => player.Sum(bet => bet.Amount));
        if (stakes.Count != positions.Count
            || stakes.Any(player => !positions.TryGetValue(player.Key, out var stake) || stake != player.Value)
            || settlement.Staked != positions.Values.Sum())
        {
            throw new NumberGameEscrowMismatchException(roundId, "the bets and the positions do not hold the same stakes");
        }

        var players = positions.Keys.Order().ToList();
        await WriteResultsAsync(
            context,
            players.Select(player => (segment.Id, player, settlement.ReturnedByPlayer[player])).ToList(),
            cancellationToken).ConfigureAwait(false);

        var postings = new List<Posting>(players.Count + 2) { new(escrow, -settlement.Staked) };
        postings.AddRange(players.Where(player => settlement.ReturnedByPlayer[player] > 0)
            .Select(player => new Posting(mains[player], settlement.ReturnedByPlayer[player])));
        if (settlement.HouseNet != 0)
        {
            // What the window did not pay out goes to the house; what it paid beyond its stakes comes from the house.
            postings.Add(new Posting(house, settlement.HouseNet));
        }

        return postings;
    }

    /// <summary>Opens the window after <paramref name="segment"/>, or — at the third — ends the round. In the settlement's transaction.</summary>
    private static async Task MoveOnAsync(
        Func<string, NpgsqlCommand> createCommand, long roundId, short segment, CancellationToken cancellationToken)
    {
        if (segment < NumberGameGame.Segments)
        {
            await using var next = createCommand(
                $"""
                UPDATE game.number_game_segment AS s
                   SET status = {(short)NumberGameSegmentStatus.Open}
                 WHERE s.round_id = $1 AND s.segment = $2 AND s.status = {(short)NumberGameSegmentStatus.Pending}
                """);
            next.Parameters.Add(Bigint(roundId));
            next.Parameters.Add(Smallint((short)(segment + 1)));
            if (await next.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Number game 609 round {roundId}: window {segment + 1} was not waiting its turn.");
            }

            return;
        }

        await using var end = createCommand(
            $"""
            UPDATE game.number_game_round AS r
               SET status = {(short)NumberGameRoundStatus.Settled}, settled_at = clock_timestamp()
             WHERE r.id = $1 AND r.status = {(short)NumberGameRoundStatus.Running}
            """);
        end.Parameters.Add(Bigint(roundId));
        if (await end.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Number game 609 round {roundId} did not end with its third window.");
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets: one gate and one amount a request (the client's bet), each its own ledger transaction
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes one bet as ONE ledger transaction (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §4.4): the player's main account and the round's
    /// escrow are locked; the round's windows are read FOR SHARE (a close waits for this bet, or this bet finds the window closed) and
    /// the one named must take bets now on the database's clock; the gate must be on offer there at a rate above the stake, and what the
    /// client showed must be that rate; the login must be live and the player's; the balance read under its lock must cover the stake.
    /// The stake moves from the player to the escrow, and the position of the window that will SETTLE the bet grows by it. A refusal
    /// applies nothing. A first attempt: resend one whose outcome was not known by <see cref="PlaceBetAgainAsync"/>.
    /// </summary>
    public Task<NumberGameBetOutcome> PlaceBetAsync(NumberGameBetRequest request, CancellationToken cancellationToken) =>
        PlaceAsync(request, resend: false, cancellationToken);

    /// <summary>
    /// <see cref="PlaceBetAsync"/> under the request id of an attempt whose outcome was not known, without its look before the ledger.
    /// That look reads the window outside the transaction: a first attempt still committing past the close time is not seen there, and
    /// the bet would be told refused while its stake is in the escrow (CLAUDE.md §3.2 rule 10). The ledger claims the key before
    /// anything else, so this waits for that attempt, then answers the bet it took — or decides afresh under the window's lock.
    /// </summary>
    public Task<NumberGameBetOutcome> PlaceBetAgainAsync(NumberGameBetRequest request, CancellationToken cancellationToken) =>
        PlaceAsync(request, resend: true, cancellationToken);

    private async Task<NumberGameBetOutcome> PlaceAsync(NumberGameBetRequest request, bool resend, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!NumberGameBetTypes.IsDefined(request.Bet))
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Bet, "A bet is on a gate of the game.");
        }

        if (!NumberGameRules.IsStakeCoins(request.Amount))
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Amount, "A bet is a whole number of K in range.");
        }

        if (request.ClientNote.Length > NumberGameBetRequest.MostNoteLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request), request.ClientNote.Length, $"A bet's note is at most {NumberGameBetRequest.MostNoteLength} characters.");
        }

        // A first attempt on a window of another game, or on one not taking bets, gains nothing — not even an escrow account. The bet's
        // transaction decides again under the window's lock. A resend never looks: what this look tells of it is not the truth.
        var roundId = await ReadRoundIdOfSegmentAsync(request.SegmentId, cancellationToken).ConfigureAwait(false);
        if (roundId is not { } round)
        {
            return new NumberGameBetOutcome(NumberGameBetVerdict.Refused, NumberGameBetRefusal.NotOpen, null, null);
        }

        if (!resend && !await TakesBetsAsync(request.SegmentId, cancellationToken).ConfigureAwait(false))
        {
            return new NumberGameBetOutcome(NumberGameBetVerdict.Refused, NumberGameBetRefusal.NotOpen, null, null);
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [request.PlayerId], cancellationToken).ConfigureAwait(false);
        var main = mains.TryGetValue(request.PlayerId, out var found)
            ? found
            : throw new InvalidOperationException($"Player {request.PlayerId} has no main account.");
        var escrow = await ledger.EnsureAccountAsync(AccountKind.NumberGameRoundEscrow, round, cancellationToken).ConfigureAwait(false);
        var key = IdempotencyKey.From($"ng609:bet:{request.RequestId:N}");
        var intent = string.Create(
            CultureInfo.InvariantCulture,
            $"number game 609 bet {request.RequestId:N} round {round} segment {request.SegmentId} login {request.LoginId} player {request.PlayerId} {NumberGameBetTypes.WireName(request.Bet)} {request.Amount}");
        var now = time.GetUtcNow();
        NumberGameBetRecord? taken = null;
        long? balanceAfter = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.NumberGameRound, round),
                    intent,
                    [main, escrow],
                    async (context, balances, ct) =>
                    {
                        // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                        (taken, balanceAfter) = (null, null);
                        var balance = balances[main];
                        var windows = await ReadWindowsForShareAsync(context, round, ct).ConfigureAwait(false);
                        if (windows.SingleOrDefault(w => w.Id == request.SegmentId) is not { } window
                            || window.Status != NumberGameSegmentStatus.Open
                            || !await TakesBetsNowAsync(context, request.SegmentId, ct).ConfigureAwait(false))
                        {
                            throw new BetRefusedException(NumberGameBetRefusal.NotOpen, balance);
                        }

                        // 🔴 The rate is worked out again here, for this window's own drum: a gate the row darkened — shut, or no longer
                        // winnable — is refused however the client got here (the lead, 2026-12-27).
                        var table = NumberGameTable.ById(window.TableId);
                        var pool = NumberGamePool.After(
                            NumberGameBoard.Of(table.Variant),
                            windows.OrderBy(w => w.Segment).TakeWhile(w => w.Ball is not null).Select(w => (int)w.Ball!.Value));
                        var rate = NumberGameOdds.Row(pool).GetValueOrDefault(NumberGameBetTypes.OddsKey(request.Bet));
                        if (!NumberGameBetTypes.OfferedAt(table.Variant, window.Segment, request.Bet) || rate <= NumberGameOdds.RateScale)
                        {
                            throw new BetRefusedException(NumberGameBetRefusal.GateNotOnOffer, balance);
                        }

                        if (rate != request.ClientRateHundredths)
                        {
                            throw new BetRefusedException(NumberGameBetRefusal.RateMoved, balance);
                        }

                        if (!await IsLiveLoginOfAsync(context, request.LoginId, request.PlayerId, now, ct).ConfigureAwait(false))
                        {
                            throw new BetRefusedException(NumberGameBetRefusal.LoginNotLive, balance);
                        }

                        if (balance < request.Amount)
                        {
                            throw new BetRefusedException(NumberGameBetRefusal.NotEnoughCoins, balance);
                        }

                        var settles = (short)NumberGameBetTypes.SettlesAt(request.Bet, window.Segment);
                        var settlesIn = windows.Single(w => w.Segment == settles);
                        taken = await WriteBetAsync(context, request, round, window, settlesIn, rate, ct).ConfigureAwait(false);
                        balanceAfter = balance - request.Amount;
                        return [new Posting(main, -request.Amount), new Posting(escrow, request.Amount)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (result.Status == PostingStatus.Applied)
            {
                return new NumberGameBetOutcome(
                    NumberGameBetVerdict.Taken,
                    null,
                    taken ?? throw new InvalidOperationException("An applied bet left no row."),
                    balanceAfter);
            }

            return new NumberGameBetOutcome(
                NumberGameBetVerdict.AlreadyTaken,
                null,
                await ReadBetAsync(request.RequestId, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException($"Number game 609 bet {request.RequestId:N} is in the ledger and not in the round."),
                null);
        }
        catch (BetRefusedException refused)
        {
            return new NumberGameBetOutcome(NumberGameBetVerdict.Refused, refused.Refusal, null, refused.Balance);
        }
    }

    public async Task<NumberGameBetRecord?> ReadBetAsync(Guid requestId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectBet} WHERE b.request_id = $1", QuickStatement);
        command.Parameters.Add(Uuid(requestId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadBet(reader) : null;
    }

    /// <summary>The player's position for the window that will settle the bet grows by the stake, and the bet is written.</summary>
    private static async Task<NumberGameBetRecord> WriteBetAsync(
        LedgerTransactionContext context,
        NumberGameBetRequest request,
        long roundId,
        NumberGameSegmentRecord window,
        NumberGameSegmentRecord settlesIn,
        int rate,
        CancellationToken cancellationToken)
    {
        await using (var position = context.CreateCommand(
            """
            INSERT INTO game.number_game_round_player AS p (segment_id, player_id, stake)
            VALUES ($1, $2, $3)
            ON CONFLICT (segment_id, player_id) DO UPDATE SET stake = p.stake + EXCLUDED.stake
            """))
        {
            position.Parameters.Add(Bigint(settlesIn.Id));
            position.Parameters.Add(Bigint(request.PlayerId));
            position.Parameters.Add(Bigint(request.Amount));
            if (await position.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException(
                    $"Number game 609 segment {settlesIn.Id}: the position of player {request.PlayerId} was not written.");
            }
        }

        await using var bet = context.CreateCommand(
            $"""
            INSERT INTO game.number_game_bet AS b
                (request_id, round_id, segment, segment_id, settle_segment, settle_segment_id, player_id, login_id,
                 bet_kind, bet_index, amount, rate, bet_desc)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13)
            RETURNING {BetColumns}
            """);
        bet.Parameters.Add(Uuid(request.RequestId));
        bet.Parameters.Add(Bigint(roundId));
        bet.Parameters.Add(Smallint(window.Segment));
        bet.Parameters.Add(Bigint(window.Id));
        bet.Parameters.Add(Smallint(settlesIn.Segment));
        bet.Parameters.Add(Bigint(settlesIn.Id));
        bet.Parameters.Add(Bigint(request.PlayerId));
        bet.Parameters.Add(Bigint(request.LoginId));
        bet.Parameters.Add(Smallint((short)request.Bet.Kind));
        bet.Parameters.Add(Smallint(request.Bet.Index));
        bet.Parameters.Add(Bigint(request.Amount));
        bet.Parameters.Add(Smallint(checked((short)rate)));
        bet.Parameters.Add(Text(request.ClientNote));
        await using var reader = await bet.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadBet(reader)
            : throw new InvalidOperationException($"Number game 609 bet {request.RequestId:N} was not written.");
    }
}
