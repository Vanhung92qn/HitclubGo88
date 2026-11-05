using System.Data;
using System.Globalization;
using System.Text;
using Games.Xeng;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Xeng;

/// <summary>
/// A Xeng game's rounds in the database — the round IS its row (docs/THIET-KE-XENG.md §4.3–4.7), on the pattern of Roulette's
/// store: every transition is an UPDATE conditional on the status it leaves, checked to touch one row (CLAUDE.md rule 18), fenced
/// by the lease epoch the driver holds; transitions that move money do it in the same ledger transaction
/// (<see cref="PostgresLedger.PostWithinLockedAsync"/>). A transition that does not apply returns false and changes nothing: the
/// caller reads the round again and decides from what it finds. The family's store: the game id is a parameter (Xeng Tai Xiu is
/// 404), never written in.
/// </summary>
/// <remarks>
/// The client has no MD5, so a round holds no result until the CLOSE draws one or an admin lever lays it (V250's trigger keeps it
/// there), and nothing changes once betting has stopped; the close also writes when the round settles and ends, as long as its
/// result needs (LUCKY's picks, JACKPOT's show). The money is computed at the settlement from the frozen bets with
/// <see cref="RoundRules.Settle"/>. A request names the player's TOTAL on each gate (<see cref="BetRequest"/>) and is known by
/// the client's command id: Xeng's client numbers no request. Times that decide a round are the database's
/// (<c>clock_timestamp()</c>).
/// </remarks>
public sealed class XengRoundStore(NpgsqlDataSource dataSource, PostgresLedger ledger, TimeProvider time, short gameId, IConfiguration? configuration = null) : IXengRoundStore
{
    /// <inheritdoc />
    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    /// <summary>The lease's statements and the driver's reads: one row by its key, bounded as Sicbo's are (two seconds).</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>The cryptographic source of the draw and of the admin levers: the fair round, the auto-lose roll, a pick among equals.</summary>
    private static readonly CryptoRandomSource Spinner = new();

    /// <summary>The close's savepoint before the levers' statements: refused, they are undone and the close goes on.</summary>
    private const string LeverSavepoint = "levers";

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease (as SicboRoundStore's, for its game and its own rounds)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes the lease when it is free — expired, offered by a draining holder while no open round is past its close, or held by
    /// this same host — and bumps the epoch. Asked again by the holder id the row still names, it keeps the stamp of its first
    /// acquisition. Null when another host holds it.
    /// </summary>
    public async Task<XengLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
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
            ? new XengLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(XengLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE {OwnLeaseRow}",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(XengLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand($"UPDATE game.lease AS l SET offered = true WHERE {LeaseRow}", QuickStatement);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading rounds
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<XengRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.game_id = $1 ORDER BY r.gn DESC LIMIT 1", QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<XengRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT latest.*, clock.at
              FROM (SELECT clock_timestamp() AS at) AS clock
              LEFT JOIN LATERAL ({SelectRound} WHERE r.game_id = $1 ORDER BY r.gn DESC LIMIT 1) AS latest ON true
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new XengRoundSeen(reader.IsDBNull(0) ? null : ReadRound(reader), reader.GetFieldValue<DateTimeOffset>(RoundColumnCount));
    }

    public async Task<XengRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.id = $1 AND r.game_id = $2");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<XengStanding> ReadStandingAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {RoundColumns},
                   l.holder_host, l.holder_id, l.epoch, l.acquired_at, l.expires_at, l.offered, clock_timestamp()
              FROM game.lease AS l
              LEFT JOIN LATERAL (SELECT newest.* FROM game.xeng_round AS newest
                                  WHERE newest.game_id = l.game_id ORDER BY newest.gn DESC LIMIT 1) AS r ON true
             WHERE l.game_id = $1
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Game {GameId} has no lease row: the migration that adds the game inserts it.");
        }

        const int Lease = RoundColumnCount;
        var holder = reader.IsDBNull(Lease) ? null : new XengLease(reader.GetString(Lease), reader.GetGuid(Lease + 1), reader.GetInt64(Lease + 2));
        return new XengStanding(
            holder,
            reader.GetFieldValue<DateTimeOffset>(Lease + 3),
            reader.GetFieldValue<DateTimeOffset>(Lease + 4),
            reader.GetBoolean(Lease + 5),
            reader.IsDBNull(0) ? null : ReadRound(reader),
            reader.GetFieldValue<DateTimeOffset>(Lease + 6));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Transitions
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens the next round: game number one above the last, the schedule from the database's clock — settling and ending as a
    /// plain round's until the close — no result yet. Null when it cannot: the lease is not held, the switch is closed, the newest
    /// round is still live, or it was settled and its end has not come on the database's clock. No escrow account is opened here:
    /// the first bet batch opens it.
    /// </summary>
    public async Task<XengRoundRecord?> OpenAsync(XengLease lease, RoundSchedule schedule, long minimumStake, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumStake, 1);

