using System.Globalization;
using System.Text.Json.Nodes;
using Games.Xeng;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Xeng;
using Platform.Protocol;
using Platform.Protocol.Cc30;
using Platform.Protocol.Xeng;

namespace Platform.GameHost.Games.Xeng;

/// <summary>What every Xèng seat of the host shares; what is no game's is the socket's (<see cref="Cc30Services"/>).</summary>
internal sealed record XengServices(
    IXengRoundStore Store,
    ILedgerAccounts Ledger,
    DatabaseWork Database,
    XengRoom Room,
    XengNarrator Narrator,
    XengBetWriter Writer,
    Cc30Clock Clock,
    XengOptions Options,
    TimeProvider Time);

/// <summary>Xèng Tài Xỉu on the host's cc30 socket (<see cref="ICc30Game"/>, service "3985").</summary>
internal sealed class XengGame(XengServices services, ILoggerFactory loggers) : ICc30Game
{
    private readonly ILogger _logger = loggers.CreateLogger<XengSession>();

    public string ServiceId => XengWire.ServiceId;

    /// <inheritdoc />
    public short GameId => services.Options.GameId;

    public ICc30Seat Seat(Cc30Session socket) => new XengSession(socket, services, _logger);

    public void Offer(PlayerBalances balances) => services.Room.Offer(balances);
}

/// <summary>
/// Xèng's part of one cc30 socket of a logged-in player (docs/HOP-DONG-XENG.md §3–5) — Roulette's seat on the same cc-common path, without what
/// Xèng's client does not send: its requests carry no number (<c>idx</c>) and no <c>remains</c>, and it has no cancel (GameState3985.ts:291-361).
/// The join and the glt, the bets — each waits for its batch beside the socket's loop —, leaving and the chat; and what the table tells it, through
/// its socket (<see cref="Cc30Session"/>), which answers what is no game's (the wallet, the token) and checked the request's token.
/// </summary>
internal sealed partial class XengSession : ICc30Seat
{
    /// <summary>Bets of one socket waiting for their batches at once; one more is refused at once.</summary>
    public const int MaxBetsInFlight = 16;

    /// <summary>A chat line at most this often per socket, at most this long; the table keeps no line longer.</summary>
    public static readonly TimeSpan ChatEvery = TimeSpan.FromSeconds(2);

    public const int ChatMaxLength = 100;

    /// <summary>A round that ended this long ago with no next one: the game is stopped, and the client is told "maintenance".</summary>
    public static readonly TimeSpan StoppedAfter = TimeSpan.FromSeconds(30);

    private readonly Cc30Session _socket;
    private readonly XengServices _services;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();

    // The bets of the round this socket placed with the writer, by command id: a copy of one — the client's network layer sends a command again
    // under its id when its ack is late — is left to the first one's answer, which this socket sent, or will send, before anything it could
    // answer the copy with.
    private readonly HashSet<string> _placed = new(StringComparer.Ordinal);
    private long _placedRound;
    private bool _joined;
    private long _lastChatAt;
    private int _betsInFlight;

    public XengSession(Cc30Session socket, XengServices services, ILogger logger)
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

    /// <summary>The player's id as the client knows it: its user id (auth/token/login), the key of its row in nlr and mst.</summary>
    public string UserId => _socket.UserId;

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
    public void SendPrivate(string eventName, JsonNode data, string serviceId = XengWire.ServiceId) =>
        _socket.SendPrivate(eventName, data, serviceId);

    /// <summary>A private message of the player's own row — nlr, mst, cbr, pfe — versioned as it is queued (<see cref="Cc30Session.SendVersioned"/>).</summary>
    public void SendVersioned(string eventName, Func<long, JsonNode> build) => _socket.SendVersioned(eventName, XengWire.ServiceId, build);

    /// <summary>A message of the table's channel, encoded once for all: queued only once the client opened that channel.</summary>
    public void SendTable(Cc30WireMessage[] group) => _socket.SendChannel(XengRoom.TableNamespace, group);

    public void Close(Closing closing) => _socket.Close(closing);

    /// <summary>A request of Xèng (its <c>serviceId</c>, or a chat request of the socket's game), its token checked by the socket.</summary>
    public Task HandleAsync(string eventName, JsonObject data, string? commandId, CancellationToken stop) =>
        (eventName, Text(data, "serviceId")) switch
        {
            (Cc30Wire.JoinGame, XengWire.ServiceId) => JoinAsync(commandId, joining: true, stop),
            (Cc30Wire.LatestState, XengWire.ServiceId) => JoinAsync(commandId, joining: false, stop),
            (Cc30Wire.Bet, XengWire.ServiceId) => BetAsync(data, commandId),
            (Cc30Wire.LeaveTable, XengWire.ServiceId) => LeaveAsync(commandId),
            (Cc30Wire.ReadChat, Cc30Wire.ChatServiceId) => ReadChatAsync(),
            (Cc30Wire.SendChat, Cc30Wire.ChatServiceId) => ChatAsync(data),
            _ => Ignored(eventName),
        };

