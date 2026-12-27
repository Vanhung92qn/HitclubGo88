using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Games.Baccarat;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Protocol;
using Platform.Protocol.Cc30;
using Platform.Protocol.Baccarat;

namespace Platform.GameHost.Games.Baccarat;

/// <summary>What every Baccarat seat of the host shares; what is no game's is the socket's (<see cref="Cc30Services"/>).</summary>
internal sealed record BaccaratServices(
    IBaccaratRoundStore Store,
    ILedgerAccounts Ledger,
    DatabaseWork Database,
    BaccaratRoom Room,
    BaccaratNarrator Narrator,
    BaccaratBetWriter Writer,
    Cc30Clock Clock,
    BaccaratOptions Options,
    TimeProvider Time);

/// <summary>Baccarat Kim Tài on the host's cc30 socket (<see cref="ICc30Game"/>, service "3971").</summary>
internal sealed class BaccaratGame(BaccaratServices services, ILoggerFactory loggers) : ICc30Game
{
    private readonly ILogger _logger = loggers.CreateLogger<BaccaratSession>();

    public string ServiceId => BaccaratWire.ServiceId;

    /// <inheritdoc />
    public short GameId => services.Options.GameId;

    public ICc30Seat Seat(Cc30Session socket) => new BaccaratSession(socket, services, _logger);

    public void Offer(PlayerBalances balances) => services.Room.Offer(balances);
}

/// <summary>
/// Baccarat's part of one cc30 socket of a logged-in player (docs/HOP-DONG-BACCARAT.md §4–5) — Sicbo's seat on the same
/// cc-common betting path, by design (docs/THIET-KE-BACCARAT.md §4.5): the join and the glt, the bets — each waits for its
/// batch beside the socket's loop —, leaving and the chat; and what the table tells it, through its socket
/// (<see cref="Cc30Session"/>), which answers what is no game's (the wallet, the token) and checked the request's token. The
/// client adds <c>version: 1</c> to every request (GameState3971.ts:81-85): read by nobody here.
/// BGS = cc-common/_restored_scripts/r023/BTGameState.ts, BGT = …/BTGameStateTable.ts.
/// </summary>
internal sealed partial class BaccaratSession : ICc30Seat, ICc30Member
{
    /// <summary>The <c>v</c> of every server message (live "v4"); the client reads it and drops it (GN:928).</summary>
    public const string MessageVersion = Cc30Session.MessageVersion;

    /// <summary>Bets of one socket waiting for their batches at once; one more is refused at once.</summary>
    public const int MaxBetsInFlight = 16;

    /// <summary>
    /// Request numbers a bet's <c>remains</c> names at most: the client's requests without an answer, which the host keeps
    /// to <see cref="MaxBetsInFlight"/> a socket (one more is answered at once) besides the few still on the wire.
    /// </summary>
    public const int MaxRemains = 256;

    /// <summary>A chat line at most this often per socket, at most this long; the table keeps no line longer.</summary>
    public static readonly TimeSpan ChatEvery = TimeSpan.FromSeconds(2);

    public const int ChatMaxLength = 100;

    /// <summary>A round that ended this long ago with no next one: the game is stopped, and the client is told "maintenance".</summary>
    public static readonly TimeSpan StoppedAfter = TimeSpan.FromSeconds(30);

    private readonly Cc30Session _socket;
    private readonly BaccaratServices _services;
    private readonly ILogger _logger;

    private readonly Lock _lock = new();

    // The socket's own: its client numbers its requests (idx) on its own, and its remains name ITS requests.
    private readonly Guid _socketKey = Guid.NewGuid();

    private bool _joined;
    private long _indexRound;
    private long _highestIndex;

    // The bets of the round placed with the writer, by (idx, commandId): a copy of one is left to the first one's answer,
    // which this socket sent, or will send, before anything it could answer the copy with.
    private readonly HashSet<(long Index, string? CommandId)> _placed = [];

    // The requests of the round this socket answered refused, by idx: their commandIds, told again with a refusal of a
    // request naming them (RefuseBet).
    private readonly Dictionary<long, string> _refusedCommands = [];
    private long _lastChatAt;
    private int _betsInFlight;

