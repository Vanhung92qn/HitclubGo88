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

/// <summary>A spin as a command asks it. <paramref name="SpinId"/> and <paramref name="RequestId"/> are taken once, and kept for every attempt of that command.</summary>
/// <param name="Bot">A bot's spin only (docs/THIET-KE-MINI-SLOT.md §12): what it puts in the jackpot; null for a player's. A bot's spin never pops.</param>
public sealed record SlotSpinOrder(long SpinId, Guid RequestId, short GameId, long PlayerId, long LoginId, long Stake, IReadOnlyList<int> Lines, SlotBotTerms? Bot = null);

/// <summary>
/// The terms of a bot's spin (docs/THIET-KE-MINI-SLOT.md §12): the jackpot grows as the owner set it, not by a player's 1%, and
/// now and then a bot pops it as a player would. Taken out of the bet the house keeps; the bot's own bet and pay are a player's.
/// </summary>
/// <param name="Contribution">What the spin puts in the jackpot in place of the pool's rate: 1 to the whole bet.</param>
public sealed record SlotBotTerms(long Contribution);

/// <summary>Why a spin was refused. Nothing was written.</summary>
public enum SlotSpinRefusal
{
    InvalidBet = 1,
    GameClosed,
    SessionEnded,
    InsufficientFunds,

    /// <summary>A bot's terms on a spin that may not have them: a player who is no bot, or public sign-up open (the lab gate).</summary>
    NotAllowed,
}

/// <summary>A spin taken and committed, as the wire tells it; read back the same when an earlier attempt committed it.</summary>
/// <param name="Lines">The lines that paid; <see cref="LineWin.Jackpot"/> on the one that popped.</param>
/// <param name="Won">What the lines paid.</param>
/// <param name="JackpotWon">What the pool paid; zero without a pop.</param>
public sealed record SlotSpinTaken(long SpinId, short GameId, long Stake, long TotalBet, IReadOnlyList<short> Symbols, IReadOnlyList<LineWin> Lines, long Won, long JackpotWon)
{
    /// <summary>What the client shows: <c>mX</c>.</summary>
    public long Paid => Won + JackpotWon;

    public bool Jackpot => JackpotWon > 0;
}

/// <summary>A spin's fate: taken, or refused with nothing written.</summary>
public sealed record SlotSpinResult(SlotSpinTaken? Taken, SlotSpinRefusal? Refusal)
{
    public static SlotSpinResult Of(SlotSpinTaken taken) => new(taken, null);

    public static SlotSpinResult Refused(SlotSpinRefusal refusal) => new(null, refusal);
}

/// <summary>
/// One spin of a mini slot as ONE ledger transaction (docs/THIET-KE-MINI-SLOT.md §5): the player's main account, the house's
/// capital and the jackpot of the game and stake are locked; the login must live, the game be open and the balance, read under
/// the lock, cover the bet; the levers are read and the symbols chosen; the stake, the contribution, the lines' pay, the pool's
/// pay and its top-up are one set of postings, with the spin's row beside them. Whole or not at all: there is nothing
/// to recover afterwards, and asked again with the same order an applied spin is read back, never a second one.
/// </summary>
/// <remarks>Levers apply only while public sign-up is closed, the lab gate of every game: otherwise an order stays waiting and a spin is the game's own.</remarks>
public sealed class SlotSpinStore(NpgsqlDataSource dataSource, PostgresLedger ledger, TimeProvider time, IRandomSource random, IConfiguration configuration)
{
    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(3);

    // identity.player_kind 2: a bot (V003), the only kind a bot's terms are for.
    private const short BotKind = 2;

