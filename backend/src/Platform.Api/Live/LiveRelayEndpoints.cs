using System.Text.Json;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Primitives;
using Platform.Infrastructure.Games.Live.Relay;

namespace Platform.Api.Live;

/// <summary>
/// The relay's source endpoint (docs/THIET-KE-NGUON-LIVE-CHUNG.md §2.1, §10): <c>GET /gw/live-relay/v1/changes?after=&lt;cursor&gt;</c>, a
/// receiving server's key in <c>Authorization: Bearer</c>. Under <c>/gw/</c>, which Caddy already sends to the Api (the plan's
/// <c>/api/…</c> reaches the client release on the player site).
/// <list type="bullet">
/// <item>No key, an unknown or a revoked one: 401, nothing else said. A cursor that is no cursor: 400 (no cursor at all is the first, full
/// read).</item>
/// <item>The receiver's games: <c>games=305,306,…</c> (<see cref="LiveRelayGames"/>), those of them this source has; none named, the
/// thirteen of <see cref="LiveRelayGames.Undeclared"/>. A list that is no list: 400.</item>
/// <item>A long poll: the changes as soon as there are any (or at once for a full read), read again every <see cref="LiveRelayTimings.Every"/>
/// up to <see cref="LiveRelayTimings.Longest"/>, then the empty answer with its cursor.</item>
/// <item>Each key one call at a time, at most <see cref="LiveRelayGate.MostPerMinute"/> a minute: 429 beyond.</item>
/// <item>Exactly the v1 contract (<see cref="LiveRelayChanges"/>): its records name their fields.</item>
/// </list>
/// </summary>
public static class LiveRelayEndpoints
{
    public const string ChangesPath = "/gw/live-relay/v1/changes";

    // No naming policy: the contract's names are its records' [JsonPropertyName] alone.
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null, WriteIndented = false };

    public static WebApplicationBuilder AddLiveRelayEndpoints(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.TryAddSingleton<LiveRelaySource>();
        builder.Services.TryAddSingleton<LiveRelayConsumers>();
        builder.Services.TryAddSingleton<LiveRelayGate>();
        builder.Services.TryAddSingleton(LiveRelayTimings.Default);
        return builder;
    }

    public static WebApplication MapLiveRelayEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(ChangesPath, (HttpContext http) => ChangesAsync(
            http,
            app.Services.GetRequiredService<LiveRelaySource>(),
            app.Services.GetRequiredService<LiveRelayConsumers>(),
            app.Services.GetRequiredService<LiveRelayGate>(),
            app.Services.GetRequiredService<LiveRelayTimings>(),
            app.Services.GetRequiredService<TimeProvider>()));
        return app;
    }

    private static async Task ChangesAsync(
        HttpContext http, LiveRelaySource source, LiveRelayConsumers consumers, LiveRelayGate gate, LiveRelayTimings timings, TimeProvider time)
    {
        var cancellationToken = http.RequestAborted;
        http.Response.Headers.CacheControl = "no-store";
        if (await consumers.ResolveAsync(BearerOf(http.Request.Headers.Authorization), cancellationToken).ConfigureAwait(false) is not { } consumer)
        {
            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        LiveRelayCursor? after = null;
        var asked = http.Request.Query["after"];
        if (asked.Count > 1 || (asked.Count == 1 && (after = LiveRelayCursor.TryRead(asked[0])) is null))
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var games = LiveRelayGames.Undeclared;
        var named = http.Request.Query[LiveRelayGames.QueryName];
        if (named.Count > 1 || (named.Count == 1 && !LiveRelayGames.TryRead(named[0], out games)))
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var pass = gate.TryEnter(consumer.Name);
        if (pass is null)
        {
            http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return;
        }

        var started = time.GetTimestamp();
        LiveRelayChanges changes;
        TimeSpan waited;
        while (true)
        {
            waited = time.GetElapsedTime(started);
            changes = await source.ReadAsync(after, games, cancellationToken).ConfigureAwait(false);
            if (changes.Full || changes.Count > 0 || time.GetElapsedTime(started) + timings.Every > timings.Longest)
            {
                break;
            }

            await Task.Delay(timings.Every, time, cancellationToken).ConfigureAwait(false);
        }

        // How long the call waited before the read it answers with (the receiver's clock check takes it off the round trip).
        changes = changes with { WaitedMs = (long)waited.TotalMilliseconds };
        http.Response.ContentType = "application/json";
        await JsonSerializer.SerializeAsync(http.Response.Body, changes, Json, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The key of an <c>Authorization: Bearer &lt;key&gt;</c> header, or null for any other.</summary>
    private static string? BearerOf(StringValues header) =>
        header.Count == 1 && header[0] is { } value && value.StartsWith("Bearer ", StringComparison.Ordinal) ? value["Bearer ".Length..] : null;
}

/// <summary>How the relay's long poll waits: it reads again every <paramref name="Every"/>, answering by <paramref name="Longest"/> at most.</summary>
public sealed record LiveRelayTimings(TimeSpan Every, TimeSpan Longest)
{
    /// <summary>Half a second between reads (a change waits for one at most), 25 seconds a call at most (§2.1).</summary>
    public static LiveRelayTimings Default { get; } = new(TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(25));
}

/// <summary>
/// Each receiving server's share of the endpoint, by its consumer's name: one call at a time (a second, while one is waiting, is refused),
/// and at most <see cref="MostPerMinute"/> calls a minute.
/// </summary>
public sealed class LiveRelayGate(TimeProvider time)
{
    /// <summary>Calls a minute a key may make: a busy source answers about twice a second; the rest is room.</summary>
    public const int MostPerMinute = 300;

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Lane> _lanes = new(StringComparer.Ordinal);

    /// <summary>A pass for one call of <paramref name="name"/>, to dispose when the call is over; null when it may not call now.</summary>
    public IDisposable? TryEnter(string name)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            if (!_lanes.TryGetValue(name, out var lane))
            {
                _lanes[name] = lane = new Lane { WindowFrom = now };
            }

            if (lane.InCall)
            {
                return null;
            }

            if (now - lane.WindowFrom >= Window)
            {
                lane.WindowFrom = now;
                lane.Calls = 0;
            }

            if (lane.Calls >= MostPerMinute)
            {
                return null;
            }

            lane.Calls++;
            lane.InCall = true;
            return new Pass(this, lane);
        }
    }

    private void Leave(Lane lane)
    {
        lock (_gate)
        {
            lane.InCall = false;
        }
    }

    private sealed class Lane
    {
        public DateTimeOffset WindowFrom { get; set; }

        public int Calls { get; set; }

        public bool InCall { get; set; }
    }

    private sealed class Pass(LiveRelayGate gate, Lane lane) : IDisposable
    {
        private int _left;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _left, 1) == 0)
            {
                gate.Leave(lane);
            }
        }
    }
}