    public BaccaratSession(Cc30Session socket, BaccaratServices services, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(services);
        _socket = socket;
        _services = services;
        _logger = logger;
    }

    public long PlayerId => _socket.PlayerId;

    public long LoginId => _socket.LoginId;

    public string DisplayName => _socket.DisplayName;

    public string Avatar => _socket.Avatar;

    /// <summary>The player's id as the client knows it: its user id (auth/token/login), the key of its row in nlr and mst.</summary>
    public string UserId => _socket.UserId;

    /// <summary>A message id or event id: the client drops one it saw among its last 1,000 (GN:401, 472, 702, 928).</summary>
    public static string NewId() => Cc30Session.NewId();

    /// <summary>At the table: joined, or back by a glt, and not left since.</summary>
    public bool Seated
    {
        get
        {
            lock (_lock)
            {
                return _joined;
            }
        }
    }

    public void Released() => _services.Room.Leave(this);

    /// <summary>A private message, XOR this socket's key, on its root (live "2" on "/").</summary>
    public void SendPrivate(string eventName, JsonNode data, string serviceId = BaccaratWire.ServiceId) =>
        _socket.SendPrivate(eventName, data, serviceId);

    /// <summary>A private message of the player's own row — nlr, mst, cbr, pse, pfe — versioned as it is queued (<see cref="Cc30Session.SendVersioned"/>).</summary>
    public void SendVersioned(string eventName, Func<long, JsonNode> build) => _socket.SendVersioned(eventName, BaccaratWire.ServiceId, build);

    /// <summary>A message of the table's channel, encoded once for all: queued only once the client opened that channel.</summary>
    public void SendTable(Cc30WireMessage[] group) => _socket.SendChannel(BaccaratWire.TableNamespace, group);

    public void Close(Closing closing) => _socket.Close(closing);

    /// <summary>A request of Baccarat (its <c>serviceId</c>, or a chat request of the socket's game), its token checked by the socket.</summary>
    public Task HandleAsync(string eventName, JsonObject data, string? commandId, CancellationToken stop) =>
        (eventName, Text(data, "serviceId")) switch
        {
            (Cc30Wire.JoinGame, BaccaratWire.ServiceId) => JoinAsync(commandId, joining: true, stop),
            (Cc30Wire.LatestState, BaccaratWire.ServiceId) => JoinAsync(commandId, joining: false, stop),
            (Cc30Wire.Bet, BaccaratWire.ServiceId) => BetAsync(data, commandId),
            (Cc30Wire.LeaveTable, BaccaratWire.ServiceId) => LeaveAsync(commandId),
            (Cc30Wire.ReadChat, Cc30Wire.ChatServiceId) => ReadChatAsync(),
            (Cc30Wire.SendChat, Cc30Wire.ChatServiceId) => ChatAsync(data),
            _ => Ignored(eventName),
        };

    /// <summary>
    /// The join, or a glt — the client's catch-up after a reconnection or a panic, which joins too — and, once at the table,
    /// the socket's token renewed: the one the client came with may be near its end (<see cref="Cc30Session.RenewTokenAsync"/>).
    /// One refused (the game stopped) renews nothing: it would spend the renewal.
    /// </summary>
    private async Task JoinAsync(string? commandId, bool joining, CancellationToken stop)
    {
        await StateAsync(commandId, joining, stop);
        bool joined;
        lock (_lock)
        {
            joined = _joined;
        }

        if (joined)
        {
            await _socket.RenewTokenAsync(stop);
        }
    }

    private Task Ignored(string eventName)
    {
        Log.Ignored(_logger, eventName);
        return Task.CompletedTask;
    }

