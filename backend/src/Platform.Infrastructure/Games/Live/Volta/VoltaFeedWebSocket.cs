using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Games.Volta;

namespace Platform.Infrastructure.Games.Live.Volta;

/// <summary>
/// The Volta real-time feed over the provider's push WebSocket (verified from the client: `VoltaPopup` connects
/// <c>{domains.socket}?token=&lt;voltaToken&gt;</c> = <c>wss://novoga.sb21.net?token=…</c>; `VoltaBaseWebSocket` reads JSON text,
/// pings <c>"ping_N"</c>; `VoltaSocket` dispatches <c>{t,d}</c> where <c>t=="current"</c> and <c>d</c> is the JSON string of the
/// leagues snapshot). This is the path the real client uses — one connection, server-pushed — so it never trips the REST
/// rate-limit that blocked the account when we polled.
///
/// Each <c>"current"</c> push carries the league's one match (<see cref="VoltaFeedFrames"/>); what the connection does with it — open the
/// round in the mirror, settle it with the golden-goal result, keep what the pages show — is <see cref="VoltaFeedCourse"/>'s, shared with
/// Volta S. The money is the game host's: the worker only writes the mirror (docs/THIET-KE-VOLTA.md §B.5.4). The live monitor runs the same
/// feed without a <paramref name="matches"/> sink, for its tile and its video.
/// </summary>
public sealed partial class VoltaFeedWebSocket(
    ILiveRoundStore rounds, VoltaLiveState state, SunwinProxy proxy, LiveConfigResolver resolver, TimeProvider time,
    ILogger<VoltaFeedWebSocket> logger, IVoltaMatchSink? matches = null)
{
    private const int MostMessageBytes = 1 << 20;
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(5);
    // The provider pushes "current" many times a second (16 164 frames in 20 minutes, the capture of 2026-11-18); only those count as
    // the feed alive — a pong does not (a socket can be open, answer pings and carry no game: docs/THIET-KE-LIVE.md §4.7). Silence past
    // a couple of match cycles means a dead-but-open socket — reconnect. The age cap reconnects on a fresh token in time.
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(200);
    private static readonly TimeSpan MostConnectionAge = TimeSpan.FromMinutes(15);

    /// <summary>Connects with the token on the URL and serves until the socket drops, goes silent, ages out, or cancellation.</summary>
    public async Task ServeAsync(int gameId, string socketUrl, string voltaToken, string videoJs, CancellationToken cancellationToken)
    {
        using var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.Zero;
        socket.Options.SetRequestHeader("Origin", resolver.Current.WebOrigin); // the page opening it is the Sunwin web client.
        if (proxy.Proxy is not null)
        {
            socket.Options.Proxy = proxy.Proxy; // out through the clean VN proxy (sb21.net is region-locked like Sunwin).
        }

        var url = socketUrl + (socketUrl.Contains('?') ? "&" : "?") + "token=" + Uri.EscapeDataString(voltaToken);
        await socket.ConnectAsync(new Uri(url), cancellationToken).ConfigureAwait(false);
        Log.Connected(logger, gameId);

        using var connection = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var feedState = new FeedState(new VoltaFeedCourse((short)gameId, rounds, matches, time, logger)) { LastMessageAt = time.GetUtcNow() };
        var pings = SendPingsAsync(socket, connection.Token);
        var silence = WatchSilenceAsync(gameId, feedState, connection, cancellationToken);
        try
        {
            await ReceiveLoopAsync(socket, gameId, videoJs, feedState, connection.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Silence/age tripped a reconnect; return so the provider reconnects with a fresh token.
        }
        finally
        {
            await connection.CancelAsync().ConfigureAwait(false);
            await Swallow(pings).ConfigureAwait(false);
            await Swallow(silence).ConfigureAwait(false);
        }
    }

    private async Task SendPingsAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        var n = 0;
        using var timer = new PeriodicTimer(PingInterval, time);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            if (socket.State != WebSocketState.Open)
            {
                return;
            }

            var ping = Encoding.UTF8.GetBytes("ping_" + (++n)); // VoltaBaseWebSocket.sendPing: "ping_" + (e+1).
            try
            {
                await socket.SendAsync(ping, WebSocketMessageType.Text, true, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
        }
    }

    private async Task WatchSilenceAsync(int gameId, FeedState feedState, CancellationTokenSource connection, CancellationToken cancellationToken)
    {
        var connectedAt = time.GetUtcNow();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5), time);
        while (await timer.WaitForNextTickAsync(connection.Token).ConfigureAwait(false))
        {
            var now = time.GetUtcNow();
            if (now - feedState.LastMessageAt >= SilenceLimit || now - connectedAt >= MostConnectionAge)
            {
                Log.Silent(logger, gameId);
                await connection.CancelAsync().ConfigureAwait(false);
                return;
            }
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket socket, int gameId, string videoJs, FeedState feedState, CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        while (!cancellationToken.IsCancellationRequested)
        {
            WebSocketReceiveResult received;
            try
            {
                received = await socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
            }
            catch (WebSocketException ex)
            {
                Log.ReceiveFailed(logger, gameId, ex);
                return;
            }

            if (received.MessageType == WebSocketMessageType.Close)
            {
                Log.UpstreamClosed(logger, gameId);
                return;
            }

            if (message.Length + received.Count > MostMessageBytes)
            {
                return;
            }

            message.Write(buffer, 0, received.Count);
            if (!received.EndOfMessage)
            {
                continue;
            }

            if (received.MessageType == WebSocketMessageType.Text && message.Length > 0)
            {
                await HandleAsync(gameId, videoJs, feedState, message.GetBuffer().AsMemory(0, (int)message.Length), cancellationToken).ConfigureAwait(false);
            }

            message.SetLength(0);
        }
    }

    private async Task HandleAsync(int gameId, string videoJs, FeedState feedState, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        string type;
        string data;
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            // Pong is {"pong":N} or [0,N]; the feed message is {"t":"current","d":"<json>"}. Only "current" carries events.
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("t", out var t) || t.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("d", out var d) || d.ValueKind != JsonValueKind.String)
            {
                return;
            }

            type = t.GetString() ?? "";
            data = d.GetString() ?? "";
        }
        catch (JsonException)
        {
            return;
        }

        if (!string.Equals(type, "current", StringComparison.Ordinal) || data.Length == 0)
        {
            return;
        }

        await ApplyCurrentAsync(gameId, videoJs, feedState, data, cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyCurrentAsync(int gameId, string videoJs, FeedState feedState, string data, CancellationToken cancellationToken)
    {
        var events = VoltaFeedFrames.ReadClassicCurrent(data);
        if (events.Count == 0)
        {
            return;
        }

        feedState.LastMessageAt = time.GetUtcNow();
        await feedState.Course.FrameAsync(videoJs, cancellationToken).ConfigureAwait(false);
        foreach (var match in events)
        {
            await feedState.Course.MatchAsync(match, cancellationToken).ConfigureAwait(false);
            if (match.Won == 0 && match.VideoLink is { } video)
            {
                // The monitor's video: the provider's player page plays the clip from the match's start.
                state.Set(new VoltaLiveMatchView(match.EventId, match.Home, match.Away, video, match.StartsAt ?? default, videoJs));
            }
        }
    }

    private static async Task Swallow(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private sealed class FeedState(VoltaFeedCourse course)
    {
        public DateTimeOffset LastMessageAt;
        public VoltaFeedCourse Course { get; } = course;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Volta feed (game {GameId}): connected")]
        public static partial void Connected(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Volta feed (game {GameId}): upstream closed; reconnecting")]
        public static partial void UpstreamClosed(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta feed (game {GameId}): stream silent; reconnecting")]
        public static partial void Silent(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta feed (game {GameId}): receive failed; reconnecting")]
        public static partial void ReceiveFailed(ILogger logger, int gameId, Exception exception);
    }
}
