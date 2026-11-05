using System.Data;
using System.Globalization;
using System.Text;
using Games.SunRong;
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

namespace Platform.Infrastructure.Games.SunRong;

/// <summary>
/// Sun Rồng's rounds in the database — the round IS its row (docs/THIET-KE-SUN-RONG.md §5-6), on the pattern of Rồng Hổ's store:
/// every transition is an UPDATE conditional on the status it leaves, checked to touch one row (CLAUDE.md rule 18), fenced by the
/// lease epoch the driver holds; transitions that move money do it in the same ledger transaction
/// (<see cref="PostgresLedger.PostWithinLockedAsync"/>). A transition that does not apply returns false and changes nothing: the
/// caller reads the round again and decides from what it finds.
/// </summary>
/// <remarks>
/// 🔴 A round holds NO result while it takes bets: the turn — the segment, its colour, the stop style, the slot's gems — is written
/// by the close, in the statement that ends the betting, and V230 keeps it so (CHECK and trigger). Nothing can leak a result that
/// does not exist yet. The money is computed at the settlement, from the frozen bets and the stored colour, with
/// <see cref="RoundRules.Settle"/>. A request ADDS to its colours; one request is one ledger transaction, taken or refused whole.
/// Times that decide a round are the database's (<c>clock_timestamp()</c>).
/// </remarks>
/// <param name="configuration">
/// Where the lab gate is read: while public sign-up is closed the admin's levers act at the close (docs/THIET-KE-SUN-RONG.md §9). Null
/// (tests) is the wheel's own, always.
/// </param>
/// <param name="logger">
/// Where a statement of the levers or the jackpot the database refused at the close is told: the round closes without it, and the admin
/// must be able to find out why.
/// </param>
public sealed class SunRongRoundStore(
    NpgsqlDataSource dataSource, PostgresLedger ledger, TimeProvider time, short gameId, IConfiguration? configuration = null, ILogger? logger = null)
    : ISunRongRoundStore
{
    private static readonly Action<ILogger, long, string, Exception?> LeversRefused = LoggerMessage.Define<long, string>(
        LogLevel.Error, default, "Sun Rong: the database refused the levers of round {RoundId} (SQLSTATE {SqlState}): it closes on the wheel's own turn, an order left pending");

    private static readonly Action<ILogger, long, string, Exception?> JackpotRefused = LoggerMessage.Define<long, string>(
        LogLevel.Error, default, "Sun Rong: the jackpot of round {RoundId} could not be {Step}: the round closes without it, its ask is cancelled at the next close");

    /// <inheritdoc />
    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    /// <summary>The cryptographic source of the admin's levers: the strike roll, the tie-break, the segment of a colour set.</summary>
    private static readonly CryptoRandomSource LeverRandom = new();

    /// <summary>The close's savepoint before the levers' statements: refused, they are undone and the wheel's own turn stands.</summary>
    private const string ResultControlSavepoint = "result_control";

    /// <summary>The close's savepoint before the jackpot's statements: refused, they are undone and the round closes without its jackpot.</summary>
    private const string JackpotSavepoint = "jackpot";

    /// <summary>The lease's statements and the driver's reads: one row by its key, bounded as Rồng Hổ's are (two seconds).</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease (as RongHoRoundStore's, for its game and its own rounds)
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<SunRongLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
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
            ? new SunRongLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(SunRongLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE {OwnLeaseRow}",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(SunRongLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand($"UPDATE game.lease AS l SET offered = true WHERE {LeaseRow}", QuickStatement);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading rounds
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<SunRongRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.game_id = $1 ORDER BY r.gn DESC LIMIT 1", QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<SunRongRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT latest.*, clock.at, (SELECT j.amount FROM game.jackpot_pool AS j WHERE j.game_id = $1)
              FROM (SELECT clock_timestamp() AS at) AS clock
              LEFT JOIN LATERAL ({SelectRound} WHERE r.game_id = $1 ORDER BY r.gn DESC LIMIT 1) AS latest ON true
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new SunRongRoundSeen(
            reader.IsDBNull(0) ? null : ReadRound(reader),
            reader.GetFieldValue<DateTimeOffset>(RoundColumnCount),
            reader.IsDBNull(RoundColumnCount + 1) ? null : reader.GetInt64(RoundColumnCount + 1));
    }

    public async Task<SunRongRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.id = $1 AND r.game_id = $2");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<SunRongStanding> ReadStandingAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {RoundColumns},
                   l.holder_host, l.holder_id, l.epoch, l.acquired_at, l.expires_at, l.offered, clock_timestamp()
              FROM game.lease AS l
              LEFT JOIN LATERAL (SELECT newest.* FROM game.sunrong_round AS newest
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
        var holder = reader.IsDBNull(Lease) ? null : new SunRongLease(reader.GetString(Lease), reader.GetGuid(Lease + 1), reader.GetInt64(Lease + 2));
        return new SunRongStanding(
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
    /// Opens the next round, with no result: game number one above the last, the schedule from the database's clock — its
    /// settlement and end planned for the slowest spin, fixed at the close. Null when it cannot: the lease is not held, the switch
    /// is closed, the newest round is still live, or it was settled and its end has not come on the database's clock. No escrow
    /// account is opened here: the first bet opens it.
    /// </summary>
    public async Task<SunRongRoundRecord?> OpenAsync(SunRongLease lease, RoundSchedule schedule, long minimumStake, long maximumStake, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumStake, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumStake, minimumStake);

        // Offsets from the open: the schedule is laid on the database's clock by the statement itself.
        var times = schedule.TimesFrom(DateTimeOffset.UnixEpoch);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        await using (var insert = new NpgsqlCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            INSERT INTO game.sunrong_round (game_id, gn, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at)
            SELECT $4, coalesce((SELECT max(p.gn) FROM game.sunrong_round AS p WHERE p.game_id = $4), 0) + 1, $5, $6,
                   clock.at, clock.at + $7 * interval '1 millisecond', clock.at + $8 * interval '1 millisecond',
                   clock.at + $9 * interval '1 millisecond'
              FROM clock
             WHERE {HeldBy(null, "$1", "$2", "$3")}
               AND {GameSwitchStore.IsOpen("$4")}
               AND NOT EXISTS (SELECT 1
                                 FROM (SELECT p.status, p.ends_at
                                         FROM game.sunrong_round AS p
                                        WHERE p.game_id = $4
                                        ORDER BY p.gn DESC
                                        LIMIT 1) AS last
                                WHERE last.status IN ({(short)SunRongRoundStatus.Open}, {(short)SunRongRoundStatus.Closed}, {(short)SunRongRoundStatus.Voiding})
                                   OR (last.status = {(short)SunRongRoundStatus.Settled} AND clock.at < last.ends_at))
            ON CONFLICT DO NOTHING
            RETURNING id
            """,
            connection,
            transaction))
        {
            AddLease(insert, lease);
            insert.Parameters.Add(Smallint(GameId));
            insert.Parameters.Add(Bigint(minimumStake));
            insert.Parameters.Add(Bigint(maximumStake));
            insert.Parameters.Add(Integer(Milliseconds(times.Closes - times.Opens)));
            insert.Parameters.Add(Integer(Milliseconds(times.Settles - times.Opens)));
            insert.Parameters.Add(Integer(Milliseconds(times.Ends - times.Opens)));
            if (await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long id)
            {
                return null;
            }

            roundId = id;
        }

        SunRongRoundRecord opened;
        await using (var read = new NpgsqlCommand($"{SelectRound} WHERE r.id = $1", connection, transaction))
        {
            read.Parameters.Add(Bigint(roundId));
            opened = await ReadRoundAsync(read, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Sun Rong round {roundId} is not in the transaction that inserted it.");
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return opened;
    }

    /// <summary>The close without the jackpot: the game's switch off, or a test of the round alone.</summary>
    public Task<SunRongClose> CloseAsync(SunRongLease lease, long roundId, Spin drawn, RoundSchedule schedule, CancellationToken cancellationToken) =>
        CloseAsync(lease, roundId, drawn, schedule, jackpot: null, cancellationToken);

    /// <summary>
    /// Closes betting (1 -> 2) and writes the turn — no money moves. The round is locked FOR UPDATE, which waits for every bet in
    /// flight (they hold the row FOR SHARE) and none can follow; the turn is <paramref name="drawn"/>, the wheel's own, unless a lever
    /// or the jackpot lays another; the settlement and the end are fixed from the instant of the close, the turn's stop style (the
    /// client's spin) and its pop (<see cref="RoundSchedule.AfterClose"/>). False when the round is not open, not yet due on the
    /// database's clock, the lease is not held — or was taken only AFTER the close time: no driver was there, and the round is
    /// refunded (<see cref="FreezeMissedCloseAsync"/>).
    /// </summary>
    /// <remarks>
    /// With <paramref name="jackpot"/> — what the virtual table showed staked, given only while the game's jackpot runs — the close
    /// decides the game's ask (docs/THIET-KE-HU.md version 2, docs/THIET-KE-SUN-RONG.md §10): first what the jackpot sees under the
    /// lock (the wallets' bets by colour, the ask, whether anyone stands on its colour); then the levers — the admin's set colour comes
    /// first and cancels the ask, auto-lose gives way to an ask about to pop —; then
    /// <see cref="JackpotStore.CloseRoundWithinAsync(NpgsqlConnection, NpgsqlTransaction, short, long, long, long, IReadOnlyDictionary{int, IReadOnlyList{JackpotStake}}, bool, JackpotClose, Func{int, IReadOnlyList{int}}, CancellationToken)"/>
    /// adds the round to the pool and decides the ask: a pop lays one of the colour's segments with three of its gems
    /// (<see cref="Spin.Jackpot"/>), and its real players' shares are paid at the settlement. A statement of the jackpot's the database
    /// refuses rolls back to its savepoint: the round closes without it, and the next close cancels the ask. Levers the database refused
    /// leave the ask undecided too: the set colour they may hide comes first (a brake fails closed, CLAUDE.md rule 16).
    /// </remarks>
    public async Task<SunRongClose> CloseAsync(
        SunRongLease lease, long roundId, Spin drawn, RoundSchedule schedule, JackpotClose? jackpot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(drawn);
        ArgumentNullException.ThrowIfNull(schedule);
        if (drawn.PopsJackpot)
        {
            throw new ArgumentException("The wheel's own turn never pops the jackpot: only an asked pop does.", nameof(drawn));
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long gn;
        await using (var locking = new NpgsqlCommand(
            $"""
            SELECT r.gn
              FROM game.sunrong_round AS r
             WHERE r.id = $4 AND r.status = {(short)SunRongRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
               FOR UPDATE OF r
            """,
            connection,
            transaction))
        {
            AddLease(locking, lease);
            locking.Parameters.Add(Bigint(roundId));
            if (await locking.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long number)
            {
                return new SunRongClose(false, null);
            }

            gn = number;
        }

        // Fresh statements: every bet the lock waited for has committed, and none can follow it. First what the jackpot sees.
        JackpotSight? sight = null;
        if (jackpot is not null)
        {
            await transaction.SaveAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
            try
            {
                sight = await SeeJackpotAsync(connection, transaction, roundId, jackpot, cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException refused)
            {
                await transaction.RollbackAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
                JackpotRefused(logger ?? NullLogger.Instance, roundId, "seen", refused);
                sight = null;
            }
        }

        var turn = new SunRongTurn(drawn, SunRongTurnSource.Wheel);
        if (configuration is not null && IdentityOptions.RegistrationClosed(configuration))
        {
            var levers = await LeversAtCloseAsync(connection, transaction, roundId, drawn, autoLose: sight is not { WillPop: true }, cancellationToken).ConfigureAwait(false);
            turn = levers.Turn;
            if (levers.Failed)
            {
                sight = null;
            }
        }

        JackpotPop? decided = null;
        if (jackpot is not null && sight is not null)
        {
            await transaction.SaveAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
            try
            {
                Spin? popped = null;
                decided = await JackpotStore.CloseRoundWithinAsync(
                    connection, transaction, GameId, roundId, gn, sight.WalletStake, sight.Wallets, forced: turn.Source == SunRongTurnSource.SetResult, jackpot,
                    gate =>
                    {
                        popped = Spin.Jackpot(Gems.Of(gate), LeverRandom);
                        return [gate, gate, gate];
                    },
                    cancellationToken).ConfigureAwait(false);
                if (decided is { Status: JackpotPopStatus.Popped })
                {
                    turn = new SunRongTurn(popped ?? throw new InvalidOperationException($"The jackpot ask {decided.Id} popped without a turn laid."), SunRongTurnSource.Jackpot);
                }
            }
            catch (Exception refused) when (refused is PostgresException or InvalidOperationException or ArgumentException)
            {
                // The close's own checks (shares that do not add up, a name both a guest and a wallet) or the database: no pop, and the
                // round still closes — a close that threw would be tried again for ever.
                await transaction.RollbackAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
                JackpotRefused(logger ?? NullLogger.Instance, roundId, "decided", refused);
                decided = null;
            }
        }

        await WriteTurnAsync(connection, transaction, lease, roundId, turn, schedule, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new SunRongClose(true, turn, decided);
    }

    /// <summary>
    /// What the jackpot sees of a closing round, after the close's lock: the wallets' stake (it adds to the pool), each wallet's stake on
    /// each colour with its display name (they share a pop on that colour beside the virtual table's names — version 2,
    /// docs/THIET-KE-HU.md §5), and whether the round's ask will pop: anyone, a name of the virtual table or a wallet, on its colour.
    /// </summary>
    private async Task<JackpotSight> SeeJackpotAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, JackpotClose jackpot, CancellationToken cancellationToken)
    {
        long walletStake;
        await using (var positions = new NpgsqlCommand(
            "SELECT coalesce(sum(p.stake), 0)::bigint FROM game.sunrong_round_player AS p WHERE p.round_id = $1", connection, transaction))
        {
            positions.Parameters.Add(Bigint(roundId));
            walletStake = (long)(await positions.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var wallets = new Dictionary<int, List<JackpotStake>>();
        await using (var bets = new NpgsqlCommand(
            """
            SELECT b.gate, b.player_id, pl.display_name, sum(b.amount)::bigint
              FROM game.sunrong_bet AS b
              JOIN identity.player AS pl ON pl.id = b.player_id
             WHERE b.round_id = $1
             GROUP BY b.gate, b.player_id, pl.display_name
             ORDER BY b.gate, b.player_id
            """,
            connection,
            transaction))
        {
            bets.Parameters.Add(Bigint(roundId));
            await using var reader = await bets.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var gate = (int)reader.GetInt16(0);
                if (!wallets.TryGetValue(gate, out var onGate))
                {
                    wallets[gate] = onGate = [];
                }

                onGate.Add(new JackpotStake(reader.GetInt64(1), reader.GetString(2), reader.GetInt64(3), Wallet: true));
            }
        }

        var ask = await JackpotStore.ReadAskedWithinAsync(connection, transaction, GameId, roundId, cancellationToken).ConfigureAwait(false);
        var willPop = ask is not null
            && (jackpot.NamesByGate.GetValueOrDefault(ask.Gate) is { Count: > 0 } || wallets.GetValueOrDefault(ask.Gate) is { Count: > 0 });
        return new JackpotSight(walletStake, wallets.ToDictionary(gate => gate.Key, gate => (IReadOnlyList<JackpotStake>)gate.Value), willPop);
    }

    private sealed record JackpotSight(long WalletStake, IReadOnlyDictionary<int, IReadOnlyList<JackpotStake>> Wallets, bool WillPop);

    /// <summary>
    /// The admin's levers in the close's transaction, while public sign-up is closed (docs/THIET-KE-SUN-RONG.md §9): the round's set
    /// result first — one of its colour's segments, drawn —, else auto-lose — the colour that keeps the house the most, and only with
    /// bets on the table; not when <paramref name="autoLose"/> is false, the round's jackpot ask about to pop —, else the wheel's own
    /// <paramref name="drawn"/>. Each writes what it did (game.sunrong_result_override, V232). A statement of theirs the database
    /// refuses rolls back to the savepoint: the wheel's own, an order left pending, and <c>Failed</c> — a brake that fails never forces a
    /// round (CLAUDE.md rule 16), and the jackpot decides nothing over levers it cannot see. The bets the close reads are all in: the
    /// lock it holds waited for every one.
    /// </summary>
    private async Task<(SunRongTurn Turn, bool Failed)> LeversAtCloseAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, Spin drawn, bool autoLose, CancellationToken cancellationToken)
    {
        await transaction.SaveAsync(ResultControlSavepoint, cancellationToken).ConfigureAwait(false);
        try
        {
            if (await ApplyPendingResultAsync(connection, transaction, roundId, drawn, cancellationToken).ConfigureAwait(false) is { } set)
            {
                return (new SunRongTurn(set, SunRongTurnSource.SetResult), false);
            }

            if (!autoLose)
            {
                return (new SunRongTurn(drawn, SunRongTurnSource.Wheel), false);
            }

            var bets = await ReadBetsAsync(new NpgsqlCommand(RoundBetsSql, connection, transaction), roundId, cancellationToken).ConfigureAwait(false);
            if (bets.Count == 0)
            {
                return (new SunRongTurn(drawn, SunRongTurnSource.Wheel), false);
            }

            int percent;
            await using (var control = new NpgsqlCommand(
                "SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = $1), 0)", connection, transaction))
            {
                control.Parameters.Add(Smallint(GameId));
                // coalesce(smallint, 0) comes back as int4 (the literal 0 is int4), so unbox it as int, not short.
                percent = (int)(await control.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
            }

            if (!AutoLose.Strikes(percent, LeverRandom.NextBelow(100)))
            {
                return (new SunRongTurn(drawn, SunRongTurnSource.Wheel), false);
            }

            var worst = AutoLose.Worst(bets, LeverRandom);
            await using (var record = new NpgsqlCommand(
                """
                INSERT INTO game.sunrong_result_override (game_id, round_id, kind, status, gem, from_gem, created_by, applied_at)
                VALUES ($1, $2, 2, 2, $3, $4, 'auto-lose', clock_timestamp())
                """,
                connection,
                transaction))
            {
                record.Parameters.Add(Smallint(GameId));
                record.Parameters.Add(Bigint(roundId));
                record.Parameters.Add(Smallint((short)worst.Gem));
                record.Parameters.Add(Smallint((short)drawn.Gem));
                await record.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            return (new SunRongTurn(worst, SunRongTurnSource.AutoLose), false);
        }
        catch (PostgresException refused)
        {
            await transaction.RollbackAsync(ResultControlSavepoint, cancellationToken).ConfigureAwait(false);
            LeversRefused(logger ?? NullLogger.Instance, roundId, refused.SqlState, refused);
            return (new SunRongTurn(drawn, SunRongTurnSource.Wheel), true);
        }
    }

    /// <summary>
    /// The admin's set result for round <paramref name="roundId"/> — an order names the round it was set in — taken inside the close's
    /// transaction: a segment of its colour, the order stamped applied with the colour the wheel had drawn. A pending order of any
    /// other round is cancelled with the reason: its round closed without it. Null when none waits for this round — or its row is
    /// locked by the admin clearing it right now (SKIP LOCKED: the close never waits on the admin; the next close cancels it) — or its
    /// stamp does not land.
    /// </summary>
    private async Task<Spin?> ApplyPendingResultAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, Spin drawn, CancellationToken cancellationToken)
    {
        await using (var stale = new NpgsqlCommand(
            """
            UPDATE game.sunrong_result_override AS o
               SET status = 3,
                   reason = 'Phiên #' || coalesce((SELECT r.gn FROM game.sunrong_round AS r WHERE r.id = o.round_id)::text, '?')
                            || ' đã chốt khi lệnh chưa áp — lệnh bị huỷ, không tác dụng.'
             WHERE o.id IN (SELECT s.id FROM game.sunrong_result_override AS s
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

        long orderId;
        Gem gem;
        await using (var pending = new NpgsqlCommand(
            "SELECT id, gem FROM game.sunrong_result_override WHERE game_id = $1 AND status = 1 AND round_id = $2 FOR UPDATE SKIP LOCKED",
            connection,
            transaction))
        {
            pending.Parameters.Add(Smallint(GameId));
            pending.Parameters.Add(Bigint(roundId));
            await using var row = await pending.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await row.ReadAsync(cancellationToken).ConfigureAwait(false) || !Gems.IsValid(row.GetInt16(1)))
            {
                return null;
            }

            orderId = row.GetInt64(0);
            gem = Gems.Of(row.GetInt16(1));
        }

        await using var mark = new NpgsqlCommand(
            "UPDATE game.sunrong_result_override SET status = 2, applied_at = clock_timestamp(), from_gem = $2 WHERE id = $1 AND status = 1",
            connection,
            transaction);
        mark.Parameters.Add(Bigint(orderId));
        mark.Parameters.Add(Smallint((short)drawn.Gem));
        return await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1 ? Spin.Forced(gem, LeverRandom) : null;
    }

    /// <summary>The close's statement: betting ends, the turn is written, the settlement and the end fixed — on one clock reading.</summary>
    private async Task WriteTurnAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, SunRongLease lease, long roundId, SunRongTurn turn, RoundSchedule schedule, CancellationToken cancellationToken)
    {
        // Offsets from the close: laid on the database's clock by the statement itself.
        var (settles, ends) = schedule.AfterClose(DateTimeOffset.UnixEpoch, turn.Spin.StopStyle, turn.Spin.PopsJackpot);
        await using var close = new NpgsqlCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.sunrong_round AS r
               SET status = {(short)SunRongRoundStatus.Closed}, closed_at = clock.at,
                   settles_at = clock.at + $5 * interval '1 millisecond', ends_at = clock.at + $6 * interval '1 millisecond',
                   segment = $7, gem = $8, stop_style = $9, gem1 = $10, gem2 = $11, gem3 = $12, jackpot = $13, source = $14
              FROM clock
             WHERE r.id = $4 AND r.status = {(short)SunRongRoundStatus.Open} AND r.closes_at <= clock.at
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
            """,
            connection,
            transaction);
        AddLease(close, lease);
        close.Parameters.Add(Bigint(roundId));
        close.Parameters.Add(Integer(Milliseconds(settles - DateTimeOffset.UnixEpoch)));
        close.Parameters.Add(Integer(Milliseconds(ends - DateTimeOffset.UnixEpoch)));
        close.Parameters.Add(Smallint((short)turn.Spin.Segment));
        close.Parameters.Add(Smallint((short)turn.Spin.Gem));
        close.Parameters.Add(Smallint((short)turn.Spin.StopStyle));
        close.Parameters.Add(Smallint((short)turn.Spin.Gems.First));
        close.Parameters.Add(Smallint((short)turn.Spin.Gems.Second));
        close.Parameters.Add(Smallint((short)turn.Spin.Gems.Third));
        close.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = turn.Spin.PopsJackpot });
        close.Parameters.Add(Smallint((short)turn.Source));
        if (await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Sun Rong round {roundId} was locked to close and did not close.");
        }
    }

    /// <summary>Freezes an open round to void it (1 -> 5) when the game stops with nobody to hand it to, while it is NOT YET due to close.</summary>
    public async Task<bool> FreezeForVoidAsync(SunRongLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.sunrong_round AS r
               SET status = {(short)SunRongRoundStatus.Voiding}, closed_at = clock.at
              FROM clock
             WHERE r.id = $4 AND r.status = {(short)SunRongRoundStatus.Open} AND r.closes_at > clock.at
               AND {HeldBy("r", "$1", "$2", "$3")}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Freezes an open round whose close was MISSED (1 -> 5): the lease was taken after the close time; refunded, never played late.
    /// A round that closed is never voided: its result is in its row, any driver settles it.
    /// </summary>
    public async Task<bool> FreezeMissedCloseAsync(SunRongLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.sunrong_round AS r
               SET status = {(short)SunRongRoundStatus.Voiding}, closed_at = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)SunRongRoundStatus.Open} AND {HeldBy("r", "$1", "$2", "$3", AbsentAtClose)}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Settles a closed round (2 -> 3) at its settlement time on the database's clock — when the client's wheel rests — in ONE ledger
    /// transaction: the escrow pays every bet on the stored colour its stake x the colour's odds, house_capital takes what is left or
    /// pays what is missing, and each player's result is written. The money is computed here from the frozen bets and the colour the
    /// row has held since its close (<see cref="RoundRules.Settle"/>), after checking that the escrow holds every stake. First, when
    /// the round popped the jackpot with real players on its colour, their shares are paid in their own transfer
    /// (<see cref="JackpotStore.PayWalletSharesAsync"/>, docs/THIET-KE-HU.md §6): the round settles only once they are, and the
    /// result frame reads their balances with them.
    /// </summary>
    public Task<bool> SettleAsync(SunRongLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: true, cancellationToken);

    /// <summary>Refunds every stake of a frozen round (5 -> 4) in ONE ledger transaction, with the same escrow check.</summary>
    public Task<bool> VoidAsync(SunRongLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: false, cancellationToken);

    private async Task<bool> PayOutAsync(SunRongLease lease, long roundId, bool settle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var (from, to) = settle ? (SunRongRoundStatus.Closed, SunRongRoundStatus.Settled) : (SunRongRoundStatus.Voiding, SunRongRoundStatus.Voided);
        var stampColumn = settle ? "settled_at" : "voided_at";

        // "Not yet" is answered by a look that locks nothing; the transition keeps the condition and decides.
        if (settle && await NotYetDueAsync(roundId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // The round's pop, if it popped with real players on its colour: their shares before the round's own money, so the result
        // frame reads their balances with them in. Its own key: whoever settles the round, whenever, it is paid once. Only a closed
        // round settles, and only a closed round can have popped.
        if (settle)
        {
            await JackpotStore.PayWalletSharesAsync(dataSource, ledger, GameId, roundId, cancellationToken).ConfigureAwait(false);
        }

        // Which accounts to lock, read before and outside the transaction - nothing more: the transaction reads again.
        var seen = await ReadPlayersOfRoundAsync(roundId, cancellationToken).ConfigureAwait(false);
        var transition = $"""
            UPDATE game.sunrong_round AS r
               SET status = {(short)to}, {stampColumn} = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)from} AND {HeldBy("r", "$1", "$2", "$3")}
               {(settle ? "AND r.settles_at <= clock_timestamp()" : string.Empty)}
            """;

        if (seen.Count == 0)
        {
            // Nobody bet: no money to move. The statement itself requires it, so a round with a position never ends here.
            await using var command = dataSource.CreateCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.sunrong_round_player AS p WHERE p.round_id = r.id)");
            AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, seen, cancellationToken).ConfigureAwait(false);
        if (mains.Count != seen.Count)
        {
            throw new InvalidOperationException(
                $"Sun Rong round {roundId}: players without a main account: {string.Join(", ", seen.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.SunRongRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = settle
            ? await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false)
            : (AccountId?)null;
        var toLock = mains.Values.Append(escrow).ToList();
        if (house is { } houseAccount)
        {
            toLock.Add(houseAccount);
        }

        var round = roundId.ToString(CultureInfo.InvariantCulture);
        var key = IdempotencyKey.From($"sr:{(settle ? "settle" : "void")}:{round}");
        var reference = new LedgerReference(LedgerReferenceKind.SunRongRound, roundId);
        var intent = $"sunrong round {round} {(settle ? "settle" : "void")}";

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

                        // The transition holds the round row and the round was frozen before it: no bet can write any more. THIS
                        // read is what the round ends with, and what is paid.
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
                            throw new SunRongEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked");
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
        SunRongRoundRecord round;
        await using (var command = context.CreateCommand($"{SelectRound} WHERE r.id = $1"))
        {
            command.Parameters.Add(Bigint(roundId));
            round = await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Sun Rong round {roundId} does not exist.");
        }

        // The colour the client was shown at the close, never another: what is paid is what was seen.
        var stop = round.Turn?.Gem ?? throw new InvalidOperationException($"Sun Rong round {roundId} settles without a turn.");
        var bets = await ReadBetsAsync(context.CreateCommand(RoundBetsSql), roundId, cancellationToken).ConfigureAwait(false);
        var outcome = RoundRules.Settle(bets, stop);

        // The bets and the positions are two records of one set of stakes: they agree player by player, or nothing is paid.
        if (outcome.Players.Count != positions.Count
            || outcome.Players.Any(player => !positions.TryGetValue(player.PlayerId, out var stake) || stake != player.Stake))
        {
            throw new SunRongEscrowMismatchException(roundId, "the bets and the positions do not hold the same stakes");
        }

        await using (var write = context.CreateCommand(
            """
            UPDATE game.sunrong_round_player AS p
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
                throw new InvalidOperationException($"Sun Rong round {roundId}: {written} results written for {outcome.Players.Count} players.");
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
            $"""
            SELECT EXISTS (SELECT 1
                             FROM game.sunrong_round AS r
                            WHERE r.id = $1 AND r.status = {(short)SunRongRoundStatus.Closed} AND r.settles_at > clock_timestamp())
            """);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets (additive: each request ADDS to its colours; one request, one ledger transaction)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// One request, ONE ledger transaction (docs/THIET-KE-SUN-RONG.md §6.1-6.2): the player's main account and the round's escrow
    /// locked, the round read FOR SHARE (a close waits for it, or it for the close), betting on the database's clock and under the
    /// round number the client sent, the login live; what the player already holds on each colour read under the lock;
    /// <see cref="BetAdmission"/> decides — taken whole or refused whole. Resend one whose outcome was not known as it is: its key
    /// (round, player, request id) and intent find what the first attempt did, whatever the round has become since (CLAUDE.md rule
    /// 10). The request is pinned to <see cref="SunRongBetRequest.RoundId"/>: a retry never moves to another round.
    /// </summary>
    public async Task<SunRongBetOutcome> PlaceBetAsync(SunRongBetRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!BetAdmission.IsWellFormed(request.Stakes))
        {
            throw new ArgumentException($"Request {request.RequestId} is not one BetAdmission takes the shape of: the host checks first.", nameof(request));
        }

        await EnsureOwnRoundAsync(request.RoundId, cancellationToken).ConfigureAwait(false);
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [request.PlayerId], cancellationToken).ConfigureAwait(false);
        if (!mains.TryGetValue(request.PlayerId, out var main))
        {
            throw new InvalidOperationException($"Player {request.PlayerId} has no main account.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.SunRongRoundEscrow, request.RoundId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var round = request.RoundId.ToString(CultureInfo.InvariantCulture);
        var player = request.PlayerId.ToString(CultureInfo.InvariantCulture);
        IReadOnlyDictionary<int, long> holding = Empty;
        long balanceAfter = 0;
        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"sr:bet:{round}:{player}:{request.RequestId:N}"),
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.SunRongRound, request.RoundId),
                    Intent(request),
                    [main, escrow],
                    async (context, balances, ct) =>
                    {
                        // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                        holding = Empty;
                        bool open;
                        long minimum;
                        long maximum;
                        await using (var lookup = context.CreateCommand(
                            $"""
                            SELECT r.status = {(short)SunRongRoundStatus.Open} AND r.gn = $2, r.min_stake, r.max_stake
                              FROM game.sunrong_round AS r
                             WHERE r.id = $1
                               FOR SHARE
                            """))
                        {
                            lookup.Parameters.Add(Bigint(request.RoundId));
                            lookup.Parameters.Add(Bigint(request.RoundNumber));
                            await using var reader = await lookup.ExecuteReaderAsync(ct).ConfigureAwait(false);
                            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                            {
                                throw new InvalidOperationException($"Sun Rong round {request.RoundId} does not exist.");
                            }

                            open = reader.GetBoolean(0);
                            minimum = reader.GetInt64(1);
                            maximum = reader.GetInt64(2);
                        }

                        // The clock is read in a statement of its own, once the row is held: a time read in the locking statement may
                        // be one from before it waited (docs/THIET-KE-SUN-RONG.md §6.1).
                        if (open)
                        {
                            await using var clock = context.CreateCommand("SELECT clock_timestamp() < r.closes_at FROM game.sunrong_round AS r WHERE r.id = $1");
                            clock.Parameters.Add(Bigint(request.RoundId));
                            open = await clock.ExecuteScalarAsync(ct).ConfigureAwait(false) is true;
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
                            if (open && await login.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                            {
                                throw new BetRefusedException(BetRefusal.SessionEnded);
                            }
                        }

                        // What the player holds on each colour: read under the lock of its main account, which every bet of
                        // theirs takes first — no other request of theirs is between this read and this write.
                        var held = await ReadHoldingAsync(context.CreateCommand(PlayerStakesSql), request.RoundId, request.PlayerId, ct).ConfigureAwait(false);
                        holding = held;
                        var limits = new GateLimits([.. Enumerable.Repeat(maximum, Gems.Count)]);
                        if (BetAdmission.Decide(request.Stakes, open, minimum, limits, gem => held.GetValueOrDefault((int)gem), balances[main]) is { } refusal)
                        {
                            throw new BetRefusedException(refusal);
                        }

                        var cost = request.Stakes.Sum(stake => stake.Amount);
                        await WriteBetAsync(context, request, cost, ct).ConfigureAwait(false);
                        var after = new Dictionary<int, long>(held);
                        foreach (var stake in request.Stakes)
                        {
                            after[(int)stake.Gem] = after.GetValueOrDefault((int)stake.Gem) + stake.Amount;
                        }

                        holding = after;
                        balanceAfter = balances[main] - cost;
                        return [new Posting(main, -cost), new Posting(escrow, cost)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            return result.Status == PostingStatus.Applied
                ? new SunRongBetOutcome(null, false, holding, balanceAfter)
                : new SunRongBetOutcome(null, AlreadyTaken: true, await ReadPlayerStakesAsync(request.RoundId, request.PlayerId, cancellationToken).ConfigureAwait(false), null);
        }
        catch (BetRefusedException refused)
        {
            return new SunRongBetOutcome(refused.Refusal, false, holding, null);
        }
    }

    /// <summary>
    /// A store takes bets for its own game's rounds only: read before anything else, so a round of another game gains nothing from
    /// the attempt — not even its escrow account. A round's game never changes (V230's trigger).
    /// </summary>
    private async Task EnsureOwnRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT r.game_id FROM game.sunrong_round AS r WHERE r.id = $1", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        var game = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as short?
            ?? throw new InvalidOperationException($"Sun Rong round {roundId} does not exist.");
        if (game != GameId)
        {
            throw new InvalidOperationException($"Sun Rong round {roundId} is game {game}'s: the store of game {GameId} takes no bet for it.");
        }
    }

    /// <summary>What a request adds: a bet row per colour, its total to the player's position, each colour's to its total.</summary>
    private static async Task WriteBetAsync(LedgerTransactionContext context, SunRongBetRequest request, long cost, CancellationToken cancellationToken)
    {
        await using (var position = context.CreateCommand(
            """
            INSERT INTO game.sunrong_round_player AS p (round_id, player_id, stake)
            VALUES ($1, $2, $3)
            ON CONFLICT (round_id, player_id) DO UPDATE SET stake = p.stake + EXCLUDED.stake
            """))
        {
            position.Parameters.Add(Bigint(request.RoundId));
            position.Parameters.Add(Bigint(request.PlayerId));
            position.Parameters.Add(Bigint(cost));
            if (await position.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Sun Rong round {request.RoundId}: the position of player {request.PlayerId} was not written.");
            }
        }

        var gates = request.Stakes.Select(stake => (short)stake.Gem).ToList();
        var amounts = request.Stakes.Select(stake => stake.Amount).ToList();
        await using (var totals = context.CreateCommand(
            """
            INSERT INTO game.sunrong_round_gate AS g (round_id, gate, stake)
            SELECT $1, v.gate, v.stake FROM unnest($2::smallint[], $3::bigint[]) AS v(gate, stake)
            ON CONFLICT (round_id, gate) DO UPDATE SET stake = g.stake + EXCLUDED.stake
            """))
        {
            totals.Parameters.Add(Bigint(request.RoundId));
            totals.Parameters.Add(Smallints(gates));
            totals.Parameters.Add(Bigints(amounts));
            await totals.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // 🔴 The deadline held and the bet stamped by ONE reading of the database's clock, in the statement that writes it, under every
        // lock the request holds (review round 2, finding 2): placed_at is the instant that admitted the bet, so the reconciler holds
        // every bet to the deadline with it. Past the deadline by now, nothing is written: the request is refused whole.
        await using var bets = context.CreateCommand(
            """
            INSERT INTO game.sunrong_bet (request_id, round_id, player_id, login_id, gate, amount, placed_at)
            SELECT $1, $2, $3, $4, v.gate, v.amount, clock.at
              FROM (SELECT clock_timestamp() AS at) AS clock
              JOIN game.sunrong_round AS r ON r.id = $2 AND clock.at < r.closes_at
             CROSS JOIN unnest($5::smallint[], $6::bigint[]) WITH ORDINALITY AS v(gate, amount, arrival)
             ORDER BY v.arrival
            """);
        bets.Parameters.Add(Uuid(request.RequestId));
        bets.Parameters.Add(Bigint(request.RoundId));
        bets.Parameters.Add(Bigint(request.PlayerId));
        bets.Parameters.Add(Bigint(request.LoginId));
        bets.Parameters.Add(Smallints(gates));
        bets.Parameters.Add(Bigints(amounts));
        var written = await bets.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (written == 0)
        {
            throw new BetRefusedException(BetRefusal.BettingClosed);
        }

        if (written != request.Stakes.Count)
        {
            throw new InvalidOperationException($"Sun Rong round {request.RoundId}: the bets of request {request.RequestId} were not all written.");
        }
    }

    /// <summary>What the request writes, all of it — the key is refused for any other content.</summary>
    private static string Intent(SunRongBetRequest request)
    {
        var text = new StringBuilder("sunrong bets round ").Append(request.RoundId.ToString(CultureInfo.InvariantCulture))
            .Append(CultureInfo.InvariantCulture, $" #{request.RoundNumber} player {request.PlayerId} login {request.LoginId} request {request.RequestId:N}");
        foreach (var stake in request.Stakes)
        {
            text.Append(CultureInfo.InvariantCulture, $" {(int)stake.Gem}={stake.Amount}");
        }

        return text.ToString();
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reads
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>What one player holds in a round, colour by colour (by code).</summary>
    public async Task<IReadOnlyDictionary<int, long>> ReadPlayerStakesAsync(long roundId, long playerId, CancellationToken cancellationToken) =>
        await ReadHoldingAsync(dataSource.CreateCommand(PlayerStakesSql), roundId, playerId, cancellationToken).ConfigureAwait(false);

    /// <summary>The money on the table: each colour's real stake and how many bet it, and how many bet the round.</summary>
    public async Task<SunRongTableMoney> ReadTableMoneyAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT g.gate, g.stake,
                   (SELECT count(DISTINCT b.player_id) FROM game.sunrong_bet AS b WHERE b.round_id = $1 AND b.gate = g.gate),
                   (SELECT count(*) FROM game.sunrong_round_player AS p WHERE p.round_id = $1)
              FROM (SELECT 1) AS one
              LEFT JOIN game.sunrong_round_gate AS g ON g.round_id = $1
             ORDER BY g.gate
            """);
        command.Parameters.Add(Bigint(roundId));
        var gates = new List<SunRongGateTotal>(Gems.Count);
        long bettors = 0;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bettors = reader.GetInt64(3);
            if (!reader.IsDBNull(0))
            {
                gates.Add(new SunRongGateTotal(reader.GetInt16(0), reader.GetInt64(1), reader.GetInt64(2)));
            }
        }

        return new SunRongTableMoney(gates, bettors);
    }

    /// <summary>Every player's position in a round: what it staked, and what the settlement gave back (null until it settled).</summary>
    public async Task<IReadOnlyList<SunRongPosition>> ReadPositionsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT p.player_id, p.stake, p.returned FROM game.sunrong_round_player AS p WHERE p.round_id = $1 ORDER BY p.player_id");
        command.Parameters.Add(Bigint(roundId));
        var positions = new List<SunRongPosition>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            positions.Add(new SunRongPosition(reader.GetInt64(0), reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetInt64(2)));
        }

        return positions;
    }

    public Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken) =>
        ReadBetsAsync(dataSource.CreateCommand(RoundBetsSql), roundId, cancellationToken);

    private const string RoundBetsSql = "SELECT b.id, b.player_id, b.gate, b.amount FROM game.sunrong_bet AS b WHERE b.round_id = $1 ORDER BY b.id";

    private static async Task<IReadOnlyList<PlacedBet>> ReadBetsAsync(NpgsqlCommand command, long roundId, CancellationToken cancellationToken)
    {
        await using (command)
        {
            command.Parameters.Add(Bigint(roundId));
            var bets = new List<PlacedBet>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bets.Add(new PlacedBet(reader.GetInt64(0), reader.GetInt64(1), Gems.Of(reader.GetInt16(2)), reader.GetInt64(3)));
            }

            return bets;
        }
    }

    private const string PlayerStakesSql =
        """
        SELECT b.gate, sum(b.amount)::bigint
          FROM game.sunrong_bet AS b
         WHERE b.round_id = $1 AND b.player_id = $2
         GROUP BY b.gate
         ORDER BY b.gate
        """;

    private static async Task<Dictionary<int, long>> ReadHoldingAsync(NpgsqlCommand command, long roundId, long playerId, CancellationToken cancellationToken)
    {
        await using (command)
        {
            command.Parameters.Add(Bigint(roundId));
            command.Parameters.Add(Bigint(playerId));
            var held = new Dictionary<int, long>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                held[reader.GetInt16(0)] = reader.GetInt64(1);
            }

            return held;
        }
    }

    private async Task<List<long>> ReadPlayersOfRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT p.player_id FROM game.sunrong_round_player AS p WHERE p.round_id = $1");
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
        await using var command = context.CreateCommand("SELECT p.player_id, p.stake FROM game.sunrong_round_player AS p WHERE p.round_id = $1");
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
        r.id, r.gn, r.status, r.min_stake, r.max_stake, r.opens_at, r.closes_at, r.settles_at, r.ends_at,
        r.closed_at, r.settled_at, r.voided_at, r.segment, r.stop_style, r.gem1, r.gem2, r.gem3, r.source
        """;

    private const string SelectRound = $"SELECT {RoundColumns} FROM game.sunrong_round AS r";

    internal const int RoundColumnCount = 18;

    private static async Task<SunRongRoundRecord?> ReadRoundAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRound(reader) : null;
    }

    /// <summary>A round from <see cref="RoundColumns"/>, read from ordinal 0.</summary>
    internal static SunRongRoundRecord ReadRound(NpgsqlDataReader reader)
    {
        DateTimeOffset At(int ordinal) => reader.GetFieldValue<DateTimeOffset>(ordinal);
        DateTimeOffset? MaybeAt(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

        // The colour is the segment's (V230's CHECK): read back from the wheel, never stored twice in memory.
        var turn = reader.IsDBNull(12)
            ? null
            : new SunRongTurn(
                new Spin(
                    reader.GetInt16(12),
                    reader.GetInt16(13),
                    new JackpotGems(Gems.Of(reader.GetInt16(14)), Gems.Of(reader.GetInt16(15)), Gems.Of(reader.GetInt16(16)))),
                (SunRongTurnSource)reader.GetInt16(17));
        return new SunRongRoundRecord(
            reader.GetInt64(0),
            reader.GetInt64(1),
            (SunRongRoundStatus)reader.GetInt16(2),
            reader.GetInt64(3),
            reader.GetInt64(4),
            new RoundTimes(At(5), At(6), At(7), At(8)),
            MaybeAt(9),
            MaybeAt(10),
            MaybeAt(11),
            turn);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The fence and parameters (as RongHoRoundStore's, for game.sunrong_round)
    // ---------------------------------------------------------------------------------------------------------------------

    private static string HeldBy(string? round, string holder, string epoch, string game, string? and = null) => $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {(round is null ? game : $"{round}.game_id")} AND held.game_id = {game}
                   AND held.holder_id = {holder} AND held.epoch = {epoch} AND held.expires_at > clock_timestamp(){(and is null ? "" : $" AND {and}")})
        """;

    private const string PresentAtClose = "held.acquired_at <= r.closes_at";

    private const string AbsentAtClose = "held.acquired_at > r.closes_at";

    private const string NoCloseOverdue =
        "NOT EXISTS (SELECT 1 FROM game.sunrong_round AS due WHERE due.game_id = l.game_id AND due.status = 1 AND due.closes_at < clock.at)";

    private const string OwnLeaseRow = "l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2";

    private const string LeaseRow = $"{OwnLeaseRow} AND l.expires_at > clock_timestamp()";

    private static readonly IReadOnlyDictionary<int, long> Empty = new Dictionary<int, long>();

    private void AddLease(NpgsqlCommand command, SunRongLease lease)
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
    private sealed class TransitionRefusedException() : Exception("The sunrong round transition did not apply.");

    /// <summary>The frozen round names a player the settlement or void did not lock: everything rolls back.</summary>
    private sealed class LockListOutdatedException() : Exception("The sunrong round changed after its accounts to lock were read.");

    /// <summary>The request was refused: the work rolls back, the ledger applies nothing.</summary>
    private sealed class BetRefusedException(BetRefusal refusal) : Exception($"The bet was refused: {refusal}.")
    {
        public BetRefusal Refusal { get; } = refusal;
    }
}