    /// <summary>The id of the next spin: the ledger reference's, stated before the transaction. One a command, whatever its attempts.</summary>
    public async Task<long> NextSpinIdAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT nextval('game.slot_spin_id_seq')", QuickStatement);
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <remarks>Throws as <see cref="PostgresLedger.PostWithinLockedAsync"/> does: on an outcome not known, ask again with the SAME order.</remarks>
    public async Task<SlotSpinResult> SpinAsync(SlotSpinOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(order.Lines);
        if (SlotMachines.Of(order.GameId) is not { } machine || machine.TotalBet(order.Stake, order.Lines) is not { } totalBet)
        {
            return SlotSpinResult.Refused(SlotSpinRefusal.InvalidBet);
        }

        if (order.Bot is { } bot)
        {
            if (!IdentityOptions.RegistrationClosed(configuration))
            {
                return SlotSpinResult.Refused(SlotSpinRefusal.NotAllowed);
            }

            if (bot.Contribution < 1 || bot.Contribution > totalBet)
            {
                return SlotSpinResult.Refused(SlotSpinRefusal.InvalidBet);
            }
        }

        if (await ReadPoolAsync(order.GameId, order.Stake, cancellationToken).ConfigureAwait(false) is not { } pool)
        {
            return SlotSpinResult.Refused(SlotSpinRefusal.InvalidBet);
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [order.PlayerId], cancellationToken).ConfigureAwait(false);
        if (!mains.TryGetValue(order.PlayerId, out var main))
        {
            throw new InvalidOperationException($"Player {order.PlayerId} has no main account.");
        }

        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var jackpot = await ledger.EnsureAccountAsync(AccountKind.SlotJackpot, pool.Id, cancellationToken).ConfigureAwait(false);
        var key = IdempotencyKey.From($"sl:spin:{order.RequestId.ToString("N", CultureInfo.InvariantCulture)}");
        var now = time.GetUtcNow();
        SlotSpinTaken? taken = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Settle,
                    new LedgerReference(LedgerReferenceKind.SlotSpin, order.SpinId),
                    Intent(order),
                    [main, house, jackpot],
                    async (context, balances, ct) =>
                    {
                        // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                        taken = null;
                        var (postings, spin) = await TakeAsync(context, machine, order, pool, totalBet, now, main, house, jackpot, balances, ct).ConfigureAwait(false);
                        taken = spin;
                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (result.Status == PostingStatus.Applied)
            {
                return SlotSpinResult.Of(taken ?? throw new InvalidOperationException("An applied spin left no row."));
            }

            return SlotSpinResult.Of(
                await ReadTakenAsync(machine, order.RequestId, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"The spin {order.RequestId} is applied in the ledger and has no row."));
        }
        catch (SpinRefusedException refused)
        {
            return SlotSpinResult.Refused(refused.Refusal);
        }
        catch (PostgresException closed) when (closed.ConstraintName == "slot_spin_while_open")
        {
            // Closed between the transaction's look at the switch and its row: rolled back whole, like any refusal.
            return SlotSpinResult.Refused(SlotSpinRefusal.GameClosed);
        }
    }

