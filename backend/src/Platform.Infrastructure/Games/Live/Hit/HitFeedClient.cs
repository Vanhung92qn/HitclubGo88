using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Games.Live.Hit;

/// <summary>
/// One HITCLUB live-feed WebSocket connection (docs/NHIEM-VU-GAME-LIVESTREAM.md — the third live operator, v.hitclub.dealer).
/// HITCLUB is a Cocos 2.1.3 client on a different backend (hytsocesk.com), but its live protocol is the SAME readable
/// array-envelope family as Sunwin (opcode 5 data, 6 zone-plugin, 7 keep-alive), NOT the WASM the engine also ships. So this
/// is a close cousin of <see cref="SunwinFeedClient"/>: connect, replay the seed's auth frame, subscribe the game's gateway
/// plugin on zone <c>MiniGame2</c>, keep-alive every second, and mirror the round (a new session opens, a result settles, and
/// the initial state's history backfills). Verified live 2026-11-08: the auth frame is
/// <c>[1,"MiniGame2","","",{"agentId":"1","accessToken":&lt;token&gt;,"reconnect":false}]</c>, the Tài Xỉu gateway speaks
/// 15000/15005/15006/15007 and the Xóc Đĩa gateway 14000/14005/14006/14007. No money here — the game host settles its own.
/// </summary>
public sealed partial class HitFeedClient(ILiveRoundStore rounds, SunwinProxy proxy, TimeProvider time, ILogger<HitFeedClient> logger)
{
    private const int DataOpcode = 5;       // [5, {body}]
    private const int ZonePluginOpcode = 6; // ["6", zone, plugin, {cmd}]
    private const int KeepAliveOpcode = 7;  // ["7", zone, "1", seq]
    private const int AuthAckOpcode = 1;    // [1, true, 0, uid, zone, null] — the auth acknowledgement

    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan BackoffBase = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan BackoffMax = TimeSpan.FromSeconds(30);
    private const int MostMessageBytes = 1 << 20;
    private static readonly TimeSpan MostConnectionAge = TimeSpan.FromMinutes(18);
    private static readonly TimeSpan SeedWaitDelay = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan DataSilenceLimit = TimeSpan.FromSeconds(50);
    // A separate, round-level silence limit: the gateway can keep the socket alive with keepalive/state frames (which reset
    // lastFrame) yet stop delivering ROUNDS (a round opens and never settles). Round frames (open/result) land ~every 10-60 s,
    // so 120 s with none means the game has silently stalled → reconnect. (Seen on HIT Xóc Đĩa: stuck "open", never settling.)
    private static readonly TimeSpan RoundSilenceLimit = TimeSpan.FromSeconds(120);

