using System.Collections.Concurrent;
using System.Reflection;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Cluster;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Lobby;
using Platform.GameHost.Realtime.Dialects;

namespace Platform.GameHost.Tests;

/// <summary>
/// The resync of <see cref="LobbyPush"/> over more than one batch (docs/THIET-KE-P4.md §4.5.4, §4.6): a lobby's offer that
/// threw is told once, after the round's own line, whatever ends the round — its end, a later batch's read that fails, the
/// host stopping — and a round whose offers all went tells none (review P4.6 round 11: a stop cut a round short and its
/// faults went untold; round 12: the round read to its end was checked for the line's presence alone). The badges
/// (docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4): read again a batch at a time; read after LogIns turn by turn with the resyncs, on
/// the one background loop — neither waits behind the other's backlog; a read that fails told a line a minute at most; a
/// queue completed under the loop ends it and fails the host, never a spin.
/// </summary>
public sealed class LobbyPushTests
{
    private const string OffersFailed =
        "Offering the lobby balances read again after the bus reconnected failed 1 time(s); the other offers went on";

    private static readonly string ReadAgain =
        $"Lobby balances read again after the bus reconnected: {LobbyPush.ResyncBatch + 1} player(s) in ";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_resync_read_to_its_end_tells_its_offer_faults_once_after_its_own_line()
    {
        var thrower = new Listener { Throws = true };
        var logs = new Lines();
        using var push = NewPush(TwoBatches(thrower), new Ledger { SecondBatch = SecondBatch.Answers }, logs);

        await push.ResyncAsync(Ct);

        Assert.Equal(1, thrower.Calls);
        Assert.Collection(
            logs.All,
            line => Assert.StartsWith(ReadAgain, line, StringComparison.Ordinal),
            line => Assert.Equal(OffersFailed, line));
    }

