using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Cluster;
using Platform.Core.Ledger;
using Platform.Infrastructure.Cluster;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Outbox;

/// <summary>
/// The consumer of ledger.transaction.applied (docs/THIET-KE-P4.md §4.6; V15): the players a transaction touched learn their
/// balances on the bus, read again from the ledger and never taken from the message; a send that fails leaves the message
/// pending (CLAUDE.md rule 19); a message that can never be delivered is told, not retried forever.
/// </summary>
public sealed class LedgerBalancePublisherTests(PostgresFixture fixture)
{
    /// <summary>Sunwin's: a mini slot's spin is not told (<see cref="BalancePushPolicy"/>).</summary>
    private static readonly BalancePushPolicy SpinsUntold = new(PushesSlotSpins: false);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_player_the_transaction_touched_learns_balances_read_from_the_ledger_not_from_the_message()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (alice, bob) = await TwoPlayersAsync(db);
        var transfer = await db.Ledger.PostAsync(Transfer("transfer:balances:alice-bob", alice, bob, 400), Ct);
        var bus = new RecordingBus();
        var publisher = new LedgerBalancePublisher(db.Ledger, bus, SpinsUntold, NullLogger<LedgerBalancePublisher>.Instance);

        // Anyone holding the runtime role can write a message: amounts in it are claims, only the transaction id is read.
        await publisher.HandleAsync(Message(1, $$"""{"transactionId":{{transfer.TransactionId}},"entries":[{"accountId":1,"amount":999999,"balanceAfter":999999}]}"""), Ct);

