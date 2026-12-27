using System.Globalization;
using Games.Plinko;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Plinko;

/// <summary>A spin as a command asks it. <paramref name="SpinId"/> and <paramref name="RequestId"/> are taken once, and kept for every attempt of that command.</summary>
public sealed record PlinkoSpinOrder(long SpinId, Guid RequestId, short GameId, long PlayerId, long LoginId, long Stake, int Balls);

/// <summary>A "Thử Vận May" as a command asks it. <paramref name="SpinId"/> is spent only when the try wins and opens a mini game.</summary>
public sealed record PlinkoTryOrder(long SpinId, Guid RequestId, short GameId, long PlayerId, long LoginId, long Stake);

/// <summary>Why a spin or a try was refused. Nothing was written.</summary>
public enum PlinkoRefusal
{
    InvalidBet = 1,
    GameClosed,
    SessionEnded,
    InsufficientFunds,

    /// <summary>A "Thử Vận May" at a meter the client would not even let be pressed (under one per cent).</summary>
    NotEnoughPoints,

    /// <summary>
    /// A "Thử Vận May" whose meter was spent by another press between the roll and the writing: the meter is one pot, and two
    /// presses never spend it twice (the lead, 2026-12-27). Press again.
    /// </summary>
    MeterChanged,

    /// <summary>
    /// The order was asked again after the ledger compaction (P7b) took its spin, row and key: played once already, never again
    /// (<see cref="LedgerTransactionContext.CompactionReachedAsync"/>).
    /// </summary>
    Compacted,
}

/// <summary>
/// A spin taken and committed, as the wire tells it; read back the same when an earlier attempt committed it. A mini game
/// opened by a won "Thử Vận May" is one of these too: no bet, no balls of its own, only <see cref="MiniGame"/>.
/// </summary>
/// <param name="JackpotWon">What the pool of this bet level paid; zero without a pop.</param>
/// <param name="MeterLeft">The "Thử Vận May" meter of this player at this bet level once the spin was written.</param>
public sealed record PlinkoSpinTaken(
    long SpinId,
    short GameId,
    long Stake,
    int Balls,
    long TotalBet,
    IReadOnlyList<BallFall> Falls,
    WheelSlice? Wheel,
    long WheelPay,
    MiniGameVisit? MiniGame,
    long JackpotWon,
    int MeterLeft)
{
    /// <summary>What the bins paid.</summary>
    public long BallsPaid => Falls.Sum(fall => fall.Pay);

    /// <summary>What the mini game paid, its jackpot apart.</summary>
    public long MiniWon => MiniGame?.Paid ?? 0;

    /// <summary>What the client shows as the spin's win: <c>tWA</c>.</summary>
    public long Paid => BallsPaid + WheelPay + MiniWon + JackpotWon;

    /// <summary>What left the player's wallet.</summary>
    public long Charged => TotalBet;

    public bool Jackpot => JackpotWon > 0;
}

/// <summary>A spin's fate: taken, or refused with nothing written.</summary>
public sealed record PlinkoSpinResult(PlinkoSpinTaken? Taken, PlinkoRefusal? Refusal)
{
    public static PlinkoSpinResult Of(PlinkoSpinTaken taken) => new(taken, null);

    public static PlinkoSpinResult Refused(PlinkoRefusal refusal) => new(null, refusal);
}

/// <summary>A "Thử Vận May" taken and committed: what it spent, and the mini game it opened when it won.</summary>
/// <param name="SpentPoints">The meter it was taken at — the chance it had, out of <paramref name="TotalPoints"/>.</param>
public sealed record PlinkoTryTaken(bool Won, int SpentPoints, int TotalPoints, PlinkoSpinTaken? Opened);

/// <summary>A try's fate: taken, or refused with nothing written.</summary>
public sealed record PlinkoTryResult(PlinkoTryTaken? Taken, PlinkoRefusal? Refusal)
{
    public static PlinkoTryResult Of(PlinkoTryTaken taken) => new(taken, null);

    public static PlinkoTryResult Refused(PlinkoRefusal refusal) => new(null, refusal);
}

/// <summary>A player's "Thử Vận May" meter at one bet level: the subscribe frame's <c>bs[{b, cP, tP}]</c>.</summary>
public readonly record struct PlinkoMeter(long Stake, int Points, int Total);