    [Fact]
    public async Task A_resync_whose_offers_all_went_tells_no_faults()
    {
        var logs = new Lines();
        using var push = NewPush(TwoBatches(new Listener()), new Ledger { SecondBatch = SecondBatch.Answers }, logs);

        await push.ResyncAsync(Ct);

        Assert.StartsWith(ReadAgain, Assert.Single(logs.All), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_resync_whose_later_read_fails_tells_its_offer_faults_after_the_database_line()
    {
        var thrower = new Listener { Throws = true };
        var logs = new Lines();
        using var push = NewPush(TwoBatches(thrower), new Ledger { SecondBatch = SecondBatch.Fails }, logs);

        await push.ResyncAsync(Ct);

        Assert.Equal(1, thrower.Calls);
        Assert.Equal(
            [
                "Lobby balances not read again after the bus reconnected, for a reason other than the database being unavailable",
                OffersFailed,
            ],
            logs.All);
    }

    [Fact]
    public async Task A_resync_cut_short_by_the_host_stopping_still_tells_its_offer_faults()
    {
        var thrower = new Listener { Throws = true };
        var ledger = new Ledger { SecondBatch = SecondBatch.Waits };
        var logs = new Lines();
        using var push = NewPush(TwoBatches(thrower), ledger, logs);
        using var stopping = new CancellationTokenSource();

        var resync = push.ResyncAsync(stopping.Token);
        await ledger.SecondBatchStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        // The host stops while the second batch is read: the first was offered, and one of its offers threw.
        Assert.Equal(1, thrower.Calls);
        await stopping.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => resync.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.Equal([OffersFailed], logs.All);
    }

    [Fact]
    public async Task A_resync_reads_every_lobbys_badges_a_batch_at_a_time_after_its_balances_and_offers_each_its_own()
    {
        var listeners = Enumerable.Range(0, LobbyPush.ResyncBatch + 1).Select(_ => new Listener()).ToList();
        var directory = new LobbyDirectory();
        for (var player = 1; player <= listeners.Count; player++)
        {
            _ = directory.Join(player, listeners[player - 1]);
        }

        var reads = new ConcurrentQueue<string>();
        var badges = new Badges(reads) { Lit = new HashSet<long> { 1, LobbyPush.ResyncBatch + 1 } };
        using var push = NewPush(directory, new Ledger { SecondBatch = SecondBatch.Answers, Reads = reads }, new Lines(), badges);

        await push.ResyncAsync(Ct);

        Assert.Equal(["balances 1000", "badges 1000", "balances 1", "badges 1"], reads);
        // The lobbies whose badges changed, and no other: a cmd 104 each.
        Assert.Equal((1, 1, 2), (listeners[0].TickerCalls, listeners[^1].TickerCalls, listeners.Sum(listener => listener.TickerCalls)));
    }

    [Fact]
    public async Task Badge_reads_after_logins_and_resyncs_take_turns_on_the_background_loop()
    {
        var directory = new LobbyDirectory();
        var asking = directory.Join(1, new Listener());
        _ = directory.Join(2, new Listener());
        _ = directory.Join(3, new Listener());
        var reads = new ConcurrentQueue<string>();
        var ledger = new Ledger
        {
            SecondBatch = SecondBatch.Answers,
            Reads = reads,
            FirstReadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var badgeAsks = new BadgeQueue(RealtimeMetrics.Unread, TimeProvider.System, NullLogger<BadgeQueue>.Instance);
        using var push = NewPush(directory, ledger, new Lines(), new Badges(reads), badgeAsks);
        // Three batches of LogIns wait when the bus comes back: a house logging in again after a colour switch.
        for (var ask = 0; ask < 3 * LobbyPush.BadgeBatch; ask++)
        {
            badgeAsks.Ask(asking);
        }

        await push.OnResyncedAsync(Ct);
        await push.StartAsync(Ct);
        // The bus comes back again while the first resync reads.
        await ledger.FirstReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await push.OnResyncedAsync(Ct);
        ledger.FirstReadGate.SetResult();

        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (reads.Count < 7)
            {
                await Task.Delay(20, timeout.Token);
            }
        }

        await push.StopAsync(Ct);
        Assert.Equal(
            [
                // The first resync waited for none of the LogIns' batches; the first batch, for no second resync.
                "balances 3", "badges 3",
                "badges 1",
                "balances 3", "badges 3",
                "badges 1",
                "badges 1",
            ],
            reads);
    }

    [Fact]
    public async Task Badge_reads_after_logins_that_fail_are_told_a_line_a_minute_at_most()
    {
        static string Failed(int heldBack) =>
            $"The badges of 1 lobby(ies) after their LogIn were not read, for a reason other than the database being unavailable ({heldBack} more such lines held back)";

        var directory = new LobbyDirectory();
        var member = directory.Join(1, new Listener());
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var logs = new Lines();
        using var push = NewPush(directory, new Ledger { SecondBatch = SecondBatch.Answers }, logs, new Badges(new()) { Fails = true }, time: clock);
        BadgeAsk[] asks = [new(member, 0)];

        await push.ReadBadgesAsync(asks, Ct);
        await push.ReadBadgesAsync(asks, Ct);
        clock.Advance(TimeSpan.FromMinutes(1));
        await push.ReadBadgesAsync(asks, Ct);

        Assert.Equal([Failed(0), Failed(1)], logs.All);
    }

    /// <summary>
    /// A queue the loop waits on, completed while the host runs: waited on, it answers "nothing more" at once, every turn — a
    /// loop spinning on it. Nothing completes them; if anything ever does, the loop ends and fails the host, as every loop of
    /// the host that ends while it runs (<see cref="Platform.Infrastructure.Hosting.BackgroundLoops"/>). Reached through
    /// their private fields: no way to complete them is given to the code.
    /// </summary>
    [Theory]
    [InlineData("resyncs")]
    [InlineData("badges")]
    public async Task A_queue_completed_while_the_push_runs_ends_its_loop_and_fails_the_host_instead_of_spinning(string queue)
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        var badgeAsks = new BadgeQueue(RealtimeMetrics.Unread, TimeProvider.System, NullLogger<BadgeQueue>.Instance);
        using var push = NewPush(new LobbyDirectory(), new Ledger { SecondBatch = SecondBatch.Answers }, new Lines(), badgeAsks: badgeAsks);
        if (queue == "resyncs")
        {
            ((Channel<bool>)typeof(LobbyPush).GetField("_resyncNow", Private)!.GetValue(push)!).Writer.Complete();
        }
        else
        {
            ((Channel<BadgeAsk>)typeof(BadgeQueue).GetField("_asks", Private)!.GetValue(badgeAsks)!).Writer.Complete();
        }

        await push.StartAsync(Ct);

        var ended = await Assert.ThrowsAsync<InvalidOperationException>(() => push.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.Equal("A loop of the lobby's pushes ended while it was running: a queue it waits on was completed.", ended.Message);
    }

    /// <summary>One lobby player more than a batch reads; player 1's lobby, the first offered, throws.</summary>
    private static LobbyDirectory TwoBatches(Listener first)
    {
        var directory = new LobbyDirectory();
        _ = directory.Join(1, first);
        for (long player = 2; player <= LobbyPush.ResyncBatch + 1; player++)
        {
            _ = directory.Join(player, new Listener());
        }

        return directory;
    }

    private static LobbyPush NewPush(
        LobbyDirectory directory,
        ILedgerAccounts ledger,
        ILogger<LobbyPush> logs,
        ILobbyBadges? badges = null,
        BadgeQueue? badgeAsks = null,
        TimeProvider? time = null)
    {
        var metrics = RealtimeMetrics.Unread;
        var clock = time ?? TimeProvider.System;
        var database = new DatabaseWork(ledger, clock, new DatabaseGate(metrics, clock));
        return new LobbyPush(
            directory,
            new TickerBoard(SunwinSocketDialect.Instance),
            database,
            badges ?? new NoLobbyBadges(),
            badgeAsks ?? new BadgeQueue(metrics, clock, NullLogger<BadgeQueue>.Instance),
            new NoBus(),
            metrics,
            clock,
            logs);
    }

    private sealed class Listener : ILobbyListener
    {
        public bool Throws { get; init; }

        public int Calls { get; private set; }

        /// <summary>The cmd 104 pushes queued: the ticker changed, or the lobby's badges did.</summary>
        public int TickerCalls { get; private set; }

        public bool BalanceOffered(LobbyMember member)
        {
            Calls++;
            return Throws ? throw new InvalidOperationException("a socket's line that threw") : true;
        }

        public void TickerChanged() => TickerCalls++;

        public void NewsPublished()
        {
        }
    }

    /// <summary>How the second batch's read goes.</summary>
    private enum SecondBatch
    {
        Answers,
        Fails,
        Waits,
    }

    /// <summary>
    /// The ledger as a resync reads it: the second batch's read answers, fails, or waits until cancelled; each read written in
    /// <see cref="Reads"/> when given, and the first held at <see cref="FirstReadGate"/> when given.
    /// </summary>
    private sealed class Ledger : ILedgerAccounts
    {
        private int _reads;

        public required SecondBatch SecondBatch { get; init; }

        public TaskCompletionSource SecondBatchStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ConcurrentQueue<string>? Reads { get; init; }

        public TaskCompletionSource? FirstReadGate { get; init; }

        public TaskCompletionSource FirstReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken)
        {
            Reads?.Enqueue($"balances {playerIds.Count}");
            if (FirstReadGate is { } gate && Interlocked.Increment(ref _reads) == 1)
            {
                FirstReadStarted.TrySetResult();
                await gate.Task.WaitAsync(cancellationToken);
            }

            if (playerIds.Contains(LobbyPush.ResyncBatch + 1))
            {
                SecondBatchStarted.TrySetResult();
                if (SecondBatch == SecondBatch.Fails)
                {
                    throw new InvalidOperationException("a read that failed");
                }

                if (SecondBatch == SecondBatch.Waits)
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
            }

            return [.. playerIds.Order().Select(id => new PlayerBalances(id, Gold: 1_000, GoldSeq: 2, Safe: 0, SafeSeq: 0))];
        }

        public Task<long?> FindBalanceAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesTouchedByAsync(long transactionId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountId> EnsureAccountAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<long> GetBalanceAsync(AccountId account, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>
    /// The badges as a resync and the reads after LogIns find them: <c>(1, false)</c> for the players <see cref="Lit"/>, none for
    /// the others; each read written in the reads given, by its number of players; every read failing when <see cref="Fails"/>.
    /// </summary>
    private sealed class Badges(ConcurrentQueue<string> reads) : ILobbyBadges
    {
        public HashSet<long> Lit { get; init; } = [];

        public bool Fails { get; init; }

        public Task<IReadOnlyDictionary<long, InboxBadge>> ReadAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken)
        {
            reads.Enqueue($"badges {playerIds.Count}");
            return Fails
                ? throw new InvalidOperationException("a read that failed")
                : Task.FromResult<IReadOnlyDictionary<long, InboxBadge>>(
                    playerIds.Distinct().ToDictionary(player => player, player => Lit.Contains(player) ? new InboxBadge(1, NewNews: false) : default));
        }
    }

    /// <summary>The bus of a push: it never delivers — the tests call the push themselves — and lets a push be started.</summary>
    private sealed class NoBus : IClusterBus
    {
        public void Publish(ClusterEvent clusterEvent) => throw new NotSupportedException();

        public Task PublishAsync(IReadOnlyList<ClusterEvent> events, CancellationToken cancellationToken) => throw new NotSupportedException();

        public IDisposable Subscribe(IClusterSubscriber handler) => new Unsubscribe();

        private sealed class Unsubscribe : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }

    private sealed class Lines : ILogger<LobbyPush>
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public IReadOnlyList<string> All => [.. _lines];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _lines.Enqueue(formatter(state, exception));
    }
}
