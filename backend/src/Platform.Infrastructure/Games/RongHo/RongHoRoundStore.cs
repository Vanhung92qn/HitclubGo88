using System.Data;
using System.Globalization;
using System.Text;
using Games.RongHo;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.RongHo;

/// <summary>
/// Rồng Hổ's rounds in the database — the round IS its row (docs/THIET-KE-RONG-HO.md §4-5), on the pattern of Bầu Cua's
/// store: every transition is an UPDATE conditional on the status it leaves, checked to touch one row (CLAUDE.md rule 18),
/// fenced by the lease epoch the driver holds; transitions that move money do it in the same ledger transaction
/// (<see cref="PostgresLedger.PostWithinLockedAsync"/>). A transition that does not apply returns false and changes nothing:
/// the caller reads the round again and decides from what it finds.
/// </summary>
/// <remarks>
/// The two cards are in the row from the OPEN, dealt by the caller from the cryptographic shoe; only the close may lay
/// others (the admin's set result, auto-lose and a jackpot pop here — V100's trigger keeps it to 1 -> 2), so nothing
/// changes once betting has stopped. The money is computed at the settlement from the frozen bets with
/// <see cref="RoundRules.Settle"/>. A bet ADDS to a gate; a request names what it adds, and a resend is met by its (round,
/// player, idx) already being in the round. Times that decide a round are the database's (<c>clock_timestamp()</c>).
/// </remarks>
public sealed class RongHoRoundStore(
    NpgsqlDataSource dataSource,
    PostgresLedger ledger,
    TimeProvider time,
    short gameId,
    IRongHoBoard board,
    IConfiguration? configuration = null) : IRongHoRoundStore
{
    /// <inheritdoc />
    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    /// <summary>
    /// The version this store's game is: its gates, its paytable, its shoe. 🔴 Required, never defaulted — the two versions
    /// share the tables but NOT the gate table or the rates, so a store that fell back to one of them would settle the other's
    /// rounds under the wrong paytable and say nothing (CLAUDE.md rule 20).
    /// </summary>
    public IRongHoBoard Board { get; } = board ?? throw new ArgumentNullException(nameof(board));

    /// <summary>The lease's statements and the driver's reads: one row by its key, bounded as Bầu Cua's are (two seconds).</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>The cryptographic source for the admin's levers: the strike roll, the tie-break and every forced deal.</summary>
    private static readonly CryptoRandomSource AutoLoseRandom = new();

    /// <summary>The close's savepoint before the levers' statements (set result, auto-lose): refused, they are undone and the close goes on.</summary>
    private const string ResultControlSavepoint = "result_control";

    /// <summary>The close's savepoint before the jackpot's statements: refused, they are undone, the round closes, the next close cancels the ask.</summary>
    private const string JackpotSavepoint = "jackpot";

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease (as BauCuaRoundStore's, for its game and its own rounds)
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<RongHoLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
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
            ? new RongHoLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(RongHoLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE {OwnLeaseRow}",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(RongHoLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand($"UPDATE game.lease AS l SET offered = true WHERE {LeaseRow}", QuickStatement);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading rounds
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<RongHoRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.game_id = $1 ORDER BY r.gn DESC LIMIT 1", QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RongHoRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken)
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
        return new RongHoRoundSeen(reader.IsDBNull(0) ? null : ReadRound(reader), reader.GetFieldValue<DateTimeOffset>(RoundColumnCount));
    }

    public async Task<RongHoRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.id = $1");
        command.Parameters.Add(Bigint(roundId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RongHoStanding> ReadStandingAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {RoundColumns},
                   l.holder_host, l.holder_id, l.epoch, l.acquired_at, l.expires_at, l.offered, clock_timestamp()
              FROM game.lease AS l
              LEFT JOIN LATERAL (SELECT newest.* FROM game.rongho_round AS newest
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
        var holder = reader.IsDBNull(Lease) ? null : new RongHoLease(reader.GetString(Lease), reader.GetGuid(Lease + 1), reader.GetInt64(Lease + 2));
        return new RongHoStanding(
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
    /// Opens the next round WITH its result: game number one above the last, the schedule from the database's clock, the deal
    /// by the caller, the five gems of a version that has a slot and the commitment of a version that publishes one. Null when
    /// it cannot: the lease is not held, the switch is closed, the newest round is still live, or it was settled and its end
    /// has not come on the database's clock. No escrow account is opened here: the first bet batch opens it.
    /// </summary>
    /// <param name="gems">The Dual bundle's five gems; null for a version without a slot (V1075).</param>
    /// <param name="commitment">The hash published before the first bet; null for a version that publishes none.</param>
    public async Task<RongHoRoundRecord?> OpenAsync(
        RongHoLease lease,
        RoundSchedule schedule,
        long minimumStake,
        Coup coup,
        SlotGems? gems,
        RoundCommitment? commitment,
        CancellationToken cancellationToken)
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
            INSERT INTO game.rongho_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                           dragon_card, tiger_card, gem1, gem2, gem3, gem4, gem5,
                                           result_key, key_index, md5)
            SELECT $4, coalesce((SELECT max(p.gn) FROM game.rongho_round AS p WHERE p.game_id = $4), 0) + 1, $5,
                   clock.at, clock.at + $6 * interval '1 millisecond', clock.at + $7 * interval '1 millisecond',
                   clock.at + $8 * interval '1 millisecond', clock.at + $9 * interval '1 millisecond',
                   clock.at + $10 * interval '1 millisecond',
                   $11, $12, $13, $14, $15, $16, $17, $18, $19, $20
              FROM clock
             WHERE {HeldBy(null, "$1", "$2", "$3")}
               AND {GameSwitchStore.IsOpen("$4")}
               AND NOT EXISTS (SELECT 1
                                 FROM (SELECT p.status, p.ends_at
                                         FROM game.rongho_round AS p
                                        WHERE p.game_id = $4
                                        ORDER BY p.gn DESC
                                        LIMIT 1) AS last
                                WHERE last.status IN ({(short)RongHoRoundStatus.Open}, {(short)RongHoRoundStatus.Closed}, {(short)RongHoRoundStatus.Voiding})
                                   OR (last.status = {(short)RongHoRoundStatus.Settled} AND clock.at < last.ends_at))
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
            insert.Parameters.Add(Smallint((short)coup.DragonCard.Kind));
            insert.Parameters.Add(Smallint((short)coup.TigerCard.Kind));
            insert.Parameters.Add(MaybeSmallint((short?)gems?.First));
            insert.Parameters.Add(MaybeSmallint((short?)gems?.Second));
            insert.Parameters.Add(MaybeSmallint((short?)gems?.Third));
            insert.Parameters.Add(MaybeSmallint((short?)gems?.Fourth));
            insert.Parameters.Add(MaybeSmallint((short?)gems?.Fifth));
            insert.Parameters.Add(MaybeText(commitment?.Key));
            insert.Parameters.Add(MaybeSmallint((short?)commitment?.KeyIndex));
            insert.Parameters.Add(MaybeText(commitment?.Md5));
            if (await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long id)
            {
                return null;
            }

            roundId = id;
        }

        RongHoRoundRecord opened;
        await using (var read = new NpgsqlCommand($"{SelectRound} WHERE r.id = $1", connection, transaction))
        {
            read.Parameters.Add(Bigint(roundId));
            opened = await ReadRoundAsync(read, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Rong Ho round {roundId} is not in the transaction that inserted it.");
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return opened;
    }

    /// <summary>
    /// Closes betting (1 -> 2) — no money moves. The round is locked FOR UPDATE, which waits for every bet batch in flight (they
    /// hold the row FOR SHARE) and none can follow; then, while public sign-up is closed, the admin's levers may lay other
    /// cards in this very close, before anyone is shown them (V100's trigger allows them to change in 1 -> 2 only): a pending
    /// set result first (game.rongho_result_override, V102: a coup kind dealt from the shoe, or the two cards named; stamped
    /// applied to this round in the same transaction, whether anyone bet or not), else auto-lose — the coup that keeps the
    /// house the most (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2-3.3: the shared game.result_control dial; only with bets on the
    /// table, a heavy bettor loses, never an empty round). Without a configuration (tests) it is the plain close.
    /// False when the round is not open, not yet due on the database's clock, the lease is not held — or was taken only AFTER
    /// the close time: no driver was there, and the round is refunded (<see cref="FreezeMissedCloseAsync"/>).
    /// </summary>
    public async Task<bool> CloseAsync(RongHoLease lease, long roundId, CancellationToken cancellationToken) =>
        (await CloseAsync(lease, roundId, null, cancellationToken).ConfigureAwait(false)).Closed;

    /// <summary>
    /// The close (<see cref="CloseAsync(RongHoLease, long, CancellationToken)"/>) deciding the game's jackpot ask in its
    /// transaction when <paramref name="jackpot"/> is given (docs/THIET-KE-HU.md model A, version 2; docs/THIET-KE-RONG-HO.md
    /// §8): the wallets' bets are read afresh — every batch the lock waited for is in —, an ask that will pop holds auto-lose
    /// back, and after the levers <see cref="JackpotStore.CloseRoundWithinAsync"/> adds the round to the pool and decides the
    /// ask: cancelled when a result was set or nobody — of the virtual table or with a wallet — stands on its gate; popped
    /// otherwise, over every wallet's bet — its result settles them as any result —, shared to everyone on the gate, the real
    /// players' shares paid at the settlement (<see cref="SettleAsync"/>); the close then lays the side's pair
    /// (<see cref="JackpotPattern.DealFor"/>) and five gems of the gate's colour. A statement of the jackpot's the database
    /// refuses rolls back to its savepoint: the round closes without it, and the next close cancels the ask (its sweep).
    /// </summary>
    public async Task<RongHoClose> CloseAsync(RongHoLease lease, long roundId, JackpotClose? jackpot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var levers = configuration is not null && IdentityOptions.RegistrationClosed(configuration);
        if (!levers && jackpot is null)
        {
            await using var plain = dataSource.CreateCommand(
                $"""
                UPDATE game.rongho_round AS r
                   SET status = {(short)RongHoRoundStatus.Closed}, closed_at = clock_timestamp()
                 WHERE r.id = $4 AND r.status = {(short)RongHoRoundStatus.Open} AND r.closes_at <= clock_timestamp()
                   AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
                """);
            AddLease(plain, lease);
            plain.Parameters.Add(Bigint(roundId));
            return new RongHoClose(await plain.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1, null);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long gn;
        await using (var locking = new NpgsqlCommand(
            $"""
            SELECT r.gn
              FROM game.rongho_round AS r
             WHERE r.id = $4 AND r.status = {(short)RongHoRoundStatus.Open} AND r.closes_at <= clock_timestamp()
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
                return new RongHoClose(false, null);
            }

            gn = number;
        }

        // Fresh statements: every batch the lock waited for has committed, and none can follow it. First what the jackpot sees —
        // the wallets' stake, the gates they bet, the round's ask: an ask on a gate no wallet bet, with names of the virtual table
        // on it, will pop, and auto-lose gives way to it (the owner, 2026-10-29: the admin's set result, then the admin's
        // jackpot, then the dial). A statement of the jackpot's the database refuses rolls back to its savepoint: the round
        // closes without its jackpot, and the next close cancels the ask (its sweep).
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

        // The levers sit on top of the shoe's deal, never in the way of the close: a statement of theirs the database refuses
        // (the dial or the override unreadable, a grant gone) rolls back to the savepoint and the round closes on the shoe's
        // deal, the override left pending — a refused statement would otherwise abort the whole transaction, and the round
        // would stay open past its time (the review of 2026-10-28).
        Coup? forced = null;
        if (levers)
        {
            forced = await ForceAtCloseAsync(connection, transaction, roundId, autoLose: sight is not { WillPop: true }, cancellationToken).ConfigureAwait(false);
        }

        JackpotPop? decided = null;
        Coup? popped = null;
        SlotGems? popGems = null;
        if (jackpot is not null && sight is not null)
        {
            await transaction.SaveAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
            try
            {
                Coup? drawn = null;
                decided = await JackpotStore.CloseRoundWithinAsync(
                    connection, transaction, GameId, roundId, gn, sight.WalletStake, sight.Wallets, forced is not null, jackpot,
                    gate =>
                    {
                        drawn = JackpotPattern.DealFor((Gate)gate, AutoLoseRandom);
                        var gems = JackpotPattern.GemsOf((Gate)gate);
                        return [gems.First, gems.Second, gems.Third, gems.Fourth, gems.Fifth];
                    },
                    cancellationToken).ConfigureAwait(false);
                if (decided is { Status: JackpotPopStatus.Popped } pop)
                {
                    popped = drawn;
                    popGems = JackpotPattern.GemsOf((Gate)pop.Gate);
                }
            }
            catch (PostgresException)
            {
                await transaction.RollbackAsync(JackpotSavepoint, cancellationToken).ConfigureAwait(false);
                decided = null;
                popped = null;
                popGems = null;
            }
        }

        var laid = popped ?? forced;
        await using (var close = new NpgsqlCommand(
            $"""
            UPDATE game.rongho_round AS r
               SET status = {(short)RongHoRoundStatus.Closed}, closed_at = clock_timestamp(){(laid is null ? string.Empty : ", dragon_card = $5, tiger_card = $6, steered = (r.md5 IS NOT NULL)")}{(popGems is null ? string.Empty : ", gem1 = $7, gem2 = $7, gem3 = $7, gem4 = $7, gem5 = $7")}
             WHERE r.id = $4 AND r.status = {(short)RongHoRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
            """,
            connection,
            transaction))
        {
            AddLease(close, lease);
            close.Parameters.Add(Bigint(roundId));
            if (laid is { } coup)
            {
                close.Parameters.Add(Smallint((short)coup.DragonCard.Kind));
                close.Parameters.Add(Smallint((short)coup.TigerCard.Kind));
            }

            if (popGems is { } gems)
            {
                close.Parameters.Add(Smallint((short)gems.First));
            }

            if (await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Rong Ho round {roundId} was locked to close and did not close.");
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new RongHoClose(true, decided);
    }

    /// <summary>
    /// What the jackpot sees of a closing round, after the close's lock: the wallets' stake (it adds to the pool), each wallet's
    /// stake on each gate with its display name (they share a pop on that gate beside the virtual table's names — version 2,
    /// docs/THIET-KE-HU.md §5; only the asked side counts, never a colour gate of it), and whether the round's ask will pop —
    /// anyone, a name of the virtual table or a wallet, on its gate.
    /// </summary>
    private async Task<JackpotSight> SeeJackpotAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, JackpotClose jackpot, CancellationToken cancellationToken)
    {
        long walletStake;
        await using (var positions = new NpgsqlCommand(
            "SELECT coalesce(sum(p.stake), 0)::bigint FROM game.rongho_round_player AS p WHERE p.round_id = $1", connection, transaction))
        {
            positions.Parameters.Add(Bigint(roundId));
            walletStake = (long)(await positions.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var wallets = new Dictionary<int, List<JackpotStake>>();
        await using (var bets = new NpgsqlCommand(
            """
            SELECT b.gate, b.player_id, pl.display_name, sum(b.amount)::bigint
              FROM game.rongho_bet AS b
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
    /// The admin's levers in the close's transaction, while public sign-up is closed: the round's set result first, else
    /// auto-lose — unless <paramref name="autoLose"/> is false, the round's jackpot ask about to lay its own result — the coup
    /// laid, or null for the shoe's deal. A statement of theirs the database refuses rolls back to the savepoint: the shoe's
    /// deal, the override left pending.
    /// </summary>
    private async Task<Coup?> ForceAtCloseAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, bool autoLose, CancellationToken cancellationToken)
    {
        Coup? forced = null;
        await transaction.SaveAsync(ResultControlSavepoint, cancellationToken).ConfigureAwait(false);
        try
        {
            forced = await ApplyPendingResultAsync(connection, transaction, roundId, cancellationToken).ConfigureAwait(false);
            var bets = forced is null && autoLose
                ? await ReadBetsAsync(new NpgsqlCommand(RoundBetsSql, connection, transaction), roundId, cancellationToken).ConfigureAwait(false)
                : [];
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

                if (AutoLose.Strikes(percent, AutoLoseRandom.NextBelow(100)))
                {
                    forced = Board.Worst(bets, AutoLoseRandom);
                }
            }
        }
        catch (PostgresException)
        {
            await transaction.RollbackAsync(ResultControlSavepoint, cancellationToken).ConfigureAwait(false);
            forced = null;
        }

        return forced;
    }

    /// <summary>
    /// The admin's set result for round <paramref name="roundId"/> — an override names the round it was set in (V104; the owner,
    /// 2026-10-29: "set trong phiên đang chạy") — taken inside the close's transaction: the coup it lays (a deal of the named
    /// kind from the cryptographic shoe, or the two named cards), with the override stamped applied to this round. A pending
    /// override of any other round is cancelled with the reason: its round closed without it. Null when none is pending for
    /// the round — or its row is locked by the admin clearing it right now (SKIP LOCKED: the close never waits on the admin; the
    /// next close cancels it) — or it cannot be taken as it is (a kind V102's CHECK should have refused, the stamp not
    /// landing): a brake fails closed, the round is not forced by it (CLAUDE.md rule 16).
    /// </summary>
    private async Task<Coup?> ApplyPendingResultAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, CancellationToken cancellationToken)
    {
        await using (var stale = new NpgsqlCommand(
            """
            UPDATE game.rongho_result_override AS o
               SET status = 3,
                   reason = 'Phiên #' || coalesce((SELECT r.gn FROM game.rongho_round AS r WHERE r.id = o.round_id)::text, '?')
                            || ' đã chốt khi lệnh chưa áp — lệnh bị huỷ, không tác dụng.'
             WHERE o.id IN (SELECT s.id FROM game.rongho_result_override AS s
                             WHERE s.game_id = $1 AND s.status = 1 AND s.round_id IS DISTINCT FROM $2
                               FOR UPDATE SKIP LOCKED)
            """,
            connection,
            transaction))
        {
            stale.Parameters.Add(Smallint(GameId));
            stale.Parameters.Add(Bigint(roundId));
            await stale.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        long overrideId;
        Coup coup;
        await using (var pending = new NpgsqlCommand(
            "SELECT id, coup_kind, dragon_card, tiger_card FROM game.rongho_result_override WHERE game_id = $1 AND status = 1 AND round_id = $2 FOR UPDATE SKIP LOCKED",
            connection,
            transaction))
        {
            pending.Parameters.Add(Smallint(GameId));
            pending.Parameters.Add(Bigint(roundId));
            await using var row = await pending.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await row.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            overrideId = row.GetInt64(0);
            if (row.IsDBNull(1))
            {
                coup = new Coup(Card.OfKind(row.GetInt16(2)), Card.OfKind(row.GetInt16(3)));
            }
            else if (Enum.IsDefined((CoupKind)row.GetInt16(1)))
            {
                coup = Board.DealOf((CoupKind)row.GetInt16(1), AutoLoseRandom);
            }
            else
            {
                return null;
            }
        }

        await using var mark = new NpgsqlCommand(
            "UPDATE game.rongho_result_override SET status = 2, applied_round_id = $2, applied_at = clock_timestamp() WHERE id = $1 AND status = 1",
            connection,
            transaction);
        mark.Parameters.Add(Bigint(overrideId));
        mark.Parameters.Add(Bigint(roundId));
        return await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1 ? coup : null;
    }

    /// <summary>Freezes an open round to void it (1 -> 5) when the game stops with nobody to hand it to, while it is NOT YET due to close.</summary>
    public async Task<bool> FreezeForVoidAsync(RongHoLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.rongho_round AS r
               SET status = {(short)RongHoRoundStatus.Voiding}, closed_at = clock.at
              FROM clock
             WHERE r.id = $4 AND r.status = {(short)RongHoRoundStatus.Open} AND r.closes_at > clock.at
               AND {HeldBy("r", "$1", "$2", "$3")}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>Freezes an open round whose close was MISSED (1 -> 5): the lease was taken after the close time; refunded, never played late.</summary>
    public async Task<bool> FreezeMissedCloseAsync(RongHoLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.rongho_round AS r
               SET status = {(short)RongHoRoundStatus.Voiding}, closed_at = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)RongHoRoundStatus.Open} AND {HeldBy("r", "$1", "$2", "$3", AbsentAtClose)}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Settles a closed round (2 -> 3) at its settlement time on the database's clock, in ONE ledger transaction: the escrow
    /// pays every bet stake x return (a tie hands every other gate its stake back), house_capital takes what is left or pays
    /// what is missing, and each player's result is written. The money is computed here from the frozen bets and the cards
    /// the row has held since its close (<see cref="RoundRules.Settle"/>), after checking that the escrow holds every stake.
    /// First, when the round popped the jackpot with real players on its gate, their shares are paid in their own transfer
    /// (<see cref="JackpotStore.PayWalletSharesAsync"/>, docs/THIET-KE-HU.md §6): the round settles only once they are, and
    /// PAY_MONEY reads their balances with them.
    /// </summary>
    public Task<bool> SettleAsync(RongHoLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: true, cancellationToken);

    /// <summary>Refunds every stake of a frozen round (5 -> 4) in ONE ledger transaction, with the same escrow check.</summary>
    public Task<bool> VoidAsync(RongHoLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: false, cancellationToken);

    private async Task<bool> PayOutAsync(RongHoLease lease, long roundId, bool settle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var (from, to) = settle ? (RongHoRoundStatus.Closed, RongHoRoundStatus.Settled) : (RongHoRoundStatus.Voiding, RongHoRoundStatus.Voided);
        var stampColumn = settle ? "settled_at" : "voided_at";

        // "Not yet" is answered by a look that locks nothing; the transition keeps the condition and decides.
        if (settle && await NotYetDueAsync(roundId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // The round's pop, if it popped with real players on its gate: their shares before the round's own money, so the
        // payment frame reads their balances with them in. Its own key: whoever settles the round, whenever, it is paid once.
        // Only a closed round settles, and only a closed round can have popped (a frozen round never reached its close).
        if (settle)
        {
            await JackpotStore.PayWalletSharesAsync(dataSource, ledger, GameId, roundId, cancellationToken).ConfigureAwait(false);
        }

        // Which accounts to lock, read before and outside the transaction - nothing more: the transaction reads again.
        var seen = await ReadPlayersOfRoundAsync(roundId, cancellationToken).ConfigureAwait(false);
        var transition = $"""
            UPDATE game.rongho_round AS r
               SET status = {(short)to}, {stampColumn} = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)from} AND {HeldBy("r", "$1", "$2", "$3")}
               {(settle ? "AND r.settles_at <= clock_timestamp()" : string.Empty)}
            """;

        if (seen.Count == 0)
        {
            // Nobody bet: no money to move. The statement itself requires it, so a round with a position never ends here.
            await using var command = dataSource.CreateCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.rongho_round_player AS p WHERE p.round_id = r.id)");
            AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, seen, cancellationToken).ConfigureAwait(false);
        if (mains.Count != seen.Count)
        {
            throw new InvalidOperationException(
                $"Rong Ho round {roundId}: players without a main account: {string.Join(", ", seen.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.RongHoRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = settle
            ? await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false)
            : (AccountId?)null;
        var toLock = mains.Values.Append(escrow).ToList();
        if (house is { } houseAccount)
        {
            toLock.Add(houseAccount);
        }

        var round = roundId.ToString(CultureInfo.InvariantCulture);
        var key = IdempotencyKey.From($"rh:{(settle ? "settle" : "void")}:{round}");
        var reference = new LedgerReference(LedgerReferenceKind.RongHoRound, roundId);
        var intent = $"rongho round {round} {(settle ? "settle" : "void")}";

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
                            throw new RongHoEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked");
                        }

                        return settle
                            ? await SettlementPostingsAsync(context, Board, roundId, positions, mains, escrow, house ?? throw new InvalidOperationException("A settlement locks the house capital."), ct).ConfigureAwait(false)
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
        IRongHoBoard board,
        long roundId,
        Dictionary<long, long> positions,
        IReadOnlyDictionary<long, AccountId> mains,
        AccountId escrow,
        AccountId house,
        CancellationToken cancellationToken)
    {
        RongHoRoundRecord round;
        await using (var command = context.CreateCommand($"{SelectRound} WHERE r.id = $1"))
        {
            command.Parameters.Add(Bigint(roundId));
            round = await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Rong Ho round {roundId} does not exist.");
        }

        var bets = await ReadBetsAsync(context.CreateCommand(RoundBetsSql), roundId, cancellationToken).ConfigureAwait(false);
        var outcome = board.Settle(bets, round.Coup);

        // The bets and the positions are two records of one set of stakes: they agree player by player, or nothing is paid.
        if (outcome.Players.Count != positions.Count
            || outcome.Players.Any(player => !positions.TryGetValue(player.PlayerId, out var stake) || stake != player.Stake))
        {
            throw new RongHoEscrowMismatchException(roundId, "the bets and the positions do not hold the same stakes");
        }

        await using (var write = context.CreateCommand(
            """
            UPDATE game.rongho_round_player AS p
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
                throw new InvalidOperationException($"Rong Ho round {roundId}: {written} results written for {outcome.Players.Count} players.");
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
                             FROM game.rongho_round AS r
                            WHERE r.id = $1 AND r.status = {(short)RongHoRoundStatus.Closed} AND r.settles_at > clock_timestamp())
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
    /// database's clock. A request names the player's TOTAL on each gate it names (<see cref="BetRequest"/>); one whose
    /// (round, player, idx) is already in the round is a resend when the round holds every total it names, answered with
    /// nothing taken, and another request under that number when it asks for more, refused; <see cref="BetAdmission"/>
    /// decides the rest on what was read. What they take
    /// moves from the players to the escrow with the bets, gate totals and positions. A batch that takes nothing applies
    /// nothing. Resend a batch whose outcome was not known with the SAME key: what the first attempt applied is read back.
    /// </summary>
    public async Task<RongHoBetBatchOutcome> PostBetBatchAsync(RongHoBetBatch batch, GateLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(limits);

        // 🔴 The limits carry the version whose gate ids they number, and that is what admits every bet. Limits of the other
        // version would let a bet onto a gate this game does not have, and the gate CHECK of V1075 (1..19, the outer bound of
        // both versions) would not catch it.
        if (!ReferenceEquals(limits.Board, Board))
        {
            throw new ArgumentException($"The gate limits are another version's: game {GameId} has {Board.GateCount} gates.", nameof(limits));
        }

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

        var escrow = await ledger.EnsureAccountAsync(AccountKind.RongHoRoundEscrow, batch.RoundId, cancellationToken).ConfigureAwait(false);
        var playerOfAccount = mains.ToDictionary(m => m.Value, m => m.Key);
        var key = IdempotencyKey.From($"rh:bet:{batch.RoundId.ToString(CultureInfo.InvariantCulture)}:{batch.Key}");
        var now = time.GetUtcNow();
        RongHoBetBatchOutcome? decided = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.RongHoRound, batch.RoundId),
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
                  ?? throw new InvalidOperationException($"Rong Ho round {batch.RoundId} does not exist.");
        }
        catch (NothingTakenException refused)
        {
            return refused.Outcome;
        }
    }

    /// <summary>
    /// A store takes bets for its own game's rounds only: read before anything else, so a round of another game gains nothing
    /// from the attempt — not even its escrow account. A round's game never changes (V100's trigger).
    /// </summary>
    private async Task EnsureOwnRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT r.game_id FROM game.rongho_round AS r WHERE r.id = $1", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        var game = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as short?
            ?? throw new InvalidOperationException($"Rong Ho round {roundId} does not exist.");
        if (game != GameId)
        {
            throw new InvalidOperationException($"Rong Ho round {roundId} is game {game}'s: the store of game {GameId} takes no bet for it.");
        }
    }

    private static async Task<(IEnumerable<Posting> Postings, RongHoBetBatchOutcome Outcome)> TakeBetsAsync(
        LedgerTransactionContext context,
        RongHoBetBatch batch,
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
            SELECT r.status = {(short)RongHoRoundStatus.Open} AND clock_timestamp() >= r.betting_at AND clock_timestamp() < r.closes_at,
                   r.min_stake
              FROM game.rongho_round AS r
             WHERE r.id = $1
               FOR SHARE
            """))
        {
            round.Parameters.Add(Bigint(batch.RoundId));
            await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Rong Ho round {batch.RoundId} does not exist.");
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
              FROM game.rongho_bet AS b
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

        // Stakes as they stand with this batch in: the answers of the taken requests and of the resent ones. The balances
        // too: each read under the lock, less what this batch takes from it.
        var standing = await ReadPlayerStakesAsync(context.CreateCommand(PlayerStakesSql), batch.RoundId, players, cancellationToken).ConfigureAwait(false);
        var balanceAfter = balancesByPlayer.ToDictionary(
            b => b.Key,
            b => b.Value - taken.Where(d => d.Request.PlayerId == b.Key).Sum(d => d.Taken));
        var answers = new Dictionary<Guid, RongHoBetAnswer>(batch.Requests.Count);
        foreach (var request in batch.Requests)
        {
            answers[request.RequestId] = refused.TryGetValue(request.RequestId, out var refusal)
                ? new RongHoBetAnswer(RongHoBetFate.Refused, refusal, Empty, balanceAfter.GetValueOrDefault(request.PlayerId))
                : new RongHoBetAnswer(
                    already.Contains((request.PlayerId, request.Index)) || met.Contains(request.RequestId) ? RongHoBetFate.AlreadyTaken : RongHoBetFate.Taken,
                    null,
                    standing.TryGetValue(request.PlayerId, out var stakes) ? stakes : Empty,
                    balanceAfter.GetValueOrDefault(request.PlayerId));
        }

        var outcome = new RongHoBetBatchOutcome(answers);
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
            INSERT INTO game.rongho_round_player AS p (round_id, player_id, stake)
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
                throw new InvalidOperationException($"Rong Ho round {roundId}: {written} positions written for {byPlayer.Count} players.");
            }
        }

        var byGate = taken.SelectMany(d => d.Taking).GroupBy(s => s.GateId).Select(g => (Gate: (short)g.Key, Stake: g.Sum(s => s.Amount))).ToList();
        await using (var gates = context.CreateCommand(
            """
            INSERT INTO game.rongho_round_gate AS g (round_id, gate, stake)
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
            INSERT INTO game.rongho_bet (request_id, round_id, player_id, login_id, idx, gate, amount)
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

    public Task<RongHoBetBatchOutcome?> ReadBetBatchFateAsync(RongHoBetBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        return ReadBatchAsync(batch, refuseTheRest: false, cancellationToken);
    }

    /// <param name="refuseTheRest">
    /// True for a batch the ledger found already applied: it is in the round whatever the round's status. False for a fate:
    /// null while the round is open.
    /// </param>
    private async Task<RongHoBetBatchOutcome?> ReadBatchAsync(RongHoBetBatch batch, bool refuseTheRest, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT r.status, k.player_id, k.idx, b.request_id
              FROM game.rongho_round AS r
              LEFT JOIN (SELECT DISTINCT u.player_id, u.idx FROM unnest($2::bigint[], $3::bigint[]) AS u(player_id, idx)) AS k ON true
              LEFT JOIN game.rongho_bet AS b ON b.round_id = r.id AND b.player_id = k.player_id AND b.idx = k.idx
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

            if (!refuseTheRest && (RongHoRoundStatus)reader.GetInt16(0) == RongHoRoundStatus.Open)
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

        var answers = new Dictionary<Guid, RongHoBetAnswer>(batch.Requests.Count);
        foreach (var request in batch.Requests)
        {
            var own = standing.TryGetValue(request.PlayerId, out var stakes) ? stakes : Empty;
            // Its own rows under its (player, idx): taken. Otherwise not in the round: refused (the reason is not known on a read).
            answers[request.RequestId] = found.TryGetValue((request.PlayerId, request.Index), out var takenAs) && takenAs == request.RequestId
                ? new RongHoBetAnswer(RongHoBetFate.Taken, null, own)
                : new RongHoBetAnswer(RongHoBetFate.Refused, null, Empty);
        }

        return new RongHoBetBatchOutcome(answers);
    }

    /// <summary>What the batch writes, all of it — the key is refused for any other content.</summary>
    private static string BatchIntent(RongHoBetBatch batch)
    {
        var text = new StringBuilder("rongho bets round ").Append(batch.RoundId.ToString(CultureInfo.InvariantCulture));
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
    public async Task<RongHoPlayerStakes> ReadPlayerRoundAsync(long roundId, long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT b.gate, sum(b.amount)::bigint, max(b.idx)
              FROM game.rongho_bet AS b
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

        return new RongHoPlayerStakes(stakes, lastIndex);
    }

    public async Task<IReadOnlyList<RongHoRoundRecord>> ReadShownRoundsAsync(int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            {SelectRound}
             WHERE r.game_id = $1 AND r.status IN ({(short)RongHoRoundStatus.Closed}, {(short)RongHoRoundStatus.Settled})
               AND r.reveals_at <= clock_timestamp()
             ORDER BY r.gn DESC
             LIMIT $2
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Integer(limit));
        var rounds = new List<RongHoRoundRecord>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rounds.Add(ReadRound(reader));
        }

        return rounds;
    }

    public async Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT g.gate, g.stake FROM game.rongho_round_gate AS g WHERE g.round_id = $1");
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
    /// since its last look (OTHERS_BET). Bets commit in id order while one host posts one batch at a time; one that commits
    /// under an id already passed is never told as new — its money is in the gate totals all the same.
    /// </summary>
    public async Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT b.id, b.player_id, b.gate, b.amount FROM game.rongho_bet AS b WHERE b.round_id = $1 AND b.id > $2 ORDER BY b.id");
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

    private const string RoundBetsSql = "SELECT b.id, b.player_id, b.gate, b.amount FROM game.rongho_bet AS b WHERE b.round_id = $1 ORDER BY b.id";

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
          FROM game.rongho_bet AS b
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
        await using var command = dataSource.CreateCommand("SELECT p.player_id FROM game.rongho_round_player AS p WHERE p.round_id = $1");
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
        await using var command = context.CreateCommand("SELECT p.player_id, p.stake FROM game.rongho_round_player AS p WHERE p.round_id = $1");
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
        r.closed_at, r.settled_at, r.voided_at, r.dragon_card, r.tiger_card, r.gem1, r.gem2, r.gem3, r.gem4, r.gem5,
        r.result_key, r.key_index, r.md5, r.steered
        """;

    private const string SelectRound = $"SELECT {RoundColumns} FROM game.rongho_round AS r";

    private const int RoundColumnCount = 24;

    private static async Task<RongHoRoundRecord?> ReadRoundAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRound(reader) : null;
    }

    private static RongHoRoundRecord ReadRound(NpgsqlDataReader reader)
    {
        DateTimeOffset At(int ordinal) => reader.GetFieldValue<DateTimeOffset>(ordinal);
        DateTimeOffset? MaybeAt(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

        return new RongHoRoundRecord(
            reader.GetInt64(0),
            reader.GetInt64(1),
            (RongHoRoundStatus)reader.GetInt16(2),
            reader.GetInt64(3),
            new RoundTimes(At(4), At(5), At(6), At(7), At(8), At(9)),
            MaybeAt(10),
            MaybeAt(11),
            MaybeAt(12),
            new Coup(Card.OfKind(reader.GetInt16(13)), Card.OfKind(reader.GetInt16(14))),
            reader.IsDBNull(15)
                ? null
                : new SlotGems(reader.GetInt16(15), reader.GetInt16(16), reader.GetInt16(17), reader.GetInt16(18), reader.GetInt16(19)),
            reader.IsDBNull(22)
                ? null
                : new RoundCommitment(reader.GetString(20), reader.GetInt16(21), reader.GetString(22)),
            reader.GetBoolean(23));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The fence and parameters (as BauCuaRoundStore's, for game.rongho_round)
    // ---------------------------------------------------------------------------------------------------------------------

    private static string HeldBy(string? round, string holder, string epoch, string game, string? and = null) => $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {(round is null ? game : $"{round}.game_id")} AND held.game_id = {game}
                   AND held.holder_id = {holder} AND held.epoch = {epoch} AND held.expires_at > clock_timestamp(){(and is null ? "" : $" AND {and}")})
        """;

    private const string PresentAtClose = "held.acquired_at <= r.closes_at";

    private const string AbsentAtClose = "held.acquired_at > r.closes_at";

    private const string NoCloseOverdue =
        "NOT EXISTS (SELECT 1 FROM game.rongho_round AS due WHERE due.game_id = l.game_id AND due.status = 1 AND due.closes_at < clock.at)";

    private const string OwnLeaseRow = "l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2";

    private const string LeaseRow = $"{OwnLeaseRow} AND l.expires_at > clock_timestamp()";

    private static readonly IReadOnlyDictionary<int, long> Empty = new Dictionary<int, long>();

    private void AddLease(NpgsqlCommand command, RongHoLease lease)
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

    /// <summary>A column a version may not have (the gems, the commitment): the value, or SQL NULL.</summary>
    private static NpgsqlParameter MaybeSmallint(short? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value.HasValue ? value.Value : DBNull.Value };

    private static NpgsqlParameter MaybeText(string? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value ?? (object)DBNull.Value };

    private static NpgsqlParameter Uuid(Guid value) => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter Bigints(IEnumerable<long> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = values.ToArray() };

    private static NpgsqlParameter Smallints(IEnumerable<short> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = values.ToArray() };

    private static NpgsqlParameter Uuids(IEnumerable<Guid> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid, Value = values.ToArray() };

    /// <summary>A transition inside a ledger transaction did not apply: the work rolls everything back.</summary>
    private sealed class TransitionRefusedException() : Exception("The rongho round transition did not apply.");

    /// <summary>The frozen round names a player the settlement or void did not lock: everything rolls back.</summary>
    private sealed class LockListOutdatedException() : Exception("The rongho round changed after its accounts to lock were read.");

    /// <summary>Every request of a batch was refused or resent: the work rolls back, the ledger applies nothing.</summary>
    private sealed class NothingTakenException(RongHoBetBatchOutcome outcome) : Exception("No request of the batch was taken.")
    {
        public RongHoBetBatchOutcome Outcome { get; } = outcome;
    }
}
