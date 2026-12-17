using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Games.TaiXiu;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Games.TaiXiu.Classic;

namespace Platform.Infrastructure.Games.TaiXiu;

/// <summary>
/// Tài Xỉu's rounds in the database — the round IS its row (docs/THIET-KE-P5.md §4.2–4.8). Every transition is an
/// UPDATE conditional on the status it leaves, checked to touch exactly one row (CLAUDE.md rule 18), and fenced by the
/// lease epoch the driver holds; transitions that move money do it in the same ledger transaction
/// (<see cref="PostgresLedger.PostWithinLockedAsync"/>). A transition that does not apply — another status, a lost lease,
/// not yet due — returns false and changes nothing: the caller reads the round again and decides from what it finds.
/// </summary>
/// <remarks>
/// Times that decide a round are the DATABASE's (<c>clock_timestamp()</c>): a round has one clock whichever host drives it
/// or takes its bets, and a bet races the close on that clock alone (§4.5–4.6). The login check of a bet keeps the
/// application's clock, like every other path of the live-login predicate (<see cref="LoginStateSql"/>).
/// </remarks>
/// <param name="gameId">
/// The game whose rounds these are: its rows of game.lease, game.round, game.result_override and game.result_control, its jackpot. Every
/// statement of the store names it.
/// </param>
/// <param name="configuration">
/// The settings the host runs with: the admin's levers read their lab gate from them, and the store decides from them, once,
/// whether the virtual jackpot of <paramref name="gameId"/> runs (<see cref="JackpotSwitch"/>) — whatever builds the store, the host or
/// a test.
/// </param>
/// <param name="logger">Where a jackpot step the database refused is told: the round closes without it.</param>
public sealed class TaiXiuRoundStore(
    NpgsqlDataSource dataSource,
    PostgresLedger ledger,
    TimeProvider time,
    short gameId,
    IConfiguration? configuration = null,
    ILogger<TaiXiuRoundStore>? logger = null) : ITaiXiuRoundStore
{
    /// <summary>The game whose rounds this store reads and writes.</summary>
    public short Game => gameId;

    /// <summary>The cryptographic die source for admin "auto thua" (<see cref="AutoLose"/>): stateless, so one shared instance serves every close.</summary>
    private static readonly IDieSource CryptoAutoLoseDice = new CryptoDieSource();

    /// <summary>
    /// The die source auto-lose rolls with — it rolls until the side it forces wins: always <see cref="CryptoAutoLoseDice"/> (CLAUDE.md
    /// rule 15). Internal: a test lays the dice to see the jackpot's rule read what auto-lose left (docs/THIET-KE-HU.md §13.8); no host
    /// can set it, the assembly showing its internals to the ledger's and the identity's tests alone.
    /// </summary>
    internal IDieSource AutoLoseDice { get; init; } = CryptoAutoLoseDice;

    private static readonly Action<ILogger, long, Exception?> JackpotRefused = LoggerMessage.Define<long>(
        LogLevel.Error, default, "Tài Xỉu: the jackpot of round {RoundId} could not be decided: the round closes without it, its ask is cancelled at the next close");

    // The close's jackpot step (what it sees, then the pool's close): undone alone when it fails.
    private const string JackpotSavepoint = "jackpot";

    /// <summary>
    /// Whether the virtual jackpot runs (docs/THIET-KE-HU.md §13.8, LAB ONLY): its switch on AND public sign-up closed
    /// (<see cref="JackpotSwitch.Read"/>), read once from the settings, as every host reads a game's switch — a value that is
    /// neither true nor false stops the host where it builds the store. Off (Sunwin: no key, or false), a close touches no
    /// jackpot table.
    /// </summary>
    private readonly bool _jackpotOn = configuration is not null && JackpotSwitch.Read(configuration, gameId).On;

    /// <summary>
    /// What the lease's statements — acquisition, renewal, offer — the two reads of a driver's turn (the newest
    /// round, the standing) and the view's read of the newest round are given: their own command timeout
    /// (<see cref="BoundedStatements"/>). Two seconds, the
    /// budget the round driver gives a renewal: on a connection that died without a reset such a statement ends after
    /// 2 s + the pool's connect timeout (3 s) = 5 s, where it used to be 45 s with the lease's keeper deaf for all of
    /// them. (Five seconds of the STATEMENT: the keeper sends it a renewal period after its last answer, so it is back
    /// 7 s after that answer — past the driver's self-fence, inside the lease's lifetime: LeaseTiming.RenewBudget.)
    /// Each of the six is one row by its key: milliseconds on a database that answers. The transitions keep the
    /// pool's 30 s: a close or a settlement of many bets may take long.
    /// </summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes the lease when it is free — expired, offered by a draining holder, or held by this same host (a restarted
    /// container: the process that held it in this container is gone) — and bumps the epoch, so whatever the previous
    /// holder still meant to do is refused. The lease is stamped with the time it was taken, on the database's clock:
    /// what tells, for good, whether its holder was there when a round had to close (<see cref="CloseAsync"/>). Null
    /// when another host holds it — and for an OFFERED lease while an open round is past its close time
    /// (<see cref="NoCloseOverdue"/>): its holder, who was there, closes that round first.
    /// </summary>
    /// <remarks>
    /// Idempotent for its own holder (review P5.6 round 4, D4-1): asked by the holder id the row STILL names, it moves
    /// the epoch and KEEPS the stamp. That is a process asking again for a lease it was given and never heard of — the
    /// statement's two seconds (<see cref="QuickStatement"/>) ran out on a COMMIT that stalled, or the answer was
    /// lost: nobody else has taken the lease since its first ask — the row would name them — nobody else could have
    /// closed a round meanwhile, and it was there. Stamped anew, a hand-over applied before a round's close time and
    /// answered after it became "no driver was present", and the round was refunded.
    /// <para>EXPIRED OR NOT (round 5, D5-3) — as <see cref="RenewLeaseAsync"/>, which revives a lapsed lease nobody
    /// took under its old stamp: "the database was away, the driver was there". With the stamp kept only while the
    /// lease was unexpired, the same process in the same outage ended its round PLAYED when its first answer had been
    /// heard (its renewal revived the lease) and REFUNDED when it had not (its re-acquisition stamped it anew): one
    /// lost answer decided. A holder id is one process: a restarted container is another id, and is stamped anew.</para>
    /// Every other acquisition stamps the lease anew: another host's, and a restarted container's (the same host name,
    /// another process). So the stamp is the time since which no OTHER holder id has had the lease; the epoch counts
    /// acquisitions, and may move under it.
    /// </remarks>
    public async Task<TaiXiuLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        // One reading of the clock decides and stamps: what is taken as an offer at clock.at is stamped clock.at. (SET
        // reads the row as it was: l.holder_id and l.acquired_at are the old ones.)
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
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Text(host));
        command.Parameters.Add(Uuid(holderId));
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long epoch
            ? new TaiXiuLease(host, holderId, epoch)
            : null;
    }

    /// <summary>
    /// Extends a lease that is still this holder's: the row names its holder and its epoch — EXPIRED OR NOT. A lease that
    /// lapsed while the database could not be reached, and that no other host took, is its holder's again from here, under
    /// the same epoch: the driver that was there goes on as the driver that was there. While expired it lets nothing
    /// through (every transition requires it unexpired) and any host may take it (<see cref="TryAcquireLeaseAsync"/>).
    /// False only once it was taken — another holder, or a new epoch: the holder stops driving, for good under this lease.
    /// </summary>
    public async Task<bool> RenewLeaseAsync(TaiXiuLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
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

    /// <summary>
    /// A draining holder offers its lease: any host may take it at once (the holder keeps it until one does) — except
    /// while an open round is past its close time, which the holder closes first (<see cref="NoCloseOverdue"/>). False
    /// when it is no longer held — taken, or expired (an expired lease is free already; its holder renews it first).
    /// </summary>
    public async Task<bool> OfferLeaseAsync(TaiXiuLease lease, CancellationToken cancellationToken)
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
    public async Task<RoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.game_id = $1 ORDER BY r.sid DESC LIMIT 1", QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken)
    {
        // The clock is a row of its own, so that there is one to carry it before the game's first round; the round's
        // columns come first, as SelectRound orders them. Bounded as the driver's read of the same row is
        // (ReadLatestRoundAsync): the host's view reads it every 250 ms, and on a connection that died without a reset
        // an unbounded read kept the view — and with it the narrator and every bet's quick refusal — on a stale round
        // for the pool's 30 s.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT latest.*, clock.at
              FROM (SELECT clock_timestamp() AS at) AS clock
              LEFT JOIN LATERAL ({SelectRound} WHERE r.game_id = $1 ORDER BY r.sid DESC LIMIT 1) AS latest ON true
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new RoundSeen(reader.IsDBNull(0) ? null : ReadRound(reader), reader.GetFieldValue<DateTimeOffset>(RoundColumnCount));
    }

    public async Task<RoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.id = $1");
        command.Parameters.Add(Bigint(roundId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The lease's row and the newest round, with the clock they were read at — ONE statement: a lease that changes
    /// hands between two reads cannot be told with a round that is no longer what its holder found.
    /// </summary>
    public async Task<GameStanding> ReadStandingAsync(CancellationToken cancellationToken)
    {
        // The round's columns first, as SelectRound has them: ReadRound reads them where it always does.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {RoundColumns},
                   l.holder_host, l.holder_id, l.epoch, l.acquired_at, l.expires_at, l.offered, clock_timestamp()
              FROM game.lease AS l
              LEFT JOIN LATERAL (SELECT newest.* FROM game.round AS newest
                                  WHERE newest.game_id = l.game_id ORDER BY newest.sid DESC LIMIT 1) AS r ON true
             WHERE l.game_id = $1
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Game {gameId} has no lease row: its migration inserts it.");
        }

        var holder = reader.IsDBNull(16) ? null : new TaiXiuLease(reader.GetString(16), reader.GetGuid(17), reader.GetInt64(18));
        return new GameStanding(
            holder,
            reader.GetFieldValue<DateTimeOffset>(19),
            reader.GetFieldValue<DateTimeOffset>(20),
            reader.GetBoolean(21),
            reader.IsDBNull(0) ? null : ReadRound(reader),
            reader.GetFieldValue<DateTimeOffset>(22));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Transitions
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens the next round: session number one above the last, and its two side totals. Null when it cannot: the lease
    /// is not held, the newest round is still live — the money of the last is not done, or
    /// another driver opened one first — or it was settled and its paying time has not passed on the database's clock
    /// (the caller comes back: the next round opens no earlier than the last one's close + paying) — or the game's
    /// switch is closed (the operator's: <see cref="GameSwitchStore"/>; the caller reads it to tell that refusal from
    /// the others). The statement's own rule says all of it, from what the statement sees; the unique index
    /// uq_round_live stays behind it, for a round the statement could not see.
    /// </summary>
    /// <remarks>
    /// The round's escrow account is NOT opened here. Whoever first needs it opens it, before its own transaction and
    /// idempotently: the round's first bet batch (<see cref="PostBetBatchAsync"/>), or the settlement or void of a round
    /// with bets; a round no bet was ever sent for has none. Opened here it came after the round's COMMIT, on a connection
    /// asked of the pool anew — work that could throw, or wait, for a round that already existed (CLAUDE.md §3.3; review
    /// P5.6 round 2, M2-6).
    /// </remarks>
    public Task<RoundRecord?> OpenAsync(TaiXiuLease lease, RoundParameters parameters, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(parameters);
        return InsertRoundAsync(lease, parameters, alsoWrite: null, cancellationToken);
    }

    /// <summary>
    /// The round and its side totals, in one transaction on one connection — read back before the COMMIT, so that nothing
    /// is left to do on that connection after it. Null when no round was inserted.
    /// </summary>
    /// <param name="alsoWrite">
    /// What a version writes with its round, in the same transaction, once the round and its sides are in (Tài Xỉu MD5: the round's
    /// commitment): given the round's id. Whatever it throws rolls the round back.
    /// </param>
    internal async Task<RoundRecord?> InsertRoundAsync(
        TaiXiuLease lease,
        RoundParameters parameters,
        Func<NpgsqlConnection, NpgsqlTransaction, long, CancellationToken, Task>? alsoWrite,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        await using (var insert = new NpgsqlCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            INSERT INTO game.round (game_id, sid, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at)
            SELECT $4, coalesce((SELECT max(p.sid) FROM game.round AS p WHERE p.game_id = $4), 0) + 1,
                   $5, $6, $7, $8, clock.at, clock.at + $5 * interval '1 millisecond'
              FROM clock
             WHERE {HeldBy(null, "$1", "$2", "$3")}
               AND {GameSwitchStore.IsOpen("$4")}
               AND NOT EXISTS (SELECT 1
                                 FROM (SELECT p.status, p.closed_at, p.pay_ms
                                         FROM game.round AS p
                                        WHERE p.game_id = $4
                                        ORDER BY p.sid DESC
                                        LIMIT 1) AS last
                                WHERE last.status IN ({(short)RoundStatus.Open}, {(short)RoundStatus.Closed}, {(short)RoundStatus.Voiding})
                                   OR (last.status = {(short)RoundStatus.Settled}
                                       AND clock.at < last.closed_at + last.pay_ms * interval '1 millisecond'))
            ON CONFLICT DO NOTHING
            RETURNING id
            """,
            connection,
            transaction))
        {
            AddLease(insert, lease);
            insert.Parameters.Add(Smallint(gameId));
            insert.Parameters.Add(Integer(Milliseconds(parameters.Betting)));
            insert.Parameters.Add(Integer(Milliseconds(parameters.Paying)));
            insert.Parameters.Add(Integer(parameters.RakeBasisPoints));
            insert.Parameters.Add(Bigint(parameters.MinimumStake));
            if (await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long id)
            {
                // Lease not held; the game closed by its switch; the newest round live, or still in its paying time. The
                // rule refuses a live round ITSELF:
                // left to uq_round_live, an opening issued while that round's settlement was in flight waited for its
                // COMMIT, found no live round and went through, inside the paying time (review P5.6 round 2, M2-4). The
                // index, and uq_round_sid, still refuse a round this statement did not see: another driver's, just opened.
                return null;
            }

            roundId = id;
        }

        await using (var sides = new NpgsqlCommand("INSERT INTO game.round_side (round_id, side) VALUES ($1, 1), ($1, 2)", connection, transaction))
        {
            sides.Parameters.Add(Bigint(roundId));
            await sides.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (alsoWrite is not null)
        {
            await alsoWrite(connection, transaction, roundId, cancellationToken).ConfigureAwait(false);
        }

        RoundRecord opened;
        await using (var read = new NpgsqlCommand($"{SelectRound} WHERE r.id = $1", connection, transaction))
        {
            read.Parameters.Add(Bigint(roundId));
            opened = await ReadRoundAsync(read, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Round {roundId} is not in the transaction that inserted it.");
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return opened;
    }

    /// <summary>
    /// Closes betting (1 → 2) — no money moves. Locks the round row (waiting for every bet batch in flight: they hold it
    /// FOR SHARE), then reads the bets that made it, resolves the round with <paramref name="dice"/> and stores the
    /// outcome — each bet's refund, each player's refund, payout and rake — with the dice, in one transaction. False when
    /// the round is not open, not yet due (its close time is checked on the database's clock: never early), or the lease
    /// is not held — or was taken only AFTER the round's close time: no driver was there when betting had to close, and
    /// such a round is never played late (the owner's E7); under that lease it can only be refunded
    /// (<see cref="FreezeMissedCloseAsync"/>). On an error at COMMIT the caller reads the round again: status 2 means these
    /// dice were stored.
    /// </summary>
    public async Task<bool> CloseAsync(TaiXiuLease lease, long roundId, Dice dice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int rakeBasisPoints;
        await using (var claim = new NpgsqlCommand(
            $"""
            SELECT r.rake_bp
              FROM game.round AS r
             WHERE r.id = $4 AND r.status = 1 AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
               FOR NO KEY UPDATE
            """,
            connection,
            transaction))
        {
            AddLease(claim, lease);
            claim.Parameters.Add(Bigint(roundId));
            if (await claim.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not int rake)
            {
                return false;
            }

            rakeBasisPoints = rake;
        }

        // Admin set-result (chỉnh cầu, V037): a pending dice override for this game, taken and locked for this transaction
        // (SKIP LOCKED: an admin SET/cancel in flight is left alone, the close never waits on it). The LAB gate is read
        // here too and fail-closed: an override is taken only while public sign-up is explicitly closed, so a forced road
        // is never shown once anybody can sign up and watch — if sign-up reopened after the SET, the override is left
        // pending, untouched, until a close while it is closed again.
        (long Id, Dice Dice)? forced = null;
        var overrideApplied = false;
        if (configuration is not null && IdentityOptions.RegistrationClosed(configuration))
        {
            await using var pending = new NpgsqlCommand(
                """
                SELECT o.id, o.die1, o.die2, o.die3
                  FROM game.taixiu_result_override AS o
                 WHERE o.game_id = $1 AND o.status = 1
                 FOR UPDATE SKIP LOCKED
                """,
                connection,
                transaction);
            pending.Parameters.Add(Smallint(gameId));
            await using var row = await pending.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await row.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                forced = (row.GetInt64(0), new Dice(row.GetInt16(1), row.GetInt16(2), row.GetInt16(3)));
            }
        }

        if (forced is { } waiting)
        {
            // Lock-time gate — the SAME shared predicate as the command-time check (game.round_has_blocking_stake): a
            // blocking stake on THIS round (a real user, kind 1, that is not one of the owner's declared TEST accounts)
            // refuses the override, so a bet placed after the command-time check still does not slip through. The claim
            // above (FOR NO KEY UPDATE) has already waited out every bet batch in flight, so the positions read here are final.
            bool blocked;
            await using (var gate = new NpgsqlCommand(
                "SELECT game.round_has_blocking_stake($1)",
                connection,
                transaction))
            {
                gate.Parameters.Add(Bigint(roundId));
                blocked = (bool)(await gate.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
            }

            // Consumed once, in this transaction: applied (2) and the dice forced, or cancelled (3) and the crypto roll
            // kept. It commits or rolls back with the close, so a lapsed lease leaves the override pending for next time.
            await using var mark = new NpgsqlCommand(
                blocked
                    ? "UPDATE game.taixiu_result_override SET status = 3 WHERE id = $1"
                    : "UPDATE game.taixiu_result_override SET status = 2, applied_round_id = $2, applied_at = clock_timestamp() WHERE id = $1",
                connection,
                transaction);
            mark.Parameters.Add(Bigint(waiting.Id));
            if (!blocked)
            {
                mark.Parameters.Add(Bigint(roundId));
                dice = waiting.Dice;
                overrideApplied = true;
            }

            await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // A new statement takes a new snapshot: every batch that held the row FOR SHARE has committed or rolled back by now,
        // and no batch can start until this transaction ends.
        var bets = await ReadBetsAsync(connection, transaction, roundId, cancellationToken).ConfigureAwait(false);

        // Admin "auto thua" (standing per game, docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2): consulted only when no one-shot
        // set-result won this close, and only while sign-up is closed (the same lab gate as the override). The result is
        // forced onto the side holding the LEAST staked money — the heavier side (whoever bet big) loses. Read in THIS
        // transaction, after the claim waited out every bet batch, so the positions are final; any trouble reading it, or
        // a round nobody bet in, leaves the crypto roll (the brake never forces a loss on uncertainty, CLAUDE.md rule 16).
        // Rolled BEFORE the jackpot step (docs/THIET-KE-HU.md §13.8, the lead 2026-12-17): an admin's pop still lays its pattern
        // over these dice — set result > pop > auto-lose, as before (§7) —, and the jackpot's own rule reads the round's FINAL dice.
        // Nothing of auto-lose is written but the dice, so a round that does not pop comes out as it did when it ran after the step.
        if (!overrideApplied
            && bets.Count > 0
            && configuration is not null
            && IdentityOptions.RegistrationClosed(configuration))
        {
            int percent;
            await using (var control = new NpgsqlCommand(
                "SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = $1), 0)",
                connection,
                transaction))
            {
                control.Parameters.Add(Smallint(gameId));
                // coalesce(smallint, 0) comes back as int4 (the literal 0 is int4), so unbox it as int, not short.
                percent = (int)(await control.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
            }

            // The percent% of rounds forced to lose, drawn from the OS cryptographic generator (CLAUDE.md rule 15).
            if (AutoLose.Strikes(percent, RandomNumberGenerator.GetInt32(100)))
            {
                // Tài Xỉu is balanced (cân cửa): the crowd and bots stake hundreds of millions on EACH side, so the
                // aggregate lighter side is just crowd noise and the owner's small bet never tips it. To make the REAL
                // player (kind 1 = the owner) actually lose, force the result onto the side THEY staked LESS on — their
                // heavier side loses, whatever the crowd did. Nobody real bet: fall back to the lighter aggregate side.
                long taiReal = 0;
                long xiuReal = 0;
                await using (var real = new NpgsqlCommand(
                    """
                    SELECT b.side, sum(b.amount)::bigint
                      FROM game.bet AS b
                      JOIN identity.player AS p ON p.id = b.player_id
                     WHERE b.round_id = $1 AND p.kind = 1
                     GROUP BY b.side
                    """,
                    connection,
                    transaction))
                {
                    real.Parameters.Add(Bigint(roundId));
                    await using var row = await real.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await row.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        if ((Side)row.GetInt16(0) == Side.Tai)
                        {
                            taiReal = row.GetInt64(1);
                        }
                        else
                        {
                            xiuReal = row.GetInt64(1);
                        }
                    }
                }

                dice = Dice.RollOn(
                    AutoLoseDice,
                    taiReal > 0 || xiuReal > 0 ? (taiReal <= xiuReal ? Side.Tai : Side.Xiu) : AutoLose.Winner(bets));
            }
        }

        // The virtual jackpot (docs/THIET-KE-HU.md §7, §13.8): after the set result and auto-lose, on the dice they left. Its step runs
        // in a savepoint and counts only once that savepoint is released: a step that failed leaves the dice and the round as they would
        // be with no jackpot at all (CLAUDE.md rule 12). Off, none of it runs.
        if (_jackpotOn)
        {
            JackpotPop? decided;
            await transaction.SaveAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
            try
            {
                decided = await CloseJackpotAsync(connection, transaction, gameId, roundId, bets, rakeBasisPoints, overrideApplied, dice, cancellationToken).ConfigureAwait(false);
                await transaction.ReleaseAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception refused) when (refused is PostgresException or InvalidOperationException or ArgumentException or CrowdDisplayException)
            {
                // The database, or the close's own checks (a crowd's bet without its chunk, shares that do not add up): no pop and no
                // contribution this round — the round still closes, and its ask is cancelled at the next close. Never a cancellation
                // or a broken connection: the whole close stops, and its driver asks again.
                await transaction.RollbackAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
                JackpotRefused(logger ?? (ILogger)NullLogger.Instance, roundId, refused);
                decided = null;
            }

            if (decided is { Status: JackpotPopStatus.Popped } pop)
            {
                // An admin's pop lays its pattern; the round's own rule pops on the pattern it already shows.
                dice = TaiXiuClassicJackpotRule.DiceFor(pop.Gate);
            }
        }

        var outcome = RoundRules.Resolve(bets, dice, rakeBasisPoints);

        await using (var refunds = new NpgsqlCommand(
            """
            UPDATE game.bet AS b
               SET refund = coalesce(v.refund, 0)
              FROM game.bet AS a
              LEFT JOIN unnest($2::bigint[], $3::bigint[]) AS v(id, refund) ON v.id = a.id
             WHERE a.round_id = $1 AND b.id = a.id
            """,
            connection,
            transaction))
        {
            refunds.Parameters.Add(Bigint(roundId));
            refunds.Parameters.Add(Bigints(outcome.Refunds.Select(r => r.BetId)));
            refunds.Parameters.Add(Bigints(outcome.Refunds.Select(r => r.Amount)));
            await refunds.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var players = new NpgsqlCommand(
            """
            UPDATE game.round_player AS p
               SET refund = v.refund, payout = v.payout, rake = v.rake
              FROM unnest($2::bigint[], $3::bigint[], $4::bigint[], $5::bigint[]) AS v(player_id, refund, payout, rake)
             WHERE p.round_id = $1 AND p.player_id = v.player_id
            """,
            connection,
            transaction))
        {
            players.Parameters.Add(Bigint(roundId));
            players.Parameters.Add(Bigints(outcome.Players.Select(p => p.PlayerId)));
            players.Parameters.Add(Bigints(outcome.Players.Select(p => p.Refund)));
            players.Parameters.Add(Bigints(outcome.Players.Select(p => p.Payout)));
            players.Parameters.Add(Bigints(outcome.Players.Select(p => p.Rake)));
            var written = await players.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (written != outcome.Players.Count)
            {
                throw new InvalidOperationException($"Round {roundId}: {written} positions written for {outcome.Players.Count} players.");
            }
        }

        await using (var close = new NpgsqlCommand(
            $"""
            UPDATE game.round AS r
               SET status = 2, closed_at = clock_timestamp(), die1 = $5, die2 = $6, die3 = $7, matched = $8
             WHERE r.id = $4 AND r.status = 1 AND {HeldBy("r", "$1", "$2", "$3")}
            """,
            connection,
            transaction))
        {
            AddLease(close, lease);
            close.Parameters.Add(Bigint(roundId));
            close.Parameters.Add(Smallint((short)dice.First));
            close.Parameters.Add(Smallint((short)dice.Second));
            close.Parameters.Add(Smallint((short)dice.Third));
            close.Parameters.Add(Bigint(outcome.Matched));
            if (await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                // The lease lapsed while the outcome was being written: nothing of it is kept.
                return false;
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    // identity.player.kind (V003, V019): the only kind with a wallet a jackpot pays, and the crowd's pools.
    private const short RealPlayerKind = 1;
    private const short CrowdKind = 3;

    // Any dice: balancing — the refunds and every bet's matched part — does not depend on them.
    private static readonly Dice AnyDice = new(1, 2, 3);

    /// <summary>
    /// The close's jackpot step (docs/THIET-KE-HU.md §13.8), in the close's transaction, after its claim waited out every bet batch:
    /// who stands on each side (gate = <see cref="Side"/>) with what MATCHED there — the round's one list of bets, balanced —, then
    /// the pool's close (<see cref="JackpotStore.CloseRoundWithinAsync(NpgsqlConnection, NpgsqlTransaction, short, long, long, long, IReadOnlyDictionary{int, IReadOnlyList{JackpotStake}}, bool, JackpotClose, Func{int, IReadOnlyList{int}}, CancellationToken)"/>):
    /// the round's contribution (<see cref="TaiXiuClassicJackpotRule.ContributionBase"/>), its ask decided — cancelled when a result was set
    /// (<paramref name="forced"/>) —, a pop shared out by stake. A real player (<c>identity.player.kind</c> = 1, read here) stands
    /// with its wallet: its share is paid before the settlement. Every other kind stands as a name and is never paid: a crowd pool
    /// as the names and amounts its chunk shows in the session detail (game.crowd_chunk, the bet's refund spread over its shares as
    /// <see cref="CrowdDisplay.RefundShares"/> spreads it), anyone else under its own name. The round pops by its own result too
    /// (<see cref="TaiXiuClassicJackpotRule.GateByRule"/>): <paramref name="dice"/> — what the set result and auto-lose left — against
    /// the bets the round's session detail lists on each side (<see cref="CrowdDisplay.RowsOnEachSide"/>), when no ask popped it.
    /// </summary>
    private static async Task<JackpotPop?> CloseJackpotAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        short gameId,
        long roundId,
        IReadOnlyList<PlacedBet> bets,
        int rakeBasisPoints,
        bool forced,
        Dice dice,
        CancellationToken cancellationToken)
    {
        var balanced = RoundRules.Resolve(bets, AnyDice, rakeBasisPoints);
        var refunds = balanced.Refunds.ToDictionary(refund => refund.BetId, refund => refund.Amount);

        long sid;
        await using (var round = new NpgsqlCommand("SELECT r.sid FROM game.round AS r WHERE r.id = $1", connection, transaction))
        {
            round.Parameters.Add(Bigint(roundId));
            sid = (long)(await round.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Round {roundId} is not there for its jackpot."));
        }

        // Each bet's bettor as the close finds it, and a crowd pool's chunk: its identities, their names joined now, its amounts.
        var bettors = new Dictionary<long, (short Kind, string Name, long[]? Ids, string[] Names, long[]? Amounts, Guid RequestId, DateTimeOffset PlacedAt)>();
        await using (var read = new NpgsqlCommand(
            """
            SELECT b.id, p.kind, p.display_name, c.identity_ids,
                   ARRAY(SELECT n.display_name
                           FROM unnest(c.identity_ids) WITH ORDINALITY AS u (id, k)
                           JOIN identity.player AS n ON n.id = u.id
                          ORDER BY u.k),
                   c.amounts, b.request_id, b.placed_at
              FROM game.bet AS b
              JOIN identity.player AS p ON p.id = b.player_id
              LEFT JOIN game.crowd_chunk AS c ON c.request_id = b.request_id AND c.round_id = b.round_id
             WHERE b.round_id = $1
            """,
            connection,
            transaction))
        {
            read.Parameters.Add(Bigint(roundId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bettors.Add(
                    reader.GetInt64(0),
                    (reader.GetInt16(1),
                     reader.GetString(2),
                     reader.IsDBNull(3) ? null : reader.GetFieldValue<long[]>(3),
                     reader.GetFieldValue<string[]>(4),
                     reader.IsDBNull(5) ? null : reader.GetFieldValue<long[]>(5),
                     reader.GetGuid(6),
                     reader.GetFieldValue<DateTimeOffset>(7)));
            }
        }

        var walletStake = 0L;
        var wallets = new Dictionary<int, List<JackpotStake>>();
        var names = new Dictionary<int, List<JackpotStake>>();
        foreach (var bet in bets)
        {
            if (!bettors.TryGetValue(bet.BetId, out var bettor))
            {
                throw new InvalidOperationException($"Round {roundId}: bet {bet.BetId} was not found again for the jackpot.");
            }

            var gate = (int)bet.Side;
            var refund = refunds.GetValueOrDefault(bet.BetId);
            var matched = bet.Amount - refund;
            if (bettor.Kind == RealPlayerKind)
            {
                if (bettor.Ids is not null)
                {
                    throw new InvalidOperationException($"Round {roundId}: the real player's bet {bet.BetId} has a crowd chunk.");
                }

                On(wallets, gate).Add(new JackpotStake(bet.PlayerId, bettor.Name, matched, Wallet: true));
                walletStake = checked(walletStake + matched);
            }
            else if (bettor.Ids is { } ids)
            {
                var amounts = bettor.Amounts ?? [];
                if (ids.Length == 0 || bettor.Names.Length != ids.Length || amounts.Length != ids.Length || amounts.Sum() != bet.Amount)
                {
                    throw new InvalidOperationException(
                        $"Round {roundId}: the chunk of bet {bet.BetId} shows {bettor.Names.Length} name(s) and {amounts.Sum()} in {amounts.Length} share(s) for a bet of {bet.Amount}.");
                }

                var shareRefunds = CrowdDisplay.RefundShares(amounts, refund);
                for (var i = 0; i < ids.Length; i++)
                {
                    On(names, gate).Add(new JackpotStake(ids[i], bettor.Names[i], amounts[i] - shareRefunds[i]));
                }
            }
            else if (bettor.Kind == CrowdKind)
            {
                throw new InvalidOperationException($"Round {roundId}: the crowd's bet {bet.BetId} has no chunk.");
            }
            else
            {
                On(names, gate).Add(new JackpotStake(bet.PlayerId, bettor.Name, matched));
            }
        }

        var shown = TaiXiuClassicJackpotRule.ContributionBase(balanced) - walletStake;
        if (shown < 0)
        {
            throw new InvalidOperationException($"Round {roundId}: the real players matched more than the round.");
        }

        // The round's own result (docs/THIET-KE-HU.md §13.8): its final dice against the bets its session detail lists on each side —
        // counted as the detail shows them, by the one count the reconciliation uses too.
        var listed = CrowdDisplay.RowsOnEachSide(
            roundId,
            [.. bets.Select(bet =>
            {
                var bettor = bettors[bet.BetId];
                return new ReadBet(bet.Side, bettor.Name, bet.Amount, refunds.GetValueOrDefault(bet.BetId), bettor.PlacedAt, bettor.RequestId, bettor.Kind == CrowdKind);
            })],
            bettors.Values
                .Where(bettor => bettor.Ids is not null)
                .ToDictionary(bettor => bettor.RequestId, bettor => new StoredChunk(bettor.Names, bettor.Amounts ?? [])));
        var byRule = TaiXiuClassicJackpotRule.GateByRule(dice, listed.Tai, listed.Xiu) is { } ruleGate
            ? new JackpotByRule(ruleGate, TaiXiuClassicJackpotRule.ResultsFor(ruleGate))
            : null;

        return await JackpotStore.CloseRoundWithinAsync(
                connection,
                transaction,
                gameId,
                roundId,
                sid,
                walletStake,
                wallets.ToDictionary(entry => entry.Key, entry => (IReadOnlyList<JackpotStake>)entry.Value),
                forced,
                new JackpotClose(shown, names.ToDictionary(entry => entry.Key, entry => (IReadOnlyList<JackpotStake>)entry.Value)),
                TaiXiuClassicJackpotRule.ResultsFor,
                byRule,
                cancellationToken)
            .ConfigureAwait(false);

        static List<JackpotStake> On(Dictionary<int, List<JackpotStake>> byGate, int gate) =>
            byGate.TryGetValue(gate, out var standing) ? standing : byGate[gate] = [];
    }

    /// <summary>
    /// Freezes an open round to void it (1 → 5) when the game stops with nobody to hand it to — no money moves;
    /// <see cref="VoidAsync"/> refunds it. Like closing, it waits for the bet batches in flight and none can follow. It
    /// applies only while the round is NOT YET DUE to close on the database's clock: the third part of what one lease can
    /// do with one open round, each part a condition of its own statement (review P5.6 round 3, D3-2) —
    /// <list type="bullet">
    /// <item>taken after the round's close time (no driver was there): <see cref="FreezeMissedCloseAsync"/>, and nothing else;</item>
    /// <item>there at the close time, and the round due: <see cref="CloseAsync"/>, and nothing else;</item>
    /// <item>there, and the round not yet due: this freeze, and nothing else.</item>
    /// </list>
    /// So at most one of the three applies, whatever order a caller asks them in, however long each takes to arrive, and
    /// whatever a refusal of another one meant; a caller that was refused by all three asks again. False when the round
    /// is not open, is due, or the lease is not held.
    /// </summary>
    public async Task<bool> FreezeForVoidAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        // One reading of the clock decides and stamps: a round frozen here was frozen before its close time. That is
        // true of the READING, which is made — like every value of SET — before the statement waits for the batches
        // that hold the row FOR SHARE (tried by hand on PostgreSQL 18: a second reading in SET came 27 µs after this
        // one, the two seconds of waiting after both); the write lands after that wait — the role's lock timeout at the
        // most — and carries the reading's stamp. So no test can tell this stamp from a second reading: review P5.6
        // round 4, D4-5.
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.round AS r
               SET status = 5, closed_at = clock.at
              FROM clock
             WHERE r.id = $4 AND r.status = 1 AND r.closes_at > clock.at AND {HeldBy("r", "$1", "$2", "$3")}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Freezes an open round whose close was MISSED (1 → 5): the lease was taken after the round's close time, on the
    /// database's clock — no driver was there when betting had to close, and the round is refunded, never played late (the
    /// owner's E7). The other half of <see cref="CloseAsync"/>'s refusal: for one round and one lease exactly one of the
    /// two can apply, however often and in whatever order they are tried. False when the round is not open, the lease is
    /// not held, or its holder was there at the close time (it closes the round, however late).
    /// </summary>
    public async Task<bool> FreezeMissedCloseAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.round AS r
               SET status = 5, closed_at = clock_timestamp()
             WHERE r.id = $4 AND r.status = 1 AND {HeldBy("r", "$1", "$2", "$3", AbsentAtClose)}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Settles a closed round (2 → 3) in ONE ledger transaction: escrow → each player's refund + payout, and the rake →
    /// house_rake, once for the round. It pays exactly the outcome stored when the round closed — never recomputed — after
    /// checking that the escrow holds every stake and that the outcome adds up to it (<see cref="EscrowMismatchException"/>
    /// otherwise). True when this call settled the round, and — for a round with bets — when an earlier attempt under the
    /// same key already had. False when it is not closed or the lease is not held; that includes a round NOBODY bet in
    /// that is already settled (it has no ledger key to be found applied: it is simply not closed any more). False also
    /// when the round took a bet after this call first looked at it: nothing is applied then, and the next call, which
    /// looks at the frozen round, settles it.
    /// </summary>
    /// <param name="after">
    /// How long after its close the round may be settled, on the DATABASE's clock: before that the call answers false —
    /// from one read that locks nothing — and the caller comes back, however far ahead its own clock runs (the money must
    /// not reach the wallet before the client reveals the dice, docs/THIET-KE-P5.md §4.7). Zero settles a closed round
    /// now: no host asks that any more — a game that stops for good waits for the delay like any settlement, its sockets
    /// being still open (RoundDriver.EndRoundAsync) — the store's own tests do.
    /// </param>
    public Task<bool> SettleAsync(TaiXiuLease lease, long roundId, TimeSpan after, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: true, after, cancellationToken);

    /// <summary>
    /// Refunds every stake of a frozen round (5 → 4) in ONE ledger transaction, with the same escrow check as
    /// <see cref="SettleAsync"/>. True and false as for a settlement: true when this call voided the round or, for a round
    /// with bets, an earlier attempt had; false when it is not frozen to void (a round nobody bet in that is already voided
    /// included), when the lease is not held, or when the round took a bet after this call first looked at it.
    /// </summary>
    public Task<bool> VoidAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: false, TimeSpan.Zero, cancellationToken);

    /// <param name="after">The least time since the round was frozen (its closed_at), on the database's clock: $5 of the transition.</param>
    private async Task<bool> PayOutAsync(TaiXiuLease lease, long roundId, bool settle, TimeSpan after, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentOutOfRangeException.ThrowIfLessThan(after, TimeSpan.Zero);
        var (from, to) = settle ? (RoundStatus.Closed, RoundStatus.Settled) : (RoundStatus.Voiding, RoundStatus.Voided);
        var stampColumn = settle ? "settled_at" : "voided_at";

        // "Not yet" is answered by a look that locks nothing (review P5.6 round 2, M2-3). The transition's time condition
        // is met only inside the ledger transaction, after every account was locked: a caller that asks early — its clock
        // runs ahead of the database's — read every position and locked every player's account to learn "not yet", each
        // time it asked. The look is a FILTER, not the fence: it answers only for a round it sees not due; whatever else
        // it sees goes on to the transition below, which keeps the condition and decides.
        if (after > TimeSpan.Zero && await NotYetDueAsync(roundId, from, after, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // Read before, and outside, the transaction: it says which accounts to lock (they are locked before the round row)
        // and nothing more. A batch may still commit and the round freeze after it, so neither path below trusts it for
        // what the round holds (CLAUDE.md rules 11 and 18): each checks again in the statement that ends the round.
        var seen = await ReadPositionsAsync(roundId, cancellationToken).ConfigureAwait(false);

        // A jackpot pop's real players are paid once the round may be settled — never before its dice are out — and BEFORE its own
        // settlement, which then reads their balances with the shares in them (docs/THIET-KE-HU.md §6): one transfer keyed by the pop,
        // applied once however often this runs; an outcome not known throws, and the settlement is asked again with the same key.
        // Whatever the switch says now: a share decided at a close is owed. No pop, nothing. After the read above, not before it:
        // that read stays the call's first statement, the one the race tests stop the call after (TaiXiuRaceTests).
        if (settle)
        {
            await JackpotStore.PayWalletSharesAsync(dataSource, ledger, gameId, roundId, cancellationToken).ConfigureAwait(false);
        }
        var transition = $"""
            UPDATE game.round AS r
               SET status = {(short)to}, {stampColumn} = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)from} AND {HeldBy("r", "$1", "$2", "$3")}
               AND r.closed_at + $5 * interval '1 millisecond' <= clock_timestamp()
            """;

        if (seen.Count == 0)
        {
            // Nobody bet: no money to move, and the ledger takes no transaction without two accounts. The statement itself
            // requires it: a round with a position is never ended here, where its escrow would stay full for good.
            await using var command = dataSource.CreateCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.round_player AS p WHERE p.round_id = r.id)");
            AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            command.Parameters.Add(Bigint(Milliseconds(after)));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var players = seen.Select(p => p.PlayerId).ToList();
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, players, cancellationToken).ConfigureAwait(false);
        if (mains.Count != players.Count)
        {
            // Sign-up opens the account with the player, in one transaction: a player without one is a broken invariant —
            // told apart here from a position the lock list missed, which the transaction below answers "not done".
            throw new InvalidOperationException(
                $"Round {roundId}: players without a main account: {string.Join(", ", players.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.RoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var totalRake = settle ? seen.Sum(p => p.Rake ?? 0) : 0;
        var houseRake = totalRake > 0
            ? await ledger.EnsureAccountAsync(AccountKind.HouseRake, null, cancellationToken).ConfigureAwait(false)
            : (AccountId?)null;

        var toLock = mains.Values.Append(escrow).ToList();
        if (houseRake is { } rakeAccount)
        {
            toLock.Add(rakeAccount);
        }

        var key = IdempotencyKey.From($"tx:{(settle ? "settle" : "void")}:{roundId.ToString(CultureInfo.InvariantCulture)}");
        var reference = new LedgerReference(LedgerReferenceKind.GameRound, roundId);
        var intent = $"taixiu round {roundId.ToString(CultureInfo.InvariantCulture)} {(settle ? "settle" : "void")}";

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
                            command.Parameters.Add(Bigint(Milliseconds(after)));
                            if (await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
                            {
                                throw new TransitionRefusedException();
                            }
                        }

                        // The transition holds the round row, and the round was frozen before it: no batch can write a
                        // position any more. THIS read is what the round ends with, and what is paid.
                        IReadOnlyList<PositionRecord> positions;
                        await using (var command = context.CreateCommand(SelectPositions))
                        {
                            positions = await ReadPositionsAsync(command, roundId, ct).ConfigureAwait(false);
                        }

                        return PayOutPostings(roundId, settle, positions, mains, escrow, houseRake, balances);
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
    /// Whether round <paramref name="roundId"/> is in <paramref name="status"/> and was frozen less than
    /// <paramref name="after"/> ago, on the database's clock: one read, no lock.
    /// </summary>
    internal async Task<bool> NotYetDueAsync(long roundId, RoundStatus status, TimeSpan after, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT EXISTS (SELECT 1
                             FROM game.round AS r
                            WHERE r.id = $1 AND r.status = {(short)status}
                              AND r.closed_at + $2 * interval '1 millisecond' > clock_timestamp())
            """);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Bigint(Milliseconds(after)));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <param name="positions">The round's positions as read inside the transaction, after its transition.</param>
    /// <param name="mains">The main accounts the transaction locked: those of the players seen before it began.</param>
    /// <param name="houseRake">The rake account, when the transaction locked it.</param>
    private static List<Posting> PayOutPostings(
        long roundId,
        bool settle,
        IReadOnlyList<PositionRecord> positions,
        IReadOnlyDictionary<long, AccountId> mains,
        AccountId escrow,
        AccountId? houseRake,
        IReadOnlyDictionary<AccountId, long> balances)
    {
        long stakes = 0;
        long returned = 0;
        long rake = 0;
        var postings = new List<Posting>(positions.Count + 2);
        foreach (var position in positions)
        {
            if (!mains.TryGetValue(position.PlayerId, out var main))
            {
                // A position written after the lock list was read: its account is not locked, and it is never paid from
                // the older list instead. Nothing is applied; the caller's next call reads the frozen round.
                throw new LockListOutdatedException();
            }

            long credit;
            if (settle)
            {
                if (position.Refund is not { } refund || position.Payout is not { } payout || position.Rake is not { } playerRake)
                {
                    throw new EscrowMismatchException(roundId, $"player {position.PlayerId} has no stored outcome");
                }

                credit = checked(refund + payout);
                rake = checked(rake + playerRake);
            }
            else
            {
                credit = position.Stake;
            }

            stakes = checked(stakes + position.Stake);
            returned = checked(returned + credit);
            postings.Add(new Posting(main, credit));
        }

        // The brake (CLAUDE.md rule 16): the escrow holds every stake, and what goes out of it is every stake — no more,
        // no less. Anything else is a bug upstream; nothing is paid by numbers that do not add up.
        if (balances[escrow] != stakes)
        {
            throw new EscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {stakes} staked");
        }

        if (checked(returned + rake) != stakes)
        {
            throw new EscrowMismatchException(roundId, $"the outcome pays {returned} + {rake} rake for {stakes} staked");
        }

        postings.Add(new Posting(escrow, -stakes));
        if (rake > 0)
        {
            // No rake account locked: the list was read before the round closed, when no position had a rake yet.
            postings.Add(new Posting(houseRake ?? throw new LockListOutdatedException(), rake));
        }

        return postings;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Posts a batch of bets as ONE ledger transaction (docs/THIET-KE-P5.md §4.5): the players' main accounts and the
    /// round's escrow are locked; the round is read FOR SHARE (a close waits for this batch, or this batch for the close —
    /// a bet is in the frozen set exactly when its batch committed first) and must take bets on the database's clock; the
    /// logins are checked live, and each its bettor's own, in the transaction (the third money check, THIET-KE-P4 §4.5.4); <see cref="BetAdmission"/>
    /// decides each bet on what was read; the taken bets, positions and side totals are written; the stakes move from the
    /// players to the escrow. A batch that takes nothing applies nothing. Resend a batch whose outcome was not known with
    /// the SAME <see cref="BetBatch.Key"/>: what the first attempt applied is read back.
    /// </summary>
    public async Task<BetBatchOutcome> PostBetBatchAsync(BetBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Bets.Count == 0)
        {
            throw new ArgumentException("A batch holds at least one bet.", nameof(batch));
        }

        if (batch.Bets.Any(b => b.AllIn))
        {
            // An all-in is Tài Xỉu MD5's (Md5.TaiXiuMd5RoundStore): staked here, it would stake what the client sent.
            throw new ArgumentException("The balanced Tài Xỉu takes no all-in bet.", nameof(batch));
        }

        var players = batch.Bets.Select(b => b.PlayerId).Distinct().ToList();
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, players, cancellationToken).ConfigureAwait(false);
        if (mains.Count != players.Count)
        {
            // Sign-up opens the account with the player, in one transaction: a player without one is a broken invariant.
            throw new InvalidOperationException($"Players without a main account: {string.Join(", ", players.Where(p => !mains.ContainsKey(p)))}.");
        }

        // The round's first batch opens its escrow account (OpenAsync opens none); every later one finds it.
        var escrow = await ledger.EnsureAccountAsync(AccountKind.RoundEscrow, batch.RoundId, cancellationToken).ConfigureAwait(false);
        var playerOfAccount = mains.ToDictionary(m => m.Value, m => m.Key);
        var key = IdempotencyKey.From($"tx:bet:{batch.RoundId.ToString(CultureInfo.InvariantCulture)}:{batch.Key}");
        var now = time.GetUtcNow();
        BetBatchOutcome? decided = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.GameRound, batch.RoundId),
                    BatchIntent(batch),
                    mains.Values.Append(escrow).ToList(),
                    async (context, balances, ct) =>
                    {
                        // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                        decided = null;
                        var (postings, outcome) = await TakeBetsAsync(context, gameId, batch, now, escrow, playerOfAccount, balances, ct).ConfigureAwait(false);
                        decided = outcome;
                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            return result.Status == PostingStatus.Applied
                ? decided ?? throw new InvalidOperationException("An applied batch left no decisions.")
                : await ReadAppliedBatchAsync(batch, cancellationToken).ConfigureAwait(false);
        }
        catch (NothingTakenException refused)
        {
            return refused.Outcome;
        }
    }

    private static async Task<(IEnumerable<Posting> Postings, BetBatchOutcome Outcome)> TakeBetsAsync(
        LedgerTransactionContext context,
        short gameId,
        BetBatch batch,
        DateTimeOffset now,
        AccountId escrow,
        Dictionary<AccountId, long> playerOfAccount,
        IReadOnlyDictionary<AccountId, long> balances,
        CancellationToken cancellationToken)
    {
        bool open;
        long minimumStake;
        // The round of THIS store's game only: a round of another version of the family (MD5's, house-banked, its reserve held out of a
        // fund) is never staked here — its id is refused at the door, before anything is written.
        await using (var round = context.CreateCommand(
            "SELECT r.status = 1 AND clock_timestamp() < r.closes_at, r.min_stake FROM game.round AS r WHERE r.id = $1 AND r.game_id = $2 FOR SHARE"))
        {
            round.Parameters.Add(Bigint(batch.RoundId));
            round.Parameters.Add(Smallint(gameId));
            await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Round {batch.RoundId} is not a round of game {gameId}.");
            }

            open = reader.GetBoolean(0);
            minimumStake = reader.GetInt64(1);
        }

        // Each live login with its player: a bet is taken on its OWN player's session (BetAdmission), and the player whose
        // account must be active is the bettor, not whoever the login belongs to.
        var live = new Dictionary<long, long>();
        await using (var logins = context.CreateCommand(
            $"""
            SELECT l.id, l.player_id
              FROM identity.login AS l
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE l.id = ANY($1) AND {LoginStateSql.IsLive("$2", "$3")}
            """))
        {
            logins.Parameters.Add(Bigints(batch.Bets.Select(b => b.LoginId).Distinct()));
            logins.Parameters.Add(Timestamp(now));
            logins.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
            await using var reader = await logins.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                live.Add(reader.GetInt64(0), reader.GetInt64(1));
            }
        }

        var sides = new Dictionary<long, Side>();
        await using (var positions = context.CreateCommand(
            "SELECT p.player_id, p.side FROM game.round_player AS p WHERE p.round_id = $1 AND p.player_id = ANY($2)"))
        {
            positions.Parameters.Add(Bigint(batch.RoundId));
            positions.Parameters.Add(Bigints(batch.Bets.Select(b => b.PlayerId).Distinct()));
            await using var reader = await positions.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                sides[reader.GetInt64(0)] = (Side)reader.GetInt16(1);
            }
        }

        var playerBalances = balances.Where(b => b.Key != escrow).ToDictionary(b => playerOfAccount[b.Key], b => b.Value);
        var decisions = BetAdmission.Decide(batch.Bets, open, minimumStake, live, sides, playerBalances);
        var taken = decisions.Where(d => d.Accepted).Select(d => d.Request).ToList();
        var refused = decisions.Where(d => !d.Accepted).ToDictionary(d => d.Request.RequestId, d => d.Refusal);
        if (taken.Count == 0)
        {
            throw new NothingTakenException(new BetBatchOutcome(new Dictionary<Guid, BetReceipt>(), refused));
        }

        // Per player: side, stake and count of the bets taken. A player new to the round adds to its side's players.
        var byPlayer = taken
            .GroupBy(b => b.PlayerId)
            .Select(g => (Player: g.Key, Side: g.First().Side, Stake: g.Sum(b => b.Amount), Count: g.Count(), New: !sides.ContainsKey(g.Key)))
            .ToList();

        var stakes = new Dictionary<long, long>();
        await using (var upsert = context.CreateCommand(
            """
            INSERT INTO game.round_player AS p (round_id, player_id, side, stake, bets)
            SELECT $1, v.player_id, v.side, v.stake, v.bets
              FROM unnest($2::bigint[], $3::smallint[], $4::bigint[], $5::integer[]) AS v(player_id, side, stake, bets)
            ON CONFLICT (round_id, player_id) DO UPDATE
               SET stake = p.stake + EXCLUDED.stake, bets = p.bets + EXCLUDED.bets
             WHERE p.side = EXCLUDED.side
            RETURNING p.player_id, p.stake
            """))
        {
            upsert.Parameters.Add(Bigint(batch.RoundId));
            upsert.Parameters.Add(Bigints(byPlayer.Select(p => p.Player)));
            upsert.Parameters.Add(Smallints(byPlayer.Select(p => (short)p.Side)));
            upsert.Parameters.Add(Bigints(byPlayer.Select(p => p.Stake)));
            upsert.Parameters.Add(Integers(byPlayer.Select(p => p.Count)));
            await using var reader = await upsert.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                stakes[reader.GetInt64(0)] = reader.GetInt64(1);
            }
        }

        if (stakes.Count != byPlayer.Count)
        {
            // A position on the other side appeared after it was read: batches of one round are serialized by the escrow
            // lock, so this is a bug — and the bets' foreign key would refuse the bet anyway.
            throw new InvalidOperationException($"Round {batch.RoundId}: {byPlayer.Count - stakes.Count} positions were not written.");
        }

        await using (var insert = context.CreateCommand(
            """
            INSERT INTO game.bet (request_id, round_id, player_id, login_id, side, amount)
            SELECT v.request_id, $1, v.player_id, v.login_id, v.side, v.amount
              FROM unnest($2::uuid[], $3::bigint[], $4::bigint[], $5::smallint[], $6::bigint[])
                   WITH ORDINALITY AS v(request_id, player_id, login_id, side, amount, arrival)
             ORDER BY v.arrival
            """))
        {
            insert.Parameters.Add(Bigint(batch.RoundId));
            insert.Parameters.Add(Uuids(taken.Select(b => b.RequestId)));
            insert.Parameters.Add(Bigints(taken.Select(b => b.PlayerId)));
            insert.Parameters.Add(Bigints(taken.Select(b => b.LoginId)));
            insert.Parameters.Add(Smallints(taken.Select(b => (short)b.Side)));
            insert.Parameters.Add(Bigints(taken.Select(b => b.Amount)));
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var totals = new Dictionary<Side, (long Stake, long Players)>();
        await using (var sideTotals = context.CreateCommand(
            """
            UPDATE game.round_side AS s
               SET stake = s.stake + v.stake, players = s.players + v.players
              FROM unnest($2::smallint[], $3::bigint[], $4::integer[]) AS v(side, stake, players)
             WHERE s.round_id = $1 AND s.side = v.side
            RETURNING s.side, s.stake, s.players
            """))
        {
            var bySide = byPlayer.GroupBy(p => p.Side).ToList();
            sideTotals.Parameters.Add(Bigint(batch.RoundId));
            sideTotals.Parameters.Add(Smallints(bySide.Select(g => (short)g.Key)));
            sideTotals.Parameters.Add(Bigints(bySide.Select(g => g.Sum(p => p.Stake))));
            sideTotals.Parameters.Add(Integers(bySide.Select(g => g.Count(p => p.New))));
            await using var reader = await sideTotals.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                totals[(Side)reader.GetInt16(0)] = (reader.GetInt64(1), reader.GetInt32(2));
            }
        }

        var receipts = taken.ToDictionary(
            b => b.RequestId,
            b => new BetReceipt(stakes[b.PlayerId], totals[b.Side].Stake, totals[b.Side].Players));
        var mainOf = playerOfAccount.ToDictionary(p => p.Value, p => p.Key);
        var postings = byPlayer
            .Select(p => new Posting(mainOf[p.Player], -p.Stake))
            .Append(new Posting(escrow, byPlayer.Sum(p => p.Stake)))
            .ToList();
        return (postings, new BetBatchOutcome(receipts, refused));
    }

    /// <summary>
    /// A batch found already applied — resent after an outcome that was not known: which of its bets went in is read back,
    /// with the current totals as their receipts. The others were refused; why was not kept.
    /// </summary>
    internal async Task<BetBatchOutcome> ReadAppliedBatchAsync(BetBatch batch, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT b.request_id, p.stake, s.stake, s.players
              FROM game.bet AS b
              JOIN game.round_player AS p ON p.round_id = b.round_id AND p.player_id = b.player_id
              JOIN game.round_side AS s ON s.round_id = b.round_id AND s.side = b.side
             WHERE b.request_id = ANY($1)
            """);
        command.Parameters.Add(Uuids(batch.Bets.Select(b => b.RequestId)));
        var taken = new Dictionary<Guid, BetReceipt>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                taken[reader.GetGuid(0)] = new BetReceipt(reader.GetInt64(1), reader.GetInt64(2), reader.GetInt32(3));
            }
        }

        var refused = batch.Bets.Where(b => !taken.ContainsKey(b.RequestId)).ToDictionary(b => b.RequestId, _ => (BetRefusal?)null);
        return new BetBatchOutcome(taken, refused);
    }

    /// <summary>
    /// The fate of a batch whose outcome is not known (a COMMIT without an answer), once it is SEALED — read, never
    /// posted: null while the round is still open (status 1); from then on which of its bets are in the round, by request
    /// id, with the totals as they stand (as <see cref="ReadAppliedBatchAsync"/> reads them); the others not taken.
    /// </summary>
    /// <remarks>
    /// Sealed, because a batch writes only while it holds the round's row FOR SHARE and finds it open, and whatever took
    /// the round out of "open" — the close, a freeze — locked that row first: it waited for every such batch. So a
    /// snapshot that shows the new status shows every batch that committed, all of them before it; and every attempt
    /// after it reads a round that takes no bets and applies nothing. ONE statement, so that the status and the bets are
    /// of one snapshot: read apart, the bets first, a batch and the close could both commit between the two reads, and a
    /// bet that is in the round would be answered "not taken".
    /// </remarks>
    public async Task<BetBatchOutcome?> ReadBetBatchFateAsync(BetBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        await using var command = dataSource.CreateCommand(
            """
            SELECT r.status, b.request_id, p.stake, s.stake, s.players
              FROM game.round AS r
              LEFT JOIN game.bet AS b ON b.round_id = r.id AND b.request_id = ANY($2)
              LEFT JOIN game.round_player AS p ON p.round_id = b.round_id AND p.player_id = b.player_id
              LEFT JOIN game.round_side AS s ON s.round_id = b.round_id AND s.side = b.side
             WHERE r.id = $1
            """);
        command.Parameters.Add(Bigint(batch.RoundId));
        command.Parameters.Add(Uuids(batch.Bets.Select(b => b.RequestId)));
        var taken = new Dictionary<Guid, BetReceipt>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Round {batch.RoundId} does not exist.");
            }

            if ((RoundStatus)reader.GetInt16(0) == RoundStatus.Open)
            {
                return null;
            }

            do
            {
                // No bet of the batch in the round: the one row is the round's own, its bet columns NULL.
                if (!await reader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false))
                {
                    taken[reader.GetGuid(1)] = new BetReceipt(reader.GetInt64(2), reader.GetInt64(3), reader.GetInt32(4));
                }
            }
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false));
        }

        var refused = batch.Bets.Where(b => !taken.ContainsKey(b.RequestId)).ToDictionary(b => b.RequestId, _ => (BetRefusal?)null);
        return new BetBatchOutcome(taken, refused);
    }

    /// <summary>What the batch writes, all of it — the key is refused for any other content (IntentHash.OfWithinLocked).</summary>
    private static string BatchIntent(BetBatch batch)
    {
        var text = new StringBuilder("taixiu bets round ").Append(batch.RoundId.ToString(CultureInfo.InvariantCulture));
        foreach (var bet in batch.Bets)
        {
            text.Append(CultureInfo.InvariantCulture, $"|{bet.RequestId:N}:{bet.LoginId}:{bet.PlayerId}:{(byte)bet.Side}:{bet.Amount}");
        }

        return text.ToString();
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reads shared by the transitions
    // ---------------------------------------------------------------------------------------------------------------------

    internal static async Task<List<PlacedBet>> ReadBetsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long roundId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT b.id, b.player_id, b.side, b.amount FROM game.bet AS b WHERE b.round_id = $1 ORDER BY b.id",
            connection,
            transaction);
        command.Parameters.Add(Bigint(roundId));
        var bets = new List<PlacedBet>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bets.Add(new PlacedBet(reader.GetInt64(0), reader.GetInt64(1), (Side)reader.GetInt16(2), reader.GetInt64(3)));
        }

        return bets;
    }

    public async Task<IReadOnlyList<PositionRecord>> ReadPositionsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(SelectPositions);
        return await ReadPositionsAsync(command, roundId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs <see cref="SelectPositions"/> on the connection — and in the transaction — of <paramref name="command"/>.</summary>
    internal static async Task<IReadOnlyList<PositionRecord>> ReadPositionsAsync(NpgsqlCommand command, long roundId, CancellationToken cancellationToken)
    {
        command.Parameters.Add(Bigint(roundId));
        var positions = new List<PositionRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            positions.Add(ReadPosition(reader));
        }

        return positions;
    }

    public async Task<PositionRecord?> ReadPositionAsync(long roundId, long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectPosition} WHERE p.round_id = $1 AND p.player_id = $2");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Bigint(playerId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadPosition(reader) : null;
    }

    public async Task<IReadOnlyList<RefundedBettorRecord>> ReadRefundedBettorsAsync(
        long fromSid, long untilSid, DateTimeOffset since, CancellationToken cancellationToken)
    {
        // The sessions by their index (uq_round_sid) — the few a caller passed over, never the game's history — then each
        // refunded round's positions by their key, which begins with the round. Only a refunded round has a voided_at
        // (ck_round_voided).
        await using var command = dataSource.CreateCommand(
            """
            SELECT r.sid, r.voided_at, p.player_id
              FROM game.round AS r
              JOIN game.round_player AS p ON p.round_id = r.id
             WHERE r.game_id = $1 AND r.sid BETWEEN $2 AND $3 AND r.voided_at >= $4
             ORDER BY r.sid, p.player_id
            """);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(fromSid));
        command.Parameters.Add(Bigint(untilSid));
        command.Parameters.Add(Timestamp(since.ToUniversalTime()));
        var bettors = new List<RefundedBettorRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bettors.Add(new RefundedBettorRecord(reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetInt64(2)));
        }

        return bettors;
    }

    public async Task<SideTotals> ReadSideTotalsAsync(long roundId, CancellationToken cancellationToken)
    {
        // The crowd's players (P7c §7): a pool's position is shown as the crowd names of its chunks whose bets are in the
        // round — a chunk whose bet never landed is never shown — so the count a player sees is the names the round's
        // session detail lists (1007), and it only grows as chunks land.
        await using var command = dataSource.CreateCommand(
            """
            SELECT s.side, s.stake, s.players,
                   (SELECT count(DISTINCT i.id)::int
                      FROM game.crowd_chunk AS c
                      JOIN game.bet AS b ON b.request_id = c.request_id AND b.round_id = c.round_id
                      CROSS JOIN LATERAL unnest(c.identity_ids) AS i (id)
                     WHERE c.round_id = s.round_id AND c.side = s.side)
                 - (SELECT count(*)::int
                      FROM game.round_player AS rp
                      JOIN game.crowd_pool AS cp ON cp.player_id = rp.player_id
                     WHERE rp.round_id = s.round_id AND rp.side = s.side)
              FROM game.round_side AS s
             WHERE s.round_id = $1
            """);
        command.Parameters.Add(Bigint(roundId));
        var totals = new SideTotals(0, 0, 0, 0);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var crowd = reader.GetInt32(3);
            totals = (Side)reader.GetInt16(0) == Side.Tai
                ? totals with { TaiStake = reader.GetInt64(1), TaiPlayers = reader.GetInt32(2) + crowd, TaiCrowd = crowd }
                : totals with { XiuStake = reader.GetInt64(1), XiuPlayers = reader.GetInt32(2) + crowd, XiuCrowd = crowd };
        }

        return totals;
    }

    public async Task<IReadOnlyList<RoundRecord>> ReadHistoryAsync(int count, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.game_id = $1 AND r.status IN (2, 3) ORDER BY r.sid DESC LIMIT $2");
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(count));
        var rounds = new List<RoundRecord>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rounds.Add(ReadRound(reader));
        }

        rounds.Reverse();
        return rounds;
    }

    public async Task<long?> ReadJackpotShownAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT amount FROM game.jackpot_pool WHERE game_id = $1");
        command.Parameters.Add(Smallint(gameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long amount ? amount : null;
    }

    public async Task<TaiXiuJackpotAtClose?> ReadJackpotAtCloseAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT j.amount,
                   (SELECT p.amount FROM game.jackpot_pop AS p
                     WHERE p.game_id = j.game_id AND p.round_id = $2 AND p.status = {(short)JackpotPopStatus.Popped})
              FROM game.jackpot_pool AS j
             WHERE j.game_id = $1
            """);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(roundId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new TaiXiuJackpotAtClose(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1))
            : null;
    }

    public Task<TaiXiuJackpotPage> ReadJackpotPopsAsync(int skip, int limit, CancellationToken cancellationToken) =>
        new TaiXiuClassicJackpotHistoryStore(dataSource).ReadPopsAsync(skip, limit, cancellationToken);

    public async Task<SessionDetailRecord?> ReadSessionDetailAsync(long sid, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        RoundRecord? round;
        // Settled only: a round closed a moment ago has its dice, but the client still shakes them (review P5.6, N-2).
        // Asked for a refunded session — it has nothing to show, and never will — the newest settled one before it is
        // served, under its own number: the client's popup takes its session from the answer
        // (TaiXiuSessionAnalyticsView.ts:270), so its "<" walks on past a refund instead of asking for it at every click,
        // and "Thống kê" opens right after one (review P5.6, C-12). Both lookups go by the sessions' index (uq_round_sid).
        await using (var command = dataSource.CreateCommand(
            $"""
            {SelectRound}
             WHERE r.game_id = $1 AND r.status = 3
               AND r.sid = CASE (SELECT asked.status FROM game.round AS asked WHERE asked.game_id = $1 AND asked.sid = $2)
                               WHEN 3 THEN $2
                               WHEN 4 THEN (SELECT max(earlier.sid) FROM game.round AS earlier
                                             WHERE earlier.game_id = $1 AND earlier.sid < $2 AND earlier.status = 3)
                           END
            """))
        {
            command.Parameters.Add(Smallint(gameId));
            command.Parameters.Add(Bigint(sid));
            round = await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
        }

        if (round is null)
        {
            return null;
        }

        // The newest bets (E9), shown in the order they were placed. Names are joined now, never copied (T13).
        await using var bets = dataSource.CreateCommand(
            """
            SELECT b.side, p.display_name, b.amount, b.refund, b.placed_at, b.request_id, p.kind = 3
              FROM game.bet AS b
              JOIN identity.player AS p ON p.id = b.player_id
             WHERE b.round_id = $1
             ORDER BY b.id DESC
             LIMIT $2
            """);
        bets.Parameters.Add(Bigint(round.Id));
        bets.Parameters.Add(Integer(limit));
        var read = new List<ReadBet>();
        await using (var reader = await bets.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                read.Add(new ReadBet(
                    (Side)reader.GetInt16(0),
                    reader.GetString(1),
                    reader.GetInt64(2),
                    reader.IsDBNull(3) ? throw new InvalidOperationException($"Round {round.Id} has dice and a bet without its refund.") : reader.GetInt64(3),
                    reader.GetFieldValue<DateTimeOffset>(4),
                    reader.GetGuid(5),
                    reader.GetBoolean(6)));
            }
        }

        read.Reverse();

        // The crowd's chunks (P7c §6.2): each shown as the shares stored with it, its names joined now as every name is.
        var chunks = new Dictionary<Guid, StoredChunk>();
        await using (var stored = dataSource.CreateCommand(
            """
            SELECT c.request_id,
                   ARRAY(SELECT p.display_name
                           FROM unnest(c.identity_ids) WITH ORDINALITY AS u (id, n)
                           JOIN identity.player AS p ON p.id = u.id
                          ORDER BY u.n),
                   c.amounts
              FROM game.crowd_chunk AS c
             WHERE c.round_id = $1
            """))
        {
            stored.Parameters.Add(Bigint(round.Id));
            await using var reader = await stored.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                chunks[reader.GetGuid(0)] = new StoredChunk(reader.GetFieldValue<string[]>(1), reader.GetFieldValue<long[]>(2));
            }
        }

        return new SessionDetailRecord(round, CrowdDisplay.Expand(round.Id, read, chunks));
    }

    public async Task<IReadOnlyList<BetHistoryRecord>> ReadBetHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfNegative(take);
        // Settled rounds only: a refunded round has no result to show, and the client has no way to show "refunded" (E9).
        await using var command = dataSource.CreateCommand(
            """
            SELECT r.sid, p.side, r.die1, r.die2, r.die3, p.stake, p.refund, p.payout, p.placed_at
              FROM game.round_player AS p
              JOIN game.round AS r ON r.id = p.round_id
             WHERE p.player_id = $1 AND r.game_id = $2 AND r.status = 3
             ORDER BY p.round_id DESC
            OFFSET $3
             LIMIT $4
            """);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(take));
        var items = new List<BetHistoryRecord>(take);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new BetHistoryRecord(
                reader.GetInt64(0),
                (Side)reader.GetInt16(1),
                new Dice(reader.GetInt16(2), reader.GetInt16(3), reader.GetInt16(4)),
                reader.GetInt64(5),
                reader.GetInt64(6),
                reader.GetInt64(7),
                reader.GetFieldValue<DateTimeOffset>(8)));
        }

        return items;
    }

    private const string SelectPosition =
        "SELECT p.player_id, p.side, p.stake, p.refund, p.payout, p.rake FROM game.round_player AS p";

    /// <summary>Every position of round $1, by player.</summary>
    internal const string SelectPositions = $"{SelectPosition} WHERE p.round_id = $1 ORDER BY p.player_id";

    private static PositionRecord ReadPosition(NpgsqlDataReader reader) => new(
        reader.GetInt64(0),
        (Side)reader.GetInt16(1),
        reader.GetInt64(2),
        reader.IsDBNull(3) ? null : reader.GetInt64(3),
        reader.IsDBNull(4) ? null : reader.GetInt64(4),
        reader.IsDBNull(5) ? null : reader.GetInt64(5));

    /// <summary>A round's columns, of the row <c>r</c>, in the order <see cref="ReadRound"/> reads them.</summary>
    private const string RoundColumns =
        """
        r.id, r.sid, r.status, r.bet_ms, r.pay_ms, r.rake_bp, r.min_stake, r.opens_at, r.closes_at,
               r.closed_at, r.settled_at, r.voided_at, r.die1, r.die2, r.die3, r.matched
        """;

    internal const string SelectRound = $"SELECT {RoundColumns} FROM game.round AS r";

    internal static async Task<RoundRecord?> ReadRoundAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRound(reader) : null;
    }

    /// <summary>How many columns <see cref="RoundColumns"/> names: what follows them in a row starts at this ordinal.</summary>
    private const int RoundColumnCount = 16;

    /// <summary>The columns <see cref="RoundColumns"/> names, first in the reader's current row.</summary>
    private static RoundRecord ReadRound(NpgsqlDataReader reader)
    {
        DateTimeOffset? At(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);
        var dice = reader.IsDBNull(12)
            ? (Dice?)null
            : new Dice(reader.GetInt16(12), reader.GetInt16(13), reader.GetInt16(14));
        return new RoundRecord(
            reader.GetInt64(0),
            reader.GetInt64(1),
            (RoundStatus)reader.GetInt16(2),
            new RoundParameters(
                TimeSpan.FromMilliseconds(reader.GetInt32(3)),
                TimeSpan.FromMilliseconds(reader.GetInt32(4)),
                reader.GetInt32(5),
                reader.GetInt64(6)),
            reader.GetFieldValue<DateTimeOffset>(7),
            reader.GetFieldValue<DateTimeOffset>(8),
            At(9),
            At(10),
            At(11),
            dice,
            reader.IsDBNull(15) ? null : reader.GetInt64(15));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The fence and parameters
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The lease named by the parameters is still this game's, under that epoch, and not expired — on the database's
    /// clock. <paramref name="round"/> is the alias of a game.round row whose game it fences, or null for this game;
    /// <paramref name="and"/> is one more condition on the lease row <c>held</c>.
    /// </summary>
    internal static string HeldBy(string? round, string holder, string epoch, string game, string? and = null) => $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {(round is null ? game : $"{round}.game_id")} AND held.game_id = {game}
                   AND held.holder_id = {holder} AND held.epoch = {epoch} AND held.expires_at > clock_timestamp(){(and is null ? "" : $" AND {and}")})
        """;

    /// <summary>
    /// The lease <c>held</c> was already taken when round <c>r</c> had to close: its driver was there, and closes the round
    /// (the owner's E7). acquired_at never moves without the epoch — only an acquisition writes it (the epoch may move
    /// without it: <see cref="TryAcquireLeaseAsync"/>) — so the close asks once, in its claim: its last statement
    /// fences the epoch.
    /// </summary>
    internal const string PresentAtClose = "held.acquired_at <= r.closes_at";

    /// <summary>The lease <c>held</c> was taken after round <c>r</c> had to close: nobody was there, the round is refunded.</summary>
    private const string AbsentAtClose = "held.acquired_at > r.closes_at";

    /// <summary>
    /// No open round of lease row <c>l</c>'s game is past its close time at <c>clock.at</c>: what taking a lease its
    /// holder OFFERED requires (review P5.6 round 2, D2-1 and D2-2). Taken then, the lease would be stamped after that
    /// round's close time: its new holder "was not there" (<see cref="AbsentAtClose"/>) and could only refund the round —
    /// while the holder that offered it was there, and still is (its lease has not expired), and closes the round,
    /// however late. So a hand-over never makes a missed close: with the acquisition stamped clock.at, whoever takes an
    /// offered lease is <see cref="PresentAtClose"/> for a round still open. An offer that reached the database late, or
    /// that nobody could answer until the close time had passed, waits for its holder's close. An EXPIRED lease is free
    /// whatever the round: its holder is gone, by the lease's own definition.
    /// </summary>
    private const string NoCloseOverdue =
        "NOT EXISTS (SELECT 1 FROM game.round AS due WHERE due.game_id = l.game_id AND due.status = 1 AND due.closes_at < clock.at)";

    /// <summary>The lease row <c>l</c> still names this holder and this epoch — nobody took it — expired or not.</summary>
    private const string OwnLeaseRow = "l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2";

    /// <summary>The lease row <c>l</c> as held — the same condition as <see cref="HeldBy"/>, on the row itself.</summary>
    private const string LeaseRow = $"{OwnLeaseRow} AND l.expires_at > clock_timestamp()";

    /// <summary>$1 holder, $2 epoch, $3 game: the parameters <see cref="HeldBy"/> and the lease rows name.</summary>
    internal void AddLease(NpgsqlCommand command, TaiXiuLease lease)
    {
        command.Parameters.Add(Uuid(lease.HolderId));
        command.Parameters.Add(Bigint(lease.Epoch));
        command.Parameters.Add(Smallint(gameId));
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

    private static NpgsqlParameter Integers(IEnumerable<int> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer, Value = values.ToArray() };

    private static NpgsqlParameter Smallints(IEnumerable<short> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = values.ToArray() };

    private static NpgsqlParameter Uuids(IEnumerable<Guid> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid, Value = values.ToArray() };

    /// <summary>A transition inside a ledger transaction did not apply: the work rolls everything back.</summary>
    private sealed class TransitionRefusedException() : Exception("The round transition did not apply.");

    /// <summary>
    /// The frozen round names an account its settlement or void did not lock — the lock list was read before the round
    /// took its last bets, or before it closed: the work rolls everything back, the transition included.
    /// </summary>
    private sealed class LockListOutdatedException() : Exception("The round changed after its accounts to lock were read.");

    /// <summary>Every bet of a batch was refused: the work rolls back, the ledger applies nothing.</summary>
    private sealed class NothingTakenException(BetBatchOutcome outcome) : Exception("Every bet of the batch was refused.")
    {
        public BetBatchOutcome Outcome { get; } = outcome;
    }

    /// <summary>
    /// What the read of many positions is given: its own command timeout (<see cref="BoundedStatements"/>), the budget the
    /// game host's database door gives any of its work — as the balances read for a screen
    /// (<see cref="PostgresLedger.BalanceRead"/>). On a connection that died without a reset it ends after 5 s + the pool's
    /// connect timeout (3 s) = 8 s.
    /// </summary>
    public static readonly TimeSpan PositionsRead = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The positions of the pairs ($1 their rounds, $2 their players, place by place), each pair once: the six columns
    /// <see cref="ReadPosition"/> reads, in its order, then the round's id.
    /// </summary>
    internal const string SelectPositionsOfPairs =
        """
        SELECT p.player_id, p.side, p.stake, p.refund, p.payout, p.rake, p.round_id
        FROM (SELECT DISTINCT k.round_id, k.player_id FROM unnest($1::bigint[], $2::bigint[]) AS k (round_id, player_id)) AS k
        JOIN game.round_player AS p ON p.round_id = k.round_id AND p.player_id = k.player_id
        """;

    /// <summary>
    /// One statement for every pair: the rows of game.round_player by their key (round_id, player_id), whatever rounds
    /// the pairs name. A pair asked twice is read once.
    /// </summary>
    public async Task<IReadOnlyDictionary<(long RoundId, long PlayerId), PositionRecord>> ReadPositionsAsync(
        IReadOnlyList<(long RoundId, long PlayerId)> pairs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        var found = new Dictionary<(long RoundId, long PlayerId), PositionRecord>(pairs.Count);
        await using var command = dataSource.CreateCommand(SelectPositionsOfPairs, PositionsRead);
        command.Parameters.Add(Bigints(pairs.Select(pair => pair.RoundId)));
        command.Parameters.Add(Bigints(pairs.Select(pair => pair.PlayerId)));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            found.Add((reader.GetInt64(6), reader.GetInt64(0)), ReadPosition(reader));
        }

        return found;
    }
}
