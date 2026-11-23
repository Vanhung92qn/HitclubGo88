using System.Globalization;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Lobby;

namespace Platform.Infrastructure.MoneyAdjustments;

/// <summary>Where a money adjustment came from (<c>game.admin_money_adjust.source</c>, V475).</summary>
public enum MoneyAdjustmentSource : short
{
    /// <summary>The admin added or took coins directly: one step, carried out at once.</summary>
    AdminDirect = 1,

    /// <summary>A player asked for it from the client, and an admin decides (phase 2, V476).</summary>
    PlayerRequest = 2,
}

/// <summary>Where a money adjustment stands (<c>game.admin_money_adjust.status</c>, V475).</summary>
public enum MoneyAdjustmentStatus : short
{
    /// <summary>A player's request waiting for an admin's decision (phase 2). A withdrawal's coins are held already.</summary>
    AwaitingApproval = 0,

    /// <summary>To carry out: the worker moves the coins (an admin's order, or a request once decided).</summary>
    ToCarryOut = 1,

    /// <summary>Carried out: the coins moved, in the ledger transaction that wrote this status.</summary>
    Done = 2,

    /// <summary>Refused: nothing moved — or, for a withdrawal request, its held coins went back; the note says why.</summary>
    Refused = 3,

    /// <summary>Its key is applied by another intent, or its hold is not what it asked: nothing is done about it but by an operator.</summary>
    Stuck = 4,
}

/// <summary>An admin's decision on a player's request (<c>game.admin_money_adjust.decision</c>, V476).</summary>
public enum MoneyRequestDecision : short
{
    Approved = 1,
    Refused = 2,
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

/// <summary>One adjustment to carry out, as the worker read it: an admin's order, or a player's request once decided.</summary>
public sealed record MoneyAdjustmentOrder(
    long Id, long PlayerId, long Amount, MoneyAdjustmentSource Source = MoneyAdjustmentSource.AdminDirect, MoneyRequestDecision? Decision = null);

/// <summary>What carrying out an adjustment came to.</summary>
public abstract record MoneyAdjustmentOutcome
{
    /// <summary>
    /// Done: the coins moved — by this call, or by an earlier attempt under the same key (<paramref name="Replayed"/>).
    /// <paramref name="BalanceAfter"/> is the main account's balance the order records.
    /// </summary>
    public sealed record Done(long BalanceAfter, long TransactionId, bool Replayed) : MoneyAdjustmentOutcome;

    /// <summary>A refused withdrawal request: its held coins went back to the main account, and the order says refused.</summary>
    public sealed record Returned(long TransactionId, bool Replayed) : MoneyAdjustmentOutcome;

    /// <summary>Refused, and the order says so now: nothing moved.</summary>
    public sealed record Refused(MoneyAdjustmentRefusal Why) : MoneyAdjustmentOutcome;

    /// <summary>The order was not waiting any more (another pass answered it first): nothing done here.</summary>
    public sealed record Gone : MoneyAdjustmentOutcome;

