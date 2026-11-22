using System.Net;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.MoneyAdjustments;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What an admin's money adjustment order came to at the admin host.</summary>
public enum MoneyAdjustmentOrderResult
{
    /// <summary>The order is written (or was, by the same request with the same content): the worker carries it out.</summary>
    Ordered,

    /// <summary>No such player.</summary>
    NotFound,

    /// <summary>The player is not a person (a bot, a crowd name): the owner's rule, 2026-11-22.</summary>
    NotAPerson,

    /// <summary>The request id is an order already, with another content (CLAUDE.md rule 3): nothing written.</summary>
    Conflict,
}

/// <summary>An order's result and, when written, its id — the page then asks the order until the worker answered it.</summary>
public sealed record MoneyAdjustmentOrdered(MoneyAdjustmentOrderResult Result, long? OrderId);

/// <summary>What an admin's decision on a player's request came to (V476).</summary>
public enum MoneyRequestDecideResult
{
    /// <summary>Decided: a refused deposit request ends here; anything else goes to the worker.</summary>
    Decided,

    /// <summary>The request awaits no decision (decided already, not a request, no such request): nothing written.</summary>
    NotAwaiting,
}

/// <summary>
/// The rules a player's request is admitted under, and the bank the deposit screen shows (game.money_request_settings, V476, V477), as
/// the admin sets them. The bank's texts are as they will be stored — trimmed by the caller.
/// </summary>
public sealed record MoneyRequestRules(
    bool Open, long DepositLeast, long DepositMost, long WithdrawLeast, long WithdrawMost, short PendingMost,
    string BankKey, string AccountName, string AccountNumber, string BankBranch, string BankNote)
{
    /// <summary>
    /// What V476/V477's CHECKs say, said before the database does: each least at least 1 and at most its most, every most within the
    /// bound; the bank one of the catalog, its holder and number not empty, nothing past its column.
    /// </summary>
    public bool IsValid =>
        DepositLeast >= 1 && DepositLeast <= DepositMost && DepositMost <= MoneyAdjustmentStore.MostAmount
        && WithdrawLeast >= 1 && WithdrawLeast <= WithdrawMost && WithdrawMost <= MoneyAdjustmentStore.MostAmount
        && PendingMost is >= 1 and <= 20
        && BankCatalog.Has(BankKey)
        && AccountName.Length is >= 1 and <= 60
        && AccountNumber.Length is >= 1 and <= 40
        && BankBranch.Length <= 60
        && BankNote.Length <= 200;
}

