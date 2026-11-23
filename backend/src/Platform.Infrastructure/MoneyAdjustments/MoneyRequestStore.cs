using System.Globalization;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.MoneyAdjustments;

/// <summary>Why a player's request was not taken: nothing written, nothing held.</summary>
public enum MoneyRequestRefusal
{
    /// <summary>The admin closed the requests (game.money_request_settings.open), or the rules could not be read: closed (rule 16).</summary>
    Closed,

    /// <summary>Not a person (a bot, a crowd name).</summary>
    NotAPerson,

    /// <summary>No main account.</summary>
    NoWallet,

    /// <summary>Below the direction's least (<see cref="MoneyRequestOutcome.Refused.Bound"/>).</summary>
    BelowLeast,

    /// <summary>Above the direction's most (<see cref="MoneyRequestOutcome.Refused.Bound"/>).</summary>
    AboveMost,

    /// <summary>As many requests of the direction awaiting as the rules allow (<see cref="MoneyRequestOutcome.Refused.Bound"/>).</summary>
    TooManyAwaiting,

    /// <summary>A withdrawal of more than the main account holds: the ledger's non-negative rule refused its hold.</summary>
    ShortOfFunds,

    /// <summary>The bank the player chose does not take this direction now (game.money_request_bank, V478), or is off the catalog.</summary>
    BankClosed,
}

/// <summary>What a player's request came to.</summary>
public abstract record MoneyRequestOutcome
{
    /// <summary>Written, awaiting the admin's decision — a withdrawal's coins held. <paramref name="Id"/> is the order's.</summary>
    public sealed record Requested(long Id) : MoneyRequestOutcome;

    /// <summary>Not taken: nothing written, nothing held. <paramref name="Bound"/> is the rule's number when it has one.</summary>
    public sealed record Refused(MoneyRequestRefusal Why, long Bound = 0) : MoneyRequestOutcome;

    /// <summary>
    /// It may have been written, and nobody could tell (a COMMIT without an answer): the client's history and the balance pushed to the
    /// lobby say what happened. Never "nothing written".
    /// </summary>
    public sealed record Unknown : MoneyRequestOutcome;

    /// <summary>The database could not be used, and nothing of the request was written.</summary>
    public sealed record Unavailable : MoneyRequestOutcome;
}

/// <summary>What the player typed in the client's slip, kept for the admin: the sender or the account holder, an account number, a note.</summary>
public sealed record MoneyRequestSlip(string? Name, string? Number, string? Code);

/// <summary>One request as the client's history shows it, with the bank it chose (V478).</summary>
public sealed record MoneyRequestLine(
    long Id, long Amount, MoneyAdjustmentStatus Status, MoneyRequestDecision? Decision, DateTimeOffset CreatedAt, string? Note, MoneyRequestSlip Slip,
    string? BankKey = null);

/// <summary>
/// One bank as the admin configured it (game.money_request_bank, V478): whether it takes deposits — with the account the deposit screen
/// shows — and withdrawals, and where it stands in the lists.
/// </summary>
public sealed record MoneyRequestBank(
    string Key, bool DepositOpen, bool WithdrawOpen, string AccountName, string AccountNumber, string BankBranch, string BankNote, short SortOrder);

/// <summary>A bank of the catalog with its configuration: its row, or the catalog's defaults when the admin never touched it.</summary>
public sealed record ConfiguredBank(Bank Bank, MoneyRequestBank Config);

/// <summary>The banks as the cashier and the admin page see them (V478).</summary>
public static class MoneyRequestBanks
{
    /// <summary>The longest account holder, branch and note (V478's CHECKs).</summary>
    public const int MaxAccountName = 60;

    public const int MaxBranch = 60;

    public const int MaxNote = 200;

    /// <summary>The fewest digits of an account taking deposits (V478's ck_money_request_bank_deposit_account).</summary>
    public const int LeastAccountDigits = 6;

    /// <summary>A bank the admin never touched: withdrawals open (a player's own account may be at any bank), deposits closed, its catalog place.</summary>
    public static MoneyRequestBank Default(Bank bank)
    {
        ArgumentNullException.ThrowIfNull(bank);
        return new MoneyRequestBank(bank.Key, false, true, "", "", "", "", (short)bank.Id);
    }

