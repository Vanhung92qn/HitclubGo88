namespace Platform.Core.Ledger;

/// <summary>The only way money moves. Every call is one atomic, idempotent, double-entry transaction.</summary>
/// <remarks>
/// Error contract for callers — four kinds of outcome:
/// <list type="number">
/// <item><b>Retry with the SAME key</b> (never a new one) until a result or a rejection arrives:
///   <see cref="LedgerOutcomeUnknownException"/> (the transaction may have been applied) and
///   <see cref="LedgerUnavailableException"/> (the database could not be used just now; this call applied nothing).</item>
/// <item><b>Rejected</b>: the ledger examined the request and refused it. The key is NOT applied, and retrying cannot
///   help: <see cref="InsufficientFundsException"/>, <see cref="LedgerInvariantViolationException"/> and argument
///   exceptions (both bugs).</item>
/// <item><b>The key is APPLIED, by another intent</b>: <see cref="IdempotencyConflictException"/>. Money already moved
///   under this key (its transaction id is on the exception); the request the caller holds now differs from the one
///   applied — a bug, or code changed between an attempt and its retry. Never compensate on it; alert.</item>
/// <item><b>Anything else</b> — <see cref="OperationCanceledException"/> from the caller's token,
///   <see cref="ObjectDisposedException"/> while the host shuts down, an exception from a caller's compute function, an
///   exception nobody expected — only says that THIS call stopped. It says NOTHING about the key, which an earlier
///   attempt may have applied: never compensate on it (a void or refund under a new key could move money twice). Stop
///   retrying, settle the key later with the same key (recovery), and treat an unexpected type as a bug. Nothing here
///   is retried in a loop, so an error that can never pass stops and shows instead of being resent forever.</item>
/// </list>
/// The caller's token never cancels a COMMIT once sent; a COMMIT that fails or outlives Npgsql's command timeout is
/// reported as <see cref="LedgerOutcomeUnknownException"/>.
/// </remarks>
public interface ILedger
{
    /// <summary>
    /// Applies a transaction with fixed postings. Calling again with the same key and the same intent
    /// returns <see cref="PostingStatus.AlreadyApplied"/> and moves nothing.
    /// </summary>
    /// <exception cref="InsufficientFundsException">An account would go below zero; nothing was applied.</exception>
    /// <exception cref="IdempotencyConflictException">The key is applied, but by a different intent; never compensate.</exception>
    /// <exception cref="LedgerInvariantViolationException">A database invariant rejected the transaction; a bug.</exception>
    /// <exception cref="LedgerOutcomeUnknownException">
    /// The transaction may or may not be applied. Retry with the SAME key to find out — never with a new key.
    /// </exception>
    /// <exception cref="LedgerUnavailableException">Nothing was applied; retry later with the SAME key.</exception>
    Task<PostingResult> PostAsync(LedgerCommand command, CancellationToken cancellationToken);

    /// <summary>
    /// Applies a transaction whose amounts depend on balances: the accounts in
    /// <paramref name="accountsToLock"/> are locked (ascending id), their balances are passed to
    /// <paramref name="compute"/>, and the returned postings are applied in the same database transaction.
    /// </summary>
    /// <param name="intent">Caller-stated intent (for example the round outcome); hashed with kind and reference.</param>
    /// <param name="accountsToLock">Every account the computed postings may touch.</param>
    /// <param name="compute">
    /// Pure and deterministic. Not called when the key was already applied. May only post to locked accounts.
    /// </param>
    /// <remarks>Throws as <see cref="PostAsync"/> does (see the error contract on <see cref="ILedger"/>).</remarks>
    Task<PostingResult> PostComputedAsync(
        IdempotencyKey key,
        TransactionKind kind,
        LedgerReference? reference,
        string intent,
        IReadOnlyCollection<AccountId> accountsToLock,
        Func<IReadOnlyDictionary<AccountId, long>, IEnumerable<Posting>> compute,
        CancellationToken cancellationToken);
}

/// <summary>Account lookup and creation. Every account opens with a zero balance.</summary>
public interface ILedgerAccounts
{
    /// <summary>Returns the account of this kind and owner, creating it if needed (idempotent).</summary>
    /// <param name="ownerId">Player, bot, round... id; <c>null</c> for the single system account of a kind.</param>
    Task<AccountId> EnsureAccountAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken);

    /// <summary>
    /// Committed balance at the time of the read — for display only. Decisions about money are taken
    /// inside a ledger transaction (<see cref="ILedger.PostComputedAsync"/>), never from this value.
    /// </summary>
    Task<long> GetBalanceAsync(AccountId account, CancellationToken cancellationToken);

    /// <summary>
    /// Committed balance of the account of this kind and owner — for display only, like
    /// <see cref="GetBalanceAsync"/> — or null when no such account exists. Never creates one.
    /// </summary>
    Task<long?> FindBalanceAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken);

    /// <summary>
    /// The <see cref="PlayerBalances"/> of these players, in ONE read — for display only, like
    /// <see cref="FindBalanceAsync"/>. A player without accounts is left out; one with a single account of the two is a
    /// broken invariant (sign-up opens both in one transaction): <see cref="LedgerInvariantViolationException"/>.
    /// </summary>
    Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken);

    /// <summary>
    /// The <see cref="PlayerBalances"/>, in ONE read, of every player whose main or safe account a ledger transaction
    /// touched: empty when it touched none, or does not exist. What an outbox consumer reads instead of trusting its
    /// message (it is a notification, not proof).
    /// </summary>
    Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesTouchedByAsync(long transactionId, CancellationToken cancellationToken);
}

