using System.Data;
using System.Globalization;
using Games.Aviator;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Aviator;

/// <summary>
/// Aviator's rounds in the database: the round IS its row (docs/THIET-KE-AVIATOR.md §5-7). Every transition is an UPDATE
/// conditional on the status it leaves, checked to touch one row (CLAUDE.md rule 18), fenced by the lease epoch the driver
/// holds; transitions that move money do it in the same ledger transaction. A transition that does not apply returns false and
/// changes nothing: the caller reads the round again and decides from what it finds.
/// </summary>
/// <remarks>
/// 🔴 The referee of a cash-out and a crash is here, on the database's clock, under the round's row (§7). A cash-out holds the row
/// FOR SHARE and reads the clock in a statement of its own AFTER it has the lock; the crash is an UPDATE of the row, so it waits
/// for the cash-outs that came first, and those after it find the round settled. And since the crash time is in the row, a late
/// driver changes nothing: past it no hand cashes out, whether or not the round has been closed yet.
/// </remarks>
/// <param name="version">
/// The version's rules (<see cref="AviatorVersion"/>): its curve, a round's full flight and the rate the bird has reached when a hand
/// cashes out; its jackpot, the crash and longer rest of a round that pops, or none.
/// </param>
/// <param name="configuration">Where the lab gate is read: the admin's levers apply only while public sign-up is closed. Null (tests) is a store without levers.</param>
/// <param name="logger">Where a lever the database refused is told: the round flies what was drawn, and the admin must be able to find out why.</param>
public sealed class AviatorRoundStore(NpgsqlDataSource dataSource, PostgresLedger ledger, TimeProvider time, short gameId, AviatorVersion version, IConfiguration? configuration = null, ILogger? logger = null) : IAviatorRoundStore
{
    private static readonly Action<ILogger, long, string, Exception?> LeversRefused = LoggerMessage.Define<long, string>(
        LogLevel.Error, default, "Aviator: the database refused the levers of round {RoundId} (SQLSTATE {SqlState}): it flies what was drawn");

    private static readonly Action<ILogger, long, string, Exception?> JackpotRefused = LoggerMessage.Define<long, string>(
        LogLevel.Error, default, "Aviator: the jackpot of round {RoundId} could not be {Step}: the round flies without it, its ask is cancelled at the next take-off");

    // The take-off's reading of the admin's levers: undone alone when it fails (as Rong Ho's "result_control").
    private const string LeversSavepoint = "crash_levers";

    // The take-off's jackpot (what it sees, then its close): undone alone when the database refuses a statement of it.
    private const string JackpotSavepoint = "jackpot";

    /// <summary>The lease's statements and the driver's reads: one row by its key, bounded as the other games' are (two seconds).</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    private readonly AviatorVersion _version = version ?? throw new ArgumentNullException(nameof(version));

    private readonly RateCurve _curve = version.Curve;

    private readonly AviatorJackpotRule? _jackpot = version.Jackpot;

    /// <inheritdoc />
    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease. acquired_at is the start of an unbroken custody: an offered lease, or this holder's own renewed in time, keeps
    // it; a lease taken after its holder died starts it anew — which is how a flight tells it lost its driver (§9).
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<AviatorLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        await using var command = dataSource.CreateCommand(
            """
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.lease AS l
               SET holder_host = $2, holder_id = $3, epoch = l.epoch + 1,
                   acquired_at = CASE WHEN l.expires_at > clock.at AND (l.holder_id = $3 OR l.offered) THEN l.acquired_at ELSE clock.at END,
                   expires_at = clock.at + $4 * interval '1 millisecond', offered = false
              FROM clock
             WHERE l.game_id = $1
               AND (l.expires_at <= clock.at OR l.holder_host = $2 OR l.offered)
            RETURNING l.epoch
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Text(host));
        command.Parameters.Add(Uuid(holderId));
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long epoch
            ? new AviatorLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(AviatorLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE {OwnLeaseRow}",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(AviatorLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand($"UPDATE game.lease AS l SET offered = true WHERE {OwnLeaseRow} AND l.expires_at > clock_timestamp()", QuickStatement);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading rounds
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<AviatorRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.game_id = $1 ORDER BY r.gn DESC LIMIT 1", QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AviatorRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.id = $1", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The newest round as what tells players may see it (§8.3), with the database's clock; null before the first round. Its clock read
    /// once: the round is <see cref="AviatorRoundView.Down"/> at the very clock it is told with.
    /// </summary>
    public async Task<AviatorRoundView?> ReadLatestViewAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.id, r.gn, r.status, r.opens_at, r.closes_at, r.flies_at, r.crash_to_end_ms, r.rest_ms, r.script_seed, r.flying_at,
                   CASE WHEN r.status = {(short)AviatorRoundStatus.Settled} THEN r.crash_ms END,
                   CASE WHEN r.status = {(short)AviatorRoundStatus.Settled} THEN r.crash_rate END,
                   r.settled_at, r.voided_at, clock.at, r.jackpot,
                   r.status = {(short)AviatorRoundStatus.Closed} AND r.crash_at IS NOT NULL AND r.crash_at <= clock.at
              FROM game.aviator_round AS r
             CROSS JOIN (SELECT clock_timestamp() AS at) AS clock
             WHERE r.game_id = $1
             ORDER BY r.gn DESC
             LIMIT 1
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new AviatorRoundView(
            reader.GetInt64(0),
            reader.GetInt64(1),
            (AviatorRoundStatus)reader.GetInt16(2),
            reader.GetFieldValue<DateTimeOffset>(3),
            reader.GetFieldValue<DateTimeOffset>(4),
            reader.GetFieldValue<DateTimeOffset>(5),
            reader.GetInt32(6),
            reader.GetInt32(7),
            reader.GetInt64(8),
            MaybeAt(reader, 9),
            MaybeInt(reader, 10),
            MaybeInt(reader, 11),
            MaybeAt(reader, 12),
            MaybeAt(reader, 13),
            reader.GetFieldValue<DateTimeOffset>(14),
            reader.GetBoolean(15),
            reader.GetBoolean(16));
    }

    /// <summary>A round's bets in the order they were placed, with their players' names.</summary>
    public async Task<IReadOnlyList<AviatorBetRow>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT b.id, b.player_id, p.display_name, b.eid, b.stake, b.status, b.cash_rate, b.won, b.auto, b.jackpot
              FROM game.aviator_bet AS b
              JOIN identity.player AS p ON p.id = b.player_id
             WHERE b.round_id = $1
             ORDER BY b.id
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        var bets = new List<AviatorBetRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bets.Add(new AviatorBetRow(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetInt16(3),
                reader.GetInt64(4),
                (AviatorBetStatus)reader.GetInt16(5),
                MaybeInt(reader, 6),
                reader.IsDBNull(7) ? null : reader.GetInt64(7),
                reader.GetBoolean(8),
                reader.GetBoolean(9)));
        }

        return bets;
    }

    /// <summary>A player's bets of a round, by panel, with their automatic rates: the reader's own, never anybody else's rate.</summary>
    public async Task<IReadOnlyList<AviatorOwnBet>> ReadOwnBetsAsync(long roundId, long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT b.eid, b.stake, b.status, b.cash_rate, b.won, b.auto_rate
              FROM game.aviator_bet AS b
             WHERE b.round_id = $1 AND b.player_id = $2
             ORDER BY b.eid
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Bigint(playerId));
        var bets = new List<AviatorOwnBet>(2);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bets.Add(new AviatorOwnBet(
                reader.GetInt16(0),
                reader.GetInt64(1),
                (AviatorBetStatus)reader.GetInt16(2),
                MaybeInt(reader, 3),
                reader.IsDBNull(4) ? null : reader.GetInt64(4),
                MaybeInt(reader, 5)));
        }

        return bets;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Transitions
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens the next round, its schedule from the database's clock, the sky's seed from the caller. Null when it cannot: the lease
    /// is not held, the switch is closed, the newest round is still live, or it ended and its rest has not passed: a refunded round's end is told too.
    /// </summary>
    public async Task<AviatorRoundRecord?> OpenAsync(AviatorLease lease, RoundSchedule schedule, long scriptSeed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(schedule);
        var betting = Milliseconds(schedule.Betting);
        var takeOff = Milliseconds(schedule.TakeOff);
        var crashToEnd = Milliseconds(schedule.CrashToEnd);
        var rest = Milliseconds(schedule.Rest);
        await using var insert = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            INSERT INTO game.aviator_round AS n (game_id, gn, opens_at, closes_at, flies_at, ends_at, crash_to_end_ms, rest_ms, script_seed)
            SELECT $3, coalesce((SELECT max(p.gn) FROM game.aviator_round AS p WHERE p.game_id = $3), 0) + 1,
                   clock.at, clock.at + $4 * interval '1 millisecond', clock.at + ($4 + $5) * interval '1 millisecond',
                   clock.at + ($4 + $5 + $6 + $7 + $8) * interval '1 millisecond', $7, $8, $9
              FROM clock
             WHERE {HeldBy(null, "$1", "$2", "$3")}
               AND {GameSwitchStore.IsOpen("$3")}
               AND NOT EXISTS (SELECT 1
                                 FROM (SELECT p.status, coalesce(p.settled_at, p.voided_at) AS ended_at, p.crash_to_end_ms, p.rest_ms
                                         FROM game.aviator_round AS p
                                        WHERE p.game_id = $3
                                        ORDER BY p.gn DESC
                                        LIMIT 1) AS last
                                WHERE last.status IN ({(short)AviatorRoundStatus.Open}, {(short)AviatorRoundStatus.Closed}, {(short)AviatorRoundStatus.Voiding})
                                   OR clock.at < last.ended_at + (last.crash_to_end_ms + last.rest_ms) * interval '1 millisecond')
            ON CONFLICT DO NOTHING
            RETURNING {RoundColumns.Replace("r.", "n.", StringComparison.Ordinal)}
            """,
            QuickStatement);
        AddLease(insert, lease);
        insert.Parameters.Add(Integer(betting));
        insert.Parameters.Add(Integer(takeOff));
        insert.Parameters.Add(Integer((int)_curve.FullFlightMs));
        insert.Parameters.Add(Integer(crashToEnd));
        insert.Parameters.Add(Integer(rest));
        insert.Parameters.Add(Bigint(scriptSeed));
        return await ReadRoundAsync(insert, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Betting's end (1 -> 2): no money moves. The UPDATE waits for every bet in flight (they hold the row FOR SHARE) and none can follow.</summary>
    public async Task<bool> CloseAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.aviator_round AS r
               SET status = {(short)AviatorRoundStatus.Closed}, closed_at = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)AviatorRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", "held.acquired_at <= r.closes_at")}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// The flight's start: the crash point is written HERE (the caller draws it now, bets closed), with the time it is reached on
    /// the database's clock. Nothing is kept from a refused attempt: the next one draws anew. The round is locked first, so an
    /// admin's order is either in before this reads it or finds the bird flying (§15); no money moves.
    /// </summary>
    public Task<bool> FlyAsync(AviatorLease lease, long roundId, AviatorFlightDraw draw, CancellationToken cancellationToken) =>
        FlyAsync(lease, roundId, draw, jackpot: null, cancellationToken);