/// <summary>
/// One spin of Plinko as ONE ledger transaction (the lead, 2026-12-27): the player's main account, the house's capital and the
/// jackpot of the bet level are locked; the login must live, the game be open and the balance, read under the lock, cover the
/// bet; the levers are read and the balls laid; the bet, every ball, the lucky wheel, both mini game rounds and the jackpot are
/// one set of postings, with the spin's row beside them. Whole or not at all — a player who drops out while the mini game is
/// still playing on screen has the money already, and the 1907 / 1908 frames that show it are sent after the COMMIT.
/// <para>
/// A "Thử Vận May" spends the meter and never money, so a lost one is a transaction of its own without the ledger; a won one
/// always pays something (<see cref="MiniGameRules"/> sees to that) and goes the same way as a spin. The meter is spent on the
/// condition it is still what the roll was taken against, so two fast presses spend it once.
/// </para>
/// </summary>
/// <remarks>Levers apply only while public sign-up is closed, the lab gate of every game: otherwise an order stays waiting and a spin is the game's own.</remarks>
public sealed class PlinkoSpinStore(NpgsqlDataSource dataSource, PostgresLedger ledger, TimeProvider time, IRandomSource random, IConfiguration configuration)
{
    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(3);

    /// <summary>The id of the next spin: the ledger reference's, stated before the transaction. One a command, whatever its attempts.</summary>
    public async Task<long> NextSpinIdAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT nextval('game.plinko_spin_id_seq')", QuickStatement);
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>Whether this player has ever spun this game: what decides the tutorial's three cards (<c>iF</c>, PlinkoController.ts:267).</summary>
    public async Task<bool> HasPlayedAsync(long playerId, short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT 1 FROM game.plinko_spin AS s WHERE s.player_id = $1 AND s.game_id = $2 LIMIT 1", QuickStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null;
    }