        // Offsets from the open: the schedule is laid on the database's clock by the statement itself.
        var times = schedule.TimesFrom(DateTimeOffset.UnixEpoch);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        await using (var insert = new NpgsqlCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            INSERT INTO game.xeng_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at)
            SELECT $4, coalesce((SELECT max(p.gn) FROM game.xeng_round AS p WHERE p.game_id = $4), 0) + 1, $5,
                   clock.at, clock.at + $6 * interval '1 millisecond', clock.at + $7 * interval '1 millisecond',
                   clock.at + $8 * interval '1 millisecond', clock.at + $9 * interval '1 millisecond',
                   clock.at + $10 * interval '1 millisecond'
              FROM clock
             WHERE {HeldBy(null, "$1", "$2", "$3")}
               AND {GameSwitchStore.IsOpen("$4")}
               AND NOT EXISTS (SELECT 1
                                 FROM (SELECT p.status, p.ends_at
                                         FROM game.xeng_round AS p
                                        WHERE p.game_id = $4
                                        ORDER BY p.gn DESC
                                        LIMIT 1) AS last
                                WHERE last.status IN ({(short)XengRoundStatus.Open}, {(short)XengRoundStatus.Closed}, {(short)XengRoundStatus.Voiding})
                                   OR (last.status = {(short)XengRoundStatus.Settled} AND clock.at < last.ends_at))
            ON CONFLICT DO NOTHING
            RETURNING id
            """,
            connection,
            transaction))
        {
            AddLease(insert, lease);
            insert.Parameters.Add(Smallint(GameId));
            insert.Parameters.Add(Bigint(minimumStake));
            insert.Parameters.Add(Integer(Milliseconds(times.Betting - times.Opens)));
            insert.Parameters.Add(Integer(Milliseconds(times.Closes - times.Opens)));
            insert.Parameters.Add(Integer(Milliseconds(times.Reveals - times.Opens)));
            insert.Parameters.Add(Integer(Milliseconds(times.Settles - times.Opens)));
            insert.Parameters.Add(Integer(Milliseconds(times.Ends - times.Opens)));
            if (await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long id)
            {
                return null;
            }

            roundId = id;
        }

        XengRoundRecord opened;
        await using (var read = new NpgsqlCommand($"{SelectRound} WHERE r.id = $1", connection, transaction))
        {
            read.Parameters.Add(Bigint(roundId));
            opened = await ReadRoundAsync(read, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Xeng round {roundId} is not in the transaction that inserted it.");
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return opened;
    }

    /// <summary>
    /// Closes betting (1 → 2) and writes the result, with the settlement and end it needs under <paramref name="schedule"/> — no
    /// money moves. Without a configuration (tests), or while public sign-up is open, it is one conditional UPDATE with a fair draw.
    /// While sign-up is closed (the lab, docs/TINH-NANG-CHO-PHEP.md) the round is locked FOR UPDATE — which waits for every bet batch
    /// in flight (they hold the row FOR SHARE) and none can follow — and the admin's levers run in this very close, before anyone is
    /// shown a light (docs/THIET-KE-XENG.md §4.11): the pending order first (game.xeng_result_override, taken FOR UPDATE SKIP LOCKED
    /// and marked applied), else auto-lose (game.result_control, only with bets on the table: a result that keeps the house the
    /// most over them, <see cref="AutoLose.Worst"/>, picked among equals as a fair round would). A lever statement the database
    /// refuses rolls back to the savepoint and the round closes on the fair draw: a lever is never in the way of the close, and a
    /// failing brake fails closed (CLAUDE.md rule 16). Not closed when the round is not open, not yet due on the database's clock,
    /// or the lease is not held — or was taken only AFTER the close time: no driver was there, and the round is refunded
    /// (<see cref="FreezeMissedCloseAsync"/>).
    /// </summary>
    public async Task<XengClose> CloseAsync(XengLease lease, long roundId, RoundSchedule schedule, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(schedule);
        var fair = RoundDraw.Draw(Spinner);
        if (configuration is null || !IdentityOptions.RegistrationClosed(configuration))
        {
            await using var plain = dataSource.CreateCommand($"{CloseSql} AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}");
            AddLease(plain, lease);
            AddClose(plain, roundId, fair, steered: false, schedule);
            return await plain.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1
                ? new XengClose(true, fair, null)
                : new XengClose(false, null, null);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        await using (var locking = new NpgsqlCommand(
            $"""
            {SelectRound}
             WHERE r.id = $4 AND r.status = {(short)XengRoundStatus.Open} AND r.closes_at <= clock_timestamp()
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
                return new XengClose(false, null, null);
            }
        }

        // Fresh statements: every batch the lock waited for has committed, and none can follow it.
        var result = fair;
        XengLever? lever = null;
        long? appliedOverride = null;
        await transaction.SaveAsync(LeverSavepoint, cancellationToken).ConfigureAwait(false);
        try
        {
            await using (var pending = new NpgsqlCommand(
                "SELECT o.id, o.score, o.stop_symbol, o.lucky_symbols FROM game.xeng_result_override AS o WHERE o.game_id = $1 AND o.status = 1 FOR UPDATE SKIP LOCKED",
                connection,
                transaction))
            {
                pending.Parameters.Add(Smallint(GameId));
                await using var row = await pending.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await row.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var order = ResultOrder.Of(
                        row.IsDBNull(1) ? null : row.GetInt16(1),
                        row.IsDBNull(2) ? null : (SymbolKind)row.GetInt16(2),
                        [.. row.GetFieldValue<short[]>(3).Select(kind => (SymbolKind)kind)]);
                    appliedOverride = row.GetInt64(0);
                    result = order.Realize(Spinner);
                    lever = XengLever.SetResult;
                }
            }

            if (lever is null)
            {
                var bets = await ReadBetsAsync(new NpgsqlCommand(RoundBetsSql, connection, transaction), roundId, cancellationToken).ConfigureAwait(false);
                if (bets.Count > 0)
                {
                    int percent;
                    await using (var control = new NpgsqlCommand(
                        "SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = $1), 0)", connection, transaction))
                    {
                        control.Parameters.Add(Smallint(GameId));
                        // coalesce(smallint, 0) comes back as int4 (the literal 0 is int4), so unbox it as int, not short.
                        percent = (int)(await control.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
                    }

                    if (AutoLose.Strikes(percent, Spinner.NextBelow(100)))
                    {
                        result = AutoLose.Pick(AutoLose.Worst(bets), Spinner);
                        lever = XengLever.AutoLose;
                    }
                }
            }
        }
        catch (Exception unusable) when (unusable is PostgresException or ArgumentException)
        {
            // The database refused a lever's statement, or what it read is no order the rules can lay (V250's CHECKs keep such a
            // row out; this is the last line): undone, and the round closes on the fair draw — it never stalls on a lever.
            await transaction.RollbackAsync(LeverSavepoint, cancellationToken).ConfigureAwait(false);
            (result, lever, appliedOverride) = (fair, null, null);
        }

        await using (var close = new NpgsqlCommand($"{CloseSql} AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}", connection, transaction))
        {
            AddLease(close, lease);
            AddClose(close, roundId, result, steered: lever is not null, schedule);
            if (await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Xeng round {roundId} was locked to close and did not close.");
            }
        }

        if (appliedOverride is { } overrideId)
        {
            await using var mark = new NpgsqlCommand(
                "UPDATE game.xeng_result_override SET status = 2, applied_round_id = $2, applied_at = clock_timestamp() WHERE id = $1 AND status = 1",
                connection,
                transaction);
            mark.Parameters.Add(Bigint(overrideId));
            mark.Parameters.Add(Bigint(roundId));
            if (await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Xeng round {roundId}: the set result {overrideId} it laid is no longer pending.");
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new XengClose(true, result, lever);
    }

    /// <summary>The close's UPDATE, before its lease condition: the result, and the settlement and end it needs, laid from the reveal.</summary>
    private const string CloseSql =
        """
        UPDATE game.xeng_round AS r
           SET status = 2, closed_at = clock_timestamp(), score = $5, cells = $6, steered = $7,
               settles_at = r.reveals_at + $8 * interval '1 millisecond', ends_at = r.reveals_at + $9 * interval '1 millisecond'
         WHERE r.id = $4 AND r.status = 1 AND r.closes_at <= clock_timestamp()
        """;

    private static void AddClose(NpgsqlCommand command, long roundId, RoundResult result, bool steered, RoundSchedule schedule)
    {
        var times = schedule.For(schedule.TimesFrom(DateTimeOffset.UnixEpoch), result);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint((short)result.Score));
        command.Parameters.Add(Smallints(result.Cells.Select(cell => (short)cell)));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = steered });
        command.Parameters.Add(Integer(Milliseconds(times.Settles - times.Reveals)));
        command.Parameters.Add(Integer(Milliseconds(times.Ends - times.Reveals)));
    }

    /// <summary>Freezes an open round to void it (1 → 5) when the game stops with nobody to hand it to, while it is NOT YET due to close.</summary>
    public async Task<bool> FreezeForVoidAsync(XengLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.xeng_round AS r
               SET status = {(short)XengRoundStatus.Voiding}, closed_at = clock.at
              FROM clock
             WHERE r.id = $4 AND r.status = {(short)XengRoundStatus.Open} AND r.closes_at > clock.at
               AND {HeldBy("r", "$1", "$2", "$3")}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>Freezes an open round whose close was MISSED (1 → 5): the lease was taken after the close time; refunded, never played late.</summary>
    public async Task<bool> FreezeMissedCloseAsync(XengLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.xeng_round AS r
               SET status = {(short)XengRoundStatus.Voiding}, closed_at = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)XengRoundStatus.Open} AND {HeldBy("r", "$1", "$2", "$3", AbsentAtClose)}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Settles a closed round (2 → 3) at its settlement time on the database's clock, in ONE ledger transaction: the escrow pays
    /// every bet its stake × its gate's multiple for the result, house_capital takes what is left or pays what is missing, and each
    /// player's result is written. The money is computed here from the frozen bets and the result the row has held since its close
    /// (<see cref="RoundRules.Settle"/>), after checking that the escrow holds every stake. True when this call — or an earlier
    /// attempt under the same key — settled it; false when it is not closed, not yet due, the lease is not held, or the round's
    /// players changed after this call first looked.
    /// </summary>
    public Task<bool> SettleAsync(XengLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: true, cancellationToken);

    /// <summary>Refunds every stake of a frozen round (5 → 4) in ONE ledger transaction, with the same escrow check.</summary>
    public Task<bool> VoidAsync(XengLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: false, cancellationToken);

    private async Task<bool> PayOutAsync(XengLease lease, long roundId, bool settle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var (from, to) = settle ? (XengRoundStatus.Closed, XengRoundStatus.Settled) : (XengRoundStatus.Voiding, XengRoundStatus.Voided);
        var stampColumn = settle ? "settled_at" : "voided_at";

        // "Not yet" is answered by a look that locks nothing; the transition keeps the condition and decides.
        if (settle && await NotYetDueAsync(roundId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // Which accounts to lock, read before and outside the transaction — nothing more: the transaction reads again.
        var seen = await ReadPlayersOfRoundAsync(roundId, cancellationToken).ConfigureAwait(false);
        var transition = $"""
            UPDATE game.xeng_round AS r
               SET status = {(short)to}, {stampColumn} = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)from} AND {HeldBy("r", "$1", "$2", "$3")}
               {(settle ? "AND r.settles_at <= clock_timestamp()" : string.Empty)}
            """;

        if (seen.Count == 0)
        {
            // Nobody bet: no money to move. The statement itself requires it, so a round with a position never ends here.
            await using var command = dataSource.CreateCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.xeng_round_player AS p WHERE p.round_id = r.id)");
            AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, seen, cancellationToken).ConfigureAwait(false);
        if (mains.Count != seen.Count)
        {
            throw new InvalidOperationException(
                $"Xeng round {roundId}: players without a main account: {string.Join(", ", seen.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.XengRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = settle
            ? await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false)
            : (AccountId?)null;
        var toLock = mains.Values.Append(escrow).ToList();
        if (house is { } houseAccount)
        {
            toLock.Add(houseAccount);
        }

        var round = roundId.ToString(CultureInfo.InvariantCulture);
        var key = IdempotencyKey.From($"xg:{(settle ? "settle" : "void")}:{round}");
        var reference = new LedgerReference(LedgerReferenceKind.XengRound, roundId);
        var intent = $"xeng round {round} {(settle ? "settle" : "void")}";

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

                        // The transition holds the round row and the round was frozen before it: no batch can write any more.
                        // THIS read is what the round ends with, and what is paid.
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
                            throw new XengEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked");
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
        XengRoundRecord round;
        await using (var command = context.CreateCommand($"{SelectRound} WHERE r.id = $1"))
        {
            command.Parameters.Add(Bigint(roundId));
            round = await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Xeng round {roundId} does not exist.");
        }

        var bets = await ReadBetsAsync(context.CreateCommand(RoundBetsSql), roundId, cancellationToken).ConfigureAwait(false);
        var outcome = RoundRules.Settle(
            bets,
            round.Result ?? throw new XengEscrowMismatchException(roundId, "a closed round has no result"));

        // The bets and the positions are two records of one set of stakes: they agree player by player, or nothing is paid.
        if (outcome.Players.Count != positions.Count
            || outcome.Players.Any(player => !positions.TryGetValue(player.PlayerId, out var stake) || stake != player.Stake))
        {
            throw new XengEscrowMismatchException(roundId, "the bets and the positions do not hold the same stakes");
        }

        await using (var write = context.CreateCommand(
            """
            UPDATE game.xeng_round_player AS p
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
                throw new InvalidOperationException($"Xeng round {roundId}: {written} results written for {outcome.Players.Count} players.");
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

    private static List<Posting> VoidPostings(
        Dictionary<long, long> positions,
        IReadOnlyDictionary<long, AccountId> mains,
        AccountId escrow)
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
                             FROM game.xeng_round AS r
                            WHERE r.id = $1 AND r.status = {(short)XengRoundStatus.Closed} AND r.settles_at > clock_timestamp())
            """);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets (each request names the player's TOTALS, as Sicbo's; each is known by the client's command id)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Posts a batch of requests as ONE ledger transaction: the players' main accounts and the round's escrow are locked; the round
    /// is read FOR SHARE (a close waits for this batch, or this batch for the close) and must be betting on the database's clock.
    /// What a player holds is read here, under the lock of their account. A request names the player's TOTAL on each of its gates
    /// (<see cref="BetRequest"/>): one whose (round, player, command id) is already in the round is a resend when the round holds its
    /// totals — answered, nothing taken — and another request under that id when it asks for more, refused;
    /// <see cref="BetAdmission"/> decides the others on what was read, each taking what its totals are above what the player holds;
    /// what they take moves from the players to the escrow with the bets, gate totals and positions. A batch that takes nothing
    /// applies nothing. Resend a batch whose outcome was not known with the SAME key: what the first attempt applied is read back.
    /// </summary>
    public async Task<XengBetBatchOutcome> PostBetBatchAsync(XengBetBatch batch, GateLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(limits);
        if (batch.Requests.Count == 0)
        {
            throw new ArgumentException("A batch holds at least one request.", nameof(batch));
        }

        if (batch.Requests.Select(r => (r.PlayerId, r.CommandId)).Distinct().Count() != batch.Requests.Count
            || batch.Requests.Select(r => r.RequestId).Distinct().Count() != batch.Requests.Count)
        {
            // The writer answers a request resent while the first is in flight from the first's answer.
            throw new ArgumentException("A batch holds a request (player, command id) and a request id once.", nameof(batch));
        }

        var (kept, outOfShape) = OutOfShapeApart(batch);
        return kept is null
            ? new XengBetBatchOutcome(outOfShape)
            : With(await PostWellFormedAsync(kept, limits, cancellationToken).ConfigureAwait(false), outOfShape);
    }

    /// <summary>
    /// The batch without its requests whose command id is out of shape (<see cref="BetRequest.IsWellFormedCommandId"/>), under the
    /// same key — null when none is left — and those requests' answers: refused, and never sent to the database, where a character
    /// a text cannot hold would fail the batch of every other player in it. The same batch sent again is split the same way.
    /// </summary>
    private static (XengBetBatch? Kept, Dictionary<Guid, XengBetAnswer> OutOfShape) OutOfShapeApart(XengBetBatch batch)
    {
        var outOfShape = batch.Requests
            .Where(request => !BetRequest.IsWellFormedCommandId(request.CommandId))
            .ToDictionary(request => request.RequestId, _ => new XengBetAnswer(XengBetFate.Refused, BetRefusal.Malformed, Empty));
        if (outOfShape.Count == 0)
        {
            return (batch, outOfShape);
        }

        var kept = batch.Requests.Where(request => !outOfShape.ContainsKey(request.RequestId)).ToList();
        return (kept.Count == 0 ? null : batch with { Requests = kept }, outOfShape);
    }

    private static XengBetBatchOutcome With(XengBetBatchOutcome outcome, Dictionary<Guid, XengBetAnswer> outOfShape)
    {
        if (outOfShape.Count == 0)
        {
            return outcome;
        }

        var answers = new Dictionary<Guid, XengBetAnswer>(outcome.Answers);
        foreach (var (requestId, answer) in outOfShape)
        {
            answers.Add(requestId, answer);
        }

        return new XengBetBatchOutcome(answers);
    }

    private async Task<XengBetBatchOutcome> PostWellFormedAsync(XengBetBatch batch, GateLimits limits, CancellationToken cancellationToken)
    {
        await EnsureOwnRoundAsync(batch.RoundId, cancellationToken).ConfigureAwait(false);
        var players = batch.Requests.Select(r => r.PlayerId).Distinct().ToList();
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, players, cancellationToken).ConfigureAwait(false);
        if (mains.Count != players.Count)
        {
            throw new InvalidOperationException($"Players without a main account: {string.Join(", ", players.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.XengRoundEscrow, batch.RoundId, cancellationToken).ConfigureAwait(false);
        var playerOfAccount = mains.ToDictionary(m => m.Value, m => m.Key);
        var key = IdempotencyKey.From($"xg:bet:{batch.RoundId.ToString(CultureInfo.InvariantCulture)}:{batch.Key}");
        var now = time.GetUtcNow();
        XengBetBatchOutcome? decided = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.XengRound, batch.RoundId),
                    BatchIntent(batch),
                    mains.Values.Append(escrow).ToList(),
                    async (context, balances, ct) =>
                    {
                        // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                        decided = null;
                        var (postings, outcome) = await TakeBetsAsync(context, batch, limits, now, escrow, playerOfAccount, balances, ct).ConfigureAwait(false);
                        decided = outcome;
                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            return result.Status == PostingStatus.Applied
                ? decided ?? throw new InvalidOperationException("An applied batch left no answers.")
                : await ReadBatchAsync(batch, refuseTheRest: true, cancellationToken).ConfigureAwait(false)
                  ?? throw new InvalidOperationException("A batch read as applied always has its answers.");
        }
        catch (NothingTakenException refused)
        {
            return refused.Outcome;
        }
    }

    /// <summary>
    /// A store takes bets for its own game's rounds only: read before anything else, so a round of another version of the family
    /// gains nothing from the attempt — not even its escrow account. A round's game never changes (V250's trigger).
    /// </summary>
    private async Task EnsureOwnRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT r.game_id FROM game.xeng_round AS r WHERE r.id = $1", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        var game = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as short?
            ?? throw new InvalidOperationException($"Xeng round {roundId} does not exist.");
        if (game != GameId)
        {
            throw new InvalidOperationException($"Xeng round {roundId} is game {game}'s: the store of game {GameId} takes no bet for it.");
        }
    }

    private static async Task<(IEnumerable<Posting> Postings, XengBetBatchOutcome Outcome)> TakeBetsAsync(
        LedgerTransactionContext context,
        XengBetBatch batch,
        GateLimits limits,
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
            SELECT r.status = {(short)XengRoundStatus.Open} AND clock_timestamp() >= r.betting_at AND clock_timestamp() < r.closes_at,
                   r.min_stake
              FROM game.xeng_round AS r
             WHERE r.id = $1
               FOR SHARE
            """))
        {
            round.Parameters.Add(Bigint(batch.RoundId));
            await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Xeng round {batch.RoundId} does not exist.");
            }

            open = reader.GetBoolean(0);
            minimumStake = reader.GetInt64(1);
        }

        // What each player of the batch already has on each gate of the round: what a request's totals are held against.
        var players = batch.Requests.Select(r => r.PlayerId).Distinct().ToList();
        var held = new Dictionary<(long PlayerId, int GateId), long>();
        foreach (var (player, stakes) in await ReadPlayerStakesAsync(context.CreateCommand(PlayerStakesSql), batch.RoundId, players, cancellationToken).ConfigureAwait(false))
        {
            foreach (var (gate, amount) in stakes)
            {
                held[(player, gate)] = amount;
            }
        }

        // Requests whose (player, command id) is already in the round: a resend of a request taken before (the network layer
        // resends a command it has no ack for, under its id) when the round already holds every total it names — another request
        // under that id when it asks for more, refused.
        var stored = new HashSet<(long PlayerId, string CommandId)>();
        await using (var resent = context.CreateCommand(
            """
            SELECT DISTINCT b.player_id, b.command_id
              FROM game.xeng_bet AS b
              JOIN unnest($2::bigint[], $3::text[]) AS k(player_id, command_id) ON k.player_id = b.player_id AND k.command_id = b.command_id
             WHERE b.round_id = $1
            """))
        {
            resent.Parameters.Add(Bigint(batch.RoundId));
            resent.Parameters.Add(Bigints(batch.Requests.Select(r => r.PlayerId)));
            resent.Parameters.Add(Texts(batch.Requests.Select(r => r.CommandId)));
            await using var reader = await resent.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                stored.Add((reader.GetInt64(0), reader.GetString(1)));
            }
        }

        var already = batch.Requests
            .Where(r => stored.Contains((r.PlayerId, r.CommandId)) && r.IsMetBy(held))
            .Select(r => (r.PlayerId, r.CommandId))
            .ToHashSet();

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

        var fresh = batch.Requests.Where(r => !stored.Contains((r.PlayerId, r.CommandId))).ToList();
        var others = batch.Requests.Where(r => stored.Contains((r.PlayerId, r.CommandId)) && !already.Contains((r.PlayerId, r.CommandId))).ToList();
        var balancesByPlayer = balances.Where(b => b.Key != escrow).ToDictionary(b => playerOfAccount[b.Key], b => b.Value);
        var decisions = BetAdmission.Decide(fresh, open, minimumStake, limits, live, held, balancesByPlayer);
        // Taken: what moves money. Accepted with nothing to take — its totals were already the player's — moves none and is
        // answered as already taken; nothing of it is written.
        var taken = decisions.Where(d => d.Accepted && d.Taken > 0).ToList();
        var met = decisions.Where(d => d.Accepted && d.Taken == 0).Select(d => d.Request.RequestId).ToHashSet();
        var refused = decisions.Where(d => !d.Accepted).ToDictionary(d => d.Request.RequestId, d => d.Refusal);
        foreach (var other in others)
        {
            refused[other.RequestId] = BetRefusal.Malformed;
        }

        if (taken.Count > 0)
        {
            await WriteTakenAsync(context, batch.RoundId, taken, cancellationToken).ConfigureAwait(false);
        }

        // Stakes as they stand with this batch in: the answers of the taken requests and of the resent ones. The balances too:
        // each read under the lock, less what this batch takes from it.
        var standing = await ReadPlayerStakesAsync(context.CreateCommand(PlayerStakesSql), batch.RoundId, players, cancellationToken).ConfigureAwait(false);
        var balanceAfter = balancesByPlayer.ToDictionary(
            b => b.Key,
            b => b.Value - taken.Where(d => d.Request.PlayerId == b.Key).Sum(d => d.Taken));
        var answers = new Dictionary<Guid, XengBetAnswer>(batch.Requests.Count);
        foreach (var request in batch.Requests)
        {
            answers[request.RequestId] = refused.TryGetValue(request.RequestId, out var refusal)
                ? new XengBetAnswer(XengBetFate.Refused, refusal, Empty, balanceAfter.GetValueOrDefault(request.PlayerId))
                : new XengBetAnswer(
                    already.Contains((request.PlayerId, request.CommandId)) || met.Contains(request.RequestId) ? XengBetFate.AlreadyTaken : XengBetFate.Taken,
                    null,
                    standing.TryGetValue(request.PlayerId, out var stakes) ? stakes : Empty,
                    balanceAfter.GetValueOrDefault(request.PlayerId));
        }

        var outcome = new XengBetBatchOutcome(answers);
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

    /// <summary>What the requests take — not their totals: a bet row is what one request put on one gate.</summary>
    private static async Task WriteTakenAsync(LedgerTransactionContext context, long roundId, List<BetDecision> taken, CancellationToken cancellationToken)
    {
        var byPlayer = taken.GroupBy(d => d.Request.PlayerId).Select(g => (Player: g.Key, Stake: g.Sum(d => d.Taken))).ToList();
        await using (var positions = context.CreateCommand(
            """
            INSERT INTO game.xeng_round_player AS p (round_id, player_id, stake)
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
                throw new InvalidOperationException($"Xeng round {roundId}: {written} positions written for {byPlayer.Count} players.");
            }
        }

        var byGate = taken.SelectMany(d => d.Taking).GroupBy(s => s.GateId).Select(g => (Gate: (short)g.Key, Stake: g.Sum(s => s.Amount))).ToList();
        await using (var gates = context.CreateCommand(
            """
            INSERT INTO game.xeng_round_gate AS g (round_id, gate, stake)
            SELECT $1, v.gate, v.stake FROM unnest($2::smallint[], $3::bigint[]) AS v(gate, stake)
            ON CONFLICT (round_id, gate) DO UPDATE SET stake = g.stake + EXCLUDED.stake
            """))
        {
            gates.Parameters.Add(Bigint(roundId));
            gates.Parameters.Add(Smallints(byGate.Select(g => g.Gate)));
            gates.Parameters.Add(Bigints(byGate.Select(g => g.Stake)));
            await gates.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var rows = taken.SelectMany(d => d.Taking.Select(s => (d.Request, Stake: s))).ToList();
        await using var bets = context.CreateCommand(
            """
            INSERT INTO game.xeng_bet (request_id, round_id, player_id, login_id, command_id, gate, amount)
            SELECT v.request_id, $1, v.player_id, v.login_id, v.command_id, v.gate, v.amount
              FROM unnest($2::uuid[], $3::bigint[], $4::bigint[], $5::text[], $6::smallint[], $7::bigint[])
                   WITH ORDINALITY AS v(request_id, player_id, login_id, command_id, gate, amount, arrival)
             ORDER BY v.arrival
            """);
        bets.Parameters.Add(Bigint(roundId));
        bets.Parameters.Add(Uuids(rows.Select(r => r.Request.RequestId)));
        bets.Parameters.Add(Bigints(rows.Select(r => r.Request.PlayerId)));
        bets.Parameters.Add(Bigints(rows.Select(r => r.Request.LoginId)));
        bets.Parameters.Add(Texts(rows.Select(r => r.Request.CommandId)));
        bets.Parameters.Add(Smallints(rows.Select(r => (short)r.Stake.GateId)));
        bets.Parameters.Add(Bigints(rows.Select(r => r.Stake.Amount)));
        await bets.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The fate of a batch whose outcome is not known, once it is SEALED — read, never posted: null while the round is still open;
    /// from then on which of its requests are in the round (by request id, or as a resend by (player, command id)) with the stakes
    /// as they stand; the others not taken. Sealed because whatever took the round out of "open" waited for every batch that held
    /// it FOR SHARE.
    /// </summary>
    public async Task<XengBetBatchOutcome?> ReadBetBatchFateAsync(XengBetBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var (kept, outOfShape) = OutOfShapeApart(batch);
        if (kept is null)
        {
            return new XengBetBatchOutcome(outOfShape);
        }

        return await ReadBatchAsync(kept, refuseTheRest: false, cancellationToken).ConfigureAwait(false) is { } fate ? With(fate, outOfShape) : null;
    }

    /// <param name="refuseTheRest">
    /// True for a batch the ledger found already applied: it is in the round whatever the round's status. False for a fate: null
    /// while the round is open. A round that does not exist (never, or compacted) throws: it is not an open one.
    /// </param>
    private async Task<XengBetBatchOutcome?> ReadBatchAsync(XengBetBatch batch, bool refuseTheRest, CancellationToken cancellationToken)
    {
        // One statement: the status and the requests of one snapshot, each with what its (player, command id) holds in the round.
        await using var command = dataSource.CreateCommand(
            """
            SELECT r.status, k.player_id, k.command_id, b.request_id
              FROM game.xeng_round AS r
              LEFT JOIN (SELECT DISTINCT u.player_id, u.command_id FROM unnest($2::bigint[], $3::text[]) AS u(player_id, command_id)) AS k ON true
              LEFT JOIN game.xeng_bet AS b ON b.round_id = r.id AND b.player_id = k.player_id AND b.command_id = k.command_id
             WHERE r.id = $1
            """);
        command.Parameters.Add(Bigint(batch.RoundId));
        command.Parameters.Add(Bigints(batch.Requests.Select(r => r.PlayerId)));
        command.Parameters.Add(Texts(batch.Requests.Select(r => r.CommandId)));
        // The request each (player, command id) of the batch has in the round: one — another under a taken id is never written.
        var found = new Dictionary<(long PlayerId, string CommandId), Guid>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Xeng round {batch.RoundId} does not exist.");
            }

            if (!refuseTheRest && (XengRoundStatus)reader.GetInt16(0) == XengRoundStatus.Open)
            {
                return null;
            }

            do
            {
                if (!await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false))
                {
                    found.TryAdd((reader.GetInt64(1), reader.GetString(2)), reader.GetGuid(3));
                }
            }
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false));
        }

        var players = batch.Requests.Select(r => r.PlayerId).Distinct().ToList();
        await using var stakesCommand = dataSource.CreateCommand(PlayerStakesSql);
        var standing = await ReadPlayerStakesAsync(stakesCommand, batch.RoundId, players, cancellationToken).ConfigureAwait(false);
        var held = new Dictionary<(long PlayerId, int GateId), long>();
        foreach (var (player, stakes) in standing)
        {
            foreach (var (gate, amount) in stakes)
            {
                held[(player, gate)] = amount;
            }
        }

        // Its own rows: taken. The totals it names already the player's — resent, or with nothing to take: already taken.
        // Otherwise not in the round: another request under an id the round holds (refused as such), or not taken.
        var answers = new Dictionary<Guid, XengBetAnswer>(batch.Requests.Count);
        foreach (var request in batch.Requests)
        {
            var key = (request.PlayerId, request.CommandId);
            var own = standing.TryGetValue(request.PlayerId, out var stakes) ? stakes : Empty;
            answers[request.RequestId] = found.TryGetValue(key, out var takenAs) && takenAs == request.RequestId
                ? new XengBetAnswer(XengBetFate.Taken, null, own)
                : request.IsMetBy(held)
                    ? new XengBetAnswer(XengBetFate.AlreadyTaken, null, own)
                    : new XengBetAnswer(XengBetFate.Refused, found.ContainsKey(key) ? BetRefusal.Malformed : null, Empty);
        }

        return new XengBetBatchOutcome(answers);
    }

    /// <summary>What the batch writes, all of it — the key is refused for any other content.</summary>
    private static string BatchIntent(XengBetBatch batch)
    {
        var text = new StringBuilder("xeng bets round ").Append(batch.RoundId.ToString(CultureInfo.InvariantCulture));
        foreach (var request in batch.Requests)
        {
            text.Append(CultureInfo.InvariantCulture, $"|{request.RequestId:N}:{request.LoginId}:{request.PlayerId}:{request.CommandId}");
            foreach (var stake in request.Stakes)
            {
                text.Append(CultureInfo.InvariantCulture, $":{stake.GateId}={stake.Amount}");
            }
        }

        return text.ToString();
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reads
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>What each of the players holds on each gate of the round: their <c>pbd</c>.</summary>
    public async Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(
        long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(players);
        await using var command = dataSource.CreateCommand(PlayerStakesSql);
        return await ReadPlayerStakesAsync(command, roundId, players, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<int, long>> ReadPlayerRoundAsync(long roundId, long playerId, CancellationToken cancellationToken)
    {
        var stakes = await ReadPlayerStakesAsync(roundId, [playerId], cancellationToken).ConfigureAwait(false);
        return stakes.TryGetValue(playerId, out var own) ? own : Empty;
    }

    /// <summary>Each gate's money in the round: the table's <c>tbd</c>.</summary>
    public async Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT g.gate, g.stake FROM game.xeng_round_gate AS g WHERE g.round_id = $1");
        command.Parameters.Add(Bigint(roundId));
        var totals = new Dictionary<int, long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            totals[reader.GetInt16(0)] = reader.GetInt64(1);
        }

        return totals;
    }

    /// <summary>
    /// The results of the newest settled rounds, newest first: the table's history strip, where the light rests. A round not yet
    /// settled is never among them — the strip shows a result once its round is paid.
    /// </summary>
    public async Task<IReadOnlyList<RoundResult>> ReadResultsAsync(int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.score, r.cells
              FROM game.xeng_round AS r
             WHERE r.game_id = $1 AND r.status = {(short)XengRoundStatus.Settled}
             ORDER BY r.gn DESC
             LIMIT $2
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Integer(limit));
        var results = new List<RoundResult>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(RoundResult.Of(reader.GetInt16(0), [.. reader.GetFieldValue<short[]>(1).Select(cell => (int)cell)]));
        }

        return results;
    }

    /// <summary>Every bet of a round, in placement order: what the round's results per player and per gate are worked out from.</summary>
    public Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken) =>
        ReadBetsAsync(dataSource.CreateCommand(RoundBetsSql), roundId, cancellationToken);

    /// <summary>
    /// The bets of a round with an id above <paramref name="afterBetId"/>, in placement order: what the table is told was bet since
    /// its last look (<c>lbd</c>). The host that serves posts one batch at a time, so its bets commit in id order; while two colours
    /// post (a switch), a bet may commit under an id already passed — never told as new, its money is in the gate totals all the same.
    /// </summary>
    public async Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT b.id, b.player_id, b.gate, b.amount FROM game.xeng_bet AS b WHERE b.round_id = $1 AND b.id > $2 ORDER BY b.id");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Bigint(afterBetId));
        var bets = new List<PlacedBet>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bets.Add(new PlacedBet(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt16(2), reader.GetInt64(3)));
        }

        return bets;
    }

    private const string RoundBetsSql = "SELECT b.id, b.player_id, b.gate, b.amount FROM game.xeng_bet AS b WHERE b.round_id = $1 ORDER BY b.id";

    private static async Task<IReadOnlyList<PlacedBet>> ReadBetsAsync(NpgsqlCommand command, long roundId, CancellationToken cancellationToken)
    {
        await using (command)
        {
            command.Parameters.Add(Bigint(roundId));
            var bets = new List<PlacedBet>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bets.Add(new PlacedBet(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt16(2), reader.GetInt64(3)));
            }

            return bets;
        }
    }

    private const string PlayerStakesSql =
        """
        SELECT b.player_id, b.gate, sum(b.amount)::bigint
          FROM game.xeng_bet AS b
         WHERE b.round_id = $1 AND b.player_id = ANY($2)
         GROUP BY b.player_id, b.gate
        """;

    private static async Task<Dictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(
        NpgsqlCommand command, long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken)
    {
        await using (command)
        {
            command.Parameters.Add(Bigint(roundId));
            command.Parameters.Add(Bigints(players));
            var stakes = new Dictionary<long, Dictionary<int, long>>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var player = reader.GetInt64(0);
                if (!stakes.TryGetValue(player, out var gates))
                {
                    stakes[player] = gates = [];
                }

                gates[reader.GetInt16(1)] = reader.GetInt64(2);
            }

            return stakes.ToDictionary(p => p.Key, p => (IReadOnlyDictionary<int, long>)p.Value);
        }
    }

    private async Task<List<long>> ReadPlayersOfRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT p.player_id FROM game.xeng_round_player AS p WHERE p.round_id = $1");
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
        await using var command = context.CreateCommand("SELECT p.player_id, p.stake FROM game.xeng_round_player AS p WHERE p.round_id = $1");
        command.Parameters.Add(Bigint(roundId));
        var positions = new Dictionary<long, long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            positions.Add(reader.GetInt64(0), reader.GetInt64(1));
        }

        return positions;
    }

    private const string RoundColumns =
        """
        r.id, r.gn, r.status, r.min_stake, r.opens_at, r.betting_at, r.closes_at, r.reveals_at, r.settles_at, r.ends_at,
        r.closed_at, r.settled_at, r.voided_at, r.score, r.cells, r.steered
        """;

    private const string SelectRound = $"SELECT {RoundColumns} FROM game.xeng_round AS r";

    private const int RoundColumnCount = 16;

    private static async Task<XengRoundRecord?> ReadRoundAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRound(reader) : null;
    }

    /// <summary>A round as its row has it: its result rebuilt under the rules, so a row against them throws here.</summary>
    private static XengRoundRecord ReadRound(NpgsqlDataReader reader)
    {
        DateTimeOffset At(int ordinal) => reader.GetFieldValue<DateTimeOffset>(ordinal);
        DateTimeOffset? MaybeAt(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

        return new XengRoundRecord(
            reader.GetInt64(0),
            reader.GetInt64(1),
            (XengRoundStatus)reader.GetInt16(2),
            reader.GetInt64(3),
            new RoundTimes(At(4), At(5), At(6), At(7), At(8), At(9)),
            MaybeAt(10),
            MaybeAt(11),
            MaybeAt(12),
            reader.IsDBNull(13) ? null : RoundResult.Of(reader.GetInt16(13), [.. reader.GetFieldValue<short[]>(14).Select(cell => (int)cell)]),
            reader.GetBoolean(15));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The fence and parameters (as SicboRoundStore's, for game.xeng_round)
    // ---------------------------------------------------------------------------------------------------------------------

    private static string HeldBy(string? round, string holder, string epoch, string game, string? and = null) => $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {(round is null ? game : $"{round}.game_id")} AND held.game_id = {game}
                   AND held.holder_id = {holder} AND held.epoch = {epoch} AND held.expires_at > clock_timestamp(){(and is null ? "" : $" AND {and}")})
        """;

    private const string PresentAtClose = "held.acquired_at <= r.closes_at";

    private const string AbsentAtClose = "held.acquired_at > r.closes_at";

    private const string NoCloseOverdue =
        "NOT EXISTS (SELECT 1 FROM game.xeng_round AS due WHERE due.game_id = l.game_id AND due.status = 1 AND due.closes_at < clock.at)";

    private const string OwnLeaseRow = "l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2";

    private const string LeaseRow = $"{OwnLeaseRow} AND l.expires_at > clock_timestamp()";

    private static readonly IReadOnlyDictionary<int, long> Empty = new Dictionary<int, long>();

    private void AddLease(NpgsqlCommand command, XengLease lease)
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

    private static NpgsqlParameter Texts(IEnumerable<string> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = values.ToArray() };

    private static NpgsqlParameter Uuids(IEnumerable<Guid> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid, Value = values.ToArray() };

    /// <summary>A transition inside a ledger transaction did not apply: the work rolls everything back.</summary>
    private sealed class TransitionRefusedException() : Exception("The xeng round transition did not apply.");

    /// <summary>The frozen round names a player the settlement or void did not lock: everything rolls back.</summary>
    private sealed class LockListOutdatedException() : Exception("The xeng round changed after its accounts to lock were read.");

    /// <summary>Every request of a batch was refused or resent: the work rolls back, the ledger applies nothing.</summary>
    private sealed class NothingTakenException(XengBetBatchOutcome outcome) : Exception("No request of the batch was taken.")
    {
        public XengBetBatchOutcome Outcome { get; } = outcome;
    }
}
