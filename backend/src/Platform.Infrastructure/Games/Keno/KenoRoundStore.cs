using System.Data;
using System.Globalization;
using System.Text;
using Games.Keno;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Keno;

/// <summary>
/// A Keno game's rounds in the database — the round IS its row (docs/THIET-KE-KENO.md §4.3–4.7), on the pattern of Roulette's store:
/// every transition is an UPDATE conditional on the status it leaves, checked to touch one row (CLAUDE.md rule 18), fenced by the lease
/// epoch the driver holds; transitions that move money do it in the same ledger transaction
/// (<see cref="PostgresLedger.PostWithinLockedAsync"/>). A transition that does not apply returns false and changes nothing: the caller
/// reads the round again and decides from what it finds. The family's store: the game id is a parameter (415), never written in.
/// </summary>
/// <remarks>
/// A round holds no balls until its CLOSE draws them (V240's trigger keeps them there), and nothing changes once betting has stopped. The
/// close locks the round FOR UPDATE — it waits for every bet batch and ticket order in flight (they hold the row FOR SHARE) and none can
/// follow — so the balls are chosen knowing every ticket: no draw may hit a jackpot ticket in full while the jackpots do not pop
/// (<see cref="Jackpots"/>, the owner's choice of 2026-11-05). The money is computed at the settlement from the frozen bets and tickets
/// with <see cref="RoundRules.Settle"/>. A side bet request names the player's TOTAL on each gate (<see cref="BetRequest"/>); a ticket
/// is bought whole and never changed (<see cref="BuyTicketsAsync"/>). Times that decide a round are the database's
/// (<c>clock_timestamp()</c>).
/// </remarks>
public sealed class KenoRoundStore(NpgsqlDataSource dataSource, PostgresLedger ledger, TimeProvider time, short gameId, IConfiguration? configuration = null) : IKenoRoundStore
{
    /// <inheritdoc />
    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    /// <summary>The lease's statements and the driver's reads: one row by its key, bounded as Sicbo's are (two seconds).</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>The longest command id a ticket row keeps (V240 ck_keno_ticket_command).</summary>
    public const int LongestCommandId = 128;

    /// <summary>Why a close cancelled the admin's set result: shown on the admin page (docs/THIET-KE-KENO.md §4.7).</summary>
    public static string HitsAJackpot(long gn) =>
        $"Ván #{gn.ToString(CultureInfo.InvariantCulture)}: bộ bi của lệnh làm một vé trúng trọn hũ, mà hũ chưa nổ — lệnh bị huỷ, ván quay bằng máy.";

    /// <summary>The cryptographic source of the balls and of the admin levers: the draw, the auto-lose roll, the order set balls fall in.</summary>
    private static readonly CryptoRandomSource Drawer = new();

