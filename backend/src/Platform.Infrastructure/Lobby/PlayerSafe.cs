using System.Globalization;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Lobby;

/// <summary>Which way a <see cref="PlayerSafe"/> move goes.</summary>
public enum SafeMove
{
    /// <summary>From the player's main account into its safe: the client's cattienvaoket (SafePopup.ts:55-89).</summary>
    Deposit,

    /// <summary>From the player's safe back to its main account: the client's withdraw (SafePopup.ts:91-127).</summary>
    Withdrawal,
}

/// <summary>What a <see cref="PlayerSafe"/> move came to.</summary>
public abstract record SafeMoveOutcome
{
    /// <summary>
    /// The move is committed — by this request, or by an earlier attempt of it under the same key. Both balances are the
    /// ones its own entries wrote (<see cref="AppliedEntry.BalanceAfter"/>), never read again after the commit.
    /// </summary>
    public sealed record Moved(long Gold, long Safe, long TransactionId) : SafeMoveOutcome;

    /// <summary>The account the coins leave does not hold them: nothing moved, the key is not applied.</summary>
    public sealed record ShortOfFunds : SafeMoveOutcome;

    /// <summary>The database could not be used, and no attempt can have committed: nothing of this request moved.</summary>
    public sealed record Unavailable : SafeMoveOutcome;

    /// <summary>
    /// An attempt may have committed and none could tell: the player's balances, pushed to its lobbies by the outbox as for
    /// any posting (cmd 310), say what happened. Never to be read as "nothing moved".
    /// </summary>
    public sealed record Unknown : SafeMoveOutcome;
}

/// <summary>
/// Moves a player's coins between its main account and its safe (docs/HOP-DONG-TAI-KHOAN-SANH.md §1): ONE ledger transfer of
/// two entries, referenced <see cref="LedgerReferenceKind.SafeTransfer"/>. The ledger's non-negative rule on both accounts
/// decides every race — two devices moving the same coins, a bet taking them first — and its outbox message pushes the new
/// balances to every lobby of the player, as for any posting.
/// </summary>
/// <remarks>
/// The client sends no request id (SafePopup.ts:65-67, 102-104), and sends a request again only after a status 500 — an
/// access token that had to be refreshed, answered before any money is touched. So one request is one move, keyed
/// <c>safe:&lt;player&gt;:&lt;request&gt;</c> by its caller. An attempt the database could not answer is sent again under
/// that SAME key — never a new one (CLAUDE.md rule 10) — up to <see cref="MaxAttempts"/> in all; then the outcome is told
/// as it is: <see cref="SafeMoveOutcome.Unknown"/> once an attempt may have committed, <see cref="SafeMoveOutcome.Unavailable"/>
/// while none can have.
/// </remarks>
public sealed partial class PlayerSafe(NpgsqlDataSource dataSource, ILedger ledger, TimeProvider time, ILogger<PlayerSafe> logger)
{
    /// <summary>Attempts of one request: the first, and the ones sent again under its key.</summary>
    public const int MaxAttempts = 3;

