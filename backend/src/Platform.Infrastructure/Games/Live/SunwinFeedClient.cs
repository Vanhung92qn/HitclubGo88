using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// One Sunwin live-feed WebSocket connection (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3, faithful to the old tool's gateway.js):
/// it connects, replays the captured auth frame, subscribes (cmd 1950), and sends the mandatory keep-alive (opcode 7) every
/// second — without it the upstream kicks the socket in ~30 s. It reads the game-data frames (opcode 5) and writes the round
/// mirror: a new round (1955) opens, a result (1956) settles, and the initial state's history (1950 htr) backfills. A dropped
/// connection is reconnected with a capped backoff. No money here — the game host settles against the mirror (Pha C).
/// </summary>
public sealed partial class SunwinFeedClient(ILiveRoundStore rounds, SunwinProxy proxy, LiveConfigResolver resolver, TimeProvider time, ILogger<SunwinFeedClient> logger)
{
    private const int GameDataOpcode = 5;   // MessageResponse.Extension_Response
    private const int KeepAliveOpcode = 7;   // MessageRequest.Ping_Type
    private const int ZonePluginOpcode = 6;  // MessageRequest.ZonePlugin_Type
    private const int SubscribeInfo = 1950;
    private const int StartGame = 1955;
    private const int Finish = 1956;

    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan BackoffBase = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan BackoffMax = TimeSpan.FromSeconds(30);
    private const int MostMessageBytes = 1 << 20; // 1 MiB; a live frame is far smaller.

    // A connection is dropped and remade with the current seed when the seed changes (a token refresh written to disk) or
    // after this long — so the feed always runs on a token well inside its ~30-minute life, with no process restart (§6).
    private static readonly TimeSpan MostConnectionAge = TimeSpan.FromMinutes(18);
    private static readonly TimeSpan SeedWaitDelay = TimeSpan.FromSeconds(3);

    // A live socket sends viewer-count/round frames every few seconds; this long with NOTHING received means the upstream
    // went half-open (stopped sending without closing — seen on the 789 Tài Xỉu feed, which stalled ~90 s in and then sat
    // silent). Reconnect at once rather than hang until the age cap. The keep-alive stops the socket being idle-CLOSED; this
    // stops US hanging on a dead-but-open one.
    private static readonly TimeSpan DataSilenceLimit = TimeSpan.FromSeconds(50);