    /// <summary>The close's savepoint before the levers' statements: refused, they are undone and the close goes on with a fair draw.</summary>
    private const string LeverSavepoint = "levers";

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease (as RouletteRoundStore's, for its game and its own rounds)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes the lease when it is free — expired, offered by a draining holder while no open round is past its close, or held by this
    /// same host — and bumps the epoch. Asked again by the holder id the row still names, it keeps the stamp of its first acquisition.
    /// Null when another host holds it.
    /// </summary>
    public async Task<KenoLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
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
            ? new KenoLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(KenoLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE {OwnLeaseRow}",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(KenoLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand($"UPDATE game.lease AS l SET offered = true WHERE {LeaseRow}", QuickStatement);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading rounds
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<KenoRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.game_id = $1 ORDER BY r.gn DESC LIMIT 1", QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<KenoRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken)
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
        return new KenoRoundSeen(reader.IsDBNull(0) ? null : ReadRound(reader), reader.GetFieldValue<DateTimeOffset>(RoundColumnCount));
    }

    public async Task<KenoRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.id = $1 AND r.game_id = $2");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<KenoStanding> ReadStandingAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {RoundColumns},
                   l.holder_host, l.holder_id, l.epoch, l.acquired_at, l.expires_at, l.offered, clock_timestamp()
              FROM game.lease AS l
              LEFT JOIN LATERAL (SELECT newest.* FROM game.keno_round AS newest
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
        var holder = reader.IsDBNull(Lease) ? null : new KenoLease(reader.GetString(Lease), reader.GetGuid(Lease + 1), reader.GetInt64(Lease + 2));
        return new KenoStanding(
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
    /// Opens the next round: game number one above the last, the schedule from the database's clock, no balls yet. Null when it cannot:
    /// the lease is not held, the switch is closed, the newest round is still live, or it was settled and its end has not come on the
    /// database's clock. No escrow account is opened here: the first bet batch or ticket order opens it.
    /// </summary>
    public async Task<KenoRoundRecord?> OpenAsync(KenoLease lease, RoundSchedule schedule, long minimumStake, CancellationToken cancellationToken)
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
            INSERT INTO game.keno_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at)
            SELECT $4, coalesce((SELECT max(p.gn) FROM game.keno_round AS p WHERE p.game_id = $4), 0) + 1, $5,
                   clock.at, clock.at + $6 * interval '1 millisecond', clock.at + $7 * interval '1 millisecond',
                   clock.at + $8 * interval '1 millisecond', clock.at + $9 * interval '1 millisecond',
                   clock.at + $10 * interval '1 millisecond'
              FROM clock
             WHERE {HeldBy(null, "$1", "$2", "$3")}
               AND {GameSwitchStore.IsOpen("$4")}
               AND NOT EXISTS (SELECT 1
                                 FROM (SELECT p.status, p.ends_at
                                         FROM game.keno_round AS p
                                        WHERE p.game_id = $4
                                        ORDER BY p.gn DESC
                                        LIMIT 1) AS last
                                WHERE last.status IN ({(short)KenoRoundStatus.Open}, {(short)KenoRoundStatus.Closed}, {(short)KenoRoundStatus.Voiding})
                                   OR (last.status = {(short)KenoRoundStatus.Settled} AND clock.at < last.ends_at))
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

        KenoRoundRecord opened;
        await using (var read = new NpgsqlCommand($"{SelectRound} WHERE r.id = $1", connection, transaction))
        {
            read.Parameters.Add(Bigint(roundId));
            opened = await ReadRoundAsync(read, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Keno round {roundId} is not in the transaction that inserted it.");
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return opened;
    }

    /// <summary>
    /// Closes betting (1 → 2) and writes the balls — no money moves. The round is locked FOR UPDATE, which waits for every bet batch and
    /// ticket order in flight (they hold the row FOR SHARE) and none can follow; the balls are chosen on fresh reads of the round's bets
    /// and tickets. While public sign-up is closed (the lab, docs/TINH-NANG-CHO-PHEP.md) the admin's levers run first
    /// (docs/THIET-KE-KENO.md §4.13): the pending set of ten (game.keno_result_override, taken FOR UPDATE SKIP LOCKED, falling in an order
    /// drawn here, marked applied), else auto-lose (game.result_control, only with bets or tickets in the round: of
    /// <see cref="AutoLose.Candidates"/> fair draws, one that keeps the house the most, <see cref="AutoLose.Worst"/>). Otherwise — and
    /// without a configuration (tests), or while sign-up is open — a fair draw. Whatever chooses them, the balls never hit a jackpot ticket in
    /// full while the jackpots do not pop: a set that would is cancelled with the reason (<see cref="HitsAJackpot"/>) and the round is drawn
    /// fairly; a fair draw that would is drawn again (<see cref="Jackpots.Avoiding"/>); and should no draw miss them all, the round is
    /// frozen to be refunded instead (<see cref="KenoClose.Frozen"/>): a brake that fails, closes (CLAUDE.md rule 16). A lever statement
    /// the database refuses rolls back to the savepoint and the round closes on a fair draw: a lever is never in the way of the close. Not
    /// closed when the round is not open, not yet due on the database's clock, or the lease is not held — or was taken only AFTER the close
    /// time: no driver was there, and the round is refunded (<see cref="FreezeMissedCloseAsync"/>).
    /// </summary>
    public Task<KenoClose> CloseAsync(KenoLease lease, long roundId, CancellationToken cancellationToken) =>
        CloseAsync(lease, roundId, null, cancellationToken);

    /// <summary>
    /// The close (<see cref="CloseAsync(KenoLease, long, CancellationToken)"/>) deciding the game's jackpot asks in its transaction when
    /// <paramref name="jackpot"/> is given — the jackpots on (docs/THIET-KE-KENO.md §4.15; the host passes it only in the lab, as the levers) —, with the
    /// tickets the virtual table showed bought. The asks of both pools are read after the lock, the earliest first: one pop a round. The order of the
    /// levers (docs/THIET-KE-HU.md §7): a set result first — the asks are then cancelled —, then an ask that can be laid (<see cref="JackpotPops.Plan"/>:
    /// the balls hold a ticket of its tier in full, never a player's ticket of the other tier) — auto-lose gives way to it —, then auto-lose. Every pool
    /// takes the round's tickets of its tier, and the popped one is shared to every ticket of its tier the balls hold — the players' as real coins
    /// (paid at the settlement, <see cref="JackpotStore.PayWalletSharesAsync"/>), the virtual table's names on the history — with the round's balls and
    /// the winners' numbers kept for the history (V243). Any failure of the jackpots' part throws and the whole close rolls back: balls laid on a
    /// ticket with no pop written would hold up the settlement (it pays a jackpot hit only to a pop) — the driver then closes plainly, and the next
    /// close cancels the ask.
    /// </summary>
    public async Task<KenoClose> CloseAsync(KenoLease lease, long roundId, KenoJackpotClose? jackpot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var levers = configuration is not null && IdentityOptions.RegistrationClosed(configuration);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long gn;
        await using (var locking = new NpgsqlCommand(
            $"""
            {SelectRound}
             WHERE r.id = $4 AND r.status = {(short)KenoRoundStatus.Open} AND r.closes_at <= clock_timestamp()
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
                return new KenoClose(false, null, null);
            }

            gn = locked.Gn;
        }

        // Fresh statements: every batch and order the lock waited for has committed, and none can follow it. The jackpots' asks first, held FOR
        // UPDATE before the levers' savepoint: a pop that can be laid makes auto-lose give way.
        var tickets = await ReadTicketsAsync(new NpgsqlCommand(RoundTicketsSql, connection, transaction), roundId, cancellationToken).ConfigureAwait(false);
        var sight = jackpot is null ? null : await SeeJackpotsAsync(connection, transaction, roundId, tickets, jackpot, cancellationToken).ConfigureAwait(false);
        Draw? balls = null;
        KenoLever? lever = null;
        long? appliedOverride = null;
        if (levers)
        {
            await transaction.SaveAsync(LeverSavepoint, cancellationToken).ConfigureAwait(false);
            try
            {
                (balls, lever, appliedOverride) = await PullLeversAsync(
                    connection, transaction, roundId, gn, tickets, autoLose: sight?.Plan is null, cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException)
            {
                await transaction.RollbackAsync(LeverSavepoint, cancellationToken).ConfigureAwait(false);
                (balls, lever, appliedOverride) = (null, null, null);
            }
        }

        if (balls is null && sight?.Plan is { } laid)
        {
            (balls, lever) = (laid.Balls, KenoLever.Jackpot);
        }

        balls ??= Jackpots.Avoiding(tickets, Drawer);
        if (balls is null)
        {
            await using var freeze = new NpgsqlCommand(
                $"""
                UPDATE game.keno_round AS r
                   SET status = {(short)KenoRoundStatus.Voiding}, closed_at = clock_timestamp()
                 WHERE r.id = $4 AND r.status = {(short)KenoRoundStatus.Open} AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
                """,
                connection,
                transaction);
            AddLease(freeze, lease);
            freeze.Parameters.Add(Bigint(roundId));
            if (await freeze.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Keno round {roundId} was locked to close and did not freeze.");
            }

            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new KenoClose(false, null, null, Frozen: true);
        }

        await using (var close = new NpgsqlCommand(
            $"""
            UPDATE game.keno_round AS r
               SET status = {(short)KenoRoundStatus.Closed}, closed_at = clock_timestamp(), balls = $5, steered = $6
             WHERE r.id = $4 AND r.status = {(short)KenoRoundStatus.Open} AND r.closes_at <= clock_timestamp()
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
                throw new InvalidOperationException($"Keno round {roundId} was locked to close and did not close.");
            }
        }

        if (appliedOverride is { } overrideId)
        {
            await using var mark = new NpgsqlCommand(
                "UPDATE game.keno_result_override SET status = 2, applied_round_id = $2, applied_at = clock_timestamp() WHERE id = $1 AND status = 1",
                connection,
                transaction);
            mark.Parameters.Add(Bigint(overrideId));
            mark.Parameters.Add(Bigint(roundId));
            if (await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Keno round {roundId}: the set result {overrideId} it laid is no longer pending.");
            }
        }

        var popped = sight is null
            ? null
            : await DecideJackpotsAsync(connection, transaction, roundId, gn, balls, lever, tickets, jackpot!, sight, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new KenoClose(true, balls, lever, Popped: popped);
    }

    /// <summary>
    /// What the jackpots see of a closing round, after its lock: the asks of both pools for the round, held FOR UPDATE, and the pop the earliest that
    /// can be laid would make (<see cref="JackpotPops.Plan"/>) — the players' tickets of its tier first, else the virtual table's.
    /// </summary>
    private async Task<KenoJackpotSight> SeeJackpotsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, IReadOnlyList<PlacedTicket> tickets, KenoJackpotClose jackpot, CancellationToken cancellationToken)
    {
        var asks = new Dictionary<JackpotTier, JackpotPop>();
        foreach (var tier in KenoJackpots.Tiers)
        {
            if (await JackpotStore.ReadAskedWithinAsync(connection, transaction, KenoJackpots.PoolOf(GameId, tier), roundId, cancellationToken).ConfigureAwait(false) is { } ask)
            {
                asks[tier] = ask;
            }
        }

        var crowd = Shown(jackpot);
        foreach (var (tier, ask) in asks.OrderBy(entry => entry.Value.Id))
        {
            if (JackpotPops.Plan(tier, tickets, crowd, Drawer) is { } plan)
            {
                return new KenoJackpotSight(asks, plan, ask.Id);
            }
        }

        return new KenoJackpotSight(asks, null, null);
    }

    /// <summary>The virtual table's tickets as the rules take them: under their names' ids, numbered below every ticket of the database.</summary>
    private static List<PlacedTicket> Shown(KenoJackpotClose jackpot) =>
        [.. jackpot.Tickets.Select(ticket => new PlacedTicket(-ticket.Index, ticket.PlayerId, ticket.Index, ticket.Numbers, ticket.Amount))];

    /// <summary>
    /// The jackpots' part of the close, after the balls are written: an ask that does not pop is cancelled first, with the reason the operator is told
    /// (a set result laid the balls; the other tier popped; no ticket of its tier could be laid; no ticket of its tier); then each pool takes the round
    /// (<see cref="JackpotStore.CloseRoundWithinAsync(NpgsqlConnection, NpgsqlTransaction, short, long, long, long, IReadOnlyDictionary{int, IReadOnlyList{JackpotStake}}, bool, JackpotClose, Func{int, IReadOnlyList{int}}, CancellationToken)"/>):
    /// its tier's tickets, the players' and the virtual table's, add to it, and the popping one is shared to every ticket of its tier the balls hold —
    /// each player by the sum of its winning tickets, each name by its own —, its results the target's numbers. The pop, with the round's balls and
    /// each winner's numbers kept for the history; null when nothing popped. Anything amiss throws: the close rolls back whole.
    /// </summary>
    private async Task<JackpotPop?> DecideJackpotsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long roundId,
        long gn,
        Draw balls,
        KenoLever? lever,
        IReadOnlyList<PlacedTicket> tickets,
        KenoJackpotClose jackpot,
        KenoJackpotSight sight,
        CancellationToken cancellationToken)
    {
        var plan = lever == KenoLever.Jackpot ? sight.Plan ?? throw new InvalidOperationException($"Keno round {roundId} was laid for a jackpot with no plan.") : null;
        var crowd = Shown(jackpot);
        foreach (var (tier, ask) in sight.Asks)
        {
            if (plan is not null && ask.Id == sight.PoppingAsk)
            {
                continue;
            }

            // An ask before the popping one could not be laid (they are tried oldest first); one after it found the round popped. Auto-lose runs only
            // when no ask can be laid: its round's asks are cancelled for what stopped them, not for it.
            var reason = lever == KenoLever.SetResult ? JackpotStore.Reasons.ForcedAtClose(gn)
                : plan is not null && ask.Id > sight.PoppingAsk ? KenoJackpots.Reasons.OnePopARound(gn, tier, plan.Tier)
                : tickets.Any(ticket => ticket.Numbers.Count == (int)tier) || crowd.Any(ticket => ticket.Numbers.Count == (int)tier) ? KenoJackpots.Reasons.CannotLay(gn, tier)
                : KenoJackpots.Reasons.NoTicket(gn, tier);
            await using var cancel = new NpgsqlCommand(
                $"UPDATE game.jackpot_pop SET status = {(short)JackpotPopStatus.Cancelled}, decided_at = clock_timestamp(), reason = $2 WHERE id = $1 AND status = {(short)JackpotPopStatus.Asked}",
                connection,
                transaction);
            cancel.Parameters.Add(Bigint(ask.Id));
            cancel.Parameters.Add(Text(reason));
            if (await cancel.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Keno round {roundId}: the jackpot ask {ask.Id} was locked asked and did not end.");
            }
        }

        // The winners of the pop, the players' and the names', and the players' display names for their shares.
        IReadOnlyList<PlacedTicket> winners = plan is null ? [] : JackpotPops.Winners(plan.Tier, balls, tickets);
        IReadOnlyList<PlacedTicket> shownWinners = plan is null ? [] : JackpotPops.Winners(plan.Tier, balls, crowd);
        var names = winners.Count == 0
            ? new Dictionary<long, string>()
            : await ReadDisplayNamesAsync(connection, transaction, [.. winners.Select(ticket => ticket.PlayerId).Distinct()], cancellationToken).ConfigureAwait(false);
        JackpotPop? popped = null;
        foreach (var tier in KenoJackpots.Tiers)
        {
            var size = (int)tier;
            var walletStake = tickets.Where(ticket => ticket.Numbers.Count == size).Sum(ticket => ticket.Amount);
            var virtualStake = jackpot.Tickets.Where(ticket => ticket.Numbers.Count == size).Sum(ticket => ticket.Amount);
            var popping = plan?.Tier == tier;
            var wallets = new Dictionary<int, IReadOnlyList<JackpotStake>>();
            var shown = new Dictionary<int, IReadOnlyList<JackpotStake>>();
            if (popping)
            {
                wallets[size] = [.. winners.GroupBy(ticket => ticket.PlayerId).OrderBy(player => player.Key)
                    .Select(player => new JackpotStake(player.Key, names[player.Key], player.Sum(ticket => ticket.Amount), Wallet: true))];
                shown[size] = [.. shownWinners.GroupBy(ticket => ticket.PlayerId).OrderBy(name => name.Key)
                    .Select(name => new JackpotStake(name.Key, NameOf(jackpot, name.Key), name.Sum(ticket => ticket.Amount)))];
            }

            var decided = await JackpotStore.CloseRoundWithinAsync(
                    connection,
                    transaction,
                    KenoJackpots.PoolOf(GameId, tier),
                    roundId,
                    gn,
                    walletStake,
                    wallets,
                    forced: false,
                    new JackpotClose(virtualStake, shown),
                    _ => plan!.Target,
                    cancellationToken)
                .ConfigureAwait(false);
            if (popping != decided is { Status: JackpotPopStatus.Popped })
            {
                throw new InvalidOperationException(
                    $"Keno round {roundId}: the JP{size} pool came out {decided?.Status.ToString() ?? "undecided"} for a close that {(popping ? "laid" : "did not lay")} its pop.");
            }

            if (popping)
            {
                popped = decided;
                await KeepForTheHistoryAsync(connection, transaction, decided!.Id, balls, [.. winners, .. shownWinners], cancellationToken).ConfigureAwait(false);
            }
        }

        return popped;
    }

    private static string NameOf(KenoJackpotClose jackpot, long playerId) => jackpot.Tickets.First(ticket => ticket.PlayerId == playerId).DisplayName;

    /// <summary>The round's balls and each winner's ticket — the first it bought — as the jackpot's history shows them (V243).</summary>
    private static async Task KeepForTheHistoryAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long popId, Draw balls, IReadOnlyList<PlacedTicket> winners, CancellationToken cancellationToken)
    {
        await using (var round = new NpgsqlCommand("INSERT INTO game.keno_jackpot_round (pop_id, balls) VALUES ($1, $2)", connection, transaction))
        {
            round.Parameters.Add(Bigint(popId));
            round.Parameters.Add(Smallints(balls.Order.Select(ball => (short)ball)));
            await round.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var first = winners
            .GroupBy(ticket => ticket.PlayerId)
            .Select(owner => owner.OrderBy(ticket => ticket.Index).First())
            .OrderBy(ticket => ticket.PlayerId)
            .ToList();
        await using var kept = new NpgsqlCommand(
            """
            INSERT INTO game.keno_jackpot_ticket (pop_id, player_id, numbers)
            SELECT $1, w.player_id, string_to_array(w.numbers, ',')::smallint[]
              FROM unnest($2::bigint[], $3::text[]) AS w (player_id, numbers)
            """,
            connection,
            transaction);
        kept.Parameters.Add(Bigint(popId));
        kept.Parameters.Add(Bigints(first.Select(ticket => ticket.PlayerId)));
        kept.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text,
            Value = first.Select(ticket => string.Join(',', ticket.Numbers.Order().Select(number => number.ToString(CultureInfo.InvariantCulture)))).ToArray(),
        });
        if (await kept.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != first.Count)
        {
            throw new InvalidOperationException($"The jackpot pop {popId}: its winners' tickets were not all kept.");
        }
    }

