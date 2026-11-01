using System.Data;
using System.Globalization;
using System.Text;
using Games.Roulette;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Roulette;

/// <summary>
/// A Roulette game's rounds in the database — the round IS its row (docs/THIET-KE-ROULETTE.md §4.3–4.7), on the pattern of
/// Roulette's store: every transition is an UPDATE conditional on the status it leaves, checked to touch one row (CLAUDE.md
/// rule 18), fenced by the lease epoch the driver holds; transitions that move money do it in the same ledger transaction
/// (<see cref="PostgresLedger.PostWithinLockedAsync"/>). A transition that does not apply returns false and changes nothing: the
/// caller reads the round again and decides from what it finds. The family's store: the game id is a parameter (3D is 427),
/// never written in.
/// </summary>
/// <remarks>
/// The client has no MD5, so a round holds no result until the CLOSE draws one or an admin lever lays it (V190's trigger keeps
/// it there), and nothing changes once betting has stopped. The money is computed at the settlement from the frozen live bets
/// with <see cref="RoundRules.Settle"/>. A request names the player's TOTAL on each gate (<see cref="BetRequest"/>); a cancel
/// takes all of it back, under the same locks as a batch (<see cref="CancelBetsAsync"/>). Times that decide a round are the
/// database's (<c>clock_timestamp()</c>).
/// </remarks>
public sealed class RouletteRoundStore(NpgsqlDataSource dataSource, PostgresLedger ledger, TimeProvider time, short gameId, IConfiguration? configuration = null) : IRouletteRoundStore
{
    /// <inheritdoc />
    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    /// <summary>The lease's statements and the driver's reads: one row by its key, bounded as Sicbo's are (two seconds).</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>The cryptographic source of the wheel and of the admin levers: the spin, the auto-lose roll, a pick among equals.</summary>
    private static readonly CryptoRandomSource Spinner = new();

    /// <summary>The close's savepoint before the jackpot's statements: refused, they are undone, the round closes, the next close cancels the ask.</summary>
    private const string JackpotSavepoint = "jackpot";