    /// <summary>
    /// Marked stuck, nothing compensated: its key is applied by another intent (CLAUDE.md rule 3; <paramref name="AppliedTransactionId"/>),
    /// or its hold does not hold what it asked (0: no transaction to name).
    /// </summary>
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
/// Carries out the money adjustments (V475, V476; docs/THIET-KE-NAP-RUT.md §2, §4) in the worker — the process that may post to the
/// ledger; the admin host only writes orders and decisions. Each is ONE ledger transaction referenced
/// (<see cref="LedgerReferenceKind.AdminAdjustment"/>, the order's id), with the order's row answered IN that transaction by a conditional
/// update of an order still to carry out (CLAUDE.md rule 18): the order says done if and only if the coins moved.
/// <list type="bullet">
/// <item>An admin's order, or an approved deposit request: a <see cref="TransactionKind.CoinIssue"/> between
///   <see cref="AccountKind.CoinIssuance"/> and the player's main account, keyed <c>admin-adjust:&lt;id&gt;</c>.</item>
/// <item>An approved withdrawal request: its held coins out of circulation, a <see cref="TransactionKind.CoinIssue"/> from the request's
///   <see cref="AccountKind.MoneyRequestHold"/> into <see cref="AccountKind.CoinIssuance"/>, keyed <c>admin-adjust:&lt;id&gt;</c>.</item>
/// <item>A refused withdrawal request: its held coins back, a <see cref="TransactionKind.Transfer"/> from the hold into the player's main
///   account, keyed <c>money-request:&lt;id&gt;:return</c>.</item>
/// </list>
/// </summary>
/// <remarks>
/// <para>What is decided, is decided under the locks of the accounts (<see cref="PostgresLedger.PostWithinLockedAsync"/>, CLAUDE.md rule
/// 11): the main balance as the lock found it says whether coins may be taken; the player's kind is read in the same transaction; a hold
/// must hold exactly what its request asked, or nothing is paid out of it and the order is marked stuck (CLAUDE.md rule 16). A refusal
/// moves nothing and leaves the key unused; the order then says "refused" by a conditional update of its own — so of two passes on one
/// order, one refusing while the other applies, the order never says refused while its coins moved.</para>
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