/// <summary>
/// The admin's money adjustments of a person's main account (V475; docs/THIET-KE-NAP-RUT.md §2), connected as backoffice_app: the
/// order written through <c>game.admin_order_money_adjust</c> (SECURITY DEFINER, money_adjuster) with its audit row, in one
/// transaction; the orders read through <c>game.admin_money_adjust_list</c> (admin_board_reader). The admin host moves no coin:
/// the worker carries the order out (<see cref="MoneyAdjustmentStore"/>), and the page asks the order until it is answered.
/// </summary>
public sealed class MoneyAdjustmentAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>The longest reason (V475's ck_admin_money_adjust_reason).</summary>
    public const int MaxReasonLength = 200;

    /// <summary>Orders a page of the list shows at the most (the read function's own bound).</summary>
    public const int MaxPageSize = 200;

    /// <summary>
    /// Orders <paramref name="amount"/> coins added to (positive) or taken from (negative) the person's main account. The same
    /// <paramref name="requestId"/> with the same content is the same order; with another content, <see cref="MoneyAdjustmentOrderResult.Conflict"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The amount is 0 or beyond the bound, or the reason is empty or too long: the caller's checks.</exception>
    public async Task<MoneyAdjustmentOrdered> OrderAsync(
        Guid requestId,
        long playerId,
        long amount,
        string reason,
        long actorUserId,
        string actorUsername,
        IPAddress? ip,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reason);
        ArgumentNullException.ThrowIfNull(actorUsername);
        if (amount == 0 || amount is > MoneyAdjustmentStore.MostAmount or < -MoneyAdjustmentStore.MostAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "An adjustment moves 1 to 1.000.000.000.000 coins either way.");
        }

        if (reason.Length is 0 or > MaxReasonLength)
        {
            throw new ArgumentException("A reason has 1 to 200 characters.", nameof(reason));
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var who = new NpgsqlCommand("SELECT p.kind FROM identity.player AS p WHERE p.id = $1", connection, transaction))
        {
            who.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
            switch (await who.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))
            {
                case null or DBNull:
                    return new MoneyAdjustmentOrdered(MoneyAdjustmentOrderResult.NotFound, null);
                case short kind when kind != MoneyAdjustmentStore.PersonKind:
                    return new MoneyAdjustmentOrdered(MoneyAdjustmentOrderResult.NotAPerson, null);
            }
        }

        long orderId;
        await using (var order = new NpgsqlCommand("SELECT game.admin_order_money_adjust($1, $2, $3, $4, $5)", connection, transaction))
        {
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = requestId });
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = amount });
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = reason });
            order.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = "admin:" + actorUsername });
            try
            {
                orderId = (long)(await order.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
            }
            catch (PostgresException ex) when (ex.SqlState == "ADJ01")
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return new MoneyAdjustmentOrdered(MoneyAdjustmentOrderResult.Conflict, null);
            }
        }

        var detail = JsonSerializer.Serialize(new { orderId, requestId, amount, reason });
        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "player.money.adjust", "player:" + playerId, detail, ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new MoneyAdjustmentOrdered(MoneyAdjustmentOrderResult.Ordered, orderId);
    }

    /// <summary>
    /// The newest orders and requests, as JSON (an array, newest first): of one player, or the one order <paramref name="orderId"/>, or
    /// all — of one <paramref name="source"/>, one <paramref name="status"/> and one <paramref name="direction"/> (1 coins in: a deposit, an
    /// addition · -1 coins out: a withdrawal, a taking) when given; <paramref name="before"/> pages back by id.
    /// </summary>
    public async Task<string> ListAsync(
        long? playerId, long? orderId, long? before, int limit, CancellationToken cancellationToken, short? source = null, short? status = null,
        short? direction = null)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.admin_money_adjust_list($1, $2, $3, $4, $5, $6, $7)::text", connection);
        command.Parameters.Add(Nullable(playerId));
        command.Parameters.Add(Nullable(orderId));
        command.Parameters.Add(Nullable(before));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = Math.Clamp(limit, 1, MaxPageSize) });
        command.Parameters.Add(NullableSmallint(source));
        command.Parameters.Add(NullableSmallint(status));
        command.Parameters.Add(NullableSmallint(direction));
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "[]";
    }

    /// <summary>
    /// An admin's decision on a player's request awaiting one (V476): approved, or refused with <paramref name="note"/> (required: the
    /// player reads it). A conditional update in the database (rule 18), with its audit row, in one transaction. The coins move in the
    /// worker; a refused deposit request ends here.
    /// </summary>
    /// <exception cref="ArgumentException">A refusal without a note, or a note too long: the caller's checks.</exception>
    public async Task<MoneyRequestDecideResult> DecideAsync(
        long orderId, bool approve, string? note, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actorUsername);
        if ((!approve && string.IsNullOrEmpty(note)) || note is { Length: > MaxReasonLength })
        {
            throw new ArgumentException("A refusal says why, in 1 to 200 characters.", nameof(note));
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        short? status;
        await using (var decide = new NpgsqlCommand("SELECT game.admin_decide_money_request($1, $2, $3, $4)", connection, transaction))
        {
            decide.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = orderId });
            decide.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = approve });
            decide.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = string.IsNullOrEmpty(note) ? DBNull.Value : note });
            decide.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = "admin:" + actorUsername });
            status = await decide.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is short decided ? decided : null;
        }

        if (status is null)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return MoneyRequestDecideResult.NotAwaiting;
        }

        var detail = JsonSerializer.Serialize(new { orderId, approve, note, status });
        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "money.request.decide", "money_adjust:" + orderId, detail, ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return MoneyRequestDecideResult.Decided;
    }

    /// <summary>The rules and how many requests await, as JSON (V476's game.admin_money_request_settings).</summary>
    public async Task<string> SettingsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.admin_money_request_settings()::text", connection);
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>Sets the rules, with an audit row, in one transaction. False when they are not valid (<see cref="MoneyRequestRules.IsValid"/>).</summary>
    public async Task<bool> SetSettingsAsync(MoneyRequestRules rules, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(actorUsername);
        if (!rules.IsValid)
        {
            return false;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var set = new NpgsqlCommand(
            "SELECT game.admin_set_money_request_settings($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12)", connection, transaction))
        {
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = rules.Open });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = rules.DepositLeast });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = rules.DepositMost });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = rules.WithdrawLeast });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = rules.WithdrawMost });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = rules.PendingMost });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = rules.BankKey });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = rules.AccountName });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = rules.AccountNumber });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = rules.BankBranch });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = rules.BankNote });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = "admin:" + actorUsername });
            await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "money.request.settings", "money_request_settings", JsonSerializer.Serialize(rules), ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    private static NpgsqlParameter Nullable(long? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value.HasValue ? value.Value : DBNull.Value };

    private static NpgsqlParameter NullableSmallint(short? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value.HasValue ? value.Value : DBNull.Value };
}
