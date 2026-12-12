using System.Globalization;
using Games.Slots;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Slots;

/// <summary>
/// One pick of X2 as a command asks it (1306). <paramref name="NewGambleId"/> is taken once, before the first attempt, and kept
/// for every attempt: it is the id of the gamble the pick starts, if it starts one.
/// </summary>
public sealed record SlotGambleOrder(long NewGambleId, long PlayerId, long LoginId, short GameId);

/// <summary>Why a pick was not made. Nothing was written.</summary>
public enum SlotGambleRefusal
{
    /// <summary>No gamble plays, and the player's latest spin of the game has no win to gamble: none, a pop, or one gambled already.</summary>
    NothingToGamble = 1,
    GameClosed,
    SessionEnded,

    /// <summary>The first pick stakes the win, out of the wallet: the wallet no longer holds it.</summary>
    InsufficientFunds,

    /// <summary>A second pick within the click window of the last one, or one racing another command: dropped, not answered (Q11).</summary>
    TooSoon,

    /// <summary>
    /// A first pick asked again after the ledger compaction (P7b) took the gamble it started, row and key: its win was gambled once
    /// already, never again (<see cref="LedgerTransactionContext.CompactionReachedAsync"/>).
    /// </summary>
    Compacted,
}

/// <summary>Who collected a gamble: <c>game.slot_gamble.collected_by</c>.</summary>
public enum SlotGambleCollector : short
{
    /// <summary>1309: the player stopped.</summary>
    Player = 1,

    /// <summary>The player's next spin of the game, before it was spun.</summary>
    NextSpin = 2,

    /// <summary>Left without a pick for the idle time: the sweeper.</summary>
    Idle = 3,

    /// <summary>The version's last pick won: paid out on its own.</summary>
    Ceiling = 4,
}

/// <summary>A pick as 1306 tells it: <c>iid</c> 0 won or lost, and <c>crd</c>, the credit it left; whether that credit went to the wallet.</summary>
public sealed record SlotGamblePicked(long GambleId, int Step, bool Won, long Credit, bool Collected);

/// <summary>A pick made, or refused with nothing written.</summary>
public sealed record SlotGambleResult(SlotGamblePicked? Picked, SlotGambleRefusal? Refusal)
{
    public static SlotGambleResult Of(SlotGamblePicked picked) => new(picked, null);

    public static SlotGambleResult Refused(SlotGambleRefusal refusal) => new(null, refusal);
}

/// <summary>A gamble that plays: what 1300's <c>lss</c> shows the player who comes back to it.</summary>
public sealed record SlotGamblePlaying(long GambleId, long Credit, int Step);

/// <summary>
/// What one click of X2 acts on, read once when it comes (<see cref="SlotGambleStore.AimAsync"/>): the player's latest win, to start
/// a gamble on; or the gamble that plays, at the pick it is at; or nothing, said once. Every attempt of that click acts on it and
/// nothing else: an attempt after an outcome not known asks the same pick again under the same key, and reads back what an
/// earlier attempt made (CLAUDE.md rule 10). Read again at each attempt, the state would be what that earlier attempt left -
/// and the retry a further pick nobody asked for (review of B9, 2026-11-06).
/// </summary>
public sealed class SlotGambleAim
{
    internal SlotGambleAim(SlotGambleOrder order, SlotGambleStore.LatestSpin? start, SlotGambleStore.PlayingState? on, SlotGambleRefusal? refusal)
    {
        Order = order;
        Start = start;
        On = on;
        Refusal = refusal;
    }

    public SlotGambleOrder Order { get; }

    /// <summary>Nothing for this click to pick: every attempt of it is answered so.</summary>
    public SlotGambleRefusal? Refusal { get; }

    internal SlotGambleStore.LatestSpin? Start { get; }

    internal SlotGambleStore.PlayingState? On { get; }
}

