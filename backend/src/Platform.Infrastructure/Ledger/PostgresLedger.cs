using System.Data;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Ledger;

/// <summary>
/// The ledger on PostgreSQL. One call = one database transaction:
/// <list type="number">
/// <item>Claim the idempotency key: <c>INSERT … ON CONFLICT DO NOTHING</c>. A concurrent call with the same
///   key waits on the unique index until this one commits or rolls back.</item>
/// <item>(computed postings) Lock the accounts in ascending id order and read their balances.</item>
/// <item>Insert one entry per account, ascending account id. Trigger <c>ledger.entry_prepare</c> locks the account
///   row and computes the entry's balance and sequence; <c>ledger.entry_apply</c> (AFTER ROW) is the only place a
///   balance changes. Ascending order means two transactions never wait on each other in opposite order.</item>
/// <item>Insert the outbox message — same database transaction, so the event exists if and only if money moved.</item>
/// <item>COMMIT. Deferred constraint triggers verify the transaction balances and has at least two entries.</item>
/// <item>Signal <see cref="OutboxWakeUp"/>, which notifies the relay later, from its own loop.</item>
/// </list>
/// Errors follow the contract on <see cref="ILedger"/>: only <see cref="LedgerOutcomeUnknownException"/> and
/// <see cref="LedgerUnavailableException"/> mean "retry with the same key".
/// </summary>
public sealed partial class PostgresLedger(NpgsqlDataSource dataSource, OutboxWakeUp outboxWakeUp, ILogger<PostgresLedger> logger)
    : ILedger, ILedgerAccounts
{
    public const string OutboxTopic = "ledger.transaction.applied";

    /// <summary>
    /// TEST-ONLY crash injection: awaited at each <see cref="LedgerFaultPoint"/> of a posting. Tests use it to
    /// kill the session or throw mid-transaction and prove nothing partial is ever committed. Never set in production.
    /// </summary>
    internal Func<LedgerFaultPoint, NpgsqlConnection, CancellationToken, Task>? FaultInjector { get; set; }

    /// <summary>
    /// Test seam, apart from <see cref="FaultInjector"/> (whose points every posting passes): run when a claim found
    /// its key held by a COMMITTED transaction, before what that one applied is read. Null in production.
    /// </summary>
    internal Func<NpgsqlConnection, CancellationToken, Task>? KeyConflictInjector { get; set; }

    /// <summary>
    /// What a read of balances for a screen is given — the four reads of <see cref="ILedgerAccounts"/>, each one
    /// statement by a unique index: their own command timeout (<see cref="BoundedStatements"/>), the budget the game
    /// host's database door gives any of its work. On a connection that died without a reset such a read ends after
    /// 5 s + the pool's connect timeout (3 s) = 8 s, and gives its place at the door back; it used to hold it 45 s.
    /// Never used inside a posting: those keep the pool's 30 s.
    /// </summary>
    public static readonly TimeSpan BalanceRead = TimeSpan.FromSeconds(5);

    private const int MaxAttempts = 3;
    private const string BalanceConstraint = "ck_account_balance_non_negative";

    public Task<PostingResult> PostAsync(LedgerCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var intentHash = IntentHash.Of(command);
        return WithRetryAsync(
            command.Key,
            ct => PostOnceAsync(
                command.Key, command.Kind, command.Reference, intentHash, null, (_, _, _) => Task.FromResult(command.Postings), ct),
            cancellationToken);
    }

    public Task<PostingResult> PostComputedAsync(
        IdempotencyKey key,
        TransactionKind kind,
        LedgerReference? reference,
        string intent,
        IReadOnlyCollection<AccountId> accountsToLock,
        Func<IReadOnlyDictionary<AccountId, long>, IEnumerable<Posting>> compute,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(accountsToLock);
        ArgumentNullException.ThrowIfNull(compute);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown transaction kind.");
        }

        var locked = accountsToLock.Select(a => a.Value).Distinct().Order().ToArray();
        if (locked.Length < 2)
        {
            throw new ArgumentException("At least two distinct accounts must be locked.", nameof(accountsToLock));
        }

        var intentHash = IntentHash.OfComputed(kind, reference, intent);
        var lockedSet = locked.ToHashSet();

        IReadOnlyList<Posting> Resolve(IReadOnlyDictionary<AccountId, long>? balances)
        {
            var postings = PostingRules.Normalize(compute(balances!));
            foreach (var posting in postings)
            {
                // Posting to an account that was not locked up front would take its row lock out of
                // ascending order — the one rule that keeps concurrent transactions deadlock-free.
                if (!lockedSet.Contains(posting.Account.Value))
                {
                    throw new LedgerInvariantViolationException(
                        $"Computed posting touches account {posting.Account}, which was not in accountsToLock.");
                }
            }

            return postings;
        }

        return WithRetryAsync(
            key,
            ct => PostOnceAsync(key, kind, reference, intentHash, locked, (_, balances, _) => Task.FromResult(Resolve(balances)), ct),
            cancellationToken);
    }

    /// <summary>
    /// Applies a transaction together with the caller's own writes, in ONE database transaction: the key is claimed,
    /// <paramref name="work"/> runs on that open transaction and returns the postings, the postings are applied, and
    /// everything commits — or nothing does. For a business record that must exist exactly when its money moved (a
    /// player and the coins granted at sign-up).
    /// </summary>
    /// <param name="intent">
    /// What the work writes, stated by the caller — every value it writes, not only the amounts — and hashed with kind
    /// and reference. A key found applied with another intent is <see cref="IdempotencyConflictException"/>: the key was
    /// reused for other content, and skipping the work would hand the caller someone else's record (review round 1).
    /// </param>
    /// <param name="work">
    /// Writes the caller's own rows through the context (and opens the accounts it needs there), then returns the
    /// postings. It runs only when the key is new — never for <see cref="PostingStatus.AlreadyApplied"/> — and may run
    /// more than once, each time in a new transaction: a deadlock retries the whole transaction. So it must write only
    /// through the context — no transaction control, no session setting, no ledger table, no other ledger call — must
    /// not keep the context, and must have no effect outside the database. No account is locked before it runs: its
    /// postings must not depend on balances it reads (a settlement that does needs <see cref="PostComputedAsync"/>).
    /// An exception it throws rolls everything back and reaches the caller unchanged, and so does a database error its
    /// statements raise — except a deadlock or serialization failure (the whole transaction runs again, work included),
    /// a transient failure (<see cref="LedgerUnavailableException"/>), and a rejection by the ledger's own schema met
    /// inside the work, such as an account the context cannot open (<see cref="LedgerInvariantViolationException"/>).
    /// Either way it says only that THIS call applied nothing: another call holding the same key may still apply it.
    /// </param>
    /// <remarks>Otherwise throws as <see cref="PostAsync"/> does (see the error contract on <see cref="ILedger"/>).</remarks>
    public async Task<PostingResult> PostWithinAsync(
        IdempotencyKey key,
        TransactionKind kind,
        LedgerReference? reference,
        string intent,
        Func<LedgerTransactionContext, CancellationToken, Task<IEnumerable<Posting>>> work,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(work);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown transaction kind.");
        }

        var intentHash = IntentHash.OfWithin(kind, reference, intent);

        async Task<IReadOnlyList<Posting>> Resolve(LedgerTransactionContext context, CancellationToken ct)
        {
            try
            {
                return PostingRules.Normalize(await work(context, ct).ConfigureAwait(false));
            }
            catch (PostgresException ex) when (!IsRetryable(ex) && !IsTransient(ex) && !IsLedgerOwn(ex))
            {
                // The caller's own statement failed (its constraint, its trigger): not a ledger invariant, and not for
                // the classification below to relabel as one. The ledger's own rejections met inside the work — the
                // context opening an account the schema refuses — stay ledger invariants (review round 2).
                throw new WorkFailedException(ex);
            }
        }

        try
        {
            return await WithRetryAsync(
                    key,
                    ct => PostOnceAsync(key, kind, reference, intentHash, null, (context, _, innerCt) => Resolve(context, innerCt), ct),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (WorkFailedException failed)
        {
            ExceptionDispatchInfo.Capture(failed.InnerException!).Throw();
            throw;
        }
    }

    /// <summary>
    /// <see cref="PostWithinAsync"/> decided on balances read under lock: the accounts in <paramref name="accountsToLock"/>
    /// are locked (ascending id) after the key is claimed, their balances handed to <paramref name="work"/>, which writes
    /// the caller's own rows and returns the postings — ONE database transaction. For a business record whose postings
    /// depend on balances: a bet batch decides on its players' locked main balances which bets it takes, and writes the
    /// bets it took; a round's settlement checks its escrow before paying out of it (docs/THIET-KE-P5.md §4.5, §4.7).
    /// </summary>
    /// <param name="intent">As for <see cref="PostWithinAsync"/>: every value the work writes, stated by the caller.</param>
    /// <param name="accountsToLock">Every account the postings may touch.</param>
    /// <param name="work">
    /// The contract of <see cref="PostWithinAsync"/>'s work, and: it receives the balance of every locked account as the
    /// lock found it; its postings may touch only those accounts — another one is a
    /// <see cref="LedgerInvariantViolationException"/>, its lock would come out of ascending order (CLAUDE.md rule 11).
    /// </param>
    /// <remarks>Otherwise throws as <see cref="PostAsync"/> does (see the error contract on <see cref="ILedger"/>).</remarks>
    public async Task<PostingResult> PostWithinLockedAsync(
        IdempotencyKey key,
        TransactionKind kind,
        LedgerReference? reference,
        string intent,
        IReadOnlyCollection<AccountId> accountsToLock,
        Func<LedgerTransactionContext, IReadOnlyDictionary<AccountId, long>, CancellationToken, Task<IEnumerable<Posting>>> work,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(accountsToLock);
        ArgumentNullException.ThrowIfNull(work);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown transaction kind.");
        }

        var locked = accountsToLock.Select(a => a.Value).Distinct().Order().ToArray();
        if (locked.Length < 2)
        {
            throw new ArgumentException("At least two distinct accounts must be locked.", nameof(accountsToLock));
        }

        var intentHash = IntentHash.OfWithinLocked(kind, reference, intent);
        var lockedSet = locked.ToHashSet();

        async Task<IReadOnlyList<Posting>> Resolve(LedgerTransactionContext context, IReadOnlyDictionary<AccountId, long>? balances, CancellationToken ct)
        {
            IReadOnlyList<Posting> postings;
            try
            {
                postings = PostingRules.Normalize(await work(context, balances!, ct).ConfigureAwait(false));
            }
            catch (PostgresException ex) when (!IsRetryable(ex) && !IsTransient(ex) && !IsLedgerOwn(ex))
            {
                // As in PostWithinAsync: the caller's own statement failed — not a ledger invariant.
                throw new WorkFailedException(ex);
            }

            foreach (var posting in postings)
            {
                if (!lockedSet.Contains(posting.Account.Value))
                {
                    throw new LedgerInvariantViolationException(
                        $"Posting touches account {posting.Account}, which was not in accountsToLock.");
                }
            }

            return postings;
        }

        try
        {
            return await WithRetryAsync(
                    key,
                    ct => PostOnceAsync(key, kind, reference, intentHash, locked, Resolve, ct),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (WorkFailedException failed)
        {
            ExceptionDispatchInfo.Capture(failed.InnerException!).Throw();
            throw;
        }
    }

    /// <summary>
    /// The accounts of one kind owned by <paramref name="ownerIds"/>, in one read through the unique index (kind, owner_id,
    /// asset); an owner without one is left out. Never creates an account. For a caller that locks many accounts at once —
    /// the players of a bet batch or of a round's settlement.
    /// </summary>
    public async Task<IReadOnlyDictionary<long, AccountId>> FindAccountsAsync(
        AccountKind kind,
        IReadOnlyCollection<long> ownerIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ownerIds);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown account kind.");
        }

        var accounts = new Dictionary<long, AccountId>(ownerIds.Count);
        if (ownerIds.Count == 0)
        {
            return accounts;
        }

        await using var command = dataSource.CreateCommand(
            "SELECT a.owner_id, a.id FROM ledger.account AS a WHERE a.kind = $1 AND a.owner_id = ANY($2) AND a.asset = 1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)kind });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = ownerIds.Distinct().ToArray() });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            accounts[reader.GetInt64(0)] = new AccountId(reader.GetInt64(1));
        }

        return accounts;
    }

    public async Task<AccountId> EnsureAccountAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await EnsureAccountAsync(connection, null, kind, ownerId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <see cref="EnsureAccountAsync(AccountKind, long?, CancellationToken)"/> on a given connection — inside
    /// <paramref name="transaction"/> when there is one, so that an account opened there rolls back with it.
    /// </summary>
    internal static async Task<AccountId> EnsureAccountAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        AccountKind kind,
        long? ownerId,
        CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown account kind.");
        }

        // An existing account is FOUND first. An insert would queue behind any uncommitted posting to the row (ON
        // CONFLICT waits to see it settle) — for coin_issuance, every sign-up in flight (review round 1) — and would
        // burn an id of the sequence each time.
        if (await FindAccountIdAsync(connection, transaction, kind, ownerId, cancellationToken).ConfigureAwait(false) is { } found)
        {
            return found;
        }

        // allow_negative and singleton come from the kind, never from the caller. A singleton kind takes no
        // owner and an owned kind requires one: the database rejects the mismatch (ck_account_owner_matches_kind).
        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id, asset)
            SELECT k.code, k.allow_negative, k.singleton, $2, 1
              FROM ledger.account_kind AS k
             WHERE k.code = $1
            ON CONFLICT (kind, owner_id, asset) DO NOTHING
            RETURNING id
            """,
            connection,
            transaction))
        {
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)kind });
            insert.Parameters.Add(OwnerParameter(ownerId));
            if (await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long created)
            {
                return new AccountId(created);
            }
        }

        // Inserted meanwhile by another transaction, which has committed by now (ON CONFLICT waited for it).
        return await FindAccountIdAsync(connection, transaction, kind, ownerId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Account kind {kind} is not defined in ledger.account_kind.");
    }

    private static async Task<AccountId?> FindAccountIdAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        AccountKind kind,
        long? ownerId,
        CancellationToken cancellationToken)
    {
        await using var select = new NpgsqlCommand(AccountLookupSql(AccountColumn.Id, ownerId), connection, transaction);
        AddAccountLookupParameters(select, kind, ownerId);
        return await select.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long existing ? new AccountId(existing) : null;
    }

    public async Task<long?> FindBalanceAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(AccountLookupSql(AccountColumn.Balance, ownerId), BalanceRead);
        AddAccountLookupParameters(command, kind, ownerId);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
    }

    public async Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playerIds);
        if (playerIds.Count == 0)
        {
            return [];
        }

        await using var command = dataSource.CreateCommand(PlayerBalancesSql("a.owner_id = ANY($1)"), BalanceRead);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = playerIds.ToArray() });
        return await ReadPlayerBalancesAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesTouchedByAsync(long transactionId, CancellationToken cancellationToken)
    {
        // The players come from the entries, the balances from the accounts — in the same statement, so the same snapshot.
        await using var command = dataSource.CreateCommand(
            PlayerBalancesSql("""
                a.owner_id IN (SELECT t.owner_id
                                 FROM ledger.entry AS e
                                 JOIN ledger.account AS t ON t.id = e.account_id
                                WHERE e.transaction_id = $1 AND t.kind IN (1, 2))
                """),
            BalanceRead);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = transactionId });
        return await ReadPlayerBalancesAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Main (kind 1) and safe (kind 2) of the players a condition on <c>a.owner_id</c> picks, one row per player, through
    /// the unique index (kind, owner_id, asset). One statement: one snapshot for every player and both accounts.
    /// </summary>
    private static string PlayerBalancesSql(string players) => $"""
        SELECT a.owner_id,
               max(a.balance) FILTER (WHERE a.kind = 1), max(a.entry_seq) FILTER (WHERE a.kind = 1),
               max(a.balance) FILTER (WHERE a.kind = 2), max(a.entry_seq) FILTER (WHERE a.kind = 2)
          FROM ledger.account AS a
         WHERE a.kind IN (1, 2) AND a.asset = 1 AND {players}
         GROUP BY a.owner_id
         ORDER BY a.owner_id
        """;

    private static async Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var balances = new List<PlayerBalances>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var playerId = reader.GetInt64(0);
            if (reader.IsDBNull(1) || reader.IsDBNull(3))
            {
                throw new LedgerInvariantViolationException(
                    $"Player {playerId} has a {(reader.IsDBNull(1) ? "safe" : "main")} account but no {(reader.IsDBNull(1) ? "main" : "safe")} account.");
            }

            balances.Add(new PlayerBalances(playerId, reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4)));
        }

        return balances;
    }

    internal enum AccountColumn
    {
        Id,
        Balance,
    }

    /// <summary>
    /// The account of a kind and owner, found through the unique index (kind, owner_id, asset). Never
    /// <c>owner_id IS NOT DISTINCT FROM $2</c>: PostgreSQL cannot use that as an index condition, so every lookup read all
    /// the accounts of the kind — twice per sign-up and twice per lobby login (review round 2). $1 is the kind, $2 the
    /// owner when there is one (<see cref="AddAccountLookupParameters"/>).
    /// </summary>
    internal static string AccountLookupSql(AccountColumn column, long? ownerId) => (column, ownerId is null) switch
    {
        (AccountColumn.Id, false) => "SELECT a.id FROM ledger.account AS a WHERE a.kind = $1 AND a.owner_id = $2 AND a.asset = 1",
        (AccountColumn.Id, true) => "SELECT a.id FROM ledger.account AS a WHERE a.kind = $1 AND a.owner_id IS NULL AND a.asset = 1",
        (AccountColumn.Balance, false) => "SELECT a.balance FROM ledger.account AS a WHERE a.kind = $1 AND a.owner_id = $2 AND a.asset = 1",
        (AccountColumn.Balance, true) => "SELECT a.balance FROM ledger.account AS a WHERE a.kind = $1 AND a.owner_id IS NULL AND a.asset = 1",
        _ => throw new ArgumentOutOfRangeException(nameof(column), column, "Unknown account column."),
    };

    internal static void AddAccountLookupParameters(NpgsqlCommand command, AccountKind kind, long? ownerId)
    {
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)kind });
        if (ownerId is { } owner)
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = owner });
        }
    }

    public async Task<long> GetBalanceAsync(AccountId account, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT a.balance FROM ledger.account AS a WHERE a.id = $1", BalanceRead);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = account.Value });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long balance
            ? balance
            : throw new InvalidOperationException($"Ledger account {account} does not exist.");
    }

    private async Task<PostingResult> WithRetryAsync(
        IdempotencyKey key,
        Func<CancellationToken, Task<PostingResult>> attempt,
        CancellationToken cancellationToken)
    {
        for (var attemptNumber = 1; ; attemptNumber++)
        {
            try
            {
                return await attempt(cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (IsRetryable(ex) && attemptNumber < MaxAttempts)
            {
                // The server rolled the whole transaction back, so nothing was applied: retrying with the
                // same key is safe, and the key guarantees at most one application.
                Log.RetryingTransientFailure(logger, key.Value, ex.SqlState, attemptNumber);
            }
            catch (PostgresException ex) when (IsInvariantViolation(ex))
            {
                throw new LedgerInvariantViolationException(
                    $"Ledger invariant {ex.SqlState} ({ex.ConstraintName ?? "trigger"}) rejected transaction '{key}': {ex.MessageText}", ex);
            }
            catch (NpgsqlException ex) when (IsTransient(ex))
            {
                // Raised before COMMIT was sent (failures at COMMIT are mapped where it is sent): nothing was applied.
                throw new LedgerUnavailableException(key, ex);
            }
        }
    }

    private static bool IsRetryable(PostgresException ex) =>
        ex.SqlState is PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.SerializationFailure;

    /// <summary>
    /// The schema's own triggers (SQLSTATE <c>LDGnn</c>) or an integrity constraint (class 23) rejected the
    /// transaction. Insufficient funds is also a class-23 CHECK, but it is mapped where the entries are inserted.
    /// </summary>
    internal static bool IsInvariantViolation(PostgresException ex) =>
        ex.SqlState.StartsWith("LDG", StringComparison.Ordinal) || ex.SqlState.StartsWith("23", StringComparison.Ordinal);

    /// <summary>
    /// Worth retrying later with the same key: Npgsql's own classification (I/O failures, timeouts and pool
    /// exhaustion, connection and resource errors, admin shutdown, lock timeout, deadlock, serialization failure),
    /// plus a statement cancelled by the SERVER (statement_timeout) and a session killed for idling in a
    /// transaction. Anything else — a permission error, a missing table — would fail again: it is final.
    /// </summary>
    internal static bool IsTransient(NpgsqlException ex) =>
        ex.IsTransient
        || ex is PostgresException { SqlState: PostgresErrorCodes.QueryCanceled or IdleInTransactionSessionTimeout };

    /// <summary>
    /// Raised by the ledger's own schema (its LDGnn triggers, a constraint of a ledger or outbox table), wherever the
    /// statement came from. Known gap: <c>ledger.entry_prepare</c> raises 23503 without a schema name for an entry on a
    /// missing account — reachable only by a work that writes ledger.entry itself, which its contract forbids.
    /// </summary>
    internal static bool IsLedgerOwn(PostgresException ex) =>
        ex.SqlState.StartsWith("LDG", StringComparison.Ordinal) || ex.SchemaName is "ledger" or "outbox";

    /// <summary>A database error raised by a PostWithinAsync work's own statement, carried past the classification.</summary>
    private sealed class WorkFailedException(PostgresException inner) : Exception(inner.MessageText, inner);

    /// <summary>25P03, which <see cref="PostgresErrorCodes"/> does not name (its IdleSessionTimeout is 57P05).</summary>
    internal const string IdleInTransactionSessionTimeout = "25P03";

    private async Task<PostingResult> PostOnceAsync(
        IdempotencyKey key,
        TransactionKind kind,
        LedgerReference? reference,
        byte[] intentHash,
        long[]? accountsToLock,
        Func<LedgerTransactionContext, IReadOnlyDictionary<AccountId, long>?, CancellationToken, Task<IReadOnlyList<Posting>>> resolvePostings,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        long? transactionId;
        try
        {
            transactionId = await ClaimKeyAsync(connection, transaction, key, kind, reference, intentHash, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException
                                   || ex is PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.QueryCanceled })
        {
            // We waited on the unique index for ANOTHER attempt holding this key and gave up — on a timeout or on
            // the caller's token: that attempt may still commit. This call applied nothing, but whether the key
            // ends up applied is unknown, and a cancellation must not read as an answer about the key (round 3).
            throw new LedgerOutcomeUnknownException(key, ex, UnknownOutcomeCause.KeyHeldByAnotherAttempt);
        }

        if (transactionId is null)
        {
            // The key is held by a COMMITTED transaction; only its intent is still to be compared.
            if (KeyConflictInjector is { } conflicted)
            {
                await conflicted(connection, cancellationToken).ConfigureAwait(false);
            }

            (long TransactionId, byte[] IntentHash, IReadOnlyList<AppliedEntry> Entries) applied;
            try
            {
                applied = await LoadAppliedAsync(connection, transaction, key, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException || ex is NpgsqlException lost && IsTransient(lost))
            {
                // APPLIED, by another attempt — the ledger knows that much, and says it: this call only failed to
                // read what was applied, so whether it was this request's intent is all that is not known. Whatever
                // ended the read: the caller's token, the role's lock_timeout (55P03), a statement_timeout (57014), a
                // connection lost under it (review P5.6 round 4, M4-5). Left to WithRetryAsync, the last three read
                // "was not applied: the database is unavailable" — of a key just found applied.
                throw new LedgerOutcomeUnknownException(key, ex, UnknownOutcomeCause.KeyAppliedByAnotherAttempt);
            }

            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);

            return applied.IntentHash.AsSpan().SequenceEqual(intentHash)
                ? new PostingResult(PostingStatus.AlreadyApplied, applied.TransactionId, applied.Entries)
                : throw new IdempotencyConflictException(key, applied.TransactionId);
        }

        await InjectFaultAsync(LedgerFaultPoint.AfterKeyClaimed, connection, cancellationToken).ConfigureAwait(false);

        IReadOnlyDictionary<AccountId, long>? balances = null;
        if (accountsToLock is not null)
        {
            balances = await LockAccountsAsync(connection, transaction, accountsToLock, cancellationToken).ConfigureAwait(false);
        }

        // The context dies with this step: work that kept it cannot reach a connection back in the pool.
        var context = new LedgerTransactionContext(connection, transaction);
        IReadOnlyList<Posting> postings;
        try
        {
            postings = await resolvePostings(context, balances, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            context.Close();
        }

        await InjectFaultAsync(LedgerFaultPoint.AfterPostingsResolved, connection, cancellationToken).ConfigureAwait(false);
        var entries = await InsertEntriesAsync(connection, transaction, transactionId.Value, postings, cancellationToken)
            .ConfigureAwait(false);
        await InjectFaultAsync(LedgerFaultPoint.AfterEntriesInserted, connection, cancellationToken).ConfigureAwait(false);
        await InsertOutboxMessageAsync(connection, transaction, transactionId.Value, kind, reference, entries, cancellationToken)
            .ConfigureAwait(false);
        await InjectFaultAsync(LedgerFaultPoint.BeforeCommit, connection, cancellationToken).ConfigureAwait(false);

        try
        {
            // Never cancel a COMMIT half-way: that is how "did it happen?" becomes unanswerable.
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState.StartsWith("LDG", StringComparison.Ordinal))
        {
            // Deferred invariant triggers run before the commit record is written: definitely rolled back.
            throw new LedgerInvariantViolationException(
                $"Ledger invariant {ex.SqlState} rejected transaction '{key}': {ex.MessageText}", ex);
        }
        catch (Exception ex)
        {
            // Anything else during COMMIT — no answer, a dropped connection, Npgsql's command timeout cancelling a
            // slow COMMIT, or even a server error reported after the commit record was written — may hide a commit
            // that happened. Retrying with the same key is always safe and tells the truth: never guess here.
            throw new LedgerOutcomeUnknownException(key, ex, UnknownOutcomeCause.CommitUnanswered);
        }

        // Nothing after the COMMIT may throw or wait: the caller must learn that the money moved.
        outboxWakeUp.Signal();
        return new PostingResult(PostingStatus.Applied, transactionId.Value, entries);
    }

    private Task InjectFaultAsync(LedgerFaultPoint point, NpgsqlConnection connection, CancellationToken cancellationToken) =>
        FaultInjector is { } inject ? inject(point, connection, cancellationToken) : Task.CompletedTask;

    private static async Task<long?> ClaimKeyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IdempotencyKey key,
        TransactionKind kind,
        LedgerReference? reference,
        byte[] intentHash,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO ledger.transaction (idempotency_key, kind, intent_hash, reference_kind, reference_id)
            VALUES ($1, $2, $3, $4, $5)
            ON CONFLICT (idempotency_key) DO NOTHING
            RETURNING id
            """,
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = key.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)kind });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = intentHash });
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Smallint,
            Value = reference is { } r1 ? r1.Kind : DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Bigint,
            Value = reference is { } r2 ? r2.Id : DBNull.Value,
        });

        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long id ? id : null;
    }

    private static async Task<(long TransactionId, byte[] IntentHash, IReadOnlyList<AppliedEntry> Entries)> LoadAppliedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IdempotencyKey key,
        CancellationToken cancellationToken)
    {
        long transactionId;
        byte[] intentHash;
        await using (var header = new NpgsqlCommand(
            "SELECT t.id, t.intent_hash FROM ledger.transaction AS t WHERE t.idempotency_key = $1",
            connection,
            transaction))
        {
            header.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = key.Value });
            await using var reader = await header.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                // ON CONFLICT DO NOTHING only skips the insert once the conflicting row is committed, so the row must
                // be visible here. Not finding it breaks that assumption — but the conflict itself proved that a
                // COMMITTED transaction held the key: never a rejection a caller could compensate on (round 4), and
                // never "nothing applied".
                throw new LedgerOutcomeUnknownException(
                    key,
                    new InvalidOperationException($"Idempotency key '{key}' conflicted but no committed transaction holds it."),
                    UnknownOutcomeCause.KeyAppliedByAnotherAttempt);
            }

            transactionId = reader.GetInt64(0);
            intentHash = (byte[])reader.GetValue(1);
        }

        var entries = new List<AppliedEntry>();
        await using (var lines = new NpgsqlCommand(
            """
            SELECT e.account_id, e.amount, e.balance_after
              FROM ledger.entry AS e
             WHERE e.transaction_id = $1
             ORDER BY e.account_id
            """,
            connection,
            transaction))
        {
            lines.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = transactionId });
            await using var reader = await lines.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                entries.Add(new AppliedEntry(new AccountId(reader.GetInt64(0)), reader.GetInt64(1), reader.GetInt64(2)));
            }
        }

        return (transactionId, intentHash, entries);
    }

    /// <summary>
    /// Locks accounts in ascending order (rule 11: <paramref name="accountIds"/> is given sorted) and reads what each holds. Within the
    /// assembly for a store's transaction that decides on a balance and moves nothing, which the ledger takes no transaction of.
    /// </summary>
    internal static async Task<IReadOnlyDictionary<AccountId, long>> LockAccountsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long[] accountIds,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT l.id, l.balance FROM ledger.lock_accounts($1) AS l",
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint,
            Value = accountIds,
        });

        var balances = new Dictionary<AccountId, long>(accountIds.Length);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            balances.Add(new AccountId(reader.GetInt64(0)), reader.GetInt64(1));
        }

        if (balances.Count != accountIds.Length)
        {
            var missing = accountIds.Where(id => !balances.ContainsKey(new AccountId(id)));
            throw new LedgerInvariantViolationException($"Ledger accounts do not exist: {string.Join(", ", missing)}.");
        }

        return balances;
    }

    private static async Task<IReadOnlyList<AppliedEntry>> InsertEntriesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long transactionId,
        IReadOnlyList<Posting> postings,
        CancellationToken cancellationToken)
    {
        // One statement per entry, in ascending account id (postings are already sorted), sent as one batch.
        // Separate statements tell us WHICH account failed when a balance would go negative.
        await using var batch = new NpgsqlBatch(connection, transaction);
        foreach (var posting in postings)
        {
            var insert = new NpgsqlBatchCommand(
                "INSERT INTO ledger.entry (transaction_id, account_id, amount) VALUES ($1, $2, $3) RETURNING balance_after");
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = transactionId });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = posting.Account.Value });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = posting.Amount });
            batch.BatchCommands.Add(insert);
        }

        var entries = new List<AppliedEntry>(postings.Count);
        try
        {
            await using var reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            foreach (var posting in postings)
            {
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    throw new LedgerInvariantViolationException($"Inserting the entry for account {posting.Account} returned no row.");
                }

                entries.Add(new AppliedEntry(posting.Account, posting.Amount, reader.GetInt64(0)));
                await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (PostgresException ex) when (ex is { SqlState: PostgresErrorCodes.CheckViolation, ConstraintName: BalanceConstraint })
        {
            // Results are read strictly in batch order and an entry is recorded only after its row was read,
            // so the failing statement is the one right after the entries already read.
            throw new InsufficientFundsException(entries.Count < postings.Count ? postings[entries.Count].Account : null);
        }

        return entries;
    }

    private static async Task InsertOutboxMessageAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long transactionId,
        TransactionKind kind,
        LedgerReference? reference,
        IReadOnlyList<AppliedEntry> entries,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "INSERT INTO outbox.message (topic, payload) VALUES ($1, $2)",
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = OutboxTopic });
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Jsonb,
            Value = OutboxPayload(transactionId, kind, reference, entries),
        });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Payload of <see cref="OutboxTopic"/>. Property names are explicit: consumers depend on them.</summary>
    private static string OutboxPayload(long transactionId, TransactionKind kind, LedgerReference? reference, IReadOnlyList<AppliedEntry> entries)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteNumber("transactionId", transactionId);
            json.WriteNumber("kind", (short)kind);
            if (reference is { } r)
            {
                json.WriteStartObject("reference");
                json.WriteNumber("kind", r.Kind);
                json.WriteNumber("id", r.Id);
                json.WriteEndObject();
            }
            else
            {
                json.WriteNull("reference");
            }

            json.WriteStartArray("entries");
            foreach (var entry in entries)
            {
                json.WriteStartObject();
                json.WriteNumber("accountId", entry.Account.Value);
                json.WriteNumber("amount", entry.Amount);
                json.WriteNumber("balanceAfter", entry.BalanceAfter);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static NpgsqlParameter OwnerParameter(long? ownerId) =>
        new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = ownerId is { } id ? id : DBNull.Value };

    private static partial class Log
    {
        // Error, not Warning: rows are always locked in ascending id order, so a deadlock means that rule was
        // broken somewhere. The retry keeps money safe, but must not hide the regression.
        [LoggerMessage(Level = LogLevel.Error,
            Message = "Ledger transaction {Key} hit {SqlState} on attempt {Attempt} (deadlocks mean a lock-order bug); retrying with the same key")]
        public static partial void RetryingTransientFailure(ILogger logger, string key, string sqlState, int attempt);
    }
}