    /// <summary>
    /// The flight's start deciding the game's jackpot ask when <paramref name="jackpot"/> is given — what the virtual table showed
    /// staked in the round (docs/THIET-KE-HU.md version 2; docs/THIET-KE-AVIATOR.md §17). Under the round's lock every bet is in and
    /// none can follow: the wallets' bets are read afresh, the admin's set crash comes first and cancels the ask, an ask about to pop
    /// holds auto-lose back, and <see cref="JackpotStore.CloseRoundWithinAsync(NpgsqlConnection, NpgsqlTransaction, short, long, long, long, IReadOnlyDictionary{int, IReadOnlyList{JackpotStake}}, bool, JackpotClose, Func{int, IReadOnlyList{int}}, CancellationToken)"/>
    /// adds the round to the pool and decides the ask — gate 0, every bet of the round. A round that pops is marked so with the
    /// version's crash (<see cref="AviatorJackpotRule.Crash"/>) and its longer rest (<see cref="AviatorJackpotRule.Rest"/>); its real
    /// players' shares are paid at the settlement. A statement of the jackpot's the database refuses rolls back to its savepoint: the
    /// round flies without it, the next take-off cancels the ask. A version without a jackpot sees none of this whatever is given:
    /// the round flies the levers' crash or what was drawn, adds nothing to a pool and leaves the ask as it stands. No money moves.
    /// </summary>
    public async Task<bool> FlyAsync(AviatorLease lease, long roundId, AviatorFlightDraw draw, JackpotClose? jackpot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        // A version without a jackpot: no pool fed, no ask decided, no pop — never a throw, a take-off that threw is tried again for ever.
        var rule = _jackpot;
        if (rule is null)
        {
            jackpot = null;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long gn;
        long seed;
        await using (var hold = new NpgsqlCommand(
            $"""
            SELECT r.gn, r.script_seed
              FROM game.aviator_round AS r
             WHERE r.id = $4 AND r.status = {(short)AviatorRoundStatus.Closed} AND r.flying_at IS NULL AND r.flies_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", "held.acquired_at <= r.flies_at")}
               FOR UPDATE OF r
            """,
            connection,
            transaction))
        {
            AddLease(hold, lease);
            hold.Parameters.Add(Bigint(roundId));
            await using var reader = await hold.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            gn = reader.GetInt64(0);
            seed = reader.GetInt64(1);
        }

        // What the jackpot sees, first: the wallets' bets as the lock leaves them, and whether the round's ask will pop.
        JackpotSight? sight = null;
        if (jackpot is not null)
        {
            await transaction.SaveAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
            try
            {
                sight = await SeeJackpotAsync(connection, transaction, roundId, jackpot, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception refused) when (refused is PostgresException or InvalidOperationException)
            {
                await transaction.RollbackAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
                JackpotRefused(logger ?? NullLogger.Instance, roundId, "seen", refused);
                sight = null;
            }
        }

        // The set crash, then the jackpot, then auto-lose (docs/THIET-KE-HU.md §7). Levers the database refused may hide the admin's set
        // crash: the set result comes first, so no ask is decided over them (a brake fails closed, CLAUDE.md rule 16). An ordinary round
        // flies what was drawn held at the version's ceiling (Classic: ×900), and the levers start from that; a popping round's crash is
        // the version's from what was drawn, never held.
        var ordinary = _version.OrdinaryCrash(draw.CrashRate);
        var crashRate = ordinary;
        int? laid = null;
        var ordered = false;
        if (configuration is not null && IdentityOptions.RegistrationClosed(configuration))
        {
            var levers = await CrashByLeversAsync(
                connection, transaction, roundId, draw with { CrashRate = ordinary }, autoLose: sight is not { WillPop: true }, cancellationToken).ConfigureAwait(false);
            laid = levers.Crash;
            crashRate = levers.Crash ?? ordinary;
            ordered = levers.Ordered;
            if (levers.Failed)
            {
                sight = null;
            }
        }

        var popped = false;
        if (rule is not null && jackpot is not null && sight is not null)
        {
            await transaction.SaveAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
            try
            {
                var popCrash = crashRate;
                var decided = await JackpotStore.CloseRoundWithinAsync(
                    connection, transaction, GameId, roundId, gn, sight.WalletStake, sight.Wallets, ordered, jackpot,
                    _ =>
                    {
                        popCrash = rule.Crash(laid ?? draw.CrashRate, seed);
                        return AviatorPopResults.Of(_version, popCrash);
                    },
                    cancellationToken).ConfigureAwait(false);
                if (decided is { Status: JackpotPopStatus.Popped })
                {
                    popped = true;
                    crashRate = popCrash;
                }
            }
            catch (Exception refused) when (refused is PostgresException or InvalidOperationException or ArgumentException)
            {
                // The close's own checks (shares that do not add up, a name both a guest and a wallet) or the database: no pop, and the
                // round still flies — a take-off that threw would be tried again for ever.
                await transaction.RollbackAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
                JackpotRefused(logger ?? NullLogger.Instance, roundId, "decided", refused);
                popped = false;
            }
        }

        await using (var fly = new NpgsqlCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.aviator_round AS r
               SET flying_at = clock.at, crash_ms = $2, crash_rate = $3, crash_at = clock.at + $2 * interval '1 millisecond',
                   jackpot = $4, rest_ms = r.rest_ms + $5
              FROM clock
             WHERE r.id = $1 AND r.status = {(short)AviatorRoundStatus.Closed} AND r.flying_at IS NULL
            """,
            connection,
            transaction))
        {
            fly.Parameters.Add(Bigint(roundId));
            fly.Parameters.Add(Integer((int)_curve.MsOf(crashRate)));
            fly.Parameters.Add(Integer(crashRate));
            fly.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = popped });
            fly.Parameters.Add(Integer(popped && rule is not null ? Milliseconds(rule.Rest) : 0));
            if (await fly.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Aviator round {roundId} was locked to fly and did not.");
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// The admin's levers in the take-off's transaction, the round's row held: the round's order first, else auto-lose — unless
    /// <paramref name="autoLose"/> is false, the round's jackpot ask about to pop. The crash they lay, or null for what was drawn, and
    /// whether it was the admin's order (a set crash cancels a jackpot ask). A statement of theirs the database refuses rolls back
    /// to the savepoint: what was drawn, the order left pending (a brake fails closed: CLAUDE.md rule 16).
    /// </summary>
    private async Task<(int? Crash, bool Ordered, bool Failed)> CrashByLeversAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, AviatorFlightDraw draw, bool autoLose, CancellationToken cancellationToken)
    {
        await transaction.SaveAsync(LeversSavepoint, cancellationToken).ConfigureAwait(false);
        try
        {
            if (await ApplyOrderAsync(connection, transaction, roundId, draw.CrashRate, cancellationToken).ConfigureAwait(false) is { } ordered)
            {
                return (ordered, true, false);
            }

            return (autoLose ? await AutoLoseAsync(connection, transaction, roundId, draw, cancellationToken).ConfigureAwait(false) : null, false, false);
        }
        catch (PostgresException refused)
        {
            await transaction.RollbackAsync(LeversSavepoint, cancellationToken).ConfigureAwait(false);
            LeversRefused(logger ?? NullLogger.Instance, roundId, refused.SqlState, refused);
            return (null, false, true);
        }
    }

    /// <summary>
    /// What the jackpot sees of a round taking off, after its lock: what each account with a wallet staked in it, both panels
    /// together, with its display name — every bet of the round is the one gate (0) a pop is shared on (docs/THIET-KE-HU.md §5) —,
    /// their sum (it adds to the pool), and whether the round's ask will pop: anyone, a name of the virtual table or a wallet, bet.
    /// </summary>
    private async Task<JackpotSight> SeeJackpotAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, JackpotClose jackpot, CancellationToken cancellationToken)
    {
        var stakes = new List<JackpotStake>();
        await using (var bets = new NpgsqlCommand(
            """
            SELECT b.player_id, pl.display_name, sum(b.stake)::bigint
              FROM game.aviator_bet AS b
              JOIN identity.player AS pl ON pl.id = b.player_id
             WHERE b.round_id = $1
             GROUP BY b.player_id, pl.display_name
             ORDER BY b.player_id
            """,
            connection,
            transaction))
        {
            bets.Parameters.Add(Bigint(roundId));
            await using var reader = await bets.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                stakes.Add(new JackpotStake(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), Wallet: true));
            }
        }

        var ask = await JackpotStore.ReadAskedWithinAsync(connection, transaction, GameId, roundId, cancellationToken).ConfigureAwait(false);
        var willPop = ask is not null
            && (jackpot.NamesByGate.GetValueOrDefault(ask.Gate) is { Count: > 0 } || (ask.Gate == JackpotGate && stakes.Count > 0));
        return new JackpotSight(stakes.Sum(stake => stake.Amount), new Dictionary<int, IReadOnlyList<JackpotStake>> { [JackpotGate] = stakes }, willPop);
    }

    /// <summary>The one gate an Aviator pop is asked and shared on: every bet of the round.</summary>
    public const int JackpotGate = 0;

    private sealed record JackpotSight(long WalletStake, IReadOnlyDictionary<int, IReadOnlyList<JackpotStake>> Wallets, bool WillPop);

    /// <summary>
    /// The order set for this round, marked applied with what it replaced; an order of another round is cancelled with the reason: its
    /// round took off, or ended, without it. SKIP LOCKED: the admin clearing it right now is never waited for.
    /// </summary>
    private async Task<int?> ApplyOrderAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, int drawn, CancellationToken cancellationToken)
    {
        await using (var stale = new NpgsqlCommand(
            """
            UPDATE game.aviator_crash_order AS o
               SET status = 3,
                   reason = 'Ván #' || coalesce((SELECT r.gn FROM game.aviator_round AS r WHERE r.id = o.round_id)::text, '?')
                            || ' đã qua khi lệnh chưa áp, lệnh bị huỷ, không tác dụng.'
             WHERE o.id IN (SELECT s.id FROM game.aviator_crash_order AS s
                             WHERE s.game_id = $1 AND s.status = 1 AND s.round_id <> $2
                               FOR UPDATE SKIP LOCKED)
            """,
            connection,
            transaction))
        {
            stale.Parameters.Add(Smallint(GameId));
            stale.Parameters.Add(Bigint(roundId));
            await stale.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var apply = new NpgsqlCommand(
            """
            UPDATE game.aviator_crash_order AS o
               SET status = 2, from_rate = $3, applied_at = clock_timestamp()
             WHERE o.id IN (SELECT s.id FROM game.aviator_crash_order AS s
                             WHERE s.game_id = $1 AND s.status = 1 AND s.round_id = $2
                               FOR UPDATE SKIP LOCKED)
            RETURNING o.crash_rate
            """,
            connection,
            transaction);
        apply.Parameters.Add(Smallint(GameId));
        apply.Parameters.Add(Bigint(roundId));
        apply.Parameters.Add(Integer(drawn));
        return await apply.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as int?;
    }

    /// <summary>The standing dial (game.result_control): only over a round with bets, and written down only when it changed what was drawn.</summary>
    private async Task<int?> AutoLoseAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, AviatorFlightDraw draw, CancellationToken cancellationToken)
    {
        int percent;
        await using (var control = new NpgsqlCommand(
            "SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = $1), 0)", connection, transaction))
        {
            control.Parameters.Add(Smallint(GameId));
            // coalesce(smallint, 0) comes back as int4 (the literal 0 is int4), so unbox it as int, not short.
            percent = (int)(await control.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        if (!CrashLevers.Strikes(percent, draw.AutoLoseRoll))
        {
            return null;
        }

        var bets = 0;
        var autoRates = new List<int>();
        await using (var read = new NpgsqlCommand(
            $"SELECT b.auto_rate FROM game.aviator_bet AS b WHERE b.round_id = $1 AND b.status = {(short)AviatorBetStatus.Open}", connection, transaction))
        {
            read.Parameters.Add(Bigint(roundId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bets++;
                if (MaybeInt(reader, 0) is { } rate)
                {
                    autoRates.Add(rate);
                }
            }
        }

        if (bets == 0)
        {
            return null;
        }

        var crash = CrashLevers.AutoLose(draw.CrashRate, autoRates, anyHand: autoRates.Count < bets);
        if (crash == draw.CrashRate)
        {
            return null;
        }

        await using var log = new NpgsqlCommand(
            """
            INSERT INTO game.aviator_crash_order (game_id, round_id, kind, status, crash_rate, from_rate, created_by, applied_at)
            VALUES ($1, $2, 3, 2, $3, $4, 'auto-lose', clock_timestamp())
            """,
            connection,
            transaction);
        log.Parameters.Add(Smallint(GameId));
        log.Parameters.Add(Bigint(roundId));
        log.Parameters.Add(Integer(crash));
        log.Parameters.Add(Integer(draw.CrashRate));
        await log.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return crash;
    }

    /// <summary>
    /// A round no driver was present for at its next step (§9): an open one past its close, or a closed one whose take-off's end or
    /// flight its driver did not start. Frozen to void; what was cashed out stays cashed out.
    /// </summary>
    public async Task<bool> FreezeAbsentAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.aviator_round AS r
               SET status = {(short)AviatorRoundStatus.Voiding}, closed_at = coalesce(r.closed_at, clock_timestamp())
             WHERE r.id = $4
               AND ((r.status = {(short)AviatorRoundStatus.Open} AND r.closes_at <= clock_timestamp()
                     AND {HeldBy("r", "$1", "$2", "$3", "held.acquired_at > r.closes_at")})
                 OR (r.status = {(short)AviatorRoundStatus.Closed}
                     AND coalesce(r.flying_at, r.flies_at) <= clock_timestamp()
                     AND {HeldBy("r", "$1", "$2", "$3", "held.acquired_at > coalesce(r.flying_at, r.flies_at)")}))
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>The host stops with nobody to take the lease (CLAUDE.md §8): whatever is live is frozen, to be refunded.</summary>
    public async Task<bool> FreezeForDrainAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.aviator_round AS r
               SET status = {(short)AviatorRoundStatus.Voiding}, closed_at = coalesce(r.closed_at, clock_timestamp())
             WHERE r.id = $4 AND r.status IN ({(short)AviatorRoundStatus.Open}, {(short)AviatorRoundStatus.Closed})
               AND {HeldBy("r", "$1", "$2", "$3")}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// The crash, in ONE ledger transaction (§6.3): 2 -> 3 once the crash time has passed on the database's clock, then the bets still
    /// open: an automatic rate the bird reached is paid exactly it, the rest are lost — or, in a round that popped the jackpot of a version
    /// whose open bets win then (<see cref="AviatorJackpotRule.OpenBetsWinAtCrash"/>), win at the crash (§17, J6); the escrow empties to the players and the house. First, once the crash time has passed, the real players'
    /// shares of a pop (<see cref="JackpotStore.PayWalletSharesAsync"/>, docs/THIET-KE-HU.md §6): the round settles only once they are,
    /// and what tells a player its balance afterwards reads it with them.
    /// </summary>
    public async Task<bool> SettleAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var transition = $"""
            UPDATE game.aviator_round AS r
               SET status = {(short)AviatorRoundStatus.Settled}, settled_at = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)AviatorRoundStatus.Closed} AND r.crash_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", "held.acquired_at <= r.flying_at")}
            RETURNING r.crash_rate, r.jackpot
            """;

        // A pop's real players are paid when the bird has died, never before: a balance read in flight must not move. "Not yet" locks
        // nothing; the transition keeps the condition and decides.
        if (await NotYetCrashedAsync(roundId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await JackpotStore.PayWalletSharesAsync(dataSource, ledger, GameId, roundId, cancellationToken).ConfigureAwait(false);

        // Which accounts to lock, read before and outside the transaction, nothing more: the transaction reads again.
        var seen = await ReadOpenPlayersAsync(roundId, cancellationToken).ConfigureAwait(false);
        if (seen.Count == 0)
        {
            await using var command = dataSource.CreateCommand(
                $"""
                {transition.Replace("RETURNING r.crash_rate, r.jackpot", string.Empty, StringComparison.Ordinal)}
                   AND NOT EXISTS (SELECT 1 FROM game.aviator_bet AS b WHERE b.round_id = r.id AND b.status = {(short)AviatorBetStatus.Open})
                """);
            AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var mains = await MainsOfAsync(seen, roundId, cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.AviatorRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var round = roundId.ToString(CultureInfo.InvariantCulture);
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"av:settle:{round}"),
                    TransactionKind.Settle,
                    new LedgerReference(LedgerReferenceKind.AviatorRound, roundId),
                    $"aviator round {round} crash",
                    [.. mains.Values, escrow, house],
                    async (context, balances, ct) =>
                    {
                        int crashRate;
                        bool popped;
                        await using (var command = context.CreateCommand(transition))
                        {
                            AddLease(command, lease);
                            command.Parameters.Add(Bigint(roundId));
                            await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
                            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                            {
                                throw new TransitionRefusedException();
                            }

                            crashRate = reader.GetInt32(0);
                            popped = reader.GetBoolean(1);
                        }

                        // The transition holds the round's row and no bet is placed after betting: THIS read is what the crash ends.
                        var open = await ReadOpenBetsAsync(context, roundId, ct).ConfigureAwait(false);
                        // A bet this did not lock, or none left: everybody cashed out since the list was read, and a ledger transaction
                        // moves money. Rolled back, the caller reads again and goes the way that moves none.
                        if (open.Count == 0 || open.Any(bet => !mains.ContainsKey(bet.PlayerId)))
                        {
                            throw new LockListOutdatedException();
                        }

                        // A popping round's open bets win at the crash where the version's client draws them so (Sun Phung, J6), lose where it
                        // paints them lost (Classic): the database's game.aviator_version holds the same.
                        var outcome = RoundRules.Crash(open, crashRate, _version, jackpot: popped && _jackpot is { OpenBetsWinAtCrash: true });
                        if (balances[escrow] != outcome.Escrow)
                        {
                            throw new AviatorEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {outcome.Escrow} staked on open bets");
                        }

                        var credits = outcome.Bets.Where(b => b.Returned > 0).GroupBy(b => b.PlayerId).ToDictionary(g => g.Key, g => g.Sum(b => b.Returned));
                        await WriteCrashAsync(context, outcome, ct).ConfigureAwait(false);

                        var postings = new List<Posting>(credits.Count + 2);
                        if (outcome.Escrow != 0)
                        {
                            postings.Add(new Posting(escrow, -outcome.Escrow));
                        }

                        postings.AddRange(credits.Select(c => new Posting(mains[c.Key], c.Value)));
                        if (outcome.HouseNet != 0)
                        {
                            // What the open bets did not get back goes to the house; what they got beyond their stakes comes from it.
                            postings.Add(new Posting(house, outcome.HouseNet));
                        }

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
    /// Refunds every bet still open of a frozen round (5 -> 4) in ONE ledger transaction; a cash-out already paid stays paid. A round
    /// frozen in flight may have popped the jackpot at its take-off: its real players' shares are paid first, with the pop's own key —
    /// a decided pop is paid once, whichever way its round ends (docs/THIET-KE-HU.md §6).
    /// </summary>
    public async Task<bool> VoidAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await JackpotStore.PayWalletSharesAsync(dataSource, ledger, GameId, roundId, cancellationToken).ConfigureAwait(false);
        var transition = $"""
            UPDATE game.aviator_round AS r
               SET status = {(short)AviatorRoundStatus.Voided}, voided_at = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)AviatorRoundStatus.Voiding} AND {HeldBy("r", "$1", "$2", "$3")}
            """;
        var seen = await ReadOpenPlayersAsync(roundId, cancellationToken).ConfigureAwait(false);
        if (seen.Count == 0)
        {
            await using var command = dataSource.CreateCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.aviator_bet AS b WHERE b.round_id = r.id AND b.status = {(short)AviatorBetStatus.Open})");
            AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var mains = await MainsOfAsync(seen, roundId, cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.AviatorRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var round = roundId.ToString(CultureInfo.InvariantCulture);
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"av:void:{round}"),
                    TransactionKind.VoidRefund,
                    new LedgerReference(LedgerReferenceKind.AviatorRound, roundId),
                    $"aviator round {round} void",
                    [.. mains.Values, escrow],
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

                        var open = await ReadOpenBetsAsync(context, roundId, ct).ConfigureAwait(false);
                        // A bet this did not lock, or none left: everybody cashed out since the list was read, and a ledger transaction
                        // moves money. Rolled back, the caller reads again and goes the way that moves none.
                        if (open.Count == 0 || open.Any(bet => !mains.ContainsKey(bet.PlayerId)))
                        {
                            throw new LockListOutdatedException();
                        }

                        var staked = open.Sum(bet => bet.Stake);
                        if (balances[escrow] != staked)
                        {
                            throw new AviatorEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked on open bets");
                        }

                        await using (var refund = context.CreateCommand(
                            $"UPDATE game.aviator_bet AS b SET status = {(short)AviatorBetStatus.Refunded} WHERE b.round_id = $1 AND b.status = {(short)AviatorBetStatus.Open}"))
                        {
                            refund.Parameters.Add(Bigint(roundId));
                            await refund.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                        }

                        var postings = open.GroupBy(bet => bet.PlayerId).Select(g => new Posting(mains[g.Key], g.Sum(bet => bet.Stake))).ToList();
                        postings.Add(new Posting(escrow, -staked));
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

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// One bet, ONE ledger transaction (§6.1): the player's main account and the round's escrow locked, the round read FOR SHARE (a
    /// close waits for it, or it for the close) and on the database's clock. Resend one whose outcome was not known as it is: its key
    /// (round, player, panel) and intent find what the first attempt did. Another stake on a taken panel is refused before the key is met.
    /// </summary>
    public async Task<AviatorBetOutcome> PlaceBetAsync(AviatorBetRequest request, CancellationToken cancellationToken) =>
        await ReadBettingRoundAsync(cancellationToken).ConfigureAwait(false) is { } round
            ? await PlaceBetAsync(request, round, cancellationToken).ConfigureAwait(false)
            : new AviatorBetOutcome(AviatorBetRefusal.Closed, false, 0, null);

    /// <summary>The round taking bets now, if any: what a bet and its retries are pinned to.</summary>
    public async Task<long?> ReadBettingRoundAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT r.id FROM game.aviator_round AS r WHERE r.game_id = $1 AND r.status = {(short)AviatorRoundStatus.Open}",
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
    }

    /// <summary>
    /// The bet on round <paramref name="roundId"/>. 🔴 A retry names the same round: a first attempt that did commit is found by its row whatever the round has
    /// become since, never answered "closed" with its money in the escrow (CLAUDE.md rule 10).
    /// </summary>
    public async Task<AviatorBetOutcome> PlaceBetAsync(AviatorBetRequest request, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (BetAdmission.Check(request.Panel, request.Stake, request.AutoRate) != BetVerdict.Accepted)
        {
            throw new ArgumentException($"Bet {request} is not one BetAdmission accepts: the host checks first.", nameof(request));
        }

        await using var find = dataSource.CreateCommand(
            "SELECT b.stake FROM game.aviator_bet AS b WHERE b.round_id = $1 AND b.player_id = $2 AND b.eid = $3",
            QuickStatement);
        find.Parameters.Add(Bigint(roundId));
        find.Parameters.Add(Bigint(request.PlayerId));
        find.Parameters.Add(Smallint((short)request.Panel));
        if (await find.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long held)
        {
            // The automatic rate may have moved since (frame 1953): the stake says whether this is the same bet.
            return held == request.Stake
                ? new AviatorBetOutcome(null, AlreadyTaken: true, request.Stake, null)
                : new AviatorBetOutcome(AviatorBetRefusal.PanelTaken, false, held, null);
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [request.PlayerId], cancellationToken).ConfigureAwait(false);
        if (!mains.TryGetValue(request.PlayerId, out var main))
        {
            throw new InvalidOperationException($"Player {request.PlayerId} has no main account.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.AviatorRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var round = roundId.ToString(CultureInfo.InvariantCulture);
        var player = request.PlayerId.ToString(CultureInfo.InvariantCulture);
        var auto = request.AutoRate?.ToString(CultureInfo.InvariantCulture) ?? "-";
        long balanceAfter = 0;
        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"av:bet:{round}:{player}:{request.Panel.ToString(CultureInfo.InvariantCulture)}"),
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.AviatorRound, roundId),
                    $"aviator bet {round} {player} {request.Panel.ToString(CultureInfo.InvariantCulture)} {request.Stake.ToString(CultureInfo.InvariantCulture)} {auto}",
                    [main, escrow],
                    async (context, balances, ct) =>
                    {
                        await using (var lookup = context.CreateCommand(
                            $"""
                            SELECT r.status = {(short)AviatorRoundStatus.Open} AND clock_timestamp() < r.closes_at
                              FROM game.aviator_round AS r
                             WHERE r.id = $1
                               FOR SHARE
                            """))
                        {
                            lookup.Parameters.Add(Bigint(roundId));
                            if (await lookup.ExecuteScalarAsync(ct).ConfigureAwait(false) is not true)
                            {
                                throw new BetRefusedException(AviatorBetRefusal.Closed);
                            }
                        }

                        await using (var login = context.CreateCommand(
                            $"""
                            SELECT 1
                              FROM identity.login AS l
                              JOIN identity.player AS p ON p.id = l.player_id
                             WHERE l.id = $1 AND l.player_id = $2 AND {LoginStateSql.IsLive("$3", "$4")}
                            """))
                        {
                            login.Parameters.Add(Bigint(request.LoginId));
                            login.Parameters.Add(Bigint(request.PlayerId));
                            login.Parameters.Add(Timestamp(now));
                            login.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
                            if (await login.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                            {
                                throw new BetRefusedException(AviatorBetRefusal.LoginEnded);
                            }
                        }

                        if (balances[main] < request.Stake)
                        {
                            throw new BetRefusedException(AviatorBetRefusal.NoFunds);
                        }

                        await using (var insert = context.CreateCommand(
                            """
                            INSERT INTO game.aviator_bet (round_id, player_id, login_id, eid, stake, auto_rate)
                            VALUES ($1, $2, $3, $4, $5, $6)
                            """))
                        {
                            insert.Parameters.Add(Bigint(roundId));
                            insert.Parameters.Add(Bigint(request.PlayerId));
                            insert.Parameters.Add(Bigint(request.LoginId));
                            insert.Parameters.Add(Smallint((short)request.Panel));
                            insert.Parameters.Add(Bigint(request.Stake));
                            insert.Parameters.Add(MaybeInteger(request.AutoRate));
                            await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                        }

                        balanceAfter = balances[main] - request.Stake;
                        return [new Posting(main, -request.Stake), new Posting(escrow, request.Stake)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return result.Status == PostingStatus.Applied
                ? new AviatorBetOutcome(null, false, request.Stake, balanceAfter)
                : new AviatorBetOutcome(null, AlreadyTaken: true, request.Stake, null);
        }
        catch (BetRefusedException refused)
        {
            return new AviatorBetOutcome(refused.Refusal, false, 0, null);
        }
        catch (IdempotencyConflictException)
        {
            // Another socket of the player took the panel between the look above and this, with another stake: the ledger took the first and nothing of this.
            return new AviatorBetOutcome(AviatorBetRefusal.PanelTaken, false, 0, null);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Cash-outs: the referee (§7)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>A hand's cash-out of its newest bet on the panel, at the rate of now on the database's clock. See §7.</summary>
    public async Task<AviatorCashOutOutcome> CashOutAsync(long playerId, int panel, CancellationToken cancellationToken)
    {
        if (await FindNewestBetAsync(playerId, panel, cancellationToken).ConfigureAwait(false) is not { } bet)
        {
            return new AviatorCashOutOutcome(AviatorCashOutFate.NoBet);
        }

        return await CashOutBetAsync(bet, autoRate: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Pays every bet of the round in flight whose automatic rate the bird has reached, each exactly its rate, each its own transaction
    /// under the bet's one key (a hand's and the crash's guards stand): whoever comes first pays, once. The driver's beat; the crash
    /// pays what this has not reached.
    /// </summary>
    public async Task<IReadOnlyList<AviatorAutoPaid>> PayDueAutoCashOutsAsync(long roundId, CancellationToken cancellationToken)
    {
        // Every open automatic rate the bird can reach, with how far it has flown: the rate of now is the curve's, in C#.
        await using var due = dataSource.CreateCommand(
            $"""
            SELECT b.id, b.round_id, b.player_id, b.eid, b.stake, b.status, b.cash_rate, b.won, b.auto_rate,
                   r.flying_at, clock_timestamp()
              FROM game.aviator_round AS r
              JOIN game.aviator_bet AS b ON b.round_id = r.id AND b.status = {(short)AviatorBetStatus.Open} AND b.auto_rate IS NOT NULL
             WHERE r.id = $1 AND r.status = {(short)AviatorRoundStatus.Closed} AND r.flying_at IS NOT NULL
               AND b.auto_rate <= r.crash_rate
            """,
            QuickStatement);
        due.Parameters.Add(Bigint(roundId));
        var candidates = new List<FoundBet>();
        await using (var reader = await due.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var flownMs = (long)Math.Floor((reader.GetFieldValue<DateTimeOffset>(10) - reader.GetFieldValue<DateTimeOffset>(9)).TotalMilliseconds);
                var bet = ReadFound(reader);
                if (bet.AutoRate <= _curve.AtMs(flownMs))
                {
                    candidates.Add(bet);
                }
            }
        }

        var paid = new List<AviatorAutoPaid>();
        foreach (var bet in candidates)
        {
            var outcome = await CashOutBetAsync(bet, bet.AutoRate, cancellationToken).ConfigureAwait(false);
            if (outcome.Fate == AviatorCashOutFate.CashedOut)
            {
                paid.Add(new AviatorAutoPaid(bet.Id, bet.PlayerId, bet.Panel, outcome.Rate!.Value, outcome.Won!.Value));
            }
        }

        return paid;
    }

    private async Task<AviatorCashOutOutcome> CashOutBetAsync(FoundBet bet, int? autoRate, CancellationToken cancellationToken)
    {
        var auto = autoRate is not null;
        switch (bet.Status)
        {
            case AviatorBetStatus.CashedOut:
                return new AviatorCashOutOutcome(AviatorCashOutFate.AlreadyCashedOut, bet.CashRate, bet.Won, Stake: bet.Stake);
            case AviatorBetStatus.Lost or AviatorBetStatus.Refunded:
                return new AviatorCashOutOutcome(AviatorCashOutFate.TooLate);
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [bet.PlayerId], cancellationToken).ConfigureAwait(false);
        if (!mains.TryGetValue(bet.PlayerId, out var main))
        {
            throw new InvalidOperationException($"Player {bet.PlayerId} has no main account.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.AviatorRoundEscrow, bet.RoundId, cancellationToken).ConfigureAwait(false);
        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var id = bet.Id.ToString(CultureInfo.InvariantCulture);
        AviatorCashOutOutcome? decided = null;
        try
        {
            // The intent names the bet, not the rate: a rate is read again by each attempt, and an attempt that finds the key finds
            // the bet paid (§6.2).
            var result = await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"av:cash:{id}"),
                    TransactionKind.Settle,
                    new LedgerReference(LedgerReferenceKind.AviatorRound, bet.RoundId),
                    $"aviator bet {id} cash-out",
                    [main, escrow, house],
                    async (context, balances, ct) =>
                    {
                        decided = null;

                        // The lock first: the clock below must be read after whatever this waited for (§7).
                        short status;
                        DateTimeOffset? flyingAt;
                        int? crashMs;
                        int? crashRate;
                        await using (var lookup = context.CreateCommand(
                            "SELECT r.status, r.flying_at, r.crash_ms, r.crash_rate FROM game.aviator_round AS r WHERE r.id = $1 FOR SHARE"))
                        {
                            lookup.Parameters.Add(Bigint(bet.RoundId));
                            await using var reader = await lookup.ExecuteReaderAsync(ct).ConfigureAwait(false);
                            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                            {
                                throw new InvalidOperationException($"Aviator round {bet.RoundId} does not exist.");
                            }

                            status = reader.GetInt16(0);
                            flyingAt = MaybeAt(reader, 1);
                            crashMs = MaybeInt(reader, 2);
                            crashRate = MaybeInt(reader, 3);
                        }

                        DateTimeOffset clock;
                        await using (var read = context.CreateCommand("SELECT clock_timestamp()"))
                        {
                            await using var reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
                            await reader.ReadAsync(ct).ConfigureAwait(false);
                            clock = reader.GetFieldValue<DateTimeOffset>(0);
                        }

                        if (status == (short)AviatorRoundStatus.Open || (status == (short)AviatorRoundStatus.Closed && flyingAt is null))
                        {
                            throw new CashOutRefusedException(AviatorCashOutFate.TooEarly);
                        }

                        if (status != (short)AviatorRoundStatus.Closed)
                        {
                            throw new CashOutRefusedException(AviatorCashOutFate.TooLate);
                        }

                        var flownMs = (long)Math.Floor((clock - flyingAt!.Value).TotalMilliseconds);
                        int rate;
                        if (autoRate is { } atRate)
                        {
                            if (!Payout.AutoWins(atRate, crashRate!.Value))
                            {
                                throw new CashOutRefusedException(AviatorCashOutFate.TooLate);
                            }

                            if (_curve.AtMs(flownMs) < atRate)
                            {
                                throw new CashOutRefusedException(AviatorCashOutFate.TooEarly);
                            }

                            rate = atRate;
                        }
                        else
                        {
                            if (!Payout.HandWins(flownMs, crashMs!.Value))
                            {
                                throw new CashOutRefusedException(AviatorCashOutFate.TooLate);
                            }

                            rate = _curve.AtMs(flownMs);
                        }

                        var won = Payout.Won(bet.Stake, rate, _version);
                        var balance = balances[main] + won;
                        await using (var pay = context.CreateCommand(
                            $"""
                            UPDATE game.aviator_bet AS b
                               SET status = {(short)AviatorBetStatus.CashedOut}, cash_rate = $2, won = $3, auto = $4, cashed_at = $5
                             WHERE b.id = $1 AND b.status = {(short)AviatorBetStatus.Open} AND (NOT $4 OR b.auto_rate = $2)
                            """))
                        {
                            pay.Parameters.Add(Bigint(bet.Id));
                            pay.Parameters.Add(Integer(rate));
                            pay.Parameters.Add(Bigint(won));
                            pay.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = auto });
                            pay.Parameters.Add(Timestamp(clock));
                            if (await pay.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
                            {
                                throw new AlreadyLeftOpenException();
                            }
                        }

                        decided = new AviatorCashOutOutcome(AviatorCashOutFate.CashedOut, rate, won, balance, bet.Stake);
                        var postings = new List<Posting>(3) { new(escrow, -bet.Stake), new(main, won) };
                        if (won != bet.Stake)
                        {
                            postings.Add(new Posting(house, bet.Stake - won));
                        }

                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            return result.Status == PostingStatus.Applied
                ? decided ?? throw new InvalidOperationException("An applied cash-out left no answer.")
                : await StoredCashOutAsync(bet, cancellationToken).ConfigureAwait(false);
        }
        catch (CashOutRefusedException refused)
        {
            return new AviatorCashOutOutcome(refused.Fate);
        }
        catch (AlreadyLeftOpenException)
        {
            return await StoredCashOutAsync(bet, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<AviatorCashOutOutcome> StoredCashOutAsync(FoundBet bet, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(FindBetSql + " WHERE b.id = $1", QuickStatement);
        command.Parameters.Add(Bigint(bet.Id));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Aviator bet {bet.Id} does not exist.");
        }

        var stored = ReadFound(reader);
        return stored.Status == AviatorBetStatus.CashedOut
            ? new AviatorCashOutOutcome(AviatorCashOutFate.AlreadyCashedOut, stored.CashRate, stored.Won, Stake: stored.Stake)
            : new AviatorCashOutOutcome(AviatorCashOutFate.TooLate);
    }

    /// <summary>
    /// Sets (<paramref name="rate"/>) or clears (null) a panel's automatic rate, under the same lock and clock as a cash-out. 🔴 Not past
    /// the crash: a rate set between the crash time and a late driver's settlement would be paid by the settlement (§7).
    /// </summary>
    public async Task<AviatorAutoFate> SetAutoRateAsync(long playerId, int panel, int? rate, CancellationToken cancellationToken)
    {
        if (!BetAdmission.IsAutoRate(rate))
        {
            throw new ArgumentOutOfRangeException(nameof(rate), rate, "Not a rate the client can choose: the host checks first.");
        }

        if (await FindNewestBetAsync(playerId, panel, cancellationToken).ConfigureAwait(false) is not { Status: AviatorBetStatus.Open } bet)
        {
            return AviatorAutoFate.NoBet;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        short status;
        DateTimeOffset? flyingAt;
        int? crashMs;
        await using (var lookup = new NpgsqlCommand("SELECT r.status, r.flying_at, r.crash_ms FROM game.aviator_round AS r WHERE r.id = $1 FOR SHARE", connection, transaction))
        {
            lookup.Parameters.Add(Bigint(bet.RoundId));
            await using var reader = await lookup.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            status = reader.GetInt16(0);
            flyingAt = MaybeAt(reader, 1);
            crashMs = MaybeInt(reader, 2);
        }

        DateTimeOffset clock;
        await using (var read = new NpgsqlCommand("SELECT clock_timestamp()", connection, transaction))
        {
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            clock = reader.GetFieldValue<DateTimeOffset>(0);
        }

        if (status is not ((short)AviatorRoundStatus.Open or (short)AviatorRoundStatus.Closed))
        {
            return AviatorAutoFate.TooLate;
        }

        if (flyingAt is { } flying)
        {
            var flownMs = (long)Math.Floor((clock - flying).TotalMilliseconds);
            if (!Payout.HandWins(flownMs, crashMs!.Value))
            {
                return AviatorAutoFate.TooLate;
            }

            if (rate is { } asked && asked <= _curve.AtMs(flownMs))
            {
                return AviatorAutoFate.CashOutNow;
            }
        }

        await using (var write = new NpgsqlCommand(
            $"UPDATE game.aviator_bet AS b SET auto_rate = $2 WHERE b.id = $1 AND b.status = {(short)AviatorBetStatus.Open}", connection, transaction))
        {
            write.Parameters.Add(Bigint(bet.Id));
            write.Parameters.Add(MaybeInteger(rate));
            try
            {
                if (await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
                {
                    return AviatorAutoFate.NoBet;
                }
            }
            catch (PostgresException refused) when (refused.SqlState == "GAM04")
            {
                // The trigger's clock read past the crash, a moment after the one above: too late, as it says.
                return AviatorAutoFate.TooLate;
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return AviatorAutoFate.Applied;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------------------------

    private const string FindBetSql =
        """
        SELECT b.id, b.round_id, b.player_id, b.eid, b.stake, b.status, b.cash_rate, b.won, b.auto_rate
          FROM game.aviator_bet AS b
        """;

    /// <summary>The player's newest bet on the panel, of this game: what a hand's request means (it names no round).</summary>
    private async Task<FoundBet?> FindNewestBetAsync(long playerId, int panel, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            {FindBetSql}
              JOIN game.aviator_round AS r ON r.id = b.round_id
             WHERE b.player_id = $1 AND b.eid = $2 AND r.game_id = $3
             ORDER BY b.id DESC
             LIMIT 1
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint((short)panel));
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadFound(reader) : null;
    }

    private static FoundBet ReadFound(NpgsqlDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetInt64(1),
        reader.GetInt64(2),
        reader.GetInt16(3),
        reader.GetInt64(4),
        (AviatorBetStatus)reader.GetInt16(5),
        MaybeInt(reader, 6),
        reader.IsDBNull(7) ? null : reader.GetInt64(7),
        MaybeInt(reader, 8));

    private async Task<Dictionary<long, AccountId>> MainsOfAsync(List<long> players, long roundId, CancellationToken cancellationToken)
    {
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, players, cancellationToken).ConfigureAwait(false);
        return mains.Count == players.Count
            ? mains.ToDictionary(m => m.Key, m => m.Value)
            : throw new InvalidOperationException($"Aviator round {roundId}: players without a main account: {string.Join(", ", players.Where(p => !mains.ContainsKey(p)))}.");
    }

    /// <summary>The round is still in the air on the database's clock, or not the flight's at all: no settlement, and no pop paid, yet.</summary>
    private async Task<bool> NotYetCrashedAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT r.status = {(short)AviatorRoundStatus.Closed} AND r.crash_at <= clock_timestamp() FROM game.aviator_round AS r WHERE r.id = $1",
            QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true;
    }

    private async Task<List<long>> ReadOpenPlayersAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT DISTINCT b.player_id FROM game.aviator_bet AS b WHERE b.round_id = $1 AND b.status = {(short)AviatorBetStatus.Open}");
        command.Parameters.Add(Bigint(roundId));
        var players = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            players.Add(reader.GetInt64(0));
        }

        return players;
    }

    private static async Task<List<OpenBet>> ReadOpenBetsAsync(LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            $"SELECT b.id, b.player_id, b.stake, b.auto_rate FROM game.aviator_bet AS b WHERE b.round_id = $1 AND b.status = {(short)AviatorBetStatus.Open} ORDER BY b.id");
        command.Parameters.Add(Bigint(roundId));
        var bets = new List<OpenBet>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bets.Add(new OpenBet(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), MaybeInt(reader, 3)));
        }

        return bets;
    }

    private static async Task WriteCrashAsync(LedgerTransactionContext context, CrashOutcome outcome, CancellationToken cancellationToken)
    {
        // An automatic rate reached, and a popping round's bets won at the crash: each its own mark (auto, jackpot).
        foreach (var jackpot in new[] { false, true })
        {
            var paid = outcome.Bets.Where(b => b.Rate is not null && b.Jackpot == jackpot).ToList();
            if (paid.Count == 0)
            {
                continue;
            }

            await using var pay = context.CreateCommand(
                $"""
                UPDATE game.aviator_bet AS b
                   SET status = {(short)AviatorBetStatus.CashedOut}, cash_rate = v.rate, won = v.won, auto = {(jackpot ? "false" : "true")},
                       jackpot = {(jackpot ? "true" : "false")}, cashed_at = clock_timestamp()
                  FROM unnest($1::bigint[], $2::integer[], $3::bigint[]) AS v(id, rate, won)
                 WHERE b.id = v.id AND b.status = {(short)AviatorBetStatus.Open}
                """);
            pay.Parameters.Add(Bigints(paid.Select(b => b.BetId)));
            pay.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer, Value = paid.Select(b => b.Rate!.Value).ToArray() });
            pay.Parameters.Add(Bigints(paid.Select(b => b.Returned)));
            if (await pay.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != paid.Count)
            {
                throw new InvalidOperationException("A crash paid other bets than it read.");
            }
        }

        var lost = outcome.Bets.Where(b => b.Rate is null).ToList();
        if (lost.Count > 0)
        {
            await using var lose = context.CreateCommand(
                $"UPDATE game.aviator_bet AS b SET status = {(short)AviatorBetStatus.Lost} WHERE b.id = ANY($1) AND b.status = {(short)AviatorBetStatus.Open}");
            lose.Parameters.Add(Bigints(lost.Select(b => b.BetId)));
            if (await lose.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != lost.Count)
            {
                throw new InvalidOperationException("A crash lost other bets than it read.");
            }
        }
    }

    private const string RoundColumns =
        """
        r.id, r.gn, r.status, r.opens_at, r.closes_at, r.flies_at, r.ends_at, r.crash_to_end_ms, r.rest_ms, r.script_seed,
        r.closed_at, r.flying_at, r.crash_ms, r.crash_rate, r.crash_at, r.settled_at, r.voided_at, r.jackpot
        """;

    private const string SelectRound = $"SELECT {RoundColumns} FROM game.aviator_round AS r";

    private static async Task<AviatorRoundRecord?> ReadRoundAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRound(reader) : null;
    }

    private static AviatorRoundRecord ReadRound(NpgsqlDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetInt64(1),
        (AviatorRoundStatus)reader.GetInt16(2),
        reader.GetFieldValue<DateTimeOffset>(3),
        reader.GetFieldValue<DateTimeOffset>(4),
        reader.GetFieldValue<DateTimeOffset>(5),
        reader.GetFieldValue<DateTimeOffset>(6),
        reader.GetInt32(7),
        reader.GetInt32(8),
        reader.GetInt64(9),
        MaybeAt(reader, 10),
        MaybeAt(reader, 11),
        MaybeInt(reader, 12),
        MaybeInt(reader, 13),
        MaybeAt(reader, 14),
        MaybeAt(reader, 15),
        MaybeAt(reader, 16),
        reader.GetBoolean(17));

    private static DateTimeOffset? MaybeAt(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

    private static int? MaybeInt(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);

    private static string HeldBy(string? round, string holder, string epoch, string game, string? and = null) => $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {(round is null ? game : $"{round}.game_id")} AND held.game_id = {game}
                   AND held.holder_id = {holder} AND held.epoch = {epoch} AND held.expires_at > clock_timestamp(){(and is null ? "" : $" AND {and}")})
        """;