    /// <summary>Runs one game's feed until cancelled: connect with the current seed, serve, and reconnect on a drop, a
    /// seed change (a fresh token) or a capped connection age.</summary>
    public async Task RunAsync(LiveOptions.FeedGameOptions game, IFeedSeedSource seeds, CancellationToken cancellationToken)
    {
        var attempts = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            var seed = seeds.Current(game.GameId);
            if (seed is null)
            {
                Log.NoSeed(logger, game.GameId);
                if (!await DelayAsync(SeedWaitDelay, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                continue;
            }

            try
            {
                await ServeAsync(game, seed.Value, seeds, cancellationToken).ConfigureAwait(false);
                attempts = 0; // ServeAsync returns on a clean close OR a deliberate reconnect (seed change / age); reconnect at once.
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.ConnectionFailed(logger, game.GameId, ex);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            var delay = TimeSpan.FromMilliseconds(Math.Min(
                BackoffBase.TotalMilliseconds * Math.Pow(2, attempts), BackoffMax.TotalMilliseconds));
            attempts++;
            try
            {
                await Task.Delay(delay, time, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private async Task ServeAsync(LiveOptions.FeedGameOptions game, FeedSeed seed, IFeedSeedSource seeds, CancellationToken cancellationToken)
    {
        using var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.Zero; // we send the upstream's own opcode-7 keep-alive ourselves.
        // The Origin is the CURRENT web domain (it rotates every few days); read it per connect so each reconnect follows
        // a domain change with no restart (docs/NHIEM-VU-GAME-LIVESTREAM.md §6).
        socket.Options.SetRequestHeader("Origin", resolver.Current.WebOrigin);
        if (proxy.Proxy is not null)
        {
            socket.Options.Proxy = proxy.Proxy; // out through the clean VN proxy so the source IP matches the token's.
        }
        await socket.ConnectAsync(new Uri(seed.WsUrl), cancellationToken).ConfigureAwait(false);
        Log.Connected(logger, game.GameId);

        var sendLock = new SemaphoreSlim(1, 1);
        // Replay the captured auth frame verbatim, then WAIT for the upstream to acknowledge it (its first frame back, the
        // profile cmd 100) before subscribing — that is exactly what the real client does (it subscribes ~96 ms later, the
        // instant the ack arrives, never before). A subscribe that races the auth is silently dropped: the upstream sends
        // no 1950 initial state and no rounds, only lobby frames (profile, jackpots). The race was invisible on a
        // low-latency link but bit the higher-latency VPS→proxy path. The subscribe is sent from the receive loop on the
        // first frame, so this holds at any latency (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3).
        await SendTextAsync(socket, sendLock, seed.AuthFrame, cancellationToken).ConfigureAwait(false);
        Log.AuthSent(logger, game.GameId, seed.AuthFrame.Length);

        using var connection = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var lastFrame = new StrongBox<DateTimeOffset>(time.GetUtcNow());
        var keepAlive = KeepAliveLoopAsync(socket, sendLock, connection.Token);
        var reseeder = ReconnectWhenStaleAsync(game.GameId, seeds, seed.Generation, connection, cancellationToken);
        var watchdog = DataWatchdogAsync(game.GameId, lastFrame, connection);
        try
        {
            await ReceiveLoopAsync(socket, sendLock, game, lastFrame, connection.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // A deliberate reconnect (the seed changed, the age cap, or the data-silence watchdog): return so RunAsync
            // reconnects at once with the current seed — no backoff, not an error.
        }
        finally
        {
            await connection.CancelAsync().ConfigureAwait(false);
            try
            {
                await Task.WhenAll(keepAlive, reseeder, watchdog).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The keep-alive, reseeder and watchdog loops end with the connection; their cancellation is expected.
            }
        }
    }

    /// <summary>
    /// Cancels the live connection when the seed on disk changes (a token refresh — reconnect at once on the fresh token)
    /// or when the connection reaches its age cap (a backstop so the token never nears its ~30-minute expiry). This is what
    /// lets the relogin refresh tokens with no process restart and no blip.
    /// </summary>
    private async Task ReconnectWhenStaleAsync(int gameId, IFeedSeedSource seeds, long connectedGeneration, CancellationTokenSource connection, CancellationToken cancellationToken)
    {
        var connectedAt = time.GetUtcNow();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10), time);
        while (await timer.WaitForNextTickAsync(connection.Token).ConfigureAwait(false))
        {
            var current = seeds.Current(gameId);
            var seedChanged = current is not null && current.Value.Generation != connectedGeneration;
            var tooOld = time.GetUtcNow() - connectedAt >= MostConnectionAge;
            if (seedChanged || tooOld)
            {
                Log.Reseeding(logger, gameId, seedChanged ? "a fresh seed" : "the age cap");
                await connection.CancelAsync().ConfigureAwait(false);
                return;
            }
        }
    }

    /// <summary>
    /// Cancels the connection when NOTHING has been received for <see cref="DataSilenceLimit"/> — a half-open socket the
    /// upstream stopped feeding without closing, so the receive loop would otherwise block until the age cap. Checked on a
    /// short tick off the injected clock; <paramref name="lastFrame"/> is stamped by the receive loop on every frame.
    /// </summary>
    private async Task DataWatchdogAsync(int gameId, StrongBox<DateTimeOffset> lastFrame, CancellationTokenSource connection)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10), time);
        while (await timer.WaitForNextTickAsync(connection.Token).ConfigureAwait(false))
        {
            if (time.GetUtcNow() - lastFrame.Value >= DataSilenceLimit)
            {
                Log.DataSilence(logger, gameId);
                await connection.CancelAsync().ConfigureAwait(false);
                return;
            }
        }
    }

    /// <summary>A cancellable delay that returns false when cancellation was requested (so the caller can stop cleanly).</summary>
    private async Task<bool> DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(delay, time, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task KeepAliveLoopAsync(ClientWebSocket socket, SemaphoreSlim sendLock, CancellationToken cancellationToken)
    {
        var seq = 0;
        using var timer = new PeriodicTimer(KeepAliveInterval, time);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            if (socket.State != WebSocketState.Open)
            {
                return;
            }

            seq++;
            var frame = JsonSerializer.Serialize(new object[] { KeepAliveOpcode, "Livestream", seq, 0 });
            await SendTextAsync(socket, sendLock, frame, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket socket, SemaphoreSlim sendLock, LiveOptions.FeedGameOptions game, StrongBox<DateTimeOffset> lastFrame, CancellationToken cancellationToken)
    {
        var subscribed = false;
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
                Log.ReceiveFailed(logger, game.GameId, ex);
                return;
            }

            lastFrame.Value = time.GetUtcNow(); // for the data-silence watchdog: we are still being fed.
            Log.Received(logger, game.GameId, received.Count, received.MessageType, received.EndOfMessage);

            if (received.MessageType == WebSocketMessageType.Close)
            {
                Log.UpstreamClosed(logger, game.GameId, (int?)received.CloseStatus ?? 0);
                return;
            }

            if (message.Length + received.Count > MostMessageBytes)
            {
                Log.MessageTooBig(logger, game.GameId);
                return; // reconnect fresh rather than grow without bound on a runaway frame.
            }

            message.Write(buffer, 0, received.Count);
            if (!received.EndOfMessage)
            {
                continue;
            }

            if (received.MessageType == WebSocketMessageType.Text && message.Length > 0)
            {
                // The upstream has answered our auth (this first frame is its profile/ack): subscribe now, once, as the
                // real client does — before this, a subscribe is dropped and no game data flows.
                if (!subscribed)
                {
                    await SendTextAsync(socket, sendLock, SubscribeFrame(game.Plugin), cancellationToken).ConfigureAwait(false);
                    subscribed = true;
                    Log.Subscribed(logger, game.GameId, game.AuthFrame.Length);
                }

                await HandleAsync(game, message.GetBuffer().AsMemory(0, (int)message.Length), cancellationToken).ConfigureAwait(false);
            }

            message.SetLength(0);
        }
    }

    private async Task HandleAsync(LiveOptions.FeedGameOptions game, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        int cmd;
        int opcode;
        JsonElement body;
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < 2)
            {
                return;
            }

            opcode = root[0].GetInt32();
            if (opcode != GameDataOpcode)
            {
                Log.Frame(logger, game.GameId, opcode, -1);
                return; // Only game-data frames (opcode 5) carry a cmd we mirror.
            }

            body = root[1].Clone();
            if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("cmd", out var cmdElement) || !cmdElement.TryGetInt32(out cmd))
            {
                Log.Frame(logger, game.GameId, opcode, -2);
                return;
            }
        }
        catch (JsonException ex)
        {
            Log.BadFrame(logger, game.GameId, ex);
            return;
        }

