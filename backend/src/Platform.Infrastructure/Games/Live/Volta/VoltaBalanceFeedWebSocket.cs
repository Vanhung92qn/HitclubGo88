using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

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
/// 8 eventId · 22 video m3u8 · 25 won (1 Home · 2 Away) · 34 status. A live event keeps the tile's round open and, when it
/// carries its clip, sets the current match for the video; a finished event (won 1/2) settles it with the 1–0 result. No money
/// here — the dashboard mirror only. The token is minted per connect (reused for both the setting and the socket).
/// </summary>
public sealed partial class VoltaBalanceFeedWebSocket(
    ILiveRoundStore rounds, VoltaBalanceLiveState state, SunwinProxy proxy, LiveConfigResolver resolver, TimeProvider time,
    ILogger<VoltaBalanceFeedWebSocket> logger)
{
    private const int MostMessageBytes = 1 << 20;
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(5);
    // Live matches push many updates a second; between matches the session rolls over within a couple of minutes. Silence
    // past that means a dead-but-open socket — reconnect. The age cap reconnects on a fresh token in time.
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
        var feedState = new FeedState { LastMessageAt = time.GetUtcNow() };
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
                feedState.LastMessageAt = time.GetUtcNow();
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
            var root = document.RootElement;
            // Pong is {"pong":N} (object, no "3") or [0,N] (array); the feed message is {"1":type,"3":[events]}. Only a
            // message with an event array in "3" carries matches.
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("3", out var events)
                || events.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            if (!feedState.DiagLogged)
            {
                feedState.DiagLogged = true;
                if (logger.IsEnabled(LogLevel.Information))
                {
                    var head = JsonSerializer.Serialize(root);
                    Log.FirstFrame(logger, head.Length, head.Length > 140 ? head[..140] : head);
                }
            }

            foreach (var ev in events.EnumerateArray())
            {
                if (ev.ValueKind == JsonValueKind.Object)
                {
                    await ApplyEventAsync(gameId, videoJs, feedState, ev, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    private async Task ApplyEventAsync(int gameId, string videoJs, FeedState feedState, JsonElement ev, CancellationToken cancellationToken)
    {
        var eventId = LongKey(ev, "8");
        if (eventId == 0)
        {
            return;
        }

        var home = StrKey(ev, "2");
        var away = StrKey(ev, "3");
        var won = IntKey(ev, "25"); // absent/0 live · 1 Home · 2 Away.

        if (won is 1 or 2)
        {
            if (feedState.Settled.Add(eventId))
            {
                var (hs, as_) = won == 1 ? (1, 0) : (0, 1); // golden goal: Home 1-0, Away 0-1.
                var raw = string.Join('\t', home, away, hs, as_);
                await rounds.SettleAsync(gameId, eventId, raw, null, null, null, false, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
                Log.Settled(logger, home, hs, as_, away);
            }

            return;
        }

        // Live (won absent/0): keep the tile's round open and, when the event carries its clip, the current match for the video.
        if (feedState.LiveEventId != eventId)
        {
            await rounds.OpenAsync(gameId, eventId, ParseStart(StrKey(ev, "0")), null, null, false, $"{home} – {away}", cancellationToken).ConfigureAwait(false);
            feedState.LiveEventId = eventId;
        }

        var video = StrKey(ev, "22");
        if (video.Length > 0)
        {
            state.Set(new VoltaLiveMatchView(eventId, home, away, video, ParseStart(StrKey(ev, "0")) ?? default, videoJs));
        }
    }

    private static DateTimeOffset? ParseStart(string value) =>
        DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var t)
            ? t
            : null;

    private static string StrKey(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : "";

    private static int IntKey(JsonElement obj, string key)
    {
        if (!obj.TryGetProperty(key, out var e))
        {
            return 0;
        }

        return e.ValueKind switch
        {
            JsonValueKind.Number => e.TryGetInt32(out var n) ? n : 0,
            JsonValueKind.String => int.TryParse(e.GetString(), out var s) ? s : 0,
            _ => 0,
        };
    }

    private static long LongKey(JsonElement obj, string key)
    {
        if (!obj.TryGetProperty(key, out var e))
        {
            return 0;
        }

        return e.ValueKind switch
        {
            JsonValueKind.Number => e.TryGetInt64(out var n) ? n : 0,
            JsonValueKind.String => long.TryParse(e.GetString(), out var s) ? s : 0,
            _ => 0,
        };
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

    private sealed class FeedState
    {
        public DateTimeOffset LastMessageAt;
        public long LiveEventId;
        public bool DiagLogged;
        public readonly HashSet<long> Settled = [];
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Volta S feed (game {GameId}): connected")]
        public static partial void Connected(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Volta S feed: first frame len {Len} head {Head}")]
        public static partial void FirstFrame(ILogger logger, int len, string head);

        [LoggerMessage(Level = LogLevel.Information, Message = "Volta S feed: settled {Home} {HomeScore}-{AwayScore} {Away}")]
        public static partial void Settled(ILogger logger, string home, int homeScore, int awayScore, string away);

        [LoggerMessage(Level = LogLevel.Information, Message = "Volta S feed (game {GameId}): upstream closed; reconnecting")]
        public static partial void UpstreamClosed(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta S feed (game {GameId}): stream silent; reconnecting")]
        public static partial void Silent(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta S feed (game {GameId}): receive failed; reconnecting")]
        public static partial void ReceiveFailed(ILogger logger, int gameId, Exception exception);
    }
}
