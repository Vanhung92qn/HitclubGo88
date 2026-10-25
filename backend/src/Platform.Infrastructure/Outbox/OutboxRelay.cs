using System.Data;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Outbox;

/// <summary>
/// Delivers the rows of <c>outbox.message</c> to the <see cref="IOutboxHandler"/> registered for their topic,
/// AT LEAST ONCE (what that demands of a handler is spelled out on <see cref="IOutboxHandler"/>).
/// <list type="number">
/// <item><b>Wake-up.</b> A dedicated connection runs <c>LISTEN outbox</c>; writers NOTIFY that channel once their
///   messages are committed. A notification is only a HINT — it can be lost, and anyone may send one. The relay never
///   waits longer than <see cref="OutboxRelayOptions.PollInterval"/>, so a lost notification or a dead listener delays
///   delivery but never strands a message.</item>
/// <item><b>Claim.</b> One database transaction locks up to <see cref="OutboxRelayOptions.BatchSize"/> due messages
///   with <c>FOR UPDATE SKIP LOCKED</c> and keeps the locks while the handlers run, one after the other, each within
///   <see cref="OutboxRelayOptions.HandlerTimeout"/>: a concurrent relay skips those rows and takes the next ones, so
///   no message is held by two live relays at once. A batch starts no new call after one handler timeout, so the
///   transaction stays shorter than two.</item>
/// <item><b>Outcome, in the same transaction.</b> Success sets <c>processed_at</c>. Failure increments
///   <c>attempts</c>, stores <c>last_error</c>, pushes <c>available_at</c> by a capped exponential backoff and is
///   logged at error level. Both updates require <c>processed_at IS NULL</c> and must touch exactly one row.</item>
/// <item><b>COMMIT.</b> Dying before it rolls the whole batch back: every message of it is delivered again.</item>
/// </list>
/// A failed message is never marked processed and never deleted. A topic without a handler is a configuration error:
/// logged as critical and retried with backoff, never acknowledged.
/// </summary>
public sealed partial class OutboxRelay(
    NpgsqlDataSource dataSource,
    IEnumerable<IOutboxHandler> handlers,
    IOptions<OutboxRelayOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxRelay> logger) : BackgroundService
{
    /// <summary>The channel writers NOTIFY after committing outbox messages: <c>pg_notify('outbox', '')</c>.</summary>
    public const string Channel = "outbox";

    /// <summary>
    /// Locks the next due messages. The ORDER BY is exactly the key of <c>ix_message_pending (available_at, id) WHERE
    /// processed_at IS NULL</c>, so a claim is an index range scan that stops after the batch even when a large backlog
    /// is due; ordering by <c>id</c> alone would sort every due message on every claim.
    /// </summary>
    internal const string ClaimSql = """
        SELECT m.id, m.topic, m.payload, m.created_at, m.attempts
          FROM outbox.message AS m
         WHERE m.processed_at IS NULL
           AND m.available_at <= now()
         ORDER BY m.available_at, m.id
         LIMIT $1
           FOR UPDATE SKIP LOCKED
        """;

    private const string ListenSql = "LISTEN " + Channel;

    // The database clock decides when a retry is due, so the relay and the claim query never disagree about "now".
    private const string MarkProcessedSql =
        "UPDATE outbox.message SET processed_at = clock_timestamp() WHERE id = $1 AND processed_at IS NULL";

    private const string RecordFailureSql = """
        UPDATE outbox.message
           SET attempts = attempts + 1,
               last_error = $2,
               available_at = clock_timestamp() + $3
         WHERE id = $1 AND processed_at IS NULL
        """;

    private const int MaxErrorLength = 2000;

    private readonly Dictionary<string, IOutboxHandler> _handlers = IndexByTopic(handlers);
    private readonly OutboxRelayOptions _options = Validated(options);

    private int _listening;
    private long _completedPasses;
    private long _notificationWakeUps;

    /// <summary>Point-in-time view of this relay, for monitoring. The backlog itself: <see cref="OutboxMonitor"/>.</summary>
    public OutboxRelayStatus Status => new(
        Volatile.Read(ref _listening) == 1,
        Interlocked.Read(ref _completedPasses),
        Interlocked.Read(ref _notificationWakeUps));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string[] registrations = [.. _handlers.Select(h => $"{h.Key} -> {h.Value.GetType().Name}")];
        Log.Started(logger, _options.BatchSize, _options.PollInterval, registrations);

        NpgsqlConnection? listener = null;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                // LISTEN before draining: a message committed after the drain looked is then always announced.
                listener ??= await TryListenAsync(stoppingToken).ConfigureAwait(false);
                Volatile.Write(ref _listening, listener is null ? 0 : 1);

                if (!await TryDrainAsync(stoppingToken).ConfigureAwait(false))
                {
                    // The database is failing: pause a full poll interval, whatever the listener reports.
                    await Task.Delay(_options.PollInterval, timeProvider, stoppingToken).ConfigureAwait(false);
                    continue;
                }

                listener = await WaitForWorkAsync(listener, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown. Messages of an interrupted batch stay pending and are delivered after the restart.
        }
        finally
        {
            Volatile.Write(ref _listening, 0);
            if (listener is not null)
            {
                await listener.DisposeAsync().ConfigureAwait(false);
            }

            Log.Stopped(logger);
        }
    }

    private async Task<NpgsqlConnection?> TryListenAsync(CancellationToken stoppingToken)
    {
        NpgsqlConnection? connection = null;
        try
        {
            connection = await dataSource.OpenConnectionAsync(stoppingToken).ConfigureAwait(false);
            await using var listen = new NpgsqlCommand(ListenSql, connection);
            await listen.ExecuteNonQueryAsync(stoppingToken).ConfigureAwait(false);
            return connection;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            Log.ListenerUnavailable(logger, ex, _options.PollInterval);
            if (connection is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }

            return null;
        }
    }

    /// <summary>Waits for a NOTIFY or the poll interval. Returns the listener, or null when it broke.</summary>
    private async Task<NpgsqlConnection?> WaitForWorkAsync(NpgsqlConnection? listener, CancellationToken stoppingToken)
    {
        if (listener is null)
        {
            await Task.Delay(_options.PollInterval, timeProvider, stoppingToken).ConfigureAwait(false);
            return null;
        }

        try
        {
            if (await listener.WaitAsync(_options.PollInterval, stoppingToken).ConfigureAwait(false))
            {
                Interlocked.Increment(ref _notificationWakeUps);
            }

            return listener;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            Log.ListenerLost(logger, ex);
            Volatile.Write(ref _listening, 0);
            await listener.DisposeAsync().ConfigureAwait(false);
            return null;
        }
    }

    /// <summary>Delivers batches until no due message is left. False when the database failed (already logged).</summary>
    private async Task<bool> TryDrainAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (await ProcessBatchAsync(stoppingToken).ConfigureAwait(false) == _options.BatchSize
                   && !stoppingToken.IsCancellationRequested)
            {
            }

            Interlocked.Increment(ref _completedPasses);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            // The batch rolled back: messages whose handler had already succeeded will be delivered again.
            Log.PassFailed(logger, ex, _options.PollInterval);
            return false;
        }
    }

    /// <summary>Claims one batch, delivers it, records every outcome and commits. Returns the number claimed.</summary>
    private async Task<int> ProcessBatchAsync(CancellationToken stoppingToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(stoppingToken).ConfigureAwait(false);
        await using var transaction = await connection
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, stoppingToken)
            .ConfigureAwait(false);

        var batch = await ClaimAsync(connection, transaction, stoppingToken).ConfigureAwait(false);
        var started = timeProvider.GetTimestamp();
        foreach (var message in batch)
        {
            if (stoppingToken.IsCancellationRequested)
            {
                break; // Shutting down: the rest of the batch stays pending, untouched.
            }

            // Keeps the claim transaction short (it holds back VACUUM, and the runtime role's timeouts are 30 s): no new
            // handler call once the batch has run for one handler timeout, so it lasts under two. The rest of the
            // batch is released at COMMIT and claimed again straight away.
            if (timeProvider.GetElapsedTime(started) >= _options.HandlerTimeout)
            {
                break;
            }

            var attempt = message.FailedAttempts + 1;
            if (!_handlers.TryGetValue(message.Topic, out var handler))
            {
                var delay = _options.RetryDelay(attempt);
                Log.NoHandler(logger, message.Topic, message.Id, attempt, delay);
                await RecordFailureAsync(
                        connection,
                        transaction,
                        message.Id,
                        $"No outbox handler is registered for topic '{message.Topic}'.",
                        delay)
                    .ConfigureAwait(false);
                continue;
            }

            try
            {
                await DeliverAsync(handler, message, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break; // Shutdown, not a failure of this message: it stays pending and is delivered after the restart.
            }
            catch (Exception ex)
            {
                // Whatever the handler threw, the message was NOT delivered: record it, retry it, say it out loud.
                var delay = _options.RetryDelay(attempt);
                Log.HandlerFailed(logger, ex, message.Topic, message.Id, attempt, delay);
                await RecordFailureAsync(connection, transaction, message.Id, Describe(ex), delay).ConfigureAwait(false);
                continue;
            }

            await MarkProcessedAsync(connection, transaction, message.Id).ConfigureAwait(false);
        }

        // Never cancel a COMMIT half-way; outcomes already recorded are kept even when shutting down.
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return batch.Count;
    }

    /// <summary>
    /// Runs one handler call within <see cref="OutboxRelayOptions.HandlerTimeout"/>. A call that overruns is cancelled
    /// and no longer awaited — even if it ignores its token — and surfaces as a <see cref="TimeoutException"/>.
    /// </summary>
    private async Task DeliverAsync(IOutboxHandler handler, OutboxMessage message, CancellationToken stoppingToken)
    {
        using var deadline = new CancellationTokenSource(_options.HandlerTimeout, timeProvider);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, deadline.Token);
        try
        {
            await handler.HandleAsync(message, cancellation.Token).WaitAsync(cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (deadline.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"The {handler.GetType().Name} handler did not finish within {_options.HandlerTimeout}; the call was abandoned.",
                ex);
        }
    }

    private async Task<List<OutboxMessage>> ClaimAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken stoppingToken)
    {
        await using var command = new NpgsqlCommand(ClaimSql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = _options.BatchSize });

        var batch = new List<OutboxMessage>(_options.BatchSize);
        await using var reader = await command.ExecuteReaderAsync(stoppingToken).ConfigureAwait(false);
        while (await reader.ReadAsync(stoppingToken).ConfigureAwait(false))
        {
            batch.Add(new OutboxMessage(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetFieldValue<DateTimeOffset>(3),
                reader.GetInt32(4)));
        }

        return batch;
    }

    // Outcome updates are not cancelled by shutdown: they are short, and losing them only causes redeliveries.
    private static async Task MarkProcessedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long messageId)
    {
        await using var command = new NpgsqlCommand(MarkProcessedSql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = messageId });
        ExpectOneRow(await command.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false), messageId);
    }

    private static async Task RecordFailureAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long messageId,
        string error,
        TimeSpan retryDelay)
    {
        await using var command = new NpgsqlCommand(RecordFailureSql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = messageId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = error });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = retryDelay });
        ExpectOneRow(await command.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false), messageId);
    }

    /// <summary>The claimed row is locked by this transaction, so anything but one row is a broken assumption.</summary>
    private static void ExpectOneRow(int rows, long messageId)
    {
        if (rows != 1)
        {
            throw new InvalidOperationException(
                $"Outbox message {messageId} was not pending when its outcome was recorded ({rows} rows updated); the batch is rolled back.");
        }
    }

    private static string Describe(Exception exception)
    {
        var text = $"{exception.GetType().FullName}: {exception.Message}";
        return text.Length <= MaxErrorLength ? text : text[..MaxErrorLength];
    }

    private static Dictionary<string, IOutboxHandler> IndexByTopic(IEnumerable<IOutboxHandler> handlers)
    {
        ArgumentNullException.ThrowIfNull(handlers);

        var byTopic = new Dictionary<string, IOutboxHandler>(StringComparer.Ordinal);
        foreach (var handler in handlers)
        {
            if (string.IsNullOrWhiteSpace(handler.Topic))
            {
                throw new InvalidOperationException($"Outbox handler {handler.GetType().Name} declares no topic.");
            }

            if (!byTopic.TryAdd(handler.Topic, handler))
            {
                throw new InvalidOperationException(
                    $"Outbox topic '{handler.Topic}' has two handlers ({byTopic[handler.Topic].GetType().Name} and "
                    + $"{handler.GetType().Name}); exactly one handler per topic is allowed.");
            }
        }

        return byTopic;
    }

    private static OutboxRelayOptions Validated(IOptions<OutboxRelayOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Value.Validate();
        return options.Value;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "Outbox relay started: batch size {BatchSize}, poll interval {PollInterval}, handlers {Handlers}")]
        public static partial void Started(ILogger logger, int batchSize, TimeSpan pollInterval, IReadOnlyList<string> handlers);

        [LoggerMessage(Level = LogLevel.Information, Message = "Outbox relay stopped")]
        public static partial void Stopped(ILogger logger);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Outbox listener unavailable; polling every {PollInterval} until it reconnects")]
        public static partial void ListenerUnavailable(ILogger logger, Exception exception, TimeSpan pollInterval);

        [LoggerMessage(Level = LogLevel.Error, Message = "Outbox listener connection lost; reconnecting")]
        public static partial void ListenerLost(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Outbox relay pass failed; a batch in progress was rolled back and its messages stay pending. Retrying in {RetryDelay}")]
        public static partial void PassFailed(ILogger logger, Exception exception, TimeSpan retryDelay);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Outbox message {MessageId} (topic {Topic}) failed on attempt {Attempt}; it stays pending, retry in {RetryDelay}")]
        public static partial void HandlerFailed(ILogger logger, Exception exception, string topic, long messageId, int attempt, TimeSpan retryDelay);

        [LoggerMessage(Level = LogLevel.Critical,
            Message = "CONFIGURATION ERROR: no outbox handler is registered for topic {Topic}. Message {MessageId} stays pending (attempt {Attempt}), retry in {RetryDelay}")]
        public static partial void NoHandler(ILogger logger, string topic, long messageId, int attempt, TimeSpan retryDelay);
    }
}

/// <summary>Point-in-time view of one <see cref="OutboxRelay"/>.</summary>
/// <param name="Listening">The NOTIFY listener is connected; when false the relay runs on its poll interval alone.</param>
/// <param name="CompletedPasses">Passes that delivered every due message without a database error.</param>
/// <param name="NotificationWakeUps">Waits ended by a NOTIFY rather than by the poll interval.</param>
public sealed record OutboxRelayStatus(bool Listening, long CompletedPasses, long NotificationWakeUps);