    /// <summary>Runs one HITCLUB game's feed until cancelled, reconnecting on a drop, a fresh seed, or the age cap.</summary>
    public async Task RunAsync(HitGame game, IFeedSeedSource seeds, CancellationToken cancellationToken)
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
                attempts = 0;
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
            if (!await DelayAsync(delay, cancellationToken).ConfigureAwait(false))
            {
                return;
            }
        }
    }

    private async Task ServeAsync(HitGame game, FeedSeed seed, IFeedSeedSource seeds, CancellationToken cancellationToken)
    {
        using var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.Zero;
        // The browser's live socket sends this Origin; the upstream checks it (the operator's web host), so the server-side
        // feed must send it too — the same lesson as the video auth-verify (see HitAuthClient.WebOrigin). Per operator.
        socket.Options.SetRequestHeader("Origin", game.WebOrigin);
        if (proxy.Proxy is not null)
        {
            socket.Options.Proxy = proxy.Proxy;
        }

        await socket.ConnectAsync(new Uri(seed.WsUrl), cancellationToken).ConfigureAwait(false);
        Log.Connected(logger, game.GameId);

        var sendLock = new SemaphoreSlim(1, 1);
        // Replay the captured auth frame (zone MiniGame2 + the account's access token), then subscribe only after the auth
        // acknowledgement arrives — the same wait that keeps Sunwin from racing its subscribe ahead of the auth on a
        // higher-latency path (the first frame back is the [1,true,...] ack).
        await SendTextAsync(socket, sendLock, seed.AuthFrame, cancellationToken).ConfigureAwait(false);
        Log.AuthSent(logger, game.GameId, seed.AuthFrame.Length);

        using var connection = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var lastFrame = new StrongBox<DateTimeOffset>(time.GetUtcNow());
        var lastRound = new StrongBox<DateTimeOffset>(time.GetUtcNow());
        var keepAlive = KeepAliveLoopAsync(socket, sendLock, game.Zone, connection.Token);
        var reseeder = ReconnectWhenStaleAsync(game.GameId, seeds, seed.Generation, connection, cancellationToken);
        var watchdog = DataWatchdogAsync(game.GameId, lastFrame, lastRound, connection);
        try
        {
            await ReceiveLoopAsync(socket, sendLock, game, lastFrame, lastRound, connection.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // A deliberate reconnect (fresh seed, age cap, or the data-silence watchdog).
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
                // Expected: the helper loops end with the connection.
            }
        }
    }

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

    private async Task DataWatchdogAsync(int gameId, StrongBox<DateTimeOffset> lastFrame, StrongBox<DateTimeOffset> lastRound, CancellationTokenSource connection)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10), time);
        while (await timer.WaitForNextTickAsync(connection.Token).ConfigureAwait(false))
        {
            var now = time.GetUtcNow();
            if (now - lastFrame.Value >= DataSilenceLimit || now - lastRound.Value >= RoundSilenceLimit)
            {
                Log.DataSilence(logger, gameId);
                await connection.CancelAsync().ConfigureAwait(false);
                return;
            }
        }
    }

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

    private async Task KeepAliveLoopAsync(ClientWebSocket socket, SemaphoreSlim sendLock, string zone, CancellationToken cancellationToken)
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
            // HITCLUB keep-alive is a string-typed opcode: ["7", zone, "1", seq].
            var frame = JsonSerializer.Serialize(new object[] { KeepAliveOpcode.ToString(System.Globalization.CultureInfo.InvariantCulture), zone, "1", seq });
            await SendTextAsync(socket, sendLock, frame, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket socket, SemaphoreSlim sendLock, HitGame game, StrongBox<DateTimeOffset> lastFrame, StrongBox<DateTimeOffset> lastRound, CancellationToken cancellationToken)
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

            lastFrame.Value = time.GetUtcNow();

            if (received.MessageType == WebSocketMessageType.Close)
            {
                Log.UpstreamClosed(logger, game.GameId, (int?)received.CloseStatus ?? 0);
                return;
            }

            if (message.Length + received.Count > MostMessageBytes)
            {
                Log.MessageTooBig(logger, game.GameId);
                return;
            }

            message.Write(buffer, 0, received.Count);
            if (!received.EndOfMessage)
            {
                continue;
            }

            if (received.MessageType == WebSocketMessageType.Text && message.Length > 0)
            {
                subscribed = await HandleAsync(socket, sendLock, game, subscribed, lastRound, message.GetBuffer().AsMemory(0, (int)message.Length), cancellationToken).ConfigureAwait(false);
            }

            message.SetLength(0);
        }
    }

    /// <summary>Parses one envelope. Returns the (possibly now-true) subscribed flag: the subscribe is sent once, the instant
    /// the auth acknowledgement (opcode 1) arrives, exactly as the real client does.</summary>
    private async Task<bool> HandleAsync(ClientWebSocket socket, SemaphoreSlim sendLock, HitGame game, bool subscribed, StrongBox<DateTimeOffset> lastRound, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        int opcode;
        JsonElement body = default;
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < 2)
            {
                return subscribed;
            }

            // Opcode is sometimes a number (1, 5) and sometimes a string ("6", "7"); read either.
            opcode = root[0].ValueKind == JsonValueKind.Number ? root[0].GetInt32()
                : root[0].ValueKind == JsonValueKind.String && int.TryParse(root[0].GetString(), out var op) ? op : -1;

            if (opcode == AuthAckOpcode && !subscribed)
            {
                foreach (var frame in game.SubscribeFrames())
                {
                    await SendTextAsync(socket, sendLock, frame, cancellationToken).ConfigureAwait(false);
                }

                Log.Subscribed(logger, game.GameId, game.Plugin);
                return true;
            }

            if (opcode != DataOpcode)
            {
                return subscribed;
            }

            body = root[1].Clone();
        }
        catch (JsonException ex)
        {
            Log.BadFrame(logger, game.GameId, ex);
            return subscribed;
        }

        // Some data frames wrap the real body as {"d": {..., "cmd": X}, "cmd": 1015}; the gateway's own frames are flat.
        var inner = body;
        if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("d", out var d) && d.ValueKind == JsonValueKind.Object && d.TryGetProperty("cmd", out _))
        {
            inner = d;
        }

        if (inner.ValueKind != JsonValueKind.Object || !inner.TryGetProperty("cmd", out var cmdElement) || !cmdElement.TryGetInt32(out var cmd))
        {
            return subscribed;
        }

        Log.Frame(logger, game.GameId, opcode, cmd);
        if (cmd == game.InitialCmd)
        {
            lastRound.Value = time.GetUtcNow();
            await HandleInitialAsync(game, inner, cancellationToken).ConfigureAwait(false);
        }
        else if (cmd == game.OpenCmd)
        {
            lastRound.Value = time.GetUtcNow(); // a real round frame (not a keepalive/state tick) → the game is progressing
            await HandleOpenAsync(game, inner, cancellationToken).ConfigureAwait(false);
        }
        else if (cmd == game.ResultCmd)
        {
            lastRound.Value = time.GetUtcNow();
            await HandleResultAsync(game, inner, cancellationToken).ConfigureAwait(false);
        }
        // 15007/14007 state ticks, 706 player lists and 15008/14008 chat are display-only; our own money is our own.

        return subscribed;
    }

    private async Task HandleOpenAsync(HitGame game, JsonElement body, CancellationToken cancellationToken)
    {
        var sid = Long(body, "sid");
        if (sid is null)
        {
            return;
        }

        var betMs = Int(body, "tFB"); // time for betting, ms
        var closeAt = betMs is > 0 ? time.GetUtcNow().AddMilliseconds(betMs.Value) : (DateTimeOffset?)null;
        await rounds.OpenAsync(game.GameId, sid.Value, time.GetUtcNow(), closeAt, betMs, Bool(body, "iJp"), String(body, "dlN"), cancellationToken).ConfigureAwait(false);
        Log.RoundOpened(logger, game.GameId, sid.Value);
    }

    private async Task HandleResultAsync(HitGame game, JsonElement body, CancellationToken cancellationToken)
    {
        var sid = Long(body, "sid");
        var resultRaw = HitResultParser.ResultRaw(game, body);
        if (sid is null || string.IsNullOrWhiteSpace(resultRaw))
        {
            return;
        }

        await SettleAsync(game, sid.Value, resultRaw, cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleInitialAsync(HitGame game, JsonElement body, CancellationToken cancellationToken)
    {
        // Open the current round the initial state describes (sid + dealer), then backfill its history (htr: past results).
        var sid = Long(body, "sid");
        if (sid is not null)
        {
            await rounds.OpenAsync(game.GameId, sid.Value, time.GetUtcNow(), null, Int(body, "tFB"), false, String(body, "dlN"), cancellationToken).ConfigureAwait(false);
        }

        if (!body.TryGetProperty("htr", out var history) || history.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var backfilled = 0;
        foreach (var entry in history.EnumerateArray())
        {
            var entrySid = Long(entry, "sid");
            var entryRaw = HitResultParser.ResultRaw(game, entry);
            if (entrySid is null || string.IsNullOrWhiteSpace(entryRaw))
            {
                continue;
            }

            await SettleAsync(game, entrySid.Value, entryRaw, cancellationToken).ConfigureAwait(false);
            backfilled++;
        }

        Log.HistoryBackfilled(logger, game.GameId, backfilled);
    }

    private async Task SettleAsync(HitGame game, long sid, string resultRaw, CancellationToken cancellationToken)
    {
        var outcome = await rounds.SettleAsync(game.GameId, sid, resultRaw, null, null, null, false, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        switch (outcome.Result)
        {
            case LiveSettleResult.Settled:
                Log.RoundSettled(logger, game.GameId, sid, resultRaw);
                break;
            case LiveSettleResult.AlreadyDifferentResult:
                Log.ResultContradicted(logger, game.GameId, sid, outcome.StoredResultRaw ?? "", resultRaw);
                break;
            default:
                break;
        }
    }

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

    internal static long? Long(JsonElement body, string name) =>
        body.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var v) ? v : null;

    internal static int? Int(JsonElement body, string name) =>
        body.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var v) ? v : null;

    internal static string? String(JsonElement body, string name) =>
        body.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    internal static bool Bool(JsonElement body, string name) =>
        body.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.True;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "HIT feed (game {GameId}): connected")]
        public static partial void Connected(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "HIT feed (game {GameId}): reconnecting on {Reason} with the current seed")]
        public static partial void Reseeding(ILogger logger, int gameId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT feed (game {GameId}): no data for the silence limit (a half-open socket); reconnecting")]
        public static partial void DataSilence(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Debug, Message = "HIT feed (game {GameId}): no seed yet; waiting")]
        public static partial void NoSeed(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Debug, Message = "HIT feed (game {GameId}): auth sent ({AuthLength} bytes), waiting for the ack before subscribing")]
        public static partial void AuthSent(ILogger logger, int gameId, int authLength);

        [LoggerMessage(Level = LogLevel.Debug, Message = "HIT feed (game {GameId}): subscribed to {Plugin} after the auth ack")]
        public static partial void Subscribed(ILogger logger, int gameId, string plugin);

        [LoggerMessage(Level = LogLevel.Debug, Message = "HIT feed (game {GameId}): frame opcode {Opcode} cmd {Cmd}")]
        public static partial void Frame(ILogger logger, int gameId, int opcode, int cmd);

        [LoggerMessage(Level = LogLevel.Information, Message = "HIT feed (game {GameId}): round {SessionId} open for betting")]
        public static partial void RoundOpened(ILogger logger, int gameId, long sessionId);

        [LoggerMessage(Level = LogLevel.Information, Message = "HIT feed (game {GameId}): round {SessionId} settled, result {ResultRaw}")]
        public static partial void RoundSettled(ILogger logger, int gameId, long sessionId, string resultRaw);

        [LoggerMessage(Level = LogLevel.Information, Message = "HIT feed (game {GameId}): backfilled {Count} historical result(s)")]
        public static partial void HistoryBackfilled(ILogger logger, int gameId, int count);

        [LoggerMessage(Level = LogLevel.Error, Message = "HIT feed (game {GameId}): round {SessionId} already {Stored} but upstream now says {Incoming}; kept the first")]
        public static partial void ResultContradicted(ILogger logger, int gameId, long sessionId, string stored, string incoming);

        [LoggerMessage(Level = LogLevel.Information, Message = "HIT feed (game {GameId}): upstream closed the socket (status {Status}); reconnecting")]
        public static partial void UpstreamClosed(ILogger logger, int gameId, int status);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT feed (game {GameId}): connection failed; reconnecting with backoff")]
        public static partial void ConnectionFailed(ILogger logger, int gameId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT feed (game {GameId}): receive failed; reconnecting")]
        public static partial void ReceiveFailed(ILogger logger, int gameId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT feed (game {GameId}): a frame did not parse; ignored")]
        public static partial void BadFrame(ILogger logger, int gameId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT feed (game {GameId}): a message exceeded the size cap; reconnecting")]
        public static partial void MessageTooBig(ILogger logger, int gameId);
    }
}