/// <summary>
/// X2 (docs/THIET-KE-SLOT-LON.md §5.2, Q10, Q11): a win gambled pick by pick, its money on an escrow (kind 62, owner = the
/// gamble's id) that always holds exactly its credit. The first pick stakes the win out of the wallet; a winning pick has the
/// house add the difference to the escrow, a losing one hands the escrow to the house; a stop, the player's next spin, the
/// idle sweeper or the version's last winning pick pays the escrow into the wallet. Each command is ONE ledger transaction,
/// its key made from the gamble and its step, the gamble's row changed on the condition it is still at that step (rule 18).
/// </summary>
/// <remarks>The lever (<c>slot_lever.gamble_lose_bp</c>) applies only while public sign-up is closed, the lab gate of every game.</remarks>
public sealed class SlotGambleStore(NpgsqlDataSource dataSource, PostgresLedger ledger, TimeProvider time, IRandomSource random, IConfiguration configuration, TimeSpan? clickWindow = null)
{
    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(3);

    /// <summary>
    /// A win is gambled within this long of its spin, or never (by the database's clock): the client offers X2 at the spin. Far
    /// shorter than the ledger compaction keeps a spin (LedgerCompactor.DetailDays), so the spin a compaction keeps past its
    /// gamble - its game's newest - is never gambled a second time (review of B9).
    /// </summary>
    public static readonly TimeSpan OfferLife = TimeSpan.FromDays(1);

    /// <summary>Two picks closer than this are one click twice: the client leaves its cards clickable until 1306 comes back.</summary>
    private readonly TimeSpan _clickWindow = clickWindow ?? TimeSpan.FromSeconds(1);

    /// <summary>The id a gamble started by this command would have: the ledger reference's, stated before the transaction.</summary>
    public async Task<long> NextGambleIdAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT nextval('game.slot_gamble_id_seq')", QuickStatement);
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>The gamble of the player that plays at this game; null when none does.</summary>
    public async Task<SlotGamblePlaying?> ReadPlayingAsync(long playerId, short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT g.id, g.credit, g.step FROM game.slot_gamble AS g WHERE g.player_id = $1 AND g.game_id = $2 AND g.status = 2", QuickStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new SlotGamblePlaying(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt16(2))
            : null;
    }

    /// <summary>What a click of X2 acts on, read once when it comes (<see cref="SlotGambleAim"/>).</summary>
    public async Task<SlotGambleAim> AimAsync(SlotGambleOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (SlotMachines.Of(order.GameId)?.Gamble is null)
        {
            return new SlotGambleAim(order, null, null, SlotGambleRefusal.NothingToGamble);
        }

        var state = await ReadStateAsync(order.PlayerId, order.GameId, cancellationToken).ConfigureAwait(false);
        if (state.Playing is { } playing)
        {
            return playing.SinceLastStep < _clickWindow
                ? new SlotGambleAim(order, null, null, SlotGambleRefusal.TooSoon)
                : new SlotGambleAim(order, null, playing, null);
        }

        if (state.Latest is not { } spin || spin.Gambled is not null || spin.Paid < 2 || spin.Popped || spin.Age > OfferLife
            || !Gamble.CanGamble(spin.Paid, MoneyLimits.MaxAbsoluteAmount))
        {
            // A first pick asked again straight after it ended the gamble (a loss) is the same click, not a new one.
            return new SlotGambleAim(order, null, null, state.Latest?.Gambled < _clickWindow ? SlotGambleRefusal.TooSoon : SlotGambleRefusal.NothingToGamble);
        }

        return new SlotGambleAim(order, spin, null, null);
    }

