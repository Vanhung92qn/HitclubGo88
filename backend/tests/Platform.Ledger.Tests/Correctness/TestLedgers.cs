using System.Collections.Concurrent;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Correctness;

/// <summary>Ledgers over a data source of the test's own — still logged in as the RUNTIME role, like the hosts.</summary>
internal static class RuntimeLedger
{
    /// <summary>
    /// For tests that need another pool (bounded, or none) or a proxy in the path. Everything else, the role included,
    /// comes from <see cref="TestDatabase.App"/>.
    /// </summary>
    public static NpgsqlDataSource CreateDataSource(TestDatabase db, Action<NpgsqlConnectionStringBuilder> configure)
    {
        var builder = new NpgsqlConnectionStringBuilder(db.AppConnectionString);
        configure(builder);
        return NpgsqlDataSource.Create(builder);
    }

    public static PostgresLedger Create(NpgsqlDataSource dataSource) => TestDatabase.LedgerOver(dataSource);
}

internal static class Commands
{
    /// <summary>The only way coins enter: a coin_issue from the issuance account.</summary>
    public static LedgerCommand Issue(string key, AccountId issuance, AccountId to, long amount) =>
        LedgerCommand.Create(
            IdempotencyKey.From(key),
            TransactionKind.CoinIssue,
            [new Posting(issuance, -amount), new Posting(to, amount)]);

    public static LedgerCommand Transfer(string key, AccountId from, AccountId to, long amount) =>
        LedgerCommand.Create(
            IdempotencyKey.From(key),
            TransactionKind.Transfer,
            [new Posting(from, -amount), new Posting(to, amount)]);

    /// <summary>Expected entries in the order the ledger reports them: ascending account id (never assumed from creation order).</summary>
    public static AppliedEntry[] Sorted(params AppliedEntry[] entries) => [.. entries.OrderBy(e => e.Account.Value)];
}

internal static class Accounts
{
    /// <summary>A player account, funded through a coin issue when <paramref name="funds"/> is positive.</summary>
    public static async Task<AccountId> PlayerAsync(TestDatabase db, long playerId, long funds, CancellationToken cancellationToken)
    {
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, playerId, cancellationToken);
        if (funds > 0)
        {
            var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, cancellationToken);
            await db.Ledger.PostAsync(Commands.Issue($"issue:fund:player-{playerId}", issuance, player, funds), cancellationToken);
        }

        return player;
    }
}

/// <summary>
/// A fault for <see cref="PostgresLedger.FaultInjector"/> that fires ONCE, at one point, and records every point the
/// ledger passed — so a test proves its fault was actually reached, and the retry that follows runs clean.
/// </summary>
internal sealed class OneShotFault(LedgerFaultPoint target, Func<NpgsqlConnection, CancellationToken, Task> fault)
{
    private readonly ConcurrentQueue<LedgerFaultPoint> _passed = new();
    private int _fired;

    public bool Fired => Volatile.Read(ref _fired) == 1;

    public IReadOnlyCollection<LedgerFaultPoint> Passed => [.. _passed];

    public Task InjectAsync(LedgerFaultPoint point, NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        _passed.Enqueue(point);
        return point == target && Interlocked.Exchange(ref _fired, 1) == 0
            ? fault(connection, cancellationToken)
            : Task.CompletedTask;
    }
}

/// <summary>
/// Holds the call that claimed the idempotency key — right after its claim, before any entry — until
/// <paramref name="blockedSessions"/> other sessions are blocked behind that claim inside PostgreSQL. Only the first
/// claim is held: with a broken key every call would claim, and no claim should wait for a race that cannot happen.
/// </summary>
internal sealed class ClaimantHold(NpgsqlDataSource owner, int blockedSessions)
{
    private int _claims;
    private long _mostBlocked;

    /// <summary>How many calls claimed the key (reached <see cref="LedgerFaultPoint.AfterKeyClaimed"/>).</summary>
    public int Claims => Volatile.Read(ref _claims);

    /// <summary>The most sessions seen blocked behind the first claim.</summary>
    public long MostBlocked => Interlocked.Read(ref _mostBlocked);

    public async Task InjectAsync(LedgerFaultPoint point, NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        if (point != LedgerFaultPoint.AfterKeyClaimed || Interlocked.Increment(ref _claims) != 1)
        {
            return;
        }

        var blocked = await Backends.WaitForBlockedAsync(owner, connection.ProcessID, blockedSessions, cancellationToken);
        Interlocked.Exchange(ref _mostBlocked, blocked);
    }
}