    private async Task<(IEnumerable<Posting> Postings, SlotSpinTaken Taken)> TakeAsync(
        LedgerTransactionContext context,
        ISlotMachine machine,
        SlotSpinOrder order,
        PoolRow pool,
        long totalBet,
        DateTimeOffset now,
        AccountId main,
        AccountId house,
        AccountId jackpot,
        IReadOnlyDictionary<AccountId, long> balances,
        CancellationToken cancellationToken)
    {
        // The player's kind with its live login: null when the login is not live.
        await using (var login = context.CreateCommand(
            $"""
            SELECT p.kind
              FROM identity.login AS l
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE l.id = $1 AND l.player_id = $2 AND {LoginStateSql.IsLive("$3", "$4")}
            """))
        {
            login.Parameters.Add(Bigint(order.LoginId));
            login.Parameters.Add(Bigint(order.PlayerId));
            login.Parameters.Add(Timestamp(now));
            login.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
            if (await login.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not short kind)
            {
                throw new SpinRefusedException(SlotSpinRefusal.SessionEnded);
            }

            // A bot's terms grow and pop the jackpot: no player who is not a bot gets them, whoever builds the order.
            if (order.Bot is not null && kind != BotKind)
            {
                throw new SpinRefusedException(SlotSpinRefusal.NotAllowed);
            }
        }

        await using (var open = context.CreateCommand($"SELECT {GameSwitchStore.IsOpen("$1")}"))
        {
            open.Parameters.Add(Smallint(order.GameId));
            if (await open.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                throw new SpinRefusedException(SlotSpinRefusal.GameClosed);
            }
        }

        if (balances[main] < totalBet)
        {
            throw new SpinRefusedException(SlotSpinRefusal.InsufficientFunds);
        }

        // A bot never pops the jackpot (owner, 2026-11-05: "Không cho bot nổ luôn"): it takes no order, and a draw that would pop
        // is drawn again. Its spins only feed the jackpot; the auto-lose is the game's, a bot's spins too.
        SpinLevers levers;
        long? forceId = null;
        if (order.Bot is not null)
        {
            levers = new SpinLevers(null, await ReadAutoLoseAsync(context, order, cancellationToken).ConfigureAwait(false), NeverPops: true);
        }
        else if (IdentityOptions.RegistrationClosed(configuration))
        {
            (levers, forceId) = await ReadLeversAsync(context, order, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            levers = SpinLevers.None;
        }

        var chosen = SpinChooser.Choose(machine, random, order.Stake, order.Lines, levers);
        var outcome = machine.Evaluate(chosen.Symbols, order.Stake, order.Lines);
        if (order.Bot is not null && outcome.Jackpot)
        {
            // The chooser never gives a bot a pop; were it ever to, nothing is written (CLAUDE.md rule 16).
            throw new InvalidOperationException($"A bot's spin {order.SpinId} of game {order.GameId} would pop the jackpot.");
        }

        // The pool holds its seed at the least, its first spin included: what a player is shown is what a pop pays. A
        // pop pays all of it, this spin's contribution with it, and the house brings it back to its seed in the same breath.
        var contribution = order.Bot?.Contribution ?? totalBet * pool.ContributionBp / PayRates.Scale;
        var inPool = balances[jackpot];
        var topUp = Math.Max(0, pool.Seed - inPool);
        var jackpotWon = outcome.Jackpot ? inPool + topUp + contribution : 0;
        if (outcome.Jackpot)
        {
            topUp += pool.Seed;
        }

        var paid = outcome.Won + jackpotWon;
        Posting[] postings =
        [
            new(main, checked(paid - totalBet)),
            new(jackpot, checked(contribution + topUp - jackpotWon)),
            new(house, checked(totalBet - contribution - outcome.Won - topUp)),
        ];

        await using (var insert = context.CreateCommand(
            """
            INSERT INTO game.slot_spin (id, request_id, game_id, player_id, login_id, pool_id, stake, lines, total_bet, symbols,
                                        paid_lines, contribution, top_up, won, jackpot_won, outcome_from)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16)
            """))
        {
            insert.Parameters.Add(Bigint(order.SpinId));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = order.RequestId });
            insert.Parameters.Add(Smallint(order.GameId));
            insert.Parameters.Add(Bigint(order.PlayerId));
            insert.Parameters.Add(Bigint(order.LoginId));
            insert.Parameters.Add(Bigint(pool.Id));
            insert.Parameters.Add(Bigint(order.Stake));
            insert.Parameters.Add(Smallints(order.Lines.Select(line => (short)line)));
            insert.Parameters.Add(Bigint(totalBet));
            insert.Parameters.Add(Smallints(chosen.Symbols));
            insert.Parameters.Add(Smallints(outcome.Lines.Select(line => (short)line.Line)));
            insert.Parameters.Add(Bigint(contribution));
            insert.Parameters.Add(Bigint(topUp));
            insert.Parameters.Add(Bigint(outcome.Won));
            insert.Parameters.Add(Bigint(jackpotWon));
            insert.Parameters.Add(Smallint((short)chosen.Source));
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (forceId is { } force)
        {
            await ConsumeForceAsync(context, force, order.SpinId, cancellationToken).ConfigureAwait(false);
        }

        return (postings, new SlotSpinTaken(order.SpinId, order.GameId, order.Stake, totalBet, chosen.Symbols, outcome.Lines, outcome.Won, jackpotWon));
    }

    /// <summary>The game's auto-lose, in parts of ten thousand of its spins; 0 for none.</summary>
    private static async Task<int> ReadAutoLoseAsync(LedgerTransactionContext context, SlotSpinOrder order, CancellationToken cancellationToken)
    {
        await using var lever = context.CreateCommand("SELECT l.auto_lose_bp FROM game.slot_lever AS l WHERE l.game_id = $1");
        lever.Parameters.Add(Smallint(order.GameId));
        return await lever.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is int bp ? bp : 0;
    }

