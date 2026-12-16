using System.Data;
using System.Globalization;
using Games.Keno.TwentyOfEighty;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Keno.TwentyOfEighty;

/// <summary>
/// Keno 2415's rounds in the database (V690; docs/cong/go88/HOP-DONG-KENO.md §3.3): the round IS its row. Every transition is an UPDATE
/// conditional on the status it leaves, checked to touch one row (CLAUDE.md rule 18), fenced by the lease epoch the driver holds;
/// transitions that move money do it in the same ledger transaction (<see cref="PostgresLedger.PostWithinLockedAsync"/>). A transition
/// that does not apply returns false and changes nothing: the caller reads the round again and decides from what it finds. The pattern is
/// Keno 415's store; nothing of 415's is read or written (the lead, 2026-12-16).
/// </summary>
/// <remarks>
/// A house game: every bet stands alone against house_capital. A round holds no balls until its CLOSE draws them, and nothing changes once
/// betting has stopped: the close locks the round FOR UPDATE, which waits for every bet in flight (a bet holds the row FOR SHARE) and none
/// can follow, so the levers see every bet. The money is computed at the settlement from the frozen bets with
/// <see cref="TwentyOfEightyRules.Settle"/>, at the rate each bet was taken at. Times that decide a round are the database's
/// (<c>clock_timestamp()</c>).
/// </remarks>
public sealed partial class KenoTwentyOfEightyRoundStore(
    NpgsqlDataSource dataSource,
    PostgresLedger ledger,
    TimeProvider time,
    IConfiguration? configuration = null,
    ILogger<KenoTwentyOfEightyRoundStore>? logger = null) : IKenoTwentyOfEightyRoundStore
{
    /// <summary>The lease's statements and the driver's reads: one row by its key, bounded as Keno 415's are (two seconds).</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    private const short GameId = TwentyOfEightyGame.GameId;

    private const short TableId = TwentyOfEightyGame.TableId;

    /// <summary>The cryptographic source of the balls and of the admin levers: the draw, the auto-lose roll, the order set balls fall in.</summary>
    private static readonly TwentyOfEightyCryptoRandomSource Drawer = new();

    /// <summary>The close's savepoint before the levers' statements: refused, they are undone and the close goes on with a fair draw.</summary>
    private const string LeverSavepoint = "levers";

    /// <summary>The line of levers the database refused, held back (<see cref="LeverLines"/>); none without a logger.</summary>
    private readonly LeverLines? _leverLines = logger is null ? null : new LeverLines(logger);

    /// <summary>The schedule rounds open on: the game's, or a test's own.</summary>
    public TwentyOfEightySchedule Schedule { get; init; } = TwentyOfEightySchedule.Game;

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease (as Keno 415's, for this game and its own rounds)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes the lease when it is free — expired, offered by a draining holder while no open round is past its close, or held by this
    /// same host — and bumps the epoch. Asked again by the holder id the row still names, it keeps the stamp of its first acquisition.
    /// Null when another host holds it.
    /// </summary>
    public async Task<KenoTwentyOfEightyLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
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
            ? new KenoTwentyOfEightyLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(KenoTwentyOfEightyLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE {OwnLeaseRow}",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(KenoTwentyOfEightyLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand($"UPDATE game.lease AS l SET offered = true WHERE {LeaseRow}", QuickStatement);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading rounds
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<KenoTwentyOfEightyStanding> ReadStandingAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {RoundColumns},
                   l.holder_host, l.holder_id, l.epoch, l.acquired_at, l.expires_at, l.offered, clock_timestamp()
              FROM game.lease AS l
              LEFT JOIN LATERAL (SELECT newest.* FROM game.keno_twenty_of_eighty_round AS newest
                                  WHERE newest.game_id = l.game_id AND newest.table_id = $2
                                  ORDER BY newest.counter DESC LIMIT 1) AS r ON true
             WHERE l.game_id = $1
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(TableId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Game {GameId} has no lease row: V690 inserts it.");
        }

        const int Lease = RoundColumnCount;
        var holder = reader.IsDBNull(Lease)
            ? null
            : new KenoTwentyOfEightyLease(reader.GetString(Lease), reader.GetGuid(Lease + 1), reader.GetInt64(Lease + 2));
        return new KenoTwentyOfEightyStanding(
            holder,
            reader.GetFieldValue<DateTimeOffset>(Lease + 3),
            reader.GetFieldValue<DateTimeOffset>(Lease + 4),
            reader.GetBoolean(Lease + 5),
            reader.IsDBNull(0) ? null : ReadRound(reader),
            reader.GetFieldValue<DateTimeOffset>(Lease + 6));
    }

    public async Task<KenoTwentyOfEightyRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"{SelectRound} WHERE r.game_id = $1 AND r.table_id = $2 ORDER BY r.counter DESC LIMIT 1", QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Smallint(TableId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<KenoTwentyOfEightyRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.id = $1 AND r.game_id = $2", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Transitions
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens the table's next round: number one above its last, the schedule laid on the database's clock, no balls. Null when it cannot:
    /// the lease is not held, the switch is closed, the newest round is still live, or it was settled and its end has not come on the
    /// database's clock. No escrow account is opened here: the first bet opens it.
    /// </summary>
    public async Task<KenoTwentyOfEightyRoundRecord?> OpenAsync(KenoTwentyOfEightyLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at),
            opened AS (
                INSERT INTO game.keno_twenty_of_eighty_round (game_id, table_id, counter, opens_at, closes_at, settles_at, ends_at)
                SELECT $3, $4,
                       coalesce((SELECT max(p.counter) FROM game.keno_twenty_of_eighty_round AS p WHERE p.game_id = $3 AND p.table_id = $4), 0) + 1,
                       clock.at, clock.at + $5 * interval '1 millisecond', clock.at + $6 * interval '1 millisecond',
                       clock.at + $7 * interval '1 millisecond'
                  FROM clock
                 WHERE {HeldBy(null, "$1", "$2", "$3")}
                   AND {GameSwitchStore.IsOpen("$3")}
                   AND NOT EXISTS (SELECT 1
                                     FROM (SELECT p.status, p.ends_at
                                             FROM game.keno_twenty_of_eighty_round AS p
                                            WHERE p.game_id = $3 AND p.table_id = $4
                                            ORDER BY p.counter DESC
                                            LIMIT 1) AS last
                                    WHERE last.status IN ({(short)KenoTwentyOfEightyRoundStatus.Open}, {(short)KenoTwentyOfEightyRoundStatus.Closed}, {(short)KenoTwentyOfEightyRoundStatus.Voiding})
                                       OR (last.status = {(short)KenoTwentyOfEightyRoundStatus.Settled} AND clock.at < last.ends_at))
                ON CONFLICT DO NOTHING
                RETURNING *)
            SELECT {RoundColumns} FROM opened AS r
            """);
        AddLease(command, lease);
        command.Parameters.Add(Smallint(TableId));
        command.Parameters.Add(Integer(Milliseconds(Schedule.Closes)));
        command.Parameters.Add(Integer(Milliseconds(Schedule.Settles)));
        command.Parameters.Add(Integer(Milliseconds(Schedule.Ends)));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Closes betting (1 → 2) and writes the balls — no money moves. The round is locked FOR UPDATE, which waits for every bet in flight
    /// (each holds the row FOR SHARE) and none can follow; the levers read the round's bets after it. While public sign-up is closed (the
    /// lab, docs/TINH-NANG-CHO-PHEP.md) the admin's levers run first: the table's pending twenty (taken FOR UPDATE SKIP LOCKED, falling in
    /// an order drawn here, marked applied), else auto-lose (game.result_control, only with bets in the round: of
    /// <see cref="TwentyOfEightyAutoLose.Candidates"/> fair draws, the one the house keeps the most on). Otherwise — without a
    /// configuration (tests), or while sign-up is open — a fair draw. A lever statement the database refuses rolls back to the savepoint
    /// and the round closes on a fair draw: a lever is never in the way of the close. Not closed when the round is not open, not yet due
    /// on the database's clock, or the lease is not held — or was taken only AFTER the close time: no driver was there, and the round is
    /// refunded (<see cref="FreezeMissedCloseAsync"/>).
    /// </summary>
    public async Task<KenoTwentyOfEightyClose> CloseAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var levers = configuration is not null && IdentityOptions.RegistrationClosed(configuration);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        await using (var locking = new NpgsqlCommand(
            $"""
            {SelectRound}
             WHERE r.id = $4 AND r.game_id = $3 AND r.status = {(short)KenoTwentyOfEightyRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
               FOR UPDATE OF r
            """,
            connection,
            transaction))
        {
            AddLease(locking, lease);
            locking.Parameters.Add(Bigint(roundId));
            if (await ReadRoundAsync(locking, cancellationToken).ConfigureAwait(false) is null)
            {
                return new KenoTwentyOfEightyClose(false, null, null);
            }
        }

        TwentyOfEightyDraw? balls = null;
        KenoTwentyOfEightyLever? lever = null;
        long? appliedOverride = null;
        if (levers)
        {
            await transaction.SaveAsync(LeverSavepoint, cancellationToken).ConfigureAwait(false);
            try
            {
                (balls, lever, appliedOverride) = await PullLeversAsync(connection, transaction, roundId, cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException error)
            {
                // Said, as Lô Đề's draw says it (LoDeDrawStore): a refusal that lasts (a grant lost) silences every lever of every round.
                await transaction.RollbackAsync(LeverSavepoint, cancellationToken).ConfigureAwait(false);
                (balls, lever, appliedOverride) = (null, null, null);
                _leverLines?.Write(time, error, roundId);
            }
        }

        balls ??= TwentyOfEightyDraw.Random(Drawer);
        await using (var close = new NpgsqlCommand(
            $"""
            UPDATE game.keno_twenty_of_eighty_round AS r
               SET status = {(short)KenoTwentyOfEightyRoundStatus.Closed}, closed_at = clock_timestamp(), balls = $5, steered = $6
             WHERE r.id = $4 AND r.status = {(short)KenoTwentyOfEightyRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
            """,
            connection,
            transaction))
        {
            AddLease(close, lease);
            close.Parameters.Add(Bigint(roundId));
            close.Parameters.Add(Smallints(balls.Order.Select(ball => (short)ball)));
            close.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = lever is not null });
            if (await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Keno 2415 round {roundId} was locked to close and did not close.");
            }
        }

        if (appliedOverride is { } overrideId)
        {
            await using var mark = new NpgsqlCommand(
                """
                UPDATE game.keno_twenty_of_eighty_result_override
                   SET status = 2, applied_round_id = $2, applied_at = clock_timestamp()
                 WHERE id = $1 AND status = 1
                """,
                connection,
                transaction);
            mark.Parameters.Add(Bigint(overrideId));
            mark.Parameters.Add(Bigint(roundId));
            if (await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Keno 2415 round {roundId}: the set result {overrideId} it laid is no longer pending.");
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new KenoTwentyOfEightyClose(true, balls, lever);
    }

    /// <summary>
    /// The admin's levers, in the close's transaction after the round's lock: the table's pending set of twenty, else the auto-lose dial
    /// (only with bets in the round). No balls: the round is drawn fairly.
    /// </summary>
    private static async Task<(TwentyOfEightyDraw? Balls, KenoTwentyOfEightyLever? Lever, long? AppliedOverride)> PullLeversAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, CancellationToken cancellationToken)
    {
        await using (var pending = new NpgsqlCommand(
            """
            SELECT o.id, o.balls
              FROM game.keno_twenty_of_eighty_result_override AS o
             WHERE o.game_id = $1 AND o.table_id = $2 AND o.status = 1
               FOR UPDATE SKIP LOCKED
            """,
            connection,
            transaction))
        {
            pending.Parameters.Add(Smallint(GameId));
            pending.Parameters.Add(Smallint(TableId));
            await using var row = await pending.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await row.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = row.GetInt64(0);
                var set = row.GetFieldValue<short[]>(1);
                return (TwentyOfEightyDraw.Shuffled(set.Select(ball => (int)ball), Drawer), KenoTwentyOfEightyLever.SetResult, id);
            }
        }

        var bets = await ReadPlacedBetsAsync(new NpgsqlCommand(RoundBetsSql, connection, transaction), roundId, cancellationToken).ConfigureAwait(false);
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

        return TwentyOfEightyAutoLose.Strikes(percent, Drawer.NextBelow(100))
            ? (TwentyOfEightyAutoLose.Worst(bets, TwentyOfEightyAutoLose.Candidates, Drawer), KenoTwentyOfEightyLever.AutoLose, null)
            : (null, null, null);
    }

    /// <summary>Freezes an open round to void it (1 → 5) when the game stops with nobody to hand it to, while it is NOT YET due to close.</summary>
    public async Task<bool> FreezeForVoidAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.keno_twenty_of_eighty_round AS r
               SET status = {(short)KenoTwentyOfEightyRoundStatus.Voiding}, closed_at = clock.at
              FROM clock
             WHERE r.id = $4 AND r.status = {(short)KenoTwentyOfEightyRoundStatus.Open} AND r.closes_at > clock.at
               AND {HeldBy("r", "$1", "$2", "$3")}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>Freezes an open round whose close was MISSED (1 → 5): the lease was taken after the close time; refunded, never played late.</summary>
    public async Task<bool> FreezeMissedCloseAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.keno_twenty_of_eighty_round AS r
               SET status = {(short)KenoTwentyOfEightyRoundStatus.Voiding}, closed_at = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)KenoTwentyOfEightyRoundStatus.Open} AND {HeldBy("r", "$1", "$2", "$3", AbsentAtClose)}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Settles a closed round (2 → 3) at its settlement time on the database's clock, in ONE ledger transaction: the escrow pays every
    /// winning bet its stake × its rate, house_capital takes what is left or pays what is missing, and each player's result is written. The
    /// money is computed here from the frozen bets and the balls the row has held since its close, after checking that the escrow holds
    /// every stake and that the bets and the positions agree player by player. True when this call — or an earlier attempt under the same
    /// key — settled it; false when it is not closed, not yet due, the lease is not held, or the round's players changed after this call
    /// first looked.
    /// </summary>
    public Task<bool> SettleAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: true, cancellationToken);

    /// <summary>Refunds every stake of a frozen round (5 → 4) in ONE ledger transaction, with the same escrow check.</summary>
    public Task<bool> VoidAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: false, cancellationToken);

    private async Task<bool> PayOutAsync(KenoTwentyOfEightyLease lease, long roundId, bool settle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var (from, to) = settle
            ? (KenoTwentyOfEightyRoundStatus.Closed, KenoTwentyOfEightyRoundStatus.Settled)
            : (KenoTwentyOfEightyRoundStatus.Voiding, KenoTwentyOfEightyRoundStatus.Voided);
        var stampColumn = settle ? "settled_at" : "voided_at";

        // "Not yet" is answered by a look that locks nothing; the transition keeps the condition and decides.
        if (settle && await NotYetDueAsync(roundId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // Which accounts to lock, read before and outside the transaction — nothing more: the transaction reads again.
        var seen = await ReadPlayersOfRoundAsync(roundId, cancellationToken).ConfigureAwait(false);
        var transition = $"""
            UPDATE game.keno_twenty_of_eighty_round AS r
               SET status = {(short)to}, {stampColumn} = clock_timestamp()
             WHERE r.id = $4 AND r.game_id = $3 AND r.status = {(short)from} AND {HeldBy("r", "$1", "$2", "$3")}
               {(settle ? "AND r.settles_at <= clock_timestamp()" : string.Empty)}
            """;

        if (seen.Count == 0)
        {
            // Nobody bet: no money to move. The statement itself requires it, so a round with a position never ends here.
            await using var command = dataSource.CreateCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.keno_twenty_of_eighty_round_player AS p WHERE p.round_id = r.id)");
            AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, seen, cancellationToken).ConfigureAwait(false);
        if (mains.Count != seen.Count)
        {
            throw new InvalidOperationException(
                $"Keno 2415 round {roundId}: players without a main account: {string.Join(", ", seen.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.KenoTwentyOfEightyRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = settle
            ? await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false)
            : (AccountId?)null;
        var toLock = mains.Values.Append(escrow).ToList();
        if (house is { } houseAccount)
        {
            toLock.Add(houseAccount);
        }

        var round = roundId.ToString(CultureInfo.InvariantCulture);
        var key = IdempotencyKey.From($"kn80:{(settle ? "settle" : "void")}:{round}");
        var reference = new LedgerReference(LedgerReferenceKind.KenoTwentyOfEightyRound, roundId);
        var intent = $"keno 2415 round {round} {(settle ? "settle" : "void")}";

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

                        // The transition holds the round row and the round was frozen before it: no bet can be written any more. THIS read
                        // is what the round ends with, and what is paid.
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
                            throw new KenoTwentyOfEightyEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked");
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
        KenoTwentyOfEightyRoundRecord round;
        await using (var command = context.CreateCommand($"{SelectRound} WHERE r.id = $1"))
        {
            command.Parameters.Add(Bigint(roundId));
            round = await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Keno 2415 round {roundId} does not exist.");
        }

        var bets = await ReadPlacedBetsAsync(context.CreateCommand(RoundBetsSql), roundId, cancellationToken).ConfigureAwait(false);
        var settlement = TwentyOfEightyRules.Settle(
            round.Balls ?? throw new KenoTwentyOfEightyEscrowMismatchException(roundId, "a closed round has no balls"),
            bets);

        // The bets and the positions are two records of one set of stakes: they agree player by player, or nothing is paid.
        var stakes = bets.GroupBy(bet => bet.PlayerId).ToDictionary(player => player.Key, player => player.Sum(bet => bet.Amount));
        if (stakes.Count != positions.Count
            || stakes.Any(player => !positions.TryGetValue(player.Key, out var stake) || stake != player.Value)
            || settlement.Staked != positions.Values.Sum())
        {
            throw new KenoTwentyOfEightyEscrowMismatchException(roundId, "the bets and the positions do not hold the same stakes");
        }

        var players = positions.Keys.Order().ToList();
        await using (var write = context.CreateCommand(
            """
            UPDATE game.keno_twenty_of_eighty_round_player AS p
               SET returned = v.returned
              FROM unnest($2::bigint[], $3::bigint[]) AS v(player_id, returned)
             WHERE p.round_id = $1 AND p.player_id = v.player_id
            """))
        {
            write.Parameters.Add(Bigint(roundId));
            write.Parameters.Add(Bigints(players));
            write.Parameters.Add(Bigints(players.Select(player => settlement.ReturnedByPlayer[player])));
            var written = await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (written != players.Count)
            {
                throw new InvalidOperationException($"Keno 2415 round {roundId}: {written} results written for {players.Count} players.");
            }
        }

        var postings = new List<Posting>(players.Count + 2) { new(escrow, -settlement.Staked) };
        postings.AddRange(players.Where(player => settlement.ReturnedByPlayer[player] > 0)
            .Select(player => new Posting(mains[player], settlement.ReturnedByPlayer[player])));
        if (settlement.HouseNet != 0)
        {
            // What the round did not pay out goes to the house; what it paid beyond its stakes comes from the house.
            postings.Add(new Posting(house, settlement.HouseNet));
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
            $"""
            SELECT EXISTS (SELECT 1
                             FROM game.keno_twenty_of_eighty_round AS r
                            WHERE r.id = $1 AND r.status = {(short)KenoTwentyOfEightyRoundStatus.Closed} AND r.settles_at > clock_timestamp())
            """);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets: one gate and one amount a request (the client's bet), each its own ledger transaction
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes one bet as ONE ledger transaction (docs/cong/go88/HOP-DONG-KENO.md §4.4): the player's main account and the round's escrow are
    /// locked; the round is read FOR SHARE (a close waits for this bet, or this bet finds the round closed) and must take bets now on the
    /// database's clock; the login must be live and the player's; the balance read under its lock must cover the stake. The stake moves
    /// from the player to the escrow with the bet, at the rate of its gate (<see cref="TwentyOfEightyPaytable"/>), and the position grows by
    /// it. A refusal applies nothing. A first attempt: resend a bet whose outcome was not known by <see cref="PlaceBetAgainAsync"/>.
    /// </summary>
    public Task<KenoTwentyOfEightyBetOutcome> PlaceBetAsync(KenoTwentyOfEightyBetRequest request, CancellationToken cancellationToken) =>
        PlaceAsync(request, resend: false, cancellationToken);

    /// <summary>
    /// <see cref="PlaceBetAsync"/> under the request id of an attempt whose outcome was not known, without its look before the ledger. That
    /// look reads the round and the bet outside the transaction: a first attempt still committing past the close time is not seen there, and
    /// the bet would be told refused while its stake is in the escrow (the lead's review of 16/12, CLAUDE.md rule 10). The ledger claims the
    /// key before anything else, so this waits for that attempt, then answers the bet it took — or decides afresh under the round's lock. The
    /// round's escrow account exists: the attempt of unknown outcome passed the look.
    /// </summary>
    public Task<KenoTwentyOfEightyBetOutcome> PlaceBetAgainAsync(KenoTwentyOfEightyBetRequest request, CancellationToken cancellationToken) =>
        PlaceAsync(request, resend: true, cancellationToken);

    private async Task<KenoTwentyOfEightyBetOutcome> PlaceAsync(KenoTwentyOfEightyBetRequest request, bool resend, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TwentyOfEightyBetTypes.IsDefined((short)request.Type))
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Type, "A bet is on one of the nineteen gates.");
        }

        if (request.Amount % TwentyOfEightyRules.CoinsPerUnit != 0 || !TwentyOfEightyRules.IsStakeUnits(request.Amount / TwentyOfEightyRules.CoinsPerUnit))
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Amount, "A bet is a whole number of K in range.");
        }

        // A first attempt on a round of another game, or on one not taking bets, gains nothing — not even its escrow account. The bet's
        // transaction decides again under the round's lock. A resend never looks: what this look tells of it is not the truth.
        if (!resend && !await TakesBetsAsync(request.RoundId, cancellationToken).ConfigureAwait(false))
        {
            return new KenoTwentyOfEightyBetOutcome(KenoTwentyOfEightyBetVerdict.Refused, KenoTwentyOfEightyBetRefusal.NotOpen, null, null);
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [request.PlayerId], cancellationToken).ConfigureAwait(false);
        var main = mains.TryGetValue(request.PlayerId, out var found)
            ? found
            : throw new InvalidOperationException($"Player {request.PlayerId} has no main account.");
        var escrow = await ledger.EnsureAccountAsync(AccountKind.KenoTwentyOfEightyRoundEscrow, request.RoundId, cancellationToken).ConfigureAwait(false);
        var rate = TwentyOfEightyPaytable.RateHundredths(request.Type);
        var key = IdempotencyKey.From($"kn80:bet:{request.RequestId:N}");
        var intent = string.Create(
            CultureInfo.InvariantCulture,
            $"keno 2415 bet {request.RequestId:N} round {request.RoundId} login {request.LoginId} player {request.PlayerId} {TwentyOfEightyBetTypes.WireName(request.Type)} {request.Amount} at {rate}");
        var now = time.GetUtcNow();
        KenoTwentyOfEightyBetRecord? taken = null;
        long? balanceAfter = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.KenoTwentyOfEightyRound, request.RoundId),
                    intent,
                    [main, escrow],
                    async (context, balances, ct) =>
                    {
                        // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                        (taken, balanceAfter) = (null, null);
                        var balance = balances[main];
                        if (!await IsOpenForShareAsync(context, request.RoundId, ct).ConfigureAwait(false))
                        {
                            throw new BetRefusedException(KenoTwentyOfEightyBetRefusal.NotOpen, balance);
                        }

                        if (!await IsLiveLoginOfAsync(context, request.LoginId, request.PlayerId, now, ct).ConfigureAwait(false))
                        {
                            throw new BetRefusedException(KenoTwentyOfEightyBetRefusal.LoginNotLive, balance);
                        }

                        if (balance < request.Amount)
                        {
                            throw new BetRefusedException(KenoTwentyOfEightyBetRefusal.NotEnoughCoins, balance);
                        }

                        taken = await WriteBetAsync(context, request, rate, ct).ConfigureAwait(false);
                        balanceAfter = balance - request.Amount;
                        return [new Posting(main, -request.Amount), new Posting(escrow, request.Amount)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (result.Status == PostingStatus.Applied)
            {
                return new KenoTwentyOfEightyBetOutcome(
                    KenoTwentyOfEightyBetVerdict.Taken,
                    null,
                    taken ?? throw new InvalidOperationException("An applied bet left no row."),
                    balanceAfter);
            }

            return new KenoTwentyOfEightyBetOutcome(
                KenoTwentyOfEightyBetVerdict.AlreadyTaken,
                null,
                await ReadBetAsync(request.RequestId, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException($"Keno 2415 bet {request.RequestId:N} is in the ledger and not in the round."),
                null);
        }
        catch (BetRefusedException refused)
        {
            return new KenoTwentyOfEightyBetOutcome(KenoTwentyOfEightyBetVerdict.Refused, refused.Refusal, null, refused.Balance);
        }
    }

    /// <summary>A bet by the request it was taken under; null when no bet was.</summary>
    public async Task<KenoTwentyOfEightyBetRecord?> ReadBetAsync(Guid requestId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectBet} WHERE b.request_id = $1", QuickStatement);
        command.Parameters.Add(Uuid(requestId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadBet(reader) : null;
    }

    /// <summary>A look that locks nothing: the round is this game's and takes bets now, on the database's clock.</summary>
    private async Task<bool> TakesBetsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT EXISTS (SELECT 1 FROM game.keno_twenty_of_eighty_round AS r
                            WHERE r.id = $1 AND r.game_id = $2 AND {TakingBets})
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>
    /// The round, read FOR SHARE — the lock a bet holds, so a close waits for it or it finds the round closed: whether it takes bets now on
    /// the database's clock.
    /// </summary>
    private static async Task<bool> IsOpenForShareAsync(LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            $"SELECT {TakingBets} FROM game.keno_twenty_of_eighty_round AS r WHERE r.id = $1 AND r.game_id = $2 FOR SHARE");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>The login is live now and is the player's (<see cref="LoginStateSql"/>, the application's clock).</summary>
    private static async Task<bool> IsLiveLoginOfAsync(
        LedgerTransactionContext context, long loginId, long playerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            $"""
            SELECT EXISTS (SELECT 1
                             FROM identity.login AS l
                             JOIN identity.player AS p ON p.id = l.player_id
                            WHERE l.id = $1 AND l.player_id = $4 AND {LoginStateSql.IsLive("$2", "$3")})
            """);
        command.Parameters.Add(Bigint(loginId));
        command.Parameters.Add(Timestamp(now));
        command.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
        command.Parameters.Add(Bigint(playerId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>The player's position grows by the stake, and the bet is written: the row it was taken as.</summary>
    private static async Task<KenoTwentyOfEightyBetRecord> WriteBetAsync(
        LedgerTransactionContext context, KenoTwentyOfEightyBetRequest request, int rate, CancellationToken cancellationToken)
    {
        await using (var position = context.CreateCommand(
            """
            INSERT INTO game.keno_twenty_of_eighty_round_player AS p (round_id, player_id, stake)
            VALUES ($1, $2, $3)
            ON CONFLICT (round_id, player_id) DO UPDATE SET stake = p.stake + EXCLUDED.stake
            """))
        {
            position.Parameters.Add(Bigint(request.RoundId));
            position.Parameters.Add(Bigint(request.PlayerId));
            position.Parameters.Add(Bigint(request.Amount));
            if (await position.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Keno 2415 round {request.RoundId}: the position of player {request.PlayerId} was not written.");
            }
        }

        await using var bet = context.CreateCommand(
            """
            INSERT INTO game.keno_twenty_of_eighty_bet AS b (request_id, round_id, player_id, login_id, bet_type, amount, rate)
            VALUES ($1, $2, $3, $4, $5, $6, $7)
            RETURNING b.id, b.request_id, b.round_id, b.player_id, b.bet_type, b.amount, b.rate, b.placed_at
            """);
        bet.Parameters.Add(Uuid(request.RequestId));
        bet.Parameters.Add(Bigint(request.RoundId));
        bet.Parameters.Add(Bigint(request.PlayerId));
        bet.Parameters.Add(Bigint(request.LoginId));
        bet.Parameters.Add(Smallint((short)request.Type));
        bet.Parameters.Add(Bigint(request.Amount));
        bet.Parameters.Add(Smallint(checked((short)rate)));
        await using var reader = await bet.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadBet(reader)
            : throw new InvalidOperationException($"Keno 2415 bet {request.RequestId:N} was not written.");
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Rows
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>A round takes bets: open, and the database's clock between its open and its close.</summary>
    private const string TakingBets =
        "r.status = 1 AND clock_timestamp() >= r.opens_at AND clock_timestamp() < r.closes_at";

    private const string RoundBetsSql =
        "SELECT b.player_id, b.bet_type, b.amount, b.rate FROM game.keno_twenty_of_eighty_bet AS b WHERE b.round_id = $1 ORDER BY b.id";

    /// <summary>A round's bets as the rules take them, in placement order.</summary>
    private static async Task<IReadOnlyList<TwentyOfEightyPlacedBet>> ReadPlacedBetsAsync(NpgsqlCommand command, long roundId, CancellationToken cancellationToken)
    {
        await using (command)
        {
            command.Parameters.Add(Bigint(roundId));
            var bets = new List<TwentyOfEightyPlacedBet>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bets.Add(new TwentyOfEightyPlacedBet(
                    reader.GetInt64(0), (TwentyOfEightyBetType)reader.GetInt16(1), reader.GetInt64(2), reader.GetInt16(3)));
            }

            return bets;
        }
    }

    private async Task<List<long>> ReadPlayersOfRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT p.player_id FROM game.keno_twenty_of_eighty_round_player AS p WHERE p.round_id = $1 ORDER BY p.player_id");
        command.Parameters.Add(Bigint(roundId));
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
        await using var command = context.CreateCommand(
            "SELECT p.player_id, p.stake FROM game.keno_twenty_of_eighty_round_player AS p WHERE p.round_id = $1");
        command.Parameters.Add(Bigint(roundId));
        var positions = new Dictionary<long, long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            positions.Add(reader.GetInt64(0), reader.GetInt64(1));
        }

        return positions;
    }

    internal const string RoundColumns =
        """
        r.id, r.table_id, r.counter, r.status, r.opens_at, r.closes_at, r.settles_at, r.ends_at,
        r.closed_at, r.settled_at, r.voided_at, r.balls, r.steered
        """;

    internal const string SelectRound = $"SELECT {RoundColumns} FROM game.keno_twenty_of_eighty_round AS r";

    internal const int RoundColumnCount = 13;

    private static async Task<KenoTwentyOfEightyRoundRecord?> ReadRoundAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRound(reader) : null;
    }

    /// <summary>A round as its row has it.</summary>
    internal static KenoTwentyOfEightyRoundRecord ReadRound(NpgsqlDataReader reader)
    {
        DateTimeOffset At(int ordinal) => reader.GetFieldValue<DateTimeOffset>(ordinal);
        DateTimeOffset? MaybeAt(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

        return new KenoTwentyOfEightyRoundRecord(
            reader.GetInt64(0),
            reader.GetInt16(1),
            reader.GetInt64(2),
            (KenoTwentyOfEightyRoundStatus)reader.GetInt16(3),
            At(4),
            At(5),
            At(6),
            At(7),
            MaybeAt(8),
            MaybeAt(9),
            MaybeAt(10),
            reader.IsDBNull(11) ? null : TwentyOfEightyDraw.FromOrder(reader.GetFieldValue<short[]>(11).Select(ball => (int)ball)),
            reader.GetBoolean(12));
    }

    internal const string SelectBet =
        "SELECT b.id, b.request_id, b.round_id, b.player_id, b.bet_type, b.amount, b.rate, b.placed_at FROM game.keno_twenty_of_eighty_bet AS b";

    /// <summary>A bet as its row has it (<see cref="SelectBet"/>'s columns).</summary>
    internal static KenoTwentyOfEightyBetRecord ReadBet(NpgsqlDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetGuid(1),
        reader.GetInt64(2),
        reader.GetInt64(3),
        (TwentyOfEightyBetType)reader.GetInt16(4),
        reader.GetInt64(5),
        reader.GetInt16(6),
        reader.GetFieldValue<DateTimeOffset>(7));

    // ---------------------------------------------------------------------------------------------------------------------
    // The fence and parameters (as Keno 415's, for game.keno_twenty_of_eighty_round)
    // ---------------------------------------------------------------------------------------------------------------------

    private static string HeldBy(string? round, string holder, string epoch, string game, string? and = null) => $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {(round is null ? game : $"{round}.game_id")} AND held.game_id = {game}
                   AND held.holder_id = {holder} AND held.epoch = {epoch} AND held.expires_at > clock_timestamp(){(and is null ? "" : $" AND {and}")})
        """;

    private const string PresentAtClose = "held.acquired_at <= r.closes_at";

    private const string AbsentAtClose = "held.acquired_at > r.closes_at";

    private const string NoCloseOverdue =
        "NOT EXISTS (SELECT 1 FROM game.keno_twenty_of_eighty_round AS due WHERE due.game_id = l.game_id AND due.status = 1 AND due.closes_at < clock.at)";

    private const string OwnLeaseRow = "l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2";

    private const string LeaseRow = $"{OwnLeaseRow} AND l.expires_at > clock_timestamp()";

    /// <summary>$1 the holder, $2 the epoch, $3 the game.</summary>
    private static void AddLease(NpgsqlCommand command, KenoTwentyOfEightyLease lease)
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

    /// <summary>A transition inside a ledger transaction did not apply: the work rolls everything back.</summary>
    private sealed class TransitionRefusedException() : Exception("The keno 2415 round transition did not apply.");

    /// <summary>The frozen round names a player the settlement or void did not lock: everything rolls back.</summary>
    private sealed class LockListOutdatedException() : Exception("The keno 2415 round changed after its accounts to lock were read.");

    /// <summary>
    /// The line of a close whose levers the database refused, held back as the house fund's failures are (<c>HouseFundMoveService</c>; the
    /// lead's review of 16/12): one close a round, 73 s apart, but a close that fails after it is tried again each second, and says it again
    /// each time. The first is written at once, then at most one each <see cref="Window"/>, saying how many were held back since the line before.
    /// </summary>
    internal sealed class LeverLines(ILogger logger)
    {
        public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

        private readonly Lock _lock = new();
        private bool _started;
        private long _nextAt;
        private long _heldBack;

        public void Write(TimeProvider time, PostgresException error, long roundId)
        {
            ArgumentNullException.ThrowIfNull(time);
            ArgumentNullException.ThrowIfNull(error);
            var now = time.GetTimestamp();
            long heldBack;
            lock (_lock)
            {
                if (_started && now < _nextAt)
                {
                    _heldBack++;
                    return;
                }

                _started = true;
                _nextAt = now + (long)(Window.TotalSeconds * time.TimestampFrequency);
                heldBack = _heldBack;
                _heldBack = 0;
            }

            Log.LeversRefused(logger, error, roundId, error.SqlState, heldBack);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno 2415 round {RoundId}: the database refused its levers ({SqlState}); closed on a fair draw — a set result for it stays pending; {HeldBack} more since the last line")]
        public static partial void LeversRefused(ILogger logger, Exception exception, long roundId, string sqlState, long heldBack);
    }

    /// <summary>A bet refused under lock: the work rolls back, the ledger applies nothing.</summary>
    private sealed class BetRefusedException(KenoTwentyOfEightyBetRefusal refusal, long balance) : Exception("The keno 2415 bet was refused.")
    {
        public KenoTwentyOfEightyBetRefusal Refusal { get; } = refusal;

        public long Balance { get; } = balance;
    }
}
