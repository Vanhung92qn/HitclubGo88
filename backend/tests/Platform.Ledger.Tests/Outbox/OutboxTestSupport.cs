using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Outbox;

/// <summary>Captures log entries, so tests can prove a failure was logged rather than swallowed.</summary>
internal sealed class RecordingLogger<T> : ILogger<T>
{
    private readonly ConcurrentQueue<LogRecord> _records = new();

    public IReadOnlyList<LogRecord> Records => [.. _records];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        _records.Enqueue(new LogRecord(logLevel, formatter(state, exception), exception));
}

internal sealed record LogRecord(LogLevel Level, string Message, Exception? Exception);

/// <summary>A handler that records every delivery and can run test behaviour (throw, kill sessions...) on each one.</summary>
internal sealed class TestHandler(string topic, Func<OutboxMessage, int, CancellationToken, Task>? onDelivery = null)
    : IOutboxHandler
{
    private readonly ConcurrentQueue<Delivery> _deliveries = new();
    private int _count;

    public string Topic => topic;

    public IReadOnlyList<Delivery> Deliveries => [.. _deliveries];

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var number = Interlocked.Increment(ref _count);
        _deliveries.Enqueue(new Delivery(number, message, Stopwatch.GetTimestamp()));
        if (onDelivery is not null)
        {
            await onDelivery(message, number, cancellationToken);
        }
    }
}

/// <param name="Number">1 for the first delivery this handler saw, 2 for the second...</param>
/// <param name="Timestamp"><see cref="Stopwatch.GetTimestamp"/> when the delivery started.</param>
internal sealed record Delivery(int Number, OutboxMessage Message, long Timestamp);

/// <summary>
/// Real time, and as much more as a test says has passed: a handler that "takes" 200 ms says so (<see cref="Advance"/>)
/// instead of sleeping them, and a relay reading this clock sees them — on any machine, however loaded. Its timers are
/// real time's: a handler that returns at once is never cut off by one.
/// </summary>
internal sealed class SteppedClock : TimeProvider
{
    private long _ahead;

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ahead, (long)(by.TotalSeconds * TimestampFrequency));

    public override long GetTimestamp() => base.GetTimestamp() + Interlocked.Read(ref _ahead);

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + TimeSpan.FromSeconds(Interlocked.Read(ref _ahead) / (double)TimestampFrequency);
}

/// <summary>A relay started like the worker starts it, stopped (and its connections released) on dispose.</summary>
internal sealed class RunningRelay : IAsyncDisposable
{
    private RunningRelay(OutboxRelay relay, RecordingLogger<OutboxRelay> log)
    {
        Relay = relay;
        Log = log;
    }

    public OutboxRelay Relay { get; }

    public RecordingLogger<OutboxRelay> Log { get; }

    public static Task<RunningRelay> StartAsync(
        NpgsqlDataSource dataSource,
        OutboxRelayOptions options,
        params IOutboxHandler[] handlers) => StartAsync(dataSource, options, TimeProvider.System, handlers);

    public static async Task<RunningRelay> StartAsync(
        NpgsqlDataSource dataSource,
        OutboxRelayOptions options,
        TimeProvider time,
        params IOutboxHandler[] handlers)
    {
        var log = new RecordingLogger<OutboxRelay>();
        var relay = new OutboxRelay(dataSource, handlers, Options.Create(options), time, log);
        await relay.StartAsync(TestContext.Current.CancellationToken);
        return new RunningRelay(relay, log);
    }

    public async ValueTask DisposeAsync()
    {
        // StopAsync waits for the relay loop to end, so its connections are back in the pool before the database is dropped.
        await Relay.StopAsync(TestContext.Current.CancellationToken);
        Relay.Dispose();
    }
}

/// <summary>An <c>outbox.message</c> row, read as the owner.</summary>
internal sealed record MessageRow(
    long Id,
    string Topic,
    bool Processed,
    int Attempts,
    string? LastError,
    DateTimeOffset CreatedAt,
    DateTimeOffset AvailableAt);

internal static class OutboxTestSupport
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Short timings so the suite stays fast; a test that measures one of them sets it explicitly.</summary>
    public static OutboxRelayOptions FastOptions() => new()
    {
        BatchSize = 10,
        PollInterval = TimeSpan.FromMilliseconds(100),
        RetryBaseDelay = TimeSpan.FromMilliseconds(200),
        RetryMaxDelay = TimeSpan.FromSeconds(2),
    };

    public static async Task<PostingResult> IssueAsync(TestDatabase db, string key, long playerId, long amount)
    {
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, playerId, Ct);
        return await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From(key),
                TransactionKind.CoinIssue,
                [new Posting(issuance, -amount), new Posting(player, amount)]),
            Ct);
    }

    public static LedgerCommand Transfer(string key, AccountId from, AccountId to, long amount) =>
        LedgerCommand.Create(
            IdempotencyKey.From(key),
            TransactionKind.Transfer,
            [new Posting(from, -amount), new Posting(to, amount)]);

    public static async Task ExecuteAsync(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    public static async Task<MessageRow> ReadMessageAsync(TestDatabase db, long id)
    {
        await using var command = db.Admin.CreateCommand(
            """
            SELECT m.id, m.topic, m.processed_at IS NOT NULL, m.attempts, m.last_error, m.created_at, m.available_at
              FROM outbox.message AS m
             WHERE m.id = $1
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct), $"outbox message {id} does not exist");
        return new MessageRow(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetBoolean(2),
            reader.GetInt32(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.GetFieldValue<DateTimeOffset>(5),
            reader.GetFieldValue<DateTimeOffset>(6));
    }

    /// <summary>Polls until <paramref name="condition"/> holds; fails the test with <paramref name="what"/> on timeout.</summary>
    public static async Task EventuallyAsync(Func<Task<bool>> condition, string what, TimeSpan? timeout = null)
    {
        var limit = timeout ?? DefaultTimeout;
        var started = Stopwatch.GetTimestamp();
        while (!await condition())
        {
            if (Stopwatch.GetElapsedTime(started) > limit)
            {
                Assert.Fail($"Timed out after {limit} waiting for: {what}");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), Ct);
        }
    }

    public static Task EventuallyAsync(Func<bool> condition, string what, TimeSpan? timeout = null) =>
        EventuallyAsync(() => Task.FromResult(condition()), what, timeout);

    /// <summary>Polls a value until <paramref name="accept"/> holds and returns that value.</summary>
    public static async Task<T> EventuallyAsync<T>(Func<Task<T>> read, Func<T, bool> accept, string what, TimeSpan? timeout = null)
    {
        T value = default!;
        await EventuallyAsync(
            async () =>
            {
                value = await read();
                return accept(value);
            },
            what,
            timeout);
        return value;
    }
}