    /// <summary>The close's savepoint before the levers' statements: refused, they are undone and the close goes on.</summary>
    private const string LeverSavepoint = "levers";

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease (as SicboRoundStore's, for its game and its own rounds)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes the lease when it is free — expired, offered by a draining holder while no open round is past its close, or
    /// held by this same host — and bumps the epoch. Asked again by the holder id the row still names, it keeps the stamp of
    /// its first acquisition. Null when another host holds it.
    /// </summary>
    public async Task<RouletteLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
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
            ? new RouletteLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(RouletteLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE {OwnLeaseRow}",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(RouletteLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand($"UPDATE game.lease AS l SET offered = true WHERE {LeaseRow}", QuickStatement);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading rounds
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<RouletteRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.game_id = $1 ORDER BY r.gn DESC LIMIT 1", QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RouletteRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken)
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
        return new RouletteRoundSeen(reader.IsDBNull(0) ? null : ReadRound(reader), reader.GetFieldValue<DateTimeOffset>(RoundColumnCount));
    }

    public async Task<RouletteRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.id = $1 AND r.game_id = $2");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RouletteStanding> ReadStandingAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {RoundColumns},
                   l.holder_host, l.holder_id, l.epoch, l.acquired_at, l.expires_at, l.offered, clock_timestamp()
              FROM game.lease AS l
              LEFT JOIN LATERAL (SELECT newest.* FROM game.roulette_round AS newest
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
        var holder = reader.IsDBNull(Lease) ? null : new RouletteLease(reader.GetString(Lease), reader.GetGuid(Lease + 1), reader.GetInt64(Lease + 2));
        return new RouletteStanding(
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
    /// Opens the next round: game number one above the last, the schedule from the database's clock, no result yet. Null when it
    /// cannot: the lease is not held, the switch is closed, the newest round is still live, or it was settled and its end has
    /// not come on the database's clock. No escrow account is opened here: the first bet batch opens it.
    /// </summary>
    public async Task<RouletteRoundRecord?> OpenAsync(RouletteLease lease, RoundSchedule schedule, long minimumStake, CancellationToken cancellationToken)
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
            INSERT INTO game.roulette_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, settles_at, ends_at)
            SELECT $4, coalesce((SELECT max(p.gn) FROM game.roulette_round AS p WHERE p.game_id = $4), 0) + 1, $5,
                   clock.at, clock.at + $6 * interval '1 millisecond', clock.at + $7 * interval '1 millisecond',
                   clock.at + $8 * interval '1 millisecond', clock.at + $9 * interval '1 millisecond'
              FROM clock
             WHERE {HeldBy(null, "$1", "$2", "$3")}
               AND {GameSwitchStore.IsOpen("$4")}
               AND NOT EXISTS (SELECT 1
                                 FROM (SELECT p.status, p.ends_at
                                         FROM game.roulette_round AS p
                                        WHERE p.game_id = $4
                                        ORDER BY p.gn DESC
                                        LIMIT 1) AS last
                                WHERE last.status IN ({(short)RouletteRoundStatus.Open}, {(short)RouletteRoundStatus.Closed}, {(short)RouletteRoundStatus.Voiding})
                                   OR (last.status = {(short)RouletteRoundStatus.Settled} AND clock.at < last.ends_at))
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
            insert.Parameters.Add(Integer(Milliseconds(times.Settles - times.Opens)));
            insert.Parameters.Add(Integer(Milliseconds(times.Ends - times.Opens)));
            if (await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long id)
            {
                return null;
            }

            roundId = id;
        }

        RouletteRoundRecord opened;
        await using (var read = new NpgsqlCommand($"{SelectRound} WHERE r.id = $1", connection, transaction))
        {
            read.Parameters.Add(Bigint(roundId));
            opened = await ReadRoundAsync(read, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Roulette round {roundId} is not in the transaction that inserted it.");
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return opened;
    }

    /// <summary>
    /// Closes betting (1 → 2) and writes the result — no money moves. Without a configuration (tests), or while public sign-up is
    /// open, it is one conditional UPDATE with a fair spin. While sign-up is closed (the lab, docs/TINH-NANG-CHO-PHEP.md) the
    /// round is locked FOR UPDATE — which waits for every bet batch and cancel in flight (they hold the row FOR SHARE) and none
    /// can follow — and the admin's levers run in this very close, before anyone is shown a ball
    /// (docs/THIET-KE-ROULETTE.md §4.13): the pending number first (game.roulette_result_override, taken FOR UPDATE SKIP LOCKED
    /// and marked applied), else auto-lose (game.result_control, only with live bets on the table: a number that keeps the
    /// house the most over them, <see cref="AutoLose.Worst"/>, spun among equals). A lever statement the database refuses rolls
    /// back to the savepoint and the round closes on a fair spin: a lever is never in the way of the close, and a failing brake
    /// fails closed (CLAUDE.md rule 16). Not closed when the round is not open, not yet due on the database's clock, or the
    /// lease is not held — or was taken only AFTER the close time: no driver was there, and the round is refunded
    /// (<see cref="FreezeMissedCloseAsync"/>).
    /// </summary>
    public Task<RouletteClose> CloseAsync(RouletteLease lease, long roundId, CancellationToken cancellationToken) =>
        CloseAsync(lease, roundId, null, cancellationToken);

    /// <summary>
    /// The close (<see cref="CloseAsync(RouletteLease, long, CancellationToken)"/>) deciding the game's jackpot ask in its transaction when <paramref name="jackpot"/> is given (docs/THIET-KE-HU.md model A;
    /// docs/THIET-KE-ROULETTE.md §4.15; the lab only, as the levers): the set result first, then the ask — auto-lose gives way to an ask that will pop —, then the dial. The round's stakes add to the pool and
    /// the ask is decided: popped, the ball lands on its number; cancelled, with the reason, on a gate a wallet holds a stake on, or a round whose number was set. The Wealth God (<see cref="WealthGod"/>) comes here
    /// too, and a round it comes to ends later. A statement of the jackpot's the database refuses rolls back to its savepoint: the round closes without its jackpot, and the next close cancels the ask.
    /// </summary>
    public async Task<RouletteClose> CloseAsync(RouletteLease lease, long roundId, JackpotClose? jackpot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var spin = Wheel.Spin(Spinner);
        if (configuration is null || !IdentityOptions.RegistrationClosed(configuration))
        {
            await using var plain = dataSource.CreateCommand(
                $"""
                UPDATE game.roulette_round AS r
                   SET status = {(short)RouletteRoundStatus.Closed}, closed_at = clock_timestamp(), result = $5
                 WHERE r.id = $4 AND r.status = {(short)RouletteRoundStatus.Open} AND r.closes_at <= clock_timestamp()
                   AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
                """);
            AddLease(plain, lease);
            plain.Parameters.Add(Bigint(roundId));
            plain.Parameters.Add(Smallint((short)spin));
            return await plain.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1
                ? new RouletteClose(true, spin, null)
                : new RouletteClose(false, null, null);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long gn;
        await using (var locking = new NpgsqlCommand(
            $"""
            {SelectRound}
             WHERE r.id = $4 AND r.status = {(short)RouletteRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
               FOR UPDATE OF r
            """,
            connection,
            transaction))
        {
            AddLease(locking, lease);
            locking.Parameters.Add(Bigint(roundId));
            if (await ReadRoundAsync(locking, cancellationToken).ConfigureAwait(false) is not { } locked)
            {
                return new RouletteClose(false, null, null);
            }

            gn = locked.Gn;
        }

        // Fresh statements: every batch and cancel the lock waited for has committed, and none can follow it. First what the jackpot sees: an ask that will pop makes auto-lose give way.
        JackpotSight? sight = null;
        if (jackpot is not null)
        {
            await transaction.SaveAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
            try
            {
                sight = await SeeJackpotAsync(connection, transaction, roundId, jackpot, cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException)
            {
                await transaction.RollbackAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
                sight = null;
            }
        }

        var number = spin;
        RouletteLever? lever = null;
        long? appliedOverride = null;
        await transaction.SaveAsync(LeverSavepoint, cancellationToken).ConfigureAwait(false);
        try
        {
            await using (var pending = new NpgsqlCommand(
                "SELECT o.id, o.number FROM game.roulette_result_override AS o WHERE o.game_id = $1 AND o.status = 1 FOR UPDATE SKIP LOCKED",
                connection,
                transaction))
            {
                pending.Parameters.Add(Smallint(GameId));
                await using var row = await pending.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await row.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    appliedOverride = row.GetInt64(0);
                    number = row.GetInt16(1);
                    lever = RouletteLever.SetResult;
                }
            }

            if (lever is null)
            {
                var bets = await ReadBetsAsync(new NpgsqlCommand(RoundBetsSql, connection, transaction), roundId, cancellationToken).ConfigureAwait(false);
                if (bets.Count > 0 && sight is not { WillPop: true })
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
                        var worst = AutoLose.Worst(bets);
                        number = worst[Spinner.NextBelow(worst.Count)];
                        lever = RouletteLever.AutoLose;
                    }
                }
            }
        }
        catch (PostgresException)
        {
            await transaction.RollbackAsync(LeverSavepoint, cancellationToken).ConfigureAwait(false);
            (number, lever, appliedOverride) = (spin, null, null);
        }

        // The round in the pool, its ask decided, the Wealth God's gold.
        JackpotPop? decided = null;
        IReadOnlyList<int> lucky = [];
        if (jackpot is not null && sight is not null)
        {
            await transaction.SaveAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
            try
            {
                decided = await JackpotStore.CloseRoundWithinAsync(
                    connection, transaction, GameId, roundId, gn, sight.WalletStake, sight.WalletGates, lever is not null, jackpot, gate => [gate - 1], cancellationToken).ConfigureAwait(false);
                if (decided is { Status: JackpotPopStatus.Popped } pop)
                {
                    number = pop.Gate - 1;
                    lever = RouletteLever.Jackpot;
                }
            }
            catch (PostgresException)
            {
                await transaction.RollbackAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
                decided = null;
            }

            lucky = WealthGod.Numbers(number, decided is { Status: JackpotPopStatus.Popped }, Spinner);
        }

        await using (var close = new NpgsqlCommand(
            $"""
            UPDATE game.roulette_round AS r
               SET status = {(short)RouletteRoundStatus.Closed}, closed_at = clock_timestamp(), result = $5, steered = $6, lucky_numbers = $7,
                   ends_at = CASE WHEN cardinality($7) > 0 THEN r.ends_at + $8 ELSE r.ends_at END
             WHERE r.id = $4 AND r.status = {(short)RouletteRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
            """,
            connection,
            transaction))
        {
            AddLease(close, lease);
            close.Parameters.Add(Bigint(roundId));
            close.Parameters.Add(Smallint((short)number));
            close.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = lever is not null });
            close.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = lucky.Select(number => (short)number).ToArray() });
            close.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = WealthGod.LongerFinish });
            if (await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Roulette round {roundId} was locked to close and did not close.");
            }
        }

        if (appliedOverride is { } overrideId)
        {
            await using var mark = new NpgsqlCommand(
                "UPDATE game.roulette_result_override SET status = 2, applied_round_id = $2, applied_at = clock_timestamp() WHERE id = $1 AND status = 1",
                connection,
                transaction);
            mark.Parameters.Add(Bigint(overrideId));
            mark.Parameters.Add(Bigint(roundId));
            if (await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Roulette round {roundId}: the set result {overrideId} it laid is no longer pending.");
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new RouletteClose(true, number, lever, decided);
    }

    /// <summary>
    /// What the jackpot sees of a closing round, after the close's lock: the wallets' live stake (it adds to the pool), the gates a wallet holds a stake on (an ask on one of them is cancelled, as Rồng Hổ's), and whether the
    /// round's ask will pop: on a gate no wallet holds, with names of the virtual table on it.
    /// </summary>
    private async Task<JackpotSight> SeeJackpotAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, JackpotClose jackpot, CancellationToken cancellationToken)
    {
        long walletStake = 0;
        var walletGates = new HashSet<int>();
        await using (var gates = new NpgsqlCommand("SELECT g.gate, g.stake FROM game.roulette_round_gate AS g WHERE g.round_id = $1 AND g.stake > 0", connection, transaction))
        {
            gates.Parameters.Add(Bigint(roundId));
            await using var reader = await gates.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                walletGates.Add(reader.GetInt16(0));
                walletStake += reader.GetInt64(1);
            }
        }

        var ask = await JackpotStore.ReadAskedWithinAsync(connection, transaction, GameId, roundId, cancellationToken).ConfigureAwait(false);
        var willPop = ask is not null && !walletGates.Contains(ask.Gate) && jackpot.NamesByGate.GetValueOrDefault(ask.Gate) is { Count: > 0 };
        return new JackpotSight(walletStake, walletGates, willPop);
    }

    private sealed record JackpotSight(long WalletStake, IReadOnlySet<int> WalletGates, bool WillPop);

    /// <summary>Freezes an open round to void it (1 → 5) when the game stops with nobody to hand it to, while it is NOT YET due to close.</summary>
    public async Task<bool> FreezeForVoidAsync(RouletteLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.roulette_round AS r
               SET status = {(short)RouletteRoundStatus.Voiding}, closed_at = clock.at
              FROM clock
             WHERE r.id = $4 AND r.status = {(short)RouletteRoundStatus.Open} AND r.closes_at > clock.at
               AND {HeldBy("r", "$1", "$2", "$3")}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>Freezes an open round whose close was MISSED (1 → 5): the lease was taken after the close time; refunded, never played late.</summary>
    public async Task<bool> FreezeMissedCloseAsync(RouletteLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.roulette_round AS r
               SET status = {(short)RouletteRoundStatus.Voiding}, closed_at = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)RouletteRoundStatus.Open} AND {HeldBy("r", "$1", "$2", "$3", AbsentAtClose)}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Settles a closed round (2 → 3) at its settlement time on the database's clock, in ONE ledger transaction: the escrow
    /// pays every live bet stake × (N + 1) when its gate won, house_capital takes what is left or pays what is missing, and each
    /// player's result is written. The money is computed here from the frozen live bets and the number the row has held since
    /// its close (<see cref="RoundRules.Settle"/>), after checking that the escrow holds every stake. True when this call — or an earlier attempt under the same key — settled it; false when it is not closed, not
    /// yet due, the lease is not held, or the round's players changed after this call first looked.
    /// </summary>
    public Task<bool> SettleAsync(RouletteLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: true, cancellationToken);

    /// <summary>Refunds every stake of a frozen round (5 → 4) in ONE ledger transaction, with the same escrow check.</summary>
    public Task<bool> VoidAsync(RouletteLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: false, cancellationToken);

    private async Task<bool> PayOutAsync(RouletteLease lease, long roundId, bool settle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var (from, to) = settle ? (RouletteRoundStatus.Closed, RouletteRoundStatus.Settled) : (RouletteRoundStatus.Voiding, RouletteRoundStatus.Voided);
        var stampColumn = settle ? "settled_at" : "voided_at";

        // "Not yet" is answered by a look that locks nothing; the transition keeps the condition and decides.
        if (settle && await NotYetDueAsync(roundId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // Which accounts to lock, read before and outside the transaction — nothing more: the transaction reads again.
        var seen = await ReadPlayersOfRoundAsync(roundId, cancellationToken).ConfigureAwait(false);
        var transition = $"""
            UPDATE game.roulette_round AS r
               SET status = {(short)to}, {stampColumn} = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)from} AND {HeldBy("r", "$1", "$2", "$3")}
               {(settle ? "AND r.settles_at <= clock_timestamp()" : string.Empty)}
            """;

        if (seen.Count == 0)
        {
            // Nobody bet: no money to move. The statement itself requires it, so a round with a position never ends here.
            await using var command = dataSource.CreateCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.roulette_round_player AS p WHERE p.round_id = r.id AND p.stake > 0)");
            AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, seen, cancellationToken).ConfigureAwait(false);
        if (mains.Count != seen.Count)
        {
            throw new InvalidOperationException(
                $"Roulette round {roundId}: players without a main account: {string.Join(", ", seen.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.RouletteRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = settle
            ? await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false)
            : (AccountId?)null;
        var toLock = mains.Values.Append(escrow).ToList();
        if (house is { } houseAccount)
        {
            toLock.Add(houseAccount);
        }

        var round = roundId.ToString(CultureInfo.InvariantCulture);
        var key = IdempotencyKey.From($"rl:{(settle ? "settle" : "void")}:{round}");
        var reference = new LedgerReference(LedgerReferenceKind.RouletteRound, roundId);
        var intent = $"roulette round {round} {(settle ? "settle" : "void")}";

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

                        // The transition holds the round row and the round was frozen before it: no batch or cancel can write any more.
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
                            throw new RouletteEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked");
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
        RouletteRoundRecord round;
        await using (var command = context.CreateCommand($"{SelectRound} WHERE r.id = $1"))
        {
            command.Parameters.Add(Bigint(roundId));
            round = await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Roulette round {roundId} does not exist.");
        }

        var bets = await ReadBetsAsync(context.CreateCommand(RoundBetsSql), roundId, cancellationToken).ConfigureAwait(false);
        var outcome = RoundRules.Settle(
            bets,
            round.Result ?? throw new RouletteEscrowMismatchException(roundId, "a closed round has no result"));

        // The bets and the positions are two records of one set of stakes: they agree player by player, or nothing is paid.
        if (outcome.Players.Count != positions.Count
            || outcome.Players.Any(player => !positions.TryGetValue(player.PlayerId, out var stake) || stake != player.Stake))
        {
            throw new RouletteEscrowMismatchException(roundId, "the bets and the positions do not hold the same stakes");
        }

        await using (var write = context.CreateCommand(
            """
            UPDATE game.roulette_round_player AS p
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
                throw new InvalidOperationException($"Roulette round {roundId}: {written} results written for {outcome.Players.Count} players.");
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
                             FROM game.roulette_round AS r
                            WHERE r.id = $1 AND r.status = {(short)RouletteRoundStatus.Closed} AND r.settles_at > clock_timestamp())
            """);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets (each request names the player's TOTALS, as Sicbo's)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Posts a batch of requests as ONE ledger transaction: the players' main accounts and the round's escrow are locked;
    /// the round is read FOR SHARE (a close waits for this batch, or this batch for the close) and must be betting on the
    /// database's clock. What a player holds is read here, under the lock of their account: a cancel takes the same lock, so
    /// this never adds to totals a cancel has just taken away. A request names the player's TOTAL on each of its gates (<see cref="BetRequest"/>): one whose
    /// (round, player, idx) is already in the round is a resend when the round holds its totals — answered, nothing taken
    /// — and another request under that number when it asks for more, refused; <see cref="BetAdmission"/> decides the
    /// others on what was read, each taking what its totals are above what the player holds; what they take moves from
    /// the players to the escrow with the bets, gate totals and positions. A batch that takes nothing applies nothing.
    /// Resend a batch whose outcome was not known with the SAME key: what the first attempt applied is read back.
    /// </summary>
    public async Task<RouletteBetBatchOutcome> PostBetBatchAsync(RouletteBetBatch batch, GateLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(limits);
        if (batch.Requests.Count == 0)
        {
            throw new ArgumentException("A batch holds at least one request.", nameof(batch));
        }

        if (batch.Requests.Select(r => (r.PlayerId, r.Index)).Distinct().Count() != batch.Requests.Count
            || batch.Requests.Select(r => r.RequestId).Distinct().Count() != batch.Requests.Count)
        {
            // The writer answers a request resent while the first is in flight from the first's answer.
            throw new ArgumentException("A batch holds a request (player, idx) and a request id once.", nameof(batch));
        }

        await EnsureOwnRoundAsync(batch.RoundId, cancellationToken).ConfigureAwait(false);
        var players = batch.Requests.Select(r => r.PlayerId).Distinct().ToList();
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, players, cancellationToken).ConfigureAwait(false);
        if (mains.Count != players.Count)
        {
            throw new InvalidOperationException($"Players without a main account: {string.Join(", ", players.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.RouletteRoundEscrow, batch.RoundId, cancellationToken).ConfigureAwait(false);
        var playerOfAccount = mains.ToDictionary(m => m.Value, m => m.Key);
        var key = IdempotencyKey.From($"rl:bet:{batch.RoundId.ToString(CultureInfo.InvariantCulture)}:{batch.Key}");
        var now = time.GetUtcNow();
        RouletteBetBatchOutcome? decided = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.RouletteRound, batch.RoundId),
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
                  ?? throw new InvalidOperationException($"Roulette round {batch.RoundId} does not exist.");
        }
        catch (NothingTakenException refused)
        {
            return refused.Outcome;
        }
    }

    /// <summary>
    /// A store takes bets for its own game's rounds only: read before anything else, so a round of another version of the
    /// family gains nothing from the attempt — not even its escrow account. A round's game never changes (V150's trigger).
    /// </summary>
    private async Task EnsureOwnRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT r.game_id FROM game.roulette_round AS r WHERE r.id = $1", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        var game = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as short?
            ?? throw new InvalidOperationException($"Roulette round {roundId} does not exist.");
        if (game != GameId)
        {
            throw new InvalidOperationException($"Roulette round {roundId} is game {game}'s: the store of game {GameId} takes no bet for it.");
        }
    }

    private static async Task<(IEnumerable<Posting> Postings, RouletteBetBatchOutcome Outcome)> TakeBetsAsync(
        LedgerTransactionContext context,
        RouletteBetBatch batch,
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
            SELECT r.status = {(short)RouletteRoundStatus.Open} AND clock_timestamp() >= r.betting_at AND clock_timestamp() < r.closes_at,
                   r.min_stake
              FROM game.roulette_round AS r
             WHERE r.id = $1
               FOR SHARE
            """))
        {
            round.Parameters.Add(Bigint(batch.RoundId));
            await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Roulette round {batch.RoundId} does not exist.");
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

        // Requests whose (player, idx) is already in the round: a resend of a request taken before (the client resends a
        // lot it has no answer for) when the round already holds every total it names — another request under that number
        // (another tab of the player, numbering on its own) when it asks for more, refused.
        var stored = new HashSet<(long PlayerId, long Index)>();
        await using (var resent = context.CreateCommand(
            """
            SELECT DISTINCT b.player_id, b.idx
              FROM game.roulette_bet AS b
              JOIN unnest($2::bigint[], $3::bigint[]) AS k(player_id, idx) ON k.player_id = b.player_id AND k.idx = b.idx
             WHERE b.round_id = $1
            """))
        {
            resent.Parameters.Add(Bigint(batch.RoundId));
            resent.Parameters.Add(Bigints(batch.Requests.Select(r => r.PlayerId)));
            resent.Parameters.Add(Bigints(batch.Requests.Select(r => r.Index)));
            await using var reader = await resent.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                stored.Add((reader.GetInt64(0), reader.GetInt64(1)));
            }
        }

        var already = batch.Requests
            .Where(r => stored.Contains((r.PlayerId, r.Index)) && r.IsMetBy(held))
            .Select(r => (r.PlayerId, r.Index))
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

        var fresh = batch.Requests.Where(r => !stored.Contains((r.PlayerId, r.Index))).ToList();
        var others = batch.Requests.Where(r => stored.Contains((r.PlayerId, r.Index)) && !already.Contains((r.PlayerId, r.Index))).ToList();
        var balancesByPlayer = balances.Where(b => b.Key != escrow).ToDictionary(b => playerOfAccount[b.Key], b => b.Value);
        var decisions = BetAdmission.Decide(fresh, open, minimumStake, limits, live, held, balancesByPlayer, refusedBefore: others);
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
        var answers = new Dictionary<Guid, RouletteBetAnswer>(batch.Requests.Count);
        foreach (var request in batch.Requests)
        {
            answers[request.RequestId] = refused.TryGetValue(request.RequestId, out var refusal)
                ? new RouletteBetAnswer(RouletteBetFate.Refused, refusal, Empty, balanceAfter.GetValueOrDefault(request.PlayerId))
                : new RouletteBetAnswer(
                    already.Contains((request.PlayerId, request.Index)) || met.Contains(request.RequestId) ? RouletteBetFate.AlreadyTaken : RouletteBetFate.Taken,
                    null,
                    standing.TryGetValue(request.PlayerId, out var stakes) ? stakes : Empty,
                    balanceAfter.GetValueOrDefault(request.PlayerId));
        }

        var outcome = new RouletteBetBatchOutcome(answers);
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
            INSERT INTO game.roulette_round_player AS p (round_id, player_id, stake)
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
                throw new InvalidOperationException($"Roulette round {roundId}: {written} positions written for {byPlayer.Count} players.");
            }
        }

        var byGate = taken.SelectMany(d => d.Taking).GroupBy(s => s.GateId).Select(g => (Gate: (short)g.Key, Stake: g.Sum(s => s.Amount))).ToList();
        await using (var gates = context.CreateCommand(
            """
            INSERT INTO game.roulette_round_gate AS g (round_id, gate, stake)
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
            INSERT INTO game.roulette_bet (request_id, round_id, player_id, login_id, idx, gate, amount)
            SELECT v.request_id, $1, v.player_id, v.login_id, v.idx, v.gate, v.amount
              FROM unnest($2::uuid[], $3::bigint[], $4::bigint[], $5::bigint[], $6::smallint[], $7::bigint[])
                   WITH ORDINALITY AS v(request_id, player_id, login_id, idx, gate, amount, arrival)
             ORDER BY v.arrival
            """);
        bets.Parameters.Add(Bigint(roundId));
        bets.Parameters.Add(Uuids(rows.Select(r => r.Request.RequestId)));
        bets.Parameters.Add(Bigints(rows.Select(r => r.Request.PlayerId)));
        bets.Parameters.Add(Bigints(rows.Select(r => r.Request.LoginId)));
        bets.Parameters.Add(Bigints(rows.Select(r => r.Request.Index)));
        bets.Parameters.Add(Smallints(rows.Select(r => (short)r.Stake.GateId)));
        bets.Parameters.Add(Bigints(rows.Select(r => r.Stake.Amount)));
        await bets.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The fate of a batch whose outcome is not known, once it is SEALED — read, never posted: null while the round is still
    /// open; from then on which of its requests are in the round (by request id, or as a resend by (player, idx)) with the
    /// stakes as they stand; the others not taken. Sealed because whatever took the round out of "open" waited for every
    /// batch that held it FOR SHARE.
    /// </summary>
    public Task<RouletteBetBatchOutcome?> ReadBetBatchFateAsync(RouletteBetBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        return ReadBatchAsync(batch, refuseTheRest: false, cancellationToken);
    }

    /// <param name="refuseTheRest">
    /// True for a batch the ledger found already applied: it is in the round whatever the round's status. False for a
    /// fate: null while the round is open.
    /// </param>
    private async Task<RouletteBetBatchOutcome?> ReadBatchAsync(RouletteBetBatch batch, bool refuseTheRest, CancellationToken cancellationToken)
    {
        // One statement: the status and the requests of one snapshot, each with what its (player, idx) holds in the round.
        await using var command = dataSource.CreateCommand(
            """
            SELECT r.status, k.player_id, k.idx, b.request_id
              FROM game.roulette_round AS r
              LEFT JOIN (SELECT DISTINCT u.player_id, u.idx FROM unnest($2::bigint[], $3::bigint[]) AS u(player_id, idx)) AS k ON true
              LEFT JOIN game.roulette_bet AS b ON b.round_id = r.id AND b.player_id = k.player_id AND b.idx = k.idx
             WHERE r.id = $1
            """);
        command.Parameters.Add(Bigint(batch.RoundId));
        command.Parameters.Add(Bigints(batch.Requests.Select(r => r.PlayerId)));
        command.Parameters.Add(Bigints(batch.Requests.Select(r => r.Index)));
        // The request each (player, idx) of the batch has in the round: one — another under a taken number is never written.
        var found = new Dictionary<(long PlayerId, long Index), Guid>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            if (!refuseTheRest && (RouletteRoundStatus)reader.GetInt16(0) == RouletteRoundStatus.Open)
            {
                return null;
            }

            do
            {
                if (!await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false))
                {
                    found.TryAdd((reader.GetInt64(1), reader.GetInt64(2)), reader.GetGuid(3));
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
        // Otherwise not in the round: another request under a number the round holds (refused as such), or not taken.
        var answers = new Dictionary<Guid, RouletteBetAnswer>(batch.Requests.Count);
        foreach (var request in batch.Requests)
        {
            var key = (request.PlayerId, request.Index);
            var own = standing.TryGetValue(request.PlayerId, out var stakes) ? stakes : Empty;
            answers[request.RequestId] = found.TryGetValue(key, out var takenAs) && takenAs == request.RequestId
                ? new RouletteBetAnswer(RouletteBetFate.Taken, null, own)
                : request.IsMetBy(held)
                    ? new RouletteBetAnswer(RouletteBetFate.AlreadyTaken, null, own)
                    : new RouletteBetAnswer(RouletteBetFate.Refused, found.ContainsKey(key) ? BetRefusal.Malformed : null, Empty);
        }

        return new RouletteBetBatchOutcome(answers);
    }

    /// <summary>What the batch writes, all of it — the key is refused for any other content.</summary>
    private static string BatchIntent(RouletteBetBatch batch)
    {
        var text = new StringBuilder("roulette bets round ").Append(batch.RoundId.ToString(CultureInfo.InvariantCulture));
        foreach (var request in batch.Requests)
        {
            text.Append(CultureInfo.InvariantCulture, $"|{request.RequestId:N}:{request.LoginId}:{request.PlayerId}:{request.Index}");
            // What the request names besides its stakes decides it too (BetRefusal.NamesARefusedRequest).
            text.Append(CultureInfo.InvariantCulture, $":s{request.Socket?.ToString("N") ?? "-"}:r{string.Join(',', request.Remains.Select(index => index.ToString(CultureInfo.InvariantCulture)))}");
            foreach (var stake in request.Stakes)
            {
                text.Append(CultureInfo.InvariantCulture, $":{stake.GateId}={stake.Amount}");
            }
        }

        return text.ToString();
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Cancels (docs/THIET-KE-ROULETTE.md §4.6)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes back all the player has in the round, as ONE ledger transaction: their main account and the round's escrow are
    /// locked; the round is read FOR SHARE, the lock a bet batch holds, so a close waits for this cancel or this cancel for the
    /// close, and exactly one of them finds the money in the escrow. What is cancelled is read HERE, under those locks: two
    /// cancels, or a cancel and a batch, take turns on the player's account. A copy of a command already done (its id is in
    /// the round) is answered from what it did, and moves nothing. Resend a cancel whose outcome was not known with the SAME
    /// request id: what the first attempt applied is read back. A refusal moved nothing and wrote nothing.
    /// </summary>
    public async Task<RouletteCancelOutcome> CancelBetsAsync(RouletteCancelRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureOwnRoundAsync(request.RoundId, cancellationToken).ConfigureAwait(false);
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [request.PlayerId], cancellationToken).ConfigureAwait(false);
        if (!mains.TryGetValue(request.PlayerId, out var main))
        {
            throw new InvalidOperationException($"Player {request.PlayerId} has no main account.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.RouletteRoundEscrow, request.RoundId, cancellationToken).ConfigureAwait(false);
        var key = IdempotencyKey.From($"rl:cancel:{request.RequestId:N}");
        var intent = $"roulette cancel round {request.RoundId.ToString(CultureInfo.InvariantCulture)} player {request.PlayerId.ToString(CultureInfo.InvariantCulture)} login {request.LoginId.ToString(CultureInfo.InvariantCulture)} command {request.CommandId}";
        RouletteCancelOutcome? decided = null;
        var now = time.GetUtcNow();
        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.VoidRefund,
                    new LedgerReference(LedgerReferenceKind.RouletteRound, request.RoundId),
                    intent,
                    [main, escrow],
                    async (context, balances, ct) =>
                    {
                        // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                        decided = null;
                        var (postings, outcome) = await TakeBackAsync(context, request, now, main, escrow, balances, ct).ConfigureAwait(false);
                        decided = outcome;
                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            return result.Status == PostingStatus.Applied
                ? decided ?? throw new InvalidOperationException("An applied cancel left no answer.")
                : await ReadCancelAsync(request, cancellationToken).ConfigureAwait(false)
                  ?? throw new InvalidOperationException($"Roulette cancel {request.RequestId} is in the ledger and not in the round.");
        }
        catch (CancelNotDoneException notDone)
        {
            return notDone.Outcome;
        }
    }

    private static async Task<(IEnumerable<Posting> Postings, RouletteCancelOutcome Outcome)> TakeBackAsync(
        LedgerTransactionContext context,
        RouletteCancelRequest request,
        DateTimeOffset now,
        AccountId main,
        AccountId escrow,
        IReadOnlyDictionary<AccountId, long> balances,
        CancellationToken cancellationToken)
    {
        // A copy of a command already done: answered from what it did.
        await using (var copy = context.CreateCommand(
            "SELECT c.id FROM game.roulette_cancel AS c WHERE c.round_id = $1 AND c.player_id = $2 AND c.command_id = $3"))
        {
            copy.Parameters.Add(Bigint(request.RoundId));
            copy.Parameters.Add(Bigint(request.PlayerId));
            copy.Parameters.Add(Text(request.CommandId));
            if (await copy.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long id)
            {
                var done = await ReadCancelAsync(context.CreateCommand(CancelGatesSql), id, cancellationToken).ConfigureAwait(false);
                var holding = await ReadHoldingAsync(context, request, cancellationToken).ConfigureAwait(false);
                throw new CancelNotDoneException(new RouletteCancelOutcome(null, done, holding));
            }
        }

        // The round is read FOR SHARE: a close waits for this cancel, or this cancel found it closed.
        await using (var round = context.CreateCommand(
            $"""
            SELECT r.status = {(short)RouletteRoundStatus.Open} AND clock_timestamp() >= r.betting_at AND clock_timestamp() < r.closes_at
              FROM game.roulette_round AS r
             WHERE r.id = $1
               FOR SHARE
            """))
        {
            round.Parameters.Add(Bigint(request.RoundId));
            if (await round.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                throw new CancelNotDoneException(Refused(RouletteCancelRefusal.BettingClosed));
            }
        }

        await using (var login = context.CreateCommand(
            $"""
            SELECT 1
              FROM identity.login AS l
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE l.id = $1 AND l.player_id = $4 AND {LoginStateSql.IsLive("$2", "$3")}
            """))
        {
            login.Parameters.Add(Bigint(request.LoginId));
            login.Parameters.Add(Timestamp(now));
            login.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
            login.Parameters.Add(Bigint(request.PlayerId));
            if (await login.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null)
            {
                throw new CancelNotDoneException(Refused(RouletteCancelRefusal.SessionEnded));
            }
        }

        var holds = await ReadHoldingAsync(context, request, cancellationToken).ConfigureAwait(false);
        if (holds.Count == 0)
        {
            throw new CancelNotDoneException(Refused(RouletteCancelRefusal.NothingToCancel));
        }

        var amount = holds.Values.Sum();
        if (balances[escrow] < amount)
        {
            throw new RouletteEscrowMismatchException(request.RoundId, $"the escrow holds {balances[escrow]} and player {request.PlayerId} takes back {amount}");
        }

        long cancelId;
        await using (var insert = context.CreateCommand(
            """
            INSERT INTO game.roulette_cancel (request_id, round_id, player_id, login_id, command_id, amount)
            VALUES ($1, $2, $3, $4, $5, $6)
            RETURNING id
            """))
        {
            insert.Parameters.Add(Uuid(request.RequestId));
            insert.Parameters.Add(Bigint(request.RoundId));
            insert.Parameters.Add(Bigint(request.PlayerId));
            insert.Parameters.Add(Bigint(request.LoginId));
            insert.Parameters.Add(Text(request.CommandId));
            insert.Parameters.Add(Bigint(amount));
            cancelId = (long)(await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        await using (var mark = context.CreateCommand(
            "UPDATE game.roulette_bet AS b SET cancelled_by = $3 WHERE b.round_id = $1 AND b.player_id = $2 AND b.cancelled_by IS NULL"))
        {
            mark.Parameters.Add(Bigint(request.RoundId));
            mark.Parameters.Add(Bigint(request.PlayerId));
            mark.Parameters.Add(Bigint(cancelId));
            await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var gates = context.CreateCommand(
            """
            UPDATE game.roulette_round_gate AS g
               SET stake = g.stake - v.stake
              FROM unnest($2::smallint[], $3::bigint[]) AS v(gate, stake)
             WHERE g.round_id = $1 AND g.gate = v.gate
            """))
        {
            gates.Parameters.Add(Bigint(request.RoundId));
            gates.Parameters.Add(Smallints(holds.Keys.Select(gate => (short)gate)));
            gates.Parameters.Add(Bigints(holds.Values));
            if (await gates.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != holds.Count)
            {
                throw new RouletteEscrowMismatchException(request.RoundId, "a gate the player held has no total");
            }
        }

        // The position must hold exactly what the bets say: stake = amount, all of it moved to cancelled. Else nothing is paid.
        await using (var position = context.CreateCommand(
            "UPDATE game.roulette_round_player AS p SET stake = 0, cancelled = p.cancelled + p.stake WHERE p.round_id = $1 AND p.player_id = $2 AND p.stake = $3"))
        {
            position.Parameters.Add(Bigint(request.RoundId));
            position.Parameters.Add(Bigint(request.PlayerId));
            position.Parameters.Add(Bigint(amount));
            if (await position.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new RouletteEscrowMismatchException(request.RoundId, $"player {request.PlayerId}'s bets and position do not hold the same stake");
            }
        }

        IReadOnlyDictionary<int, long> nothing = Empty;
        return ([new Posting(escrow, -amount), new Posting(main, amount)], new RouletteCancelOutcome(null, holds, nothing));
    }

    private static RouletteCancelOutcome Refused(RouletteCancelRefusal refusal) => new(refusal, Empty, Empty);

    /// <summary>What the player holds, gate by gate, read in the cancel's transaction.</summary>
    private static async Task<IReadOnlyDictionary<int, long>> ReadHoldingAsync(LedgerTransactionContext context, RouletteCancelRequest request, CancellationToken cancellationToken)
    {
        var stakes = await ReadPlayerStakesAsync(context.CreateCommand(PlayerStakesSql), request.RoundId, [request.PlayerId], cancellationToken).ConfigureAwait(false);
        return stakes.TryGetValue(request.PlayerId, out var held) ? held : Empty;
    }

    /// <summary>A cancel the ledger found already applied: what it did, and what the player holds now. Null when it is not there.</summary>
    private async Task<RouletteCancelOutcome?> ReadCancelAsync(RouletteCancelRequest request, CancellationToken cancellationToken)
    {
        await using var find = dataSource.CreateCommand("SELECT c.id FROM game.roulette_cancel AS c WHERE c.request_id = $1");
        find.Parameters.Add(Uuid(request.RequestId));
        if (await find.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long id)
        {
            return null;
        }

        var done = await ReadCancelAsync(dataSource.CreateCommand(CancelGatesSql), id, cancellationToken).ConfigureAwait(false);
        var stakes = await ReadPlayerStakesAsync(request.RoundId, [request.PlayerId], cancellationToken).ConfigureAwait(false);
        return new RouletteCancelOutcome(null, done, stakes.TryGetValue(request.PlayerId, out var held) ? held : Empty);
    }

    private const string CancelGatesSql =
        "SELECT b.gate, sum(b.amount)::bigint FROM game.roulette_bet AS b WHERE b.cancelled_by = $1 GROUP BY b.gate";

    private static async Task<IReadOnlyDictionary<int, long>> ReadCancelAsync(NpgsqlCommand command, long cancelId, CancellationToken cancellationToken)
    {
        await using (command)
        {
            command.Parameters.Add(Bigint(cancelId));
            var gates = new Dictionary<int, long>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                gates[reader.GetInt16(0)] = reader.GetInt64(1);
            }

            return gates;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reads
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>What each of the players holds on each gate of the round: their <c>pbds</c>.</summary>
    public async Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(
        long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(players);
        await using var command = dataSource.CreateCommand(PlayerStakesSql);
        return await ReadPlayerStakesAsync(command, roundId, players, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// What one player holds in a round, gate by gate, and the highest request number (idx) of theirs it ever took — what the
    /// client's <c>idx</c> "curIdx:lastIdx" is told from (BTGameStateTable.ts:423-441, 488-495, 650-663).
    /// </summary>
    public async Task<RoulettePlayerStakes> ReadPlayerRoundAsync(long roundId, long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT b.gate, (coalesce(sum(b.amount) FILTER (WHERE b.cancelled_by IS NULL), 0))::bigint, max(b.idx)
              FROM game.roulette_bet AS b
             WHERE b.round_id = $1 AND b.player_id = $2
             GROUP BY b.gate
            """);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Bigint(playerId));
        var stakes = new Dictionary<int, long>();
        long lastIndex = 0;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            // A number a cancelled bet took stays taken: the client goes on counting above it.
            if (reader.GetInt64(1) > 0)
            {
                stakes[reader.GetInt16(0)] = reader.GetInt64(1);
            }

            lastIndex = Math.Max(lastIndex, reader.GetInt64(2));
        }

        return new RoulettePlayerStakes(stakes, lastIndex);
    }

    /// <summary>Each gate's money in the round: the table's <c>tbd</c>.</summary>
    public async Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT g.gate, g.stake FROM game.roulette_round_gate AS g WHERE g.round_id = $1");
        command.Parameters.Add(Bigint(roundId));
        var totals = new Dictionary<int, long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            totals[reader.GetInt16(0)] = reader.GetInt64(1);
        }

        return totals;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RouletteRoadRow>> ReadRoadAsync(int limit, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.result, cardinality(r.lucky_numbers) > 0,
                   EXISTS (SELECT 1 FROM game.jackpot_pop AS p WHERE p.game_id = r.game_id AND p.round_id = r.id AND p.status = {(short)JackpotPopStatus.Popped})
              FROM game.roulette_round AS r
             WHERE r.game_id = $1 AND r.status = {(short)RouletteRoundStatus.Settled}
             ORDER BY r.gn DESC
             LIMIT $2
            """);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        var road = new List<RouletteRoadRow>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            road.Add(new RouletteRoadRow(reader.GetInt16(0), reader.GetBoolean(1), reader.GetBoolean(2)));
        }

        return road;
    }

    /// <summary>
    /// Where the ball landed in the newest settled rounds, newest first: the table's road, its hot and cold numbers. A round not
    /// yet settled is never among them — its result is secret until phase 4, which begins with the settlement.
    /// </summary>
    public async Task<IReadOnlyList<int>> ReadResultsAsync(int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.result
              FROM game.roulette_round AS r
             WHERE r.game_id = $1 AND r.status = {(short)RouletteRoundStatus.Settled}
             ORDER BY r.gn DESC
             LIMIT $2
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Integer(limit));
        var results = new List<int>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(reader.GetInt16(0));
        }

        return results;
    }

    /// <summary>Every live bet of a round, in placement order: what the round's results per player and per gate are worked out from.</summary>
    public Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken) =>
        ReadBetsAsync(dataSource.CreateCommand(RoundBetsSql), roundId, cancellationToken);

    /// <summary>
    /// The live bets of a round with an id above <paramref name="afterBetId"/>, in placement order: what the table is told was bet
    /// since its last look (<c>lbd</c>). The host that serves posts one batch at a time, so its bets commit in id order; while
    /// two colours post (a switch), a bet may commit under an id already passed — never told as new, its money is in the
    /// gate totals all the same.
    /// </summary>
    public async Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT b.id, b.player_id, b.gate, b.amount FROM game.roulette_bet AS b WHERE b.round_id = $1 AND b.id > $2 AND b.cancelled_by IS NULL ORDER BY b.id");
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

    private const string RoundBetsSql = "SELECT b.id, b.player_id, b.gate, b.amount FROM game.roulette_bet AS b WHERE b.round_id = $1 AND b.cancelled_by IS NULL ORDER BY b.id";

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
          FROM game.roulette_bet AS b
         WHERE b.round_id = $1 AND b.player_id = ANY($2) AND b.cancelled_by IS NULL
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
        await using var command = dataSource.CreateCommand("SELECT p.player_id FROM game.roulette_round_player AS p WHERE p.round_id = $1 AND p.stake > 0");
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
        await using var command = context.CreateCommand("SELECT p.player_id, p.stake FROM game.roulette_round_player AS p WHERE p.round_id = $1 AND p.stake > 0");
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
        r.id, r.gn, r.status, r.min_stake, r.opens_at, r.betting_at, r.closes_at, r.settles_at, r.ends_at,
        r.closed_at, r.settled_at, r.voided_at, r.result, r.steered, r.lucky_numbers
        """;

    private const string SelectRound = $"SELECT {RoundColumns} FROM game.roulette_round AS r";

    private const int RoundColumnCount = 15;

    private static async Task<RouletteRoundRecord?> ReadRoundAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRound(reader) : null;
    }

    /// <summary>A round as its row has it.</summary>
    private static RouletteRoundRecord ReadRound(NpgsqlDataReader reader)
    {
        DateTimeOffset At(int ordinal) => reader.GetFieldValue<DateTimeOffset>(ordinal);
        DateTimeOffset? MaybeAt(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

        return new RouletteRoundRecord(
            reader.GetInt64(0),
            reader.GetInt64(1),
            (RouletteRoundStatus)reader.GetInt16(2),
            reader.GetInt64(3),
            new RoundTimes(At(4), At(5), At(6), At(7), At(8)),
            MaybeAt(9),
            MaybeAt(10),
            MaybeAt(11),
            reader.IsDBNull(12) ? null : reader.GetInt16(12),
            reader.GetBoolean(13),
            [.. reader.GetFieldValue<short[]>(14).Select(number => (int)number)]);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The fence and parameters (as SicboRoundStore's, for game.roulette_round)
    // ---------------------------------------------------------------------------------------------------------------------

    private static string HeldBy(string? round, string holder, string epoch, string game, string? and = null) => $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {(round is null ? game : $"{round}.game_id")} AND held.game_id = {game}
                   AND held.holder_id = {holder} AND held.epoch = {epoch} AND held.expires_at > clock_timestamp(){(and is null ? "" : $" AND {and}")})
        """;

    private const string PresentAtClose = "held.acquired_at <= r.closes_at";

    private const string AbsentAtClose = "held.acquired_at > r.closes_at";

    private const string NoCloseOverdue =
        "NOT EXISTS (SELECT 1 FROM game.roulette_round AS due WHERE due.game_id = l.game_id AND due.status = 1 AND due.closes_at < clock.at)";

    private const string OwnLeaseRow = "l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2";

    private const string LeaseRow = $"{OwnLeaseRow} AND l.expires_at > clock_timestamp()";

    private static readonly IReadOnlyDictionary<int, long> Empty = new Dictionary<int, long>();

    private void AddLease(NpgsqlCommand command, RouletteLease lease)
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

    /// <summary>A transition inside a ledger transaction did not apply: the work rolls everything back.</summary>
    private sealed class TransitionRefusedException() : Exception("The roulette round transition did not apply.");

    /// <summary>The frozen round names a player the settlement or void did not lock: everything rolls back.</summary>
    private sealed class LockListOutdatedException() : Exception("The roulette round changed after its accounts to lock were read.");

    /// <summary>A cancel refused, or a copy of one already done: the work rolls back, the ledger applies nothing.</summary>
    private sealed class CancelNotDoneException(RouletteCancelOutcome outcome) : Exception("The cancel moved nothing.")
    {
        public RouletteCancelOutcome Outcome { get; } = outcome;
    }

    /// <summary>Every request of a batch was refused or resent: the work rolls back, the ledger applies nothing.</summary>
    private sealed class NothingTakenException(RouletteBetBatchOutcome outcome) : Exception("No request of the batch was taken.")
    {
        public RouletteBetBatchOutcome Outcome { get; } = outcome;
    }
}