    private static async Task<Dictionary<long, string>> ReadDisplayNamesAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, IReadOnlyList<long> players, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT p.id, p.display_name FROM identity.player AS p WHERE p.id = ANY ($1)", connection, transaction);
        command.Parameters.Add(Bigints(players));
        var names = new Dictionary<long, string>(players.Count);
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                names[reader.GetInt64(0)] = reader.GetString(1);
            }
        }

        return names.Count == players.Count
            ? names
            : throw new InvalidOperationException($"Players without a name: {string.Join(", ", players.Where(player => !names.ContainsKey(player)))}.");
    }

    /// <summary>The asks of a closing round by tier, and the pop the earliest that can be laid makes (<see cref="PoppingAsk"/> its ask), if any.</summary>
    private sealed record KenoJackpotSight(IReadOnlyDictionary<JackpotTier, JackpotPop> Asks, JackpotPopPlan? Plan, long? PoppingAsk);

    /// <summary>
    /// The admin's levers in the close's transaction, after its lock: the pending set first — laid unless it hits a jackpot ticket in
    /// full, then cancelled with the reason and the round drawn fairly —, else the auto-lose dial, only with bets or tickets in the round,
    /// and only when <paramref name="autoLose"/>: false when a jackpot ask of the round will be laid (docs/THIET-KE-HU.md §7).
    /// No balls: the round is drawn fairly (or laid for the jackpot).
    /// </summary>
    private async Task<(Draw? Balls, KenoLever? Lever, long? AppliedOverride)> PullLeversAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, long gn, IReadOnlyList<PlacedTicket> tickets, bool autoLose, CancellationToken cancellationToken)
    {
        long? pendingId = null;
        short[]? pendingBalls = null;
        await using (var pending = new NpgsqlCommand(
            "SELECT o.id, o.balls FROM game.keno_result_override AS o WHERE o.game_id = $1 AND o.status = 1 FOR UPDATE SKIP LOCKED",
            connection,
            transaction))
        {
            pending.Parameters.Add(Smallint(GameId));
            await using var row = await pending.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await row.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                pendingId = row.GetInt64(0);
                pendingBalls = row.GetFieldValue<short[]>(1);
            }
        }

        if (pendingId is { } id)
        {
            var set = Draw.Shuffled(pendingBalls!.Select(ball => (int)ball), Drawer);
            if (!Jackpots.HitsAny(set, tickets))
            {
                return (set, KenoLever.SetResult, id);
            }

            await using var cancel = new NpgsqlCommand(
                "UPDATE game.keno_result_override SET status = 3, reason = $2 WHERE id = $1 AND status = 1", connection, transaction);
            cancel.Parameters.Add(Bigint(id));
            cancel.Parameters.Add(Text(HitsAJackpot(gn)));
            if (await cancel.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Keno set result {id} was locked pending and did not end.");
            }

            return (null, null, null);
        }

        if (!autoLose)
        {
            return (null, null, null);
        }

        var bets = await ReadBetsAsync(new NpgsqlCommand(RoundBetsSql, connection, transaction), roundId, cancellationToken).ConfigureAwait(false);
        if (bets.Count == 0 && tickets.Count == 0)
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

        return AutoLose.Strikes(percent, Drawer.NextBelow(100)) && AutoLose.Worst(bets, tickets, AutoLose.Candidates, Drawer) is { } worst
            ? (worst, KenoLever.AutoLose, null)
            : (null, null, null);
    }

    /// <summary>Freezes an open round to void it (1 → 5) when the game stops with nobody to hand it to, while it is NOT YET due to close.</summary>
    public async Task<bool> FreezeForVoidAsync(KenoLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.keno_round AS r
               SET status = {(short)KenoRoundStatus.Voiding}, closed_at = clock.at
              FROM clock
             WHERE r.id = $4 AND r.status = {(short)KenoRoundStatus.Open} AND r.closes_at > clock.at
               AND {HeldBy("r", "$1", "$2", "$3")}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>Freezes an open round whose close was MISSED (1 → 5): the lease was taken after the close time; refunded, never played late.</summary>
    public async Task<bool> FreezeMissedCloseAsync(KenoLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.keno_round AS r
               SET status = {(short)KenoRoundStatus.Voiding}, closed_at = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)KenoRoundStatus.Open} AND {HeldBy("r", "$1", "$2", "$3", AbsentAtClose)}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Settles a closed round (2 → 3) at its settlement time on the database's clock, in ONE ledger transaction: the escrow pays every
    /// winning side bet stake × N and every ticket stake × its line's multiple, house_capital takes what is left or pays what is missing,
    /// and each player's result is written. The money is computed here from the frozen bets and tickets and the balls the row has held
    /// since its close (<see cref="RoundRules.Settle"/>), after checking that the escrow holds every stake. True when this call — or an
    /// earlier attempt under the same key — settled it; false when it is not closed, not yet due, the lease is not held, or the round's
    /// players changed after this call first looked.
    /// </summary>
    public Task<bool> SettleAsync(KenoLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: true, cancellationToken);

    /// <summary>Refunds every stake of a frozen round (5 → 4) — side bets and tickets — in ONE ledger transaction, with the same escrow check.</summary>
    public Task<bool> VoidAsync(KenoLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: false, cancellationToken);

    private async Task<bool> PayOutAsync(KenoLease lease, long roundId, bool settle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var (from, to) = settle ? (KenoRoundStatus.Closed, KenoRoundStatus.Settled) : (KenoRoundStatus.Voiding, KenoRoundStatus.Voided);
        var stampColumn = settle ? "settled_at" : "voided_at";

        // "Not yet" is answered by a look that locks nothing; the transition keeps the condition and decides.
        if (settle && await NotYetDueAsync(roundId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // The round's pop, if it popped with players among its winners: their shares before the round's own money (docs/THIET-KE-HU.md §6), so
        // the payment frame reads their balances with them in. Its own key: whoever settles the round, whenever, it is paid once. Only a closed
        // round settles, and only a closed round can have popped (a frozen round never reached its close; a closed one is never refunded).
        if (settle)
        {
            foreach (var pool in KenoJackpots.PoolsOf(GameId))
            {
                await JackpotStore.PayWalletSharesAsync(dataSource, ledger, pool, roundId, cancellationToken).ConfigureAwait(false);
            }
        }

        // Which accounts to lock, read before and outside the transaction — nothing more: the transaction reads again.
        var seen = await ReadPlayersOfRoundAsync(roundId, cancellationToken).ConfigureAwait(false);
        var transition = $"""
            UPDATE game.keno_round AS r
               SET status = {(short)to}, {stampColumn} = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)from} AND {HeldBy("r", "$1", "$2", "$3")}
               {(settle ? "AND r.settles_at <= clock_timestamp()" : string.Empty)}
            """;

        if (seen.Count == 0)
        {
            // Nobody bet: no money to move. The statement itself requires it, so a round with a position never ends here.
            await using var command = dataSource.CreateCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.keno_round_player AS p WHERE p.round_id = r.id)");
            AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, seen, cancellationToken).ConfigureAwait(false);
        if (mains.Count != seen.Count)
        {
            throw new InvalidOperationException(
                $"Keno round {roundId}: players without a main account: {string.Join(", ", seen.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.KenoRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = settle
            ? await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false)
            : (AccountId?)null;
        var toLock = mains.Values.Append(escrow).ToList();
        if (house is { } houseAccount)
        {
            toLock.Add(houseAccount);
        }

        var round = roundId.ToString(CultureInfo.InvariantCulture);
        var key = IdempotencyKey.From($"kn:{(settle ? "settle" : "void")}:{round}");
        var reference = new LedgerReference(LedgerReferenceKind.KenoRound, roundId);
        var intent = $"keno round {round} {(settle ? "settle" : "void")}";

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

                        // The transition holds the round row and the round was frozen before it: no batch or order can write any more.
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
                            throw new KenoEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked");
                        }

                        return settle
                            ? await SettlementPostingsAsync(context, GameId, roundId, positions, mains, escrow, house ?? throw new InvalidOperationException("A settlement locks the house capital."), ct).ConfigureAwait(false)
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
        short gameId,
        long roundId,
        Dictionary<long, long> positions,
        IReadOnlyDictionary<long, AccountId> mains,
        AccountId escrow,
        AccountId house,
        CancellationToken cancellationToken)
    {
        KenoRoundRecord round;
        await using (var command = context.CreateCommand($"{SelectRound} WHERE r.id = $1"))
        {
            command.Parameters.Add(Bigint(roundId));
            round = await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Keno round {roundId} does not exist.");
        }

        var bets = await ReadBetsAsync(context.CreateCommand(RoundBetsSql), roundId, cancellationToken).ConfigureAwait(false);
        var tickets = await ReadTicketsAsync(context.CreateCommand(RoundTicketsSql), roundId, cancellationToken).ConfigureAwait(false);
        var outcome = RoundRules.Settle(
            round.Balls ?? throw new KenoEscrowMismatchException(roundId, "a closed round has no balls"),
            bets,
            tickets);

        // The bets and tickets and the positions are two records of one set of stakes: they agree player by player, or nothing is paid.
        if (outcome.Players.Count != positions.Count
            || outcome.Players.Any(player => !positions.TryGetValue(player.PlayerId, out var stake) || stake != player.Stake))
        {
            throw new KenoEscrowMismatchException(roundId, "the bets and tickets and the positions do not hold the same stakes");
        }

        // The close draws balls that hit a jackpot ticket in full only when it pops that ticket's tier (docs/THIET-KE-KENO.md §4.15): such a ticket
        // is paid nothing by the rules, its share of the pop paid before this transaction. So every hit is of a tier the round popped, and the pop's
        // real players' shares are exactly the hits — player by player, by the sum of their winning tickets — or nothing is paid. A brake that
        // fails closed (CLAUDE.md rule 16) — and a round stopped here has no way out but an operator's hand: the trigger lets a closed round go
        // nowhere but settled, and the game opens no round while it is live (docs/THIET-KE-KENO.md §8).
        var hits = outcome.Tickets.Where(ticket => ticket.Jackpot is not null).ToList();
        var pops = await ReadPopsOfRoundAsync(context, gameId, roundId, cancellationToken).ConfigureAwait(false);
        foreach (var tier in KenoJackpots.Tiers)
        {
            var hit = hits.Where(ticket => ticket.Jackpot == tier).GroupBy(ticket => ticket.Ticket.PlayerId).ToDictionary(player => player.Key, player => player.Sum(ticket => ticket.Ticket.Amount));
            if (!pops.TryGetValue(tier, out var shares))
            {
                if (hit.Count > 0)
                {
                    throw new KenoEscrowMismatchException(roundId, $"{hit.Count} players hold a JP{(int)tier} ticket the balls hit in full while that jackpot did not pop");
                }

                continue;
            }

            if (hit.Count != shares.Count || hit.Any(player => !shares.TryGetValue(player.Key, out var stake) || stake != player.Value))
            {
                throw new KenoEscrowMismatchException(roundId, $"the JP{(int)tier} pop's real players' shares are not the tickets the balls hit in full");
            }
        }

        await using (var write = context.CreateCommand(
            """
            UPDATE game.keno_round_player AS p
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
                throw new InvalidOperationException($"Keno round {roundId}: {written} results written for {outcome.Players.Count} players.");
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

    /// <summary>The tiers the round popped, each with its real players' shares by the stake they were shared on (game.jackpot_share, wallet).</summary>
    private static async Task<Dictionary<JackpotTier, Dictionary<long, long>>> ReadPopsOfRoundAsync(
        LedgerTransactionContext context, short gameId, long roundId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            $"""
            SELECT p.game_id, s.player_id, s.stake
              FROM game.jackpot_pop AS p
              LEFT JOIN game.jackpot_share AS s ON s.pop_id = p.id AND s.wallet
             WHERE p.game_id = ANY ($1) AND p.round_id = $2 AND p.status = {(short)JackpotPopStatus.Popped}
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = KenoJackpots.PoolsOf(gameId).ToArray() });
        command.Parameters.Add(Bigint(roundId));
        var pops = new Dictionary<JackpotTier, Dictionary<long, long>>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var tier = KenoJackpots.TierOf(gameId, reader.GetInt16(0)) ?? throw new InvalidOperationException($"Pool {reader.GetInt16(0)} is not one of game {gameId}'s.");
            if (!pops.TryGetValue(tier, out var shares))
            {
                pops[tier] = shares = [];
            }

            if (!reader.IsDBNull(1))
            {
                shares[reader.GetInt64(1)] = reader.GetInt64(2);
            }
        }

        return pops;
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
                             FROM game.keno_round AS r
                            WHERE r.id = $1 AND r.status = {(short)KenoRoundStatus.Closed} AND r.settles_at > clock_timestamp())
            """);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Side bets (each request names the player's TOTALS, as Roulette's — without its remains rule)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Posts a batch of side bet requests as ONE ledger transaction: the players' main accounts and the round's escrow are locked; the
    /// round is read FOR SHARE (a close waits for this batch, or this batch for the close) and must be betting on the database's clock.
    /// What a player holds is read here, under the lock of their account. A request names the player's TOTAL on each of its gates
    /// (<see cref="BetRequest"/>): one whose (round, player, idx) is already in the round is a resend when the round holds its totals —
    /// answered, nothing taken — and another request under that number when it asks for more, refused; <see cref="BetAdmission"/> decides
    /// the others on what was read, each taking what its totals are above what the player holds; what they take moves from the players to
    /// the escrow with the bets, gate totals and positions. A batch that takes nothing applies nothing. Resend a batch whose outcome was not
    /// known with the SAME key: what the first attempt applied is read back.
    /// </summary>
    public async Task<KenoBetBatchOutcome> PostBetBatchAsync(KenoBetBatch batch, GateLimits limits, CancellationToken cancellationToken)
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

        var escrow = await ledger.EnsureAccountAsync(AccountKind.KenoRoundEscrow, batch.RoundId, cancellationToken).ConfigureAwait(false);
        var playerOfAccount = mains.ToDictionary(m => m.Value, m => m.Key);
        var key = IdempotencyKey.From($"kn:bet:{batch.RoundId.ToString(CultureInfo.InvariantCulture)}:{batch.Key}");
        var now = time.GetUtcNow();
        KenoBetBatchOutcome? decided = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.KenoRound, batch.RoundId),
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
                  ?? throw new InvalidOperationException($"Keno round {batch.RoundId} does not exist.");
        }
        catch (NothingTakenException refused)
        {
            return refused.Outcome;
        }
    }

    /// <summary>
    /// A store takes bets and tickets for its own game's rounds only: read before anything else, so a round of another version of the
    /// family gains nothing from the attempt — not even its escrow account. A round's game never changes (V240's trigger).
    /// </summary>
    private async Task EnsureOwnRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT r.game_id FROM game.keno_round AS r WHERE r.id = $1", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        var game = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as short?
            ?? throw new InvalidOperationException($"Keno round {roundId} does not exist.");
        if (game != GameId)
        {
            throw new InvalidOperationException($"Keno round {roundId} is game {game}'s: the store of game {GameId} takes nothing for it.");
        }
    }

    private static async Task<(IEnumerable<Posting> Postings, KenoBetBatchOutcome Outcome)> TakeBetsAsync(
        LedgerTransactionContext context,
        KenoBetBatch batch,
        GateLimits limits,
        DateTimeOffset now,
        AccountId escrow,
        Dictionary<AccountId, long> playerOfAccount,
        IReadOnlyDictionary<AccountId, long> balances,
        CancellationToken cancellationToken)
    {
        var (open, minimumStake) = await ReadBettingAsync(context, batch.RoundId, cancellationToken).ConfigureAwait(false);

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

        // Requests whose (player, idx) is already in the round: a resend of a request taken before (the client resends a command it has
        // no answer for) when the round already holds every total it names — another request under that number (another tab of the
        // player, numbering on its own) when it asks for more, refused.
        var stored = new HashSet<(long PlayerId, long Index)>();
        await using (var resent = context.CreateCommand(
            """
            SELECT DISTINCT b.player_id, b.idx
              FROM game.keno_bet AS b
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

        var live = await ReadLiveLoginsAsync(context, batch.Requests.Select(r => r.LoginId).Distinct(), now, cancellationToken).ConfigureAwait(false);
        var fresh = batch.Requests.Where(r => !stored.Contains((r.PlayerId, r.Index))).ToList();
        var others = batch.Requests.Where(r => stored.Contains((r.PlayerId, r.Index)) && !already.Contains((r.PlayerId, r.Index))).ToList();
        var balancesByPlayer = balances.Where(b => b.Key != escrow).ToDictionary(b => playerOfAccount[b.Key], b => b.Value);
        var decisions = BetAdmission.Decide(fresh, open, minimumStake, limits, live, held, balancesByPlayer);
        // Taken: what moves money. Accepted with nothing to take — its totals were already the player's — moves none and is answered as
        // already taken; nothing of it is written.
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

        // Stakes as they stand with this batch in: the answers of the taken requests and of the resent ones. The balances too: each read
        // under the lock, less what this batch takes from it.
        var standing = await ReadPlayerStakesAsync(context.CreateCommand(PlayerStakesSql), batch.RoundId, players, cancellationToken).ConfigureAwait(false);
        var balanceAfter = balancesByPlayer.ToDictionary(
            b => b.Key,
            b => b.Value - taken.Where(d => d.Request.PlayerId == b.Key).Sum(d => d.Taken));
        var answers = new Dictionary<Guid, KenoBetAnswer>(batch.Requests.Count);
        foreach (var request in batch.Requests)
        {
            answers[request.RequestId] = refused.TryGetValue(request.RequestId, out var refusal)
                ? new KenoBetAnswer(KenoBetFate.Refused, refusal, Empty, balanceAfter.GetValueOrDefault(request.PlayerId))
                : new KenoBetAnswer(
                    already.Contains((request.PlayerId, request.Index)) || met.Contains(request.RequestId) ? KenoBetFate.AlreadyTaken : KenoBetFate.Taken,
                    null,
                    standing.TryGetValue(request.PlayerId, out var stakes) ? stakes : Empty,
                    balanceAfter.GetValueOrDefault(request.PlayerId));
        }

        var outcome = new KenoBetBatchOutcome(answers);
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

    /// <summary>
    /// The round, read FOR SHARE — the lock a bet batch and a ticket order hold, so a close waits for them or they find it closed: whether
    /// it takes bets now on the database's clock, and its minimum.
    /// </summary>
    private static async Task<(bool Open, long MinimumStake)> ReadBettingAsync(LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        await using var round = context.CreateCommand(
            $"""
            SELECT r.status = {(short)KenoRoundStatus.Open} AND clock_timestamp() >= r.betting_at AND clock_timestamp() < r.closes_at,
                   r.min_stake
              FROM game.keno_round AS r
             WHERE r.id = $1
               FOR SHARE
            """);
        round.Parameters.Add(Bigint(roundId));
        await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Keno round {roundId} does not exist.");
        }

        return (reader.GetBoolean(0), reader.GetInt64(1));
    }

    /// <summary>Each of the logins that is live now, with its player.</summary>
    private static async Task<Dictionary<long, long>> ReadLiveLoginsAsync(
        LedgerTransactionContext context, IEnumerable<long> logins, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var live = new Dictionary<long, long>();
        await using var command = context.CreateCommand(
            $"""
            SELECT l.id, l.player_id
              FROM identity.login AS l
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE l.id = ANY($1) AND {LoginStateSql.IsLive("$2", "$3")}
            """);
        command.Parameters.Add(Bigints(logins));
        command.Parameters.Add(Timestamp(now));
        command.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            live.Add(reader.GetInt64(0), reader.GetInt64(1));
        }

        return live;
    }

    /// <summary>What the requests take — not their totals: a bet row is what one request put on one gate.</summary>
    private static async Task WriteTakenAsync(LedgerTransactionContext context, long roundId, List<BetDecision> taken, CancellationToken cancellationToken)
    {
        var byPlayer = taken.GroupBy(d => d.Request.PlayerId).Select(g => (Player: g.Key, Stake: g.Sum(d => d.Taken))).ToList();
        await AddToPositionsAsync(context, roundId, byPlayer, cancellationToken).ConfigureAwait(false);

        var byGate = taken.SelectMany(d => d.Taking).GroupBy(s => s.GateId).Select(g => (Gate: (short)g.Key, Stake: g.Sum(s => s.Amount))).ToList();
        await using (var gates = context.CreateCommand(
            """
            INSERT INTO game.keno_round_gate AS g (round_id, gate, stake)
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
            INSERT INTO game.keno_bet (request_id, round_id, player_id, login_id, idx, gate, amount)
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

    /// <summary>What each player stakes more in the round — side bets and tickets alike: their position grows by it.</summary>
    private static async Task AddToPositionsAsync(
        LedgerTransactionContext context, long roundId, List<(long Player, long Stake)> byPlayer, CancellationToken cancellationToken)
    {
        await using var positions = context.CreateCommand(
            """
            INSERT INTO game.keno_round_player AS p (round_id, player_id, stake)
            SELECT $1, v.player_id, v.stake FROM unnest($2::bigint[], $3::bigint[]) AS v(player_id, stake)
            ON CONFLICT (round_id, player_id) DO UPDATE SET stake = p.stake + EXCLUDED.stake
            """);
        positions.Parameters.Add(Bigint(roundId));
        positions.Parameters.Add(Bigints(byPlayer.Select(p => p.Player)));
        positions.Parameters.Add(Bigints(byPlayer.Select(p => p.Stake)));
        var written = await positions.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (written != byPlayer.Count)
        {
            throw new InvalidOperationException($"Keno round {roundId}: {written} positions written for {byPlayer.Count} players.");
        }
    }

    /// <summary>
    /// The fate of a batch whose outcome is not known, once it is SEALED — read, never posted: null while the round is still open; from
    /// then on which of its requests are in the round (by request id, or as a resend by (player, idx)) with the stakes as they stand; the
    /// others not taken. Sealed because whatever took the round out of "open" waited for every batch that held it FOR SHARE.
    /// </summary>
    public Task<KenoBetBatchOutcome?> ReadBetBatchFateAsync(KenoBetBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        return ReadBatchAsync(batch, refuseTheRest: false, cancellationToken);
    }

    /// <param name="refuseTheRest">True for a batch the ledger found already applied: it is in the round whatever the round's status. False for a fate: null while the round is open.</param>
    private async Task<KenoBetBatchOutcome?> ReadBatchAsync(KenoBetBatch batch, bool refuseTheRest, CancellationToken cancellationToken)
    {
        // One statement: the status and the requests of one snapshot, each with what its (player, idx) holds in the round.
        await using var command = dataSource.CreateCommand(
            """
            SELECT r.status, k.player_id, k.idx, b.request_id
              FROM game.keno_round AS r
              LEFT JOIN (SELECT DISTINCT u.player_id, u.idx FROM unnest($2::bigint[], $3::bigint[]) AS u(player_id, idx)) AS k ON true
              LEFT JOIN game.keno_bet AS b ON b.round_id = r.id AND b.player_id = k.player_id AND b.idx = k.idx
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

            if (!refuseTheRest && (KenoRoundStatus)reader.GetInt16(0) == KenoRoundStatus.Open)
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

        // Its own rows: taken. The totals it names already the player's — resent, or with nothing to take: already taken. Otherwise not in
        // the round: another request under a number the round holds (refused as such), or not taken.
        var answers = new Dictionary<Guid, KenoBetAnswer>(batch.Requests.Count);
        foreach (var request in batch.Requests)
        {
            var key = (request.PlayerId, request.Index);
            var own = standing.TryGetValue(request.PlayerId, out var stakes) ? stakes : Empty;
            answers[request.RequestId] = found.TryGetValue(key, out var takenAs) && takenAs == request.RequestId
                ? new KenoBetAnswer(KenoBetFate.Taken, null, own)
                : request.IsMetBy(held)
                    ? new KenoBetAnswer(KenoBetFate.AlreadyTaken, null, own)
                    : new KenoBetAnswer(KenoBetFate.Refused, found.ContainsKey(key) ? BetRefusal.Malformed : null, Empty);
        }

        return new KenoBetBatchOutcome(answers);
    }

    /// <summary>What the batch writes, all of it — the key is refused for any other content.</summary>
    private static string BatchIntent(KenoBetBatch batch)
    {
        var text = new StringBuilder("keno bets round ").Append(batch.RoundId.ToString(CultureInfo.InvariantCulture));
        foreach (var request in batch.Requests)
        {
            text.Append(CultureInfo.InvariantCulture, $"|{request.RequestId:N}:{request.LoginId}:{request.PlayerId}:{request.Index}");
            foreach (var stake in request.Stakes)
            {
                text.Append(CultureInfo.InvariantCulture, $":{stake.GateId}={stake.Amount}");
            }
        }

        return text.ToString();
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Tickets (docs/THIET-KE-KENO.md §4.6)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Buys an order of tickets as ONE ledger transaction: the player's main account and the round's escrow are locked; the round is read
    /// FOR SHARE — the lock a bet batch holds — so a close waits for this order or this order finds the round closed, and exactly one of
    /// them sees the tickets. What the player holds is read HERE, under the lock of their account: two orders of the player take turns, so
    /// the same index is bought once (and <c>UNIQUE (round, player, ticket_index)</c> stands behind it). <see cref="TicketAdmission"/>
    /// decides on what was read: an order whose tickets are all already the player's, the same, is a resend — answered as bought, nothing
    /// taken —, one that reaches an index bought as another ticket is refused, and the rest of the rules follow. Bought, the tickets, the
    /// position and the sets to save are written with the postings. Resend an order whose outcome was not known with the SAME request id:
    /// what the first attempt applied is read back. A refusal moved nothing and wrote nothing of the round — at most it opened the round's
    /// escrow account, empty, before its transaction (as a bet batch does): a compaction sweeps such an account.
    /// </summary>
    public async Task<KenoTicketOutcome> BuyTicketsAsync(KenoTicketRequest request, GateLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentException.ThrowIfNullOrEmpty(request.CommandId);
        if (request.CommandId.Length > LongestCommandId)
        {
            throw new ArgumentException($"A command id is at most {LongestCommandId} characters.", nameof(request));
        }

        await EnsureOwnRoundAsync(request.RoundId, cancellationToken).ConfigureAwait(false);
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [request.PlayerId], cancellationToken).ConfigureAwait(false);
        if (!mains.TryGetValue(request.PlayerId, out var main))
        {
            throw new InvalidOperationException($"Player {request.PlayerId} has no main account.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.KenoRoundEscrow, request.RoundId, cancellationToken).ConfigureAwait(false);
        var key = IdempotencyKey.From($"kn:ticket:{request.RequestId:N}");
        var now = time.GetUtcNow();
        KenoTicketOutcome? decided = null;
        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.KenoRound, request.RoundId),
                    TicketIntent(request),
                    [main, escrow],
                    async (context, balances, ct) =>
                    {
                        // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                        decided = null;
                        var (postings, outcome) = await TakeTicketsAsync(context, request, limits, now, main, escrow, balances, ct).ConfigureAwait(false);
                        decided = outcome;
                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            return result.Status == PostingStatus.Applied
                ? decided ?? throw new InvalidOperationException("An applied ticket order left no answer.")
                : await ReadOrderAsync(request, cancellationToken).ConfigureAwait(false)
                  ?? throw new InvalidOperationException($"Keno ticket order {request.RequestId} is in the ledger and not in the round.");
        }
        catch (TicketsNotBoughtException notBought)
        {
            return notBought.Outcome;
        }
    }

    private static async Task<(IEnumerable<Posting> Postings, KenoTicketOutcome Outcome)> TakeTicketsAsync(
        LedgerTransactionContext context,
        KenoTicketRequest request,
        GateLimits limits,
        DateTimeOffset now,
        AccountId main,
        AccountId escrow,
        IReadOnlyDictionary<AccountId, long> balances,
        CancellationToken cancellationToken)
    {
        var (open, _) = await ReadBettingAsync(context, request.RoundId, cancellationToken).ConfigureAwait(false);
        var held = await ReadHeldTicketsAsync(context.CreateCommand(PlayerTicketsSql), request.RoundId, request.PlayerId, cancellationToken).ConfigureAwait(false);
        var live = await ReadLiveLoginsAsync(context, [request.LoginId], now, cancellationToken).ConfigureAwait(false);
        var loginIsTheBuyers = live.TryGetValue(request.LoginId, out var buyer) && buyer == request.PlayerId;
        var balance = balances[main];
        var decision = TicketAdmission.Decide(
            new TicketOrder(request.RequestId, request.LoginId, request.PlayerId, request.Lines), open, loginIsTheBuyers, held, balance, limits);
        if (decision.Verdict != TicketVerdict.Buy)
        {
            throw new TicketsNotBoughtException(new KenoTicketOutcome(decision.Verdict, decision.Refusal, held, balance));
        }

        var cost = decision.Cost;
        await AddToPositionsAsync(context, request.RoundId, [(request.PlayerId, cost)], cancellationToken).ConfigureAwait(false);
        await using (var tickets = context.CreateCommand(
            """
            INSERT INTO game.keno_ticket (request_id, round_id, player_id, login_id, ticket_index, numbers, amount, command_id)
            SELECT $1, $2, $3, $4, v.ticket_index, string_to_array(v.numbers, ',')::smallint[], v.amount, $5
              FROM unnest($6::integer[], $7::text[], $8::bigint[]) WITH ORDINALITY AS v(ticket_index, numbers, amount, arrival)
             ORDER BY v.arrival
            """))
        {
            tickets.Parameters.Add(Uuid(request.RequestId));
            tickets.Parameters.Add(Bigint(request.RoundId));
            tickets.Parameters.Add(Bigint(request.PlayerId));
            tickets.Parameters.Add(Bigint(request.LoginId));
            tickets.Parameters.Add(Text(request.CommandId));
            tickets.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer, Value = decision.Buying.Select(line => line.Index).ToArray() });
            tickets.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = decision.Buying.Select(line => NumbersText(line.Numbers)).ToArray() });
            tickets.Parameters.Add(Bigints(decision.Buying.Select(line => line.Amount)));
            var written = await tickets.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (written != decision.Buying.Count)
            {
                throw new InvalidOperationException($"Keno round {request.RoundId}: {written} tickets written for {decision.Buying.Count} bought.");
            }
        }

        // "Lưu bộ số khi mua": a set saved again moves to the top. Each set once: one statement cannot touch a row twice.
        var saved = decision.Buying.Where(line => line.Save).Select(line => NumbersText(line.Numbers)).Distinct().ToArray();
        if (saved.Length > 0)
        {
            await using var save = context.CreateCommand(
                """
                INSERT INTO game.keno_saved_set AS s (player_id, numbers, saved_at)
                SELECT $1, string_to_array(v.numbers, ',')::smallint[], clock_timestamp()
                  FROM unnest($2::text[]) WITH ORDINALITY AS v(numbers, arrival)
                 ORDER BY v.arrival
                ON CONFLICT (player_id, numbers) DO UPDATE SET saved_at = EXCLUDED.saved_at
                """);
            save.Parameters.Add(Bigint(request.PlayerId));
            save.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = saved });
            await save.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var holding = held
            .Concat(decision.Buying.Select(line => new HeldTicket(line.Index, line.Numbers, line.Amount)))
            .OrderBy(ticket => ticket.Index)
            .ToList();
        return ([new Posting(main, -cost), new Posting(escrow, cost)], new KenoTicketOutcome(TicketVerdict.Buy, null, holding, balance - cost));
    }

    /// <summary>An order the ledger found already applied: the player's tickets as they stand. Null when none of the order's is in the round.</summary>
    private async Task<KenoTicketOutcome?> ReadOrderAsync(KenoTicketRequest request, CancellationToken cancellationToken)
    {
        await using var find = dataSource.CreateCommand("SELECT EXISTS (SELECT 1 FROM game.keno_ticket AS t WHERE t.request_id = $1 AND t.round_id = $2)");
        find.Parameters.Add(Uuid(request.RequestId));
        find.Parameters.Add(Bigint(request.RoundId));
        if (await find.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
        {
            return null;
        }

        var held = await ReadHeldTicketsAsync(dataSource.CreateCommand(PlayerTicketsSql), request.RoundId, request.PlayerId, cancellationToken).ConfigureAwait(false);
        return new KenoTicketOutcome(TicketVerdict.Buy, null, held);
    }

    /// <summary>What the order buys, all of it — the key is refused for any other content.</summary>
    private static string TicketIntent(KenoTicketRequest request)
    {
        var text = new StringBuilder().Append(
            CultureInfo.InvariantCulture, $"keno tickets round {request.RoundId} player {request.PlayerId} login {request.LoginId} command {request.CommandId}");
        foreach (var line in request.Lines)
        {
            text.Append(CultureInfo.InvariantCulture, $"|{line.Index}:{string.Join('-', line.Numbers.Select(n => n.ToString(CultureInfo.InvariantCulture)))}:{line.Amount}:{(line.Save ? 1 : 0)}");
        }

        return text.ToString();
    }

    private static string NumbersText(IEnumerable<int> numbers) => string.Join(',', numbers.Select(n => n.ToString(CultureInfo.InvariantCulture)));

    // ---------------------------------------------------------------------------------------------------------------------
    // Reads
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>What each of the players holds on each side gate of the round: their <c>pbd</c>.</summary>
    public async Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(
        long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(players);
        await using var command = dataSource.CreateCommand(PlayerStakesSql);
        return await ReadPlayerStakesAsync(command, roundId, players, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// What one player holds in a round: gate by gate, the highest request number (idx) of theirs it took — what the client's <c>idx</c>
    /// "curIdx:lastIdx" is told from — and their tickets by index (<c>bn</c>).
    /// </summary>
    public async Task<KenoPlayerRound> ReadPlayerRoundAsync(long roundId, long playerId, CancellationToken cancellationToken)
    {
        var stakes = new Dictionary<int, long>();
        long lastIndex = 0;
        await using (var command = dataSource.CreateCommand(
            "SELECT b.gate, sum(b.amount)::bigint, max(b.idx) FROM game.keno_bet AS b WHERE b.round_id = $1 AND b.player_id = $2 GROUP BY b.gate"))
        {
            command.Parameters.Add(Bigint(roundId));
            command.Parameters.Add(Bigint(playerId));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                stakes[reader.GetInt16(0)] = reader.GetInt64(1);
                lastIndex = Math.Max(lastIndex, reader.GetInt64(2));
            }
        }

        var tickets = await ReadHeldTicketsAsync(dataSource.CreateCommand(PlayerTicketsSql), roundId, playerId, cancellationToken).ConfigureAwait(false);
        return new KenoPlayerRound(stakes, lastIndex, tickets);
    }

    /// <summary>Each side gate's money in the round: the table's <c>tbd</c>.</summary>
    public async Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT g.gate, g.stake FROM game.keno_round_gate AS g WHERE g.round_id = $1");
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
    public Task<IReadOnlyList<PlacedTicket>> ReadRoundTicketsAsync(long roundId, CancellationToken cancellationToken) =>
        ReadTicketsAsync(dataSource.CreateCommand(RoundTicketsSql), roundId, cancellationToken);

    /// <summary>Every side bet of a round, in placement order: what the round's results per player and per gate are worked out from.</summary>
    public Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken) =>
        ReadBetsAsync(dataSource.CreateCommand(RoundBetsSql), roundId, cancellationToken);

    /// <summary>
    /// The side bets of a round with an id above <paramref name="afterBetId"/>, in placement order: what the table is told was bet since
    /// its last look. The host that serves posts one batch at a time, so its bets commit in id order; while two colours post (a switch), a
    /// bet may commit under an id already passed — never told as new, its money is in the gate totals all the same.
    /// </summary>
    public async Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT b.id, b.player_id, b.gate, b.amount FROM game.keno_bet AS b WHERE b.round_id = $1 AND b.id > $2 ORDER BY b.id");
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
    /// The balls of the newest settled rounds, newest first: the table's road, its previous result, hot and cold numbers. A round not yet
    /// settled is never among them — its balls are told by the narrator from its own round, from the reveal on.
    /// </summary>
    public async Task<IReadOnlyList<Draw>> ReadResultsAsync(int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.balls
              FROM game.keno_round AS r
             WHERE r.game_id = $1 AND r.status = {(short)KenoRoundStatus.Settled}
             ORDER BY r.gn DESC
             LIMIT $2
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Integer(limit));
        var results = new List<Draw>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(BallsOf(reader.GetFieldValue<short[]>(0)));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<IReadOnlyList<int>>> ReadSavedSetsAsync(long playerId, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        await using var command = dataSource.CreateCommand(
            "SELECT s.numbers FROM game.keno_saved_set AS s WHERE s.player_id = $1 ORDER BY s.saved_at DESC, s.numbers LIMIT $2", QuickStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Integer(limit));
        var sets = new List<IReadOnlyList<int>>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            sets.Add([.. reader.GetFieldValue<short[]>(0).Select(n => (int)n)]);
        }

        return sets;
    }

    private const string RoundBetsSql = "SELECT b.id, b.player_id, b.gate, b.amount FROM game.keno_bet AS b WHERE b.round_id = $1 ORDER BY b.id";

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

    private const string RoundTicketsSql =
        "SELECT t.id, t.player_id, t.ticket_index, t.numbers, t.amount FROM game.keno_ticket AS t WHERE t.round_id = $1 ORDER BY t.id";

    private static async Task<IReadOnlyList<PlacedTicket>> ReadTicketsAsync(NpgsqlCommand command, long roundId, CancellationToken cancellationToken)
    {
        await using (command)
        {
            command.Parameters.Add(Bigint(roundId));
            var tickets = new List<PlacedTicket>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                tickets.Add(new PlacedTicket(
                    reader.GetInt64(0),
                    reader.GetInt64(1),
                    reader.GetInt32(2),
                    [.. reader.GetFieldValue<short[]>(3).Select(n => (int)n)],
                    reader.GetInt64(4)));
            }

            return tickets;
        }
    }

    private const string PlayerTicketsSql =
        "SELECT t.ticket_index, t.numbers, t.amount FROM game.keno_ticket AS t WHERE t.round_id = $1 AND t.player_id = $2 ORDER BY t.ticket_index";

    private static async Task<IReadOnlyList<HeldTicket>> ReadHeldTicketsAsync(NpgsqlCommand command, long roundId, long playerId, CancellationToken cancellationToken)
    {
        await using (command)
        {
            command.Parameters.Add(Bigint(roundId));
            command.Parameters.Add(Bigint(playerId));
            var tickets = new List<HeldTicket>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                tickets.Add(new HeldTicket(reader.GetInt32(0), [.. reader.GetFieldValue<short[]>(1).Select(n => (int)n)], reader.GetInt64(2)));
            }

            return tickets;
        }
    }

    private const string PlayerStakesSql =
        """
        SELECT b.player_id, b.gate, sum(b.amount)::bigint
          FROM game.keno_bet AS b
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
        await using var command = dataSource.CreateCommand("SELECT p.player_id FROM game.keno_round_player AS p WHERE p.round_id = $1");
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
        await using var command = context.CreateCommand("SELECT p.player_id, p.stake FROM game.keno_round_player AS p WHERE p.round_id = $1");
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
        r.closed_at, r.settled_at, r.voided_at, r.balls, r.steered
        """;

    private const string SelectRound = $"SELECT {RoundColumns} FROM game.keno_round AS r";

    private const int RoundColumnCount = 15;

    private static async Task<KenoRoundRecord?> ReadRoundAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRound(reader) : null;
    }

    /// <summary>A round as its row has it.</summary>
    private static KenoRoundRecord ReadRound(NpgsqlDataReader reader)
    {
        DateTimeOffset At(int ordinal) => reader.GetFieldValue<DateTimeOffset>(ordinal);
        DateTimeOffset? MaybeAt(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

        return new KenoRoundRecord(
            reader.GetInt64(0),
            reader.GetInt64(1),
            (KenoRoundStatus)reader.GetInt16(2),
            reader.GetInt64(3),
            new RoundTimes(At(4), At(5), At(6), At(7), At(8), At(9)),
            MaybeAt(10),
            MaybeAt(11),
            MaybeAt(12),
            reader.IsDBNull(13) ? null : BallsOf(reader.GetFieldValue<short[]>(13)),
            reader.GetBoolean(14));
    }

    private static Draw BallsOf(short[] balls) => Draw.Of(balls.Select(ball => (int)ball));

    // ---------------------------------------------------------------------------------------------------------------------
    // The fence and parameters (as RouletteRoundStore's, for game.keno_round)
    // ---------------------------------------------------------------------------------------------------------------------

    private static string HeldBy(string? round, string holder, string epoch, string game, string? and = null) => $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {(round is null ? game : $"{round}.game_id")} AND held.game_id = {game}
                   AND held.holder_id = {holder} AND held.epoch = {epoch} AND held.expires_at > clock_timestamp(){(and is null ? "" : $" AND {and}")})
        """;

    private const string PresentAtClose = "held.acquired_at <= r.closes_at";

    private const string AbsentAtClose = "held.acquired_at > r.closes_at";

    private const string NoCloseOverdue =
        "NOT EXISTS (SELECT 1 FROM game.keno_round AS due WHERE due.game_id = l.game_id AND due.status = 1 AND due.closes_at < clock.at)";

    private const string OwnLeaseRow = "l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2";

    private const string LeaseRow = $"{OwnLeaseRow} AND l.expires_at > clock_timestamp()";

    private static readonly IReadOnlyDictionary<int, long> Empty = new Dictionary<int, long>();

    private void AddLease(NpgsqlCommand command, KenoLease lease)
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
    private sealed class TransitionRefusedException() : Exception("The keno round transition did not apply.");

    /// <summary>The frozen round names a player the settlement or void did not lock: everything rolls back.</summary>
    private sealed class LockListOutdatedException() : Exception("The keno round changed after its accounts to lock were read.");

    /// <summary>Every request of a batch was refused or resent: the work rolls back, the ledger applies nothing.</summary>
    private sealed class NothingTakenException(KenoBetBatchOutcome outcome) : Exception("No request of the batch was taken.")
    {
        public KenoBetBatchOutcome Outcome { get; } = outcome;
    }

    /// <summary>An order refused, or a resend of one bought before: the work rolls back, the ledger applies nothing.</summary>
    private sealed class TicketsNotBoughtException(KenoTicketOutcome outcome) : Exception("No ticket of the order was bought.")
    {
        public KenoTicketOutcome Outcome { get; } = outcome;
    }
}