        Assert.Equal(
            [new PlayerBalances(1, 600, 2, 0, 0), new PlayerBalances(2, 400, 1, 0, 0)],
            bus.Published.Cast<PlayerBalancesChanged>().Select(e => e.Balances));
    }

    /// <summary>
    /// Sunwin's label must not tell a spin's result while the reels turn: its client asks when the machine stops. The generation-B
    /// clients' label is locked until the stop and shows the last pushed balance then: the spin is told like any transaction, its
    /// balances read from the ledger after its COMMIT (docs/cong/go88/HOP-DONG-MINI-SLOT.md §6).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_spin_publishes_its_players_balances_only_where_the_portal_tells_spins(bool pushesSlotSpins)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Slots.SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var taken = (await world.SpinAsync(player, Games.Slots.MiniPoker.MiniPokerMachine.Gid, 100, Slots.SlotWorld.OneLine, Ct)).Taken!;
        var payload = await db.ScalarAsync<string>(
            $"SELECT m.payload::text FROM outbox.message AS m WHERE (m.payload -> 'reference' ->> 'kind')::smallint = {LedgerReferenceKind.SlotSpin} AND (m.payload -> 'reference' ->> 'id')::bigint = {taken.SpinId}");
        var bus = new RecordingBus();
        var publisher = new LedgerBalancePublisher(db.Ledger, bus, new BalancePushPolicy(pushesSlotSpins), NullLogger<LedgerBalancePublisher>.Instance);

        await publisher.HandleAsync(Message(1, payload), Ct);

        if (!pushesSlotSpins)
        {
            Assert.Empty(bus.Published);
            return;
        }

        var told = Assert.Single(bus.Published.Cast<PlayerBalancesChanged>()).Balances;
        Assert.Equal(player.Id, told.PlayerId);
        Assert.Equal(await db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE id = {player.Main.Value}"), told.Gold);
    }

    [Fact]
    public async Task A_transaction_that_touched_no_player_publishes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var promo = await db.Ledger.EnsureAccountAsync(AccountKind.PromoBudget, null, Ct);
        var issue = await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("issue:balances:promo"), TransactionKind.CoinIssue, [new Posting(issuance, -100), new Posting(promo, 100)]),
            Ct);
        var bus = new RecordingBus();

        await new LedgerBalancePublisher(db.Ledger, bus, SpinsUntold, NullLogger<LedgerBalancePublisher>.Instance)
            .HandleAsync(Message(1, $$"""{"transactionId":{{issue.TransactionId}}}"""), Ct);

        Assert.Empty(bus.Published);
        Assert.Equal(0, bus.Calls);
    }

    [Theory]
    [InlineData("""{"kind":1}""")]
    [InlineData("""{"transactionId":"12"}""")]
    [InlineData("""{"transactionId":0}""")]
    [InlineData("""[]""")]
    [InlineData("""not json""")]
    public async Task A_message_that_names_no_transaction_is_acknowledged_and_told_as_an_error_never_retried_forever(string payload)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var bus = new RecordingBus();
        var log = new RecordingLogger<LedgerBalancePublisher>();

        await new LedgerBalancePublisher(db.Ledger, bus, SpinsUntold, log).HandleAsync(Message(7, payload), Ct);

        Assert.Equal(0, bus.Calls);
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains("Outbox message 7 names no ledger transaction", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Through_the_relay_a_bus_that_refuses_leaves_the_message_pending_and_the_retry_publishes_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (alice, bob) = await TwoPlayersAsync(db);
        await ExecuteAsync(db.Admin, "DELETE FROM outbox.message");
        await db.Ledger.PostAsync(Transfer("transfer:balances:retried", alice, bob, 10), Ct);
        var messageId = await db.ScalarAsync<long>("SELECT id FROM outbox.message");
        var bus = new RecordingBus(failures: 1);
        var options = FastOptions();
        options.RetryBaseDelay = TimeSpan.FromMilliseconds(100);

        await using (await RunningRelay.StartAsync(db.App, options, new LedgerBalancePublisher(db.Ledger, bus, SpinsUntold, NullLogger<LedgerBalancePublisher>.Instance)))
        {
            var final = await EventuallyAsync(() => ReadMessageAsync(db, messageId), row => row.Processed, "the message to be processed");

            // The refused send was a failure of the message, recorded: never acknowledged with its effect missing (rule 19).
            Assert.Equal(1, final.Attempts);
            Assert.Contains("the bus refused", final.LastError, StringComparison.Ordinal);
        }

        Assert.Equal(2, bus.Calls);
        Assert.Equal([1L, 2L], bus.Published.Cast<PlayerBalancesChanged>().Select(e => e.Balances.PlayerId));
    }

    [Fact]
    public async Task A_ledger_transfer_reaches_a_bus_subscriber_of_another_process_as_player_balance()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (alice, bob) = await TwoPlayersAsync(db);
        await ExecuteAsync(db.Admin, "DELETE FROM outbox.message");
        var sender = new PostgresClusterBus(db.App, TimeProvider.System, NullLogger<PostgresClusterBus>.Instance, TestMeterFactory.Shared);
        var receiver = new PostgresClusterBus(db.App, TimeProvider.System, NullLogger<PostgresClusterBus>.Instance, TestMeterFactory.Shared);
        await sender.StartAsync(Ct);
        await receiver.StartAsync(Ct);
        try
        {
            var subscriber = new BalanceSubscriber();
            using var subscription = receiver.Subscribe(subscriber);
            await subscriber.Listening.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
            await using var relay = await RunningRelay.StartAsync(db.App, FastOptions(), new LedgerBalancePublisher(db.Ledger, sender, SpinsUntold, NullLogger<LedgerBalancePublisher>.Instance));

            await db.Ledger.PostAsync(Transfer("transfer:balances:end-to-end", alice, bob, 250), Ct);

            var first = await subscriber.Events.Reader.ReadAsync(Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(15), Ct);
            var second = await subscriber.Events.Reader.ReadAsync(Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(15), Ct);
            Assert.Equal([new PlayerBalances(1, 750, 2, 0, 0), new PlayerBalances(2, 250, 1, 0, 0)], new[] { first, second }.OrderBy(b => b.PlayerId));
        }
        finally
        {
            await sender.StopAsync(CancellationToken.None);
            await receiver.StopAsync(CancellationToken.None);
            sender.Dispose();
            receiver.Dispose();
        }
    }

    /// <summary>Players 1 (1,000 coins) and 2 (none), each with a main and a safe account, as sign-up opens them.</summary>
    private static async Task<(AccountId Alice, AccountId Bob)> TwoPlayersAsync(TestDatabase db)
    {
        var alice = (await IssueAsync(db, "issue:balances:alice", 1, 1_000)).Entries.Single(e => e.Amount > 0).Account;
        var bob = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 2, Ct);
        await db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, 1, Ct);
        await db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, 2, Ct);
        return (alice, bob);
    }

    private static OutboxMessage Message(long id, string payload) =>
        new(id, PostgresLedger.OutboxTopic, payload, DateTimeOffset.UnixEpoch, FailedAttempts: 0);

    /// <summary>What was published and awaited; the first <paramref name="failures"/> sends are refused.</summary>
    private sealed class RecordingBus(int failures = 0) : IClusterBus
    {
        private readonly ConcurrentQueue<ClusterEvent> _published = new();
        private int _calls;

        public IReadOnlyList<ClusterEvent> Published => [.. _published];

        public int Calls => Volatile.Read(ref _calls);

        public void Publish(ClusterEvent clusterEvent) => throw new NotSupportedException("The consumer must await its sends.");

        public Task PublishAsync(IReadOnlyList<ClusterEvent> events, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) <= failures)
            {
                throw new InvalidOperationException("the bus refused the send");
            }

            foreach (var clusterEvent in events)
            {
                _published.Enqueue(clusterEvent);
            }

            return Task.CompletedTask;
        }

        public IDisposable Subscribe(IClusterSubscriber handler) => throw new NotSupportedException();
    }

    private sealed class BalanceSubscriber : IClusterSubscriber
    {
        public TaskCompletionSource Listening { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Channel<PlayerBalances> Events { get; } = Channel.CreateUnbounded<PlayerBalances>();

        public Task OnEventAsync(ClusterEvent clusterEvent, CancellationToken cancellationToken) =>
            clusterEvent is PlayerBalancesChanged changed ? Events.Writer.WriteAsync(changed.Balances, cancellationToken).AsTask() : Task.CompletedTask;

        public Task OnResyncedAsync(CancellationToken cancellationToken)
        {
            Listening.TrySetResult();
            return Task.CompletedTask;
        }
    }
}