    /// <summary>One click, aimed and asked in one attempt. A caller that asks again after an outcome not known aims once and asks with the aim.</summary>
    /// <remarks>Throws as <see cref="PostgresLedger.PostWithinAsync"/> does.</remarks>
    public async Task<SlotGambleResult> PickAsync(SlotGambleOrder order, CancellationToken cancellationToken) =>
        await PickAsync(await AimAsync(order, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    /// <summary>One attempt of an aimed click: the pick it aimed at, under that pick's key.</summary>
    /// <remarks>Throws as <see cref="PostgresLedger.PostWithinAsync"/> does: on an outcome not known, ask again with the SAME aim.</remarks>
    public async Task<SlotGambleResult> PickAsync(SlotGambleAim aim, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(aim);
        if (aim.Refusal is { } refusal)
        {
            return SlotGambleResult.Refused(refusal);
        }

        var order = aim.Order;
        var rules = SlotMachines.Of(order.GameId)?.Gamble ?? throw new InvalidOperationException($"Game {order.GameId} was aimed at with no X2.");
        var main = await MainAsync(order.PlayerId, cancellationToken).ConfigureAwait(false);
        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        try
        {
            return aim.On is { } playing
                ? await PickOnAsync(order, rules, playing, main, house, cancellationToken).ConfigureAwait(false)
                : await StartAsync(order, rules, aim.Start ?? throw new InvalidOperationException("An aim with nothing to pick and no refusal."), main, house, cancellationToken).ConfigureAwait(false);
        }
        catch (GambleRefusedException refused)
        {
            return SlotGambleResult.Refused(refused.Refusal);
        }
        catch (PostgresException raced) when (raced.SqlState == PostgresErrorCodes.UniqueViolation && raced.ConstraintName is "uq_slot_gamble_spin" or "uq_slot_gamble_playing")
        {
            // Another command started a gamble on this win first: this one is the same click.
            return SlotGambleResult.Refused(SlotGambleRefusal.TooSoon);
        }
        catch (InsufficientFundsException)
        {
            return SlotGambleResult.Refused(SlotGambleRefusal.InsufficientFunds);
        }
    }

    /// <summary>
    /// Pays the player's gamble at this game into the wallet, if one plays: what was collected, or null when none played (or
    /// another command ended it first). The same gamble is paid once, whatever asks.
    /// </summary>
    /// <remarks>Throws as <see cref="PostgresLedger.PostWithinAsync"/> does: on an outcome not known, ask again.</remarks>
    public async Task<long?> CollectAsync(long playerId, short gameId, SlotGambleCollector by, CancellationToken cancellationToken)
    {
        if (await ReadPlayingAsync(playerId, gameId, cancellationToken).ConfigureAwait(false) is not { } playing)
        {
            return null;
        }

        var main = await MainAsync(playerId, cancellationToken).ConfigureAwait(false);
        return await CollectAsync(playerId, playing, main, by, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The sweeper's: every gamble left without a pick for <paramref name="idle"/> (the database's clock), at most this many; how many it paid.</summary>
    public async Task<int> CollectIdleAsync(TimeSpan idle, int most, CancellationToken cancellationToken)
    {
        var idleGambles = new List<(long PlayerId, SlotGamblePlaying Playing)>();
        await using (var command = dataSource.CreateCommand(
            """
            SELECT g.player_id, g.id, g.credit, g.step
              FROM game.slot_gamble AS g
             WHERE g.status = 2 AND g.last_step_at < clock_timestamp() - $1
             ORDER BY g.last_step_at
             LIMIT $2
            """,
            QuickStatement))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = idle });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = most });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                idleGambles.Add((reader.GetInt64(0), new SlotGamblePlaying(reader.GetInt64(1), reader.GetInt64(2), reader.GetInt16(3))));
            }
        }

        var paid = 0;
        foreach (var (playerId, playing) in idleGambles)
        {
            var main = await MainAsync(playerId, cancellationToken).ConfigureAwait(false);
            paid += await CollectAsync(playerId, playing, main, SlotGambleCollector.Idle, cancellationToken).ConfigureAwait(false) is null ? 0 : 1;
        }

        return paid;
    }

    /// <summary>The first pick: the win leaves the wallet; a win puts the new credit in a new escrow, a loss hands the win to the house.</summary>
    private async Task<SlotGambleResult> StartAsync(SlotGambleOrder order, Gamble rules, LatestSpin spin, AccountId main, AccountId house, CancellationToken cancellationToken)
    {
        var id = order.NewGambleId;
        var key = IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"sl:x2:start:{id}"));
        var intent = string.Create(
            CultureInfo.InvariantCulture, $"slot x2 start {id}: game {order.GameId} player {order.PlayerId} login {order.LoginId} spin {spin.Id} base {spin.Paid}");
        SlotGamblePicked? picked = null;
        var result = await ledger.PostWithinAsync(
                key,
                TransactionKind.Settle,
                new LedgerReference(LedgerReferenceKind.SlotGamble, id),
                intent,
                async (context, ct) =>
                {
                    picked = null;
                    await RequireLiveLoginAsync(context, order, ct).ConfigureAwait(false);
                    await using (var open = context.CreateCommand($"SELECT {GameSwitchStore.IsOpen("$1")}"))
                    {
                        open.Parameters.Add(Smallint(order.GameId));
                        if (await open.ExecuteScalarAsync(ct).ConfigureAwait(false) is not true)
                        {
                            throw new GambleRefusedException(SlotGambleRefusal.GameClosed);
                        }
                    }

                    var escrow = await context.EnsureAccountAsync(AccountKind.SlotGambleEscrow, id, ct).ConfigureAwait(false);
                    var (won, steered) = await DrawAsync(context, order.GameId, ct).ConfigureAwait(false);
                    var credit = won ? Gamble.Next(spin.Paid) : 0;
                    var collected = won && rules.MostPicks == 1;
                    await using (var insert = context.CreateCommand(
                        """
                        INSERT INTO game.slot_gamble (id, game_id, player_id, spin_id, base, credit, step, status, collected_by, last_step_at, ended_at)
                        VALUES ($1, $2, $3, $4, $5, $6, 1, $7, $8, clock_timestamp(), CASE WHEN $7 = 2 THEN NULL ELSE clock_timestamp() END)
                        """))
                    {
                        insert.Parameters.Add(Bigint(id));
                        insert.Parameters.Add(Smallint(order.GameId));
                        insert.Parameters.Add(Bigint(order.PlayerId));
                        insert.Parameters.Add(Bigint(spin.Id));
                        insert.Parameters.Add(Bigint(spin.Paid));
                        insert.Parameters.Add(Bigint(credit));
                        insert.Parameters.Add(Smallint(won ? collected ? (short)3 : (short)2 : (short)4));
                        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = collected ? (short)SlotGambleCollector.Ceiling : DBNull.Value });
                        await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    // The gamble's id was drawn before the first attempt and kept by the aim: one the compaction reached is this pick
                    // asked again after its gamble, row and key were compacted — its win gambled already.
                    if (await context.CompactionReachedAsync(new LedgerReference(LedgerReferenceKind.SlotGamble, id), ct).ConfigureAwait(false))
                    {
                        throw new GambleRefusedException(SlotGambleRefusal.Compacted);
                    }

                    await InsertStepAsync(context, id, 1, won, spin.Paid, credit, steered, ct).ConfigureAwait(false);
                    picked = new SlotGamblePicked(id, 1, won, credit, collected);

                    // The win leaves the wallet whatever the pick: into the escrow as the new credit, or to the house.
                    return won
                        ? collected
                            ? [new(main, credit - spin.Paid), new(house, spin.Paid - credit)]
                            : [new(main, -spin.Paid), new(escrow, credit), new(house, spin.Paid - credit)]
                        : (IEnumerable<Posting>)[new(main, -spin.Paid), new(house, spin.Paid)];
                },
                cancellationToken)
            .ConfigureAwait(false);

        return SlotGambleResult.Of(result.Status == PostingStatus.Applied
            ? picked ?? throw new InvalidOperationException("An applied first pick left no row.")
            : await ReadPickAsync(id, 1, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>A further pick: a win has the house add the difference to the escrow, a loss hands the escrow to the house.</summary>
    private async Task<SlotGambleResult> PickOnAsync(SlotGambleOrder order, Gamble rules, PlayingState playing, AccountId main, AccountId house, CancellationToken cancellationToken)
    {
        var (id, credit, step) = (playing.Id, playing.Credit, playing.Step);
        if (!Gamble.CanGamble(credit, MoneyLimits.MaxAbsoluteAmount))
        {
            // Never reached at a ceiling of a few picks; a credit that could not grow within the safe range is paid out.
            await CollectAsync(order.PlayerId, new SlotGamblePlaying(id, credit, step), main, SlotGambleCollector.Ceiling, cancellationToken).ConfigureAwait(false);
            return SlotGambleResult.Refused(SlotGambleRefusal.NothingToGamble);
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.SlotGambleEscrow, id, cancellationToken).ConfigureAwait(false);
        var next = step + 1;
        var key = IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"sl:x2:pick:{id}:{next}"));
        // The login is a gate, not part of the pick: two sockets of one player clicking the same step are one pick.
        var intent = string.Create(CultureInfo.InvariantCulture, $"slot x2 pick {id} step {next}: game {order.GameId} player {order.PlayerId} credit {credit}");
        SlotGamblePicked? picked = null;
        var result = await ledger.PostWithinAsync(
                key,
                TransactionKind.Settle,
                new LedgerReference(LedgerReferenceKind.SlotGamble, id),
                intent,
                async (context, ct) =>
                {
                    picked = null;
                    await RequireLiveLoginAsync(context, order, ct).ConfigureAwait(false);
                    var (won, steered) = await DrawAsync(context, order.GameId, ct).ConfigureAwait(false);
                    var after = won ? Gamble.Next(credit) : 0;
                    var collected = won && next >= rules.MostPicks;
                    await using (var update = context.CreateCommand(
                        """
                        UPDATE game.slot_gamble
                           SET step = $3, credit = $4, status = $5, collected_by = $6, last_step_at = clock_timestamp(),
                               ended_at = CASE WHEN $5 = 2 THEN NULL ELSE clock_timestamp() END
                         WHERE id = $1 AND status = 2 AND step = $2
                        """))
                    {
                        update.Parameters.Add(Bigint(id));
                        update.Parameters.Add(Smallint(checked((short)step)));
                        update.Parameters.Add(Smallint(checked((short)next)));
                        update.Parameters.Add(Bigint(after));
                        update.Parameters.Add(Smallint(won ? collected ? (short)3 : (short)2 : (short)4));
                        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = collected ? (short)SlotGambleCollector.Ceiling : DBNull.Value });
                        if (await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
                        {
                            // Collected, lost or picked by another command since it was read: this click comes too late.
                            throw new GambleRefusedException(SlotGambleRefusal.TooSoon);
                        }
                    }

                    await InsertStepAsync(context, id, next, won, credit, after, steered, ct).ConfigureAwait(false);
                    picked = new SlotGamblePicked(id, next, won, after, collected);
                    return won
                        ? collected
                            ? [new(escrow, -credit), new(main, after), new(house, credit - after)]
                            : [new(escrow, after - credit), new(house, credit - after)]
                        : (IEnumerable<Posting>)[new(escrow, -credit), new(house, credit)];
                },
                cancellationToken)
            .ConfigureAwait(false);

        return SlotGambleResult.Of(result.Status == PostingStatus.Applied
            ? picked ?? throw new InvalidOperationException("An applied pick left no row.")
            : await ReadPickAsync(id, next, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>The escrow into the wallet, on the condition the gamble still plays at the step that was read.</summary>
    private async Task<long?> CollectAsync(long playerId, SlotGamblePlaying playing, AccountId main, SlotGambleCollector by, CancellationToken cancellationToken)
    {
        var escrow = await ledger.EnsureAccountAsync(AccountKind.SlotGambleEscrow, playing.GambleId, cancellationToken).ConfigureAwait(false);
        // One key a step and a collector: what the work writes names who collected (the ledger's contract on an intent). A stop,
        // the next spin and the sweeper that read the same step race on the gamble's row: one condition holds, the others find it
        // ended and pay nothing; a collector asked again after an outcome not known asks under its own key and reads it back.
        var key = IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"sl:x2:collect:{playing.GambleId}:{playing.Step}:{(short)by}"));
        var intent = string.Create(
            CultureInfo.InvariantCulture, $"slot x2 collect {playing.GambleId}: player {playerId} step {playing.Step} credit {playing.Credit} by {(short)by}");
        var ended = false;
        PostingResult result;
        try
        {
            result = await ledger.PostWithinAsync(
                    key,
                    TransactionKind.Settle,
                    new LedgerReference(LedgerReferenceKind.SlotGamble, playing.GambleId),
                    intent,
                    async (context, ct) =>
                    {
                        ended = false;
                        await using var update = context.CreateCommand(
                            """
                            UPDATE game.slot_gamble SET status = 3, collected_by = $3, ended_at = clock_timestamp()
                             WHERE id = $1 AND status = 2 AND step = $2
                            """);
                        update.Parameters.Add(Bigint(playing.GambleId));
                        update.Parameters.Add(Smallint(checked((short)playing.Step)));
                        update.Parameters.Add(Smallint((short)by));
                        if (await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
                        {
                            // Picked, lost or collected by another command since it was read: nothing of this one to pay.
                            ended = true;
                            throw new GambleRefusedException(SlotGambleRefusal.TooSoon);
                        }

                        return [new(escrow, -playing.Credit), new(main, playing.Credit)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (GambleRefusedException) when (ended)
        {
            return null;
        }

        // Applied already: another command (or an earlier attempt of this one) collected it; this call paid nothing more.
        return result.Status == PostingStatus.Applied ? playing.Credit : null;
    }

    /// <summary>One pick, through the game's lever: struck by its X2 lose, the pick loses and says so; otherwise half the cards win.</summary>
    private async Task<(bool Won, bool Steered)> DrawAsync(LedgerTransactionContext context, short gameId, CancellationToken cancellationToken)
    {
        if (IdentityOptions.RegistrationClosed(configuration))
        {
            await using var lever = context.CreateCommand("SELECT l.gamble_lose_bp FROM game.slot_lever AS l WHERE l.game_id = $1");
            lever.Parameters.Add(Smallint(gameId));
            if (await lever.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is int bp && bp > 0 && random.NextBelow(PayRates.Scale) < bp)
            {
                return (false, true);
            }
        }

        return (Gamble.Wins(random), false);
    }

    private static async Task InsertStepAsync(LedgerTransactionContext context, long id, int step, bool won, long before, long after, bool steered, CancellationToken cancellationToken)
    {
        await using var insert = context.CreateCommand(
            "INSERT INTO game.slot_gamble_step (gamble_id, step, won, credit_before, credit_after, steered) VALUES ($1, $2, $3, $4, $5, $6)");
        insert.Parameters.Add(Bigint(id));
        insert.Parameters.Add(Smallint(checked((short)step)));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = won });
        insert.Parameters.Add(Bigint(before));
        insert.Parameters.Add(Bigint(after));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = steered });
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task RequireLiveLoginAsync(LedgerTransactionContext context, SlotGambleOrder order, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var login = context.CreateCommand(
            $"SELECT 1 FROM identity.login AS l JOIN identity.player AS p ON p.id = l.player_id WHERE l.id = $1 AND l.player_id = $2 AND {LoginStateSql.IsLive("$3", "$4")}");
        login.Parameters.Add(Bigint(order.LoginId));
        login.Parameters.Add(Bigint(order.PlayerId));
        login.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now });
        login.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now - LoginPolicy.IdleLimit });
        if (await login.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null)
        {
            throw new GambleRefusedException(SlotGambleRefusal.SessionEnded);
        }
    }

    /// <summary>A pick as it was written: what an applied key tells again.</summary>
    private async Task<SlotGamblePicked> ReadPickAsync(long id, int step, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT s.won, s.credit_after, g.status = 3 AND g.collected_by = 4 AND g.step = s.step
              FROM game.slot_gamble_step AS s
              JOIN game.slot_gamble AS g ON g.id = s.gamble_id
             WHERE s.gamble_id = $1 AND s.step = $2
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(id));
        command.Parameters.Add(Smallint(checked((short)step)));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"The pick {step} of gamble {id} is applied in the ledger and has no row.");
        }

        return new SlotGamblePicked(id, step, reader.GetBoolean(0), reader.GetInt64(1), reader.GetBoolean(2));
    }

    /// <summary>The gamble that plays, or else the player's latest spin of the game and the gamble made of it, if any.</summary>
    private async Task<GambleState> ReadStateAsync(long playerId, short gameId, CancellationToken cancellationToken)
    {
        await using (var playing = dataSource.CreateCommand(
            """
            SELECT g.id, g.credit, g.step, clock_timestamp() - g.last_step_at
              FROM game.slot_gamble AS g
             WHERE g.player_id = $1 AND g.game_id = $2 AND g.status = 2
            """,
            QuickStatement))
        {
            playing.Parameters.Add(Bigint(playerId));
            playing.Parameters.Add(Smallint(gameId));
            await using var reader = await playing.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return new GambleState(new PlayingState(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt16(2), reader.GetFieldValue<TimeSpan>(3)), null);
            }
        }

        await using var latest = dataSource.CreateCommand(
            """
            SELECT s.id, s.won + s.bonus_won + s.jackpot_won, s.jackpot_won > 0,
                   (SELECT clock_timestamp() - g.last_step_at FROM game.slot_gamble AS g WHERE g.spin_id = s.id),
                   clock_timestamp() - s.created_at
              FROM game.slot_spin AS s
             WHERE s.player_id = $1 AND s.game_id = $2
             ORDER BY s.id DESC
             LIMIT 1
            """,
            QuickStatement);
        latest.Parameters.Add(Bigint(playerId));
        latest.Parameters.Add(Smallint(gameId));
        await using var spin = await latest.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await spin.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new GambleState(null, new LatestSpin(spin.GetInt64(0), spin.GetInt64(1), spin.GetBoolean(2), spin.IsDBNull(3) ? null : spin.GetFieldValue<TimeSpan>(3), spin.GetFieldValue<TimeSpan>(4)))
            : new GambleState(null, null);
    }

    private async Task<AccountId> MainAsync(long playerId, CancellationToken cancellationToken)
    {
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [playerId], cancellationToken).ConfigureAwait(false);
        return mains.TryGetValue(playerId, out var main) ? main : throw new InvalidOperationException($"Player {playerId} has no main account.");
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    internal sealed record PlayingState(long Id, long Credit, int Step, TimeSpan SinceLastStep);

    /// <param name="Gambled">How long ago the gamble made of this spin last moved; null when none was.</param>
    /// <param name="Age">How long ago it was spun, by the database's clock.</param>
    internal sealed record LatestSpin(long Id, long Paid, bool Popped, TimeSpan? Gambled, TimeSpan Age);

    private sealed record GambleState(PlayingState? Playing, LatestSpin? Latest);

    private sealed class GambleRefusedException(SlotGambleRefusal refusal) : Exception($"The pick was refused: {refusal}.")
    {
        public SlotGambleRefusal Refusal { get; } = refusal;
    }
}
