using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>A gen-B live game (2305, 2306) over its own database: the world's Dealer and players and clock, the catalog's rules for the money.</summary>
internal sealed class LiveGenBWorld
{
    private LiveGenBWorld(LiveWorld world, LiveBetStore store, LiveLease lease)
    {
        World = world;
        Store = store;
        Lease = lease;
    }

    public LiveWorld World { get; }

    public LiveBetStore Store { get; }

    public LiveLease Lease { get; }

    private static LiveRulesCatalog Catalog { get; } = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<LiveGenBWorld> CreateAsync(TestDatabase db, short game)
    {
        var world = await LiveWorld.CreateAsync(db, Ct, game: game);
        var store = new LiveBetStore(db.App, db.Ledger, Catalog, TimeProvider.System);
        var lease = await store.TryAcquireLeaseAsync(game, "host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct)
            ?? throw new InvalidOperationException("The lease is held elsewhere.");
        return new LiveGenBWorld(world, store, lease);
    }

    /// <summary>The Dealer opens round <paramref name="session"/> (a minute to bet) and ours opens on it.</summary>
    public async Task<LiveBetRoundRecord> OpenAsync(long session)
    {
        await World.DealerOpensAsync(session, TimeSpan.FromMinutes(1), Ct);
        return await Store.OpenNextAsync(Lease, Timing, Ct) ?? throw new InvalidOperationException("The round did not open.");
    }

    public Task<LiveBetBatchOutcome> BetAsync(long roundId, params LiveBetRequest[] requests) => Store.PostBetBatchAsync(Batch(roundId, requests), Ct);

    /// <summary>Closes the round, its window moved into the past.</summary>
    public async Task CloseAsync(LiveBetRoundRecord round)
    {
        await World.ShiftAsync(round.Id, TimeSpan.FromMinutes(2), Ct);
        Assert.Equal(1, await Store.CloseDueAsync(Lease, Ct));
    }

    /// <summary>Closes the round and has the Dealer give <paramref name="raw"/>: due to be settled.</summary>
    public async Task CloseOnAsync(LiveBetRoundRecord round, string raw)
    {
        await CloseAsync(round);
        Assert.Equal(LiveSettleResult.Settled, (await World.DealerResultAsync(round.SessionId, raw, Ct)).Result);
    }

    /// <summary>Settles a round due to be, its escrow — if any player bet — emptied.</summary>
    public async Task SettleAsync(LiveBetRoundRecord round)
    {
        Assert.True(await Store.SettleAsync(Lease, round.Id, Ct));
        Assert.Equal(0, await World.EscrowAsync(round.Id, Ct) ?? 0);
    }

    /// <summary>Closes the round, has the Dealer give <paramref name="raw"/>, and settles on it.</summary>
    public async Task SettleOnAsync(LiveBetRoundRecord round, string raw)
    {
        await CloseOnAsync(round, raw);
        await SettleAsync(round);
    }

    /// <summary>The ledger's invariants hold, and the reconciliation, settling every round again by the catalog's rules, finds nothing.</summary>
    public async Task AssertHoldsAsync()
    {
        var invariants = await LedgerInvariants.CheckAsync(World.Db, Ct);
        Assert.True(invariants.Accounts > 0);
        Assert.Empty(invariants.Violations);
        Assert.Empty((await ReconcileAsync()).Violations);
    }

    public Task<ReconciliationReport> ReconcileAsync() => new LedgerReconciler(
        World.Db.App, new OutboxMonitor(World.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
        NullLogger<LedgerReconciler>.Instance, null, Catalog).RunAsync(Ct);
}
