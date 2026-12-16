using System.Collections.Concurrent;
using System.Net.WebSockets;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Games.Live;

namespace Platform.Ledger.Tests.Live.Hit;

/// <summary>
/// A HITCLUB live gateway for the tests, on <see cref="FakeLiveUpstream"/>: it takes the feed's auth frame, acknowledges it as the
/// gateway does (<c>[1,true,0,uid,zone,null]</c>), takes the two subscribe frames, then plays the scenario's frames.
/// </summary>
internal static class HitUpstream
{
    /// <summary>The seed's access token: a secret the recorder must never write.</summary>
    public const string Token = "tok-9f3c1e7a2b";

    /// <summary>The feed account's id, as the auth acknowledgement names it.</summary>
    public const string AccountId = "8765432";

    public static readonly string AuthFrame =
        $"[1,\"MiniGame2\",\"\",\"\",{{\"agentId\":\"1\",\"accessToken\":\"{Token}\",\"reconnect\":false}}]";

    /// <summary>The seed of <paramref name="gameId"/> on <paramref name="upstream"/>: generation 1, as long as the test refreshes none.</summary>
    public static ReplaceableSeeds Seeds(int gameId, FakeLiveUpstream upstream) => new(gameId, upstream.Url.ToString());

    /// <summary>Takes the auth frame, acknowledges it, and takes the two subscribe frames (a keep-alive in between is skipped).</summary>
    public static async Task<SemaphoreSlim> HandshakeAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var sending = new SemaphoreSlim(1, 1);
        _ = await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken) ?? throw new IOException("Closed before the auth frame.");
        await FakeLiveUpstream.SendAsync(sending, socket, $"[1,true,0,\"{AccountId}\",\"MiniGame2\",null]", cancellationToken);
        for (var subscribes = 0; subscribes < 2;)
        {
            var frame = await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken) ?? throw new IOException("Closed before the subscribe.");
            subscribes += frame.StartsWith("[\"6\"", StringComparison.Ordinal) ? 1 : 0;
        }

        return sending;
    }

    /// <summary>Keeps the socket open, reading the feed's keep-alives, until it closes.</summary>
    public static async Task HoldAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        while (socket.State == WebSocketState.Open && await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken) is not null)
        {
        }
    }

    /// <summary>A seed source whose seed the test can replace (a fresh token: the next generation).</summary>
    public sealed class ReplaceableSeeds(int gameId, string url) : IFeedSeedSource
    {
        private long _generation = 1;

        public void Refresh() => Interlocked.Increment(ref _generation);

        public FeedSeed? Current(int game) => game == gameId ? new FeedSeed(AuthFrame, url, Interlocked.Read(ref _generation)) : null;
    }
}

/// <summary>What a feed logged at Information and above, with the feed's own (fake) time it said it at.</summary>
internal sealed class HitHeardLog<T>(TimeProvider clock) : ILogger<T>
{
    private readonly ConcurrentQueue<(DateTimeOffset At, LogLevel Level, string Line)> _lines = new();

    public IReadOnlyList<(DateTimeOffset At, LogLevel Level, string Line)> Lines => [.. _lines];

    public int Count(string text, LogLevel? level = null) =>
        _lines.Count(l => l.Line.Contains(text, StringComparison.Ordinal) && (level is null || l.Level == level));

    public IReadOnlyList<DateTimeOffset> Times(string text) =>
        [.. _lines.Where(l => l.Line.Contains(text, StringComparison.Ordinal)).Select(l => l.At)];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
        {
            _lines.Enqueue((clock.GetUtcNow(), logLevel, formatter(state, exception)));
        }
    }
}