    /// <summary>The player's meter at every bet level of the game, by ascending stake: what 1902 tells the client.</summary>
    public async Task<IReadOnlyList<PlinkoMeter>> ReadMetersAsync(long playerId, short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT m.stake, m.points FROM game.plinko_meter AS m WHERE m.player_id = $1 AND m.game_id = $2",
            QuickStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        var held = new Dictionary<long, int>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                held[reader.GetInt64(0)] = reader.GetInt32(1);
            }
        }

        // Every bet level is shown, the ones never played included: the client reads one bar for each (PlinkoController.ts:714-731).
        return [.. PlinkoGame.BetLevels.Select(stake => new PlinkoMeter(stake, held.GetValueOrDefault(stake), Meter.Total))];
    }

    /// <remarks>Throws as <see cref="PostgresLedger.PostWithinLockedAsync"/> does: on an outcome not known, ask again with the SAME order.</remarks>
    public async Task<PlinkoSpinResult> SpinAsync(PlinkoSpinOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.GameId != PlinkoGame.GameId || !PlinkoGame.IsBetLevel(order.Stake) || !PlinkoGame.IsBallCount(order.Balls))
        {
            return PlinkoSpinResult.Refused(PlinkoRefusal.InvalidBet);
        }

        if (await ReadPoolAsync(order.GameId, order.Stake, cancellationToken).ConfigureAwait(false) is not { } pool)
        {
            return PlinkoSpinResult.Refused(PlinkoRefusal.InvalidBet);
        }

        var (main, house, jackpot) = await AccountsAsync(order.PlayerId, pool.Id, cancellationToken).ConfigureAwait(false);
        var key = IdempotencyKey.From($"pk:spin:{order.RequestId.ToString("N", CultureInfo.InvariantCulture)}");
        var now = time.GetUtcNow();
        PlinkoSpinTaken? taken = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Settle,
                    new LedgerReference(LedgerReferenceKind.PlinkoSpin, order.SpinId),
                    Intent(order),
                    [main, house, jackpot],
                    async (context, balances, ct) =>
                    {
                        // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                        taken = null;
                        var (postings, spin) = await TakeAsync(context, order, pool, now, main, house, jackpot, balances, ct).ConfigureAwait(false);
                        taken = spin;
                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (result.Status == PostingStatus.Applied)
            {
                return PlinkoSpinResult.Of(taken ?? throw new InvalidOperationException("An applied Plinko spin left no row."));
            }

            return PlinkoSpinResult.Of(
                await ReadTakenAsync(order.RequestId, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"The Plinko spin {order.RequestId} is applied in the ledger and has no row."));
        }
        catch (PlinkoRefusedException refused)
        {
            return PlinkoSpinResult.Refused(refused.Refusal);
        }
        catch (PostgresException closed) when (closed.ConstraintName == "plinko_spin_while_open")
        {
            // Closed between the transaction's look at the switch and its row: rolled back whole, like any refusal.
            return PlinkoSpinResult.Refused(PlinkoRefusal.GameClosed);
        }
    }

    /// <summary>
    /// One press of "Thử Vận May": the meter of this player at this bet level is the chance, to the point, and goes back to zero
    /// either way (<c>faqThuVanMay.png</c>). A win opens a mini game and is written as a spin of its own.
    /// </summary>
    /// <remarks>Throws as <see cref="PostgresLedger.PostWithinLockedAsync"/> does: on an outcome not known, ask again with the SAME order.</remarks>
    public async Task<PlinkoTryResult> TryAsync(PlinkoTryOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.GameId != PlinkoGame.GameId || !PlinkoGame.IsBetLevel(order.Stake))
        {
            return PlinkoTryResult.Refused(PlinkoRefusal.InvalidBet);
        }

        // The same press asked again: its own row says what it did, won or lost, before anything is rolled.
        if (await ReadTriedAsync(order.RequestId, order.Stake, cancellationToken).ConfigureAwait(false) is { } already)
        {
            return PlinkoTryResult.Of(already);
        }

        if (await ReadPoolAsync(order.GameId, order.Stake, cancellationToken).ConfigureAwait(false) is not { } pool)
        {
            return PlinkoTryResult.Refused(PlinkoRefusal.InvalidBet);
        }

        var seen = await ReadMeterAsync(order.PlayerId, order.GameId, order.Stake, cancellationToken).ConfigureAwait(false);
        if (!Meter.CanTry(seen))
        {
            return PlinkoTryResult.Refused(PlinkoRefusal.NotEnoughPoints);
        }

        // Rolled ONCE, against the meter it was rolled for: whichever way the write goes, the chance was the meter shown.
        var won = Meter.Try(random, seen);
        if (!won)
        {
            return await LoseAsync(order, seen, cancellationToken).ConfigureAwait(false);
        }

        // Drawn outside the transaction: a deadlock runs the work again, and a visit drawn again would be a second draw at one press.
        var visit = PlinkoRules.TryYourLuck(random, order.Stake);
        var (main, house, jackpot) = await AccountsAsync(order.PlayerId, pool.Id, cancellationToken).ConfigureAwait(false);
        var key = IdempotencyKey.From($"pk:try:{order.RequestId.ToString("N", CultureInfo.InvariantCulture)}");
        var now = time.GetUtcNow();
        PlinkoSpinTaken? opened = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Settle,
                    new LedgerReference(LedgerReferenceKind.PlinkoSpin, order.SpinId),
                    Intent(order),
                    [main, house, jackpot],
                    async (context, balances, ct) =>
                    {
                        opened = null;
                        var (postings, spin) = await WinAsync(context, order, pool, visit, seen, now, main, house, jackpot, balances, ct).ConfigureAwait(false);
                        opened = spin;
                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (result.Status == PostingStatus.Applied)
            {
                return PlinkoTryResult.Of(new PlinkoTryTaken(true, seen, Meter.Total, opened ?? throw new InvalidOperationException("A won Plinko try left no mini game.")));
            }

            return PlinkoTryResult.Of(
                await ReadTriedAsync(order.RequestId, order.Stake, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"The Plinko try {order.RequestId} is applied in the ledger and has no row."));
        }
        catch (PlinkoRefusedException refused)
        {
            return PlinkoTryResult.Refused(refused.Refusal);
        }
        catch (PostgresException closed) when (closed.ConstraintName == "plinko_spin_while_open")
        {
            return PlinkoTryResult.Refused(PlinkoRefusal.GameClosed);
        }
    }

    /// <summary>A press that lost: no money, so no ledger — one transaction holding the try's own row and the meter it spent.</summary>
    private async Task<PlinkoTryResult> LoseAsync(PlinkoTryOrder order, int seen, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        if (!await IsLiveAsync(connection, transaction, order.LoginId, order.PlayerId, now, cancellationToken).ConfigureAwait(false))
        {
            return PlinkoTryResult.Refused(PlinkoRefusal.SessionEnded);
        }

        if (!await IsOpenAsync(connection, transaction, order.GameId, cancellationToken).ConfigureAwait(false))
        {
            return PlinkoTryResult.Refused(PlinkoRefusal.GameClosed);
        }

        // The row first: the same press asked again writes nothing, and so spends the meter once.
        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO game.plinko_try (request_id, game_id, player_id, login_id, stake, spent_points, total_points, won, spin_id)
            VALUES ($1, $2, $3, $4, $5, $6, $7, false, NULL)
                ON CONFLICT (request_id) DO NOTHING
            """, connection, transaction))
        {
            insert.Parameters.Add(Uuid(order.RequestId));
            insert.Parameters.Add(Smallint(order.GameId));
            insert.Parameters.Add(Bigint(order.PlayerId));
            insert.Parameters.Add(Bigint(order.LoginId));
            insert.Parameters.Add(Bigint(order.Stake));
            insert.Parameters.Add(Integer(seen));
            insert.Parameters.Add(Integer(Meter.Total));
            if (await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return PlinkoTryResult.Of(
                    await ReadTriedAsync(order.RequestId, order.Stake, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException($"The Plinko try {order.RequestId} was written and cannot be read back."));
            }
        }

        if (!await SpendMeterAsync(connection, transaction, order.PlayerId, order.GameId, order.Stake, seen, cancellationToken).ConfigureAwait(false))
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return PlinkoTryResult.Refused(PlinkoRefusal.MeterChanged);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return PlinkoTryResult.Of(new PlinkoTryTaken(false, seen, Meter.Total, null));
    }

    private async Task<(IEnumerable<Posting> Postings, PlinkoSpinTaken Taken)> TakeAsync(
        LedgerTransactionContext context,
        PlinkoSpinOrder order,
        PoolRow pool,
        DateTimeOffset now,
        AccountId main,
        AccountId house,
        AccountId jackpot,
        IReadOnlyDictionary<AccountId, long> balances,
        CancellationToken cancellationToken)
    {
        await GuardAsync(context, order.LoginId, order.PlayerId, order.GameId, now, cancellationToken).ConfigureAwait(false);

        var totalBet = PlinkoGame.TotalBet(order.Stake, order.Balls);
        if (balances[main] < totalBet)
        {
            throw new PlinkoRefusedException(PlinkoRefusal.InsufficientFunds);
        }

        // Levers apply only behind the lab gate; outside it an order waits and the spin is the board's own.
        var levers = SpinLevers.None;
        long? forceId = null;
        if (IdentityOptions.RegistrationClosed(configuration))
        {
            (levers, forceId) = await ReadLeversAsync(context, order, cancellationToken).ConfigureAwait(false);
        }

        var spin = PlinkoRules.Spin(random, order.Stake, order.Balls, levers);

        // The pool holds its seed at the least, its first spin included: what a player is shown is what a pop pays. A pop pays
        // all of it, this spin's contribution with it, and the house brings it back to its seed in the same breath.
        var contribution = totalBet * pool.ContributionBp / PayRates.Scale;
        var inPool = balances[jackpot];
        var topUp = Math.Max(0, pool.Seed - inPool);
        var jackpotWon = spin.Jackpot ? checked(inPool + topUp + contribution) : 0;
        if (spin.Jackpot)
        {
            topUp += pool.Seed;
        }

        var paid = checked(spin.Paid + jackpotWon);
        Posting[] postings =
        [
            new(main, checked(paid - totalBet)),
            new(jackpot, checked(contribution + topUp - jackpotWon)),
            new(house, checked(totalBet - contribution - spin.Paid - topUp)),
        ];

        await InsertSpinAsync(context, order.SpinId, order.RequestId, kind: 1, order, pool.Id, spin, contribution, topUp, jackpotWon, cancellationToken).ConfigureAwait(false);
        await CompactionGuardAsync(context, order.SpinId, cancellationToken).ConfigureAwait(false);

        var meter = await AddMeterAsync(context, order.PlayerId, order.GameId, order.Stake, spin.MeterPoints, cancellationToken).ConfigureAwait(false);
        if (forceId is { } force)
        {
            await ConsumeForceAsync(context, force, order.SpinId, cancellationToken).ConfigureAwait(false);
        }

        return (postings, new PlinkoSpinTaken(
            order.SpinId, order.GameId, order.Stake, order.Balls, totalBet, spin.Falls, spin.Wheel, spin.WheelPay, spin.MiniGame, jackpotWon, meter));
    }

    /// <summary>A press that won: the mini game it opened, written as a spin that bet nothing and dropped no balls of its own.</summary>
    private static async Task<(IEnumerable<Posting> Postings, PlinkoSpinTaken Taken)> WinAsync(
        LedgerTransactionContext context,
        PlinkoTryOrder order,
        PoolRow pool,
        MiniGameVisit visit,
        int seen,
        DateTimeOffset now,
        AccountId main,
        AccountId house,
        AccountId jackpot,
        IReadOnlyDictionary<AccountId, long> balances,
        CancellationToken cancellationToken)
    {
        await GuardAsync(context, order.LoginId, order.PlayerId, order.GameId, now, cancellationToken).ConfigureAwait(false);

        // The meter is spent on the condition it is still the one the roll was taken against (CLAUDE.md rule 18).
        if (!await SpendMeterAsync(context, order.PlayerId, order.GameId, order.Stake, seen, cancellationToken).ConfigureAwait(false))
        {
            throw new PlinkoRefusedException(PlinkoRefusal.MeterChanged);
        }

        var inPool = balances[jackpot];
        var topUp = Math.Max(0, pool.Seed - inPool);
        var jackpotWon = visit.Jackpot ? checked(inPool + topUp) : 0;
        if (visit.Jackpot)
        {
            topUp += pool.Seed;
        }

        // A free visit bets nothing and so puts nothing in the pool: the house pays its balls, and the pool only ever pays.
        var paid = checked(visit.Paid + jackpotWon);
        Posting[] postings =
        [
            new(main, paid),
            new(jackpot, checked(topUp - jackpotWon)),
            new(house, checked(-visit.Paid - topUp)),
        ];

        var spin = new PlinkoSpin(order.Stake, 0, 0, [], null, 0, visit, 0, OutcomeSource.Drawn);
        await InsertSpinAsync(context, order.SpinId, order.RequestId, kind: 2, new PlinkoSpinOrder(order.SpinId, order.RequestId, order.GameId, order.PlayerId, order.LoginId, order.Stake, 0), pool.Id, spin, contribution: 0, topUp, jackpotWon, cancellationToken).ConfigureAwait(false);

        await using (var insert = context.CreateCommand(
            """
            INSERT INTO game.plinko_try (request_id, game_id, player_id, login_id, stake, spent_points, total_points, won, spin_id)
            VALUES ($1, $2, $3, $4, $5, $6, $7, true, $8)
            """))
        {
            insert.Parameters.Add(Uuid(order.RequestId));
            insert.Parameters.Add(Smallint(order.GameId));
            insert.Parameters.Add(Bigint(order.PlayerId));
            insert.Parameters.Add(Bigint(order.LoginId));
            insert.Parameters.Add(Bigint(order.Stake));
            insert.Parameters.Add(Integer(seen));
            insert.Parameters.Add(Integer(Meter.Total));
            insert.Parameters.Add(Bigint(order.SpinId));
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await CompactionGuardAsync(context, order.SpinId, cancellationToken).ConfigureAwait(false);
        return (postings, new PlinkoSpinTaken(order.SpinId, order.GameId, order.Stake, 0, 0, [], null, 0, visit, jackpotWon, 0));
    }

    /// <summary>The login must live and the game be open, both read inside the transaction that writes.</summary>
    private static async Task GuardAsync(LedgerTransactionContext context, long loginId, long playerId, short gameId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using (var login = context.CreateCommand(
            $"""
            SELECT 1
              FROM identity.login AS l
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE l.id = $1 AND l.player_id = $2 AND {LoginStateSql.IsLive("$3", "$4")}
            """))
        {
            login.Parameters.Add(Bigint(loginId));
            login.Parameters.Add(Bigint(playerId));
            login.Parameters.Add(Timestamp(now));
            login.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
            if (await login.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null)
            {
                throw new PlinkoRefusedException(PlinkoRefusal.SessionEnded);
            }
        }

        await using var open = context.CreateCommand($"SELECT {GameSwitchStore.IsOpen("$1")}");
        open.Parameters.Add(Smallint(gameId));
        if (await open.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
        {
            throw new PlinkoRefusedException(PlinkoRefusal.GameClosed);
        }
    }

    /// <summary>
    /// The spin's id was drawn before the transaction: one the compaction reached is this order asked again after its spin, row
    /// and key were compacted — its key was free and its row's keys gone, so only this says it was played already.
    /// </summary>
    private static async Task CompactionGuardAsync(LedgerTransactionContext context, long spinId, CancellationToken cancellationToken)
    {
        if (await context.CompactionReachedAsync(new LedgerReference(LedgerReferenceKind.PlinkoSpin, spinId), cancellationToken).ConfigureAwait(false))
        {
            throw new PlinkoRefusedException(PlinkoRefusal.Compacted);
        }
    }

    private static async Task InsertSpinAsync(
        LedgerTransactionContext context,
        long spinId,
        Guid requestId,
        short kind,
        PlinkoSpinOrder order,
        long poolId,
        PlinkoSpin spin,
        long contribution,
        long topUp,
        long jackpotWon,
        CancellationToken cancellationToken)
    {
        await using var insert = context.CreateCommand(
            """
            INSERT INTO game.plinko_spin (id, request_id, kind, game_id, player_id, login_id, pool_id, stake, balls, total_bet,
                                          steps, wheel_bp, mini, bins_won, wheel_won, mini_won, contribution, top_up, jackpot_won,
                                          meter_points, outcome_from)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17, $18, $19, $20, $21)
            """);
        insert.Parameters.Add(Bigint(spinId));
        insert.Parameters.Add(Uuid(requestId));
        insert.Parameters.Add(Smallint(kind));
        insert.Parameters.Add(Smallint(order.GameId));
        insert.Parameters.Add(Bigint(order.PlayerId));
        insert.Parameters.Add(Bigint(order.LoginId));
        insert.Parameters.Add(Bigint(poolId));
        insert.Parameters.Add(Bigint(order.Stake));
        insert.Parameters.Add(Smallint(checked((short)spin.Balls)));
        insert.Parameters.Add(Bigint(spin.TotalBet));
        insert.Parameters.Add(Smallints(spin.Falls.Select(fall => checked((short)fall.Step))));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = spin.Wheel is { } wheel ? wheel.PayBp : DBNull.Value });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Jsonb, Value = spin.MiniGame is { } mini ? PlinkoMiniJson.Write(mini) : DBNull.Value });
        insert.Parameters.Add(Bigint(spin.BallsPaid));
        insert.Parameters.Add(Bigint(spin.WheelPay));
        insert.Parameters.Add(Bigint(spin.MiniGame?.Paid ?? 0));
        insert.Parameters.Add(Bigint(contribution));
        insert.Parameters.Add(Bigint(topUp));
        insert.Parameters.Add(Bigint(jackpotWon));
        insert.Parameters.Add(Smallints(spin.Falls.Select(fall => checked((short)fall.MeterPoints))));
        insert.Parameters.Add(Smallint((short)spin.Source));
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What the player's balls added to the meter of this bet level, never past a full one; the meter after it.</summary>
    private static async Task<int> AddMeterAsync(LedgerTransactionContext context, long playerId, short gameId, long stake, int points, CancellationToken cancellationToken)
    {
        await using var add = context.CreateCommand(
            """
            INSERT INTO game.plinko_meter (player_id, game_id, stake, points) VALUES ($1, $2, $3, least($4, $5))
                ON CONFLICT (player_id, game_id, stake)
                DO UPDATE SET points = least(game.plinko_meter.points + $4, $5), updated_at = clock_timestamp()
            RETURNING points
            """);
        add.Parameters.Add(Bigint(playerId));
        add.Parameters.Add(Smallint(gameId));
        add.Parameters.Add(Bigint(stake));
        add.Parameters.Add(Integer(points));
        add.Parameters.Add(Integer(Meter.Total));
        return await add.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is int left
            ? left
            : throw new InvalidOperationException($"The Plinko meter of player {playerId} at game {gameId} stake {stake} was not written.");
    }

    /// <summary>The meter back to zero, on the condition it still holds what the roll was taken against; false when it does not.</summary>
    private static async Task<bool> SpendMeterAsync(LedgerTransactionContext context, long playerId, short gameId, long stake, int seen, CancellationToken cancellationToken)
    {
        await using var spend = context.CreateCommand(SpendMeterSql);
        AddSpendMeterParameters(spend, playerId, gameId, stake, seen);
        return await spend.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    private static async Task<bool> SpendMeterAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, short gameId, long stake, int seen, CancellationToken cancellationToken)
    {
        await using var spend = new NpgsqlCommand(SpendMeterSql, connection, transaction);
        AddSpendMeterParameters(spend, playerId, gameId, stake, seen);
        return await spend.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    private const string SpendMeterSql =
        """
        UPDATE game.plinko_meter SET points = 0, updated_at = clock_timestamp()
         WHERE player_id = $1 AND game_id = $2 AND stake = $3 AND points = $4
        """;

    private static void AddSpendMeterParameters(NpgsqlCommand command, long playerId, short gameId, long stake, int seen)
    {
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(stake));
        command.Parameters.Add(Integer(seen));
    }

    /// <summary>The game's auto-lose and the order waiting for this player, locked: another spin of theirs waits to see it consumed.</summary>
    private static async Task<(SpinLevers Levers, long? ForceId)> ReadLeversAsync(LedgerTransactionContext context, PlinkoSpinOrder order, CancellationToken cancellationToken)
    {
        var autoLoseBp = 0;
        await using (var lever = context.CreateCommand("SELECT l.auto_lose_bp FROM game.plinko_lever AS l WHERE l.game_id = $1"))
        {
            lever.Parameters.Add(Smallint(order.GameId));
            autoLoseBp = await lever.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is int bp ? bp : 0;
        }

        await using var force = context.CreateCommand(
            "SELECT f.id, f.steps, f.pop, f.stake FROM game.plinko_force AS f WHERE f.game_id = $1 AND f.player_id = $2 AND f.status = 1 FOR UPDATE");
        force.Parameters.Add(Smallint(order.GameId));
        force.Parameters.Add(Bigint(order.PlayerId));
        await using var reader = await force.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return (new SpinLevers(null, autoLoseBp), null);
        }

        int[] steps = [.. reader.GetFieldValue<short[]>(1).Select(step => (int)step)];
        var stake = await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? (long?)null : reader.GetInt64(3);

        // An order of another ball count - or of another bet level, where it names one - is not an order for this spin: it
        // waits for one it fits, and the spin is drawn. A pop always names its level, for one pool pays per level.
        return steps.Length == order.Balls && (stake is null || stake == order.Stake)
            ? (new SpinLevers(steps, autoLoseBp, reader.GetBoolean(2)), reader.GetInt64(0))
            : (new SpinLevers(null, autoLoseBp), null);
    }

    /// <summary>Waiting to applied, on the condition it still waits (CLAUDE.md rule 18): an order is one spin's, never two.</summary>
    private static async Task ConsumeForceAsync(LedgerTransactionContext context, long forceId, long spinId, CancellationToken cancellationToken)
    {
        await using var consume = context.CreateCommand(
            "UPDATE game.plinko_force SET status = 2, applied_spin_id = $2, applied_at = clock_timestamp() WHERE id = $1 AND status = 1");
        consume.Parameters.Add(Bigint(forceId));
        consume.Parameters.Add(Bigint(spinId));
        if (await consume.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"The Plinko order {forceId} was locked for this spin and no longer waits.");
        }
    }

    /// <summary>The spin a request applied, read back whole; null when none was.</summary>
    public async Task<PlinkoSpinTaken?> ReadTakenAsync(Guid requestId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT s.id, s.game_id, s.stake, s.balls, s.total_bet, s.steps, s.meter_points, s.wheel_bp, s.mini, s.jackpot_won,
                   coalesce(m.points, 0)
              FROM game.plinko_spin AS s
              LEFT JOIN game.plinko_meter AS m ON m.player_id = s.player_id AND m.game_id = s.game_id AND m.stake = s.stake
             WHERE s.request_id = $1
            """,
            QuickStatement);
        command.Parameters.Add(Uuid(requestId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Taken(reader) : null;
    }

    private static PlinkoSpinTaken Taken(NpgsqlDataReader reader)
    {
        var stake = reader.GetInt64(2);
        var balls = reader.GetInt16(3);
        int[] steps = [.. reader.GetFieldValue<short[]>(5).Select(step => (int)step)];
        int[] points = [.. reader.GetFieldValue<short[]>(6).Select(point => (int)point)];
        var wheel = reader.IsDBNull(7) ? (WheelSlice?)null : LuckyWheel.SliceOf(reader.GetInt32(7), mainGame: true);
        var mini = reader.IsDBNull(8) ? null : PlinkoMiniJson.Rebuild(PlinkoMiniJson.Read(reader.GetString(8)), stake);
        return new PlinkoSpinTaken(
            reader.GetInt64(0),
            reader.GetInt16(1),
            stake,
            balls,
            reader.GetInt64(4),
            balls == 0 ? [] : PlinkoRules.Falls(stake, steps, points),
            wheel,
            wheel is { } slice ? LuckyWheel.Pay(slice, stake) : 0,
            mini,
            reader.GetInt64(9),
            reader.GetInt32(10));
    }

    /// <summary>The press a request made, read back whole; null when it made none.</summary>
    private async Task<PlinkoTryTaken?> ReadTriedAsync(Guid requestId, long stake, CancellationToken cancellationToken)
    {
        int spent;
        int total;
        bool won;
        await using (var command = dataSource.CreateCommand(
            "SELECT t.spent_points, t.total_points, t.won FROM game.plinko_try AS t WHERE t.request_id = $1", QuickStatement))
        {
            command.Parameters.Add(Uuid(requestId));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            spent = reader.GetInt32(0);
            total = reader.GetInt32(1);
            won = reader.GetBoolean(2);
        }

        if (!won)
        {
            return new PlinkoTryTaken(false, spent, total, null);
        }

        return new PlinkoTryTaken(
            true, spent, total,
            await ReadTakenAsync(requestId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"The won Plinko try {requestId} at stake {stake} has no mini game."));
    }

    private async Task<int> ReadMeterAsync(long playerId, short gameId, long stake, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT m.points FROM game.plinko_meter AS m WHERE m.player_id = $1 AND m.game_id = $2 AND m.stake = $3", QuickStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(stake));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is int points ? points : 0;
    }

    private async Task<PoolRow?> ReadPoolAsync(short gameId, long stake, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT p.id, p.seed, p.contribution_bp FROM game.plinko_pool AS p WHERE p.game_id = $1 AND p.stake = $2",
            QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(stake));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new PoolRow(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt32(2))
            : null;
    }

    private async Task<(AccountId Main, AccountId House, AccountId Jackpot)> AccountsAsync(long playerId, long poolId, CancellationToken cancellationToken)
    {
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [playerId], cancellationToken).ConfigureAwait(false);
        if (!mains.TryGetValue(playerId, out var main))
        {
            throw new InvalidOperationException($"Player {playerId} has no main account.");
        }

        return (
            main,
            await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false),
            await ledger.EnsureAccountAsync(AccountKind.PlinkoJackpot, poolId, cancellationToken).ConfigureAwait(false));
    }

    private static async Task<bool> IsLiveAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long loginId, long playerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var login = new NpgsqlCommand(
            $"""
            SELECT 1
              FROM identity.login AS l
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE l.id = $1 AND l.player_id = $2 AND {LoginStateSql.IsLive("$3", "$4")}
            """, connection, transaction);
        login.Parameters.Add(Bigint(loginId));
        login.Parameters.Add(Bigint(playerId));
        login.Parameters.Add(Timestamp(now));
        login.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
        return await login.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null;
    }

    private static async Task<bool> IsOpenAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, CancellationToken cancellationToken)
    {
        await using var open = new NpgsqlCommand($"SELECT {GameSwitchStore.IsOpen("$1")}", connection, transaction);
        open.Parameters.Add(Smallint(gameId));
        return await open.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>Every value the request states, and none the spin decides: a transaction that runs again may draw again.</summary>
    private static string Intent(PlinkoSpinOrder order) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"plinko spin {order.RequestId:N}: game {order.GameId} player {order.PlayerId} login {order.LoginId} stake {order.Stake} balls {order.Balls}");

    private static string Intent(PlinkoTryOrder order) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"plinko try {order.RequestId:N}: game {order.GameId} player {order.PlayerId} login {order.LoginId} stake {order.Stake}");

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Smallints(IEnumerable<short> values) => new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = values.ToArray() };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter Uuid(Guid value) => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value };

    private sealed record PoolRow(long Id, long Seed, int ContributionBp);

    private sealed class PlinkoRefusedException(PlinkoRefusal refusal) : Exception($"The Plinko command was refused: {refusal}.")
    {
        public PlinkoRefusal Refusal { get; } = refusal;
    }
}