    // Between attempts: long enough for a connection pool or a restarting database to recover, short enough for a
    // request the player is waiting on.
    private static readonly TimeSpan[] Pauses = [TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1)];

    /// <summary>The key of a request's move.</summary>
    public static IdempotencyKey KeyOf(long playerId, Guid requestId) =>
        IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"safe:{playerId}:{requestId:N}"));

    /// <summary>Moves <paramref name="amount"/> coins of <paramref name="playerId"/> the way <paramref name="move"/> says.</summary>
    /// <param name="requestId">The request's own id: the same id moves the coins once.</param>
    /// <exception cref="LedgerInvariantViolationException">The player has no main account or no safe (sign-up opens both).</exception>
    /// <remarks>
    /// Anything the ledger's contract calls a bug (an idempotency conflict, an invariant) and the caller's cancellation are
    /// not caught: they say only that this call stopped.
    /// </remarks>
    public async Task<SafeMoveOutcome> MoveAsync(long playerId, SafeMove move, long amount, Guid requestId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(amount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(amount, MoneyLimits.MaxAbsoluteAmount);
        if (!Enum.IsDefined(move))
        {
            throw new ArgumentOutOfRangeException(nameof(move), move, "Unknown safe move.");
        }

        var (main, safe) = await AccountsOfAsync(playerId, cancellationToken).ConfigureAwait(false);
        var (from, to) = move == SafeMove.Deposit ? (main, safe) : (safe, main);
        var command = LedgerCommand.Create(
            KeyOf(playerId, requestId),
            TransactionKind.Transfer,
            [new Posting(from, -amount), new Posting(to, amount)],
            new LedgerReference(LedgerReferenceKind.SafeTransfer, playerId));

        var mayHaveCommitted = false;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var posted = await ledger.PostAsync(command, cancellationToken).ConfigureAwait(false);
                return new SafeMoveOutcome.Moved(BalanceAfter(posted, main), BalanceAfter(posted, safe), posted.TransactionId);
            }
            catch (InsufficientFundsException)
            {
                // Final, whatever an earlier attempt did: the claim of the key waits for any attempt still holding it, so a
                // refusal here means no attempt applied it — and none can any more.
                return new SafeMoveOutcome.ShortOfFunds();
            }
            catch (LedgerOutcomeUnknownException unknown)
            {
                mayHaveCommitted = true;
                Log.AttemptUnknown(logger, command.Key.Value, attempt, unknown.Cause);
            }
            catch (LedgerUnavailableException unavailable)
            {
                Log.AttemptUnavailable(logger, command.Key.Value, attempt, DatabaseErrors.Describe(unavailable.InnerException ?? unavailable));
            }
            catch (Exception failure) when (mayHaveCommitted && failure is not OperationCanceledException)
            {
                // An earlier attempt may have committed, and this one ended in a way the ledger's contract does not name: it
                // says only that THIS call stopped. "Unknown" is the one true answer — anything else invites a second move.
                Log.OutcomeUnknownAfterFailure(logger, command.Key.Value, playerId, failure);
                return new SafeMoveOutcome.Unknown();
            }

            if (attempt == MaxAttempts)
            {
                if (mayHaveCommitted)
                {
                    Log.OutcomeUnknown(logger, command.Key.Value, playerId);
                    return new SafeMoveOutcome.Unknown();
                }

                return new SafeMoveOutcome.Unavailable();
            }

            await Task.Delay(Pauses[attempt - 1], time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The player's main account and safe, in one read through the unique index (kind, owner_id, asset).</summary>
    private async Task<(AccountId Main, AccountId Safe)> AccountsOfAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT a.kind, a.id FROM ledger.account AS a WHERE a.owner_id = $1 AND a.kind IN ($2, $3) AND a.asset = 1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)AccountKind.PlayerMain });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)AccountKind.PlayerSafe });

        AccountId? main = null;
        AccountId? safe = null;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var account = new AccountId(reader.GetInt64(1));
                if (reader.GetInt16(0) == (short)AccountKind.PlayerMain)
                {
                    main = account;
                }
                else
                {
                    safe = account;
                }
            }
        }

        return main is { } m && safe is { } s
            ? (m, s)
            : throw new LedgerInvariantViolationException(string.Create(
                CultureInfo.InvariantCulture,
                $"Player {playerId} has no {(main is null ? "main account" : "safe")}: sign-up opens the main account and the safe together."));
    }

    // The balance the transfer's own entry left on the account: exactly one entry per account in a transfer of two.
    private static long BalanceAfter(PostingResult posted, AccountId account) =>
        posted.Entries.Single(entry => entry.Account == account).BalanceAfter;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Safe move {Key}: attempt {Attempt} may have committed ({Cause}); sending it again under the same key")]
        public static partial void AttemptUnknown(ILogger logger, string key, int attempt, UnknownOutcomeCause cause);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Safe move {Key}: attempt {Attempt} found the database unavailable ({Reason}); nothing of it was applied")]
        public static partial void AttemptUnavailable(ILogger logger, string key, int attempt, string reason);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Safe move {Key} of player {Player}: its outcome is UNKNOWN after every attempt; the ledger holds the truth under that key")]
        public static partial void OutcomeUnknown(ILogger logger, string key, long player);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Safe move {Key} of player {Player}: its outcome is UNKNOWN — an earlier attempt may have committed and the next one failed; the ledger holds the truth under that key")]
        public static partial void OutcomeUnknownAfterFailure(ILogger logger, string key, long player, Exception exception);
    }
}