    /// <summary>
    /// The join, or a glt — the client's catch-up after a reconnection or a panic, which joins too — and, once at the table, the socket's token renewed:
    /// the one the client came with may be near its end (<see cref="Cc30Session.RenewTokenAsync"/>). One refused (the game stopped) renews nothing.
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
    /// <c>nlr</c> (a join) or <c>mst</c> (a glt). The player's row is read from the database, the table is the narrator's: from phase 3 on with the result
    /// (the light's stop), in phase 4 the row with the round's payouts as <c>pfe</c> gives them (GameWriter3985.ts:267-270).
    /// </summary>
    private async Task StateAsync(string? commandId, bool joining, CancellationToken stop)
    {
        if (_services.Narrator.Current is not { } view || IsStopped(view))
        {
            SendPrivate(Cc30Wire.Error, XengFrames.Error(Cc30Wire.ServerMaintain, commandId));
            return;
        }

        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);
        var stakes = await _services.Database.BoundedAsync(token => _services.Store.ReadPlayerRoundAsync(view.Round.Id, PlayerId, token), stop);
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
            var player = PlayerState(view, version, stakes, balance.Gold);
            var row = Row(view, player);
            var table = XengFrames.Table(_services.Narrator.TableState(view, Math.Max(1, view.TableVersion - 1)), view.Facts, view.Result);
            return joining ? XengFrames.JoinResult(UserId, player, row, table, id) : XengFrames.MultiState(UserId, XengRoom.TableId, row, table, id);
        });
        _socket.BalanceChanged(balance);
    }

    /// <summary>
    /// <c>client-betting-request</c> (GameState3985.ts:291-314): {bettingDetails, token, gn, commandId}, each detail the player's TOTAL on its gate.
    /// Taken whole or refused whole by the ledger batch it joins: <c>cbr</c> naming its ONE command id with the player's stakes as they stand, or
    /// <c>ep 0031</c> with its command id — the code that makes the client take back that command's chips (BTGameState.ts:857-880). A request without a
    /// command id of the client's shape (<see cref="BetRequest.IsWellFormedCommandId"/>) has no identity: refused at once, nothing read. A copy of a bet
    /// this socket placed this round — the client's network layer sends a command again under the same id when its ack is late — is left to the first
    /// one's answer. 🔴 A batch whose outcome nobody knows is answered nothing (docs/THIET-KE-XENG.md §4.5): the client's three seconds run out, and the
    /// glt it sends then is answered from the database.
    /// </summary>
    private Task BetAsync(JsonObject data, string? commandId)
    {
        var view = _services.Narrator.Current;
        bool joined;
        lock (_lock)
        {
            joined = _joined;
        }

        if (!joined || view is null || Text(data, "gn") != XengFrames.GameNumber(view.Round.Gn)
            || !BetRequest.IsWellFormedCommandId(commandId) || !TryStakes(data, out var stakes))
        {
            RefuseBet(commandId);
            return Task.CompletedTask;
        }

        bool copy;
        lock (_lock)
        {
            if (_placedRound != view.Round.Id)
            {
                _placedRound = view.Round.Id;
                _placed.Clear();
            }

            copy = !_placed.Add(commandId!);
        }

        if (copy)
        {
            Log.CopyLeftToTheFirst(_logger, commandId!);
            return Task.CompletedTask;
        }

        if (Interlocked.Increment(ref _betsInFlight) > MaxBetsInFlight)
        {
            Interlocked.Decrement(ref _betsInFlight);
            RefuseBet(commandId);
            return Task.CompletedTask;
        }

        _ = PlaceAsync(view, new BetRequest(Guid.NewGuid(), LoginId, PlayerId, commandId!, stakes));
        return Task.CompletedTask;
    }

    /// <summary>Waits for the bet's batch beside the socket's loop, and answers it — or, its outcome unknown, does not. Never throws.</summary>
    private async Task PlaceAsync(XengView view, BetRequest request)
    {
        try
        {
            var placement = await _services.Writer.PlaceAsync(view.Round.Id, request);
            if (placement.Answer is { Fate: XengBetFate.Taken or XengBetFate.AlreadyTaken } answer)
            {
                var gold = answer.Balance ?? _services.Room.GoldOf(PlayerId) ?? 0;
                SendVersioned(Cc30Wire.BetResult, version => XengFrames.BetResult(PlayerState(view, version, answer.Stakes, gold), request.CommandId));
            }
            else if (!placement.MayBeTaken)
            {
                RefuseBet(request.CommandId);
            }
        }
        catch (Exception ex)
        {
            // The writer's task never faults; this is the frame's own build, after the money. Nothing more is told: the client asks the state.
            Log.BetFailed(_logger, ex);
        }
        finally
        {
            Interlocked.Decrement(ref _betsInFlight);
        }
    }

    private void RefuseBet(string? commandId) =>
        SendPrivate(Cc30Wire.Error, XengFrames.Error(Cc30Wire.BettingActionFailed, commandId));

    /// <summary>Leaving the table is leaving the game: <c>lg</c> ({groupId, serviceId, gc, cId}; GameState3985.ts:331-361).</summary>
    private Task LeaveAsync(string? commandId)
    {
        _services.Room.Leave(this);
        lock (_lock)
        {
            _joined = false;
        }

        SendPrivate(Cc30Wire.LeaveGameResult, new JsonObject
        {
            ["groupId"] = XengWire.ServiceId,
            ["serviceId"] = XengWire.ServiceId,
            ["gc"] = XengWire.RoomChannel,
            ["cId"] = commandId ?? "null",
        });
        return Task.CompletedTask;
    }

    /// <summary><c>chat-history</c> ({groupId, listMessageChat, serviceId}, as Roulette's).</summary>
    private Task ReadChatAsync()
    {
        SendPrivate(Cc30Wire.ChatHistory, new JsonObject
        {
            ["groupId"] = XengRoom.TableId,
            ["listMessageChat"] = _services.Room.ChatHistory(),
            ["serviceId"] = XengWire.ServiceId,
        });
        return Task.CompletedTask;
    }

    /// <summary>
    /// <c>chat-message</c> to the table ({senderName, content "&lt;id&gt;:::&lt;text&gt;", groupId, av}, as Roulette's): a joined player's line
    /// (<see cref="ChatLine"/>), at most <see cref="ChatMaxLength"/> characters and one every <see cref="ChatEvery"/>, told by the table under the
    /// player's id once (<see cref="XengRoom.Tell"/>).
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
    /// The text of a <c>chat-message</c>'s <paramref name="content"/>, which the client writes under its own id, "&lt;id&gt;:::&lt;text&gt;": trimmed and
    /// taken as the platform takes a chat line (<see cref="TaiXiuChatCommand.Line"/>), an emotion only one the client has. Null — the line is dropped — for a
    /// line under another id than <paramref name="userId"/>, an empty one, or an emotion the client does not have (as Roulette's).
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

    private XengPlayerState PlayerState(XengView view, long version, IReadOnlyDictionary<int, long> stakes, long gold) =>
        new(version, view.Round.Gn, XengRoom.TableId, new XengSeat(PlayerId, DisplayName, XengRoom.AvatarOf(PlayerId), gold), stakes);

    /// <summary>The player's row for a join or catch-up: in phase 4 of a settled round it carries the round's payouts as <c>pfe</c> gives them.</summary>
    private static JsonObject Row(XengView view, XengPlayerState player) =>
        view.Phase == XengPhase.Finish && view.Result is { } result && view.Wins is { } wins
            ? XengFrames.PlayerInFinish(player, view.StartsMilliseconds, view.EndMilliseconds, result, wins)
            : XengFrames.Player(player);

    private bool IsStopped(XengView view) =>
        _services.Narrator.Closed
        || (!view.Round.IsLive && _services.Clock.Now > view.Round.Times.Ends + StoppedAfter);

    /// <summary>
    /// <c>bettingDetails</c>: [{type: a gate id, betAmount: whole coins}], a total for each (bt-betting-gate-manager.ts:215-224). The client writes the gate
    /// as a STRING — its gates are keyed by the ids of <c>mxa</c>, strings (GameState3985.ts:374-389). A number or a string of digits is read, nothing
    /// else; a gate the client does not have refuses the request. What the rules refuse — a gate twice, below the minimum, over a limit — the batch
    /// decides (BetAdmission).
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
                || !TryWhole(item["type"], out var gate) || gate > int.MaxValue || !Gates.IsValid((int)gate)
                || !TryWhole(item["betAmount"], out var amount) || amount < 1)
            {
                return false;
            }

            list.Add(new BetStake((int)gate, amount));
        }

        stakes = list;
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
        [LoggerMessage(Level = LogLevel.Error, Message = "A Xeng bet could not be answered after its batch; the client asks the state")]
        public static partial void BetFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Xeng request {Event} ignored")]
        public static partial void Ignored(ILogger logger, string @event);

        [LoggerMessage(Level = LogLevel.Debug, Message = "A copy of Xeng bet {CommandId}, placed this round, is left to the first one's answer")]
        public static partial void CopyLeftToTheFirst(ILogger logger, string commandId);
    }
}
