using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Games.Live.C5;

/// <summary>
/// One C5/StreamingTP game WebSocket (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3, captured from the real client). The token on the
/// URL is the auth — no replayed frame, no subscribe, no keep-alive (the server streams on its own). It reads the flat-JSON
/// messages and writes the round mirror: code 100 (initial state + history) backfills, code 101 (round update) opens a round,
/// code 104 (player win result) settles it. A silent socket (no message for a while), a muted one (messages, but none of the
/// game for longer — docs/THIET-KE-LIVE.md §4.7) or the max age trips a reconnect.
/// </summary>
public sealed partial class C5FeedClient(ILiveRoundStore rounds, SunwinProxy proxy, LiveConfigResolver resolver, TimeProvider time, ILogger<C5FeedClient> logger)
{
    private const int MostMessageBytes = 1 << 20;
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(20); // 101 streams every ~1s while betting.
    private static readonly TimeSpan MostConnectionAge = TimeSpan.FromMinutes(15); // reconnect on a fresh agent token in time.

    // A socket can stay open and keep getting messages (102, 103, 106, 114) with none of the game (prod, 2026-11-12: the live
    // monitor's 327 socket, 0 game frames for 4+ minutes after a reconnect, no error). A connection that hears no frame the
    // round mirror is built from (100, 101, 104) for its GameSilence limit is given up, and the provider reconnects on a fresh
    // agent token. Each table's GameSilence, as this process's connections to it have left it:
    private readonly ConcurrentDictionary<int, GameSilence> _silences = new();

