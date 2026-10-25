using System.Text.RegularExpressions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Outbox;

namespace Platform.Infrastructure.Operations;

/// <summary>A transfer as <see cref="HarnessTransfer"/> posted it.</summary>
/// <param name="CommittedAt">When the posting returned — its transaction committed — before the relay was woken: the
/// moment a ledger change exists, from which V15 measures.</param>
public sealed record HarnessTransferResult(PostingResult Posting, DateTimeOffset CommittedAt);

/// <summary>Which way a <see cref="HarnessTransfer"/> moves coins.</summary>
public enum HarnessTransferDirection
{
    /// <summary>From the player's main account to its safe.</summary>
    ToSafe,

    /// <summary>From the player's safe back to its main account.</summary>
    ToMain,
}

/// <summary>
/// Moves coins between the main and the safe account of a player the end-to-end harness created — a ledger transaction like
/// any other, posted by <see cref="PostgresLedger"/>, whose outbox message the worker's consumer publishes to the game hosts
/// (docs/THIET-KE-P4.md §7, V15: a ledger change reaches every tab of the player). The worker's <c>e2e-transfer</c> command
/// runs it, from e2e/run.sh on the VPS.
/// </summary>
/// <remarks>
/// Bounded to what the harness needs: players named as the harness names its own (e2e + 9 digits), between their own two
/// accounts — a player's total never changes — and at most <see cref="MaxAmount"/> coins. Who may run it at all is whoever
/// may run a command in the worker's container: the operator.
/// </remarks>
public sealed partial class HarnessTransfer(NpgsqlDataSource dataSource, PostgresLedger ledger, TimeProvider time)
{
    public const long MaxAmount = 1_000;

    /// <summary>
    /// The transfer, applied — or already applied under the same <paramref name="key"/> — and the outbox relay woken. Null
    /// when no player has that name.
    /// </summary>
    /// <param name="key">The caller's own key for this transfer: 8 to 64 of [A-Za-z0-9_-]. The same key moves coins once.</param>
    public async Task<HarnessTransferResult?> MoveAsync(
        string username, HarnessTransferDirection direction, long amount, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(username);
        ArgumentNullException.ThrowIfNull(key);
        if (!HarnessPlayer().IsMatch(username))
        {
            throw new ArgumentException($"'{username}' is not a player of the end-to-end harness (e2e + 9 digits).", nameof(username));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(amount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(amount, MaxAmount);
        if (!CallerKey().IsMatch(key))
        {
            throw new ArgumentException("The key must be 8 to 64 of [A-Za-z0-9_-].", nameof(key));
        }

        if (await PlayerIdAsync(username, cancellationToken).ConfigureAwait(false) is not { } playerId)
        {
            return null;
        }

        var main = await ledger.EnsureAccountAsync(AccountKind.PlayerMain, playerId, cancellationToken).ConfigureAwait(false);
        var safe = await ledger.EnsureAccountAsync(AccountKind.PlayerSafe, playerId, cancellationToken).ConfigureAwait(false);
        var (from, to) = direction == HarnessTransferDirection.ToSafe ? (main, safe) : (safe, main);
        var posted = await ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From($"e2e-transfer:{username}:{key}"),
                TransactionKind.Transfer,
                [new Posting(from, -amount), new Posting(to, amount)]),
            cancellationToken).ConfigureAwait(false);
        var committedAt = time.GetUtcNow();

        // A long-running host wakes the relay from its OutboxWakeUp loop; a one-off process has none, and without the
        // notification the message waits for the relay's next poll. After the commit, in a transaction of its own (S5).
        await using (var notify = dataSource.CreateCommand($"SELECT pg_notify('{OutboxRelay.Channel}', '')"))
        {
            await notify.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return new HarnessTransferResult(posted, committedAt);
    }

    private async Task<long?> PlayerIdAsync(string username, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT id FROM identity.player WHERE username = $1");
        command.Parameters.Add(new NpgsqlParameter { Value = username });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long id ? id : null;
    }

    [GeneratedRegex("^e2e[0-9]{9}$", RegexOptions.CultureInvariant)]
    private static partial Regex HarnessPlayer();

    [GeneratedRegex("^[A-Za-z0-9_-]{8,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex CallerKey();
}