    /// <summary>The game's auto-lose and the order waiting for this player, locked: another spin of theirs waits to see it consumed.</summary>
    private static async Task<(SpinLevers Levers, long? ForceId)> ReadLeversAsync(LedgerTransactionContext context, SlotSpinOrder order, CancellationToken cancellationToken)
    {
        var autoLoseBp = await ReadAutoLoseAsync(context, order, cancellationToken).ConfigureAwait(false);
        await using var force = context.CreateCommand(
            """
            SELECT f.id, f.symbols
              FROM game.slot_force AS f
             WHERE f.game_id = $1 AND f.player_id = $2 AND f.status = 1
               FOR UPDATE
            """);
        force.Parameters.Add(Smallint(order.GameId));
        force.Parameters.Add(Bigint(order.PlayerId));
        await using var reader = await force.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return (new SpinLevers(null, autoLoseBp), null);
        }

        var symbols = reader.IsDBNull(1) ? null : reader.GetFieldValue<short[]>(1);
        return (new SpinLevers(new SpinForce(symbols), autoLoseBp), reader.GetInt64(0));
    }

    /// <summary>Waiting to applied, on the condition it still waits (CLAUDE.md rule 18): an order is one spin's, never two.</summary>
    private static async Task ConsumeForceAsync(LedgerTransactionContext context, long forceId, long spinId, CancellationToken cancellationToken)
    {
        await using var consume = context.CreateCommand(
            "UPDATE game.slot_force SET status = 2, applied_spin_id = $2, applied_at = clock_timestamp() WHERE id = $1 AND status = 1");
        consume.Parameters.Add(Bigint(forceId));
        consume.Parameters.Add(Bigint(spinId));
        if (await consume.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"The order {forceId} was locked for this spin and no longer waits.");
        }
    }

    /// <summary>The spin a request applied; null when none was.</summary>
    private async Task<SlotSpinTaken?> ReadTakenAsync(ISlotMachine machine, Guid requestId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT s.id, s.stake, s.lines, s.total_bet, s.symbols, s.won, s.jackpot_won FROM game.slot_spin AS s WHERE s.request_id = $1",
            QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = requestId });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var stake = reader.GetInt64(1);
        int[] lines = [.. reader.GetFieldValue<short[]>(2).Select(line => (int)line)];
        var symbols = reader.GetFieldValue<short[]>(4);
        return new SlotSpinTaken(
            reader.GetInt64(0), machine.GameId, stake, reader.GetInt64(3), symbols, machine.Evaluate(symbols, stake, lines).Lines, reader.GetInt64(5), reader.GetInt64(6));
    }

    private async Task<PoolRow?> ReadPoolAsync(short gameId, long stake, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT p.id, p.seed, p.contribution_bp FROM game.slot_pool AS p WHERE p.game_id = $1 AND p.stake = $2",
            QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(stake));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new PoolRow(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt32(2))
            : null;
    }

    /// <summary>Every value the request states, and none the spin decides: a transaction that runs again may draw again.</summary>
    // A player's order reads as it always has, so a spin asked again finds its own intent; a bot's adds its terms, so the same
    // request with other terms is a conflict, never the first one's spin read back (CLAUDE.md rule 3).
    private static string Intent(SlotSpinOrder order)
    {
        var spin = string.Create(
            CultureInfo.InvariantCulture,
            $"slot spin {order.RequestId:N}: game {order.GameId} player {order.PlayerId} login {order.LoginId} stake {order.Stake} lines {string.Join(',', order.Lines.Order())}");
        return order.Bot is { } bot
            ? spin + string.Create(CultureInfo.InvariantCulture, $" bot contribution {bot.Contribution}")
            : spin;
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Smallints(IEnumerable<short> values) => new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = values.ToArray() };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private sealed record PoolRow(long Id, long Seed, int ContributionBp);

    private sealed class SpinRefusedException(SlotSpinRefusal refusal) : Exception($"The spin was refused: {refusal}.")
    {
        public SlotSpinRefusal Refusal { get; } = refusal;
    }
}
