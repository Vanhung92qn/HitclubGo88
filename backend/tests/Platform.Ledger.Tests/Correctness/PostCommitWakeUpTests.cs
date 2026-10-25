using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Correctness;

/// <summary>
/// After its COMMIT a posting only signals <see cref="OutboxWakeUp"/>; the NOTIFY is sent later by the wake-up loop.
/// Regression (round-2 review): the posting used to send the NOTIFY itself, on a SECOND pooled session while its
/// first was still held, so postings that filled the pool each waited for a session only another waiter could free —
/// all of them stalled for the pool Timeout (measured on the VPS: 3,031 ms with a 2-session pool and a 3 s Timeout).
/// </summary>
public sealed class PostCommitWakeUpTests(PostgresFixture fixture)
{
    private const int Postings = 2;
    private const int PoolTimeoutSeconds = 3;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <param name="poolSize">2: the postings fill the pool. 4: room to spare (control).</param>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Postings_that_fill_the_pool_finish_at_once_and_the_relay_is_still_woken(int poolSize)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // Two transfers on disjoint accounts: no row lock links them, only the pool does.
        LedgerCommand[] transfers =
        [
            Commands.Transfer("transfer:wake-up:0001", await Accounts.PlayerAsync(db, 1, 10, Ct), await Accounts.PlayerAsync(db, 2, 0, Ct), 10),
            Commands.Transfer("transfer:wake-up:0002", await Accounts.PlayerAsync(db, 3, 10, Ct), await Accounts.PlayerAsync(db, 4, 0, Ct), 10),
        ];
        await using var listener = await NotificationCounter.ListenAsync(db.App, Ct);
        // The funding above woke the relay too: let those notifications land before counting.
        await listener.CollectForAsync(TimeSpan.FromMilliseconds(500), Ct);
        var before = listener.Count;
        await using var dataSource = RuntimeLedger.CreateDataSource(db, builder =>
        {
            builder.MaxPoolSize = poolSize;
            builder.Timeout = PoolTimeoutSeconds;
        });
        // The wake-up loop shares the small pool, as it shares the host's pool in production.
        using var wakeUp = new OutboxWakeUp(dataSource, NullLogger<OutboxWakeUp>.Instance);
        await wakeUp.StartAsync(Ct);
        var ledger = new PostgresLedger(dataSource, wakeUp, NullLogger<PostgresLedger>.Instance);
        // Both postings hold their session before either commits: the pool is full exactly as under load.
        var bothReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = 0;
        ledger.FaultInjector = async (point, _, ct) =>
        {
            if (point == LedgerFaultPoint.BeforeCommit)
            {
                if (Interlocked.Increment(ref ready) == Postings)
                {
                    bothReady.SetResult();
                }

                await bothReady.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            }
        };
        var watch = Stopwatch.StartNew();

        var results = await Task.WhenAll(transfers.Select(transfer => ledger.PostAsync(transfer, Ct)));

        var elapsed = watch.Elapsed;
        Assert.All(results, r => Assert.Equal(PostingStatus.Applied, r.Status));
        Assert.True(
            elapsed < TimeSpan.FromSeconds(1),
            $"{Postings} postings on a {poolSize}-session pool took {elapsed.TotalMilliseconds:F0} ms (pool Timeout {PoolTimeoutSeconds} s).");
        Assert.True(await listener.WaitForAtLeastAsync(before + 1, TimeSpan.FromSeconds(5), Ct), "The relay was never woken.");
        await wakeUp.StopAsync(Ct);
    }

    /// <summary>
    /// A transaction that issued NOTIFY takes a cluster-wide lock at COMMIT: a burst of commits must cost one
    /// notification (two at most: one being sent, one queued behind it), not one each.
    /// </summary>
    [Fact]
    public async Task A_burst_of_signals_costs_one_or_two_notifications()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var listener = await NotificationCounter.ListenAsync(db.App, Ct);
        using var wakeUp = new OutboxWakeUp(db.App, NullLogger<OutboxWakeUp>.Instance);
        await wakeUp.StartAsync(Ct);

        for (var i = 0; i < 1_000; i++)
        {
            wakeUp.Signal();
        }

        Assert.True(await listener.WaitForAtLeastAsync(1, TimeSpan.FromSeconds(5), Ct), "No notification at all.");
        // Anything still in flight arrives well within this.
        await listener.CollectForAsync(TimeSpan.FromSeconds(1), Ct);
        Assert.InRange(listener.Count, 1, 2);
        await wakeUp.StopAsync(Ct);
    }

    /// <summary>Counts the notifications received on the relay's channel by one listening session.</summary>
    private sealed class NotificationCounter : IAsyncDisposable
    {
        private readonly NpgsqlConnection _connection;
        private int _count;

        private NotificationCounter(NpgsqlConnection connection)
        {
            _connection = connection;
            _connection.Notification += (_, e) =>
            {
                if (e.Channel == OutboxRelay.Channel)
                {
                    Interlocked.Increment(ref _count);
                }
            };
        }

        public int Count => Volatile.Read(ref _count);

        public static async Task<NotificationCounter> ListenAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
        {
            var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            var counter = new NotificationCounter(connection);
            await using (var listen = new NpgsqlCommand("LISTEN " + OutboxRelay.Channel, connection))
            {
                await listen.ExecuteNonQueryAsync(cancellationToken);
            }

            return counter;
        }

        /// <summary>Processes notifications until <paramref name="expected"/> arrived or <paramref name="limit"/> passed.</summary>
        public async Task<bool> WaitForAtLeastAsync(int expected, TimeSpan limit, CancellationToken cancellationToken)
        {
            var clock = Stopwatch.StartNew();
            while (Count < expected)
            {
                if (!await WaitOnceAsync(limit - clock.Elapsed, cancellationToken))
                {
                    break;
                }
            }

            return Count >= expected;
        }

        /// <summary>Processes every notification that arrives during <paramref name="period"/>.</summary>
        public async Task CollectForAsync(TimeSpan period, CancellationToken cancellationToken)
        {
            var clock = Stopwatch.StartNew();
            var more = true;
            while (more)
            {
                more = await WaitOnceAsync(period - clock.Elapsed, cancellationToken);
            }
        }

        /// <summary>
        /// Waits up to <paramref name="remaining"/> for one message; false once no time is left. Never passes 0 ms on:
        /// Npgsql's WaitAsync takes 0 as "wait forever" — a sub-millisecond remainder rounded down hung a CI run.
        /// </summary>
        private async Task<bool> WaitOnceAsync(TimeSpan remaining, CancellationToken cancellationToken)
        {
            var milliseconds = (int)Math.Ceiling(remaining.TotalMilliseconds);
            if (milliseconds <= 0)
            {
                return false;
            }

            await _connection.WaitAsync(milliseconds, cancellationToken);
            return true;
        }

        public ValueTask DisposeAsync() => _connection.DisposeAsync();
    }
}