    private const string OwnLeaseRow = "l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2";

    private void AddLease(NpgsqlCommand command, AviatorLease lease)
    {
        command.Parameters.Add(Uuid(lease.HolderId));
        command.Parameters.Add(Bigint(lease.Epoch));
        command.Parameters.Add(Smallint(GameId));
    }

    private static int Milliseconds(TimeSpan span) => checked((int)span.TotalMilliseconds);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter MaybeInteger(int? value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value is { } v ? v : DBNull.Value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Uuid(Guid value) => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value.ToUniversalTime() };

    private static NpgsqlParameter Bigints(IEnumerable<long> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = values.ToArray() };

    /// <summary>A bet as a cash-out finds it. <see cref="AutoRate"/> is what an automatic one pays.</summary>
    private sealed record FoundBet(long Id, long RoundId, long PlayerId, int Panel, long Stake, AviatorBetStatus Status, int? CashRate, long? Won, int? AutoRate);

    /// <summary>A transition inside a ledger transaction did not apply: the work rolls everything back.</summary>
    private sealed class TransitionRefusedException() : Exception("The aviator round transition did not apply.");

    /// <summary>The round names a player the settlement or void did not lock: everything rolls back.</summary>
    private sealed class LockListOutdatedException() : Exception("The aviator round changed after its accounts to lock were read.");

    /// <summary>A bet refused inside its transaction: the work rolls back, the ledger applies nothing.</summary>
    private sealed class BetRefusedException(AviatorBetRefusal refusal) : Exception("The aviator bet was refused.")
    {
        public AviatorBetRefusal Refusal { get; } = refusal;
    }

    /// <summary>A cash-out refused inside its transaction: the work rolls back, the ledger applies nothing.</summary>
    private sealed class CashOutRefusedException(AviatorCashOutFate fate) : Exception("The aviator cash-out was refused.")
    {
        public AviatorCashOutFate Fate { get; } = fate;
    }

    /// <summary>The conditional UPDATE found the bet no longer open: somebody else's attempt came first.</summary>
    private sealed class AlreadyLeftOpenException() : Exception("The aviator bet has left open.");
}
