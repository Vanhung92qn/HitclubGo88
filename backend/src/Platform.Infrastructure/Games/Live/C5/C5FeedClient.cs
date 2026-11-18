using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Platform.Core.Live;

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
                if (!state.Replaced)
                {
                    Log.ReceiveFailed(logger, game.Name, game.GameId, ex);
                }

                return;
            }

            if (received.MessageType == WebSocketMessageType.Close)
            {
                if (!state.Replaced)
                {
                    Log.UpstreamClosed(logger, game.Name, game.GameId);
                }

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
            case 415: // TOKEN_CONFLICT: the account's session was replaced (a relogin); 199 "Good bye" and a 1006 close follow.
                if (!state.Replaced)
                {
                    state.Replaced = true;
                    Log.TokenConflict(logger, game.Name, game.GameId);
                }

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
        if (state.Rounds.OnRoundUpdate(roundNumber, roundKey, String(body, "state")))
        {
            var timer = Int(body, "timer");
            var now = time.GetUtcNow();
            var betClose = timer is > 0 ? now.AddSeconds(timer.Value) : (DateTimeOffset?)null;
            await rounds.OpenWithKeyAsync(game.GameId, roundNumber!.Value, roundKey, now, betClose, timer, isJackpot: false, String(body, "dealerName"), cancellationToken).ConfigureAwait(false);
            Log.RoundOpened(logger, game.Name, game.GameId, roundNumber.Value);
        }

        // A jackpot table's running meter(s) ride every 101 (from the first betting frame) and its slot the 'locked'…'starting' frames:
        // kept on the mirror while the round is open (phase 1), each written once (this connection tracks what it has sent for the round).
        if (game.Jackpot is { } shape && roundNumber is { } number)
        {
            await RecordJackpotAsync(game, state, shape, number, body, cancellationToken).ConfigureAwait(false);
        }

        // A lightning table's Dealer locks its round, then names its multipliers (live-core-11): the lock, the multipliers shown, and the
        // result beside its own multipliers ride the 101 frames past 'betting'.
        if (game.HasLightning && roundNumber is { } locked)
        {
            await FollowLightningAsync(game, state, locked, body, cancellationToken).ConfigureAwait(false);
        }

        // A table whose slot names its lightning (live-core-15, Xóc Đĩa JP 329): its lock and the slot's lightning ride the 101 frames past
        // 'betting'; its result stays the 104's.
        if (game.SlotLightning is { } slotLightning && roundNumber is { } slotted)
        {
            await FollowSlotLightningAsync(game, state, slotLightning, slotted, body, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Follows a table whose slot names its lightning past its betting (live-core-15). From the Dealer's lock on (<see cref="IsLocked"/>) the
    /// round is recorded locked once — no bet is taken from then on: the slot, hence its multiplier, shows from 'locked' —, with the lightning
    /// the lane's rule reads from the slot; null while none is read (the lock is kept all the same). The slot does not change to the result
    /// (capture of 16/11: 'locked', 'waiting', 'result', 104, 'starting', one slot): the lightning this connection read for the round is the
    /// one its 104 is recorded with.
    /// </summary>
    private async Task FollowSlotLightningAsync(
        C5GameOptions game, ConnectionState state, Func<string, string?> slotLightning, long roundNumber, JsonElement body, CancellationToken cancellationToken)
    {
        if (!IsLocked(body))
        {
            return;
        }

        var lightning = LightningOfSlot(game, state, slotLightning, roundNumber, ReadSlot(body, "jackpot"));
        if (lightning is not null)
        {
            state.SlotLightningRound = roundNumber;
            state.SlotLightning = lightning;
        }

        if (state.LockRound != roundNumber || (lightning is not null && !string.Equals(lightning, state.LockLightning, StringComparison.Ordinal)))
        {
            await rounds.RecordLockAsync(game.GameId, roundNumber, lightning, cancellationToken).ConfigureAwait(false);
            state.LockLightning = state.LockRound == roundNumber ? lightning ?? state.LockLightning : lightning;
            state.LockRound = roundNumber;
        }
    }

    /// <summary>
    /// The lightning the lane's rule reads from a round's <paramref name="slot"/> (live-core-15), in its one form. Null when there is no slot,
    /// when the rule cannot read it, or when what it gives is not a lightning in its one form (said once a round): never guessed at.
    /// </summary>
    private string? LightningOfSlot(C5GameOptions game, ConnectionState state, Func<string, string?> slotLightning, long roundNumber, string? slot)
    {
        if (slot is null)
        {
            return null;
        }

        if (slotLightning(slot) is { } lightning && LiveLightning.TryReadLightning(lightning, out _))
        {
            return lightning;
        }

        if (state.UnreadableRound != roundNumber)
        {
            state.UnreadableRound = roundNumber;
            Log.SlotLightningUnreadable(logger, game.Name, game.GameId, roundNumber, slot);
        }

        return null;
    }

    /// <summary>
    /// Follows a lightning table's round past its betting (live-core-11). The betting frames say nothing of the lock — Baccarat Long Bảo
    /// shows '{}' on every one —; from the Dealer's lock on (<see cref="IsLocked"/>) the round is recorded locked once, with the multipliers
    /// shown (written again when they change: they may come a frame late, '{}' first). A frame that carries the round's result (101
    /// 'result'/'starting') records it with ITS multipliers — the final ones, the only ones a result is recorded with; a 104 carries none
    /// and is not used. Multipliers that cannot be read are never guessed at: the history may bring them, or the round voids.
    /// </summary>
    private async Task FollowLightningAsync(C5GameOptions game, ConnectionState state, long roundNumber, JsonElement body, CancellationToken cancellationToken)
    {
        if (!IsLocked(body))
        {
            return;
        }

        string? lightning = null;
        if (body.TryGetProperty("multipliers", out var multipliers) && multipliers.ValueKind != JsonValueKind.Null)
        {
            lightning = ReadLightning(multipliers);
            if (lightning is null && state.UnreadableRound != roundNumber)
            {
                state.UnreadableRound = roundNumber;
                Log.LightningUnreadable(logger, game.Name, game.GameId, roundNumber, multipliers.GetRawText());
            }
        }

        if (state.LockRound != roundNumber || (lightning is not null && !string.Equals(lightning, state.LockLightning, StringComparison.Ordinal)))
        {
            await rounds.RecordLockAsync(game.GameId, roundNumber, lightning, cancellationToken).ConfigureAwait(false);
            state.LockLightning = state.LockRound == roundNumber ? lightning ?? state.LockLightning : lightning;
            state.LockRound = roundNumber;
        }

        var raw = String(body, "result");
        if (!string.IsNullOrWhiteSpace(raw) && state.ResultRound != roundNumber
            && await SettleRoundAsync(game, roundNumber, raw, jackpotRaw: null, isJackpot: false, lightning, cancellationToken).ConfigureAwait(false))
        {
            state.ResultRound = roundNumber;
        }
    }

    /// <summary>
    /// Whether a 101 frame shows its round past the Dealer's lock: any state but 'betting' — 'locked', 'waiting', 'result', 'showResults',
    /// 'starting' (the round's own, after its result: no capture shows a round in another state before its betting, review of
    /// live-core-11 round 2), and any state not known yet: a brake that does not know fails closed (CLAUDE.md §3.2 rule 16). A frame
    /// with no state says nothing.
    /// </summary>
    internal static bool IsLocked(JsonElement body) => String(body, "state") is { } state && state != "betting";

    /// <summary>
    /// A <c>multipliers</c> object in its one form (<see cref="LiveLightning.Canonical"/>): each key verbatim, each value a whole number.
    /// An empty object is a round with none (""); anything else that cannot be read is null.
    /// </summary>
    private static string? ReadLightning(JsonElement multipliers)
    {
        if (multipliers.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var entries = new List<KeyValuePair<string, long>>();
        foreach (var entry in multipliers.EnumerateObject())
        {
            if (entry.Value.ValueKind != JsonValueKind.Number || !entry.Value.TryGetInt64(out var value))
            {
                return null;
            }

            entries.Add(new KeyValuePair<string, long>(entry.Name, value));
        }

        return LiveLightning.Canonical(entries);
    }

    /// <summary>
    /// Keeps a jackpot table's meter(s) and slot on the open round (phase 1): the <c>jackpotAmounts</c> meter(s) once, the <c>jackpot</c>
    /// slot once when it first rides a frame. Write-once on the mirror (COALESCE); this skips the frames that would add nothing.
    /// </summary>
    private async Task RecordJackpotAsync(
        C5GameOptions game, ConnectionState state, C5JackpotShape shape, long roundNumber, JsonElement body, CancellationToken cancellationToken)
    {
        long? meter = null;
        long? minor = null;
        if (state.MeterRound != roundNumber && body.TryGetProperty("jackpotAmounts", out var amounts) && amounts.ValueKind == JsonValueKind.Object)
        {
            meter = Meter(amounts, shape.GrandKey);
            minor = shape.MinorKey is { } minorKey ? Meter(amounts, minorKey) : null;
            if (meter is not null || minor is not null)
            {
                state.MeterRound = roundNumber;
            }
        }

        string? slot = null;
        if (shape.HasSlot && state.SlotRound != roundNumber && ReadSlot(body) is { } cells)
        {
            slot = cells;
            state.SlotRound = roundNumber;
        }

        var sighting = new LiveJackpotSighting(Amount: meter, MinorAmount: minor, Raw: slot);
        if (!sighting.IsEmpty)
        {
            await rounds.RecordJackpotAsync(game.GameId, roundNumber, sighting, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task SettleAsync(C5GameOptions game, ConnectionState state, JsonElement body, CancellationToken cancellationToken)
    {
        // A lightning table's 104 carries no multipliers: its result is recorded from the 101 frames and the history that carry both.
        if (game.HasLightning)
        {
            return;
        }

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

        var (jackpotRaw, isJackpot) = ReadResultJackpot(game, body);
        // A jackpot table's result frame (104) of a pop carries the pool it froze at the lock as a scalar `jackpotAmount` — a C5 table pays the
        // amount at its RESULT, not the ticking open meter (the C5 jackpot's step B). Keep it as jackpot_amount_at_result while the round is
        // still open (phase 1), BEFORE the settle closes it, the way Sunwin's finish records its result amount before settling. A two-tier
        // table's (Xóc Đĩa JP 329) is the pool of the tier that popped, whichever it is (step B2; the live pop of 18/11: 104 jackpotAmount
        // 45,473,620 = the locked minorJP meter = the history's progressive = what its 47 winners shared) — the tier is its rules' to read
        // from the slot, the amount is never a meter of the 101 frames (the popped tier's resets to its seed at 'starting').
        if (game.Jackpot is not null && isJackpot && Long(body, "jackpotAmount") is { } poolAtResult
            && poolAtResult is > 0 and <= Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount)
        {
            await rounds.RecordJackpotAsync(
                game.GameId, roundNumber.Value, new LiveJackpotSighting(AmountAtResult: poolAtResult), cancellationToken).ConfigureAwait(false);
        }

        // A table whose slot names its lightning records its 104 with the lightning of the slot this connection saw for the round at its lock
        // (live-core-15); none seen: nothing recorded (the history may bring it with its minislot, or the round voids and refunds).
        var lightning = game.SlotLightning is not null && state.SlotLightningRound == roundNumber.Value ? state.SlotLightning : null;
        _ = await SettleRoundAsync(game, roundNumber.Value, raw, jackpotRaw, isJackpot, lightning, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The jackpot a jackpot table's result frame (104) carries: upstream's pop flag (<c>isJackpot</c>), and the slot — its <c>jackpot</c>
    /// cells for a reeled table (null when the result frame does not carry them: the 101 frames already kept it, COALESCE holds it), a short
    /// placeholder for a slotless table (Baccarat) so the pop rule is still asked and the pop history reads a non-empty string. A
    /// non-jackpot table carries none.
    /// </summary>
    private static (string? JackpotRaw, bool IsJackpot) ReadResultJackpot(C5GameOptions game, JsonElement body)
    {
        if (game.Jackpot is not { } shape)
        {
            return (null, false);
        }

        var isJackpot = body.TryGetProperty("isJackpot", out var flag) && flag.ValueKind == JsonValueKind.True;
        return (shape.HasSlot ? ReadSlot(body) : C5JackpotShape.SlotlessRaw, isJackpot);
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

            // A backfilled round (a reconnect's history) carries no jackpot here: the slot and the pop flag ride the live 101/104 frames,
            // and the authoritative pop history is upstream's own (cmd 219), not this.
            // A lightning table's history row carries the round's multipliers (live-core-11), final: its result is recorded with them.
            // A table whose slot names its lightning (live-core-15): of the row's minislot, the round's slot as the history shows it.
            var lightning = game.HasLightning && entry.TryGetProperty("multipliers", out var multipliers) && multipliers.ValueKind != JsonValueKind.Null
                ? ReadLightning(multipliers)
                : game.SlotLightning is { } slotLightning
                    ? LightningOfSlot(game, state, slotLightning, roundNumber.Value, ReadSlot(entry, "minislot"))
                    : null;
            if (await SettleRoundAsync(game, roundNumber.Value, raw, jackpotRaw: null, isJackpot: false, lightning, cancellationToken).ConfigureAwait(false))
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
    /// <para>
    /// A lightning table (<see cref="C5GameOptions.HasLightning"/>) records '&lt;result&gt;|&lt;lightning&gt;' with the multipliers of the
    /// frame that brought the result (<paramref name="lightning"/>), a table whose slot names its lightning
    /// (<see cref="C5GameOptions.SlotLightning"/>) with the lightning of the round's slot; without a readable one nothing is stored.
    /// </para>
    /// </summary>
    private async Task<bool> SettleRoundAsync(
        C5GameOptions game, long roundNumber, string raw, string? jackpotRaw, bool isJackpot, string? lightning, CancellationToken cancellationToken)
    {
        var canonical = C5Results.Canonical(game.GameId, raw);
        if (canonical is null)
        {
            Log.ResultUnreadable(logger, game.Name, game.GameId, roundNumber, raw);
            return false;
        }

        LiveSettleOutcome outcome;
        string incoming;
        if (game.CarriesLightning)
        {
            if (lightning is null)
            {
                Log.ResultWithoutLightning(logger, game.Name, game.GameId, roundNumber, canonical);
                return false;
            }

            incoming = LiveLightning.Compose(canonical, lightning);
            outcome = await rounds.SettleWithLightningAsync(
                game.GameId, roundNumber, canonical, lightning, JsonSerializer.Serialize(new { result = raw, lightning }),
                jackpotRaw, isJackpot, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            incoming = canonical;
            outcome = await rounds.SettleAsync(
                game.GameId, roundNumber, canonical, JsonSerializer.Serialize(new { result = raw }),
                betTypeResult: null, jackpotRaw, isJackpot, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        }

        if (outcome.Result == LiveSettleResult.Settled)
        {
            Log.RoundSettled(logger, game.Name, game.GameId, roundNumber, incoming);
        }
        else if (outcome.Result == LiveSettleResult.AlreadyDifferentResult)
        {
            Log.ResultContradicted(logger, game.Name, game.GameId, roundNumber, outcome.StoredResultRaw ?? "", incoming);
        }

        return true;
    }

    private static long? Long(JsonElement body, string name) =>
        body.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var v) ? v : null;

    private static int? Int(JsonElement body, string name) =>
        body.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var v) ? v : null;

    private static string? String(JsonElement body, string name) =>
        body.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    /// <summary>A running jackpot meter from a <c>jackpotAmounts</c> object, within the JavaScript-safe range (CLAUDE.md §3.2 rule 13); null otherwise.</summary>
    private static long? Meter(JsonElement amounts, string key) =>
        Long(amounts, key) is { } amount && amount is >= 0 and <= Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount ? amount : null;

    /// <summary>
    /// The round's jackpot slot as one string: its <c>jackpot</c> cells (strings — reel faces and tier names), comma-joined, verbatim. Null
    /// when the frame carries no readable slot, or one too long to keep (the pop history holds at most 64 characters).
    /// </summary>
    private static string? ReadSlot(JsonElement body, string name = "jackpot")
    {
        if (!body.TryGetProperty(name, out var slot) || slot.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var cells = new List<string>();
        foreach (var cell in slot.EnumerateArray())
        {
            if (cell.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            cells.Add(cell.GetString()!);
        }

        if (cells.Count == 0)
        {
            return null;
        }

        var joined = string.Join(',', cells);
        return joined.Length <= 60 ? joined : null;
    }

    private sealed class ConnectionState
    {
        public C5RoundTracker Rounds { get; } = new();
        public DateTimeOffset LastMessageAt;
        public DateTimeOffset LastGameFrameAt;
        public bool RoundsFlowed;
        public bool Muted;

        // Upstream said 415 "Token conflict": the C5 account has one live session, and a get-token on a new Sunwin seed (any process's,
        // after a relogin) opened another, so every socket of this one is dropped together. The drop that follows is this, not a
        // network fault: it is said once, by name (docs/THIET-KE-LIVE.md §4.7).
        public bool Replaced;

        // The round this connection has recorded the jackpot meter(s) / slot for: a frame of the same round adds nothing (write-once).
        public long? MeterRound;
        public long? SlotRound;

        // A lightning table's round this connection has recorded locked, the multipliers it last showed for it, the round it found
        // unreadable multipliers on (said once), and the round whose result it recorded from a 101 frame.
        public long? LockRound;
        public string? LockLightning;
        public long? UnreadableRound;
        public long? ResultRound;

        // A table whose slot names its lightning (live-core-15): the round this connection read the slot's lightning for, and that lightning,
        // which the round's 104 is recorded with.
        public long? SlotLightningRound;
        public string? SlotLightning;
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

        [LoggerMessage(Level = LogLevel.Warning, Message = "C5 feed {Provider} (game {GameId}): round {Round} multipliers {Multipliers} cannot be read; its lightning is not kept")]
        public static partial void LightningUnreadable(ILogger logger, string provider, int gameId, long round, string multipliers);

        [LoggerMessage(Level = LogLevel.Warning, Message = "C5 feed {Provider} (game {GameId}): round {Round} slot '{Slot}' names no lightning its rule can read; its lightning is not kept")]
        public static partial void SlotLightningUnreadable(ILogger logger, string provider, int gameId, long round, string slot);

        [LoggerMessage(Level = LogLevel.Warning, Message = "C5 feed {Provider} (game {GameId}): round {Round} result {Raw} came without a readable lightning; not stored (the history may bring it, or the round voids)")]
        public static partial void ResultWithoutLightning(ILogger logger, string provider, int gameId, long round, string raw);

        [LoggerMessage(Level = LogLevel.Information, Message = "C5 feed {Provider} (game {GameId}): upstream closed; reconnecting")]
        public static partial void UpstreamClosed(ILogger logger, string provider, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "C5 feed {Provider} (game {GameId}): stream silent; reconnecting")]
        public static partial void Silent(ILogger logger, string provider, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "C5 feed {Provider} (game {GameId}): no game frame for {Seconds} s on an open socket (muted?); reconnecting on a fresh token")]
        public static partial void GameSilent(ILogger logger, string provider, int gameId, int seconds);

        [LoggerMessage(Level = LogLevel.Warning, Message = "C5 feed {Provider} (game {GameId}): token conflict (415): the account's session was replaced, as after a relogin; reconnecting on a fresh token")]
        public static partial void TokenConflict(ILogger logger, string provider, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "C5 feed {Provider} (game {GameId}): receive failed; reconnecting")]
        public static partial void ReceiveFailed(ILogger logger, string provider, int gameId, Exception exception);
    }
}