    /// <summary>
    /// Every bank of the catalog with its configuration, in the order the lists show them — the admin's order, then the catalog's. A row
    /// of a key off the catalog is left out (its icon would not load, and one icon missing hides the client's whole list).
    /// </summary>
    public static IReadOnlyList<ConfiguredBank> Effective(IEnumerable<MoneyRequestBank> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var configured = rows.Where(row => BankCatalog.Has(row.Key)).ToDictionary(row => row.Key, StringComparer.Ordinal);
        return [.. BankCatalog.All
            .Select(bank => new ConfiguredBank(bank, configured.TryGetValue(bank.Key, out var row) ? row : Default(bank)))
            .OrderBy(entry => entry.Config.SortOrder)
            .ThenBy(entry => entry.Bank.Id)];
    }

    /// <summary>Whether a bank's account may take deposits: a holder, and digits a VietQR carries (V478's CHECKs, told first).</summary>
    public static bool IsDepositAccount(string accountName, string accountNumber) =>
        accountName.Trim().Length is >= 1 and <= MaxAccountName
        && accountNumber.Length is >= LeastAccountDigits and <= VietQr.MostAccountDigits
        && accountNumber.All(char.IsAsciiDigit);
}

/// <summary>
/// A player's money requests from the client's own cashier screens (V476; docs/THIET-KE-NAP-RUT.md §4), in the API — as the runtime role.
/// A request is admitted under the rules of game.money_request_settings, read and counted in the request's own transaction under a
/// lock of the player's requests (so two at once cannot both pass the count), and written awaiting the admin's decision:
/// <list type="bullet">
/// <item>a deposit request moves nothing;</item>
/// <item>a withdrawal request holds its coins in the same transaction: ONE ledger transfer from the main account into the request's own
///   <see cref="AccountKind.MoneyRequestHold"/>, referenced (<see cref="LedgerReferenceKind.AdminAdjustment"/>, its id), keyed
///   <c>money-request:&lt;id&gt;:hold</c>. The ledger's non-negative rule decides whether the coins are there; short, nothing is written.</item>
/// </list>
/// The request's id is drawn first (the hold is owned by it, the ledger references it), so an attempt the database could not answer is
/// sent again under the SAME key and id (CLAUDE.md rule 10), up to <see cref="MaxAttempts"/> in all — never a second request.
/// </summary>
public sealed partial class MoneyRequestStore(NpgsqlDataSource dataSource, PostgresLedger ledger, TimeProvider time, ILogger<MoneyRequestStore> logger)
{
    /// <summary>Attempts of one withdrawal request: the first, and the ones sent again under its key.</summary>
    public const int MaxAttempts = 3;

