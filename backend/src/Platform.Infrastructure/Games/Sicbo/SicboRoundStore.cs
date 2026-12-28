using System.Data;
using System.Globalization;
using System.Text;
using Games.Sicbo;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Sicbo;

/// <summary>
/// Sicbo's rounds in the database — the round IS its row (docs/THIET-KE-SICBO.md §4.3–4.6), on the pattern of Tài Xỉu's
/// store: every transition is an UPDATE conditional on the status it leaves, checked to touch one row (CLAUDE.md rule 18),
/// fenced by the lease epoch the driver holds; transitions that move money do it in the same ledger transaction
/// (<see cref="PostgresLedger.PostWithinLockedAsync"/>). A transition that does not apply returns false and changes nothing:
/// the caller reads the round again and decides from what it finds.
/// </summary>
/// <remarks>
/// Unlike Tài Xỉu, the result is in the row from the OPEN (the MD5 shown before the bets commits to it, V014's CHECK), and
/// the money is computed at the settlement from the frozen bets with <see cref="RoundRules.Settle"/> — the client is told
/// nothing about money before it (the result frames carry dice and gates only). Times that decide a round are the
/// database's (<c>clock_timestamp()</c>).
/// </remarks>
/// <param name="configuration">
/// Whether public sign-up is closed (<see cref="IdentityOptions.RegistrationClosed"/>): only then do the admin's levers run at
/// a close (docs/TINH-NANG-CHO-PHEP.md). Without one (tests of the plain game), every close is the plain one.
/// </param>
/// <param name="gameId">
/// The version this store keeps the rounds of (<see cref="SicboVariants"/>): every statement names it, so two versions of the
/// family never read or move one another's rounds (CLAUDE.md §2, a game's family and its versions).
/// </param>
/// <param name="richGateDraws">
/// Where the close draws Tụ Phú Quý from (<see cref="GateBonusDraw.Draw"/>). Left out — always, outside tests — the
/// operating system's cryptographic generator, as money demands (CLAUDE.md rule 15). A test gives a scripted source to
/// settle an exact raised rate; it draws nothing else, so the levers keep their own source whatever is passed here.
/// </param>
public sealed class SicboRoundStore(
    NpgsqlDataSource dataSource,
    PostgresLedger ledger,
    TimeProvider time,
    short gameId,
    IConfiguration? configuration = null,
    IRandomSource? richGateDraws = null) : ISicboRoundStore
{
    /// <summary>The canonical game id of this store's version, and the game's row in game.lease and game.game_switch.</summary>
    public short GameId { get; } = SicboVariants.Find(gameId) is not null
        ? gameId
        : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Sicbo has this game id.");

    /// <summary>The roll of the auto-lose dial and its ties: money is decided, so the operating system's generator (CLAUDE.md rule 15).</summary>
    private static readonly CryptoRandomSource LeverRandom = new();

    /// <summary>Where Tụ Phú Quý is drawn from: the same generator, unless a test scripted one (<c>richGateDraws</c>).</summary>
    private readonly IRandomSource richGateRandom = richGateDraws ?? LeverRandom;

    /// <summary>What a close rolls back to when a lever's statement or order is refused: the round closes on what it drew.</summary>
    private const string LeverSavepoint = "levers";

    /// <summary>
    /// What a steered close writes besides the status: the laid result ($5..$9), what the round held kept as drawn_* (the right
    /// side of a SET reads the row as it was), and the settle and end times from the reveal ($10, $11) — a bonus shows longer.
    /// </summary>
    private const string LaySteeredResult =
        """
        , die1 = $5, die2 = $6, die3 = $7, bonus_gate = $8, bonus_multiplier = $9, steered = true,
          drawn_die1 = r.die1, drawn_die2 = r.die2, drawn_die3 = r.die3,
          drawn_bonus_gate = r.bonus_gate, drawn_bonus_multiplier = r.bonus_multiplier,
          settles_at = r.reveals_at + $10 * interval '1 millisecond', ends_at = r.reveals_at + $11 * interval '1 millisecond'
        """;

    /// <summary>The lease's statements and the driver's reads: one row by its key, bounded as Tài Xỉu's are (two seconds).</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease (as TaiXiuRoundStore's, for game 407 and its own rounds)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes the lease when it is free — expired, offered by a draining holder while no open round is past its close, or
    /// held by this same host — and bumps the epoch. Asked again by the holder id the row still names, it keeps the stamp
    /// of its first acquisition (TaiXiuRoundStore.TryAcquireLeaseAsync explains why). Null when another host holds it.
    /// </summary>
    public async Task<SicboLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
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
            ? new SicboLease(host, holderId, epoch)
            : null;
    }

    /// <summary>Extends a lease the row still gives this holder under this epoch, expired or not; false once it was taken.</summary>
    public async Task<bool> RenewLeaseAsync(SicboLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.lease AS l
               SET expires_at = clock_timestamp() + $4 * interval '1 millisecond'
             WHERE {OwnLeaseRow}
            """,
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>A draining holder offers its lease; false when it is no longer held.</summary>
    public async Task<bool> OfferLeaseAsync(SicboLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand($"UPDATE game.lease AS l SET offered = true WHERE {LeaseRow}", QuickStatement);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading rounds
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The newest round of the game, whatever its status; null before the first.</summary>
    public async Task<SicboRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.game_id = $1 ORDER BY r.gn DESC LIMIT 1", QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The newest round with the database's clock, in one statement (the clock is a row of its own, for the time before the first round).</summary>
    public async Task<SicboRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken)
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
        return new SicboRoundSeen(reader.IsDBNull(0) ? null : ReadRound(reader), reader.GetFieldValue<DateTimeOffset>(RoundColumnCount));
    }

    public async Task<SicboRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.id = $1");
        command.Parameters.Add(Bigint(roundId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The lease's row and the newest round, with the clock they were read at — ONE statement.</summary>
    public async Task<SicboStanding> ReadStandingAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {RoundColumns},
                   l.holder_host, l.holder_id, l.epoch, l.acquired_at, l.expires_at, l.offered, clock_timestamp()
              FROM game.lease AS l
              LEFT JOIN LATERAL (SELECT newest.* FROM game.sicbo_round AS newest
                                  WHERE newest.game_id = l.game_id ORDER BY newest.gn DESC LIMIT 1) AS r ON true
             WHERE l.game_id = $1
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Game {GameId} has no lease row: V014 inserts it.");
        }

        const int Lease = RoundColumnCount;
        var holder = reader.IsDBNull(Lease) ? null : new SicboLease(reader.GetString(Lease), reader.GetGuid(Lease + 1), reader.GetInt64(Lease + 2));
        return new SicboStanding(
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
    /// Opens the next round WITH its result: game number one above the last, the schedule from the database's clock, the
    /// draw and the MD5 of it (V014's CHECK holds them together). Null when it cannot: the lease is not held, the switch is
    /// closed, the newest round is still live, or it was settled and its end has not come on the database's clock (the
    /// caller comes back). No escrow account is opened here: the first bet batch opens it (as Tài Xỉu's store does).
    /// </summary>
    public async Task<SicboRoundRecord?> OpenAsync(SicboLease lease, RoundSchedule schedule, long minimumStake, RoundDraw draw, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumStake, 1);

        // Offsets from the open: the schedule is laid on the database's clock by the statement itself.
        var times = schedule.TimesFrom(DateTimeOffset.UnixEpoch, draw.Bonus is not null);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        await using (var insert = new NpgsqlCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            INSERT INTO game.sicbo_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                          die1, die2, die3, bonus_gate, bonus_multiplier, result_key, md5, key_r)
            SELECT $4, coalesce((SELECT max(p.gn) FROM game.sicbo_round AS p WHERE p.game_id = $4), 0) + 1, $5,
                   clock.at, clock.at + $6 * interval '1 millisecond', clock.at + $7 * interval '1 millisecond',
                   clock.at + $8 * interval '1 millisecond', clock.at + $9 * interval '1 millisecond',
                   clock.at + $10 * interval '1 millisecond',
                   $11, $12, $13, $14, $15, $16, $17, $18
              FROM clock
             WHERE {HeldBy(null, "$1", "$2", "$3")}
               AND {GameSwitchStore.IsOpen("$4")}
               AND NOT EXISTS (SELECT 1
                                 FROM (SELECT p.status, p.ends_at
                                         FROM game.sicbo_round AS p
                                        WHERE p.game_id = $4
                                        ORDER BY p.gn DESC
                                        LIMIT 1) AS last
                                WHERE last.status IN ({(short)SicboRoundStatus.Open}, {(short)SicboRoundStatus.Closed}, {(short)SicboRoundStatus.Voiding})
                                   OR (last.status = {(short)SicboRoundStatus.Settled} AND clock.at < last.ends_at))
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
            insert.Parameters.Add(Smallint((short)draw.Dice.First));
            insert.Parameters.Add(Smallint((short)draw.Dice.Second));
            insert.Parameters.Add(Smallint((short)draw.Dice.Third));
            insert.Parameters.Add(NullableSmallint(draw.Bonus is { } gate ? (short)gate.GateId : null));
            insert.Parameters.Add(NullableSmallint(draw.Bonus is { } multiplier ? (short)multiplier.Multiplier : null));
            insert.Parameters.Add(Text(draw.Key));
            insert.Parameters.Add(Text(draw.Md5));
            insert.Parameters.Add(Text(draw.KeyR));
            if (await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long id)
            {
                return null;
            }

            roundId = id;
        }

        SicboRoundRecord opened;
        await using (var read = new NpgsqlCommand($"{SelectRound} WHERE r.id = $1", connection, transaction))
        {
            read.Parameters.Add(Bigint(roundId));
            opened = await ReadRoundAsync(read, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Sicbo round {roundId} is not in the transaction that inserted it.");
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return opened;
    }

    /// <summary>The close (<see cref="CloseAsync(SicboLease, long, RoundSchedule, CancellationToken)"/>) of a round opened on <see cref="RoundSchedule.Measured"/>: whether it closed.</summary>
    public async Task<bool> CloseAsync(SicboLease lease, long roundId, CancellationToken cancellationToken) =>
        (await CloseAsync(lease, roundId, RoundSchedule.Measured, cancellationToken).ConfigureAwait(false)).Closed;

    /// <summary>
    /// Closes betting (1 → 2) — no money moves. Without a configuration (tests), or while public sign-up is open, it is the plain
    /// close: one conditional UPDATE, the result drawn at the open stands. While sign-up is closed (the lab,
    /// docs/TINH-NANG-CHO-PHEP.md) the round is locked FOR UPDATE — which waits for every bet batch in flight (they hold the row
    /// FOR SHARE) and none can follow — and the admin's levers run in this very close, before anyone is shown a die
    /// (docs/THIET-KE-SICBO-ADMIN.md §3.3; <see cref="CloseLevers.Decide"/>): the set result for this round first
    /// (game.sicbo_result_override, taken FOR UPDATE SKIP LOCKED and stamped applied — one set for another round is cancelled
    /// with the reason), else auto-lose (game.result_control, only with bets on the table). A steered round is laid with its
    /// new result, what it was drawn with kept in drawn_* (its MD5 still opens with them, V300), and the settle and end times
    /// its bonus needs. A lever's statement the database refuses — reading the levers, laying the steered result or stamping the
    /// set result applied — or a set result the game's rules refuse, rolls back to the savepoint and the round closes on what it
    /// drew (a failing brake fails closed, CLAUDE.md rule 16); the set result stays pending and the next close cancels it. Not closed when the round is not open, not yet due on the database's clock, the
    /// lease is not held — or was taken only AFTER the close time: no driver was there, and the round is refunded
    /// (<see cref="FreezeMissedCloseAsync"/>, the owner's E7 as for Tài Xỉu).
    /// </summary>
    /// <param name="schedule">What the result phase and the finish last: the times a steered round is laid with.</param>
    public async Task<SicboClose> CloseAsync(SicboLease lease, long roundId, RoundSchedule schedule, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(schedule);
        var richGates = SicboVariants.Of(GameId).RichGates;
        if (configuration is null || !IdentityOptions.RegistrationClosed(configuration))
        {
            // The plain close is one statement — unless the version raises gates, which must be drawn and written in the
            // transaction that moves the round, so a round is never closed with no gates it will later be told it had.
            await using var plainConnection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var plainTransaction =
                await plainConnection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
            await using var plain = new NpgsqlCommand(
                $"""
                UPDATE game.sicbo_round AS r
                   SET status = {(short)SicboRoundStatus.Closed}, closed_at = clock_timestamp()
                 WHERE r.id = $4 AND r.status = {(short)SicboRoundStatus.Open} AND r.closes_at <= clock_timestamp()
                   AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
                """,
                plainConnection,
                plainTransaction);
            AddLease(plain, lease);
            plain.Parameters.Add(Bigint(roundId));
            if (await plain.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return new SicboClose(false, null);
            }

            var plainRaised = GateBonusDraw.Draw(richGates, richGateRandom);
            await WriteRichGatesAsync(plainConnection, plainTransaction, roundId, plainRaised, cancellationToken).ConfigureAwait(false);
            await plainTransaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new SicboClose(true, null, null, plainRaised);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        SicboRoundRecord round;
        await using (var locking = new NpgsqlCommand(
            $"""
            {SelectRound}
             WHERE r.id = $4 AND r.status = {(short)SicboRoundStatus.Open} AND r.closes_at <= clock_timestamp()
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
                return new SicboClose(false, null);
            }

            round = locked;
        }

        // Fresh statements: every batch the lock waited for has committed, and none can follow it.
        CloseDecision? decision = null;
        long? appliedOverride = null;
        string? fault = null;
        await transaction.SaveAsync(LeverSavepoint, cancellationToken).ConfigureAwait(false);
        try
        {
            var (overrideId, order) = await TakeSetResultAsync(connection, transaction, roundId, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<PlacedBet> bets = [];
            var percent = 0;
            if (order is null)
            {
                bets = await ReadLockedBetsAsync(connection, transaction, roundId, cancellationToken).ConfigureAwait(false);
                if (bets.Count > 0)
                {
                    await using var control = new NpgsqlCommand(
                        "SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = $1), 0)", connection, transaction);
                    control.Parameters.Add(Smallint(GameId));
                    // coalesce(smallint, 0) comes back as int4 (the literal 0 is int4), so unbox it as int, not short.
                    percent = (int)(await control.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
                }
            }

            decision = CloseLevers.Decide(round.Draw.Dice, round.Draw.Bonus, order, percent, bets, LeverRandom);
            appliedOverride = order is null ? null : overrideId;
        }
        catch (Exception refused) when (refused is PostgresException or ArgumentException)
        {
            await transaction.RollbackAsync(LeverSavepoint, cancellationToken).ConfigureAwait(false);
            (decision, appliedOverride, fault) = (null, null, $"{refused.GetType().Name}: {refused.Message}");
        }

        var steered = decision is { Steered: true } laid ? laid : null;
        try
        {
            await CloseRowAsync(connection, transaction, lease, roundId, steered, schedule, cancellationToken).ConfigureAwait(false);
            if (appliedOverride is { } applied)
            {
                await using var mark = new NpgsqlCommand(
                    "UPDATE game.sicbo_result_override SET status = 2, applied_round_id = $2, applied_at = clock_timestamp() WHERE id = $1 AND status = 1",
                    connection,
                    transaction);
                mark.Parameters.Add(Bigint(applied));
                mark.Parameters.Add(Bigint(roundId));
                if (await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
                {
                    throw new InvalidOperationException($"Sicbo round {roundId}: the set result {applied} it laid is no longer pending.");
                }
            }
        }
        catch (PostgresException refused) when (steered is not null || appliedOverride is not null)
        {
            // A lever is never in the way of the close (the review of 2026-11-06): what the database refused of what the levers
            // decided rolls back to the savepoint, and the round closes on what it drew.
            await transaction.RollbackAsync(LeverSavepoint, cancellationToken).ConfigureAwait(false);
            (decision, appliedOverride, fault) = (null, null, $"{refused.GetType().Name}: {refused.Message}");
            await CloseRowAsync(connection, transaction, lease, roundId, null, schedule, cancellationToken).ConfigureAwait(false);
        }

        // Drawn here and nowhere else, after the row is closed for good: the draw never sees a die (GateBonusDraw.Draw takes
        // no Dice), so neither a steered result nor auto-lose can choose which gates rise. Outside the savepoint, because a
        // lever rolling back must not take the round's gates with it.
        var raised = GateBonusDraw.Draw(richGates, richGateRandom);
        await WriteRichGatesAsync(connection, transaction, roundId, raised, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new SicboClose(true, decision, fault, raised);
    }

    /// <summary>
    /// Writes the gates Tụ Phú Quý raised, in the close's own transaction and only there: the table's trigger refuses a row
    /// whose round is not being closed, and the runtime role may insert but never update or delete (V1009). Nothing to do for
    /// a version that raises none.
    /// </summary>
    private static async Task WriteRichGatesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long roundId,
        IReadOnlyList<RaisedGate> raised,
        CancellationToken cancellationToken)
    {
        if (raised.Count == 0)
        {
            return;
        }

        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO game.sicbo_round_rich_gate (round_id, gate, normal_payout, payout, badge)
            SELECT $1, v.gate, v.normal_payout, v.payout, v.badge
              FROM unnest($2::smallint[], $3::smallint[], $4::smallint[], $5::smallint[]) AS v(gate, normal_payout, payout, badge)
            """,
            connection,
            transaction);
        insert.Parameters.Add(Bigint(roundId));
        insert.Parameters.Add(Smallints(raised.Select(gate => (short)gate.GateId)));
        insert.Parameters.Add(Smallints(raised.Select(gate => (short)gate.NormalPayout)));
        insert.Parameters.Add(Smallints(raised.Select(gate => (short)gate.Payout)));
        insert.Parameters.Add(Smallints(raised.Select(gate => (short)gate.Badge)));
        if (await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != raised.Count)
        {
            throw new InvalidOperationException($"Sicbo round {roundId}: {raised.Count} rich gates were drawn and not all were written.");
        }
    }

    /// <summary>
    /// The gates Tụ Phú Quý raised in round <paramref name="roundId"/>, ascending by gate — what the close wrote, which is what
    /// the settlement pays and what the frames tell. Empty for a round of a version that raises none, and for one closed before
    /// any rose. Read, never redrawn: a host that restarts mid-round settles the gates the round already has.
    /// </summary>
    public async Task<IReadOnlyList<RaisedGate>> ReadRichGatesAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var read = dataSource.CreateCommand(
            """
            SELECT gate, normal_payout, payout, badge
              FROM game.sicbo_round_rich_gate
             WHERE round_id = $1
             ORDER BY gate
            """);
        read.Parameters.Add(Bigint(roundId));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var raised = new List<RaisedGate>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            raised.Add(new RaisedGate(
                reader.GetInt16(0),
                reader.GetInt16(1),
                reader.GetInt16(2),
                (GateBonusBadge)reader.GetInt16(3)));
        }

        return raised;
    }

    /// <summary>The close's UPDATE (1 → 2), laying <paramref name="steered"/> when given; it must touch the round the close locked.</summary>
    private async Task CloseRowAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, SicboLease lease, long roundId, CloseDecision? steered, RoundSchedule schedule, CancellationToken cancellationToken)
    {
        await using var close = new NpgsqlCommand(
            $"""
            UPDATE game.sicbo_round AS r
               SET status = {(short)SicboRoundStatus.Closed}, closed_at = clock_timestamp(){(steered is null ? string.Empty : LaySteeredResult)}
             WHERE r.id = $4 AND r.status = {(short)SicboRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
            """,
            connection,
            transaction);
        AddLease(close, lease);
        close.Parameters.Add(Bigint(roundId));
        if (steered is not null)
        {
            var reveal = steered.Bonus is null ? schedule.Reveal : schedule.RevealWithBonus;
            close.Parameters.Add(Smallint((short)steered.Dice.First));
            close.Parameters.Add(Smallint((short)steered.Dice.Second));
            close.Parameters.Add(Smallint((short)steered.Dice.Third));
            close.Parameters.Add(NullableSmallint(steered.Bonus is { } gate ? (short)gate.GateId : null));
            close.Parameters.Add(NullableSmallint(steered.Bonus is { } multiplier ? (short)multiplier.Multiplier : null));
            close.Parameters.Add(Integer(Milliseconds(reveal)));
            close.Parameters.Add(Integer(Milliseconds(reveal + schedule.Finish)));
        }

        if (await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Sicbo round {roundId} was locked to close and did not close.");
        }
    }

    /// <summary>
    /// The admin's set result for round <paramref name="roundId"/>, inside the close's transaction (an order names the round it
    /// was set in, V300): its id and order, checked by the game's rules (<see cref="ResultOrder.Of"/> throws on one they refuse).
    /// A pending order of any other round is cancelled with the reason: its round closed without it. (null, null) when none is
    /// pending for the round — or its row is locked by the admin clearing it right now (SKIP LOCKED: the close never waits on
    /// the admin; the next close cancels it).
    /// </summary>
    private async Task<(long? Id, ResultOrder? Order)> TakeSetResultAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, CancellationToken cancellationToken)
    {
        await using (var stale = new NpgsqlCommand(
            """
            UPDATE game.sicbo_result_override AS o
               SET status = 3,
                   reason = 'Ván #' || coalesce((SELECT r.gn FROM game.sicbo_round AS r WHERE r.id = o.round_id)::text, '?')
                            || ' đã khoá cược khi lệnh chưa áp — lệnh bị huỷ, không tác dụng.'
             WHERE o.id IN (SELECT s.id FROM game.sicbo_result_override AS s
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

        await using var pending = new NpgsqlCommand(
            """
            SELECT o.id, o.die1, o.die2, o.die3, o.bonus_gate, o.bonus_multiplier
              FROM game.sicbo_result_override AS o
             WHERE o.game_id = $1 AND o.status = 1 AND o.round_id = $2
               FOR UPDATE SKIP LOCKED
            """,
            connection,
            transaction);
        pending.Parameters.Add(Smallint(GameId));
        pending.Parameters.Add(Bigint(roundId));
        await using var row = await pending.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await row.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return (null, null);
        }

        var dice = new Dice(row.GetInt16(1), row.GetInt16(2), row.GetInt16(3));
        RoundBonus? bonus = row.IsDBNull(4) ? null : new RoundBonus(row.GetInt16(4), row.GetInt16(5));
        return (row.GetInt64(0), ResultOrder.Of(dice, bonus));
    }

    /// <summary>Every bet of a round, in placement order, read inside the close's transaction once the round is locked: all that will be settled.</summary>
    private static async Task<IReadOnlyList<PlacedBet>> ReadLockedBetsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT b.id, b.player_id, b.gate, b.amount FROM game.sicbo_bet AS b WHERE b.round_id = $1 ORDER BY b.id",
            connection,
            transaction);
        command.Parameters.Add(Bigint(roundId));
        var bets = new List<PlacedBet>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bets.Add(new PlacedBet(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt16(2), reader.GetInt64(3)));
        }

        return bets;
    }

    /// <summary>
    /// Freezes an open round to void it (1 → 5) when the game stops with nobody to hand it to, while the round is NOT YET
    /// due to close (TaiXiuRoundStore.FreezeForVoidAsync: at most one of close, this and the missed freeze applies).
    /// </summary>
    public async Task<bool> FreezeForVoidAsync(SicboLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.sicbo_round AS r
               SET status = {(short)SicboRoundStatus.Voiding}, closed_at = clock.at
              FROM clock
             WHERE r.id = $4 AND r.status = {(short)SicboRoundStatus.Open} AND r.closes_at > clock.at
               AND {HeldBy("r", "$1", "$2", "$3")}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>Freezes an open round whose close was MISSED (1 → 5): the lease was taken after the close time; refunded, never played late.</summary>
    public async Task<bool> FreezeMissedCloseAsync(SicboLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.sicbo_round AS r
               SET status = {(short)SicboRoundStatus.Voiding}, closed_at = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)SicboRoundStatus.Open} AND {HeldBy("r", "$1", "$2", "$3", AbsentAtClose)}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Settles a closed round (2 → 3) at its settlement time on the database's clock, in ONE ledger transaction: the escrow
    /// pays every winning bet stake × rate (× the bonus), house_capital takes what is left or pays what is missing, and each
    /// player's result is written. The money is computed here, from the frozen bets and the result the row has had since its
    /// open (<see cref="RoundRules.Settle"/>), after checking that the escrow holds every stake. True when this call — or an
    /// earlier attempt under the same key — settled it; false when it is not closed, not yet due, the lease is not held, or
    /// the round's players changed after this call first looked (nothing is applied; the next call settles it).
    /// </summary>
    public Task<bool> SettleAsync(SicboLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: true, cancellationToken);

    /// <summary>Refunds every stake of a frozen round (5 → 4) in ONE ledger transaction, with the same escrow check.</summary>
    public Task<bool> VoidAsync(SicboLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: false, cancellationToken);

    private async Task<bool> PayOutAsync(SicboLease lease, long roundId, bool settle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var (from, to) = settle ? (SicboRoundStatus.Closed, SicboRoundStatus.Settled) : (SicboRoundStatus.Voiding, SicboRoundStatus.Voided);
        var stampColumn = settle ? "settled_at" : "voided_at";

        // "Not yet" is answered by a look that locks nothing; the transition keeps the condition and decides.
        if (settle && await NotYetDueAsync(roundId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // Which accounts to lock, read before and outside the transaction — nothing more: the transaction reads again.
        var seen = await ReadPlayersOfRoundAsync(roundId, cancellationToken).ConfigureAwait(false);
        var transition = $"""
            UPDATE game.sicbo_round AS r
               SET status = {(short)to}, {stampColumn} = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)from} AND {HeldBy("r", "$1", "$2", "$3")}
               {(settle ? "AND r.settles_at <= clock_timestamp()" : string.Empty)}
            """;

        if (seen.Count == 0)
        {
            // Nobody bet: no money to move. The statement itself requires it, so a round with a position never ends here.
            await using var command = dataSource.CreateCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.sicbo_round_player AS p WHERE p.round_id = r.id)");
            AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, seen, cancellationToken).ConfigureAwait(false);
        if (mains.Count != seen.Count)
        {
            throw new InvalidOperationException(
                $"Sicbo round {roundId}: players without a main account: {string.Join(", ", seen.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.SicboRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = settle
            ? await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false)
            : (AccountId?)null;
        var toLock = mains.Values.Append(escrow).ToList();
        if (house is { } houseAccount)
        {
            toLock.Add(houseAccount);
        }

        var round = roundId.ToString(CultureInfo.InvariantCulture);
        var key = IdempotencyKey.From($"sb:{(settle ? "settle" : "void")}:{round}");
        var reference = new LedgerReference(LedgerReferenceKind.SicboRound, roundId);
        var intent = $"sicbo round {round} {(settle ? "settle" : "void")}";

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
                            throw new SicboEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked");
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
        SicboRoundRecord round;
        await using (var command = context.CreateCommand($"{SelectRound} WHERE r.id = $1"))
        {
            command.Parameters.Add(Bigint(roundId));
            round = await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Sicbo round {roundId} does not exist.");
        }

        var bets = new List<PlacedBet>();
        await using (var command = context.CreateCommand(
            "SELECT b.id, b.player_id, b.gate, b.amount FROM game.sicbo_bet AS b WHERE b.round_id = $1 ORDER BY b.id"))
        {
            command.Parameters.Add(Bigint(roundId));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bets.Add(new PlacedBet(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt16(2), reader.GetInt64(3)));
            }
        }

        // What Tụ Phú Quý raised, as the CLOSE wrote it: read here, never redrawn, so the settlement pays what the table was
        // told and a host that restarted mid-round pays the same (docs/cong/go88/THIET-KE-SICBO-SUPER.md §4.8). No rows for
        // a version that raises none.
        var raised = new List<RaisedGate>();
        await using (var command = context.CreateCommand(
            "SELECT gate, normal_payout, payout, badge FROM game.sicbo_round_rich_gate WHERE round_id = $1 ORDER BY gate"))
        {
            command.Parameters.Add(Bigint(roundId));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                raised.Add(new RaisedGate(reader.GetInt16(0), reader.GetInt16(1), reader.GetInt16(2), (GateBonusBadge)reader.GetInt16(3)));
            }
        }

        var outcome = RoundRules.Settle(bets, round.Draw.Dice, round.Draw.Bonus, raised);

        // The bets and the positions are two records of one set of stakes: they agree player by player, or nothing is paid.
        if (outcome.Players.Count != positions.Count
            || outcome.Players.Any(player => !positions.TryGetValue(player.PlayerId, out var stake) || stake != player.Stake))
        {
            throw new SicboEscrowMismatchException(roundId, "the bets and the positions do not hold the same stakes");
        }

        await using (var write = context.CreateCommand(
            """
            UPDATE game.sicbo_round_player AS p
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
                throw new InvalidOperationException($"Sicbo round {roundId}: {written} results written for {outcome.Players.Count} players.");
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
                             FROM game.sicbo_round AS r
                            WHERE r.id = $1 AND r.status = {(short)SicboRoundStatus.Closed} AND r.settles_at > clock_timestamp())
            """);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Posts a batch of requests as ONE ledger transaction: the players' main accounts and the round's escrow are locked;
    /// the round is read FOR SHARE (a close waits for this batch, or this batch for the close) and must be betting on the
    /// database's clock. A request names the player's TOTAL on each of its gates (<see cref="BetRequest"/>): one whose
    /// (round, player, idx) is already in the round is a resend when the round holds its totals — answered, nothing taken
    /// — and another request under that number when it asks for more, refused; <see cref="BetAdmission"/> decides the
    /// others on what was read, each taking what its totals are above what the player holds; what they take moves from
    /// the players to the escrow with the bets, gate totals and positions. A batch that takes nothing applies nothing.
    /// Resend a batch whose outcome was not known with the SAME key: what the first attempt applied is read back.
    /// </summary>
    public async Task<SicboBetBatchOutcome> PostBetBatchAsync(SicboBetBatch batch, GateLimits limits, CancellationToken cancellationToken)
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

        var players = batch.Requests.Select(r => r.PlayerId).Distinct().ToList();
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, players, cancellationToken).ConfigureAwait(false);
        if (mains.Count != players.Count)
        {
            throw new InvalidOperationException($"Players without a main account: {string.Join(", ", players.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.SicboRoundEscrow, batch.RoundId, cancellationToken).ConfigureAwait(false);
        var playerOfAccount = mains.ToDictionary(m => m.Value, m => m.Key);
        var key = IdempotencyKey.From($"sb:bet:{batch.RoundId.ToString(CultureInfo.InvariantCulture)}:{batch.Key}");
        var now = time.GetUtcNow();
        SicboBetBatchOutcome? decided = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.SicboRound, batch.RoundId),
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
                  ?? throw new InvalidOperationException($"Sicbo round {batch.RoundId} does not exist.");
        }
        catch (NothingTakenException refused)
        {
            return refused.Outcome;
        }
    }

    private static async Task<(IEnumerable<Posting> Postings, SicboBetBatchOutcome Outcome)> TakeBetsAsync(
        LedgerTransactionContext context,
        SicboBetBatch batch,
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
            SELECT r.status = {(short)SicboRoundStatus.Open} AND clock_timestamp() >= r.betting_at AND clock_timestamp() < r.closes_at,
                   r.min_stake
              FROM game.sicbo_round AS r
             WHERE r.id = $1
               FOR SHARE
            """))
        {
            round.Parameters.Add(Bigint(batch.RoundId));
            await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Sicbo round {batch.RoundId} does not exist.");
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
              FROM game.sicbo_bet AS b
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
        var answers = new Dictionary<Guid, SicboBetAnswer>(batch.Requests.Count);
        foreach (var request in batch.Requests)
        {
            answers[request.RequestId] = refused.TryGetValue(request.RequestId, out var refusal)
                ? new SicboBetAnswer(SicboBetFate.Refused, refusal, Empty, balanceAfter.GetValueOrDefault(request.PlayerId))
                : new SicboBetAnswer(
                    already.Contains((request.PlayerId, request.Index)) || met.Contains(request.RequestId) ? SicboBetFate.AlreadyTaken : SicboBetFate.Taken,
                    null,
                    standing.TryGetValue(request.PlayerId, out var stakes) ? stakes : Empty,
                    balanceAfter.GetValueOrDefault(request.PlayerId));
        }

        var outcome = new SicboBetBatchOutcome(answers);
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
            INSERT INTO game.sicbo_round_player AS p (round_id, player_id, stake)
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
                throw new InvalidOperationException($"Sicbo round {roundId}: {written} positions written for {byPlayer.Count} players.");
            }
        }

        var byGate = taken.SelectMany(d => d.Taking).GroupBy(s => s.GateId).Select(g => (Gate: (short)g.Key, Stake: g.Sum(s => s.Amount))).ToList();
        await using (var gates = context.CreateCommand(
            """
            INSERT INTO game.sicbo_round_gate AS g (round_id, gate, stake)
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
            INSERT INTO game.sicbo_bet (request_id, round_id, player_id, login_id, idx, gate, amount)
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
    /// stakes as they stand; the others not taken. Sealed for the reason TaiXiuRoundStore.ReadBetBatchFateAsync gives:
    /// whatever took the round out of "open" waited for every batch that held it FOR SHARE.
    /// </summary>
    public Task<SicboBetBatchOutcome?> ReadBetBatchFateAsync(SicboBetBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        return ReadBatchAsync(batch, refuseTheRest: false, cancellationToken);
    }

    /// <param name="refuseTheRest">
    /// True for a batch the ledger found already applied: it is in the round whatever the round's status. False for a
    /// fate: null while the round is open.
    /// </param>
    private async Task<SicboBetBatchOutcome?> ReadBatchAsync(SicboBetBatch batch, bool refuseTheRest, CancellationToken cancellationToken)
    {
        // One statement: the status and the requests of one snapshot, each with what its (player, idx) holds in the round.
        await using var command = dataSource.CreateCommand(
            """
            SELECT r.status, k.player_id, k.idx, b.request_id, b.gate, b.amount
              FROM game.sicbo_round AS r
              LEFT JOIN (SELECT DISTINCT u.player_id, u.idx FROM unnest($2::bigint[], $3::bigint[]) AS u(player_id, idx)) AS k ON true
              LEFT JOIN game.sicbo_bet AS b ON b.round_id = r.id AND b.player_id = k.player_id AND b.idx = k.idx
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

            if (!refuseTheRest && (SicboRoundStatus)reader.GetInt16(0) == SicboRoundStatus.Open)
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
        var answers = new Dictionary<Guid, SicboBetAnswer>(batch.Requests.Count);
        foreach (var request in batch.Requests)
        {
            var key = (request.PlayerId, request.Index);
            var own = standing.TryGetValue(request.PlayerId, out var stakes) ? stakes : Empty;
            answers[request.RequestId] = found.TryGetValue(key, out var takenAs) && takenAs == request.RequestId
                ? new SicboBetAnswer(SicboBetFate.Taken, null, own)
                : request.IsMetBy(held)
                    ? new SicboBetAnswer(SicboBetFate.AlreadyTaken, null, own)
                    : new SicboBetAnswer(SicboBetFate.Refused, found.ContainsKey(key) ? BetRefusal.Malformed : null, Empty);
        }

        return new SicboBetBatchOutcome(answers);
    }

    /// <summary>What the batch writes, all of it — the key is refused for any other content.</summary>
    private static string BatchIntent(SicboBetBatch batch)
    {
        var text = new StringBuilder("sicbo bets round ").Append(batch.RoundId.ToString(CultureInfo.InvariantCulture));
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
    /// What one player holds in a round, gate by gate, and the highest request number (idx) of theirs it took — what the
    /// client's <c>idx</c> "curIdx:lastIdx" is told from (BTGameStateTable.ts:423-441, 488-495, 650-663): a number at or
    /// below it is taken or answered, so the client never numbers a new request with it.
    /// </summary>
    public async Task<SicboPlayerStakes> ReadPlayerRoundAsync(long roundId, long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT b.gate, sum(b.amount)::bigint, max(b.idx)
              FROM game.sicbo_bet AS b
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
            stakes[reader.GetInt16(0)] = reader.GetInt64(1);
            lastIndex = Math.Max(lastIndex, reader.GetInt64(2));
        }

        return new SicboPlayerStakes(stakes, lastIndex);
    }

    /// <summary>Each gate's money in the round: the table's <c>tbd</c>.</summary>
    public async Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT g.gate, g.stake FROM game.sicbo_round_gate AS g WHERE g.round_id = $1");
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
    /// The newest rounds that have SHOWN their result (phase 3 begun on the database's clock) and were not refunded, newest
    /// first: what the table's history and last bonus are told from. A round still before its result is never among them —
    /// its result is secret until then.
    /// </summary>
    public async Task<IReadOnlyList<SicboRoundRecord>> ReadShownRoundsAsync(int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            {SelectRound}
             WHERE r.game_id = $1 AND r.status IN ({(short)SicboRoundStatus.Closed}, {(short)SicboRoundStatus.Settled})
               AND r.reveals_at <= clock_timestamp()
             ORDER BY r.gn DESC
             LIMIT $2
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Integer(limit));
        var rounds = new List<SicboRoundRecord>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rounds.Add(ReadRound(reader));
        }

        return rounds;
    }

    /// <summary>Every bet of a round, in placement order: what the round's results per player and per gate are worked out from.</summary>
    public Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken) =>
        ReadBetsAfterAsync(roundId, 0, cancellationToken);

    /// <summary>
    /// The bets of a round with an id above <paramref name="afterBetId"/>, in placement order: what the table is told was bet
    /// since its last look (<c>lbd</c>). The host that serves posts one batch at a time, so its bets commit in id order; while
    /// two colours post (a switch), a bet may commit under an id already passed — never told as new, its money is in the
    /// gate totals all the same.
    /// </summary>
    public async Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT b.id, b.player_id, b.gate, b.amount FROM game.sicbo_bet AS b WHERE b.round_id = $1 AND b.id > $2 ORDER BY b.id");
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

    /// <summary>
    /// The crowd's names, by id, as the virtual top reads them (SicboHistoryStore.CrowdNamesSql): the virtual table's guests and
    /// seat candidates once Crowd:Uses names Sicbo's (CrowdNames splits them between the games).
    /// </summary>
    public async Task<IReadOnlyList<SicboCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(SicboHistoryStore.CrowdNamesSql);
        return await SicboHistoryStore.ReadCrowdNamesAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The bots that may sit at the table, by id: players of kind 2 with a live login — the virtual table's roster, whose ids
    /// and names it shows and nothing else (SicboVirtualTable: no Sicbo bot bets) — each once.
    /// </summary>
    public async Task<IReadOnlyList<SicboBot>> ReadBotsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT p.id, p.display_name
              FROM identity.player AS p
             WHERE p.kind = 2
               AND EXISTS (SELECT 1 FROM identity.login AS l WHERE l.player_id = p.id AND l.revoked_at IS NULL)
             ORDER BY p.id
            """);
        var bots = new List<SicboBot>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bots.Add(new SicboBot(reader.GetInt64(0), reader.GetString(1)));
        }

        return bots;
    }

    private const string PlayerStakesSql =
        """
        SELECT b.player_id, b.gate, sum(b.amount)::bigint
          FROM game.sicbo_bet AS b
         WHERE b.round_id = $1 AND b.player_id = ANY($2)
         GROUP BY b.player_id, b.gate
        """;

    /// <summary>Runs <see cref="PlayerStakesSql"/> on the command's connection — and transaction — and disposes the command.</summary>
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
        await using var command = dataSource.CreateCommand("SELECT p.player_id FROM game.sicbo_round_player AS p WHERE p.round_id = $1");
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
        await using var command = context.CreateCommand("SELECT p.player_id, p.stake FROM game.sicbo_round_player AS p WHERE p.round_id = $1");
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
        r.closed_at, r.settled_at, r.voided_at, r.die1, r.die2, r.die3, r.bonus_gate, r.bonus_multiplier, r.result_key,
        r.md5, r.steered, r.key_r
        """;

    private const string SelectRound = $"SELECT {RoundColumns} FROM game.sicbo_round AS r";

    private const int RoundColumnCount = 22;

    private static async Task<SicboRoundRecord?> ReadRoundAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRound(reader) : null;
    }

    private static SicboRoundRecord ReadRound(NpgsqlDataReader reader)
    {
        DateTimeOffset At(int ordinal) => reader.GetFieldValue<DateTimeOffset>(ordinal);
        DateTimeOffset? MaybeAt(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

        var dice = new Dice(reader.GetInt16(13), reader.GetInt16(14), reader.GetInt16(15));
        RoundBonus? bonus = reader.IsDBNull(16) ? null : new RoundBonus(reader.GetInt16(16), reader.GetInt16(17));
        return new SicboRoundRecord(
            reader.GetInt64(0),
            reader.GetInt64(1),
            (SicboRoundStatus)reader.GetInt16(2),
            reader.GetInt64(3),
            new RoundTimes(At(4), At(5), At(6), At(7), At(8), At(9)),
            MaybeAt(10),
            MaybeAt(11),
            MaybeAt(12),
            new RoundDraw(dice, bonus, reader.GetString(21), reader.GetString(18)),
            reader.GetString(19),
            reader.GetBoolean(20));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The fence and parameters
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The lease named by the parameters is still this game's, under that epoch, and not expired — on the database's clock.
    /// <paramref name="round"/> is the alias of a game.sicbo_round row whose game it fences, or null for this game.
    /// </summary>
    private static string HeldBy(string? round, string holder, string epoch, string game, string? and = null) => $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {(round is null ? game : $"{round}.game_id")} AND held.game_id = {game}
                   AND held.holder_id = {holder} AND held.epoch = {epoch} AND held.expires_at > clock_timestamp(){(and is null ? "" : $" AND {and}")})
        """;

    /// <summary>The lease was taken no later than round <c>r</c> had to close: its driver was there, and closes it.</summary>
    private const string PresentAtClose = "held.acquired_at <= r.closes_at";

    /// <summary>The lease was taken after round <c>r</c> had to close: nobody was there, the round is refunded.</summary>
    private const string AbsentAtClose = "held.acquired_at > r.closes_at";

    /// <summary>No open round of lease row <c>l</c>'s game is past its close time at <c>clock.at</c> (an offered lease waits for its holder's close).</summary>
    private const string NoCloseOverdue =
        "NOT EXISTS (SELECT 1 FROM game.sicbo_round AS due WHERE due.game_id = l.game_id AND due.status = 1 AND due.closes_at < clock.at)";

    private const string OwnLeaseRow = "l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2";

    private const string LeaseRow = $"{OwnLeaseRow} AND l.expires_at > clock_timestamp()";

    private static readonly IReadOnlyDictionary<int, long> Empty = new Dictionary<int, long>();

    /// <summary>$1 holder, $2 epoch, $3 game: the parameters <see cref="HeldBy"/> and the lease rows name.</summary>
    private void AddLease(NpgsqlCommand command, SicboLease lease)
    {
        command.Parameters.Add(Uuid(lease.HolderId));
        command.Parameters.Add(Bigint(lease.Epoch));
        command.Parameters.Add(Smallint(GameId));
    }

    private static int Milliseconds(TimeSpan span) => checked((int)span.TotalMilliseconds);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter NullableSmallint(short? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value is { } given ? given : DBNull.Value };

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
    private sealed class TransitionRefusedException() : Exception("The sicbo round transition did not apply.");

    /// <summary>The frozen round names a player the settlement or void did not lock: everything rolls back.</summary>
    private sealed class LockListOutdatedException() : Exception("The sicbo round changed after its accounts to lock were read.");

    /// <summary>Every request of a batch was refused or resent: the work rolls back, the ledger applies nothing.</summary>
    private sealed class NothingTakenException(SicboBetBatchOutcome outcome) : Exception("No request of the batch was taken.")
    {
        public SicboBetBatchOutcome Outcome { get; } = outcome;
    }
}