    /// <summary>The key of an order's coin issue (its coins issued, or a withdrawal request's held coins taken out of circulation).</summary>
    public static IdempotencyKey KeyOf(long orderId) =>
        IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"admin-adjust:{orderId}"));

    /// <summary>The key of a refused withdrawal request's held coins given back.</summary>
    public static IdempotencyKey ReturnKeyOf(long orderId) =>
        IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"money-request:{orderId}:return"));

    /// <summary>The orders to carry out, oldest first, <paramref name="limit"/> at the most.</summary>
    public async Task<IReadOnlyList<MoneyAdjustmentOrder>> ReadToCarryOutAsync(int limit, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT a.id, a.player_id, a.amount, a.source, a.decision FROM game.admin_money_adjust AS a WHERE a.status = {(short)MoneyAdjustmentStatus.ToCarryOut} ORDER BY a.id LIMIT $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        var orders = new List<MoneyAdjustmentOrder>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            orders.Add(new MoneyAdjustmentOrder(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetInt64(2),
                (MoneyAdjustmentSource)reader.GetInt16(3),
                await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : (MoneyRequestDecision)reader.GetInt16(4)));
        }

        return orders;
    }

    /// <summary>Carries out one order: see the class.</summary>
    /// <remarks>
    /// The caller's cancellation and any exception the ledger's contract does not name are not caught: they say only that this
    /// call stopped, and the order waits for the next pass.
    /// </remarks>
    public Task<MoneyAdjustmentOutcome> CarryOutAsync(MoneyAdjustmentOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.Source == MoneyAdjustmentSource.PlayerRequest)
        {
            return (order.Amount < 0, order.Decision) switch
            {
                (true, MoneyRequestDecision.Approved) => SettleHoldAsync(order, giveBack: false, cancellationToken),
                (true, MoneyRequestDecision.Refused) => SettleHoldAsync(order, giveBack: true, cancellationToken),
                (false, MoneyRequestDecision.Approved) => MoveMainAsync(order, cancellationToken),
                // A refused deposit request ends when it is refused (V476's ck_admin_money_adjust_refused_request): never here.
                _ => StuckAsync(order, 0, "Yêu cầu ở trạng thái chờ thực hiện mà không có quyết định hợp lệ: cần người vận hành xem.", cancellationToken),
            };
        }

        return MoveMainAsync(order, cancellationToken);
    }

    // An admin's order or an approved deposit: coin_issuance <-> the player's main account.
    private async Task<MoneyAdjustmentOutcome> MoveMainAsync(MoneyAdjustmentOrder order, CancellationToken cancellationToken)
    {
        // The credit mail's transaction code, made BEFORE the money transaction: inside it nothing of the mail may throw (a pure function
        // of the id, which throws only for an id no order has).
        var code = MoneyCode.Of(order.Id);
        if (await MainAccountOfAsync(order.PlayerId, cancellationToken).ConfigureAwait(false) is not { } main)
        {
            return await RefuseAsync(order, MoneyAdjustmentRefusal.NoWallet, cancellationToken).ConfigureAwait(false);
        }

        var issuance = await ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, cancellationToken).ConfigureAwait(false);
        return await PostAsync(
                order,
                KeyOf(order.Id),
                ct => ledger.PostWithinLockedAsync(
                    KeyOf(order.Id),
                    TransactionKind.CoinIssue,
                    new LedgerReference(LedgerReferenceKind.AdminAdjustment, order.Id),
                    string.Create(CultureInfo.InvariantCulture, $"admin-adjust|{order.Id}|{order.PlayerId}|{order.Amount}"),
                    [issuance, main],
                    async (context, balances, inner) =>
                    {
                        await using (var who = context.CreateCommand("SELECT p.kind FROM identity.player AS p WHERE p.id = $1"))
                        {
                            who.Parameters.Add(Bigint(order.PlayerId));
                            if (await who.ExecuteScalarAsync(inner).ConfigureAwait(false) is not short kind || kind != PersonKind)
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

                        await AnswerInTransactionAsync(context, order, MoneyAdjustmentStatus.Done, after, inner).ConfigureAwait(false);

                        // Coins IN (an admin's cộng or an approved deposit): a mail to the player, in THIS money transaction (outbox with
                        // the entries, CLAUDE.md rule 6) so it is written exactly once with the coins — a replay runs no work, so never
                        // twice. No NOTIFY here (a cluster-wide lock at COMMIT, lesson P1): the player's bell is woken after the commit.
                        // Not on a taking (amount < 0): the owner, 2026-11-23.
                        if (order.Amount > 0)
                        {
                            await InsertCreditMailAsync(context, order, code, after, inner).ConfigureAwait(false);
                        }

                        return (IEnumerable<Posting>)[new Posting(issuance, -order.Amount), new Posting(main, order.Amount)];
                    },
                    ct),
                async posted =>
                {
                    var balanceAfter = posted.Entries.Single(entry => entry.Account == main).BalanceAfter;
                    var replayed = posted.Status == PostingStatus.AlreadyApplied;
                    Log.Done(logger, order.Id, order.PlayerId, order.Amount, balanceAfter, posted.TransactionId, replayed);

                    // After the commit (the money connection is released): wake the player's lobbies so the bell lights now. Best effort —
                    // the mail is already written, and a lobby reads its badge at the next LogIn or bus reconnect if this is lost. A replay
                    // wrote no new mail, so it needs no wake.
                    if (order.Amount > 0 && !replayed)
                    {
                        await WakeInboxAsync(order.PlayerId, cancellationToken).ConfigureAwait(false);
                    }

                    return (MoneyAdjustmentOutcome)new MoneyAdjustmentOutcome.Done(balanceAfter, posted.TransactionId, replayed);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>
    /// The mail a coins-in order sends the player, with its transaction code (<see cref="MoneyCode"/>): a deposit request reads "nạp tiền
    /// thành công", an admin's own addition "cộng tiền" (the owner, 2026-11-23). "tiền", never "xu"; no word of an approval ("duyệt").
    /// </summary>
    public static (string Title, string Content) CreditMail(MoneyAdjustmentSource source, string code, long amount, long balanceAfter)
    {
        var money = amount.ToString("#,0", Vietnamese);
        var balance = balanceAfter.ToString("#,0", Vietnamese);
        return source == MoneyAdjustmentSource.PlayerRequest
            ? ("Nạp tiền thành công", $"Yêu cầu nạp {money}đ của bạn đã thành công. Mã giao dịch: {code}. Số dư hiện tại: {balance}đ. Chúc bạn chơi vui vẻ!")
            : ("Cộng tiền thành công", $"Tài khoản của bạn vừa được cộng {money}đ. Mã giao dịch: {code}. Số dư hiện tại: {balance}đ. Chúc bạn chơi vui vẻ!");
    }

    // The credit mail, written in the money transaction (the work runs as platform_app, which may INSERT lobby.mail — V035).
    private static async Task InsertCreditMailAsync(
        LedgerTransactionContext context, MoneyAdjustmentOrder order, string code, long balanceAfter, CancellationToken cancellationToken)
    {
        var (title, content) = CreditMail(order.Source, code, order.Amount, balanceAfter);
        await using var mail = context.CreateCommand(
            "INSERT INTO lobby.mail (player_id, sender, title, content, sent_by) VALUES ($1, $2, $3, $4, $5)");
        mail.Parameters.Add(Bigint(order.PlayerId));
        mail.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = LobbyMailbox.SystemSender });
        mail.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = title });
        mail.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = content });
        mail.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = LobbyMailbox.SystemSender });
        await mail.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    // Wake the player's lobbies after the mail's commit: a tiny transaction of its own (NOT the money one), its errors swallowed.
    private async Task WakeInboxAsync(long playerId, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await LobbyBadges.TellAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The mail is written; a lobby reads its badge at the next LogIn or bus reconnect.
            Log.InboxNotWoken(logger, ex, playerId);
        }
    }

    // A decided withdrawal request: its hold out of circulation (approved) or back to the main account (refused).
    private async Task<MoneyAdjustmentOutcome> SettleHoldAsync(MoneyAdjustmentOrder order, bool giveBack, CancellationToken cancellationToken)
    {
        var main = await MainAccountOfAsync(order.PlayerId, cancellationToken).ConfigureAwait(false);
        var hold = await HoldOfAsync(order.Id, cancellationToken).ConfigureAwait(false);
        if (main is not { } m || hold is not { } h)
        {
            return await StuckAsync(order, 0, "Không tìm thấy ví chính hoặc khoản giữ của yêu cầu rút: cần người vận hành xem sổ cái.", cancellationToken)
                .ConfigureAwait(false);
        }

        var held = -order.Amount;
        var issuance = await ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, cancellationToken).ConfigureAwait(false);
        var key = giveBack ? ReturnKeyOf(order.Id) : KeyOf(order.Id);
        long balanceAfter = 0;
        return await PostAsync(
                order,
                key,
                ct => ledger.PostWithinLockedAsync(
                    key,
                    giveBack ? TransactionKind.Transfer : TransactionKind.CoinIssue,
                    new LedgerReference(LedgerReferenceKind.AdminAdjustment, order.Id),
                    string.Create(CultureInfo.InvariantCulture, $"money-request|{order.Id}|{order.PlayerId}|{order.Amount}|{(giveBack ? "return" : "take")}"),
                    giveBack ? [m, h] : [m, h, issuance],
                    async (context, balances, inner) =>
                    {
                        // Fail closed (rule 16): a hold that does not hold exactly what its request asked pays nothing out.
                        if (balances[h] != held)
                        {
                            throw new HoldMismatchException(balances[h]);
                        }

                        balanceAfter = giveBack ? checked(balances[m] + held) : balances[m];
                        await AnswerInTransactionAsync(
                                context, order, giveBack ? MoneyAdjustmentStatus.Refused : MoneyAdjustmentStatus.Done, giveBack ? null : balanceAfter, inner)
                            .ConfigureAwait(false);
                        return giveBack
                            ? (IEnumerable<Posting>)[new Posting(h, -held), new Posting(m, held)]
                            : [new Posting(h, -held), new Posting(issuance, held)];
                    },
                    ct),
                async posted =>
                {
                    var replayed = posted.Status == PostingStatus.AlreadyApplied;
                    if (giveBack)
                    {
                        Log.Returned(logger, order.Id, order.PlayerId, held, posted.TransactionId, replayed);
                        return new MoneyAdjustmentOutcome.Returned(posted.TransactionId, replayed);
                    }

                    // A replay ran no work: the order holds what the first attempt wrote.
                    var recorded = replayed ? await BalanceAfterOfAsync(order.Id, cancellationToken).ConfigureAwait(false) : balanceAfter;
                    Log.Done(logger, order.Id, order.PlayerId, order.Amount, recorded, posted.TransactionId, replayed);
                    return new MoneyAdjustmentOutcome.Done(recorded, posted.TransactionId, replayed);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    // One posting and what the ledger's contract says of it.
    private async Task<MoneyAdjustmentOutcome> PostAsync(
        MoneyAdjustmentOrder order,
        IdempotencyKey key,
        Func<CancellationToken, Task<PostingResult>> post,
        Func<PostingResult, Task<MoneyAdjustmentOutcome>> posted,
        CancellationToken cancellationToken)
    {
        try
        {
            return await posted(await post(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch (RefusedException refused)
        {
            return await RefuseAsync(order, refused.Why, cancellationToken).ConfigureAwait(false);
        }
        catch (GoneException)
        {
            return new MoneyAdjustmentOutcome.Gone();
        }
        catch (HoldMismatchException mismatch)
        {
            Log.HoldMismatch(logger, order.Id, -order.Amount, mismatch.Held);
            return await StuckAsync(
                    order,
                    0,
                    string.Create(CultureInfo.InvariantCulture, $"Khoản giữ của yêu cầu đang có {mismatch.Held}, không phải {-order.Amount}: không chi gì, cần người vận hành xem sổ cái."),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (IdempotencyConflictException conflict)
        {
            Log.Conflict(logger, order.Id, key.Value, conflict.AppliedTransactionId);
            return await StuckAsync(
                    order,
                    conflict.AppliedTransactionId,
                    string.Create(CultureInfo.InvariantCulture, $"Khoá {key.Value} đã được một ý định khác dùng (giao dịch sổ cái #{conflict.AppliedTransactionId}): cần người vận hành xem sổ cái."),
                    cancellationToken)
                .ConfigureAwait(false);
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
        MoneyAdjustmentRefusal.ShortOfFunds => "Từ chối: ví chính không đủ tiền để trừ. Không có gì thay đổi.",
        MoneyAdjustmentRefusal.AboveTheCeiling => "Từ chối: số dư sau khi cộng vượt 9.007.199.254.740.991.",
        _ => throw new ArgumentOutOfRangeException(nameof(why), why, "Unknown refusal."),
    };

    // The order answered in the ledger transaction: one row, still to carry out, as this pass read it — or no coins move.
    private static async Task AnswerInTransactionAsync(
        LedgerTransactionContext context, MoneyAdjustmentOrder order, MoneyAdjustmentStatus status, long? balanceAfter, CancellationToken cancellationToken)
    {
        await using var update = context.CreateCommand(
            $"""
            UPDATE game.admin_money_adjust
               SET status = $2, balance_after = $3, done_at = clock_timestamp()
             WHERE id = $1 AND status = {(short)MoneyAdjustmentStatus.ToCarryOut} AND player_id = $4 AND amount = $5 AND decision IS NOT DISTINCT FROM $6
            """);
        update.Parameters.Add(Bigint(order.Id));
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)status });
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = balanceAfter.HasValue ? balanceAfter.Value : DBNull.Value });
        update.Parameters.Add(Bigint(order.PlayerId));
        update.Parameters.Add(Bigint(order.Amount));
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = order.Decision is { } d ? (short)d : DBNull.Value });
        if (await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            // Answered by another pass (refused, stuck), or not the order this pass read: no coins move.
            throw new GoneException();
        }
    }

    private async Task<MoneyAdjustmentOutcome> RefuseAsync(MoneyAdjustmentOrder order, MoneyAdjustmentRefusal why, CancellationToken cancellationToken)
    {
        if (!await AnswerAsync(order.Id, MoneyAdjustmentStatus.Refused, NoteOf(why), cancellationToken).ConfigureAwait(false))
        {
            return new MoneyAdjustmentOutcome.Gone();
        }

        Log.Refused(logger, order.Id, order.PlayerId, order.Amount, why);
        return new MoneyAdjustmentOutcome.Refused(why);
    }

    private async Task<MoneyAdjustmentOutcome> StuckAsync(MoneyAdjustmentOrder order, long appliedTransactionId, string note, CancellationToken cancellationToken) =>
        await AnswerAsync(order.Id, MoneyAdjustmentStatus.Stuck, note, cancellationToken).ConfigureAwait(false)
            ? new MoneyAdjustmentOutcome.Stuck(appliedTransactionId)
            : new MoneyAdjustmentOutcome.Gone();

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

    // A withdrawal request's hold, without opening one: the request's own transaction opened it with its coins.
    private async Task<AccountId?> HoldOfAsync(long orderId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT a.id FROM ledger.account AS a WHERE a.kind = {(short)AccountKind.MoneyRequestHold} AND a.owner_id = $1 AND a.asset = 1");
        command.Parameters.Add(Bigint(orderId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long id ? new AccountId(id) : null;
    }

    private async Task<long> BalanceAfterOfAsync(long orderId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT a.balance_after FROM game.admin_money_adjust AS a WHERE a.id = $1");
        command.Parameters.Add(Bigint(orderId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long balance ? balance : 0;
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    /// <summary>Thrown by the work to refuse under the lock: rolls the transaction back, the key unused.</summary>
    private sealed class RefusedException(MoneyAdjustmentRefusal why) : Exception($"Refused: {why}.")
    {
        public MoneyAdjustmentRefusal Why { get; } = why;
    }

    /// <summary>Thrown by the work when the order is not waiting any more: rolls the transaction back, no coins move.</summary>
    private sealed class GoneException() : Exception("The order is not waiting any more.");

    /// <summary>Thrown by the work when a hold does not hold what its request asked: rolls back, nothing paid out of it.</summary>
    private sealed class HoldMismatchException(long held) : Exception($"The hold holds {held}.")
    {
        public long Held { get; } = held;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "Money adjustment {OrderId} of player {PlayerId}: {Amount} moved, main balance {BalanceAfter} (ledger transaction {TransactionId}, a replay: {Replayed})")]
        public static partial void Done(ILogger logger, long orderId, long playerId, long amount, long balanceAfter, long transactionId, bool replayed);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Money request {OrderId} of player {PlayerId}: refused, its held {Held} given back (ledger transaction {TransactionId}, a replay: {Replayed})")]
        public static partial void Returned(ILogger logger, long orderId, long playerId, long held, long transactionId, bool replayed);

        [LoggerMessage(Level = LogLevel.Information, Message = "Money adjustment {OrderId} of player {PlayerId} ({Amount}): refused, {Why}; nothing moved")]
        public static partial void Refused(ILogger logger, long orderId, long playerId, long amount, MoneyAdjustmentRefusal why);

        [LoggerMessage(Level = LogLevel.Critical,
            Message = "Money adjustment {OrderId}: key {Key} is applied by another intent (ledger transaction {AppliedTransactionId}); marked stuck, nothing compensated")]
        public static partial void Conflict(ILogger logger, long orderId, string key, long appliedTransactionId);

        [LoggerMessage(Level = LogLevel.Critical,
            Message = "Money request {OrderId}: its hold holds {Held}, not the {Asked} it asked; nothing paid out of it, marked stuck")]
        public static partial void HoldMismatch(ILogger logger, long orderId, long asked, long held);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Money adjustment {OrderId}: outcome unknown ({Cause}); the order waits and is sent again under the same key {Key}")]
        public static partial void Unknown(ILogger logger, long orderId, string key, UnknownOutcomeCause cause);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Money adjustment {OrderId}: the database was unavailable, nothing applied; the order waits")]
        public static partial void Unavailable(ILogger logger, Exception exception, long orderId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Credit mail written for player {PlayerId}, but its lobbies were not woken; the bell lights at the next LogIn or reconnect")]
        public static partial void InboxNotWoken(ILogger logger, Exception exception, long playerId);
    }
}