    /// <summary>
    /// Connects with the agent token, streams until the socket drops, the stream goes silent, the table's game goes silent on
    /// it (<see cref="GameSilence"/>), or cancellation.
    /// </summary>
    public async Task ServeAsync(C5GameOptions game, string agentToken, CancellationToken cancellationToken)
    {
        var silence = _silences.GetValueOrDefault(game.GameId);
        using var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.Zero;
        // The page that opens this socket is the web client, so send its origin (the current web domain) — harmless if
        // unchecked, correct if it is.
        socket.Options.SetRequestHeader("Origin", resolver.Current.WebOrigin);
        if (proxy.Proxy is not null)
        {
            socket.Options.Proxy = proxy.Proxy; // out through the clean VN proxy (C5 is region-locked like Sunwin).
        }

        await socket.ConnectAsync(new Uri(game.GameUrl(agentToken)), cancellationToken).ConfigureAwait(false);
        Log.Connected(logger, game.Name, game.GameId);

        // The real client asks for bet history on open; it also nudges the server to stream. We ignore the 106 answer.
        var ask = JsonSerializer.Serialize(new { code = 211, tableId = game.TableId, gameId = game.ServerGameId });
        await socket.SendAsync(Encoding.UTF8.GetBytes(ask), WebSocketMessageType.Text, true, cancellationToken).ConfigureAwait(false);

        using var connection = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var state = new ConnectionState();
        var watch = WatchSilenceAsync(game, state, silence.Limit, connection, cancellationToken);
        try
        {
            await ReceiveLoopAsync(socket, game, state, connection.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The silence watcher tripped a reconnect; return so the provider reconnects with a fresh token.
        }
        finally
        {
            await connection.CancelAsync().ConfigureAwait(false);
            try
            {
                await watch.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when the connection ends.
            }

            _silences[game.GameId] = silence.After(state.RoundsFlowed, state.Muted);
        }
    }

    private async Task WatchSilenceAsync(C5GameOptions game, ConnectionState state, TimeSpan gameSilenceLimit, CancellationTokenSource connection, CancellationToken cancellationToken)
    {
        var connectedAt = time.GetUtcNow();
        state.LastMessageAt = connectedAt;
        state.LastGameFrameAt = connectedAt;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5), time);
        while (await timer.WaitForNextTickAsync(connection.Token).ConfigureAwait(false))
        {
            var now = time.GetUtcNow();
            if (now - state.LastMessageAt >= SilenceLimit || now - connectedAt >= MostConnectionAge)
            {
                Log.Silent(logger, game.Name, game.GameId);
                await connection.CancelAsync().ConfigureAwait(false);
                return;
            }

            if (now - state.LastGameFrameAt >= gameSilenceLimit)
            {
                state.Muted = true;
                Log.GameSilent(logger, game.Name, game.GameId, (int)(now - state.LastGameFrameAt).TotalSeconds);
                await connection.CancelAsync().ConfigureAwait(false);
                return;
            }
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket socket, C5GameOptions game, ConnectionState state, CancellationToken cancellationToken)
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
                Log.ReceiveFailed(logger, game.Name, game.GameId, ex);
                return;
            }

            if (received.MessageType == WebSocketMessageType.Close)
            {
                Log.UpstreamClosed(logger, game.Name, game.GameId);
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
                state.LastMessageAt = time.GetUtcNow();
                await HandleAsync(game, state, message.GetBuffer().AsMemory(0, (int)message.Length), cancellationToken).ConfigureAwait(false);
            }

            message.SetLength(0);
        }
    }

    private async Task HandleAsync(C5GameOptions game, ConnectionState state, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        int code;
        JsonElement body;
        try
        {
            using var document = JsonDocument.Parse(payload);
            body = document.RootElement.Clone();
            if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("code", out var codeElement) || !codeElement.TryGetInt32(out code))
            {
                return;
            }
        }
        catch (JsonException)
        {
            return;
        }

        if (code is 100 or 101 or 104)
        {
            // For the game-silence watch: the rounds still reach this socket. The initial state comes on every connection; only
            // a round's own frames say the rounds FLOW (GameSilence).
            state.LastGameFrameAt = time.GetUtcNow();
            state.RoundsFlowed |= code is not 100;
        }

        switch (code)
        {
            case 100: // INITIAL: backfill the history it carries.
                await BackfillAsync(game, state, body, cancellationToken).ConfigureAwait(false);
                break;
            case 101: // ROUND_UPDATE: open the round the first time we see it betting.
                await OpenAsync(game, state, body, cancellationToken).ConfigureAwait(false);
                break;
            case 104: // PLAYER_WIN_RESULT: settle.
                await SettleAsync(game, state, body, cancellationToken).ConfigureAwait(false);
                break;
            default:
                break; // 106 bet-history, 114 tip-ranking, 102 balance, 103 bet-accepted — display-only; our money is ours.
        }
    }

    private async Task OpenAsync(C5GameOptions game, ConnectionState state, JsonElement body, CancellationToken cancellationToken)
    {
        // Every round update teaches the tracker the round's wire id and the newest round's state; the round is recorded open the
        // first time this connection sees it betting.
        var roundNumber = Long(body, "roundNumber");
        var roundKey = String(body, "roundId");
        if (!state.Rounds.OnRoundUpdate(roundNumber, roundKey, String(body, "state")))
        {
            return;
        }

        var timer = Int(body, "timer");
        var now = time.GetUtcNow();
        var betClose = timer is > 0 ? now.AddSeconds(timer.Value) : (DateTimeOffset?)null;
        await rounds.OpenWithKeyAsync(game.GameId, roundNumber!.Value, roundKey, now, betClose, timer, isJackpot: false, String(body, "dealerName"), cancellationToken).ConfigureAwait(false);
        Log.RoundOpened(logger, game.Name, game.GameId, roundNumber.Value);
    }

    private async Task SettleAsync(C5GameOptions game, ConnectionState state, JsonElement body, CancellationToken cancellationToken)
    {
        // code 104 carries the round's wire id (roundId), not its number: place the result by that id, never on "the round that
        // was betting last" — a late 104 would land on the NEXT round (docs/THIET-KE-LIVE.md §4.3).
        var raw = String(body, "result");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var roundKey = String(body, "roundId");
        var roundNumber = state.Rounds.RoundOfResult(Long(body, "roundNumber"), roundKey);
        if (roundNumber is null)
        {
            Log.ResultUnplaced(logger, game.Name, game.GameId, roundKey ?? "");
            return;
        }

        _ = await SettleRoundAsync(game, roundNumber.Value, raw, cancellationToken).ConfigureAwait(false);
    }

    private async Task BackfillAsync(C5GameOptions game, ConnectionState state, JsonElement body, CancellationToken cancellationToken)
    {
        if (!body.TryGetProperty("history", out var history) || history.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var backfilled = 0;
        foreach (var entry in history.EnumerateArray())
        {
            var roundNumber = Long(entry, "roundNumber");
            var raw = String(entry, "result");
            state.Rounds.Learn(String(entry, "roundId"), roundNumber);
            if (roundNumber is null or <= 0 || string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            if (await SettleRoundAsync(game, roundNumber.Value, raw, cancellationToken).ConfigureAwait(false))
            {
                backfilled++;
            }
        }

        if (backfilled > 0)
        {
            Log.HistoryBackfilled(logger, game.Name, game.GameId, backfilled);
        }
    }

    /// <summary>
    /// Records a round's result from either path (104 or the 100 history), in the table's ONE form (<see cref="C5Results"/>):
    /// the upstream's string, the same whichever path brought it — Bầu Cua "chicken-crab-gourd", Sicbo/Tài Xỉu "1,3,4", Rồng
    /// Hổ its winning gate alone —, with what the upstream sent verbatim in the <c>result</c> column (Rồng Hổ's history: the
    /// two cards too). A result the table cannot have is not stored. False when nothing was stored.
    /// </summary>
    private async Task<bool> SettleRoundAsync(C5GameOptions game, long roundNumber, string raw, CancellationToken cancellationToken)
    {
        var canonical = C5Results.Canonical(game.GameId, raw);
        if (canonical is null)
        {
            Log.ResultUnreadable(logger, game.Name, game.GameId, roundNumber, raw);
            return false;
        }

        var resultJson = JsonSerializer.Serialize(new { result = raw });
        var outcome = await rounds.SettleAsync(
            game.GameId, roundNumber, canonical, resultJson,
            betTypeResult: null, jackpotRaw: null, isJackpot: false, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);

        if (outcome.Result == LiveSettleResult.Settled)
        {
            Log.RoundSettled(logger, game.Name, game.GameId, roundNumber, canonical);
        }
        else if (outcome.Result == LiveSettleResult.AlreadyDifferentResult)
        {
            Log.ResultContradicted(logger, game.Name, game.GameId, roundNumber, outcome.StoredResultRaw ?? "", canonical);
        }

        return true;
    }

    private static long? Long(JsonElement body, string name) =>
        body.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var v) ? v : null;

    private static int? Int(JsonElement body, string name) =>
        body.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var v) ? v : null;

    private static string? String(JsonElement body, string name) =>
        body.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    private sealed class ConnectionState
    {
        public C5RoundTracker Rounds { get; } = new();
        public DateTimeOffset LastMessageAt;
        public DateTimeOffset LastGameFrameAt;
        public bool RoundsFlowed;
        public bool Muted;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "C5 feed {Provider} (game {GameId}): connected")]
        public static partial void Connected(ILogger logger, string provider, int gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "C5 feed {Provider} (game {GameId}): round {Round} open for betting")]
        public static partial void RoundOpened(ILogger logger, string provider, int gameId, long round);

        [LoggerMessage(Level = LogLevel.Information, Message = "C5 feed {Provider} (game {GameId}): round {Round} settled, result {Raw}")]
        public static partial void RoundSettled(ILogger logger, string provider, int gameId, long round, string raw);

        [LoggerMessage(Level = LogLevel.Information, Message = "C5 feed {Provider} (game {GameId}): backfilled {Count} historical result(s)")]
        public static partial void HistoryBackfilled(ILogger logger, string provider, int gameId, int count);

        [LoggerMessage(Level = LogLevel.Error, Message = "C5 feed {Provider} (game {GameId}): round {Round} already {Stored} but upstream now {Incoming} — kept the first")]
        public static partial void ResultContradicted(ILogger logger, string provider, int gameId, long round, string stored, string incoming);

        [LoggerMessage(Level = LogLevel.Warning, Message = "C5 feed {Provider} (game {GameId}): a result for round id '{RoundKey}' could not be placed on its round; left for the next connection's history")]
        public static partial void ResultUnplaced(ILogger logger, string provider, int gameId, string roundKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "C5 feed {Provider} (game {GameId}): round {Round} result '{Raw}' is not one this table can have; not stored")]
        public static partial void ResultUnreadable(ILogger logger, string provider, int gameId, long round, string raw);

        [LoggerMessage(Level = LogLevel.Information, Message = "C5 feed {Provider} (game {GameId}): upstream closed; reconnecting")]
        public static partial void UpstreamClosed(ILogger logger, string provider, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "C5 feed {Provider} (game {GameId}): stream silent; reconnecting")]
        public static partial void Silent(ILogger logger, string provider, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "C5 feed {Provider} (game {GameId}): no game frame for {Seconds} s on an open socket (muted?); reconnecting on a fresh token")]
        public static partial void GameSilent(ILogger logger, string provider, int gameId, int seconds);

        [LoggerMessage(Level = LogLevel.Warning, Message = "C5 feed {Provider} (game {GameId}): receive failed; reconnecting")]
        public static partial void ReceiveFailed(ILogger logger, string provider, int gameId, Exception exception);
    }
}
