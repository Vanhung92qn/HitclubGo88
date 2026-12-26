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

    /// <summary>
    /// The order was asked again after the ledger compaction (P7b) took its spin, row and key: played once already, never again
    /// (<see cref="LedgerTransactionContext.CompactionReachedAsync"/>).
    /// </summary>
    Compacted,
}

/// <summary>A spin taken and committed, as the wire tells it; read back the same when an earlier attempt committed it.</summary>
/// <param name="TotalBet">What the spin is a bet of: the stake on each line it played. A free spin's left no wallet (<see cref="Free"/>).</param>
/// <param name="Lines">The lines that paid; <see cref="LineWin.Jackpot"/> on the one that popped.</param>
/// <param name="Won">What the lines paid.</param>
/// <param name="JackpotWon">What the pool paid; zero without a pop.</param>
public sealed record SlotSpinTaken(long SpinId, short GameId, long Stake, long TotalBet, IReadOnlyList<short> Symbols, IReadOnlyList<LineWin> Lines, long Won, long JackpotWon)
{
    /// <summary>What the client shows: <c>mX</c>, the lines, the bonus round and the pool together.</summary>
    public long Paid => Won + BonusWon + JackpotWon;

    public bool Jackpot => JackpotWon > 0;

    /// <summary>A big slot's free spin: it spent one of the player's free spins at its stake, and its bet left no wallet.</summary>
    public bool Free { get; init; }

    /// <summary>The free spins its scatters awarded.</summary>
    public int FreeSpinsWon { get; init; }

    /// <summary>The free spins left at its game and stake once it was spun: 1302's <c>fss</c>.</summary>
    public int FreeSpinsLeft { get; init; }

    /// <summary>Its bonus round, drawn whole with it; null when it opened none.</summary>
    public PickBonusRound? Bonus { get; init; }

    /// <summary>What its bonus round paid.</summary>
    public long BonusWon { get; init; }

    /// <summary>The lines it played: the player's, or for a free spin the lines of the spin that awarded it. Empty: the order's.</summary>
    public IReadOnlyList<int> PlayedLines { get; init; } = [];

    /// <summary>What left the player's wallet: nothing for a free spin.</summary>
    public long Charged => Free ? 0 : TotalBet;
}

