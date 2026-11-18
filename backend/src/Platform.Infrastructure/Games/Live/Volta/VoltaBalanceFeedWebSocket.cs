using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Games.Volta;

namespace Platform.Infrastructure.Games.Live.Volta;

/// <summary>
/// The Volta S (<c>volta_balance</c>, gid 325) real-time feed over the provider's push WebSocket (verified live 2026-11-16).
/// It is a SEPARATE stream from gid 313: a different server (<c>wss://novoba.sb21.net</c>, from the agent setting), a different
/// wire shape, and BINARY frames. The client (<c>JVoltaBaseWebSocket</c>) reads each binary frame as an ArrayBuffer, decodes it
/// UTF-8 (no compression), <c>JSON.parse</c>s it, and dispatches the envelope <c>{"1":type,"3":data}</c> — type 1 SESSION_CHANGE
/// (and the stake/stat updates) carry the match event array in <c>"3"</c>; a pong is <c>{"pong":N}</c> or <c>[0,N]</c>. Pings are
/// <c>"ping_N"</c> every 5 s, as the client sends.
///
/// Each event is an object with string-number keys (same family as gid 313's event): 0 start · 1 isLive · 2 home · 3 away ·
/// 8 eventId · 22 video m3u8 · 25 won (1 Home · 2 Away) · 34 status; type 4 is the jackpot (display only). What the connection does with a
/// match — open the round in the mirror, settle it, keep what the pages show — is <see cref="VoltaFeedCourse"/>'s, shared with Volta 313
/// (docs/THIET-KE-VOLTA.md §B.5.4); the money is the game host's. The live monitor runs the same feed without a <paramref name="matches"/>
/// sink. The token is minted per connect (reused for both the setting and the socket).
/// </summary>
public sealed partial class VoltaBalanceFeedWebSocket(
    ILiveRoundStore rounds, VoltaBalanceLiveState state, SunwinProxy proxy, LiveConfigResolver resolver, TimeProvider time,
    ILogger<VoltaBalanceFeedWebSocket> logger, IVoltaMatchSink? matches = null)
{
    private const int MostMessageBytes = 1 << 20;
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(5);
    // A type-1 frame comes about twice a second (2 112 in 20 minutes, the capture of 2026-11-18); only game frames count as the feed
    // alive — a pong does not (docs/THIET-KE-LIVE.md §4.7). Silence past a couple of match cycles means a dead-but-open socket —
    // reconnect. The age cap reconnects on a fresh token in time.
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

            var ping = Encoding.UTF8.GetBytes("ping_" + (++n)); // JVoltaBaseWebSocket.sendPing: "ping_" + (e+1).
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

            // The feed sends its JSON as BINARY frames (the client decodes ArrayBuffer -> UTF-8 -> JSON.parse). Treat Text and
            // Binary the same: the bytes are UTF-8 JSON either way.
            if (received.MessageType is WebSocketMessageType.Text or WebSocketMessageType.Binary && message.Length > 0)
            {
                await HandleAsync(gameId, videoJs, feedState, message.GetBuffer().AsMemory(0, (int)message.Length), cancellationToken).ConfigureAwait(false);
            }

            message.SetLength(0);
        }
    }

    private async Task HandleAsync(int gameId, string videoJs, FeedState feedState, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(payload);
        }
        catch (JsonException)
        {
            return;
        }

        using (document)
        {
            // Pong is {"pong":N} or [0,N]; a game frame is {"1":type,"3":payload}: type 1 the match, type 4 the jackpot. Types 2 (the
            // provider's balancing — we do none, the owner's Q-V2), 3 (its own statistics) and 99 (its players' payouts) are not ours.
            var root = document.RootElement;
            if (VoltaFeedFrames.ReadBalanceJackpot(root) is { } jackpot)
            {
                await feedState.Course.JackpotAsync(jackpot, cancellationToken).ConfigureAwait(false);
                return;
            }

            var events = VoltaFeedFrames.ReadBalanceSession(root);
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Volta S feed (game {GameId}): connected")]
        public static partial void Connected(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Volta S feed (game {GameId}): upstream closed; reconnecting")]
        public static partial void UpstreamClosed(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta S feed (game {GameId}): stream silent; reconnecting")]
        public static partial void Silent(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta S feed (game {GameId}): receive failed; reconnecting")]
        public static partial void ReceiveFailed(ILogger logger, int gameId, Exception exception);
    }
}
