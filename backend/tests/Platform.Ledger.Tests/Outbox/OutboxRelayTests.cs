using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Outbox;

/// <summary>
/// The outbox relay against real PostgreSQL, connected as the runtime role exactly like the worker:
/// delivery, wake-up, retries, crashes, competing relays, and what a rolled-back posting leaves behind.
/// </summary>
public sealed class OutboxRelayTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Ledger_event_is_delivered_once_and_marked_processed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var posting = await IssueAsync(db, "issue:outbox:happy", 1, 5_000);
        var messageId = await db.ScalarAsync<long>("SELECT id FROM outbox.message");
        var handler = new TestHandler(PostgresLedger.OutboxTopic);

        await using (var relay = await RunningRelay.StartAsync(db.App, FastOptions(), handler))
        {
            await EventuallyAsync(async () => (await ReadMessageAsync(db, messageId)).Processed, "the message to be processed");

            // Several more poll intervals: a processed message must never be delivered again.
            await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
            Assert.DoesNotContain(relay.Log.Records, r => r.Level >= LogLevel.Error);
        }

        var delivery = Assert.Single(handler.Deliveries);
        Assert.Equal(messageId, delivery.Message.Id);
        Assert.Equal(PostgresLedger.OutboxTopic, delivery.Message.Topic);
        Assert.Equal(0, delivery.Message.FailedAttempts);
        using (var payload = JsonDocument.Parse(delivery.Message.Payload))
        {
            Assert.Equal(posting.TransactionId, payload.RootElement.GetProperty("transactionId").GetInt64());
        }

        var row = await ReadMessageAsync(db, messageId);
        Assert.True(row.Processed);
        Assert.Equal(0, row.Attempts);
        Assert.Null(row.LastError);
    }

    [Fact]
    public async Task Notify_wakes_the_relay_long_before_the_poll_interval()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var handler = new TestHandler(PostgresLedger.OutboxTopic);
        var options = FastOptions();
        options.PollInterval = TimeSpan.FromMinutes(1);

        await using var relay = await RunningRelay.StartAsync(db.App, options, handler);

        // Listening, and its first pass over the (empty) outbox is done: from now on only a NOTIFY can make it deliver
        // within the next minute.
        await EventuallyAsync(() => relay.Relay.Status is { Listening: true, CompletedPasses: >= 1 }, "the relay to go idle");

        var posted = Stopwatch.GetTimestamp();
        await IssueAsync(db, "issue:outbox:notify", 1, 100);
        await EventuallyAsync(() => handler.Deliveries.Count == 1, "the delivery", TimeSpan.FromSeconds(10));
        var latency = Stopwatch.GetElapsedTime(posted);

        Assert.True(latency < TimeSpan.FromSeconds(5), $"Delivered after {latency}; the poll interval is {options.PollInterval}.");
        Assert.True(relay.Relay.Status.NotificationWakeUps >= 1, "The relay was not woken by a notification.");
    }

    [Fact]
    public async Task Failing_handler_is_retried_after_backoff_until_it_succeeds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await IssueAsync(db, "issue:outbox:retry", 1, 100);
        var messageId = await db.ScalarAsync<long>("SELECT id FROM outbox.message");
        var handler = new TestHandler(
            PostgresLedger.OutboxTopic,
            (_, number, _) => number <= 2
                ? throw new InvalidOperationException($"consumer unavailable (delivery {number})")
                : Task.CompletedTask);
        var options = FastOptions();
        options.PollInterval = TimeSpan.FromMilliseconds(50);
        options.RetryBaseDelay = TimeSpan.FromMilliseconds(300);

        await using var relay = await RunningRelay.StartAsync(db.App, options, handler);

        var afterFailure = await EventuallyAsync(
            () => ReadMessageAsync(db, messageId),
            row => row.Attempts >= 1,
            "the first failure to be recorded");
        Assert.False(afterFailure.Processed, "A message whose handler threw was marked processed.");
        Assert.Contains("consumer unavailable", afterFailure.LastError, StringComparison.Ordinal);
        Assert.True(afterFailure.AvailableAt > afterFailure.CreatedAt, "The failed message was not pushed back.");

        var final = await EventuallyAsync(() => ReadMessageAsync(db, messageId), row => row.Processed, "the message to be processed");
        Assert.Equal(2, final.Attempts);
        Assert.Contains("(delivery 2)", final.LastError, StringComparison.Ordinal);

        var deliveries = handler.Deliveries;
        Assert.Equal(3, deliveries.Count);
        Assert.All(deliveries, d => Assert.Equal(messageId, d.Message.Id));
        Assert.Equal([0, 1, 2], deliveries.Select(d => d.Message.FailedAttempts));

        // Not retried before its backoff: 300 ms after the first failure, 600 ms after the second.
        var firstGap = Stopwatch.GetElapsedTime(deliveries[0].Timestamp, deliveries[1].Timestamp);
        var secondGap = Stopwatch.GetElapsedTime(deliveries[1].Timestamp, deliveries[2].Timestamp);
        Assert.True(firstGap >= TimeSpan.FromMilliseconds(295), $"First retry after {firstGap}, backoff is 300 ms.");
        Assert.True(secondGap >= TimeSpan.FromMilliseconds(595), $"Second retry after {secondGap}, backoff is 600 ms.");

        // Every failure was logged at error level, with its exception: nothing was swallowed.
        Assert.Equal(2, relay.Log.Records.Count(r => r is { Level: LogLevel.Error, Exception: InvalidOperationException }));
    }

    [Fact]
    public async Task Message_without_a_handler_is_never_acknowledged_and_backs_off()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await ExecuteAsync(db.App, "INSERT INTO outbox.message (topic, payload) VALUES ('test.unhandled', '{}')");
        var messageId = await db.ScalarAsync<long>("SELECT id FROM outbox.message");
        var otherHandler = new TestHandler("test.other");
        var options = FastOptions();
        options.PollInterval = TimeSpan.FromMilliseconds(50);
        options.RetryBaseDelay = TimeSpan.FromMilliseconds(200);

        await using var relay = await RunningRelay.StartAsync(db.App, options, otherHandler);
        // The backoff's first retry, waited for — a loaded machine may take longer than any fixed window to make it.
        await EventuallyAsync(async () => (await ReadMessageAsync(db, messageId)).Attempts >= 2, "the first retry");

        // Keep it running: without backoff it would retry every 50 ms poll (about 20 attempts in this second). A slower
        // machine retries less in it, never more.
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        var row = await ReadMessageAsync(db, messageId);

        Assert.False(row.Processed, "A message nobody handled was acknowledged.");
        Assert.InRange(row.Attempts, 2, 5); // 200, 400, 800 ms apart
        Assert.Contains("No outbox handler is registered for topic 'test.unhandled'", row.LastError, StringComparison.Ordinal);
        Assert.Contains(
            relay.Log.Records,
            r => r.Level == LogLevel.Critical && r.Message.Contains("test.unhandled", StringComparison.Ordinal));
        Assert.Empty(otherHandler.Deliveries);
    }

    [Fact]
    public async Task Handler_overrunning_its_timeout_is_recorded_as_failed_and_the_batch_moves_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await ExecuteAsync(db.App, "INSERT INTO outbox.message (topic, payload) VALUES ('test.slow', '{}'), ('test.slow', '{}')");
        var slowId = await db.ScalarAsync<long>("SELECT min(id) FROM outbox.message");
        var nextId = await db.ScalarAsync<long>("SELECT max(id) FROM outbox.message");
        var handler = new TestHandler(
            "test.slow",
            async (message, _, _) =>
            {
                if (message.Id == slowId)
                {
                    // Ignores the relay's token on purpose: the relay must stop waiting for it anyway.
                    await Task.Delay(TimeSpan.FromSeconds(5), Ct);
                }
            });
        var options = FastOptions();
        options.HandlerTimeout = TimeSpan.FromMilliseconds(300);
        options.RetryBaseDelay = options.RetryMaxDelay = TimeSpan.FromMinutes(10); // no second attempt within this test, however slow the machine

        await using var relay = await RunningRelay.StartAsync(db.App, options, handler);

        // Well before the slow call would have returned on its own.
        await EventuallyAsync(
            async () => (await ReadMessageAsync(db, nextId)).Processed,
            "the message behind the slow one to be processed",
            TimeSpan.FromSeconds(4));
        var slow = await ReadMessageAsync(db, slowId);

        Assert.False(slow.Processed, "A message whose handler never finished was marked processed.");
        Assert.Equal(1, slow.Attempts);
        Assert.Contains("did not finish within", slow.LastError, StringComparison.Ordinal);
        Assert.Contains(relay.Log.Records, r => r is { Level: LogLevel.Error, Exception: TimeoutException });
    }

    [Fact]
    public async Task Slow_handlers_split_a_batch_so_its_transaction_stays_short()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await ExecuteAsync(db.App, "INSERT INTO outbox.message (topic, payload) SELECT 'test.slowish', '{}' FROM generate_series(1, 10)");
        // Each call takes 200 ms of the relay's clock — said, not slept: slept, a loaded machine stretched one past the
        // 300 ms budget, the call was cut off and delivered again (T-13: "Expected 10, Actual 11").
        var clock = new SteppedClock();
        var handler = new TestHandler("test.slowish", (_, _, _) =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(200));
            return Task.CompletedTask;
        });
        var options = FastOptions(); // one batch could hold all 10 messages
        options.HandlerTimeout = TimeSpan.FromMilliseconds(300);

        await using (var relay = await RunningRelay.StartAsync(db.App, options, clock, handler))
        {
            await EventuallyAsync(
                async () => await db.ScalarAsync<long>("SELECT count(*) FROM outbox.message WHERE processed_at IS NULL") == 0,
                "every message to be processed");
        }

        // Rows marked processed by the same database transaction share its xmin. With 200 ms per call and a
        // 300 ms budget, no transaction may start a third call.
        var largestTransaction = await db.ScalarAsync<long>(
            "SELECT max(n) FROM (SELECT count(*) AS n FROM outbox.message GROUP BY xmin::text) AS t");
        Assert.InRange(largestTransaction, 1, 2);
        Assert.Equal(10, handler.Deliveries.Count);
    }

    [Fact]
    public async Task Crash_after_the_handler_succeeded_redelivers_and_an_idempotent_handler_applies_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // The pattern real consumers must follow: the effect and its de-duplication marker (the message id, unique)
        // are committed together.
        await ExecuteAsync(
            db.Admin,
            """
            CREATE TABLE public.test_effect (message_id bigint PRIMARY KEY);
            GRANT SELECT, INSERT ON public.test_effect TO platform_app;
            """);
        await IssueAsync(db, "issue:outbox:crash", 1, 300);
        var messageId = await db.ScalarAsync<long>("SELECT id FROM outbox.message");

        var applied = 0;
        var terminated = 0L;
        var handler = new TestHandler(
            PostgresLedger.OutboxTopic,
            async (message, number, ct) =>
            {
                await using (var effect = db.App.CreateCommand(
                    "INSERT INTO public.test_effect (message_id) VALUES ($1) ON CONFLICT (message_id) DO NOTHING"))
                {
                    effect.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = message.Id });
                    Interlocked.Add(ref applied, await effect.ExecuteNonQueryAsync(ct));
                }

                if (number == 1)
                {
                    // The handler has succeeded. Now the relay's session dies before it can record that.
                    terminated = await TerminateClaimingSessionsAsync(db);
                }
            });

        await using var relay = await RunningRelay.StartAsync(db.App, FastOptions(), handler);
        var row = await EventuallyAsync(() => ReadMessageAsync(db, messageId), r => r.Processed, "the redelivered message to be processed");

        Assert.Equal(1L, terminated);
        Assert.Equal(2, handler.Deliveries.Count);                              // delivered again: at least once
        Assert.All(handler.Deliveries, d => Assert.Equal(messageId, d.Message.Id));
        Assert.Equal(1, applied);                                               // ...but applied once
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM public.test_effect"));
        Assert.Equal(0, row.Attempts);                                          // a crash is not a handler failure
        Assert.Contains(relay.Log.Records, r => r.Level == LogLevel.Error);     // and the lost pass was not silent
    }

    [Fact]
    public async Task Two_relays_never_hold_the_same_message_at_the_same_time()
    {
        const int messageCount = 200;
        await using var db = await fixture.CreateDatabaseAsync();
        var inFlight = new ConcurrentDictionary<long, string>();
        var overlaps = new ConcurrentQueue<long>();

        // Each relay's deliveries wait, from its first on, until the other has begun one: both take part, whichever the
        // machine favours — one relay starved for a moment no longer drains all 200 alone. A relay that never takes part
        // still fails the test: the other's handlers give up after 10 s.
        var firstBegan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondBegan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        TestHandler Tracking(string relayName, TaskCompletionSource mine, TaskCompletionSource theirs) => new(
            "test.concurrent",
            async (message, _, ct) =>
            {
                if (!inFlight.TryAdd(message.Id, relayName))
                {
                    overlaps.Enqueue(message.Id);
                }

                mine.TrySetResult();
                await theirs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

                // Keep the batch, and its row locks, busy long enough for the other relay to be claiming meanwhile.
                await Task.Delay(TimeSpan.FromMilliseconds(2), ct);
                inFlight.TryRemove(message.Id, out var _);
            });

        var first = Tracking("first", firstBegan, secondBegan);
        var second = Tracking("second", secondBegan, firstBegan);
        await using var firstRelay = await RunningRelay.StartAsync(db.App, FastOptions(), first);
        await using var secondRelay = await RunningRelay.StartAsync(db.App, FastOptions(), second);
        await EventuallyAsync(
            () => firstRelay.Relay.Status is { Listening: true, CompletedPasses: >= 1 }
                  && secondRelay.Relay.Status is { Listening: true, CompletedPasses: >= 1 },
            "both relays to go idle");

        // Committed at once and announced by one NOTIFY: both relays wake up together and compete for the same rows.
        await ExecuteAsync(
            db.App,
            $"INSERT INTO outbox.message (topic, payload) SELECT 'test.concurrent', jsonb_build_object('n', n) FROM generate_series(1, {messageCount}) AS n");
        await ExecuteAsync(db.App, "SELECT pg_notify('outbox', '')");
        await EventuallyAsync(
            async () => await db.ScalarAsync<long>("SELECT count(*) FROM outbox.message WHERE processed_at IS NOT NULL") == messageCount,
            "every message to be processed");

        Assert.Empty(overlaps);
        var delivered = first.Deliveries.Concat(second.Deliveries).Select(d => d.Message.Id).ToList();
        Assert.Equal(messageCount, delivered.Count);            // no message delivered twice...
        Assert.Equal(messageCount, delivered.Distinct().Count()); // ...and none missed
        Assert.NotEmpty(first.Deliveries);                        // both relays really took part
        Assert.NotEmpty(second.Deliveries);
    }

    [Fact]
    public async Task Rolled_back_postings_leave_no_outbox_message_to_deliver()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var funding = await IssueAsync(db, "issue:outbox:rollback", 1, 100);
        var alice = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var bob = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 2, Ct);

        // Insufficient funds: rejected by the balance CHECK before the outbox row is written.
        await Assert.ThrowsAsync<InsufficientFundsException>(
            () => db.Ledger.PostAsync(Transfer("transfer:outbox:overdraft", alice, bob, 101), Ct));

        // A failure AFTER the outbox row was written, just before COMMIT: the row must vanish with the transaction.
        db.Ledger.FaultInjector = (point, _, _) => point == LedgerFaultPoint.BeforeCommit
            ? throw new InvalidOperationException("injected failure before COMMIT")
            : Task.CompletedTask;
        var injected = await Assert.ThrowsAsync<InvalidOperationException>(
            () => db.Ledger.PostAsync(Transfer("transfer:outbox:failed", alice, bob, 50), Ct));
        Assert.Equal("injected failure before COMMIT", injected.Message);
        db.Ledger.FaultInjector = null;

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM outbox.message"));

        var handler = new TestHandler(PostgresLedger.OutboxTopic);
        await using (var relay = await RunningRelay.StartAsync(db.App, FastOptions(), handler))
        {
            await EventuallyAsync(
                async () => await db.ScalarAsync<long>("SELECT count(*) FROM outbox.message WHERE processed_at IS NULL") == 0,
                "the outbox to be drained");
            await Task.Delay(TimeSpan.FromMilliseconds(300), Ct);
        }

        var delivery = Assert.Single(handler.Deliveries);
        using var payload = JsonDocument.Parse(delivery.Message.Payload);
        Assert.Equal(funding.TransactionId, payload.RootElement.GetProperty("transactionId").GetInt64());
        Assert.Equal(100, await db.Ledger.GetBalanceAsync(alice, Ct));
    }

    [Fact]
    public async Task Claim_walks_the_pending_index_in_order_and_never_sorts_the_backlog()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // A long history of delivered messages plus a backlog, as after an outage of the worker.
        await ExecuteAsync(
            db.Admin,
            """
            INSERT INTO outbox.message (topic, payload, processed_at)
            SELECT 'test.plan', '{}', now() FROM generate_series(1, 20000);
            INSERT INTO outbox.message (topic, payload)
            SELECT 'test.plan', '{}' FROM generate_series(1, 2000);
            ANALYZE outbox.message;
            """);

        await using var explain = db.App.CreateCommand("EXPLAIN (FORMAT JSON) " + OutboxRelay.ClaimSql);
        explain.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = 100 });
        var plan = (string)(await explain.ExecuteScalarAsync(Ct))!;

        using var document = JsonDocument.Parse(plan);
        var nodes = PlanNodes(document.RootElement[0].GetProperty("Plan")).ToList();
        Assert.Contains(nodes, n => n.TryGetProperty("Index Name", out var index) && index.GetString() == "ix_message_pending");
        Assert.DoesNotContain(nodes, n => n.GetProperty("Node Type").GetString() == "Sort");
    }

    [Fact]
    public async Task Backlog_reports_pending_and_failing_messages_and_the_oldest_age()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await ExecuteAsync(
            db.Admin,
            """
            INSERT INTO outbox.message (topic, payload, created_at, processed_at)
            VALUES ('test.backlog', '{}', now() - interval '3 hours', now());
            INSERT INTO outbox.message (topic, payload, created_at, attempts)
            VALUES ('test.backlog', '{}', now() - interval '1 hour', 4);
            INSERT INTO outbox.message (topic, payload)
            VALUES ('test.backlog', '{}');
            """);

        var backlog = await new OutboxMonitor(db.App).ReadBacklogAsync(Ct);

        Assert.Equal(2, backlog.PendingCount);
        Assert.Equal(1, backlog.FailingCount);
        Assert.InRange(backlog.OldestPendingAge, TimeSpan.FromHours(1), TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));
    }

    /// <summary>
    /// Kills every runtime-role session that is idle INSIDE a transaction: while a handler runs, that is exactly the
    /// relay's claim transaction (the listener and finished commands are idle outside any transaction).
    /// </summary>
    private static async Task<long> TerminateClaimingSessionsAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand(
            """
            WITH victims AS MATERIALIZED (
                SELECT a.pid
                  FROM pg_stat_activity AS a
                 WHERE a.datname = current_database()
                   AND a.usename = 'platform_app'
                   AND a.state = 'idle in transaction')
            SELECT count(*) FILTER (WHERE pg_terminate_backend(v.pid, 5000))
              FROM victims AS v
            """);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static IEnumerable<JsonElement> PlanNodes(JsonElement node)
    {
        yield return node;
        if (node.TryGetProperty("Plans", out var children))
        {
            foreach (var child in children.EnumerateArray())
            {
                foreach (var descendant in PlanNodes(child))
                {
                    yield return descendant;
                }
            }
        }
    }
}
