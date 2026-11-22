using System.Globalization;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;

namespace Platform.Infrastructure.MoneyAdjustments;

/// <summary>Where a money adjustment came from (<c>game.admin_money_adjust.source</c>, V475).</summary>
public enum MoneyAdjustmentSource : short
{
    /// <summary>The admin added or took coins directly: one step, carried out at once.</summary>
    AdminDirect = 1,

    /// <summary>A player asked for it from the client, and an admin decides (phase 2).</summary>
    PlayerRequest = 2,
}

/// <summary>Where a money adjustment stands (<c>game.admin_money_adjust.status</c>, V475).</summary>
public enum MoneyAdjustmentStatus : short
{
    /// <summary>A player's request waiting for an admin's decision (phase 2).</summary>
    AwaitingApproval = 0,

    /// <summary>To carry out: the worker moves the coins.</summary>
    ToCarryOut = 1,

    /// <summary>Carried out: the coins moved, in the ledger transaction that wrote this status.</summary>
    Done = 2,

    /// <summary>Refused: nothing moved; the note says why.</summary>
    Refused = 3,

    /// <summary>Its key is applied by another intent (an idempotency conflict): nothing is done about it but by an operator.</summary>
    Stuck = 4,
}

/// <summary>Why the worker refused an adjustment: nothing moved.</summary>
public enum MoneyAdjustmentRefusal
{
    /// <summary>The player is not a person (a bot, a crowd name): their coins are not the admin's to adjust.</summary>
    NotAPerson,

    /// <summary>The player has no main account.</summary>
    NoWallet,

    /// <summary>Taking the coins would leave the main account below zero, as the account's lock found it.</summary>
    ShortOfFunds,

    /// <summary>Adding the coins would lift the main account beyond what the client can show (2^53 − 1).</summary>
    AboveTheCeiling,
}

/// <summary>One adjustment to carry out, as the worker read it.</summary>
public sealed record MoneyAdjustmentOrder(long Id, long PlayerId, long Amount);

/// <summary>What carrying out an adjustment came to.</summary>
public abstract record MoneyAdjustmentOutcome
{
    /// <summary>
    /// Done: the coins moved — by this call, or by an earlier attempt under the same key (<paramref name="Replayed"/>).
    /// <paramref name="BalanceAfter"/> is what its own entry left on the main account.
    /// </summary>
    public sealed record Done(long BalanceAfter, long TransactionId, bool Replayed) : MoneyAdjustmentOutcome;

    /// <summary>Refused, and the order says so now: nothing moved.</summary>
    public sealed record Refused(MoneyAdjustmentRefusal Why) : MoneyAdjustmentOutcome;

    /// <summary>The order was not waiting any more (another pass answered it first): nothing done here.</summary>
    public sealed record Gone : MoneyAdjustmentOutcome;

    /// <summary>The key is applied by another intent: the order is marked stuck, nothing compensated (CLAUDE.md rule 3).</summary>
    public sealed record Stuck(long AppliedTransactionId) : MoneyAdjustmentOutcome;

    /// <summary>
    /// An attempt may have committed and the ledger could not tell: the order waits, and the next pass sends it again under the
    /// SAME key (CLAUDE.md rule 10). Never "nothing moved".
    /// </summary>
    public sealed record Unknown(UnknownOutcomeCause Cause) : MoneyAdjustmentOutcome;

    /// <summary>The database could not be used, and nothing of this attempt was applied: the order waits for the next pass.</summary>
    public sealed record Unavailable : MoneyAdjustmentOutcome;
}

/// <summary>
/// Carries out the admin's money adjustments (V475; docs/THIET-KE-NAP-RUT.md §2) in the worker — the process that may post to the
/// ledger; the admin host only writes the orders. Each adjustment is ONE ledger transaction: a <see cref="TransactionKind.CoinIssue"/>
/// between <see cref="AccountKind.CoinIssuance"/> and the player's main account, referenced
/// (<see cref="LedgerReferenceKind.AdminAdjustment"/>, the order's id), keyed <c>admin-adjust:&lt;id&gt;</c> — and the order's row
/// turned done IN that transaction, by a conditional update of an order still to carry out (CLAUDE.md rule 18): the order says
/// done if and only if the coins moved.
/// </summary>
/// <remarks>
/// <para>What is decided, is decided under the locks of the two accounts (<see cref="PostgresLedger.PostWithinLockedAsync"/>,
/// CLAUDE.md rule 11): the main balance as the lock found it says whether coins may be taken; the player's kind is read in the
/// same transaction. A refusal moves nothing and leaves the key unused; the order then says "refused" by a conditional update of
/// its own — so of two passes on one order, one refusing while the other applies, the order never says refused while its coins
/// moved: the applying one's update finds it refused and moves nothing, or the refusing one's finds it done and writes nothing.</para>
/// <para>The ledger's contract decides the rest: an unknown outcome leaves the order waiting, sent again under the SAME key at the
/// next pass (a COMMIT whose answer was lost is then found applied, and its order already says done); an idempotency conflict is a
/// bug, marked stuck and never compensated; anything else says only that this call stopped, and the order waits.</para>
/// </remarks>
public sealed partial class MoneyAdjustmentStore(NpgsqlDataSource dataSource, PostgresLedger ledger, ILogger<MoneyAdjustmentStore> logger)
{
    /// <summary>A person: <c>identity.player_kind</c> 1 (V003) — a human, a test account among them; never a bot (2) or a crowd name (3).</summary>
    public const short PersonKind = 1;

