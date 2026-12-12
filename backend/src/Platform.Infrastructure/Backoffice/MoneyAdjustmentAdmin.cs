using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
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

/// <summary>The rules a player's request is admitted under (game.money_request_settings, V476), as the admin sets them.</summary>
public sealed record MoneyRequestRules(bool Open, long DepositLeast, long DepositMost, long WithdrawLeast, long WithdrawMost, short PendingMost)
{
    /// <summary>What V476's CHECKs say, said before the database does: each least at least 1 and at most its most, every most within the bound.</summary>
    public bool IsValid =>
        DepositLeast >= 1 && DepositLeast <= DepositMost && DepositMost <= MoneyAdjustmentStore.MostAmount
        && WithdrawLeast >= 1 && WithdrawLeast <= WithdrawMost && WithdrawMost <= MoneyAdjustmentStore.MostAmount
        && PendingMost is >= 1 and <= 20;
}

/// <summary>
/// One bank as the admin sets it (game.money_request_bank, V478; docs/THIET-KE-NAP-RUT.md §8): taking deposits — with the account the
/// deposit screen shows and makes its VietQR from — and withdrawals, and its place in the lists. Texts as they will be stored (trimmed
/// by the caller).
/// </summary>
public sealed record MoneyRequestBankInput(
    string Key, bool DepositOpen, bool WithdrawOpen, string AccountName, string AccountNumber, string BankBranch, string BankNote, short SortOrder)
{
    /// <summary>
    /// What V478's CHECKs say, said first: a bank of the catalog (its icon is shipped); an account number of digits a VietQR carries;
    /// a bank taking deposits has a holder and a number of six digits or more; nothing past its column.
    /// </summary>
    public bool IsValid =>
        BankCatalog.Has(Key)
        && AccountName.Length <= MoneyRequestBanks.MaxAccountName
        && AccountNumber.Length <= VietQr.MostAccountDigits && AccountNumber.All(char.IsAsciiDigit)
        && BankBranch.Length <= MoneyRequestBanks.MaxBranch
        && BankNote.Length <= MoneyRequestBanks.MaxNote
        && SortOrder is >= 0 and <= 999
        && (!DepositOpen || MoneyRequestBanks.IsDepositAccount(AccountName, AccountNumber));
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
    /// addition · -1 coins out: a withdrawal, a taking) when given; <paramref name="before"/> pages back by id. Each order carries its
    /// transaction code (<see cref="WithCodes"/>).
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
        return WithCodes((string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "[]");
    }

    /// <summary>
    /// The amount of order <paramref name="orderId"/> — an admin's order or a player's request — or null when there is none: what the endpoint
    /// reads before a request's approval, whose step-up (B6) depends on it. An amount is never changed once written (V475, V476 grant no
    /// UPDATE of it), so what this reads is what the decision moves.
    /// </summary>
    public async Task<long?> AmountOfAsync(long orderId, CancellationToken cancellationToken)
    {
        var list = await ListAsync(null, orderId, null, 1, cancellationToken).ConfigureAwait(false);
        return JsonNode.Parse(list) is JsonArray { Count: 1 } rows && rows[0] is JsonObject row && row["id"]?.GetValue<long>() == orderId
            ? row["amount"]!.GetValue<long>()
            : null;
    }

    /// <summary>
    /// Each order of a list with "code", its transaction code as the player reads it (<see cref="MoneyCode"/>; the owner, 2026-11-23: the
    /// player never sees the id) — the admin page shows both and finds an order by its code.
    /// </summary>
    internal static string WithCodes(string list)
    {
        if (JsonNode.Parse(list) is not JsonArray rows)
        {
            throw new InvalidOperationException("game.admin_money_adjust_list did not return an array.");
        }

        foreach (var row in rows.OfType<JsonObject>())
        {
            row["code"] = MoneyCode.Of(row["id"]!.GetValue<long>());
        }

        return rows.ToJsonString();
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

    /// <summary>
    /// The rules, how many requests await, and EVERY bank of the catalog with its configuration (V478's game.admin_money_request_settings,
    /// its configured rows merged with <see cref="BankCatalog"/> by <see cref="MoneyRequestBanks.Effective"/> — the order the client lists
    /// them), as JSON. Each bank: key, id, name, bin, its configuration, whether the admin configured it, and who changed it last.
    /// </summary>
    public async Task<string> SettingsAsync(CancellationToken cancellationToken)
    {
        string? text;
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
        await using (var command = new NpgsqlCommand("SELECT game.admin_money_request_settings()::text", connection))
        {
            text = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        }

        if (text is null || JsonNode.Parse(text) is not JsonObject root)
        {
            return "null";
        }

        var rows = (root["banks"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var touched = rows.ToDictionary(row => (string)row["key"]!, StringComparer.Ordinal);
        var effective = MoneyRequestBanks.Effective(rows.Select(row => new MoneyRequestBank(
            (string)row["key"]!, (bool)row["depositOpen"]!, (bool)row["withdrawOpen"]!, (string)row["accountName"]!, (string)row["accountNumber"]!,
            (string)row["bankBranch"]!, (string)row["bankNote"]!, (short)(int)row["sortOrder"]!)));
        root["banks"] = new JsonArray([.. effective.Select(entry =>
        {
            var configured = touched.TryGetValue(entry.Bank.Key, out var row);
            return (JsonNode)new JsonObject
            {
                ["key"] = entry.Bank.Key,
                ["id"] = entry.Bank.Id,
                ["name"] = entry.Bank.Name,
                ["bin"] = entry.Bank.Bin,
                ["depositOpen"] = entry.Config.DepositOpen,
                ["withdrawOpen"] = entry.Config.WithdrawOpen,
                ["accountName"] = entry.Config.AccountName,
                ["accountNumber"] = entry.Config.AccountNumber,
                ["bankBranch"] = entry.Config.BankBranch,
                ["bankNote"] = entry.Config.BankNote,
                ["sortOrder"] = entry.Config.SortOrder,
                ["configured"] = configured,
                ["changedBy"] = configured ? row!["changedBy"]?.DeepClone() : null,
                ["changedAt"] = configured ? row!["changedAt"]?.DeepClone() : null,
            };
        })]);
        return root.ToJsonString();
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
        await using (var set = new NpgsqlCommand("SELECT game.admin_set_money_request_settings($1, $2, $3, $4, $5, $6, $7)", connection, transaction))
        {
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = rules.Open });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = rules.DepositLeast });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = rules.DepositMost });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = rules.WithdrawLeast });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = rules.WithdrawMost });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = rules.PendingMost });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = "admin:" + actorUsername });
            await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "money.request.settings", "money_request_settings", JsonSerializer.Serialize(rules), ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Sets one bank (V478's game.admin_set_money_request_bank: made the first time, replaced after), with an audit row, in one transaction.
    /// False when it is not valid (<see cref="MoneyRequestBankInput.IsValid"/>).
    /// </summary>
    public async Task<bool> SetBankAsync(MoneyRequestBankInput bank, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentNullException.ThrowIfNull(actorUsername);
        if (!bank.IsValid)
        {
            return false;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var set = new NpgsqlCommand("SELECT game.admin_set_money_request_bank($1, $2, $3, $4, $5, $6, $7, $8, $9)", connection, transaction))
        {
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = bank.Key });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = bank.DepositOpen });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = bank.WithdrawOpen });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = bank.AccountName });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = bank.AccountNumber });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = bank.BankBranch });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = bank.BankNote });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = bank.SortOrder });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = "admin:" + actorUsername });
            await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "money.request.bank", "money_request_bank:" + bank.Key, JsonSerializer.Serialize(bank), ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    private static NpgsqlParameter Nullable(long? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value.HasValue ? value.Value : DBNull.Value };

    private static NpgsqlParameter NullableSmallint(short? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value.HasValue ? value.Value : DBNull.Value };
}
