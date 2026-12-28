using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Games.Slots;
using Games.Slots.Cc30;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Slots.Cc30;

/// <summary>
/// The play sessions of the cc30 slot family (docs/THIET-KE-SLOT-CC30.md §5), every version alike: the version's rules decide a
/// step (<see cref="ICc30Slot"/>), this store makes it one database transaction.
/// <list type="bullet">
/// <item>The paid spin (<c>ng</c>) is ONE ledger transaction (reference kind 25, the session's id): the player's main account,
/// the house's capital and the bet level's pools are locked; the login must live, the game be open, no session of the
/// game wait for the player, and the balance, read under the lock, cover the bet; the levers are read; the bet, the pools'
/// shares, the house bringing each pool to its seed, the spin's win and a pop are one set of postings, with the session's
/// row and its first step beside them.</item>
/// <item>A later step is decided on the session as read, then written only where the session still stands (its version,
/// CLAUDE.md rule 18): one ledger transaction when it moves money, a plain one when it does not (the ledger takes no
/// transaction without money).</item>
/// <item>A command is its client's <c>cId</c>: one step per command of a player (a unique key), so a command sent again,
/// or a <c>glt</c>, is answered from the step it made — never played twice.</item>
/// </list>
/// Success is told only once committed (rule 19). An outcome not known is asked again with the SAME key (rule 10), and
/// otherwise left to the step's row: the next look at the command id says whether it applied.
/// </summary>
/// <remarks>Levers apply only while public sign-up is closed, the lab gate of every game: otherwise an order stays waiting and a spin is the game's own.</remarks>
public sealed partial class Cc30SlotSessionStore(
    NpgsqlDataSource dataSource,
    PostgresLedger ledger,
    TimeProvider time,
    BusinessCalendar calendar,
    IRandomSource random,
    IConfiguration configuration,
    ILogger<Cc30SlotSessionStore> logger)
{
    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(3);

    /// <summary>Tries of one request on an outcome not known (the ledger's "retry with the SAME key").</summary>
    private const int UnknownOutcomeAttempts = 3;

    private static readonly TimeSpan UnknownOutcomePause = TimeSpan.FromMilliseconds(200);

    /// <summary>Tries of a later step that lost the session's next version to another command, reading the session again each time.</summary>
    private const int StepAttempts = 3;

    /// <summary>
    /// Tries of a paid spin between its two ways to be written (<see cref="SpinThroughLedgerAsync"/>, <see cref="SpinWithoutMoneyAsync"/>):
    /// two for a spin that moves nothing, more only when what it was drawn under changed between them.
    /// </summary>
    private const int SpinAttempts = 4;

    private const short Open = 1;
    private const short Finished = 2;

    /// <summary>The longest command id the steps keep (ck_cc30_slot_step_command_id).</summary>
    private const int MostCommandId = 128;

    /// <summary>The id of the next session: the ledger reference's, stated before the transaction. One a command, whatever its attempts.</summary>
    public async Task<long> NextSessionIdAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT nextval('game.cc30_slot_session_id_seq')", QuickStatement);
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// The paid spin that opens a session (<c>ng</c>): one ledger transaction — or, for a spin that pays back exactly its bet in a
    /// version that feeds no pool, none at all: nothing moves, and the ledger takes no transaction of nothing (docs/THIET-KE-SLOT-CC30.md
    /// §5.1). Which it is, only the draw says, and the draw is made inside the transaction: the ledger's way rolls back and hands the
    /// spin over as it was drawn. 🔴 Never drawn again: that would quietly throw away every spin that pays exactly its bet, and the
    /// version would no longer pay what its rules were measured at.
    /// </summary>
    /// <remarks>Throws as <see cref="PostgresLedger.PostWithinLockedAsync"/> does once its retries are spent: ask again with the SAME order.</remarks>
    public async Task<Cc30SlotResult> SpinAsync(Cc30SpinOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (Cc30Slots.Of(order.GameId) is not { } slot || slot.Bets.Of(order.BetId) is not { } bet || !IsCommandId(order.CommandId))
        {
            return Cc30SlotResult.Refused(Cc30SlotRefusal.InvalidBet);
        }

        // A command sent again is answered from its step.
        if (await FindAsync(order.PlayerId, order.CommandId, cancellationToken).ConfigureAwait(false) is { } answered)
        {
            return Answered(answered, order.GameId, PlayCommand.NormalSpin);
        }

        var pools = await ReadPoolsAsync(slot, bet, cancellationToken).ConfigureAwait(false);
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [order.PlayerId], cancellationToken).ConfigureAwait(false);
        if (!mains.TryGetValue(order.PlayerId, out var main))
        {
            throw new InvalidOperationException($"Player {order.PlayerId} has no main account.");
        }

        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var accounts = new List<AccountId> { main, house };
        foreach (var pool in pools)
        {
            accounts.Add(pool.Account = await ledger.EnsureAccountAsync(AccountKind.Cc30SlotJackpot, pool.Id, cancellationToken).ConfigureAwait(false));
        }

        var now = time.GetUtcNow();
        var paid = new PaidSpin(slot, bet, order, pools, main, house, accounts, now, calendar.BusinessDayOf(now));
        try
        {
            DrawnSpin? drawn = null;
            var throughLedger = true;
            for (var attempt = 0; attempt < SpinAttempts; attempt++)
            {
                try
                {
                    return throughLedger
                        ? await SpinThroughLedgerAsync(paid, drawn, cancellationToken).ConfigureAwait(false)
                        : await SpinWithoutMoneyAsync(paid, drawn, cancellationToken).ConfigureAwait(false);
                }
                catch (OtherWayException other)
                {
                    drawn = other.Drawn;
                    throughLedger = !throughLedger;
                }
            }

            throw new InvalidOperationException($"The paid spin of session {order.SessionId} kept changing hands between the two ways to write it.");
        }
        catch (RefusedException refused)
        {
            return Cc30SlotResult.Refused(refused.Refusal);
        }
        catch (Exception taken) when (taken is PlayedException || (taken is PostgresException { ConstraintName: "uq_cc30_slot_step_command" }))
        {
            // Another attempt of this very command, under another session id, committed first: its step answers.
            return await FindAsync(order.PlayerId, order.CommandId, cancellationToken).ConfigureAwait(false) is { } first
                ? Answered(first, order.GameId, PlayCommand.NormalSpin)
                : throw new InvalidOperationException($"The command {order.CommandId} of player {order.PlayerId} is taken and has no step.", taken);
        }
        catch (PostgresException opened) when (opened.ConstraintName == "uq_cc30_slot_session_open")
        {
            // Another paid spin of the player opened a session between this one's look and its row: rolled back whole — answered
            // from its step if it was this very command's.
            return await FindAsync(order.PlayerId, order.CommandId, cancellationToken).ConfigureAwait(false) is { } first
                ? Answered(first, order.GameId, PlayCommand.NormalSpin)
                : Cc30SlotResult.Refused(Cc30SlotRefusal.SessionOpen);
        }
        catch (PostgresException closed) when (closed.ConstraintName == "trg_cc30_slot_session_opened")
        {
            // Closed between the transaction's look at the switch and its row: rolled back whole, like any refusal.
            return Cc30SlotResult.Refused(Cc30SlotRefusal.GameClosed);
        }
    }

    /// <summary>A paid spin that moves money: one ledger transaction, under the session's own key.</summary>
    private async Task<Cc30SlotResult> SpinThroughLedgerAsync(PaidSpin paid, DrawnSpin? drawn, CancellationToken cancellationToken)
    {
        var order = paid.Order;
        var key = IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"cc30slot:{order.SessionId}:1"));
        Cc30SlotPlayed? played = null;
        var result = await WithSameKeyAsync(
                ct => ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Settle,
                    new LedgerReference(LedgerReferenceKind.Cc30SlotSession, order.SessionId),
                    SpinIntent(order),
                    paid.Accounts,
                    async (context, balances, inner) =>
                    {
                        // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                        played = null;
                        var (postings, taken) = await OpenSessionAsync(context, paid, drawn, throughLedger: true, balances, inner).ConfigureAwait(false);
                        played = taken;
                        return postings;
                    },
                    ct),
                cancellationToken)
            .ConfigureAwait(false);

        if (result.Status == PostingStatus.Applied)
        {
            return Cc30SlotResult.Of(played ?? throw new InvalidOperationException("An applied paid spin left no session."));
        }

        return Answered(
            await FindAsync(order.PlayerId, order.CommandId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"The paid spin of session {order.SessionId} is applied in the ledger and has no step."),
            order.GameId,
            PlayCommand.NormalSpin);
    }

    /// <summary>
    /// A paid spin that moves nothing: an ordinary transaction under the very locks the ledger's takes, so the bet is still held against
    /// a balance read under the wallet's lock and the player's paid spins still go one after the other. No ledger key stands behind it:
    /// the command id its step keeps answers a resend, as it does for every later step that pays nothing.
    /// </summary>
    private async Task<Cc30SlotResult> SpinWithoutMoneyAsync(PaidSpin paid, DrawnSpin? drawn, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        long[] locked = [.. paid.Accounts.Select(account => account.Value).Distinct().Order()];
        var balances = await PostgresLedger.LockAccountsAsync(connection, transaction, locked, cancellationToken).ConfigureAwait(false);
        var context = new LedgerTransactionContext(connection, transaction);
        var (_, played) = await OpenSessionAsync(context, paid, drawn, throughLedger: false, balances, cancellationToken).ConfigureAwait(false);

        // Never cancelled half-way, and told only once it holds (rule 19). A commit nobody answered says nothing about the spin: the
        // exception goes to the caller, and the same command asked again is answered from its step, or plays.
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return Cc30SlotResult.Of(played);
    }

    /// <summary>
    /// A gamble round (<c>gg</c>): a session of ITS OWN, of one step, finished the moment it is answered. What it stakes is what
    /// the session before it paid, read here and not from the request - the client's <c>totalBet</c> is never believed. One ledger
    /// transaction: the stake out of the wallet, twice it or nothing back, no pool fed and none popped (V1055).
    /// <para>
    /// 🔴 The chain is held by the player's main account lock, which every paid spin and every round of theirs takes: the round
    /// reads the newest session of the game under it, so one win is gambled once (CLAUDE.md §3.1 rule 11). A round whose own
    /// session id is not past that session's is a stale order of a race its sibling won, and is refused rather than allowed to
    /// bury the row the next round would read.
    /// </para>
    /// </summary>
    /// <remarks>Throws as <see cref="PostgresLedger.PostWithinLockedAsync"/> does once its retries are spent: ask again with the SAME order.</remarks>
    public async Task<Cc30SlotResult> GambleAsync(Cc30GambleOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (Cc30Slots.Of(order.GameId) is not { } slot || slot is not ICc30SlotGamble gamble || !IsCommandId(order.CommandId))
        {
            return Cc30SlotResult.Refused(Cc30SlotRefusal.OutOfTurn);
        }

        // A command sent again is answered from its step.
        if (await FindAsync(order.PlayerId, order.CommandId, cancellationToken).ConfigureAwait(false) is { } answered)
        {
            return Answered(answered, order.GameId, PlayCommand.GambleSpin);
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [order.PlayerId], cancellationToken).ConfigureAwait(false);
        if (!mains.TryGetValue(order.PlayerId, out var main))
        {
            throw new InvalidOperationException($"Player {order.PlayerId} has no main account.");
        }

        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var key = IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"cc30slot:{order.SessionId}:1"));
        var now = time.GetUtcNow();
        var day = calendar.BusinessDayOf(now);
        Cc30SlotPlayed? played = null;
        try
        {
            var result = await WithSameKeyAsync(
                    ct => ledger.PostWithinLockedAsync(
                        key,
                        TransactionKind.Settle,
                        new LedgerReference(LedgerReferenceKind.Cc30SlotSession, order.SessionId),
                        GambleIntent(order),
                        [main, house],
                        async (context, balances, inner) =>
                        {
                            // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                            played = null;
                            var (postings, taken) = await OpenGambleAsync(context, slot, gamble, order, main, house, balances, now, day, inner).ConfigureAwait(false);
                            played = taken;
                            return postings;
                        },
                        ct),
                    cancellationToken)
                .ConfigureAwait(false);

            if (result.Status == PostingStatus.Applied)
            {
                return Cc30SlotResult.Of(played ?? throw new InvalidOperationException("An applied gamble round left no session."));
            }

            return Answered(
                await FindAsync(order.PlayerId, order.CommandId, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"The gamble round of session {order.SessionId} is applied in the ledger and has no step."),
                order.GameId,
                PlayCommand.GambleSpin);
        }
        catch (RefusedException refused)
        {
            return Cc30SlotResult.Refused(refused.Refusal);
        }
        catch (Exception taken) when (taken is PlayedException || (taken is PostgresException { ConstraintName: "uq_cc30_slot_step_command" }))
        {
            return await FindAsync(order.PlayerId, order.CommandId, cancellationToken).ConfigureAwait(false) is { } first
                ? Answered(first, order.GameId, PlayCommand.GambleSpin)
                : throw new InvalidOperationException($"The command {order.CommandId} of player {order.PlayerId} is taken and has no step.", taken);
        }
        catch (PostgresException opened) when (opened.ConstraintName == "uq_cc30_slot_session_open")
        {
            return await FindAsync(order.PlayerId, order.CommandId, cancellationToken).ConfigureAwait(false) is { } first
                ? Answered(first, order.GameId, PlayCommand.GambleSpin)
                : Cc30SlotResult.Refused(Cc30SlotRefusal.SessionOpen);
        }
        catch (PostgresException closed) when (closed.ConstraintName == "trg_cc30_slot_session_opened")
        {
            return Cc30SlotResult.Refused(Cc30SlotRefusal.GameClosed);
        }
    }

    /// <summary>A later step of the player's open session (<c>fo</c>, <c>fg</c>, <c>mg</c>, <c>rg</c>).</summary>
    /// <remarks>Throws as <see cref="PostgresLedger.PostWithinLockedAsync"/> does once its retries are spent: ask again with the SAME order.</remarks>
    public async Task<Cc30SlotResult> AdvanceAsync(Cc30StepOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (Cc30Slots.Of(order.GameId) is not { } slot || !IsCommandId(order.CommandId)
            || order.Command is not (PlayCommand.FreeSpinOption or PlayCommand.FreeSpin or PlayCommand.MiniGame or PlayCommand.Respin))
        {
            return Cc30SlotResult.Refused(Cc30SlotRefusal.OutOfTurn);
        }

        for (var attempt = 0; attempt < StepAttempts; attempt++)
        {
            if (await FindAsync(order.PlayerId, order.CommandId, cancellationToken).ConfigureAwait(false) is { } answered)
            {
                return Answered(answered, order.GameId, order.Command);
            }

            if (await ReadOpenAsync(order.PlayerId, order.GameId, cancellationToken).ConfigureAwait(false) is not { } session)
            {
                return await RefusedUnlessPlayedAsync(order, Cc30SlotRefusal.NoSession, cancellationToken).ConfigureAwait(false);
            }

            // 🔴 What the session owes is the truth; the request only NAMES the step the client believes is next. A client that
            // comes back to an open session reads the board off the join and, whenever free spins are left, enters the free game
            // and asks for a free spin - even when the board owes a respin first (K/T578/MainGameWriter9831.js:12-85: the resume
            // script branches on `freeGameRemain > 0 || subState == 2 || subState == 82` into makeScriptEnterFree, which ends in
            // a fg; only a board with NO free spins left takes makeScriptRespinGame and its rg). Refusing it left the session
            // open and the client asking fg twice a second for ever (e2e/genb-ngokhong-flow.mjs, step 6b). So a free spin asked
            // of a session that owes a respin plays the RESPIN, and the step is written as the respin it is.
            var command = order.Command == PlayCommand.FreeSpin && session.Next == PlayCommand.Respin
                ? PlayCommand.Respin
                : order.Command;
            if (session.Next != command)
            {
                return await RefusedUnlessPlayedAsync(order, Cc30SlotRefusal.OutOfTurn, cancellationToken).ConfigureAwait(false);
            }

            // A per-attempt order: `order` itself stays as the client sent it, so a retry of this loop reads the session afresh and
            // names the step THAT session owes.
            var stepOrder = order with { Command = command };

            var bet = slot.Bets.At(session.BetLevel, session.ExtraLevel)
                ?? throw new InvalidOperationException($"Session {session.SessionId} is of no bet of game {order.GameId}.");

            // Decided on the session as read, outside any transaction: the write below takes it only where the session still
            // stands. The draws are made once: a request asked again on an unknown outcome carries the same step.
            if (slot.Advance(session.State, stepOrder.Command, stepOrder.Argument, random) is not { } step)
            {
                return await RefusedUnlessPlayedAsync(order, Cc30SlotRefusal.OutOfTurn, cancellationToken).ConfigureAwait(false);
            }

            var played = step.Won == 0 && step.Pop is null
                ? await MoveWithoutMoneyAsync(stepOrder, session, step, cancellationToken).ConfigureAwait(false)
                : await MoveWithMoneyAsync(slot, bet, stepOrder, session, step, cancellationToken).ConfigureAwait(false);
            if (played is not null)
            {
                return Cc30SlotResult.Of(played);
            }

            // Another command took the session's next version: read it again (the command may be the one that did).
        }

        return await RefusedUnlessPlayedAsync(order, Cc30SlotRefusal.Busy, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A later step refused only once its command is known not to have played: another attempt of it (a client back on a new socket sends
    /// it again while the first is on its way) may have committed since the look at the top — the session it finished, or moved on, is
    /// what the refusal saw. Each refusal is decided on a read made after that commit, so this look sees its step.
    /// </summary>
    private async Task<Cc30SlotResult> RefusedUnlessPlayedAsync(Cc30StepOrder order, Cc30SlotRefusal refusal, CancellationToken cancellationToken) =>
        await FindAsync(order.PlayerId, order.CommandId, cancellationToken).ConfigureAwait(false) is { } answered
            ? Answered(answered, order.GameId, order.Command)
            : Cc30SlotResult.Refused(refusal);

    /// <summary>The step a player's command made; null when none did.</summary>
    public async Task<Cc30SlotPlayed?> FindAsync(long playerId, string commandId, CancellationToken cancellationToken)
    {
        if (!IsCommandId(commandId))
        {
            return null;
        }

        await using var command = dataSource.CreateCommand($"{PlayedSql} WHERE t.player_id = $1 AND t.command_id = $2", QuickStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = commandId });
        return await ReadPlayedAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The newest step of the player's newest session of the game: what a <c>glt</c> tells (docs/HOP-DONG-SLOT-CC30.md §11.2),
    /// its command id the one the client waits for if that command was played. Null when the player has no session of it.
    /// </summary>
    public async Task<Cc30SlotPlayed?> NewestAsync(long playerId, short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            {PlayedSql}
             WHERE t.session_id = (SELECT n.id FROM game.cc30_slot_session AS n WHERE n.player_id = $1 AND n.game_id = $2 ORDER BY n.id DESC LIMIT 1)
               AND t.version = s.version
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        return await ReadPlayedAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The player's open session of the game, as a join resumes it; null when none waits.</summary>
    public Task<Cc30OpenSession?> OpenSessionOfAsync(long playerId, short gameId, CancellationToken cancellationToken) =>
        ReadOpenAsync(playerId, gameId, cancellationToken);

    // ---------------------------------------------------------------------------------------------------------------------
    // The paid spin
    // ---------------------------------------------------------------------------------------------------------------------

    /// <param name="drawn">The spin as another try drew it; it stands for as long as what it was drawn under does. Null: draw it here.</param>
    /// <param name="throughLedger">
    /// Whether the ledger posts what this returns. A spin that moves nothing under it, or money without it, writes nothing here:
    /// <see cref="OtherWayException"/> carries it to the other way.
    /// </param>
    private async Task<(IReadOnlyList<Posting> Postings, Cc30SlotPlayed Played)> OpenSessionAsync(
        LedgerTransactionContext context,
        PaidSpin paidSpin,
        DrawnSpin? drawn,
        bool throughLedger,
        IReadOnlyDictionary<AccountId, long> balances,
        CancellationToken cancellationToken)
    {
        var (slot, bet, order, pools, main, house, _, now, day) = paidSpin;

        // The command may have played already, under another session id: its attempt on another socket (a client back on a new one
        // sends it again while the first still holds the wallet) committed while this one waited for the lock. Looked at first, under
        // the main account's lock every paid spin of the player takes: what played is answered, never refused — a refusal below would
        // tell the client that a spin which took its money failed.
        await using (var played = context.CreateCommand("SELECT EXISTS (SELECT 1 FROM game.cc30_slot_step AS t WHERE t.player_id = $1 AND t.command_id = $2)"))
        {
            played.Parameters.Add(Bigint(order.PlayerId));
            played.Parameters.Add(Text(order.CommandId));
            if (await played.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true)
            {
                throw new PlayedException();
            }
        }

        await using (var login = context.CreateCommand(
            $"""
            SELECT 1
              FROM identity.login AS l
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE l.id = $1 AND l.player_id = $2 AND {LoginStateSql.IsLive("$3", "$4")}
            """))
        {
            login.Parameters.Add(Bigint(order.LoginId));
            login.Parameters.Add(Bigint(order.PlayerId));
            login.Parameters.Add(Timestamp(now));
            login.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
            if (await login.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null)
            {
                throw new RefusedException(Cc30SlotRefusal.SessionEnded);
            }
        }

        await using (var open = context.CreateCommand($"SELECT {GameSwitchStore.IsOpen("$1")}"))
        {
            open.Parameters.Add(Smallint(order.GameId));
            if (await open.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                throw new RefusedException(Cc30SlotRefusal.GameClosed);
            }
        }

        // One session of a game at a time; the partial unique index holds it whoever writes, this tells the player why. Two paid
        // spins of one player never race here: both lock the main account first.
        await using (var waiting = context.CreateCommand(
            "SELECT EXISTS (SELECT 1 FROM game.cc30_slot_session AS s WHERE s.player_id = $1 AND s.game_id = $2 AND s.status = 1)"))
        {
            waiting.Parameters.Add(Bigint(order.PlayerId));
            waiting.Parameters.Add(Smallint(order.GameId));
            if (await waiting.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true)
            {
                throw new RefusedException(Cc30SlotRefusal.SessionOpen);
            }
        }

        if (balances[main] < bet.TotalBet)
        {
            throw new RefusedException(Cc30SlotRefusal.InsufficientFunds);
        }

        // What the player carries of the game, every level (Ông Đồ's ribbons: the frame tells them all), read after the look at an
        // open session: a session's last step writes its level's carry in its own transaction, which this one now sees committed.
        var carries = await ReadCarriesAsync(context.CreateCommand, order.PlayerId, order.GameId, cancellationToken).ConfigureAwait(false);
        var (levers, orderId) = IdentityOptions.RegistrationClosed(configuration)
            ? await ReadLeversAsync(context, slot, bet, order, cancellationToken).ConfigureAwait(false)
            : (Cc30SlotLevers.None, (long?)null);
        if (drawn is null || !drawn.StandsUnder(carries, levers, orderId))
        {
            drawn = new DrawnSpin(slot.Spin(bet, carries, levers, random), carries, levers, orderId);
        }

        var step = drawn.Step;
        if (step.Pop is { } pop && pools.All(pool => pool.Tier != pop.Tier))
        {
            throw new InvalidOperationException($"Game {order.GameId} popped {pop.Tier}, a jackpot it has no pool of.");
        }

        // Each pool holds its seed at the least, its first spin included: what a player is shown is what a pop pays. A pop pays
        // all of its pool, this spin's share with it, and the house brings the pool back to its seed in the same breath.
        long contributions = 0;
        long topUps = 0;
        long jackpotWon = 0;
        var postings = new List<Posting>();
        foreach (var pool in pools)
        {
            var contribution = slot.Jackpots.Contribution(pool.Tier, bet);
            var inPool = balances[pool.Account];
            var topUp = Math.Max(0, pool.Seed - inPool);
            long pays = 0;
            if (step.Pop?.Tier == pool.Tier)
            {
                pays = checked(inPool + topUp + contribution);
                topUp = checked(topUp + pool.Seed);
            }

            contributions = checked(contributions + contribution);
            topUps = checked(topUps + topUp);
            jackpotWon = checked(jackpotWon + pays);
            postings.Add(new Posting(pool.Account, checked(contribution + topUp - pays)));
        }

        var boost = step.Pop?.Boost ?? 0;
        var paid = checked(step.Won + jackpotWon + boost);
        postings.Add(new Posting(main, checked(paid - bet.TotalBet)));
        postings.Add(new Posting(house, checked(bet.TotalBet - contributions - step.Won - boost - topUps)));

        // The ledger moves money, not nothing, and refuses it (PostingRules): a spin that pays back exactly its bet and feeds no pool
        // is written without it, and one that moves money never is. One posting an account, so none moves when every one is zero.
        if (postings.Any(posting => posting.Amount != 0) != throughLedger)
        {
            throw new OtherWayException(drawn);
        }

        await using (var insert = context.CreateCommand(
            """
            INSERT INTO game.cc30_slot_session (id, public_id, game_id, player_id, login_id, bet_level, pool_level, extra_level, coin, total_bet,
                                                version, status, next_command, state, won, outcome_from, business_day, finished_at)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, 1, $11, $12, $13::jsonb, $14, $15, $16,
                    CASE WHEN $11 = 2 THEN clock_timestamp() END)
            """))
        {
            insert.Parameters.Add(Bigint(order.SessionId));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = order.PublicId });
            insert.Parameters.Add(Smallint(order.GameId));
            insert.Parameters.Add(Bigint(order.PlayerId));
            insert.Parameters.Add(Bigint(order.LoginId));
            insert.Parameters.Add(Smallint(checked((short)bet.BetLevel)));
            // The level whose pools this spin played for, written down rather than worked out again: the reconciliation reads the
            // pools a session may move by it (ICc30Slot.PoolBet; CLAUDE.md §3.1 rule 5).
            insert.Parameters.Add(Smallint(checked((short)slot.PoolBet(bet).BetLevel)));
            insert.Parameters.Add(Smallint(checked((short)bet.ExtraLevel)));
            insert.Parameters.Add(Bigint(bet.Coin));
            insert.Parameters.Add(Bigint(bet.TotalBet));
            insert.Parameters.Add(Smallint(step.Next is null ? Finished : Open));
            insert.Parameters.Add(NullableSmallint(step.Next is { } next ? (short)next : null));
            insert.Parameters.Add(Text(step.State));
            insert.Parameters.Add(Bigint(paid));
            insert.Parameters.Add(Smallint((short)step.Source));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // The session's id was drawn before the transaction and kept by the seat for the command: one the compaction reached is this
        // paid spin asked again after its session, rows and key were compacted — its steps gone, only this says it was played.
        if (await context.CompactionReachedAsync(new LedgerReference(LedgerReferenceKind.Cc30SlotSession, order.SessionId), cancellationToken).ConfigureAwait(false))
        {
            throw new RefusedException(Cc30SlotRefusal.Compacted);
        }

        await WriteCarryAsync(context.CreateCommand, order.PlayerId, order.GameId, bet.BetLevel, step, cancellationToken).ConfigureAwait(false);
        await InsertStepAsync(
                context.CreateCommand,
                new StepRow(order.SessionId, 1, order.PlayerId, order.CommandId, PlayCommand.NormalSpin, 0, step.Shown, contributions, step.Won, step.Pop?.Tier, jackpotWon, boost, topUps),
                cancellationToken)
            .ConfigureAwait(false);

        // An order the spin left waiting (Ông Đồ's gold sent in) stays as it is, for the player's next paid spin it fits.
        if (orderId is { } consumed && !step.OrderWaits)
        {
            await ConsumeOrderAsync(context, consumed, order.SessionId, cancellationToken).ConfigureAwait(false);
        }

        return (postings, new Cc30SlotPlayed(
            order.SessionId,
            order.PublicId,
            order.GameId,
            bet.BetLevel,
            bet.ExtraLevel,
            1,
            order.CommandId,
            PlayCommand.NormalSpin,
            step.Shown,
            step.Won,
            step.Pop?.Tier,
            jackpotWon,
            boost,
            paid,
            step.Next is null));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The gamble round
    // ---------------------------------------------------------------------------------------------------------------------

    private async Task<(IEnumerable<Posting> Postings, Cc30SlotPlayed Played)> OpenGambleAsync(
        LedgerTransactionContext context,
        ICc30Slot slot,
        ICc30SlotGamble gamble,
        Cc30GambleOrder order,
        AccountId main,
        AccountId house,
        IReadOnlyDictionary<AccountId, long> balances,
        DateTimeOffset now,
        DateOnly day,
        CancellationToken cancellationToken)
    {
        // As a paid spin's: what played is answered, never refused.
        await using (var played = context.CreateCommand("SELECT EXISTS (SELECT 1 FROM game.cc30_slot_step AS t WHERE t.player_id = $1 AND t.command_id = $2)"))
        {
            played.Parameters.Add(Bigint(order.PlayerId));
            played.Parameters.Add(Text(order.CommandId));
            if (await played.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true)
            {
                throw new PlayedException();
            }
        }

        await using (var login = context.CreateCommand(
            $"""
            SELECT 1
              FROM identity.login AS l
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE l.id = $1 AND l.player_id = $2 AND {LoginStateSql.IsLive("$3", "$4")}
            """))
        {
            login.Parameters.Add(Bigint(order.LoginId));
            login.Parameters.Add(Bigint(order.PlayerId));
            login.Parameters.Add(Timestamp(now));
            login.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
            if (await login.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null)
            {
                throw new RefusedException(Cc30SlotRefusal.SessionEnded);
            }
        }

        await using (var open = context.CreateCommand($"SELECT {GameSwitchStore.IsOpen("$1")}"))
        {
            open.Parameters.Add(Smallint(order.GameId));
            if (await open.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                throw new RefusedException(Cc30SlotRefusal.GameClosed);
            }
        }

        // The round follows a session that is OVER: one still waiting is what the client should be playing instead.
        var previous = await ReadNewestSessionAsync(context, order, cancellationToken).ConfigureAwait(false)
            ?? throw new RefusedException(Cc30SlotRefusal.NoSession);
        if (previous.Status != Finished)
        {
            throw new RefusedException(Cc30SlotRefusal.SessionOpen);
        }

        // 🔴 The id of this round was drawn before the transaction; a sibling of its race may have committed a LATER session
        // while it waited. Writing an older row would leave the next round reading the sibling's win a second time.
        if (order.SessionId <= previous.SessionId)
        {
            throw new RefusedException(Cc30SlotRefusal.Busy);
        }

        var bet = slot.Bets.At(previous.BetLevel, previous.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {previous.SessionId} is of no bet of game {order.GameId}.");
        var stake = gamble.StakeOf(previous.State, previous.Won);
        if (stake < 1)
        {
            throw new RefusedException(Cc30SlotRefusal.OutOfTurn);
        }

        if (balances[main] < stake)
        {
            throw new RefusedException(Cc30SlotRefusal.InsufficientFunds);
        }

        // Only the auto-lose: an operator's order is laid on a paid spin, and a round never spends one.
        var levers = IdentityOptions.RegistrationClosed(configuration)
            ? new Cc30SlotLevers(null, await ReadAutoLoseAsync(context, order.GameId, cancellationToken).ConfigureAwait(false))
            : Cc30SlotLevers.None;
        if (gamble.Gamble(bet, stake, previous.State, levers, order.Option, random) is not { } step)
        {
            throw new RefusedException(Cc30SlotRefusal.OutOfTurn);
        }

        if (step.Next is not null || step.Pop is not null)
        {
            throw new InvalidOperationException($"Game {order.GameId} answered a gamble round with a step that is not one finished round.");
        }

        var postings = new List<Posting>
        {
            new(main, checked(step.Won - stake)),
            new(house, checked(stake - step.Won)),
        };

        await using (var insert = context.CreateCommand(
            """
            INSERT INTO game.cc30_slot_session (id, public_id, game_id, player_id, login_id, bet_level, pool_level, extra_level, coin, total_bet,
                                                version, status, next_command, state, won, outcome_from, business_day, finished_at)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, 1, 2, NULL, $11::jsonb, $12, $13, $14, clock_timestamp())
            """))
        {
            insert.Parameters.Add(Bigint(order.SessionId));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = order.PublicId });
            insert.Parameters.Add(Smallint(order.GameId));
            insert.Parameters.Add(Bigint(order.PlayerId));
            insert.Parameters.Add(Bigint(order.LoginId));
            insert.Parameters.Add(Smallint(checked((short)bet.BetLevel)));
            insert.Parameters.Add(Smallint(checked((short)slot.PoolBet(bet).BetLevel)));
            insert.Parameters.Add(Smallint(checked((short)bet.ExtraLevel)));
            insert.Parameters.Add(Bigint(bet.Coin));
            insert.Parameters.Add(Bigint(stake));
            insert.Parameters.Add(Text(step.State));
            insert.Parameters.Add(Bigint(step.Won));
            insert.Parameters.Add(Smallint((short)step.Source));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (await context.CompactionReachedAsync(new LedgerReference(LedgerReferenceKind.Cc30SlotSession, order.SessionId), cancellationToken).ConfigureAwait(false))
        {
            throw new RefusedException(Cc30SlotRefusal.Compacted);
        }

        await InsertStepAsync(
                context.CreateCommand,
                new StepRow(order.SessionId, 1, order.PlayerId, order.CommandId, PlayCommand.GambleSpin, order.Option, step.Shown, 0, step.Won, null, 0, 0, 0),
                cancellationToken)
            .ConfigureAwait(false);

        return (postings, new Cc30SlotPlayed(
            order.SessionId,
            order.PublicId,
            order.GameId,
            bet.BetLevel,
            bet.ExtraLevel,
            1,
            order.CommandId,
            PlayCommand.GambleSpin,
            step.Shown,
            step.Won,
            null,
            0,
            0,
            step.Won,
            true));
    }

    /// <summary>
    /// The player's newest session of the game, read inside the round's transaction and so under the main account's lock: what
    /// the round gambles, and the chain it carries on.
    /// </summary>
    private static async Task<PreviousSession?> ReadNewestSessionAsync(LedgerTransactionContext context, Cc30GambleOrder order, CancellationToken cancellationToken)
    {
        await using var read = context.CreateCommand(
            """
            SELECT s.id, s.bet_level, s.extra_level, s.status, s.state::text, s.won
              FROM game.cc30_slot_session AS s
             WHERE s.player_id = $1 AND s.game_id = $2
             ORDER BY s.id DESC
             LIMIT 1
            """);
        read.Parameters.Add(Bigint(order.PlayerId));
        read.Parameters.Add(Smallint(order.GameId));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new PreviousSession(reader.GetInt64(0), reader.GetInt16(1), reader.GetInt16(2), reader.GetInt16(3), reader.GetString(4), reader.GetInt64(5))
            : null;
    }

    /// <summary>The game's auto-lose alone, for a step that takes no order.</summary>
    private static async Task<int> ReadAutoLoseAsync(LedgerTransactionContext context, short gameId, CancellationToken cancellationToken)
    {
        await using var lever = context.CreateCommand("SELECT l.auto_lose_bp FROM game.cc30_slot_lever AS l WHERE l.game_id = $1");
        lever.Parameters.Add(Smallint(gameId));
        return await lever.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is int bp ? bp : 0;
    }

    /// <summary>The game's auto-lose and the order waiting for this player, locked: another spin of theirs waits to see it consumed.</summary>
    /// <returns>An order that does not fit this bet stays waiting for a spin it fits (<see cref="ICc30Slot.Fits"/>).</returns>
    private static async Task<(Cc30SlotLevers Levers, long? OrderId)> ReadLeversAsync(
        LedgerTransactionContext context, ICc30Slot slot, CoinBet bet, Cc30SpinOrder order, CancellationToken cancellationToken)
    {
        int autoLoseBp;
        await using (var lever = context.CreateCommand("SELECT l.auto_lose_bp FROM game.cc30_slot_lever AS l WHERE l.game_id = $1"))
        {
            lever.Parameters.Add(Smallint(order.GameId));
            autoLoseBp = await lever.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is int bp ? bp : 0;
        }

        await using var force = context.CreateCommand(
            """
            SELECT f.id, f.kind, f.tier
              FROM game.cc30_slot_force AS f
             WHERE f.game_id = $1 AND f.player_id = $2 AND f.status = 1
               FOR UPDATE
            """);
        force.Parameters.Add(Smallint(order.GameId));
        force.Parameters.Add(Bigint(order.PlayerId));
        await using var reader = await force.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return (new Cc30SlotLevers(null, autoLoseBp), null);
        }

        var waiting = new Cc30SlotOrder(reader.GetInt16(1), reader.IsDBNull(2) ? null : (JackpotTier)reader.GetInt16(2));
        return slot.Fits(waiting, bet)
            ? (new Cc30SlotLevers(waiting, autoLoseBp), reader.GetInt64(0))
            : (new Cc30SlotLevers(null, autoLoseBp), null);
    }

    /// <summary>Waiting to applied, on the condition it still waits (CLAUDE.md rule 18): an order is one session's, never two.</summary>
    private static async Task ConsumeOrderAsync(LedgerTransactionContext context, long orderId, long sessionId, CancellationToken cancellationToken)
    {
        await using var consume = context.CreateCommand(
            "UPDATE game.cc30_slot_force SET status = 2, applied_session_id = $2, applied_at = clock_timestamp() WHERE id = $1 AND status = 1");
        consume.Parameters.Add(Bigint(orderId));
        consume.Parameters.Add(Bigint(sessionId));
        if (await consume.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"The order {orderId} was locked for this spin and no longer waits.");
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Later steps
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>A step that moves no money: its own transaction. Null: the session did not stand there any more, nothing was written.</summary>
    private async Task<Cc30SlotPlayed?> MoveWithoutMoneyAsync(Cc30StepOrder order, Cc30OpenSession session, Cc30SlotStep step, CancellationToken cancellationToken)
    {
        var version = session.Version + 1;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!await MoveSessionAsync(sql => new NpgsqlCommand(sql, connection, transaction), session, step, 0, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            await WriteCarryAsync(sql => new NpgsqlCommand(sql, connection, transaction), order.PlayerId, order.GameId, session.BetLevel, step, cancellationToken)
                .ConfigureAwait(false);
            await InsertStepAsync(
                    sql => new NpgsqlCommand(sql, connection, transaction),
                    new StepRow(session.SessionId, version, order.PlayerId, order.CommandId, order.Command, order.Argument, step.Shown, 0, 0, null, 0, 0, 0),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (PostgresException taken) when (taken.ConstraintName == "uq_cc30_slot_step_command")
        {
            // This command made its step in another attempt (rolled back here when the transaction is disposed): read it again.
            return null;
        }

        // Once committed, and only then, the step is told (rule 19). A commit that fails says nothing about the step: the next
        // look at the command id, or a glt, reads what the database holds.
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Played(order, session, step, version, 0, null, 0, 0);
    }

    /// <summary>A step that moves money: one ledger transaction. Null: another command took the session's next version.</summary>
    private async Task<Cc30SlotPlayed?> MoveWithMoneyAsync(
        ICc30Slot slot, CoinBet bet, Cc30StepOrder order, Cc30OpenSession session, Cc30SlotStep step, CancellationToken cancellationToken)
    {
        var version = session.Version + 1;
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [order.PlayerId], cancellationToken).ConfigureAwait(false);
        if (!mains.TryGetValue(order.PlayerId, out var main))
        {
            throw new InvalidOperationException($"Player {order.PlayerId} has no main account.");
        }

        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var accounts = new List<AccountId> { main, house };
        PoolRow? popped = null;
        if (step.Pop is { } pop)
        {
            popped = (await ReadPoolsAsync(slot, bet, cancellationToken).ConfigureAwait(false)).SingleOrDefault(pool => pool.Tier == pop.Tier)
                ?? throw new InvalidOperationException($"Game {order.GameId} popped {pop.Tier}, a jackpot it has no pool of.");
            accounts.Add(popped.Account = await ledger.EnsureAccountAsync(AccountKind.Cc30SlotJackpot, popped.Id, cancellationToken).ConfigureAwait(false));
        }

        var key = IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"cc30slot:{session.SessionId}:{version}"));
        Cc30SlotPlayed? played = null;
        try
        {
            var result = await WithSameKeyAsync(
                    ct => ledger.PostWithinLockedAsync(
                        key,
                        TransactionKind.Settle,
                        new LedgerReference(LedgerReferenceKind.Cc30SlotSession, session.SessionId),
                        StepIntent(order, session, step, version),
                        accounts,
                        async (context, balances, inner) =>
                        {
                            // The work may run again: nothing of a run survives it.
                            played = null;
                            long jackpotWon = 0;
                            long topUp = 0;
                            var postings = new List<Posting>();
                            if (popped is not null)
                            {
                                // The pool pays all it holds (its seed at the least) and is brought back to its seed.
                                var inPool = balances[popped.Account];
                                var fill = Math.Max(0, popped.Seed - inPool);
                                jackpotWon = checked(inPool + fill);
                                topUp = checked(fill + popped.Seed);
                                postings.Add(new Posting(popped.Account, checked(topUp - jackpotWon)));
                            }

                            var boost = step.Pop?.Boost ?? 0;
                            var paid = checked(step.Won + jackpotWon + boost);
                            postings.Add(new Posting(main, paid));
                            postings.Add(new Posting(house, checked(-step.Won - boost - topUp)));
                            if (!await MoveSessionAsync(context.CreateCommand, session, step, paid, inner).ConfigureAwait(false))
                            {
                                throw new StaleSessionException();
                            }

                            await WriteCarryAsync(context.CreateCommand, order.PlayerId, order.GameId, session.BetLevel, step, inner).ConfigureAwait(false);
                            await InsertStepAsync(
                                    context.CreateCommand,
                                    new StepRow(session.SessionId, version, order.PlayerId, order.CommandId, order.Command, order.Argument, step.Shown, 0, step.Won, step.Pop?.Tier, jackpotWon, boost, topUp),
                                    inner)
                                .ConfigureAwait(false);
                            played = Played(order, session, step, version, step.Won, step.Pop?.Tier, jackpotWon, boost);
                            return postings;
                        },
                        ct),
                    cancellationToken)
                .ConfigureAwait(false);

            return result.Status == PostingStatus.Applied
                ? played ?? throw new InvalidOperationException("An applied step left no row.")
                : null;
        }
        catch (StaleSessionException)
        {
            return null;
        }
        catch (IdempotencyConflictException conflict)
        {
            // Another command took this version of the session under its own draw (or this command, asked twice at once): that
            // one stands, and the next look tells which. Never compensated.
            LogConflict(logger, session.SessionId, version, conflict.AppliedTransactionId);
            return null;
        }
        catch (PostgresException taken) when (taken.ConstraintName == "uq_cc30_slot_step_command")
        {
            return null;
        }
    }

    /// <summary>
    /// The session moves from the version it was read at to the next, on that condition (CLAUDE.md rule 18). False: it did
    /// not stand there any more, and nothing was written.
    /// </summary>
    private static async Task<bool> MoveSessionAsync(
        Func<string, NpgsqlCommand> commandOf, Cc30OpenSession session, Cc30SlotStep step, long paid, CancellationToken cancellationToken)
    {
        await using var update = commandOf(
            """
            UPDATE game.cc30_slot_session
               SET version = $2,
                   status = $3,
                   next_command = $4,
                   state = $5::jsonb,
                   won = won + $6,
                   stepped_at = clock_timestamp(),
                   finished_at = CASE WHEN $3 = 2 THEN clock_timestamp() END
             WHERE id = $1 AND version = $7 AND status = 1
            """);
        update.Parameters.Add(Bigint(session.SessionId));
        update.Parameters.Add(Integer(session.Version + 1));
        update.Parameters.Add(Smallint(step.Next is null ? Finished : Open));
        update.Parameters.Add(NullableSmallint(step.Next is { } next ? (short)next : null));
        update.Parameters.Add(Text(step.State));
        update.Parameters.Add(Bigint(paid));
        update.Parameters.Add(Integer(session.Version));
        return await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Rows
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>What the player carries of each level of the game (docs/THIET-KE-SLOT-CC30.md §16.3), as a join tells it (Ông Đồ's eData).</summary>
    public async Task<Cc30SlotCarries> CarriesOfAsync(long playerId, short gameId, CancellationToken cancellationToken) =>
        await ReadCarriesAsync(sql => dataSource.CreateCommand(sql, QuickStatement), playerId, gameId, cancellationToken).ConfigureAwait(false);

    private static async Task<Cc30SlotCarries> ReadCarriesAsync(Func<string, NpgsqlCommand> commandOf, long playerId, short gameId, CancellationToken cancellationToken)
    {
        await using var read = commandOf("SELECT c.bet_level, c.state::text FROM game.cc30_slot_carry AS c WHERE c.player_id = $1 AND c.game_id = $2");
        read.Parameters.Add(Bigint(playerId));
        read.Parameters.Add(Smallint(gameId));
        var carries = new Dictionary<int, string>();
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            carries.Add(reader.GetInt16(0), reader.GetString(1));
        }

        return new Cc30SlotCarries(carries);
    }

    /// <summary>
    /// What the step leaves of its level, written with the step: in its transaction, so the carry and the money go or stay together,
    /// and a level's next spin reads what its last step left. Nothing for a step that leaves its level as it was.
    /// </summary>
    private static async Task WriteCarryAsync(
        Func<string, NpgsqlCommand> commandOf, long playerId, short gameId, int betLevel, Cc30SlotStep step, CancellationToken cancellationToken)
    {
        if (step.Carry is not { } carry)
        {
            return;
        }

        await using var write = commandOf(
            """
            INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state)
            VALUES ($1, $2, $3, $4::jsonb)
            ON CONFLICT (player_id, game_id, bet_level) DO UPDATE SET state = EXCLUDED.state, updated_at = clock_timestamp()
            """);
        write.Parameters.Add(Bigint(playerId));
        write.Parameters.Add(Smallint(gameId));
        write.Parameters.Add(Smallint(checked((short)betLevel)));
        write.Parameters.Add(Text(carry));
        await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task InsertStepAsync(Func<string, NpgsqlCommand> commandOf, StepRow row, CancellationToken cancellationToken)
    {
        await using var insert = commandOf(
            """
            INSERT INTO game.cc30_slot_step (session_id, version, player_id, command_id, command, argument, shown, contribution, won,
                                             jackpot_tier, jackpot_won, boost, top_up)
            VALUES ($1, $2, $3, $4, $5, $6, $7::jsonb, $8, $9, $10, $11, $12, $13)
            """);
        insert.Parameters.Add(Bigint(row.SessionId));
        insert.Parameters.Add(Integer(row.Version));
        insert.Parameters.Add(Bigint(row.PlayerId));
        insert.Parameters.Add(Text(row.CommandId));
        insert.Parameters.Add(Smallint((short)row.Command));
        insert.Parameters.Add(Integer(row.Argument));
        insert.Parameters.Add(Text(row.Shown));
        insert.Parameters.Add(Bigint(row.Contribution));
        insert.Parameters.Add(Bigint(row.Won));
        insert.Parameters.Add(NullableSmallint(row.JackpotTier is { } tier ? (short)tier : null));
        insert.Parameters.Add(Bigint(row.JackpotWon));
        insert.Parameters.Add(Bigint(row.Boost));
        insert.Parameters.Add(Bigint(row.TopUp));
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The pools this bet plays for, as the rules have them: a table that drifted from its version's ladder stops every spin of it
    /// (rule 16). Which rows those are is the version's to say (<see cref="ICc30Slot.PoolBet"/>): the family's own bet level, or the
    /// one pool a version shares between every level (the Witcher). What a spin feeds them is a share of its OWN bet, read elsewhere.
    /// </summary>
    private async Task<IReadOnlyList<PoolRow>> ReadPoolsAsync(ICc30Slot slot, CoinBet bet, CancellationToken cancellationToken)
    {
        var owner = slot.PoolBet(bet);
        await using var command = dataSource.CreateCommand(
            "SELECT p.id, p.tier, p.seed, p.contribution_bp FROM game.cc30_slot_pool AS p WHERE p.game_id = $1 AND p.bet_level = $2 ORDER BY p.tier",
            QuickStatement);
        command.Parameters.Add(Smallint(slot.GameId));
        command.Parameters.Add(Smallint(checked((short)owner.BetLevel)));
        var pools = new List<PoolRow>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                pools.Add(new PoolRow(reader.GetInt64(0), (JackpotTier)reader.GetInt16(1), reader.GetInt64(2), reader.GetInt32(3)));
            }
        }

        var tiers = slot.Jackpots.Tiers;
        if (pools.Count != tiers.Count
            || pools.Any(pool => !tiers.Contains(pool.Tier) || pool.Seed != slot.Jackpots.Seed(pool.Tier, owner) || pool.ContributionBp != slot.Jackpots.ContributionBp(pool.Tier)))
        {
            throw new InvalidOperationException($"The pools of game {slot.GameId} at bet level {owner.BetLevel} are not its rules' ({string.Join(", ", tiers)}).");
        }

        return pools;
    }

    private async Task<Cc30OpenSession?> ReadOpenAsync(long playerId, short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT s.id, s.public_id, s.bet_level, s.extra_level, s.version, s.next_command, s.state::text, s.won
              FROM game.cc30_slot_session AS s
             WHERE s.player_id = $1 AND s.game_id = $2 AND s.status = 1
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new Cc30OpenSession(
                reader.GetInt64(0),
                reader.GetGuid(1),
                reader.GetInt16(2),
                reader.GetInt16(3),
                reader.GetInt32(4),
                (PlayCommand)reader.GetInt16(5),
                reader.GetString(6),
                reader.GetInt64(7))
            : null;
    }

    // What a step's frame needs, read back: the session's identity, the step, and what the session paid up to it.
    private const string PlayedSql =
        """
        SELECT t.session_id, s.public_id, s.game_id, s.bet_level, s.extra_level, t.version, t.command_id, t.command, t.shown::text,
               t.won, t.jackpot_tier, t.jackpot_won, t.boost,
               (SELECT sum(x.won + x.jackpot_won + x.boost)::bigint FROM game.cc30_slot_step AS x WHERE x.session_id = t.session_id AND x.version <= t.version),
               (t.version = s.version AND s.status = 2)
          FROM game.cc30_slot_step AS t
          JOIN game.cc30_slot_session AS s ON s.id = t.session_id
        """;

    private static async Task<Cc30SlotPlayed?> ReadPlayedAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new Cc30SlotPlayed(
                reader.GetInt64(0),
                reader.GetGuid(1),
                reader.GetInt16(2),
                reader.GetInt16(3),
                reader.GetInt16(4),
                reader.GetInt32(5),
                reader.GetString(6),
                (PlayCommand)reader.GetInt16(7),
                reader.GetString(8),
                reader.GetInt64(9),
                reader.IsDBNull(10) ? null : (JackpotTier)reader.GetInt16(10),
                reader.GetInt64(11),
                reader.GetInt64(12),
                reader.GetInt64(13),
                reader.GetBoolean(14))
            : null;
    }

    /// <summary>
    /// A command's step read back for a command of this game and kind; another game's or kind's under the same id is refused. A respin
    /// answers a free spin asked for: that is the step a resumed client's fg plays when the board owes a respin (AdvanceAsync), and the
    /// same request sent again - a socket back from a drop resends it - must be answered with the step it played, not refused.
    /// </summary>
    private static Cc30SlotResult Answered(Cc30SlotPlayed played, short gameId, PlayCommand command) =>
        played.GameId == gameId
        && (played.Command == command || (command == PlayCommand.FreeSpin && played.Command == PlayCommand.Respin))
            ? Cc30SlotResult.Of(played)
            : Cc30SlotResult.Refused(Cc30SlotRefusal.OutOfTurn);

    private static Cc30SlotPlayed Played(
        Cc30StepOrder order, Cc30OpenSession session, Cc30SlotStep step, int version, long won, JackpotTier? tier, long jackpotWon, long boost) =>
        new(
            session.SessionId,
            session.PublicId,
            order.GameId,
            session.BetLevel,
            session.ExtraLevel,
            version,
            order.CommandId,
            order.Command,
            step.Shown,
            won,
            tier,
            jackpotWon,
            boost,
            checked(session.Won + won + jackpotWon + boost),
            step.Next is null);

    private static bool IsCommandId(string? commandId) => commandId is { Length: > 0 and <= MostCommandId };

    /// <summary>Every value the request states, and none the spin decides: a transaction that runs again may draw again.</summary>
    private static string SpinIntent(Cc30SpinOrder order) => string.Create(
        CultureInfo.InvariantCulture,
        $"cc30 spin {order.SessionId} {order.PublicId:N}: game {order.GameId} player {order.PlayerId} login {order.LoginId} bet {order.BetId} command {order.CommandId}");

    /// <summary>Every value the request states, and none the round decides: a transaction that runs again may draw again.</summary>
    private static string GambleIntent(Cc30GambleOrder order) => string.Create(
        CultureInfo.InvariantCulture,
        $"cc30 gamble {order.SessionId} {order.PublicId:N}: game {order.GameId} player {order.PlayerId} login {order.LoginId} option {order.Option} command {order.CommandId}");

    /// <summary>
    /// A later step is decided before its transaction, so its intent holds the decision: another decision under the same key
    /// (another command, or this one decided twice at once) is a conflict, never the first one read back as this one.
    /// </summary>
    private static string StepIntent(Cc30StepOrder order, Cc30OpenSession session, Cc30SlotStep step, int version) => string.Create(
        CultureInfo.InvariantCulture,
        $"cc30 step {session.SessionId}/{version}: game {order.GameId} player {order.PlayerId} {order.Command} {order.Argument} command {order.CommandId} won {step.Won} pop {step.Pop?.Tier}:{step.Pop?.Boost} shown {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(step.Shown)))}");

    /// <summary>
    /// The ledger's "retry with the SAME key" (<see cref="ILedger"/>; CLAUDE.md rule 10): a few times, the same request. Still not
    /// known: the exception goes to the caller, which tells the player nothing; the step's row says whether it applied.
    /// </summary>
    private async Task<PostingResult> WithSameKeyAsync(Func<CancellationToken, Task<PostingResult>> post, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await post(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (attempt < UnknownOutcomeAttempts && ex is LedgerOutcomeUnknownException or LedgerUnavailableException)
            {
                await Task.Delay(UnknownOutcomePause, time, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter NullableSmallint(short? value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value is { } known ? known : DBNull.Value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    [LoggerMessage(Level = LogLevel.Warning, Message = "cc30 slot session {SessionId} version {Version}: another decision under this key applied first (transaction {TransactionId}); that one stands")]
    private static partial void LogConflict(ILogger logger, long sessionId, int version, long transactionId);

    /// <summary>A pool of the bet level as the rules and the table agree on it; <see cref="Account"/> once ensured.</summary>
    private sealed record PoolRow(long Id, JackpotTier Tier, long Seed, int ContributionBp)
    {
        public AccountId Account { get; set; }
    }

    /// <summary>A paid spin asked for: what every try of it, either way, is written with.</summary>
    private sealed record PaidSpin(
        ICc30Slot Slot,
        CoinBet Bet,
        Cc30SpinOrder Order,
        IReadOnlyList<PoolRow> Pools,
        AccountId Main,
        AccountId House,
        IReadOnlyCollection<AccountId> Accounts,
        DateTimeOffset Now,
        DateOnly Day);

    /// <summary>A paid spin as it was drawn, with what it was drawn under: what the player carried, the levers and the order they named.</summary>
    private sealed record DrawnSpin(Cc30SlotStep Step, Cc30SlotCarries Carries, Cc30SlotLevers Levers, long? OrderId)
    {
        /// <summary>Whether another draw now would be made under the very same things: then this one is it.</summary>
        public bool StandsUnder(Cc30SlotCarries carries, Cc30SlotLevers levers, long? orderId) =>
            OrderId == orderId
            && Levers == levers
            && Carries.BetLevels.SequenceEqual(carries.BetLevels)
            && carries.BetLevels.All(level => Carries.Of(level) == carries.Of(level));
    }

    /// <summary>The session a gamble round follows, as the round's own transaction reads it.</summary>
    private sealed record PreviousSession(long SessionId, int BetLevel, int ExtraLevel, short Status, string State, long Won);

    private sealed record StepRow(
        long SessionId,
        int Version,
        long PlayerId,
        string CommandId,
        PlayCommand Command,
        int Argument,
        string Shown,
        long Contribution,
        long Won,
        JackpotTier? JackpotTier,
        long JackpotWon,
        long Boost,
        long TopUp);

    private sealed class RefusedException(Cc30SlotRefusal refusal) : Exception($"The command was refused: {refusal}.")
    {
        public Cc30SlotRefusal Refusal { get; } = refusal;
    }

    /// <summary>
    /// The paid spin is not this way's to write — nothing moves, and the ledger refuses that; or money does, and only the ledger moves it:
    /// the transaction is rolled back, and the other way writes the spin as it was drawn.
    /// </summary>
    private sealed class OtherWayException(DrawnSpin drawn) : Exception("The spin is the other way's to write.")
    {
        public DrawnSpin Drawn { get; } = drawn;
    }

    /// <summary>The session moved on between the step's look and its write: the transaction is rolled back, the step read again.</summary>
    private sealed class StaleSessionException() : Exception("The session moved on.");

    /// <summary>The command has a step already (another attempt of it committed): the transaction is rolled back, the step answers.</summary>
    private sealed class PlayedException() : Exception("The command has played.");
}