    private static readonly TimeSpan[] Pauses = [TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1)];

    /// <summary>The key of a withdrawal request's hold.</summary>
    public static IdempotencyKey HoldKeyOf(long id) =>
        IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"money-request:{id}:hold"));

    /// <summary>
    /// A request of <paramref name="amount"/> coins: positive to add (nạp), negative to take (rút), at <paramref name="bankKey"/> — the
    /// bank the player chose on the cashier (a deposit's receiving bank, a withdrawal's paying-to bank), checked open for this direction
    /// in the request's own transaction (V478).
    /// </summary>
    /// <remarks>An exception the ledger's contract calls a bug, and the caller's cancellation, are not caught.</remarks>
    public async Task<MoneyRequestOutcome> RequestAsync(long playerId, long amount, MoneyRequestSlip slip, string bankKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(slip);
        ArgumentNullException.ThrowIfNull(bankKey);
        if (amount == 0 || amount is > MoneyAdjustmentStore.MostAmount or < -MoneyAdjustmentStore.MostAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "A request moves 1 to 1.000.000.000.000 coins either way.");
        }

        // Off the catalog: closed (rule 16) — its icon is not served, the client would not list it.
        if (!BankCatalog.Has(bankKey))
        {
            return new MoneyRequestOutcome.Refused(MoneyRequestRefusal.BankClosed);
        }

        if (await MainAccountOfAsync(playerId, cancellationToken).ConfigureAwait(false) is not { } main)
        {
            return new MoneyRequestOutcome.Refused(MoneyRequestRefusal.NoWallet);
        }

        long id;
        await using (var draw = dataSource.CreateCommand("SELECT nextval('game.admin_money_adjust_id_seq')"))
        {
            id = (long)(await draw.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var request = new Written(id, Guid.NewGuid(), playerId, amount, slip, bankKey);
        return amount > 0
            ? await DepositAsync(request, cancellationToken).ConfigureAwait(false)
            : await WithdrawAsync(request, main, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The player's requests of one direction, newest first, as the client's history pages them.</summary>
    public async Task<IReadOnlyList<MoneyRequestLine>> ReadHistoryAsync(long playerId, bool deposits, int limit, int skip, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT a.id, a.amount, a.status, a.decision, a.created_at, a.note, a.slip_name, a.slip_number, a.slip_code, a.bank_key
              FROM game.admin_money_adjust AS a
             WHERE a.player_id = $1 AND a.source = {(short)MoneyAdjustmentSource.PlayerRequest} AND (a.amount > 0) = $2
             ORDER BY a.id DESC
             LIMIT $3 OFFSET $4
            """);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = deposits });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = skip });
        var lines = new List<MoneyRequestLine>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            lines.Add(new MoneyRequestLine(
                reader.GetInt64(0),
                reader.GetInt64(1),
                (MoneyAdjustmentStatus)reader.GetInt16(2),
                await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? null : (MoneyRequestDecision)reader.GetInt16(3),
                reader.GetFieldValue<DateTimeOffset>(4),
                await TextAsync(reader, 5, cancellationToken).ConfigureAwait(false),
                new MoneyRequestSlip(
                    await TextAsync(reader, 6, cancellationToken).ConfigureAwait(false),
                    await TextAsync(reader, 7, cancellationToken).ConfigureAwait(false),
                    await TextAsync(reader, 8, cancellationToken).ConfigureAwait(false)),
                await TextAsync(reader, 9, cancellationToken).ConfigureAwait(false)));
        }

        return lines;
    }

    /// <summary>The banks the admin configured (V478), read as the runtime role — for the cashier's list (with <see cref="MoneyRequestBanks.Effective"/>).</summary>
    public async Task<IReadOnlyList<MoneyRequestBank>> ReadBanksAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT b.bank_key, b.deposit_open, b.withdraw_open, b.account_name, b.account_number, b.bank_branch, b.bank_note, b.sort_order
              FROM game.money_request_bank AS b
            """);
        var banks = new List<MoneyRequestBank>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            banks.Add(new MoneyRequestBank(
                reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2), reader.GetString(3), reader.GetString(4), reader.GetString(5),
                reader.GetString(6), reader.GetInt16(7)));
        }

        return banks;
    }

    // A deposit request: no money, one transaction — admitted and written, or not at all.
    private async Task<MoneyRequestOutcome> DepositAsync(Written request, CancellationToken cancellationToken)
    {
        var committing = false;
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            NpgsqlCommand Command(string sql) => new(sql, connection, transaction);
            await AdmitAsync(Command, request, cancellationToken).ConfigureAwait(false);
            await InsertAsync(Command, request, cancellationToken).ConfigureAwait(false);
            committing = true;
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            Log.Requested(logger, request.Id, request.PlayerId, request.Amount);
            return new MoneyRequestOutcome.Requested(request.Id);
        }
        catch (RefusedException refused)
        {
            return new MoneyRequestOutcome.Refused(refused.Why, refused.Bound);
        }
        catch (Exception failure) when (committing && failure is not OperationCanceledException)
        {
            // The COMMIT was sent and has no answer: the row may be there. "Unknown", never "nothing written".
            Log.DepositUnknown(logger, failure, request.Id, request.PlayerId);
            return new MoneyRequestOutcome.Unknown();
        }
        catch (Exception failure) when (DatabaseErrors.IsTransient(failure))
        {
            Log.DepositUnavailable(logger, request.Id, DatabaseErrors.Describe(failure));
            return new MoneyRequestOutcome.Unavailable();
        }
    }

    // A withdrawal request: its hold and its row in ONE ledger transaction; sent again under the same key while nobody can tell.
    private async Task<MoneyRequestOutcome> WithdrawAsync(Written request, AccountId main, CancellationToken cancellationToken)
    {
        var key = HoldKeyOf(request.Id);
        var held = -request.Amount;
        var mayHaveCommitted = false;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await ledger.PostWithinAsync(
                        key,
                        TransactionKind.Transfer,
                        new LedgerReference(LedgerReferenceKind.AdminAdjustment, request.Id),
                        string.Create(CultureInfo.InvariantCulture, $"money-request|{request.Id}|{request.PlayerId}|{request.Amount}|hold|{request.RequestId:N}|{request.BankKey}"),
                        async (context, ct) =>
                        {
                            await AdmitAsync(context.CreateCommand, request, ct).ConfigureAwait(false);
                            await InsertAsync(context.CreateCommand, request, ct).ConfigureAwait(false);
                            var hold = await context.EnsureAccountAsync(AccountKind.MoneyRequestHold, request.Id, ct).ConfigureAwait(false);
                            return (IEnumerable<Posting>)[new Posting(main, -held), new Posting(hold, held)];
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
                Log.Requested(logger, request.Id, request.PlayerId, request.Amount);
                return new MoneyRequestOutcome.Requested(request.Id);
            }
            catch (InsufficientFundsException)
            {
                // Final, whatever an earlier attempt did: the key's claim waits for any attempt holding it, so a refusal here means no
                // attempt applied it — and none can any more.
                return new MoneyRequestOutcome.Refused(MoneyRequestRefusal.ShortOfFunds);
            }
            catch (RefusedException refused)
            {
                return new MoneyRequestOutcome.Refused(refused.Why, refused.Bound);
            }
            catch (LedgerOutcomeUnknownException unknown)
            {
                mayHaveCommitted = true;
                Log.AttemptUnknown(logger, key.Value, attempt, unknown.Cause);
            }
            catch (LedgerUnavailableException unavailable)
            {
                Log.AttemptUnavailable(logger, key.Value, attempt, DatabaseErrors.Describe(unavailable.InnerException ?? unavailable));
            }
            catch (Exception failure) when (mayHaveCommitted && failure is not OperationCanceledException)
            {
                Log.WithdrawalUnknown(logger, failure, key.Value, request.PlayerId);
                return new MoneyRequestOutcome.Unknown();
            }

            if (attempt == MaxAttempts)
            {
                return mayHaveCommitted ? new MoneyRequestOutcome.Unknown() : new MoneyRequestOutcome.Unavailable();
            }

            await Task.Delay(Pauses[attempt - 1], time, cancellationToken).ConfigureAwait(false);
        }
    }

    // The rules, read and counted in the request's own transaction, under a lock of the player's requests.
    private static async Task AdmitAsync(Func<string, NpgsqlCommand> command, Written request, CancellationToken cancellationToken)
    {
        await using (var serialize = command("SELECT pg_advisory_xact_lock(hashtextextended('money-request:' || $1::text, 0))"))
        {
            serialize.Parameters.Add(Bigint(request.PlayerId));
            await serialize.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var who = command("SELECT p.kind FROM identity.player AS p WHERE p.id = $1"))
        {
            who.Parameters.Add(Bigint(request.PlayerId));
            if (await who.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not short kind || kind != MoneyAdjustmentStore.PersonKind)
            {
                throw new RefusedException(MoneyRequestRefusal.NotAPerson, 0);
            }
        }

        var deposit = request.Amount > 0;
        long least;
        long most;
        short pendingMost;
        await using (var rules = command(
            "SELECT s.open, s.deposit_least, s.deposit_most, s.withdraw_least, s.withdraw_most, s.pending_most FROM game.money_request_settings AS s WHERE s.id = 1"))
        await using (var reader = await rules.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            // No row, or closed: closed (rule 16).
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false) || !reader.GetBoolean(0))
            {
                throw new RefusedException(MoneyRequestRefusal.Closed, 0);
            }

            least = deposit ? reader.GetInt64(1) : reader.GetInt64(3);
            most = deposit ? reader.GetInt64(2) : reader.GetInt64(4);
            pendingMost = reader.GetInt16(5);
        }

        // The bank the player chose takes this direction now (V478), as this transaction reads it: a deposit's bank takes deposits with an
        // account (the row's CHECK); a withdrawal's bank takes withdrawals — a bank never configured takes the catalog's defaults
        // (withdrawals open, deposits closed, MoneyRequestBanks.Default).
        await using (var bank = command("SELECT b.deposit_open, b.withdraw_open FROM game.money_request_bank AS b WHERE b.bank_key = $1"))
        {
            bank.Parameters.Add(Text(request.BankKey));
            await using var reader = await bank.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var open = await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                ? reader.GetBoolean(deposit ? 0 : 1)
                : !deposit;
            if (!open)
            {
                throw new RefusedException(MoneyRequestRefusal.BankClosed, 0);
            }
        }

        var size = Math.Abs(request.Amount);
        if (size < least)
        {
            throw new RefusedException(MoneyRequestRefusal.BelowLeast, least);
        }

        if (size > most)
        {
            throw new RefusedException(MoneyRequestRefusal.AboveMost, most);
        }

        await using var awaiting = command(
            $"""
            SELECT count(*) FROM game.admin_money_adjust AS a
             WHERE a.player_id = $1 AND a.source = {(short)MoneyAdjustmentSource.PlayerRequest}
               AND a.status IN ({(short)MoneyAdjustmentStatus.AwaitingApproval}, {(short)MoneyAdjustmentStatus.ToCarryOut}) AND (a.amount > 0) = $2
            """);
        awaiting.Parameters.Add(Bigint(request.PlayerId));
        awaiting.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = deposit });
        if ((long)(await awaiting.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))! >= pendingMost)
        {
            throw new RefusedException(MoneyRequestRefusal.TooManyAwaiting, pendingMost);
        }
    }

    private static async Task InsertAsync(Func<string, NpgsqlCommand> command, Written request, CancellationToken cancellationToken)
    {
        await using var insert = command(
            $"""
            INSERT INTO game.admin_money_adjust
                   (id, request_id, player_id, amount, reason, source, requested_by, created_by, status, slip_name, slip_number, slip_code, bank_key)
            OVERRIDING SYSTEM VALUE
            VALUES ($1, $2, $3, $4, $5, {(short)MoneyAdjustmentSource.PlayerRequest}, $3, $6, {(short)MoneyAdjustmentStatus.AwaitingApproval}, $7, $8, $9, $10)
            """);
        insert.Parameters.Add(Bigint(request.Id));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = request.RequestId });
        insert.Parameters.Add(Bigint(request.PlayerId));
        insert.Parameters.Add(Bigint(request.Amount));
        insert.Parameters.Add(Text(request.Amount > 0 ? "Người chơi xin nạp tiền" : "Người chơi xin rút tiền"));
        insert.Parameters.Add(Text(string.Create(CultureInfo.InvariantCulture, $"player:{request.PlayerId}")));
        insert.Parameters.Add(Text(request.Slip.Name));
        insert.Parameters.Add(Text(request.Slip.Number));
        insert.Parameters.Add(Text(request.Slip.Code));
        insert.Parameters.Add(Text(request.BankKey));
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<AccountId?> MainAccountOfAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT a.id FROM ledger.account AS a WHERE a.kind = {(short)AccountKind.PlayerMain} AND a.owner_id = $1 AND a.asset = 1");
        command.Parameters.Add(Bigint(playerId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long id ? new AccountId(id) : null;
    }

    private static async Task<string?> TextAsync(NpgsqlDataReader reader, int ordinal, CancellationToken cancellationToken) =>
        await reader.IsDBNullAsync(ordinal, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(ordinal);

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string? value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value is null ? DBNull.Value : value };

    private sealed record Written(long Id, Guid RequestId, long PlayerId, long Amount, MoneyRequestSlip Slip, string BankKey);

    private sealed class RefusedException(MoneyRequestRefusal why, long bound) : Exception($"Refused: {why}.")
    {
        public MoneyRequestRefusal Why { get; } = why;

        public long Bound { get; } = bound;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Money request {RequestId} of player {PlayerId}: {Amount} awaits the admin's decision")]
        public static partial void Requested(ILogger logger, long requestId, long playerId, long amount);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Money request {RequestId} of player {PlayerId}: its COMMIT has no answer, the deposit request may be written; the client's history tells")]
        public static partial void DepositUnknown(ILogger logger, Exception exception, long requestId, long playerId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Money request {RequestId}: the database was unavailable ({Reason}); nothing written")]
        public static partial void DepositUnavailable(ILogger logger, long requestId, string reason);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Money request hold {Key}: attempt {Attempt} may have committed ({Cause}); sending it again under the same key")]
        public static partial void AttemptUnknown(ILogger logger, string key, int attempt, UnknownOutcomeCause cause);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Money request hold {Key}: attempt {Attempt} found the database unavailable ({Reason}); nothing of it was applied")]
        public static partial void AttemptUnavailable(ILogger logger, string key, int attempt, string reason);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Money request hold {Key} of player {PlayerId}: its outcome is UNKNOWN — an earlier attempt may have committed; the ledger holds the truth under that key")]
        public static partial void WithdrawalUnknown(ILogger logger, Exception exception, string key, long playerId);
    }
}