        Log.Frame(logger, game.GameId, opcode, cmd);
        switch (cmd)
        {
            case StartGame:
                await HandleStartAsync(game, body, cancellationToken).ConfigureAwait(false);
                break;
            case Finish:
                await HandleFinishAsync(game, body, cancellationToken).ConfigureAwait(false);
                break;
            case SubscribeInfo:
                await HandleInitialAsync(game, body, cancellationToken).ConfigureAwait(false);
                break;
            default:
                break; // 1957 bet updates and 1967 viewer counts are display-only upstream; our own money is our own.
        }
    }

    private async Task HandleStartAsync(LiveOptions.FeedGameOptions game, JsonElement body, CancellationToken cancellationToken)
    {
        var sessionId = SessionId(body);
        if (sessionId is null)
        {
            return;
        }

        await rounds.OpenAsync(
            game.GameId, sessionId.Value,
            InstantMillis(body, "startBettingTime"), InstantMillis(body, "endBettingTime"),
            Int(body, "timeBet"), Bool(body, "isJackpot"), String(body, "dealerName"), cancellationToken).ConfigureAwait(false);
        Log.RoundOpened(logger, game.GameId, sessionId.Value);
    }

    private async Task HandleFinishAsync(LiveOptions.FeedGameOptions game, JsonElement body, CancellationToken cancellationToken)
    {
        var sessionId = SessionId(body);
        var resultRaw = String(body, "resultRaw");
        if (sessionId is null || string.IsNullOrWhiteSpace(resultRaw))
        {
            return;
        }

        await SettleAsync(game.GameId, sessionId.Value, resultRaw, body, cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleInitialAsync(LiveOptions.FeedGameOptions game, JsonElement body, CancellationToken cancellationToken)
    {
        // Backfill the history the initial state carries (htr): each past round's result, idempotent.
        if (!body.TryGetProperty("htr", out var history) || history.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var backfilled = 0;
        foreach (var entry in history.EnumerateArray())
        {
            var sessionId = SessionId(entry);
            var resultRaw = String(entry, "resultRaw");
            if (sessionId is null || string.IsNullOrWhiteSpace(resultRaw))
            {
                continue;
            }

            await SettleAsync(game.GameId, sessionId.Value, resultRaw, entry, cancellationToken).ConfigureAwait(false);
            backfilled++;
        }

        Log.HistoryBackfilled(logger, game.GameId, backfilled);
    }

    private async Task SettleAsync(int gameId, long sessionId, string resultRaw, JsonElement body, CancellationToken cancellationToken)
    {
        var outcome = await rounds.SettleAsync(
            gameId, sessionId, resultRaw, SunwinResultParser.ToJson(gameId, resultRaw),
            String(body, "betTypeResult"), String(body, "jackpotResultRaw"), Bool(body, "isJackpot"),
            time.GetUtcNow(), cancellationToken).ConfigureAwait(false);

        switch (outcome.Result)
        {
            case LiveSettleResult.Settled:
                Log.RoundSettled(logger, gameId, sessionId, resultRaw);
                break;
            case LiveSettleResult.AlreadyDifferentResult:
                Log.ResultContradicted(logger, gameId, sessionId, outcome.StoredResultRaw ?? "", resultRaw);
                break;
            case LiveSettleResult.AlreadySameResult:
            default:
                break;
        }
    }

    private static string SubscribeFrame(string plugin) =>
        JsonSerializer.Serialize(new object[] { ZonePluginOpcode, "Livestream", plugin, new SubscribeBody(SubscribeInfo) });

    private static async Task SendTextAsync(ClientWebSocket socket, SemaphoreSlim sendLock, string frame, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(frame);
        await sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            sendLock.Release();
        }
    }

    private static long? SessionId(JsonElement body) => Long(body, "sessionId") ?? Long(body, "sid");

    private static long? Long(JsonElement body, string name) =>
        body.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var value)
            ? value : null;

    private static int? Int(JsonElement body, string name) =>
        body.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var value)
            ? value : null;

    private static string? String(JsonElement body, string name) =>
        body.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String ? element.GetString() : null;

    private static bool Bool(JsonElement body, string name) =>
        body.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.True;

    private static DateTimeOffset? InstantMillis(JsonElement body, string name)
    {
        var millis = Long(body, name);
        return millis is > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(millis.Value) : null;
    }

    private sealed record SubscribeBody([property: System.Text.Json.Serialization.JsonPropertyName("cmd")] int Cmd);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Live feed (game {GameId}): connected")]
        public static partial void Connected(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live feed (game {GameId}): reconnecting on {Reason} with the current seed")]
        public static partial void Reseeding(ILogger logger, int gameId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live feed (game {GameId}): no data for the silence limit (a half-open socket); reconnecting")]
        public static partial void DataSilence(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Live feed (game {GameId}): no seed yet; waiting")]
        public static partial void NoSeed(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Live feed (game {GameId}): auth sent ({AuthLength} bytes), waiting for the upstream to acknowledge before subscribing")]
        public static partial void AuthSent(ILogger logger, int gameId, int authLength);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Live feed (game {GameId}): subscribed after the auth ack (auth frame {AuthLength} bytes)")]
        public static partial void Subscribed(ILogger logger, int gameId, int authLength);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Live feed (game {GameId}): received {Bytes} bytes, type {Type}, eom {EndOfMessage}")]
        public static partial void Received(ILogger logger, int gameId, int bytes, WebSocketMessageType type, bool endOfMessage);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Live feed (game {GameId}): frame opcode {Opcode} cmd {Cmd}")]
        public static partial void Frame(ILogger logger, int gameId, int opcode, int cmd);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live feed (game {GameId}): round {SessionId} open for betting")]
        public static partial void RoundOpened(ILogger logger, int gameId, long sessionId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live feed (game {GameId}): round {SessionId} settled, result {ResultRaw}")]
        public static partial void RoundSettled(ILogger logger, int gameId, long sessionId, string resultRaw);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live feed (game {GameId}): backfilled {Count} historical result(s) from the initial state")]
        public static partial void HistoryBackfilled(ILogger logger, int gameId, int count);

        [LoggerMessage(Level = LogLevel.Error, Message = "Live feed (game {GameId}): round {SessionId} already settled as {Stored} but upstream now says {Incoming} — kept the first, logged the contradiction")]
        public static partial void ResultContradicted(ILogger logger, int gameId, long sessionId, string stored, string incoming);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live feed (game {GameId}): upstream closed the socket (status {Status}); reconnecting")]
        public static partial void UpstreamClosed(ILogger logger, int gameId, int status);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live feed (game {GameId}): connection failed; reconnecting with backoff")]
        public static partial void ConnectionFailed(ILogger logger, int gameId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live feed (game {GameId}): receive failed; reconnecting")]
        public static partial void ReceiveFailed(ILogger logger, int gameId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live feed (game {GameId}): a frame did not parse; ignored")]
        public static partial void BadFrame(ILogger logger, int gameId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live feed (game {GameId}): a message exceeded the size cap; reconnecting")]
        public static partial void MessageTooBig(ILogger logger, int gameId);
    }
}