    /// <summary>The most coins one adjustment may move either way (V475's ck_admin_money_adjust_amount; the owner, 2026-11-22).</summary>
    public const long MostAmount = 1_000_000_000_000;

    /// <summary>The key of an order's ledger transaction.</summary>
    public static IdempotencyKey KeyOf(long orderId) =>
        IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"admin-adjust:{orderId}"));

    /// <summary>The orders to carry out, oldest first, <paramref name="limit"/> at the most.</summary>
    public async Task<IReadOnlyList<MoneyAdjustmentOrder>> ReadToCarryOutAsync(int limit, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT a.id, a.player_id, a.amount FROM game.admin_money_adjust AS a WHERE a.status = {(short)MoneyAdjustmentStatus.ToCarryOut} ORDER BY a.id LIMIT $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        var orders = new List<MoneyAdjustmentOrder>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            orders.Add(new MoneyAdjustmentOrder(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2)));
        }

        return orders;
    }

    /// <summary>Carries out one order: see the class.</summary>
    /// <remarks>
    /// The caller's cancellation and any exception the ledger's contract does not name are not caught: they say only that this
    /// call stopped, and the order waits for the next pass.
    /// </remarks>
    public async Task<MoneyAdjustmentOutcome> CarryOutAsync(MoneyAdjustmentOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);

        if (await MainAccountOfAsync(order.PlayerId, cancellationToken).ConfigureAwait(false) is not { } main)
        {
            return await RefuseAsync(order, MoneyAdjustmentRefusal.NoWallet, cancellationToken).ConfigureAwait(false);
        }

        var issuance = await ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, cancellationToken).ConfigureAwait(false);
        var key = KeyOf(order.Id);
        try
        {
            var posted = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.CoinIssue,
                    new LedgerReference(LedgerReferenceKind.AdminAdjustment, order.Id),
                    string.Create(CultureInfo.InvariantCulture, $"admin-adjust|{order.Id}|{order.PlayerId}|{order.Amount}"),
                    [issuance, main],
                    async (context, balances, ct) =>
                    {
                        await using (var who = context.CreateCommand("SELECT p.kind FROM identity.player AS p WHERE p.id = $1"))
                        {
                            who.Parameters.Add(Bigint(order.PlayerId));
                            if (await who.ExecuteScalarAsync(ct).ConfigureAwait(false) is not short kind || kind != PersonKind)
                            {
                                throw new RefusedException(MoneyAdjustmentRefusal.NotAPerson);
                            }
                        }

                        var after = checked(balances[main] + order.Amount);
                        if (after < 0)
                        {
                            throw new RefusedException(MoneyAdjustmentRefusal.ShortOfFunds);
                        }

                        if (after > MoneyLimits.MaxAbsoluteAmount)
                        {
                            throw new RefusedException(MoneyAdjustmentRefusal.AboveTheCeiling);
                        }

                        await using (var done = context.CreateCommand(
                            $"""
                            UPDATE game.admin_money_adjust
                               SET status = {(short)MoneyAdjustmentStatus.Done}, balance_after = $2, done_at = clock_timestamp(), note = NULL
                             WHERE id = $1 AND status = {(short)MoneyAdjustmentStatus.ToCarryOut} AND player_id = $3 AND amount = $4
                            """))
                        {
                            done.Parameters.Add(Bigint(order.Id));
                            done.Parameters.Add(Bigint(after));
                            done.Parameters.Add(Bigint(order.PlayerId));
                            done.Parameters.Add(Bigint(order.Amount));
                            if (await done.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
                            {
                                // Answered by another pass (refused), or not the order this pass read: no coins move.
                                throw new GoneException();
                            }
                        }

                        return (IEnumerable<Posting>)[new Posting(issuance, -order.Amount), new Posting(main, order.Amount)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            var balanceAfter = posted.Entries.Single(entry => entry.Account == main).BalanceAfter;
            var replayed = posted.Status == PostingStatus.AlreadyApplied;
            Log.Done(logger, order.Id, order.PlayerId, order.Amount, balanceAfter, posted.TransactionId, replayed);
            return new MoneyAdjustmentOutcome.Done(balanceAfter, posted.TransactionId, replayed);
        }
        catch (RefusedException refused)
        {
            return await RefuseAsync(order, refused.Why, cancellationToken).ConfigureAwait(false);
        }
        catch (GoneException)
        {
            return new MoneyAdjustmentOutcome.Gone();
        }
        catch (IdempotencyConflictException conflict)
        {
            Log.Conflict(logger, order.Id, key.Value, conflict.AppliedTransactionId);
            var note = string.Create(
                CultureInfo.InvariantCulture,
                $"Khoá {key.Value} đã được một ý định khác dùng (giao dịch sổ cái #{conflict.AppliedTransactionId}): cần người vận hành xem sổ cái.");
            return await AnswerAsync(order.Id, MoneyAdjustmentStatus.Stuck, note, cancellationToken).ConfigureAwait(false)
                ? new MoneyAdjustmentOutcome.Stuck(conflict.AppliedTransactionId)
                : new MoneyAdjustmentOutcome.Gone();
        }
        catch (LedgerOutcomeUnknownException unknown)
        {
            Log.Unknown(logger, order.Id, key.Value, unknown.Cause);
            return new MoneyAdjustmentOutcome.Unknown(unknown.Cause);
        }
        catch (LedgerUnavailableException unavailable)
        {
            Log.Unavailable(logger, unavailable, order.Id);
            return new MoneyAdjustmentOutcome.Unavailable();
        }
    }

    /// <summary>The words an order's refusal shows on the admin page.</summary>
    public static string NoteOf(MoneyAdjustmentRefusal why) => why switch
    {
        MoneyAdjustmentRefusal.NotAPerson => "Từ chối: tài khoản không phải người chơi (bot hoặc tên đám đông).",
        MoneyAdjustmentRefusal.NoWallet => "Từ chối: người chơi không có ví chính.",
        MoneyAdjustmentRefusal.ShortOfFunds => "Từ chối: ví chính không đủ xu để trừ. Không có gì thay đổi.",
        MoneyAdjustmentRefusal.AboveTheCeiling => "Từ chối: số dư sau khi cộng vượt 9.007.199.254.740.991.",
        _ => throw new ArgumentOutOfRangeException(nameof(why), why, "Unknown refusal."),
    };

    private async Task<MoneyAdjustmentOutcome> RefuseAsync(MoneyAdjustmentOrder order, MoneyAdjustmentRefusal why, CancellationToken cancellationToken)
    {
        if (!await AnswerAsync(order.Id, MoneyAdjustmentStatus.Refused, NoteOf(why), cancellationToken).ConfigureAwait(false))
        {
            return new MoneyAdjustmentOutcome.Gone();
        }

        Log.Refused(logger, order.Id, order.PlayerId, order.Amount, why);
        return new MoneyAdjustmentOutcome.Refused(why);
    }

    // An order's end without coins (refused, stuck), on an order still to carry out only (rule 18): false when it was not.
    private async Task<bool> AnswerAsync(long orderId, MoneyAdjustmentStatus status, string note, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.admin_money_adjust
               SET status = $2, note = $3, done_at = clock_timestamp()
             WHERE id = $1 AND status = {(short)MoneyAdjustmentStatus.ToCarryOut}
            """);
        command.Parameters.Add(Bigint(orderId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)status });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = note });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // The player's main account, without opening one: an account opened here would be a main account without a safe.
    private async Task<AccountId?> MainAccountOfAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT a.id FROM ledger.account AS a WHERE a.kind = {(short)AccountKind.PlayerMain} AND a.owner_id = $1 AND a.asset = 1");
        command.Parameters.Add(Bigint(playerId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long id ? new AccountId(id) : null;
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    /// <summary>Thrown by the work to refuse under the lock: rolls the transaction back, the key unused.</summary>
    private sealed class RefusedException(MoneyAdjustmentRefusal why) : Exception($"Refused: {why}.")
    {
        public MoneyAdjustmentRefusal Why { get; } = why;
    }

    /// <summary>Thrown by the work when the order is not waiting any more: rolls the transaction back, no coins move.</summary>
    private sealed class GoneException() : Exception("The order is not waiting any more.");

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "Money adjustment {OrderId} of player {PlayerId}: {Amount} moved, main balance {BalanceAfter} (ledger transaction {TransactionId}, a replay: {Replayed})")]
        public static partial void Done(ILogger logger, long orderId, long playerId, long amount, long balanceAfter, long transactionId, bool replayed);

        [LoggerMessage(Level = LogLevel.Information, Message = "Money adjustment {OrderId} of player {PlayerId} ({Amount}): refused, {Why}; nothing moved")]
        public static partial void Refused(ILogger logger, long orderId, long playerId, long amount, MoneyAdjustmentRefusal why);

        [LoggerMessage(Level = LogLevel.Critical,
            Message = "Money adjustment {OrderId}: key {Key} is applied by another intent (ledger transaction {AppliedTransactionId}); marked stuck, nothing compensated")]
        public static partial void Conflict(ILogger logger, long orderId, string key, long appliedTransactionId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Money adjustment {OrderId}: outcome unknown ({Cause}); the order waits and is sent again under the same key {Key}")]
        public static partial void Unknown(ILogger logger, long orderId, string key, UnknownOutcomeCause cause);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Money adjustment {OrderId}: the database was unavailable, nothing applied; the order waits")]
        public static partial void Unavailable(ILogger logger, Exception exception, long orderId);
    }
}