/// <summary>A player's free spins left at a stake of a big slot, and the lines they play: 1300's <c>fss</c>.</summary>
public sealed record SlotFreeSpinsLeft(long Stake, int Left, IReadOnlyList<int> Lines);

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
/// to recover afterwards, and asked again with the same order an applied spin is read back, never a second one — or, once the
/// ledger compaction took it, refused (<see cref="SlotSpinRefusal.Compacted"/>).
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

    /// <summary>The free spins a player has left at each stake of a game, by ascending stake: what 1300 tells the client (docs/HOP-DONG-SLOT-LON.md §3).</summary>
    public async Task<IReadOnlyList<SlotFreeSpinsLeft>> ReadFreeSpinsAsync(long playerId, short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT f.stake, f.remaining, f.lines FROM game.slot_free_spin AS f WHERE f.player_id = $1 AND f.game_id = $2 AND f.remaining > 0 ORDER BY f.stake",
            QuickStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        var left = new List<SlotFreeSpinsLeft>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            left.Add(new SlotFreeSpinsLeft(reader.GetInt64(0), reader.GetInt32(1), [.. reader.GetFieldValue<short[]>(2).Select(line => (int)line)]));
        }

        return left;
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
            // A version the bots do not spin refuses a bot's terms, whoever builds them.
            if (!IdentityOptions.RegistrationClosed(configuration) || !machine.JackpotBots)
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
                        var (postings, spin) = await TakeAsync(context, machine, order, pool, orderedBet: totalBet, now, main, house, jackpot, balances, ct).ConfigureAwait(false);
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
        long orderedBet,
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

        // A big slot's free spins at this stake, locked: a spin that finds one left spends it, on the lines of the spin that won
        // it, whatever lines the client names; it leaves no wallet, the house betting in its place (docs/THIET-KE-SLOT-LON.md Q7, Q8).
        // Two spins of one player never race here: the main account is locked first by both.
        var free = machine.HasFreeSpins ? await ReadFreeSpinsAsync(context, order, cancellationToken).ConfigureAwait(false) : null;
        var spendsOne = free is { Remaining: > 0 };

        // A free spin of a version with a chain of its own (Hải Tặc, docs/THIET-KE-SLOT-LON.md HT7-HT9) is drawn from the chain's state,
        // read under the same lock: its stuck reels and its multiplier.
        var chain = spendsOne ? machine.Chain : null;
        var state = chain is null ? ChainState.None : new ChainState(free!.StickyReels, free.Multiplier);
        IReadOnlyList<int> lines = spendsOne ? free!.Lines : order.Lines;
        var totalBet = spendsOne
            ? machine.TotalBet(order.Stake, lines) ?? throw new InvalidOperationException($"The free spins of player {order.PlayerId} at game {order.GameId} stake {order.Stake} name lines the game does not have.")
            : orderedBet;
        var charged = spendsOne ? 0 : totalBet;

        if (balances[main] < charged)
        {
            throw new SpinRefusedException(SlotSpinRefusal.InsufficientFunds);
        }

        // A bot never pops the jackpot (owner, 2026-11-05: "Không cho bot nổ luôn") and never keeps free spins (a big slot's, BS3):
        // it takes no order, and a draw that would pop or award free spins is drawn again. Its spins only feed the jackpot; the
        // auto-lose is the game's, a bot's spins too.
        SpinLevers levers;
        long? forceId = null;
        if (order.Bot is not null)
        {
            levers = new SpinLevers(null, await ReadAutoLoseAsync(context, order, cancellationToken).ConfigureAwait(false), NeverPops: true, NeverFreeSpins: true);
        }
        else if (chain is null && IdentityOptions.RegistrationClosed(configuration))
        {
            // A chain's free spin takes no lever (HT15): an order waits for the player's next paid spin, the auto-lose spares it.
            (levers, forceId) = await ReadLeversAsync(context, order, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            levers = SpinLevers.None;
        }

        ChosenSpin chosen;
        SpinOutcome outcome;
        var after = ChainState.None;
        if (chain is not null)
        {
            var symbols = chain.DrawFree(random, state);
            chosen = new ChosenSpin(symbols, OutcomeSource.Drawn);
            outcome = chain.EvaluateFree(symbols, order.Stake, lines, state.Multiplier);
            after = chain.After(state, symbols);
            if (outcome.FreeSpins > 0 || outcome.Jackpot || outcome.OpensBonus)
            {
                // A chain plays exactly the spins it was awarded; were one of its spins ever to award more, nothing is written (CLAUDE.md rule 16).
                throw new InvalidOperationException($"A free spin {order.SpinId} of game {order.GameId}'s chain would award more than its pay.");
            }
        }
        else
        {
            chosen = SpinChooser.Choose(machine, random, order.Stake, lines, levers, spendsOne);
            outcome = machine.Evaluate(chosen.Symbols, order.Stake, lines);
        }
        if (order.Bot is not null && (outcome.Jackpot || outcome.FreeSpins > 0 || spendsOne))
        {
            // The chooser never gives a bot a pop nor free spins, and a bot keeps none to spend; were it ever to, nothing is written
            // (CLAUDE.md rule 16).
            throw new InvalidOperationException($"A bot's spin {order.SpinId} of game {order.GameId} would pop the jackpot, award free spins or spend one.");
        }

        // A big slot's bonus round, drawn whole with the spin: the client sends nothing while the player opens it (Q9).
        PickBonusRound? round = null;
        long bonusWon = 0;
        if (outcome.OpensBonus)
        {
            var bonus = machine.Bonus ?? throw new InvalidOperationException($"Game {machine.GameId} opened a bonus round it does not have.");
            round = bonus.Draw(random, outcome.BonusSymbols);
            bonusWon = bonus.Pays(round, order.Stake, lines.Count);
        }

        // The pool holds its seed at the least, its first spin included: what a player is shown is what a pop pays. A
        // pop pays all of it, this spin's contribution with it, and the house brings it back to its seed in the same breath.
        // A free spin contributes too: the house bet in the player's place, so every spin moves money (Q8).
        var contribution = order.Bot?.Contribution ?? totalBet * pool.ContributionBp / PayRates.Scale;
        var inPool = balances[jackpot];
        var topUp = Math.Max(0, pool.Seed - inPool);

        // A line that takes the jackpot in place of its pay when the jackpot pays more (Thần Tài WildPops' five Wilds, docs/cong/SO-LUAT-NHOM-A.md
        // §22) is settled here, against what a pop pays now: the pool as this transaction locked it (CLAUDE.md rule 11), its seed at the least,
        // this spin's contribution with it. A bot never takes the jackpot (owner, 2026-11-05): its line keeps its pay.
        if (order.Bot is null)
        {
            outcome = outcome.AgainstPool(checked(inPool + topUp + contribution));
        }

        var jackpotWon = outcome.Jackpot ? inPool + topUp + contribution : 0;
        if (outcome.Jackpot)
        {
            topUp += pool.Seed;
        }

        var paid = outcome.Won + bonusWon + jackpotWon;
        Posting[] postings =
        [
            new(main, checked(paid - charged)),
            new(jackpot, checked(contribution + topUp - jackpotWon)),
            new(house, checked(charged - contribution - outcome.Won - bonusWon - topUp)),
        ];

        // What is left at this stake once the spin is spun: 1302's fss.
        var left = checked((free?.Remaining ?? 0) - (spendsOne ? 1 : 0) + outcome.FreeSpins);

        // The chain the player keeps at this stake: a chain's free spin carries its stuck reels on; a paid spin of a version with a chain
        // opens one clean, at the multiplier its Free symbols awarded (HT6, HT8); free spins at zero keep none (ck_slot_free_spin_chain).
        var kept = left == 0 ? ChainState.None
            : chain is not null ? after
            : machine.Chain is not null && outcome.FreeSpins > 0 ? ChainState.Opened(outcome.FreeSpinMultiplier)
            : ChainState.None;
        await using (var insert = context.CreateCommand(
            """
            INSERT INTO game.slot_spin (id, request_id, game_id, player_id, login_id, pool_id, stake, lines, total_bet, symbols,
                                        paid_lines, contribution, top_up, won, jackpot_won, outcome_from,
                                        free_spin, free_spins_won, free_spins_left, bonus_multiplier, bonus_items, bonus_won, free_spins_from,
                                        sticky_reels, multiplier)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17, $18, $19, $20, $21, $22, $23, $24, $25)
            """))
        {
            insert.Parameters.Add(Bigint(order.SpinId));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = order.RequestId });
            insert.Parameters.Add(Smallint(order.GameId));
            insert.Parameters.Add(Bigint(order.PlayerId));
            insert.Parameters.Add(Bigint(order.LoginId));
            insert.Parameters.Add(Bigint(pool.Id));
            insert.Parameters.Add(Bigint(order.Stake));
            insert.Parameters.Add(Smallints(lines.Select(line => (short)line)));
            insert.Parameters.Add(Bigint(totalBet));
            insert.Parameters.Add(Smallints(chosen.Symbols));
            insert.Parameters.Add(Smallints(outcome.Lines.Select(line => (short)line.Line)));
            insert.Parameters.Add(Bigint(contribution));
            insert.Parameters.Add(Bigint(topUp));
            insert.Parameters.Add(Bigint(outcome.Won));
            insert.Parameters.Add(Bigint(jackpotWon));
            insert.Parameters.Add(Smallint((short)chosen.Source));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = spendsOne });
            insert.Parameters.Add(Smallint(checked((short)outcome.FreeSpins)));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = left });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = round is null ? DBNull.Value : checked((short)round.Multiplier) });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = round is null ? DBNull.Value : round.Items.ToArray() });
            insert.Parameters.Add(Bigint(bonusWon));
            // The spin whose free spins this one found, read under its lock: the reconciliation's link in the chain.
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = free is null ? DBNull.Value : free.LastSpinId });
            // A chain's free spin: the reels stuck once it was spun, and the multiplier it was paid at. Any other spin: none, and 1.
            insert.Parameters.Add(Smallint(checked((short)after.StickyReels)));
            insert.Parameters.Add(Smallint(checked((short)state.Multiplier)));
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // The spin's id was drawn before the transaction: one the compaction reached is this order asked again after its spin, row
        // and key were compacted — its key was free and its row's keys gone, so only this says it was spun already.
        if (await context.CompactionReachedAsync(new LedgerReference(LedgerReferenceKind.SlotSpin, order.SpinId), cancellationToken).ConfigureAwait(false))
        {
            throw new SpinRefusedException(SlotSpinRefusal.Compacted);
        }

        if (machine.HasFreeSpins && (spendsOne || outcome.FreeSpins > 0))
        {
            await KeepFreeSpinsAsync(context, order, free, left, lines, kept, cancellationToken).ConfigureAwait(false);
        }

        if (forceId is { } force)
        {
            await ConsumeForceAsync(context, force, order.SpinId, cancellationToken).ConfigureAwait(false);
        }

        return (postings, new SlotSpinTaken(order.SpinId, order.GameId, order.Stake, totalBet, chosen.Symbols, outcome.Lines, outcome.Won, jackpotWon)
        {
            Free = spendsOne,
            FreeSpinsWon = outcome.FreeSpins,
            FreeSpinsLeft = left,
            Bonus = round,
            BonusWon = bonusWon,
            PlayedLines = lines,
        });
    }

    /// <summary>The player's free spins at the order's game and stake, locked for this spin; null when none were ever awarded there.</summary>
    private static async Task<FreeSpinsRow?> ReadFreeSpinsAsync(LedgerTransactionContext context, SlotSpinOrder order, CancellationToken cancellationToken)
    {
        await using var read = context.CreateCommand(
            "SELECT f.remaining, f.lines, f.last_spin_id, f.sticky_reels, f.multiplier FROM game.slot_free_spin AS f WHERE f.player_id = $1 AND f.game_id = $2 AND f.stake = $3 FOR UPDATE");
        read.Parameters.Add(Bigint(order.PlayerId));
        read.Parameters.Add(Smallint(order.GameId));
        read.Parameters.Add(Bigint(order.Stake));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new FreeSpinsRow(reader.GetInt32(0), [.. reader.GetFieldValue<short[]>(1).Select(line => (int)line)], reader.GetInt64(2), reader.GetInt16(3), reader.GetInt16(4))
            : null;
    }

    /// <summary>
    /// The free spins left once this spin is spun, on the condition they are still what the spin read (CLAUDE.md rule 18): one
    /// spent, the ones won added. Awarded on a paid spin when none were left, they take the lines of that spin. Their chain goes with
    /// them (<paramref name="kept"/>): the reels it stuck and its multiplier.
    /// </summary>
    private static async Task KeepFreeSpinsAsync(LedgerTransactionContext context, SlotSpinOrder order, FreeSpinsRow? free, int left, IReadOnlyList<int> lines, ChainState kept, CancellationToken cancellationToken)
    {
        await using var keep = context.CreateCommand(
            free is null
                ? "INSERT INTO game.slot_free_spin (player_id, game_id, stake, remaining, lines, last_spin_id, sticky_reels, multiplier) VALUES ($1, $2, $3, $4, $5, $6, $7, $8)"
                : """
                  UPDATE game.slot_free_spin
                     SET remaining = $4, lines = $5, last_spin_id = $6, sticky_reels = $7, multiplier = $8, changed_at = clock_timestamp()
                   WHERE player_id = $1 AND game_id = $2 AND stake = $3 AND remaining = $9 AND sticky_reels = $10 AND multiplier = $11
                  """);
        keep.Parameters.Add(Bigint(order.PlayerId));
        keep.Parameters.Add(Smallint(order.GameId));
        keep.Parameters.Add(Bigint(order.Stake));
        keep.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = left });
        keep.Parameters.Add(Smallints((free is { Remaining: > 0 } ? free.Lines : lines).Select(line => (short)line)));
        keep.Parameters.Add(Bigint(order.SpinId));
        keep.Parameters.Add(Smallint(checked((short)kept.StickyReels)));
        keep.Parameters.Add(Smallint(checked((short)kept.Multiplier)));
        if (free is not null)
        {
            keep.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = free.Remaining });
            keep.Parameters.Add(Smallint(checked((short)free.StickyReels)));
            keep.Parameters.Add(Smallint(checked((short)free.Multiplier)));
        }

        if (await keep.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"The free spins of player {order.PlayerId} at game {order.GameId} stake {order.Stake} were locked for this spin and changed.");
        }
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
            """
            SELECT s.id, s.stake, s.lines, s.total_bet, s.symbols, s.won, s.jackpot_won,
                   s.free_spin, s.free_spins_won, s.free_spins_left, s.bonus_multiplier, s.bonus_items, s.bonus_won, s.multiplier
              FROM game.slot_spin AS s
             WHERE s.request_id = $1
            """,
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
        var round = reader.IsDBNull(10) ? null : new PickBonusRound(reader.GetInt16(10), reader.GetFieldValue<short[]>(11));
        // Read again as the spin settled: a line that took the jackpot in place of its pay did so for the jackpot it was paid.
        var paidLines = reader.GetBoolean(7) && machine.Chain is { } chain
            ? chain.EvaluateFree(symbols, stake, lines, reader.GetInt16(13)).Lines
            : machine.Evaluate(symbols, stake, lines).AgainstPool(reader.GetInt64(6)).Lines;
        return new SlotSpinTaken(
            reader.GetInt64(0), machine.GameId, stake, reader.GetInt64(3), symbols, paidLines, reader.GetInt64(5), reader.GetInt64(6))
        {
            Free = reader.GetBoolean(7),
            FreeSpinsWon = reader.GetInt16(8),
            FreeSpinsLeft = reader.GetInt32(9),
            Bonus = round,
            BonusWon = reader.GetInt64(12),
            PlayedLines = lines,
        };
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

    /// <summary>A player's free spins at a game and stake, as the spin's transaction locked them.</summary>
    /// <param name="LastSpinId">The spin that last changed them: what this spin's row names as the one before it.</param>
    /// <param name="StickyReels">The reels their chain has stuck (Hải Tặc); 0 for every other version.</param>
    /// <param name="Multiplier">What their chain multiplies its pay by (Hải Tặc); 1 for every other version.</param>
    private sealed record FreeSpinsRow(int Remaining, IReadOnlyList<int> Lines, long LastSpinId, int StickyReels, int Multiplier);

    private sealed class SpinRefusedException(SlotSpinRefusal refusal) : Exception($"The spin was refused: {refusal}.")
    {
        public SlotSpinRefusal Refusal { get; } = refusal;
    }
}
