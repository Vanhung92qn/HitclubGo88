using System.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Live.Volta;
using Platform.Infrastructure.Games.Volta;

namespace Platform.Infrastructure.Games.Live.Relay;

/// <summary>
/// A relay's receiving server (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11, <c>Live:Mode</c> Relay): the worker's loop that reads its source's
/// changes and applies them (<see cref="LiveRelayApplier"/>).
/// <list type="bullet">
/// <item><b>One applier a database</b> (the lead's (A)): the loop holds a session advisory lock (<see cref="LockKey"/>) on the very connection
/// it applies on, and lets it go before that connection goes back to the pool. A second worker — two overlapping at a deploy, one run by
/// mistake — takes no lock and applies nothing: a row the receiver does not have yet has no mark to compare, so two appliers could create it
/// in the wrong order.</item>
/// <item><b>The cursor after the rows</b>: saved once a read's rows are applied; a worker that dies between reads again what it applied, and
/// the rows' marks pass it over.</item>
/// <item><b>The clocks</b> (§8.4, the lead's (C)): each read carries the source's clock; the receiver's is told apart by the round trip less the
/// source's wait (<see cref="LiveRelayClock"/>). More than <see cref="LiveRelayClock.MostSkew"/> apart — or not measured yet — no new Dealer
/// round is taken (a round of ours opens only on one): closed on failure. Logged once a minute while it lasts.</item>
/// <item>The Volta matches swept as the feed sweeps them (a week), once an hour; the live rounds by the data retention of every server.</item>
/// <item>Rows of games this server does not serve are passed over (<see cref="LiveRelayRowFate.NotServed"/>): counted, and logged once a
/// minute at most with their games — a source that ignores the games named hands them on every read.</item>
/// </list>
/// </summary>
public sealed partial class LiveRelayClient(
    NpgsqlDataSource dataSource,
    IHttpClientFactory httpClients,
    LiveRelayApplier applier,
    VoltaMatchStore volta,
    IOptions<LiveOptions> options,
    TimeProvider time,
    ILogger<LiveRelayClient> logger) : BackgroundService
{
    /// <summary>The named HttpClient of the relay (no logging handler: it would log a line a call).</summary>
    public const string ClientName = "live-relay";

    /// <summary>The relay's advisory lock: one applier a database.</summary>
    public const long LockKey = 0x4C49_5645_5245_4C59; // "LIVERELY"

    /// <summary>How long a worker that does not hold the lock waits before it asks again.</summary>
    public static readonly TimeSpan LockRetry = TimeSpan.FromSeconds(5);

    /// <summary>How long after a refused key (401) the loop asks again.</summary>
    public static readonly TimeSpan RefusedRetry = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan LeastBackoff = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MostBackoff = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SweepEvery = TimeSpan.FromHours(1);
    private static readonly TimeSpan LogEvery = TimeSpan.FromMinutes(1);

    private readonly LiveRelayClock _clock = new();
    private DateTimeOffset _lastSkewLog = DateTimeOffset.MinValue;
    private DateTimeOffset _lastLockLog = DateTimeOffset.MinValue;
    private DateTimeOffset _lastNotServedLog = DateTimeOffset.MinValue;
    private readonly SortedSet<int> _notServedGames = [];
    private int _notServed;

    /// <summary>The relay's clock check, as the loop last measured it.</summary>
    public LiveRelayClock Clock => _clock;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var backoff = LeastBackoff;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunAsync(stoppingToken).ConfigureAwait(false);
                backoff = LeastBackoff;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // The read or its rows did not go through: nothing past the last saved cursor counts as applied. The same read again. Any
                // failure, not a list of them: one the list missed would stop the whole worker — its compaction and reconciliation with
                // it — and restart it on the same read for ever (the lead's review of step 4). Each row is its own transaction: retrying
                // assumes nothing written.
                Log.Failed(logger, ex.GetType().Name, ex.Message);
                await Task.Delay(backoff, time, stoppingToken).ConfigureAwait(false);
                backoff = backoff * 2 > MostBackoff ? MostBackoff : backoff * 2;
            }
        }
    }

    /// <summary>One holding of the lock: reads and applies until the connection or a read fails.</summary>
    private async Task RunAsync(CancellationToken stoppingToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(stoppingToken).ConfigureAwait(false);
        if (!await TryLockAsync(connection, stoppingToken).ConfigureAwait(false))
        {
            if (time.GetUtcNow() - _lastLockLog >= LogEvery)
            {
                _lastLockLog = time.GetUtcNow();
                Log.LockHeld(logger, LockKey);
            }

            await Task.Delay(LockRetry, time, stoppingToken).ConfigureAwait(false);
            return;
        }

        try
        {
            await FollowAsync(connection, stoppingToken).ConfigureAwait(false);
        }
        finally
        {
            await UnlockAsync(connection).ConfigureAwait(false);
        }
    }

    /// <summary>The loop under the lock: reads, applies, saves the cursor — until stopped, or a read or its rows fail.</summary>
    private async Task FollowAsync(NpgsqlConnection connection, CancellationToken stoppingToken)
    {
        var (system, cursor) = await LiveRelayCursors.ReadAsync(connection, stoppingToken).ConfigureAwait(false);
        var lastSweep = DateTimeOffset.MinValue;
        var relay = options.Value.Relay;
        var http = httpClients.CreateClient(ClientName);
        while (!stoppingToken.IsCancellationRequested)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Address(relay.Url, cursor));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", relay.Key);
            var sent = time.GetUtcNow();
            using var response = await http.SendAsync(request, stoppingToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                Log.Refused(logger);
                await Task.Delay(RefusedRetry, time, stoppingToken).ConfigureAwait(false);
                continue;
            }

            response.EnsureSuccessStatusCode();
            var changes = await response.Content.ReadChangesAsync(stoppingToken).ConfigureAwait(false);
            var received = time.GetUtcNow();
            _clock.Measure(sent, received, changes.SourceTime, changes.WaitedMs);

            var restored = system is not null && system != changes.SystemIdentifier;
            if (restored)
            {
                Log.Restored(logger, system!, changes.SystemIdentifier);
            }

            var applied = await applier.ApplyAsync(connection, changes, restored, _clock.NewRoundsAllowed, stoppingToken).ConfigureAwait(false);
            await LiveRelayCursors.SaveAsync(connection, changes.SystemIdentifier, changes.Next, stoppingToken).ConfigureAwait(false);
            (system, cursor) = (changes.SystemIdentifier, changes.Next);
            if (applied.Unwritable > 0)
            {
                Log.Unwritable(logger, applied.Unwritable);
            }

            if (applied.NotServed > 0)
            {
                _notServed += applied.NotServed;
                _notServedGames.UnionWith(applier.NotServedGames(changes));
            }

            if (_notServed > 0 && time.GetUtcNow() - _lastNotServedLog >= LogEvery)
            {
                _lastNotServedLog = time.GetUtcNow();
                Log.NotServed(logger, _notServed, string.Join(',', _notServedGames));
                _notServed = 0;
                _notServedGames.Clear();
            }

            if (!_clock.NewRoundsAllowed && time.GetUtcNow() - _lastSkewLog >= LogEvery)
            {
                _lastSkewLog = time.GetUtcNow();
                Log.Skewed(logger, _clock.Skew?.TotalMilliseconds, LiveRelayClock.MostSkew.TotalMilliseconds, applied.Held);
            }

            if (time.GetUtcNow() - lastSweep >= SweepEvery)
            {
                lastSweep = time.GetUtcNow();
                await volta.SweepAsync(VoltaFeedCourse.Keep, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Lets the lock go before the connection goes back to the pool: a session's lock outlives the hand-back (the pool resets the session
    /// at the connection's next use), and the next holding — this worker's own, after a failed read — would wait on it. A connection that
    /// broke holds nothing any more (the server ended its session): nothing to let go.
    /// </summary>
    private static async Task UnlockAsync(NpgsqlConnection connection)
    {
        if (connection.State != ConnectionState.Open)
        {
            return;
        }

        try
        {
            await using var command = new NpgsqlCommand("SELECT pg_advisory_unlock($1)", connection);
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = LockKey });
            await command.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
        {
            // The connection broke, or was left unusable, while letting go: it is not used again, and its session — the lock with it — ends
            // on the server. Never in place of the failure that ended the loop.
        }
    }

    private static async Task<bool> TryLockAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock($1)", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = LockKey });
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// The read after <paramref name="cursor"/>, naming this server's live games (<see cref="LiveRelayGames.Declared"/>): the source hands
    /// only rows this database admits. A source older than the list ignores it, and hands the thirteen every database admits.
    /// </summary>
    internal static Uri Address(string origin, string? cursor)
    {
        var path = $"{origin.TrimEnd('/')}/gw/live-relay/v1/changes?{LiveRelayGames.QueryName}={Uri.EscapeDataString(LiveRelayGames.Declared)}";
        return new Uri(cursor is null ? path : $"{path}&after={Uri.EscapeDataString(cursor)}");
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Live relay: a read or its rows failed ({Kind}: {Message}); the same read again from the last saved cursor")]
        public static partial void Failed(ILogger logger, string kind, string message);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live relay: another applier holds the relay's lock ({Key}); this one waits and applies nothing")]
        public static partial void LockHeld(ILogger logger, long key);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live relay: the source refused this server's key (401): ask it for a key (live-relay-key add)")]
        public static partial void Refused(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live relay: the source's cluster changed ({Was} to {Now}, a restore): its full read is applied whatever the rows' marks say")]
        public static partial void Restored(ILogger logger, string was, string now);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live relay: {Count} round(s) the doors never take are not written here (a lightning out of its one form, a lightning table's round recorded plain before live-core-15)")]
        public static partial void Unwritable(ILogger logger, int count);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live relay: {Count} row(s) of games this server does not serve ({Games}) passed over, never written here")]
        public static partial void NotServed(ILogger logger, int count, string games);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live relay: this server's clock is {SkewMs} ms off the source's (most {MostMs}), or not measured yet: no new Dealer round is taken ({Held} held back this read)")]
        public static partial void Skewed(ILogger logger, double? skewMs, double mostMs, int held);
    }
}

/// <summary>
/// A receiving server's clock against its source's (the lead's (C)): from one read, the source's clock at the read it answered with
/// (<see cref="LiveRelayChanges.SourceTime"/>) against this server's at the same moment — the call sent, plus the source's wait
/// (<see cref="LiveRelayChanges.WaitedMs"/>), plus half the rest of the round trip. A round trip longer than <see cref="MostTrip"/> is too
/// coarse to tell (its asymmetry alone could be a second): the last measure stands. Not measured yet: no new round.
/// </summary>
public sealed class LiveRelayClock
{
    /// <summary>The most the two clocks may be apart for a new Dealer round to be taken (the plan's §2.2).</summary>
    public static readonly TimeSpan MostSkew = TimeSpan.FromSeconds(1);

    /// <summary>The longest round trip (the wait taken off) a measure is taken from.</summary>
    public static readonly TimeSpan MostTrip = TimeSpan.FromSeconds(2);

    private readonly Lock _gate = new();
    private TimeSpan? _skew;

    /// <summary>The source's clock less this server's, as last measured; null before a measure.</summary>
    public TimeSpan? Skew
    {
        get
        {
            lock (_gate)
            {
                return _skew;
            }
        }
    }

    /// <summary>Whether a new Dealer round may be taken: measured, and within <see cref="MostSkew"/>.</summary>
    public bool NewRoundsAllowed => Skew is { } skew && skew.Duration() <= MostSkew;

    /// <summary>The skew one read tells, or null when it cannot: the source's wait longer than the round trip, or a trip too long.</summary>
    public static TimeSpan? SkewOf(DateTimeOffset sent, DateTimeOffset received, DateTimeOffset sourceTime, long waitedMs)
    {
        var waited = TimeSpan.FromMilliseconds(waitedMs);
        var trip = received - sent - waited;
        if (waitedMs < 0 || trip < TimeSpan.Zero || trip > MostTrip)
        {
            return null;
        }

        return sourceTime - (sent + waited + (trip / 2));
    }

    /// <summary>Takes one read's measure (when it tells one).</summary>
    public void Measure(DateTimeOffset sent, DateTimeOffset received, DateTimeOffset sourceTime, long waitedMs)
    {
        if (SkewOf(sent, received, sourceTime, waitedMs) is { } skew)
        {
            lock (_gate)
            {
                _skew = skew;
            }
        }
    }
}

/// <summary>The receiving server's cursor (<c>game.live_relay_cursor</c>, V553): where it goes on from, and the source cluster it is of.</summary>
public static class LiveRelayCursors
{
    /// <summary>The saved cursor, or nothing before the first read.</summary>
    public static async Task<(string? System, string? Cursor)> ReadAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = new NpgsqlCommand("SELECT system_identifier, cursor FROM game.live_relay_cursor WHERE id = 1", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? (reader.GetString(0), reader.GetString(1)) : (null, null);
    }

    /// <summary>Saves where the receiver goes on from (after the rows of the read it ends are applied).</summary>
    public static async Task SaveAsync(NpgsqlConnection connection, string system, string cursor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO game.live_relay_cursor (id, system_identifier, cursor) VALUES (1, $1, $2)
            ON CONFLICT (id) DO UPDATE SET system_identifier = EXCLUDED.system_identifier, cursor = EXCLUDED.cursor, saved_at = clock_timestamp()
            """,
            connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = system });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = cursor });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}

internal static class LiveRelayContent
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null };

    /// <summary>The changes a response carries, or a JsonException for a body that is none.</summary>
    public static async Task<LiveRelayChanges> ReadChangesAsync(this HttpContent content, CancellationToken cancellationToken)
    {
        await using var body = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonSerializer.DeserializeAsync<LiveRelayChanges>(body, Json, cancellationToken).ConfigureAwait(false)
               ?? throw new JsonException("The relay's source answered no changes.");
    }
}