    /// <summary>
    /// <c>nlr</c> (a join) or <c>mst</c> (a glt — the client's catch-up after a reconnection or a panic, which joins too:
    /// a new socket sends no join, BGT:367-420). The player's row is read from the database, the table is the narrator's.
    /// </summary>
    private async Task StateAsync(string? commandId, bool joining, CancellationToken stop)
    {
        if (_services.Narrator.Current is not { } view || IsStopped(view))
        {
            SendPrivate(Cc30Wire.Error, BaccaratFrames.Error(Cc30Wire.ServerMaintain, commandId));
            return;
        }

        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);
        var mine = await _services.Database.BoundedAsync(token => _services.Store.ReadPlayerRoundAsync(view.Round.Id, PlayerId, token), stop);
        if (_socket.Own(balances) is not { } balance)
        {
            // A player without a main account is a bug elsewhere (CLAUDE.md rule 20): no table for it.
            throw new InvalidOperationException($"Player {PlayerId} has no balances.");
        }

        _services.Room.Join(this, balance);
        lock (_lock)
        {
            _joined = true;
        }

        var id = commandId ?? string.Empty;
        SendVersioned(joining ? Cc30Wire.JoinResult : Cc30Wire.MultiState, version =>
        {
            var player = PlayerState(view, version, mine.Stakes, mine.LastIndex, balance.Gold);
            var row = Row(view, player);
            var table = BaccaratFrames.Table(_services.Narrator.TableState(view, Math.Max(1, view.TableVersion - 1)), view.Facts);
            return joining ? BaccaratFrames.JoinResult(UserId, player, row, table, id) : BaccaratFrames.MultiState(UserId, BaccaratWire.TableId, row, table, id);
        });
        _socket.BalanceChanged(balance);
    }

    /// <summary>
    /// <c>client-betting-request</c> (BGT:516-545): taken whole or refused whole by the ledger batch it joins; <c>cbr</c>
    /// with the player's stakes as they stand, or <c>ep 0031</c> — the code that makes the client drop the bet (BGT:295-322).
    /// A request of the round refused here is noted with the writer, as one it refuses is: a later request of the socket
    /// naming it in its remains is refused too (BetRefusal.NamesARefusedRequest). A copy of a bet placed this round — the
    /// client resends a command without its ack after ~1.5 s, the same command under the same commandId (game-network.ts
    /// CommandManager.onCannotSendMessage) — is left to the first one's answer: refused while the first waits, the client
    /// would take back chips the first may yet be charged; refused after it was taken (the socket's cap), the refusal would
    /// be noted, and a later request naming the taken one refused for nothing.
    /// </summary>
    private Task BetAsync(JsonObject data, string? commandId)
    {
        var view = _services.Narrator.Current;
        bool joined;
        lock (_lock)
        {
            joined = _joined;
        }

        if (view is null || Text(data, "gn") != BaccaratFrames.GameNumber(view.Round.Gn) || !TryIndex(data, out var index))
        {
            // No request of the round under a number: nothing a later one can name.
            RefuseBet(commandId);
            return Task.CompletedTask;
        }

        bool copy;
        lock (_lock)
        {
            if (_indexRound != view.Round.Id)
            {
                _indexRound = view.Round.Id;
                _highestIndex = 0;
                _placed.Clear();
                _refusedCommands.Clear();
            }

            copy = _placed.Contains((index, commandId));
        }

        if (copy)
        {
            Log.CopyLeftToTheFirst(_logger, index);
            return Task.CompletedTask;
        }

        var stakesRead = TryStakes(data, out var stakes);
        var remainsRead = TryRemains(data, out var remains);
        if (!joined || !stakesRead || !remainsRead)
        {
            RefuseBet(view, index, commandId, remains);
            return Task.CompletedTask;
        }

        if (Interlocked.Increment(ref _betsInFlight) > MaxBetsInFlight)
        {
            Interlocked.Decrement(ref _betsInFlight);
            RefuseBet(view, index, commandId, remains);
            return Task.CompletedTask;
        }

        lock (_lock)
        {
            _placed.Add((index, commandId));
            _highestIndex = Math.Max(_highestIndex, index);
        }

        _ = PlaceAsync(view, new BetRequest(Guid.NewGuid(), LoginId, PlayerId, index, stakes) { Socket = _socketKey, Remains = remains }, commandId);
        return Task.CompletedTask;
    }

    /// <summary>Waits for the bet's batch beside the socket's loop, and answers it. Never throws.</summary>
    private async Task PlaceAsync(BaccaratView view, BetRequest request, string? commandId)
    {
        try
        {
            var placement = await _services.Writer.PlaceAsync(view.Round.Id, request);
            if (placement.Answer is { Fate: BaccaratBetFate.Taken or BaccaratBetFate.AlreadyTaken } answer)
            {
                long highest;
                lock (_lock)
                {
                    highest = _indexRound == view.Round.Id ? _highestIndex : request.Index;
                }

                var gold = answer.Balance ?? _services.Room.GoldOf(PlayerId) ?? 0;
                SendVersioned(
                    Cc30Wire.BetResult,
                    version => BaccaratFrames.BetResult(PlayerState(view, version, answer.Stakes, highest, gold) with { Index = highest }, [commandId ?? string.Empty]));
            }
            else
            {
                // The writer noted it already (BaccaratBetWriter.Answer).
                Refused(view, request.Index, commandId, request.Remains);
            }
        }
        catch (Exception ex)
        {
            Log.BetFailed(_logger, ex);
            RefuseBet(commandId);
        }
        finally
        {
            Interlocked.Decrement(ref _betsInFlight);
        }
    }

    private void RefuseBet(string? commandId) =>
        SendPrivate(Cc30Wire.Error, BaccaratFrames.Error(Cc30Wire.BettingActionFailed, commandId));

    /// <summary>Refuses request <paramref name="index"/> of the round before it reaches the writer, noted there first.</summary>
    private void RefuseBet(BaccaratView view, long index, string? commandId, IReadOnlyList<long> remains)
    {
        _services.Writer.NoteRefused(view.Round.Id, _socketKey, index);
        Refused(view, index, commandId, remains);
    }

    /// <summary>
    /// The <c>ep 0031</c> of request <paramref name="index"/> of the round, kept by its commandId — and naming too the refused
    /// requests its <paramref name="remains"/> name, whose own <c>ep</c> the client may have missed: one in Idle_Mode drops a
    /// 0031 (BTGameStateTable.ts:480-484), the request stays pending there and every later request names it, each refused
    /// (BetRefusal.NamesARefusedRequest) until the round ends. Told again, the client takes its chips back and forgets it;
    /// a refusal it had heard is a commandId it no longer knows, which it passes over (BTGameStateTable.ts:299-322).
    /// </summary>
    private void Refused(BaccaratView view, long index, string? commandId, IReadOnlyList<long> remains)
    {
        var told = new List<string>(1 + remains.Count);
        lock (_lock)
        {
            if (_indexRound == view.Round.Id)
            {
                told.AddRange(remains.Select(named => _refusedCommands.GetValueOrDefault(named)).OfType<string>());
                if (commandId is not null)
                {
                    _refusedCommands[index] = commandId;
                }
            }
        }

        RefuseBet(told.Count == 0 ? commandId : string.Join(';', [commandId ?? string.Empty, .. told]));
    }

    /// <summary>Leaving the table is leaving the game: <c>lg</c> (live {groupId, serviceId, gc, cId}; BGT:563-590).</summary>
    private Task LeaveAsync(string? commandId)
    {
        _services.Room.Leave(this);
        lock (_lock)
        {
            _joined = false;
        }

        SendPrivate(Cc30Wire.LeaveGameResult, new JsonObject
        {
            ["groupId"] = BaccaratWire.ServiceId,
            ["serviceId"] = BaccaratWire.ServiceId,
            ["gc"] = BaccaratWire.RoomChannel,
            ["cId"] = commandId ?? "null",
        });
        return Task.CompletedTask;
    }

    /// <summary><c>chat-history</c> ({groupId, listMessageChat, serviceId}, as Sicbo's).</summary>
    private Task ReadChatAsync()
    {
        SendPrivate(Cc30Wire.ChatHistory, new JsonObject
        {
            ["groupId"] = BaccaratWire.TableId,
            ["listMessageChat"] = _services.Room.ChatHistory(),
            ["serviceId"] = BaccaratWire.ServiceId,
        });
        return Task.CompletedTask;
    }

    /// <summary>
    /// <c>chat-message</c> to the table ({senderName, content "&lt;id&gt;:::&lt;text&gt;", groupId, av}, as Sicbo's):
    /// a joined player's line (<see cref="ChatLine"/>), at most <see cref="ChatMaxLength"/> characters and one every
    /// <see cref="ChatEvery"/>, told by the table under the player's id once (<see cref="BaccaratRoom.Tell"/>).
    /// </summary>
    private Task ChatAsync(JsonObject data)
    {
        var text = ChatLine(Text(data, "content"), UserId);
        lock (_lock)
        {
            if (!_joined || text is null || (_lastChatAt != 0 && _services.Time.GetElapsedTime(_lastChatAt) < ChatEvery))
            {
                return Task.CompletedTask;
            }

            _lastChatAt = _services.Time.GetTimestamp();
        }

        _services.Room.Tell(PlayerId, DisplayName, text.Length > ChatMaxLength ? text[..ChatMaxLength] : text);
        return Task.CompletedTask;
    }

    /// <summary>
    /// The text of a <c>chat-message</c>'s <paramref name="content"/>, which the client writes under its own id,
    /// "&lt;id&gt;:::&lt;text&gt;" (the cc-common chat popup, Sicbo's ChatPopup3979.ts:418-425): trimmed and taken as the platform takes a chat line
    /// (<see cref="TaiXiuChatCommand.Line"/>), an emotion only one the client has. Null — the line is dropped — for a line
    /// under another id than <paramref name="userId"/>, an empty one, or an emotion the client does not have. Told with the
    /// id written again, the client stripped one and showed "&lt;id&gt;:::Emotion_23" as text (owner's web test, 2026-10-13).
    /// </summary>
    internal static string? ChatLine(string? content, string userId)
    {
        var prefix = userId + Cc30Wire.ChatIdSeparator;
        if (content is null || !content.StartsWith(prefix, StringComparison.Ordinal)
            || TaiXiuChatCommand.Line(content[prefix.Length..].Trim()) is not { Length: > 0 } text)
        {
            return null;
        }

        if (!text.StartsWith(Cc30Wire.EmotionPrefix, StringComparison.Ordinal))
        {
            return text;
        }

        return int.TryParse(text.AsSpan(Cc30Wire.EmotionPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var emotion)
            && emotion is >= 1 and <= Cc30Wire.TotalEmotions
                ? text
                : null;
    }

    private BaccaratPlayerState PlayerState(BaccaratView view, long version, IReadOnlyDictionary<int, long> stakes, long lastIndex, long gold)
    {
        long index;
        lock (_lock)
        {
            index = Math.Max(lastIndex, _indexRound == view.Round.Id ? _highestIndex : 0);
        }

        return new BaccaratPlayerState(
            version,
            view.Round.Gn,
            BaccaratWire.TableId,
            new Cc30TableSeat(PlayerId, DisplayName, Avatar, gold),
            stakes,
            index,
            lastIndex);
    }

    /// <summary>
    /// The player's row for a join or catch-up: in phase 3 or 4 it carries the coup as the client reads it there
    /// (GameWriter3971.ts:153-231, 401-419) — phase 3 shows it with its animation, phase 4 as already shown with the wins. A
    /// refunded round is never told past phase 2 (BaccaratNarration.Shown): a phase-4 row needs cards.
    /// </summary>
    private static JsonObject Row(BaccaratView view, BaccaratPlayerState player)
    {
        if (!view.ResultShown)
        {
            return BaccaratFrames.Player(player);
        }

        var reveal = BaccaratNarration.Reveal(view.Round);
        if (view.Phase == BaccaratPhase.Finish && view.Wins is { } wins)
        {
            return BaccaratFrames.PlayerInFinish(player, view.StartsMilliseconds, view.EndMilliseconds, reveal, wins);
        }

        var times = view.Round.Times;
        return BaccaratFrames.PlayerInShowResult(
            player,
            times.Reveals.ToUnixTimeMilliseconds(),
            Math.Max(times.Settles.ToUnixTimeMilliseconds(), view.Phase == BaccaratPhase.ShowResult ? view.EndMilliseconds : 0),
            reveal);
    }

    private bool IsStopped(BaccaratView view) =>
        _services.Narrator.Closed
        || (!view.Round.IsLive && _services.Clock.Now > view.Round.Times.Ends + StoppedAfter);

    private static bool TryIndex(JsonObject data, out long index)
    {
        index = 0;
        return FrameValues.TryInteger(data["idx"], out index) && index is >= 1 and <= int.MaxValue;
    }

    /// <summary>
    /// <c>bettingDetails</c>: [{type: gate 1–5, betAmount: whole coins}] (bt-betting-gate-manager.ts:215-224; Config3971.ts
    /// BET_IDS 1..5), 1 to 5 of them. The client writes the gate as a STRING: its gates are keyed by the ids it read from <c>mxa</c> as strings
    /// (BTGameState.ts:1818-1822 <c>GATE_IDS.push("" + a)</c>, bt-betting-gate-manager.ts:26-27, bt-betting-gate.ts:109) —
    /// read as a number only, every real bet was refused with 0031 and the client gave the chips back (first web test,
    /// 2026-10-12). A number or a string of digits is read, nothing else. What the rules refuse — a gate twice, below the
    /// minimum, over a limit — the batch decides (BetAdmission).
    /// </summary>
    private static bool TryStakes(JsonObject data, out IReadOnlyList<BetStake> stakes)
    {
        stakes = [];
        if (data["bettingDetails"] is not JsonArray { Count: >= 1 and <= Gates.Count } details)
        {
            return false;
        }

        var list = new List<BetStake>(details.Count);
        foreach (var detail in details)
        {
            if (detail is not JsonObject item
                || !TryWhole(item["type"], out var gate) || gate is < 1 or > Gates.Count
                || !TryWhole(item["betAmount"], out var amount) || amount < 1)
            {
                return false;
            }

            list.Add(new BetStake((int)gate, amount));
        }

        stakes = list;
        return true;
    }

    /// <summary>
    /// <c>remains</c>: the numbers of the client's requests still unanswered when it sent this one, joined by commas
    /// (<c>Object.keys(_mapPendingMapNumber).join(",")</c>, BGT:531/541), absent when there is none. Each read as an idx is,
    /// at most <see cref="MaxRemains"/> of them; anything else refuses the request — the client never sends it.
    /// </summary>
    private static bool TryRemains(JsonObject data, out IReadOnlyList<long> remains)
    {
        remains = [];
        var node = data["remains"];
        if (node is null)
        {
            return true;
        }

        if (node is not JsonValue value || !value.TryGetValue<string>(out var text))
        {
            return false;
        }

        var numbers = text.Split(',');
        if (numbers.Length > MaxRemains)
        {
            return false;
        }

        var list = new List<long>(numbers.Length);
        foreach (var number in numbers)
        {
            if (number.Length is < 1 or > 10 || !number.All(char.IsAsciiDigit)
                || !long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index is < 1 or > int.MaxValue)
            {
                return false;
            }

            list.Add(index);
        }

        remains = list;
        return true;
    }

    /// <summary>A whole number written as a JSON number, or as a string of at most 16 decimal digits (no sign, no point).</summary>
    private static bool TryWhole(JsonNode? node, out long value)
    {
        if (FrameValues.TryInteger(node, out value))
        {
            return true;
        }

        value = 0;
        return node is JsonValue text && text.TryGetValue<string>(out var digits)
            && digits.Length is >= 1 and <= 16 && digits.All(char.IsAsciiDigit)
            && long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static string? Text(JsonObject data, string key) => Cc30Session.Text(data, key);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "A Baccarat bet failed outside its batch; refused")]
        public static partial void BetFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Baccarat request {Event} ignored")]
        public static partial void Ignored(ILogger logger, string @event);

        [LoggerMessage(Level = LogLevel.Debug, Message = "A copy of Baccarat bet {Index}, placed this round, is left to the first one's answer")]
        public static partial void CopyLeftToTheFirst(ILogger logger, long index);

    }
}