public enum PostingStatus
{
    /// <summary>Applied by this call.</summary>
    Applied,

    /// <summary>Applied earlier with the same key and intent; this call moved nothing.</summary>
    AlreadyApplied,
}

/// <summary>An entry as written: <see cref="BalanceAfter"/> is the account balance right after it.</summary>
public readonly record struct AppliedEntry(AccountId Account, long Amount, long BalanceAfter);

/// <param name="Entries">
/// The entries of the transaction, sorted by account. For <see cref="PostingStatus.AlreadyApplied"/> they
/// describe the ORIGINAL application: <see cref="AppliedEntry.BalanceAfter"/> is historical, not current.
/// </param>
public sealed record PostingResult(PostingStatus Status, long TransactionId, IReadOnlyList<AppliedEntry> Entries);

/// <summary>An account would go below zero. Nothing was applied; retrying with the same key is safe.</summary>
/// <param name="account">
/// The account that could not cover its debit (entries are written one statement per account, in order, so
/// the failing one is known). <c>null</c> only if that ordering assumption ever breaks — never guessed.
/// </param>
public sealed class InsufficientFundsException(AccountId? account)
    : Exception(account is { } a
        ? $"Account {a} has insufficient funds; nothing was applied."
        : "One of the debited accounts has insufficient funds; nothing was applied.")
{
    public AccountId? Account { get; } = account;
}

/// <summary>
/// The key is APPLIED — by a different intent than the one in this request. Money already moved under it (ledger
/// transaction <see cref="AppliedTransactionId"/>): never compensate on this exception. Always a bug in the caller, or
/// code that changed between an attempt and its retry.
/// </summary>
public sealed class IdempotencyConflictException(IdempotencyKey key, long appliedTransactionId)
    : Exception($"Idempotency key '{key}' is already applied (ledger transaction {appliedTransactionId}) with a different intent.")
{
    public IdempotencyKey Key { get; } = key;

    /// <summary>The ledger transaction that holds the key: what actually happened under it.</summary>
    public long AppliedTransactionId { get; } = appliedTransactionId;
}

/// <summary>
/// What the ledger DOES know when it cannot say whether a request was applied
/// (<see cref="LedgerOutcomeUnknownException.Cause"/>). None of the three is "not applied".
/// </summary>
public enum UnknownOutcomeCause
{
    /// <summary>THIS call sent its COMMIT, and the COMMIT failed or has no answer: this call may have applied the key.</summary>
    CommitUnanswered = 0,

    /// <summary>
    /// This call sent no COMMIT and applied nothing: it gave up — on a timeout, or on the caller's token — waiting for
    /// ANOTHER attempt that holds the key and had not ended. That attempt may still commit, or roll back.
    /// </summary>
    KeyHeldByAnotherAttempt,

    /// <summary>
    /// This call sent no COMMIT and applied nothing — and the key IS applied: a committed transaction of another
    /// attempt holds it. This call could not read what that one applied — the caller's token ended the read, or a lock
    /// or statement timeout did, or the connection was lost under it — or could not find it.
    /// What is not known is only whether it was applied with THIS request's intent.
    /// </summary>
    KeyAppliedByAnotherAttempt,
}

/// <summary>
/// The transaction may or may not have been applied: the COMMIT failed or got no answer, or this call gave up (on a
/// timeout or on the caller's token) on another attempt with the same key — one still in flight, or one that committed
/// and whose result this call could not read. Retry with the SAME key: the result tells whether it was applied. Never
/// retry with a new key.
/// </summary>
/// <param name="cause">What the ledger knows of the key: <see cref="UnknownOutcomeCause"/>.</param>
public sealed class LedgerOutcomeUnknownException(
    IdempotencyKey key, Exception innerException, UnknownOutcomeCause cause = UnknownOutcomeCause.CommitUnanswered)
    : Exception($"Outcome of ledger transaction '{key}' is unknown; retry with the same key.", innerException)
{
    public IdempotencyKey Key { get; } = key;

    /// <summary>
    /// Which of the three it was. A caller may conclude "nothing of this key is applied" from
    /// <see cref="UnknownOutcomeCause.KeyHeldByAnotherAttempt"/> alone, and only if it knows what every other attempt
    /// with the key did (the bet writer: it alone sends its batch's key, one attempt after the other, and remembers
    /// whether one of them may have applied it). From the other two, never: one says this call may have applied the
    /// key, the other that somebody did.
    /// </summary>
    public UnknownOutcomeCause Cause { get; } = cause;
}

/// <summary>
/// The database could not be used just now (connection lost, timeout, overload, a deadlock that kept recurring)
/// and this call applied NOTHING. Transient: retry later with the SAME key.
/// </summary>
public sealed class LedgerUnavailableException(IdempotencyKey key, Exception innerException)
    : Exception($"Ledger transaction '{key}' was not applied: the database is unavailable; retry with the same key.", innerException)
{
    public IdempotencyKey Key { get; } = key;
}

/// <summary>
/// The transaction cannot be applied as stated: a database invariant or constraint rejected it (unbalanced, too few
/// entries, unknown account, beyond the JavaScript-safe range...) or it breaks a rule of the ledger (a computed posting
/// outside the locked accounts). Nothing was applied. Always a bug; retrying cannot help.
/// </summary>
public sealed class LedgerInvariantViolationException(string message, Exception? innerException = null)
    : Exception(message, innerException);
