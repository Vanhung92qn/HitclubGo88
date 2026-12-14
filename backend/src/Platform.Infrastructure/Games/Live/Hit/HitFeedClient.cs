using System.Net.WebSockets;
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
/// <para>
/// A round's betting window is never left open-ended (docs/cong/THIET-KE-LIVE-DOI-B.md §3 item 5, §4 L2c): every round written has
/// its close, from what the frame says is left of betting — or now, when it says betting is over — and its window in seconds, as
/// <c>game.live_round.time_bet</c> holds it. A connection that cannot be set up in <see cref="HandshakeDeadline"/> is given up; a
/// game its upstream says is under maintenance (<c>errC</c> 10005) yields no round, and the wait for one grows connection by
/// connection while it lasts. Connections the upstream ends within <see cref="ShortLivedLimit"/>, <see cref="DeadSeedStreak"/> in a
/// row, say the seed's token is dead (prod, 2026-12-14: the upstream took the socket, told its history and dropped it a few seconds
/// later, ~960 times an hour per game, until a fresh token was seeded): said once, retried every <see cref="DeadSeedBackoff"/> or at
/// once on a fresh seed, and readable (<see cref="SeedDeadSince"/>).
/// </para>
/// <para>
/// The live monitor alone may hand it a <see cref="HitFrameRecorder"/> (its flag <c>--hit-frames-dir</c>, off by default): the round
/// frames around jackpot rounds then also go, masked, to a file. Nothing else here depends on it.
/// </para>
/// </summary>
public sealed partial class HitFeedClient(
    ILiveRoundStore rounds, SunwinProxy proxy, TimeProvider time, ILogger<HitFeedClient> logger, HitFrameRecorder? recorder = null)
{
    private const int DataOpcode = 5;       // [5, {body}]
    private const int ZonePluginOpcode = 6; // ["6", zone, plugin, {cmd}]
    private const int KeepAliveOpcode = 7;  // ["7", zone, "1", seq]
    private const int AuthAckOpcode = 1;    // [1, true, 0, uid, zone, null] — the auth acknowledgement

    /// <summary>
    /// The error code the gateway puts on a game's frames while the game is under maintenance: the client's lobby reads it on the
    /// subscribe, open, result and update frames of both games (H:\clients\hitclub, T589/LobbyViewController.ts:1647-1660), and the
    /// game itself shows "đang bảo trì" on it (G:T099/TXLiveController.ts, checkAndShowMaintenance).
    /// </summary>
    internal const int MaintenanceErrorCode = 10005;

    /// <summary>The longest a description of the upstream's close is logged at.</summary>
    private const int MostCloseDescription = 120;

    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan BackoffBase = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan BackoffMax = TimeSpan.FromSeconds(30);
    private const int MostMessageBytes = 1 << 20;
    private static readonly TimeSpan MostConnectionAge = TimeSpan.FromMinutes(18);
    private static readonly TimeSpan SeedWaitDelay = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan DataSilenceLimit = TimeSpan.FromSeconds(50);

    /// <summary>
    /// How long the socket's opening and the auth frame's sending may take together. Without it a connect that hangs (a proxy
    /// that accepts and never answers, a TLS handshake that stalls) holds the game forever with nothing logged — before any of the
    /// watchdogs below has started (prod, 2026-12-14: Xóc Đĩa Live silent for 39 hours on two operators at once).
    /// </summary>
    internal static readonly TimeSpan HandshakeDeadline = TimeSpan.FromSeconds(30);

    // A separate, round-level silence limit: the gateway can keep the socket alive with keepalive/state frames (which reset
    // lastFrame) yet stop delivering ROUNDS (a round opens and never settles). Round frames (open/result) land ~every 10-60 s,
    // so 120 s with none means the game has silently stalled → reconnect. (Seen on HIT Xóc Đĩa: stuck "open", never settling.)
    internal static readonly TimeSpan RoundSilenceLimit = TimeSpan.FromSeconds(120);

    /// <summary>The longest the round-level limit grows to while the upstream says the game is under maintenance.</summary>
    internal static readonly TimeSpan MostRoundSilenceLimit = TimeSpan.FromMinutes(15);

    /// <summary>A connection the upstream ends sooner than this after it was set up is short-lived: a sign of a dead token.</summary>
    internal static readonly TimeSpan ShortLivedLimit = TimeSpan.FromSeconds(10);

    /// <summary>How many short-lived connections in a row say the seed's token is dead.</summary>
    internal const int DeadSeedStreak = 3;

    /// <summary>How long the feed waits between tries while the seed's token is dead — less if a fresh seed comes.</summary>
    internal static readonly TimeSpan DeadSeedBackoff = TimeSpan.FromSeconds(60);

    // Each game's memory across its connections, by game id: written by the game's own loop, read by SeedDeadSince.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, HitFeedMemory> _memories = new();

    /// <summary>
    /// Since when <paramref name="gameId"/>'s seed has looked dead (<see cref="DeadSeedStreak"/> short-lived connections in a row),
    /// or null while it does not — for a dashboard or an operator's check to read; nothing here acts on it beyond the feed's own wait.
    /// </summary>
    public DateTimeOffset? SeedDeadSince(int gameId) => _memories.TryGetValue(gameId, out var memory) ? memory.SeedDeadSince : null;

    /// <summary>Runs one HITCLUB game's feed until cancelled, reconnecting on a drop, a fresh seed, or the age cap.</summary>
    public async Task RunAsync(HitGame game, IFeedSeedSource seeds, CancellationToken cancellationToken)
    {
        var attempts = 0;
        var memory = _memories.GetOrAdd(game.GameId, _ => new HitFeedMemory());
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

            var ended = HitConnectionEnd.NotSetUp;
            try
            {
                ended = await ServeAsync(game, seed.Value, seeds, memory, cancellationToken).ConfigureAwait(false);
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

            if (ended != HitConnectionEnd.NotSetUp)
            {
                attempts = 0;
                var wasDead = memory.SeedDeadSince is not null;
                if (memory.Ended(ended == HitConnectionEnd.ShortLived, time.GetUtcNow()) is not null && !wasDead)
                {
                    Log.SeedLooksDead(logger, game.GameId, DeadSeedStreak, (int)ShortLivedLimit.TotalSeconds, (int)DeadSeedBackoff.TotalSeconds);
                }
                else if (wasDead && memory.SeedDeadSince is null)
                {
                    Log.SeedAlive(logger, game.GameId);
                }
            }

            if (memory.SeedDeadSince is not null)
            {
                // A dead token: try again rarely — at once when a fresh seed comes.
                if (!await WaitForFreshSeedAsync(game.GameId, seeds, seed.Value.Generation, DeadSeedBackoff, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                continue;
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

    /// <summary>Waits <paramref name="most"/>, or less: until the seed is not the one of <paramref name="generation"/>. False when cancelled.</summary>
    private async Task<bool> WaitForFreshSeedAsync(int gameId, IFeedSeedSource seeds, long generation, TimeSpan most, CancellationToken cancellationToken)
    {
        for (var waited = TimeSpan.Zero; waited < most; waited += SeedWaitDelay)
        {
            if (!await DelayAsync(SeedWaitDelay, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            if (seeds.Current(gameId) is { } current && current.Generation != generation)
            {
                return true;
            }
        }

        return true;
    }

    /// <summary>Serves one connection to its end, and says how it ended.</summary>
    private async Task<HitConnectionEnd> ServeAsync(HitGame game, FeedSeed seed, IFeedSeedSource seeds, HitFeedMemory memory, CancellationToken cancellationToken)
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

        var sendLock = new SemaphoreSlim(1, 1);
        using (var deadline = new CancellationTokenSource(HandshakeDeadline, time))
        using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token))
        {
            try
            {
                await socket.ConnectAsync(new Uri(seed.WsUrl), handshake.Token).ConfigureAwait(false);
                Log.Connected(logger, memory.SeedDeadSince is null ? LogLevel.Information : LogLevel.Debug, game.GameId);

                // Replay the captured auth frame (zone MiniGame2 + the account's access token), then subscribe only after the auth
                // acknowledgement arrives — the same wait that keeps Sunwin from racing its subscribe ahead of the auth on a
                // higher-latency path (the first frame back is the [1,true,...] ack).
                await SendTextAsync(socket, sendLock, seed.AuthFrame, handshake.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                Log.HandshakeTimedOut(logger, game.GameId, (int)HandshakeDeadline.TotalSeconds);
                return HitConnectionEnd.NotSetUp;
            }
        }

        Log.AuthSent(logger, game.GameId, seed.AuthFrame.Length);

        using var connection = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // While the seed looks dead, a connection's own lines are said at Debug: the one Warning of the streak says it all.
        var state = new HitConnection(time.GetUtcNow(), memory.RoundSilenceLimit, memory.SeedDeadSince is null ? LogLevel.Information : LogLevel.Debug)
        {
            Secrets = recorder is null ? null : new HitFrameSecrets(HitFrameSecrets.TokenOf(seed.AuthFrame), null),
        };
        var keepAlive = KeepAliveLoopAsync(socket, sendLock, game.Zone, connection.Token);
        var reseeder = ReconnectWhenStaleAsync(game.GameId, seeds, seed.Generation, connection, cancellationToken);
        var watchdog = DataWatchdogAsync(game.GameId, state, memory, connection);
        try
        {
            await ReceiveLoopAsync(socket, sendLock, game, state, memory, connection.Token).ConfigureAwait(false);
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

            memory.After(state.RoundsFlowed, state.MaintenanceTold);
        }

        return state.EndedByUpstreamAt is { } endedAt && endedAt - state.OpenedAt < ShortLivedLimit ? HitConnectionEnd.ShortLived : HitConnectionEnd.Lived;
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

    private async Task DataWatchdogAsync(int gameId, HitConnection state, HitFeedMemory memory, CancellationTokenSource connection)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10), time);
        while (await timer.WaitForNextTickAsync(connection.Token).ConfigureAwait(false))
        {
            var now = time.GetUtcNow();
            if (now - state.OpenedAt >= ShortLivedLimit && memory.Alive())
            {
                // A connection past the short-lived limit: the seed lives — said now, not when this connection ends.
                Log.SeedAlive(logger, gameId);
            }

            if (now - state.LastFrame >= DataSilenceLimit)
            {
                Log.DataSilence(logger, gameId);
                await connection.CancelAsync().ConfigureAwait(false);
                return;
            }

            if (now - state.LastRound >= state.RoundSilenceLimit)
            {
                if (state.UnderMaintenance)
                {
                    Log.MaintenanceSilence(logger, gameId, (int)state.RoundSilenceLimit.TotalSeconds);
                }
                else
                {
                    Log.DataSilence(logger, gameId);
                }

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

    private async Task ReceiveLoopAsync(ClientWebSocket socket, SemaphoreSlim sendLock, HitGame game, HitConnection state, HitFeedMemory memory, CancellationToken cancellationToken)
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
                var failedAt = time.GetUtcNow();
                state.EndedByUpstreamAt = failedAt;
                var age = state.AgeSeconds(failedAt);
                var level = state.EndLevel(LogLevel.Warning);
                Log.ReceiveFailed(logger, level, game.GameId, age, state.Frames, ex);
                return;
            }

            state.Heard(time.GetUtcNow());

            if (received.MessageType == WebSocketMessageType.Close)
            {
                var closedAt = time.GetUtcNow();
                state.EndedByUpstreamAt = closedAt;
                var status = (int?)received.CloseStatus ?? 0;
                var description = Shortened(received.CloseStatusDescription);
                var age = state.AgeSeconds(closedAt);
                var level = state.EndLevel(LogLevel.Information);
                Log.UpstreamClosed(logger, level, game.GameId, status, description, age, state.Frames);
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
                state.Frames++;
                subscribed = await HandleAsync(socket, sendLock, game, subscribed, state, memory, message.GetBuffer().AsMemory(0, (int)message.Length), cancellationToken).ConfigureAwait(false);
            }

            message.SetLength(0);
        }
    }

    /// <summary>Parses one envelope. Returns the (possibly now-true) subscribed flag: the subscribe is sent once, the instant
    /// the auth acknowledgement (opcode 1) arrives, exactly as the real client does.</summary>
    private async Task<bool> HandleAsync(ClientWebSocket socket, SemaphoreSlim sendLock, HitGame game, bool subscribed, HitConnection state, HitFeedMemory memory, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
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
                if (state.Secrets is { } secrets)
                {
                    // The ack's uid is the feed account's id: the recorder masks it too.
                    state.Secrets = secrets with { AccountId = AccountIdOf(root) };
                }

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
        var gameFrame = cmd == game.InitialCmd || cmd == game.OpenCmd || cmd == game.ResultCmd || cmd == game.UpdateCmd;
        if (gameFrame && Int(inner, "errC") == MaintenanceErrorCode)
        {
            // Under maintenance: no round, and not a sign the rounds flow — the wait for one grows instead (HitFeedMemory).
            state.UnderMaintenance = true;
            if (!state.MaintenanceTold)
            {
                state.MaintenanceTold = true;
                Log.Maintenance(logger, game.GameId, cmd);
            }

            return subscribed;
        }

        if (recorder is not null && state.Secrets is { } frameSecrets && (cmd == game.OpenCmd || cmd == game.ResultCmd || cmd == game.JackpotCmd))
        {
            recorder.Heard(game, cmd, Long(inner, "sid"), Bool(inner, "iJp"), Encoding.UTF8.GetString(payload.Span), frameSecrets);
        }

        if (cmd == game.InitialCmd)
        {
            state.RoundFrame(time.GetUtcNow());
            await HandleInitialAsync(game, inner, memory, state.EndLevel(LogLevel.Information), cancellationToken).ConfigureAwait(false);
        }
        else if (cmd == game.OpenCmd)
        {
            state.RoundFrame(time.GetUtcNow()); // a real round frame (not a keepalive/state tick) → the game is progressing
            await HandleOpenAsync(game, inner, memory, cancellationToken).ConfigureAwait(false);
        }
        else if (cmd == game.ResultCmd)
        {
            state.RoundFrame(time.GetUtcNow());
            await HandleResultAsync(game, inner, cancellationToken).ConfigureAwait(false);
        }
        // 15007/14007 state ticks, 706 player lists and 15008/14008 chat are display-only; our own money is our own.

        return subscribed;
    }

    private async Task HandleOpenAsync(HitGame game, JsonElement body, HitFeedMemory memory, CancellationToken cancellationToken)
    {
        var sid = Long(body, "sid");
        if (sid is null)
        {
            return;
        }

        var now = time.GetUtcNow();
        var window = OpenWindow(body, now);
        await rounds.OpenAsync(game.GameId, sid.Value, now, memory.Opened(sid.Value, window.CloseAt), window.TimeBet, Bool(body, "iJp"), String(body, "dlN"), cancellationToken).ConfigureAwait(false);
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

    private async Task HandleInitialAsync(HitGame game, JsonElement body, HitFeedMemory memory, LogLevel backfillLevel, CancellationToken cancellationToken)
    {
        // Open the current round the initial state describes (sid + dealer), then backfill its history (htr: past results).
        var sid = Long(body, "sid");
        if (sid is not null)
        {
            var now = time.GetUtcNow();
            var window = StateWindow(body, now);
            await rounds.OpenAsync(game.GameId, sid.Value, now, memory.Seen(sid.Value, window.CloseAt), window.TimeBet, false, String(body, "dlN"), cancellationToken).ConfigureAwait(false);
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

        Log.HistoryBackfilled(logger, backfillLevel, game.GameId, backfilled);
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

    /// <summary>
    /// The window a round-opening frame (15005 / 14005) gives: its close is now plus what is left of betting (<c>rmTSed</c>, ms) —
    /// or the whole window (<c>tFB</c>, ms) when that is not said (G:T099/TXLiveController.ts:973-976; G:T774/XDLiveController.ts:727-728);
    /// a frame that says neither closes betting now. Its window in seconds is <c>tFB</c> / 1000 (the column's unit, V352).
    /// </summary>
    internal static HitBetWindow OpenWindow(JsonElement body, DateTimeOffset now) =>
        new((Positive(body, "rmTSed") ?? Positive(body, "tFB")) is { } left ? now.AddMilliseconds(left) : now, WindowSeconds(body));

    /// <summary>
    /// The window a state frame (15000 / 14000, the answer to the subscribe — again on every reconnect) gives: betting is open only
    /// while the game state is 2 and time is left (<c>gS == 2 &amp;&amp; rmT &gt; 0</c>, G:T774/XDLiveController.ts:678-681; the Tài Xỉu
    /// page likewise counts betting down only in state 2), and closes at now plus <c>rmT</c> (ms); in any other state it is over now.
    /// </summary>
    internal static HitBetWindow StateWindow(JsonElement body, DateTimeOffset now) =>
        new(Int(body, "gS") == 2 && Positive(body, "rmT") is { } left ? now.AddMilliseconds(left) : now, WindowSeconds(body));

    private static int? WindowSeconds(JsonElement body) => Positive(body, "tFB") is { } ms ? ms / 1000 : null;

    private static int? Positive(JsonElement body, string name) => Int(body, name) is > 0 and var value ? value : null;

    private static string Shortened(string? text) =>
        string.IsNullOrEmpty(text) ? "" : text.Length <= MostCloseDescription ? text : text[..MostCloseDescription];

    internal static long? Long(JsonElement body, string name) =>
        body.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var v) ? v : null;

    internal static int? Int(JsonElement body, string name) =>
        body.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var v) ? v : null;

    internal static string? String(JsonElement body, string name) =>
        body.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    internal static bool Bool(JsonElement body, string name) =>
        body.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.True;

    /// <summary>The uid of the auth acknowledgement <c>[1, true, 0, uid, zone, null]</c>, a string or a number, or null.</summary>
    private static string? AccountIdOf(JsonElement ack) =>
        ack.GetArrayLength() < 4 ? null
        : ack[3].ValueKind == JsonValueKind.String ? ack[3].GetString()
        : ack[3].ValueKind == JsonValueKind.Number ? ack[3].GetRawText()
        : null;

    /// <summary>One connection's own state: when it last heard a frame and a round frame, how many frames, whether maintenance was said.</summary>
    private sealed class HitConnection(DateTimeOffset openedAt, TimeSpan roundSilenceLimit, LogLevel endLevel)
    {
        private long _lastFrameTicks = openedAt.UtcTicks;
        private long _lastRoundTicks = openedAt.UtcTicks;

        public TimeSpan RoundSilenceLimit { get; } = roundSilenceLimit;

        public DateTimeOffset OpenedAt { get; } = openedAt;

        /// <summary>When the upstream ended the connection (its close, or a drop the receive saw), if it did.</summary>
        public DateTimeOffset? EndedByUpstreamAt { get; set; }

        /// <summary>The level of this connection's own lines: <paramref name="usual"/>, or Debug while the seed looks dead.</summary>
        public LogLevel EndLevel(LogLevel usual) => endLevel == LogLevel.Debug ? LogLevel.Debug : usual;

        public DateTimeOffset LastFrame => new(Volatile.Read(ref _lastFrameTicks), TimeSpan.Zero);

        public DateTimeOffset LastRound => new(Volatile.Read(ref _lastRoundTicks), TimeSpan.Zero);

        /// <summary>Whole frames received (the receive loop's own count).</summary>
        public int Frames { get; set; }

        public bool RoundsFlowed { get; private set; }

        /// <summary>Whether this connection has said (once) that the upstream put the game under maintenance.</summary>
        public bool MaintenanceTold { get; set; }

        /// <summary>Whether the game's last frame on this connection said maintenance, not a round.</summary>
        public bool UnderMaintenance
        {
            get => Volatile.Read(ref _underMaintenance);
            set => Volatile.Write(ref _underMaintenance, value);
        }

        private bool _underMaintenance;

        public void Heard(DateTimeOffset at) => Volatile.Write(ref _lastFrameTicks, at.UtcTicks);

        public void RoundFrame(DateTimeOffset at)
        {
            RoundsFlowed = true;
            UnderMaintenance = false;
            Volatile.Write(ref _lastRoundTicks, at.UtcTicks);
        }

        public int AgeSeconds(DateTimeOffset now) => (int)Math.Max(0, (now - OpenedAt).TotalSeconds);

        /// <summary>What the frame recorder masks on this connection (null when there is no recorder).</summary>
        public HitFrameSecrets? Secrets { get; set; }
    }

    private static partial class Log
    {
        [LoggerMessage(Message = "HIT feed (game {GameId}): connected")]
        public static partial void Connected(ILogger logger, LogLevel level, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT feed (game {GameId}): the seed's token looks dead ({Streak} connections in a row ended by the upstream within {Seconds} s); retrying every {BackoffSeconds} s or on a fresh seed")]
        public static partial void SeedLooksDead(ILogger logger, int gameId, int streak, int seconds, int backoffSeconds);

        [LoggerMessage(Level = LogLevel.Information, Message = "HIT feed (game {GameId}): a connection lived past the short-lived limit again; the seed is alive")]
        public static partial void SeedAlive(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT feed (game {GameId}): the connection was not set up within {Seconds} s (connect and auth); reconnecting with backoff")]
        public static partial void HandshakeTimedOut(ILogger logger, int gameId, int seconds);

        [LoggerMessage(Level = LogLevel.Information, Message = "HIT feed (game {GameId}): reconnecting on {Reason} with the current seed")]
        public static partial void Reseeding(ILogger logger, int gameId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT feed (game {GameId}): no data for the silence limit (a half-open socket); reconnecting")]
        public static partial void DataSilence(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT feed (game {GameId}): the upstream says the game is under maintenance (errC 10005 on cmd {Cmd}); its frames are no round")]
        public static partial void Maintenance(ILogger logger, int gameId, int cmd);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT feed (game {GameId}): still under maintenance, no round for {Seconds} s; reconnecting, the next wait longer")]
        public static partial void MaintenanceSilence(ILogger logger, int gameId, int seconds);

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

        [LoggerMessage(Message = "HIT feed (game {GameId}): backfilled {Count} historical result(s)")]
        public static partial void HistoryBackfilled(ILogger logger, LogLevel level, int gameId, int count);

        [LoggerMessage(Level = LogLevel.Error, Message = "HIT feed (game {GameId}): round {SessionId} already {Stored} but upstream now says {Incoming}; kept the first")]
        public static partial void ResultContradicted(ILogger logger, int gameId, long sessionId, string stored, string incoming);

        [LoggerMessage(Message = "HIT feed (game {GameId}): upstream closed the socket (status {Status}, '{Description}') after {AgeSeconds} s and {Frames} frame(s); reconnecting")]
        public static partial void UpstreamClosed(ILogger logger, LogLevel level, int gameId, int status, string description, int ageSeconds, int frames);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT feed (game {GameId}): connection failed; reconnecting with backoff")]
        public static partial void ConnectionFailed(ILogger logger, int gameId, Exception exception);

        [LoggerMessage(Message = "HIT feed (game {GameId}): receive failed after {AgeSeconds} s and {Frames} frame(s); reconnecting")]
        public static partial void ReceiveFailed(ILogger logger, LogLevel level, int gameId, int ageSeconds, int frames, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT feed (game {GameId}): a frame did not parse; ignored")]
        public static partial void BadFrame(ILogger logger, int gameId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "HIT feed (game {GameId}): a message exceeded the size cap; reconnecting")]
        public static partial void MessageTooBig(ILogger logger, int gameId);
    }
}

/// <summary>A round's betting close and its window in seconds (<c>game.live_round.time_bet</c>), as one frame gives them.</summary>
internal readonly record struct HitBetWindow(DateTimeOffset CloseAt, int? TimeBet);

/// <summary>How one HITCLUB connection ended.</summary>
internal enum HitConnectionEnd
{
    /// <summary>Not set up: the socket did not open, or the auth was not sent, in the handshake deadline.</summary>
    NotSetUp,

    /// <summary>Ended by the upstream within <see cref="HitFeedClient.ShortLivedLimit"/> of being set up.</summary>
    ShortLived,

    /// <summary>Any other end: it lived, or the feed itself ended it (a fresh seed, the age cap, a watchdog).</summary>
    Lived,
}

/// <summary>
/// What one HITCLUB game's feed carries from one connection to the next, in this process: the close it last wrote for the round
/// it last saw, so a state frame told again on a reconnect never moves a round's close later; and how many connections in a row
/// ended under maintenance with no round, which doubles the next one's wait for a round (from <see cref="HitFeedClient.RoundSilenceLimit"/>,
/// at most <see cref="HitFeedClient.MostRoundSilenceLimit"/>) — a game paused upstream for hours costs a few reconnects, not one every
/// two minutes. Used by one game's loop only.
/// </summary>
internal sealed class HitFeedMemory
{
    private long? _session;
    private DateTimeOffset _closeAt;
    private int _shortLived;
    private long _seedDeadSinceTicks;

    /// <summary>Since when the seed has looked dead (<see cref="HitFeedClient.DeadSeedStreak"/> short-lived connections in a row), or null.</summary>
    public DateTimeOffset? SeedDeadSince => Volatile.Read(ref _seedDeadSinceTicks) is var ticks and not 0 ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;

    /// <summary>A connection lived past the short-lived limit: the streak and the mark end. True when the seed had looked dead.</summary>
    public bool Alive()
    {
        _shortLived = 0;
        return Interlocked.Exchange(ref _seedDeadSinceTicks, 0) != 0;
    }

    /// <summary>
    /// Counts a set-up connection's end: a short-lived one adds to the streak, and the streak's <see cref="HitFeedClient.DeadSeedStreak"/>-th
    /// marks the seed dead from <paramref name="now"/>; any other ends the streak and the mark. Returns since when the seed looks dead.
    /// </summary>
    public DateTimeOffset? Ended(bool shortLived, DateTimeOffset now)
    {
        _shortLived = shortLived ? Math.Min(_shortLived + 1, 1_000) : 0;
        if (_shortLived == 0)
        {
            Volatile.Write(ref _seedDeadSinceTicks, 0);
        }
        else if (_shortLived >= HitFeedClient.DeadSeedStreak && SeedDeadSince is null)
        {
            Volatile.Write(ref _seedDeadSinceTicks, now.UtcTicks);
        }

        return SeedDeadSince;
    }

    /// <summary>The connections in a row that ended under maintenance with no round flowing on them.</summary>
    public int MaintenanceStreak { get; private set; }

    /// <summary>How long the next connection waits for a round frame.</summary>
    public TimeSpan RoundSilenceLimit => TimeSpan.FromTicks(Math.Min(
        HitFeedClient.RoundSilenceLimit.Ticks << Math.Min(MaintenanceStreak, 8), HitFeedClient.MostRoundSilenceLimit.Ticks));

    /// <summary>A round-opening frame's close for <paramref name="session"/>: the frame's own (it opens the round).</summary>
    public DateTimeOffset Opened(long session, DateTimeOffset closeAt)
    {
        _session = session;
        _closeAt = closeAt;
        return closeAt;
    }

    /// <summary>A state frame's close for <paramref name="session"/>: never later than the close already written for it.</summary>
    public DateTimeOffset Seen(long session, DateTimeOffset closeAt)
    {
        if (_session == session && _closeAt < closeAt)
        {
            return _closeAt;
        }

        _session = session;
        _closeAt = closeAt;
        return closeAt;
    }

    /// <summary>What a connection that has ended leaves the next: a round that flowed ends the streak; maintenance with none adds one.</summary>
    public void After(bool roundsFlowed, bool underMaintenance) =>
        MaintenanceStreak = roundsFlowed ? 0 : underMaintenance ? Math.Min(MaintenanceStreak + 1, 16) : MaintenanceStreak;
}
