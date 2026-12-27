using System.Data;
using System.Globalization;
using System.Text;
using Games.BauCua;
using Games.BauCua.Bonus;
using Games.BauCua.Mini;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.BauCua;

/// <summary>
/// Bau Cua's rounds in the database — the round IS its row (docs/THIET-KE-BAU-CUA.md section 4.3-4.6), on the pattern of
/// Sicbo's store: every transition is an UPDATE conditional on the status it leaves, checked to touch one row (CLAUDE.md
/// rule 18), fenced by the lease epoch the driver holds; transitions that move money do it in the same ledger transaction
/// (<see cref="PostgresLedger.PostWithinLockedAsync"/>). A transition that does not apply returns false and changes nothing:
/// the caller reads the round again and decides from what it finds.
/// </summary>
/// <remarks>
/// The result (three animals) is in the row from the OPEN and an assert-only trigger forbids changing it (V021), so nothing
/// can be chosen after the bets are seen. The money is computed at the settlement from the frozen bets with
/// <see cref="RoundRules.Settle"/>. Unlike Sicbo there is no bonus and no MD5. Unlike Sicbo (cc30, totals) a Bau Cua bet
/// ADDS to a gate; a request names what it adds, and a resend is met by its (round, player, idx) already being in the round.
/// Times that decide a round are the database's (<c>clock_timestamp()</c>).
/// <para>
/// <paramref name="layout"/> is the version's slot reels. <see cref="ReelLayout.Four"/> (FourReels, 2012; docs/cong/go88/HOP-DONG-BAU-CUA.md
/// §19 H3) opens every round with four cells and runs its jackpot as version 2 (docs/THIET-KE-HU.md §4–§6): a pop lays its gate's
/// animal on the four cells over any bets, the dice kept, and is shared with the real players on its gate, paid at the settlement.
/// </para>
/// </remarks>
/// <param name="bonus">The Bonus version's setting (BauCuaRoundStore.Bonus.cs); null for a version without bonus cells.</param>
/// <param name="draws">Where the bonus cells are drawn from; the cryptographic source when null.</param>
/// <param name="layout">The version's slot reels: none (the classic, the Bonus version), Lộc Thú's two, FourReels' four.</param>
/// <param name="luckyNumbers">The version draws a six-digit lucky number with every round (Bầu Cua Mini 4012, V910); false: jp_ticket stays NULL.</param>
public sealed partial class BauCuaRoundStore(
    NpgsqlDataSource dataSource,
    PostgresLedger ledger,
    TimeProvider time,
    short gameId,
    IConfiguration? configuration = null,
    BonusSetting? bonus = null,
    IRandomSource? draws = null,
    ReelLayout layout = ReelLayout.None,
    bool luckyNumbers = false) : IBauCuaRoundStore
{
    /// <inheritdoc />
    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    /// <summary>The version's slot reels: none (the classic), Lộc Thú's two, or FourReels' four.</summary>
    public ReelLayout Layout { get; } = Enum.IsDefined(layout) ? layout : throw new ArgumentOutOfRangeException(nameof(layout), layout, "Not a reel layout.");

    // FourReels: four cells, and the jackpot of version 2.
    private bool FourReels => Layout == ReelLayout.Four;

    /// <summary>The version draws a six-digit lucky number with every round (Bầu Cua Mini 4012): <c>game.baucua_round.jp_ticket</c>.</summary>
    public bool DrawsJackpotTicket { get; } = luckyNumbers;

    // Mini (4012): the jackpot of version 2 shared by a player's TOTAL stake in the round, popped on one gate, laying nothing
    // on the dice (CloseMiniJackpotAsync). The version that draws a lucky number is that version: the number IS its jackpot.
    private bool PopsOverRoundStakes => DrawsJackpotTicket;

    /// <summary>The lease's statements and the driver's reads: one row by its key, bounded as Sicbo's are (two seconds).</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>The cryptographic source for admin "auto thua": the strike roll and the tie-break among the house's best results.</summary>
    private static readonly CryptoRandomSource AutoLoseRandom = new();

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease (as SicboRoundStore's, for its game and its own rounds)
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<BauCuaLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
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
            ? new BauCuaLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(BauCuaLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE {OwnLeaseRow}",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(BauCuaLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand($"UPDATE game.lease AS l SET offered = true WHERE {LeaseRow}", QuickStatement);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading rounds
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<BauCuaRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.game_id = $1 ORDER BY r.gn DESC LIMIT 1", QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<BauCuaRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken)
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
        return new BauCuaRoundSeen(reader.IsDBNull(0) ? null : ReadRound(reader), reader.GetFieldValue<DateTimeOffset>(RoundColumnCount));
    }

    public async Task<BauCuaRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.id = $1");
        command.Parameters.Add(Bigint(roundId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<BauCuaStanding> ReadStandingAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {RoundColumns},
                   l.holder_host, l.holder_id, l.epoch, l.acquired_at, l.expires_at, l.offered, clock_timestamp()
              FROM game.lease AS l
              LEFT JOIN LATERAL (SELECT newest.* FROM game.baucua_round AS newest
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
        var holder = reader.IsDBNull(Lease) ? null : new BauCuaLease(reader.GetString(Lease), reader.GetGuid(Lease + 1), reader.GetInt64(Lease + 2));
        return new BauCuaStanding(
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
    /// Opens the next round WITH its result: game number one above the last, the schedule from the database's clock, and the
    /// three animals drawn by the caller. Null when it cannot: the lease is not held, the switch is closed, the newest round
    /// is still live, or it was settled and its end has not come on the database's clock. No escrow account is opened here:
    /// the first bet batch opens it.
    /// </summary>
    public Task<BauCuaRoundRecord?> OpenAsync(BauCuaLease lease, RoundSchedule schedule, long minimumStake, Dice dice, CancellationToken cancellationToken) =>
        OpenAsync(lease, schedule, minimumStake, dice, null, null, cancellationToken);

    /// <inheritdoc />
    public Task<BauCuaRoundRecord?> OpenAsync(BauCuaLease lease, RoundSchedule schedule, long minimumStake, Dice dice, BauCuaReels? reels, CancellationToken cancellationToken) =>
        OpenAsync(lease, schedule, minimumStake, dice, reels, null, cancellationToken);

    /// <summary>
    /// <see cref="OpenAsync(BauCuaLease, RoundSchedule, long, Dice, CancellationToken)"/> with Lộc Thú's two slot reels, drawn
    /// with the dice by the caller (V032): kept on the round's row as the dice are, none for the classic's rounds.
    /// </summary>
    public async Task<BauCuaRoundRecord?> OpenAsync(
        BauCuaLease lease, RoundSchedule schedule, long minimumStake, Dice dice, BauCuaReels? reels, int? jackpotTicket, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumStake, 1);
        if (bonus is { Plays: false })
        {
            // A Bonus version without an approved table opens nothing: its rounds could not be closed with their cells (rule 16).
            return null;
        }

        if (FourReels != reels is { Third: not null, Fourth: not null } || (reels is { } drawn && (drawn.Third is null) != (drawn.Fourth is null)))
        {
            // V640 would refuse it too (ck_baucua_round_four_reels, ck_baucua_round_more_reels): said here, with the version.
            throw new ArgumentException($"Game {GameId} opens its rounds with {(FourReels ? "four" : "no more than two")} reels.", nameof(reels));
        }

        if (DrawsJackpotTicket != jackpotTicket.HasValue)
        {
            // Only Bầu Cua Mini (4012) draws one, and it draws one for every round: a NULL there would leave the client's
            // "kết quả gần đây" popup drawing "undefined" (V910).
            throw new ArgumentException(
                $"Game {GameId} opens its rounds {(DrawsJackpotTicket ? "with" : "without")} a lucky number.", nameof(jackpotTicket));
        }

        if (jackpotTicket is { } ticket && ticket is < 0 or > BauCuaJackpotTicket.Most)
        {
            throw new ArgumentOutOfRangeException(nameof(jackpotTicket), ticket, "A Bau Cua lucky number is six digits (0 to 999999).");
        }

        // Offsets from the open: the schedule is laid on the database's clock by the statement itself.
        var times = schedule.TimesFrom(DateTimeOffset.UnixEpoch);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        await using (var insert = new NpgsqlCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            INSERT INTO game.baucua_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                           die1, die2, die3, reel1, reel2, reel3, reel4, jp_ticket)
            SELECT $4, coalesce((SELECT max(p.gn) FROM game.baucua_round AS p WHERE p.game_id = $4), 0) + 1, $5,
                   clock.at, clock.at + $6 * interval '1 millisecond', clock.at + $7 * interval '1 millisecond',
                   clock.at + $8 * interval '1 millisecond', clock.at + $9 * interval '1 millisecond',
                   clock.at + $10 * interval '1 millisecond',
                   $11, $12, $13, $14, $15, $16, $17, $18
              FROM clock
             WHERE {HeldBy(null, "$1", "$2", "$3")}
               AND {GameSwitchStore.IsOpen("$4")}
               AND NOT EXISTS (SELECT 1
                                 FROM (SELECT p.status, p.ends_at
                                         FROM game.baucua_round AS p
                                        WHERE p.game_id = $4
                                        ORDER BY p.gn DESC
                                        LIMIT 1) AS last
                                WHERE last.status IN ({(short)BauCuaRoundStatus.Open}, {(short)BauCuaRoundStatus.Closed}, {(short)BauCuaRoundStatus.Voiding})
                                   OR (last.status = {(short)BauCuaRoundStatus.Settled} AND clock.at < last.ends_at))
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
            insert.Parameters.Add(Smallint((short)(int)dice.First));
            insert.Parameters.Add(Smallint((short)(int)dice.Second));
            insert.Parameters.Add(Smallint((short)(int)dice.Third));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = reels is { } first ? (short)(int)first.First : DBNull.Value });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = reels is { } second ? (short)(int)second.Second : DBNull.Value });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = reels?.Third is { } third ? (short)(int)third : DBNull.Value });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = reels?.Fourth is { } fourth ? (short)(int)fourth : DBNull.Value });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = jackpotTicket is { } drawnTicket ? drawnTicket : DBNull.Value });
            if (await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long id)
            {
                return null;
            }

            roundId = id;
        }

        BauCuaRoundRecord opened;
        await using (var read = new NpgsqlCommand($"{SelectRound} WHERE r.id = $1", connection, transaction))
        {
            read.Parameters.Add(Bigint(roundId));
            opened = await ReadRoundAsync(read, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Bau Cua round {roundId} is not in the transaction that inserted it.");
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return opened;
    }

    /// <summary>
    /// Closes betting (1 -> 2) - no money moves, nothing is computed: the result is in the row since the open. The UPDATE
    /// waits for every bet batch in flight (they hold the row FOR SHARE) and none can follow. False when the round is not
    /// open, not yet due on the database's clock, the lease is not held - or was taken only AFTER the close time: no driver
    /// was there, and the round is refunded (<see cref="FreezeMissedCloseAsync"/>, the owner's E7 as for Sicbo).
    /// </summary>
    public async Task<bool> CloseAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        if (bonus is not null)
        {
            // The Bonus version's close draws the round's cells (BauCuaRoundStore.Bonus.cs): never the plain close.
            return (await CloseWithBonusAsync(lease, roundId, cancellationToken).ConfigureAwait(false)).Closed;
        }

        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.baucua_round AS r
               SET status = {(short)BauCuaRoundStatus.Closed}, closed_at = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)BauCuaRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// <see cref="CloseAsync(BauCuaLease, long, CancellationToken)"/> deciding the version's jackpot too (V031/V032,
    /// docs/THIET-KE-HU.md "Bầu Cua theo Mô hình A" — LAB ONLY), in ONE transaction: the round is locked FOR UPDATE — that
    /// waits for every bet batch and every operator's ask holding it FOR SHARE, and none can follow; a fresh statement then
    /// reads its positions, every one of them; the jackpot core adds the round to the pool and decides its ask
    /// (<see cref="JackpotStore.CloseRoundWithinAsync"/>: cancelled when any position is in the round — the strict gate — or
    /// when <paramref name="jackpot"/> names nobody of the virtual table on the gate; otherwise popped); and the close lays
    /// a popped ask's pattern as the round's result (<see cref="BauCuaJackpotPattern"/>) — on a round without any position,
    /// which V032's trigger checks again. Without a jackpot (null) it is the plain close. A failing jackpot part throws: the
    /// caller closes plainly, and the next close's sweep cancels the ask. FourReels (2012) decides its ask as version 2 instead
    /// (<see cref="CloseFourReelsJackpotAsync"/>): no position and no result set cancels it, and a pop lays only the four cells.
    /// </summary>
    public async Task<BauCuaClose> CloseAsync(BauCuaLease lease, long roundId, JackpotClose? jackpot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        if (bonus is not null)
        {
            // The Bonus version has no jackpot: an ask for one is a fault, and the driver then closes plainly — which draws the cells.
            return jackpot is null
                ? await CloseWithBonusAsync(lease, roundId, cancellationToken).ConfigureAwait(false)
                : throw new InvalidOperationException($"Bầu Cua {GameId} draws bonus cells and has no jackpot.");
        }

        // No jackpot and no config (tests): the plain single-UPDATE close, nothing to override.
        if (jackpot is null && configuration is null)
        {
            return new BauCuaClose(await CloseAsync(lease, roundId, cancellationToken).ConfigureAwait(false), null);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long gn;
        bool reels;
        Dice drawn;
        await using (var locking = new NpgsqlCommand(
            $"""
            SELECT r.gn, r.reel1 IS NOT NULL, r.die1, r.die2, r.die3
              FROM game.baucua_round AS r
             WHERE r.id = $4 AND r.status = {(short)BauCuaRoundStatus.Open} AND r.closes_at <= clock_timestamp()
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
                return new BauCuaClose(false, null);
            }

            gn = reader.GetInt64(0);
            reels = reader.GetBoolean(1);
            drawn = new Dice((Animal)reader.GetInt16(2), (Animal)reader.GetInt16(3), (Animal)reader.GetInt16(4));
        }

        // A fresh statement: every batch the lock waited for has committed, and none can follow it.
        long walletStake;
        bool anyWallet;
        await using (var positions = new NpgsqlCommand(
            "SELECT count(*), coalesce(sum(p.stake), 0)::bigint FROM game.baucua_round_player AS p WHERE p.round_id = $1", connection, transaction))
        {
            positions.Parameters.Add(Bigint(roundId));
            await using var reader = await positions.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            anyWallet = reader.GetInt64(0) > 0;
            walletStake = reader.GetInt64(1);
        }

        // Admin result control, finalised HERE at the close (before the client is shown anything), while sign-up is
        // closed (docs/THIET-KE-ADMIN-CAN-THIEP.md): set-result (chỉnh cầu) first, then auto-lose. The trigger (V046)
        // allows the result to change in this 1 -> 2 close.
        Dice? forced = null;
        long? appliedOverrideId = null;
        if (configuration is not null && IdentityOptions.RegistrationClosed(configuration))
        {
            // set-result: a pending admin override for this game, taken for this transaction (SKIP LOCKED leaves a SET or
            // clear in flight alone). Precedence over auto-lose; marked applied after the close succeeds.
            await using (var pending = new NpgsqlCommand(
                "SELECT id, die1, die2, die3 FROM game.baucua_result_override WHERE game_id = $1 AND status = 1 FOR UPDATE SKIP LOCKED",
                connection,
                transaction))
            {
                pending.Parameters.Add(Smallint(GameId));
                await using var row = await pending.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await row.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    appliedOverrideId = row.GetInt64(0);
                    forced = new Dice((Animal)row.GetInt16(1), (Animal)row.GetInt16(2), (Animal)row.GetInt16(3));
                }
            }

            // auto thua: only when no set-result won, and only with bets on the table — the heavy bettor loses, never on
            // an empty round (so it never races the jackpot pop). Any trouble reading the dial leaves the roll (rule 16).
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
                    var bets = await ReadBetsAsync(new NpgsqlCommand(RoundBetsSql, connection, transaction), roundId, cancellationToken).ConfigureAwait(false);
                    forced = AutoLose.Worst(bets, AutoLoseRandom);
                }
            }
        }

        // The version's jackpot (when it runs) decides its ask in this transaction; it pops only on an EMPTY round, and
        // never when the admin forces a result (the forced dice win; the ask waits for a later empty round). FourReels' pops
        // over the bets and beside a forced result: the dice are not its pattern.
        var decided = jackpot is { } jp
            ? PopsOverRoundStakes
                ? await CloseMiniJackpotAsync(connection, transaction, roundId, gn, walletStake, forced ?? drawn, jp, cancellationToken).ConfigureAwait(false)
                : FourReels
                ? await CloseFourReelsJackpotAsync(connection, transaction, roundId, gn, walletStake, forced ?? drawn, jp, cancellationToken).ConfigureAwait(false)
                : await JackpotStore.CloseRoundWithinAsync(
                        connection, transaction, GameId, roundId, gn, walletStake, anyWallet || forced is not null, jp, gate => BauCuaJackpotPattern.ResultsOf(gate, reels), cancellationToken)
                    .ConfigureAwait(false)
            : null;
        var popped = decided is { Status: JackpotPopStatus.Popped } pop ? pop.Gate : (int?)null;

        // What the close lays as the result: auto-lose's three animals (reels kept) take precedence over a jackpot pop's triple.
        // FourReels' pop lays its four cells alone, after the forced dice if any ($8 then). Mini's pop lays NOTHING — its
        // lucky number is not the dice (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §6) —, so only a set result is laid there.
        var laid = PopsOverRoundStakes
            ? forced is not null ? ", die1 = $5, die2 = $6, die3 = $7" : string.Empty
            : FourReels && popped is not null
            ? forced is not null ? ", die1 = $5, die2 = $6, die3 = $7, reel1 = $8, reel2 = $8, reel3 = $8, reel4 = $8" : ", reel1 = $5, reel2 = $5, reel3 = $5, reel4 = $5"
            : forced is not null
            ? ", die1 = $5, die2 = $6, die3 = $7"
            : popped is null ? string.Empty : reels ? ", die1 = $5, die2 = $5, die3 = $5, reel1 = $5, reel2 = $5" : ", die1 = $5, die2 = $5, die3 = $5";
        await using (var close = new NpgsqlCommand(
            $"""
            UPDATE game.baucua_round AS r
               SET status = {(short)BauCuaRoundStatus.Closed}, closed_at = clock_timestamp(){laid}
             WHERE r.id = $4 AND r.status = {(short)BauCuaRoundStatus.Open} AND r.closes_at <= clock_timestamp()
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
                if (FourReels && popped is { } cells)
                {
                    close.Parameters.Add(Smallint((short)cells));
                }
            }
            else if (popped is { } gate && !PopsOverRoundStakes)
            {
                close.Parameters.Add(Smallint((short)gate));
            }

            if (await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Bau Cua round {roundId} was locked to close and did not close.");
            }
        }

        if (appliedOverrideId is { } overrideId)
        {
            await using var mark = new NpgsqlCommand(
                "UPDATE game.baucua_result_override SET status = 2, applied_round_id = $2, applied_at = clock_timestamp() WHERE id = $1",
                connection,
                transaction);
            mark.Parameters.Add(Bigint(overrideId));
            mark.Parameters.Add(Bigint(roundId));
            await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new BauCuaClose(true, decided);
    }

    /// <summary>
    /// FourReels' jackpot at its round's close (docs/THIET-KE-HU.md §4–§5, version 2; the lead, L-B3 and L-B4), in the close's
    /// transaction after its lock: every bet of the round, by gate and account with its display name — read now, none can follow —,
    /// is a real player's stake on its gate, sharing a pop there beside the names the virtual table showed. No bet cancels the ask,
    /// nor a result set for the round: the dice are not the pattern (<see cref="BauCuaJackpotPattern.ResultsOf(int, Dice)"/>). The
    /// ask is cancelled only when nobody stands on its gate. The real players' shares are paid at the settlement
    /// (<see cref="JackpotStore.PayWalletSharesAsync"/>).
    /// </summary>
    private async Task<JackpotPop?> CloseFourReelsJackpotAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, long gn, long walletStake, Dice dice, JackpotClose jackpot, CancellationToken cancellationToken)
    {
        var wallets = new Dictionary<int, IReadOnlyList<JackpotStake>>();
        await using (var bets = new NpgsqlCommand(
            """
            SELECT b.gate, b.player_id, pl.display_name, sum(b.amount)::bigint
              FROM game.baucua_bet AS b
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

            foreach (var (gate, stakes) in byGate)
            {
                wallets[gate] = stakes;
            }
        }

        return await JackpotStore.CloseRoundWithinAsync(
                connection, transaction, GameId, roundId, gn, walletStake, wallets, forced: false, jackpot, gate => BauCuaJackpotPattern.ResultsOf(gate, dice), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Mini's jackpot at its round's close (4012, docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §6; the lead 2026-12-27), version 2 of
    /// the model with two differences from FourReels'. The pool is shared by each player's TOTAL stake in the round, not by what
    /// it put on one animal — the rules picture pays the lucky number, which no gate owns —, so everybody stands on ONE gate
    /// (<see cref="BauCuaMiniGame.JackpotGate"/>, where the operator's ask is written: AdminGameEndpoints): the accounts with a
    /// wallet that bet, read here in the close's transaction after its lock, and the virtual table's names collapsed the same way
    /// (<paramref name="jackpot"/> holds them by gate). And a pop lays NOTHING on the round: the dice stand as they rolled or as an
    /// admin set them, and <c>results</c> records them — <see cref="CloseAsync(BauCuaLease, long, JackpotClose?, CancellationToken)"/>
    /// writes no result for a pop of this version. The real players' shares are paid at the settlement
    /// (<see cref="JackpotStore.PayWalletSharesAsync"/>); with nobody at all on the gate the ask is cancelled.
    /// </summary>
    private async Task<JackpotPop?> CloseMiniJackpotAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, long gn, long walletStake, Dice dice, JackpotClose jackpot, CancellationToken cancellationToken)
    {
        var wallets = new List<JackpotStake>();
        await using (var bets = new NpgsqlCommand(
            """
            SELECT b.player_id, pl.display_name, sum(b.amount)::bigint
              FROM game.baucua_bet AS b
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
                wallets.Add(new JackpotStake(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), Wallet: true));
            }
        }

        // The table's names as the round showed them, summed over the gates each one bet: one stake a name, as the wallets are.
        var names = jackpot.NamesByGate.Values
            .SelectMany(stakes => stakes)
            .GroupBy(stake => stake.PlayerId)
            .OrderBy(group => group.Key)
            .Select(group => new JackpotStake(group.Key, group.First().DisplayName, group.Sum(stake => stake.Amount)))
            .ToList();

        var gate = BauCuaMiniGame.JackpotGate;
        var results = new[] { (int)dice.First, (int)dice.Second, (int)dice.Third };
        return await JackpotStore.CloseRoundWithinAsync(
                connection,
                transaction,
                GameId,
                roundId,
                gn,
                walletStake,
                new Dictionary<int, IReadOnlyList<JackpotStake>> { [gate] = wallets },
                forced: false,
                new JackpotClose(jackpot.VirtualStake, new Dictionary<int, IReadOnlyList<JackpotStake>> { [gate] = names }),
                _ => results,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Freezes an open round to void it (1 -> 5) when the game stops with nobody to hand it to, while it is NOT YET due to close.</summary>
    public async Task<bool> FreezeForVoidAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.baucua_round AS r
               SET status = {(short)BauCuaRoundStatus.Voiding}, closed_at = clock.at
              FROM clock
             WHERE r.id = $4 AND r.status = {(short)BauCuaRoundStatus.Open} AND r.closes_at > clock.at
               AND {HeldBy("r", "$1", "$2", "$3")}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>Freezes an open round whose close was MISSED (1 -> 5): the lease was taken after the close time; refunded, never played late.</summary>
    public async Task<bool> FreezeMissedCloseAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.baucua_round AS r
               SET status = {(short)BauCuaRoundStatus.Voiding}, closed_at = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)BauCuaRoundStatus.Open} AND {HeldBy("r", "$1", "$2", "$3", AbsentAtClose)}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Settles a closed round (2 -> 3) at its settlement time on the database's clock, in ONE ledger transaction: the escrow
    /// pays every winning bet stake x rate, house_capital takes what is left or pays what is missing, and each player's
    /// result is written. The money is computed here from the frozen bets and the result the row has had since its open
    /// (<see cref="RoundRules.Settle"/>), after checking that the escrow holds every stake.
    /// </summary>
    public Task<bool> SettleAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: true, cancellationToken);

    /// <summary>Refunds every stake of a frozen round (5 -> 4) in ONE ledger transaction, with the same escrow check.</summary>
    public Task<bool> VoidAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: false, cancellationToken);

    private async Task<bool> PayOutAsync(BauCuaLease lease, long roundId, bool settle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var (from, to) = settle ? (BauCuaRoundStatus.Closed, BauCuaRoundStatus.Settled) : (BauCuaRoundStatus.Voiding, BauCuaRoundStatus.Voided);
        var stampColumn = settle ? "settled_at" : "voided_at";

        // "Not yet" is answered by a look that locks nothing; the transition keeps the condition and decides.
        if (settle && await NotYetDueAsync(roundId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // The pop of version 2 (FourReels, and Mini over the round's stakes): its real players' shares are paid first, keyed by
        // the pop — sent again, applied once —, and the round settles only once they are, so what tells a player its balance
        // afterwards reads them in it (docs/THIET-KE-HU.md §6; AviatorRoundStore's settlement). Only a closed round pops, and a
        // closed round only settles.
        if (settle && (FourReels || PopsOverRoundStakes))
        {
            await JackpotStore.PayWalletSharesAsync(dataSource, ledger, GameId, roundId, cancellationToken).ConfigureAwait(false);
        }

        // Which accounts to lock, read before and outside the transaction - nothing more: the transaction reads again.
        var seen = await ReadPlayersOfRoundAsync(roundId, cancellationToken).ConfigureAwait(false);
        var transition = $"""
            UPDATE game.baucua_round AS r
               SET status = {(short)to}, {stampColumn} = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)from} AND {HeldBy("r", "$1", "$2", "$3")}
               {(settle ? "AND r.settles_at <= clock_timestamp()" : string.Empty)}
            """;

        if (seen.Count == 0)
        {
            // Nobody bet: no money to move. The statement itself requires it, so a round with a position never ends here.
            await using var command = dataSource.CreateCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.baucua_round_player AS p WHERE p.round_id = r.id)");
            AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, seen, cancellationToken).ConfigureAwait(false);
        if (mains.Count != seen.Count)
        {
            throw new InvalidOperationException(
                $"Bau Cua round {roundId}: players without a main account: {string.Join(", ", seen.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.BauCuaRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = settle
            ? await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false)
            : (AccountId?)null;
        var toLock = mains.Values.Append(escrow).ToList();
        if (house is { } houseAccount)
        {
            toLock.Add(houseAccount);
        }

        var round = roundId.ToString(CultureInfo.InvariantCulture);
        var key = IdempotencyKey.From($"bc:{(settle ? "settle" : "void")}:{round}");
        var reference = new LedgerReference(LedgerReferenceKind.BauCuaRound, roundId);
        var intent = $"baucua round {round} {(settle ? "settle" : "void")}";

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
                            throw new BauCuaEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked");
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
        BauCuaRoundRecord round;
        await using (var command = context.CreateCommand($"{SelectRound} WHERE r.id = $1"))
        {
            command.Parameters.Add(Bigint(roundId));
            round = await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Bau Cua round {roundId} does not exist.");
        }

        var bets = await ReadBetsAsync(context.CreateCommand(RoundBetsSql), roundId, cancellationToken).ConfigureAwait(false);
        // The cells the row holds — none but for the Bonus version's rounds (V710's CHECKs) — are paid with the dice.
        var cells = await ReadBonusWithinAsync(context, roundId, cancellationToken).ConfigureAwait(false);
        var outcome = RoundRules.Settle(bets, round.Dice, cells);

        // The bets and the positions are two records of one set of stakes: they agree player by player, or nothing is paid.
        if (outcome.Players.Count != positions.Count
            || outcome.Players.Any(player => !positions.TryGetValue(player.PlayerId, out var stake) || stake != player.Stake))
        {
            throw new BauCuaEscrowMismatchException(roundId, "the bets and the positions do not hold the same stakes");
        }

        await using (var write = context.CreateCommand(
            """
            UPDATE game.baucua_round_player AS p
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
                throw new InvalidOperationException($"Bau Cua round {roundId}: {written} results written for {outcome.Players.Count} players.");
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
                             FROM game.baucua_round AS r
                            WHERE r.id = $1 AND r.status = {(short)BauCuaRoundStatus.Closed} AND r.settles_at > clock_timestamp())
            """);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets (additive: each request ADDS to its gates)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Posts a batch of requests as ONE ledger transaction: the players' main accounts and the round's escrow are locked;
    /// the round is read FOR SHARE (a close waits for this batch, or this batch for the close) and must be betting on the
    /// database's clock. A request ADDS its amounts to its gates; one whose (round, player, idx) is already in the round is
    /// a resend, answered with nothing taken; <see cref="BetAdmission"/> decides the rest on what was read. What they take
    /// moves from the players to the escrow with the bets, gate totals and positions. A batch that takes nothing applies
    /// nothing. Resend a batch whose outcome was not known with the SAME key: what the first attempt applied is read back.
    /// </summary>
    public async Task<BauCuaBetBatchOutcome> PostBetBatchAsync(BauCuaBetBatch batch, GateLimits limits, CancellationToken cancellationToken)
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
            throw new ArgumentException("A batch holds a request (player, idx) and a request id once.", nameof(batch));
        }

        await EnsureOwnRoundAsync(batch.RoundId, cancellationToken).ConfigureAwait(false);
        var players = batch.Requests.Select(r => r.PlayerId).Distinct().ToList();
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, players, cancellationToken).ConfigureAwait(false);
        if (mains.Count != players.Count)
        {
            throw new InvalidOperationException($"Players without a main account: {string.Join(", ", players.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.BauCuaRoundEscrow, batch.RoundId, cancellationToken).ConfigureAwait(false);
        var playerOfAccount = mains.ToDictionary(m => m.Value, m => m.Key);
        var key = IdempotencyKey.From($"bc:bet:{batch.RoundId.ToString(CultureInfo.InvariantCulture)}:{batch.Key}");
        var now = time.GetUtcNow();
        BauCuaBetBatchOutcome? decided = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.BauCuaRound, batch.RoundId),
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
                  ?? throw new InvalidOperationException($"Bau Cua round {batch.RoundId} does not exist.");
        }
        catch (NothingTakenException refused)
        {
            return refused.Outcome;
        }
    }

    /// <summary>
    /// A store takes bets for its own game's rounds only: the lease fences every other transition by game (HeldBy), bets are
    /// taken on any host and the batch names its round by id. Read before anything else, so a round of another game gains
    /// nothing from the attempt — not even its escrow account. A round's game never changes (V021's trigger).
    /// </summary>
    private async Task EnsureOwnRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT r.game_id FROM game.baucua_round AS r WHERE r.id = $1", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        var game = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as short?
            ?? throw new InvalidOperationException($"Bau Cua round {roundId} does not exist.");
        if (game != GameId)
        {
            throw new InvalidOperationException($"Bau Cua round {roundId} is game {game}'s: the store of game {GameId} takes no bet for it.");
        }
    }

    private static async Task<(IEnumerable<Posting> Postings, BauCuaBetBatchOutcome Outcome)> TakeBetsAsync(
        LedgerTransactionContext context,
        BauCuaBetBatch batch,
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
            SELECT r.status = {(short)BauCuaRoundStatus.Open} AND clock_timestamp() >= r.betting_at AND clock_timestamp() < r.closes_at,
                   r.min_stake
              FROM game.baucua_round AS r
             WHERE r.id = $1
               FOR SHARE
            """))
        {
            round.Parameters.Add(Bigint(batch.RoundId));
            await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Bau Cua round {batch.RoundId} does not exist.");
            }

            open = reader.GetBoolean(0);
            minimumStake = reader.GetInt64(1);
        }

        var players = batch.Requests.Select(r => r.PlayerId).Distinct().ToList();

        // What each player of the batch already holds on each gate of the round: the gate limit is checked against it.
        var held = new Dictionary<(long PlayerId, int GateId), long>();
        foreach (var (player, stakes) in await ReadPlayerStakesAsync(context.CreateCommand(PlayerStakesSql), batch.RoundId, players, cancellationToken).ConfigureAwait(false))
        {
            foreach (var (gate, amount) in stakes)
            {
                held[(player, gate)] = amount;
            }
        }

        // Requests whose (player, idx) is already in the round: a resend of a request taken before, answered as such.
        var stored = new HashSet<(long PlayerId, long Index)>();
        await using (var resent = context.CreateCommand(
            """
            SELECT DISTINCT b.player_id, b.idx
              FROM game.baucua_bet AS b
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
        var balancesByPlayer = balances.Where(b => b.Key != escrow).ToDictionary(b => playerOfAccount[b.Key], b => b.Value);
        var decisions = BetAdmission.Decide(fresh, open, minimumStake, limits, live, held, balancesByPlayer);
        var taken = decisions.Where(d => d.Accepted).ToList();
        var refused = decisions.Where(d => !d.Accepted).ToDictionary(d => d.Request.RequestId, d => d.Refusal);

        if (taken.Count > 0)
        {
            await WriteTakenAsync(context, batch.RoundId, taken, cancellationToken).ConfigureAwait(false);
        }

        // Stakes as they stand with this batch in: the answers of the taken requests and of the resent ones. The balances
        // too: each read under the lock, less what this batch takes from it.
        var standing = await ReadPlayerStakesAsync(context.CreateCommand(PlayerStakesSql), batch.RoundId, players, cancellationToken).ConfigureAwait(false);
        var balanceAfter = balancesByPlayer.ToDictionary(
            b => b.Key,
            b => b.Value - taken.Where(d => d.Request.PlayerId == b.Key).Sum(d => d.Taken));
        var answers = new Dictionary<Guid, BauCuaBetAnswer>(batch.Requests.Count);
        foreach (var request in batch.Requests)
        {
            answers[request.RequestId] = refused.TryGetValue(request.RequestId, out var refusal)
                ? new BauCuaBetAnswer(BauCuaBetFate.Refused, refusal, Empty, balanceAfter.GetValueOrDefault(request.PlayerId))
                : new BauCuaBetAnswer(
                    stored.Contains((request.PlayerId, request.Index)) ? BauCuaBetFate.AlreadyTaken : BauCuaBetFate.Taken,
                    null,
                    standing.TryGetValue(request.PlayerId, out var stakes) ? stakes : Empty,
                    balanceAfter.GetValueOrDefault(request.PlayerId));
        }

        var outcome = new BauCuaBetBatchOutcome(answers);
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

    /// <summary>What the requests add: a bet row is what one request put on one gate, a position its total, a gate total its sum.</summary>
    private static async Task WriteTakenAsync(LedgerTransactionContext context, long roundId, List<BetDecision> taken, CancellationToken cancellationToken)
    {
        var byPlayer = taken.GroupBy(d => d.Request.PlayerId).Select(g => (Player: g.Key, Stake: g.Sum(d => d.Taken))).ToList();
        await using (var positions = context.CreateCommand(
            """
            INSERT INTO game.baucua_round_player AS p (round_id, player_id, stake)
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
                throw new InvalidOperationException($"Bau Cua round {roundId}: {written} positions written for {byPlayer.Count} players.");
            }
        }

        var byGate = taken.SelectMany(d => d.Taking).GroupBy(s => s.GateId).Select(g => (Gate: (short)g.Key, Stake: g.Sum(s => s.Amount))).ToList();
        await using (var gates = context.CreateCommand(
            """
            INSERT INTO game.baucua_round_gate AS g (round_id, gate, stake)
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
            INSERT INTO game.baucua_bet (request_id, round_id, player_id, login_id, idx, gate, amount)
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

    public Task<BauCuaBetBatchOutcome?> ReadBetBatchFateAsync(BauCuaBetBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        return ReadBatchAsync(batch, refuseTheRest: false, cancellationToken);
    }

    /// <param name="refuseTheRest">
    /// True for a batch the ledger found already applied: it is in the round whatever the round's status. False for a fate:
    /// null while the round is open.
    /// </param>
    private async Task<BauCuaBetBatchOutcome?> ReadBatchAsync(BauCuaBetBatch batch, bool refuseTheRest, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT r.status, k.player_id, k.idx, b.request_id
              FROM game.baucua_round AS r
              LEFT JOIN (SELECT DISTINCT u.player_id, u.idx FROM unnest($2::bigint[], $3::bigint[]) AS u(player_id, idx)) AS k ON true
              LEFT JOIN game.baucua_bet AS b ON b.round_id = r.id AND b.player_id = k.player_id AND b.idx = k.idx
             WHERE r.id = $1
            """);
        command.Parameters.Add(Bigint(batch.RoundId));
        command.Parameters.Add(Bigints(batch.Requests.Select(r => r.PlayerId)));
        command.Parameters.Add(Bigints(batch.Requests.Select(r => r.Index)));
        var found = new Dictionary<(long PlayerId, long Index), Guid>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            if (!refuseTheRest && (BauCuaRoundStatus)reader.GetInt16(0) == BauCuaRoundStatus.Open)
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
        var standing = await ReadPlayerStakesAsync(dataSource.CreateCommand(PlayerStakesSql), batch.RoundId, players, cancellationToken).ConfigureAwait(false);

        var answers = new Dictionary<Guid, BauCuaBetAnswer>(batch.Requests.Count);
        foreach (var request in batch.Requests)
        {
            var own = standing.TryGetValue(request.PlayerId, out var stakes) ? stakes : Empty;
            // Its own rows under its (player, idx): taken. Otherwise not in the round: refused (the reason is not known on a read).
            answers[request.RequestId] = found.TryGetValue((request.PlayerId, request.Index), out var takenAs) && takenAs == request.RequestId
                ? new BauCuaBetAnswer(BauCuaBetFate.Taken, null, own)
                : new BauCuaBetAnswer(BauCuaBetFate.Refused, null, Empty);
        }

        return new BauCuaBetBatchOutcome(answers);
    }

    /// <summary>What the batch writes, all of it — the key is refused for any other content.</summary>
    private static string BatchIntent(BauCuaBetBatch batch)
    {
        var text = new StringBuilder("baucua bets round ").Append(batch.RoundId.ToString(CultureInfo.InvariantCulture));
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
    // Reads
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(
        long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(players);
        await using var command = dataSource.CreateCommand(PlayerStakesSql);
        return await ReadPlayerStakesAsync(command, roundId, players, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What one player holds in a round, gate by gate, and the highest request number (idx) of theirs it took.</summary>
    public async Task<BauCuaPlayerStakes> ReadPlayerRoundAsync(long roundId, long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT b.gate, sum(b.amount)::bigint, max(b.idx)
              FROM game.baucua_bet AS b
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

        return new BauCuaPlayerStakes(stakes, lastIndex);
    }

    public async Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT g.gate, g.stake FROM game.baucua_round_gate AS g WHERE g.round_id = $1");
        command.Parameters.Add(Bigint(roundId));
        var totals = new Dictionary<int, long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            totals[reader.GetInt16(0)] = reader.GetInt64(1);
        }

        return totals;
    }

    public Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken) =>
        ReadBetsAsync(dataSource.CreateCommand(RoundBetsSql), roundId, cancellationToken);

    /// <summary>
    /// The bets of a round with an id above <paramref name="afterBetId"/>, in placement order: what the table is told was bet
    /// since its last look (the client's OTHERS_BET, docs/HOP-DONG-BAU-CUA.md §6). Bets commit in id order while one host
    /// posts one batch at a time; one that commits under an id already passed is never told as new — its money is in the
    /// gate totals all the same.
    /// </summary>
    public async Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT b.id, b.player_id, b.gate, b.amount FROM game.baucua_bet AS b WHERE b.round_id = $1 AND b.id > $2 ORDER BY b.id");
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

    private const string RoundBetsSql = "SELECT b.id, b.player_id, b.gate, b.amount FROM game.baucua_bet AS b WHERE b.round_id = $1 ORDER BY b.id";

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
          FROM game.baucua_bet AS b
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
        await using var command = dataSource.CreateCommand("SELECT p.player_id FROM game.baucua_round_player AS p WHERE p.round_id = $1");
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
        await using var command = context.CreateCommand("SELECT p.player_id, p.stake FROM game.baucua_round_player AS p WHERE p.round_id = $1");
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
        r.closed_at, r.settled_at, r.voided_at, r.die1, r.die2, r.die3, r.reel1, r.reel2, r.reel3, r.reel4, r.jp_ticket
        """;

    private const string SelectRound = $"SELECT {RoundColumns} FROM game.baucua_round AS r";

    private const int RoundColumnCount = 21;

    private static async Task<BauCuaRoundRecord?> ReadRoundAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRound(reader) : null;
    }

    private static BauCuaRoundRecord ReadRound(NpgsqlDataReader reader)
    {
        DateTimeOffset At(int ordinal) => reader.GetFieldValue<DateTimeOffset>(ordinal);
        DateTimeOffset? MaybeAt(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

        var dice = new Dice((Animal)reader.GetInt16(13), (Animal)reader.GetInt16(14), (Animal)reader.GetInt16(15));
        var reels = reader.IsDBNull(16)
            ? (BauCuaReels?)null
            : new BauCuaReels(
                (Animal)reader.GetInt16(16),
                (Animal)reader.GetInt16(17),
                reader.IsDBNull(18) ? null : (Animal)reader.GetInt16(18),
                reader.IsDBNull(19) ? null : (Animal)reader.GetInt16(19));
        return new BauCuaRoundRecord(
            reader.GetInt64(0),
            reader.GetInt64(1),
            (BauCuaRoundStatus)reader.GetInt16(2),
            reader.GetInt64(3),
            new RoundTimes(At(4), At(5), At(6), At(7), At(8), At(9)),
            MaybeAt(10),
            MaybeAt(11),
            MaybeAt(12),
            dice,
            reels,
            reader.IsDBNull(20) ? null : reader.GetInt32(20));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The fence and parameters (as SicboRoundStore's, for game.baucua_round)
    // ---------------------------------------------------------------------------------------------------------------------

    private static string HeldBy(string? round, string holder, string epoch, string game, string? and = null) => $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {(round is null ? game : $"{round}.game_id")} AND held.game_id = {game}
                   AND held.holder_id = {holder} AND held.epoch = {epoch} AND held.expires_at > clock_timestamp(){(and is null ? "" : $" AND {and}")})
        """;

    private const string PresentAtClose = "held.acquired_at <= r.closes_at";

    private const string AbsentAtClose = "held.acquired_at > r.closes_at";

    private const string NoCloseOverdue =
        "NOT EXISTS (SELECT 1 FROM game.baucua_round AS due WHERE due.game_id = l.game_id AND due.status = 1 AND due.closes_at < clock.at)";

    private const string OwnLeaseRow = "l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2";

    private const string LeaseRow = $"{OwnLeaseRow} AND l.expires_at > clock_timestamp()";

    private static readonly IReadOnlyDictionary<int, long> Empty = new Dictionary<int, long>();

    private void AddLease(NpgsqlCommand command, BauCuaLease lease)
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
    private sealed class TransitionRefusedException() : Exception("The baucua round transition did not apply.");

    /// <summary>The frozen round names a player the settlement or void did not lock: everything rolls back.</summary>
    private sealed class LockListOutdatedException() : Exception("The baucua round changed after its accounts to lock were read.");

    /// <summary>Every request of a batch was refused or resent: the work rolls back, the ledger applies nothing.</summary>
    private sealed class NothingTakenException(BauCuaBetBatchOutcome outcome) : Exception("No request of the batch was taken.")
    {
        public BauCuaBetBatchOutcome Outcome { get; } = outcome;
    }
}
