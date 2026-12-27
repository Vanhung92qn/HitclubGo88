using System.Globalization;
using System.Text.Json.Nodes;
using Games.BauCua;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Hosting;
using Platform.Protocol;
using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.Mini;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.BauCua.Mini;

/// <summary>What every Bầu Cua Mini seat of the host shares; what is no game's is the socket's (<see cref="Cc30Session"/>).</summary>
internal sealed record BauCuaMiniServices(
    BauCuaMiniNarrator Narrator,
    BauCuaRoundView Rounds,
    IBauCuaRoundStore Store,
    BauCuaBetWriter Writer,
    BauCuaOptions Options,
    BauCuaJackpot Jackpot,
    ILedgerAccounts Ledger,
    BalanceReader Balances,
    DatabaseWork Database,
    TimeProvider Time);

/// <summary>
/// Bầu Cua Mini (4012) on the host's cc30 socket: the game whose requests are the ones naming service "5998"
/// (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §3). Its rounds, stores, bet writer and virtual table are the family's parts
/// under gid 4012 (<see cref="BauCuaMiniServiceCollectionExtensions"/>); what it adds is this socket's side of them.
/// </summary>
/// <remarks>
/// Not <c>BauCuaMiniGame</c>: that name belongs to the pure layer's identity of the version (<see cref="Games.BauCua.Mini.BauCuaMiniGame"/>),
/// which the layers that cannot see Platform.Protocol read the gid from.
/// </remarks>
internal sealed class BauCuaMiniCc30Game(BauCuaMiniServices services, ILoggerFactory loggers) : ICc30Game
{
    private readonly ILogger _logger = loggers.CreateLogger<BauCuaMiniSession>();

    public string ServiceId => BauCuaMiniWire.ServiceId;

    /// <inheritdoc />
    public short GameId => BauCuaMiniOptions.GameId;

    /// <summary>Its requests that move money: a bet and the "x2" that doubles one (a banned player is refused these alone).</summary>
    public IReadOnlySet<string>? Stakes { get; } = new HashSet<string>(StringComparer.Ordinal) { Cc30Wire.Bet, BauCuaMiniWire.BetX2 };

    public ICc30Seat Seat(Cc30Session socket) => new BauCuaMiniSession(socket, services, _logger);

    /// <summary>Nothing of a balance is kept here: 5998 shows no player list, and a socket is told its own wallet by the framework.</summary>
    public void Offer(PlayerBalances balances)
    {
    }
}

/// <summary>
/// Bầu Cua Mini's part of one cc30 socket of a logged-in player (§3–§4): the join, the bets — each waits for its batch
/// beside the socket's loop — and the chat; and what the narrator tells it of the finished round, through its socket
/// (<see cref="Cc30Session"/>), which answers what is no game's (the wallet, the token) and checked the request's token.
/// </summary>
/// <remarks>
/// 🔴 Every bet is answered, taken or refused: the client waits 4 s for a private <c>state-updated</c> naming its command, or
/// for any <c>error-pushed</c>, and panics into a re-join without one (GS:823-830). A resend of a bet carries the command id
/// of the first — the client resends up to three times (GS <c>buildCommandStrategy</c>, <c>canBeDuplicated</c>) — and is left
/// to the first one's answer: refused while the first waits, the client would take back chips the first may yet be charged.
/// </remarks>
internal sealed partial class BauCuaMiniSession : ICc30Seat
{
    /// <summary>Bets of one socket waiting for their batches at once; one more is refused at once. The client holds two commands (§9).</summary>
    public const int MostBetsInFlight = 4;

    /// <summary>A chat line at most this often per socket; the client's own rule is one every 5 s (CHAT <c>_validateContent</c>).</summary>
    public static readonly TimeSpan ChatEvery = TimeSpan.FromSeconds(2);

    private readonly Cc30Session _socket;
    private readonly BauCuaMiniServices _services;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();

    // The bets placed with the writer this round, by command id: a copy under the same id is left to the first one's answer.
    private readonly HashSet<string> _placed = [];

    private bool _joined;
    private long _placedRound;
    private long _lastChatAt;
    private int _betsInFlight;

    public BauCuaMiniSession(Cc30Session socket, BauCuaMiniServices services, ILogger logger)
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

    /// <summary>The player's id as the client knows it: its user id, the key of its own frame in the join's answer.</summary>
    public string UserId => _socket.UserId;

    /// <summary>At the game: joined, and not dropped since.</summary>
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

    public void Released() => _services.Narrator.Unwatch(this);

    /// <summary>A request of Bầu Cua Mini (its <c>serviceId</c>, or a chat request of the socket's game), its token checked by the socket.</summary>
    public Task HandleAsync(string eventName, JsonObject data, string? commandId, CancellationToken stop) =>
        eventName switch
        {
            Cc30Wire.JoinGame => JoinAsync(commandId, stop),
            Cc30Wire.Bet => BetAsync(data, commandId, stop),
            BauCuaMiniWire.BetX2 => BetX2Async(data, commandId, stop),
            Cc30Wire.SendChat => ChatAsync(data),
            Cc30Wire.ReadChat => ReadChatAsync(),
            _ => Ignored(eventName),
        };

    /// <summary>What the narrator tells this socket of the round it has just finished: its own cells and what they gave back (§4.4).</summary>
    public void TellFinished(BauCuaRoundRecord round, BauCuaMiniNarrator.Told told, IReadOnlyList<long>? cells, long won, BauCuaMiniWin? pop)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(told);
        if (!Seated)
        {
            return;
        }

        SendState(version => new BauCuaMiniPlayerFrame(
            BauCuaMiniNarrator.PhaseName(told.Phase),
            version,
            round.Gn,
            told.Ends,
            _socket.Services.Clock.NowMilliseconds,
            Returned: cells,
            Won: won,
            Pop: pop));
    }

    private Task Ignored(string eventName)
    {
        Log.Ignored(_logger, eventName);
        return Task.CompletedTask;
    }

    /// <summary>
    /// <c>client-join-game-request</c> (GS:296-320): the round as the narrator tells it, the player's own cells read from the
    /// database, the pool and this host's build. The client sends it again after a panic, so it is the catch-up too — 5998 has
    /// no <c>glt</c> (§9). Refused as maintenance while the narrator has told no round: the client leaves the game.
    /// </summary>
    private async Task JoinAsync(string? commandId, CancellationToken stop)
    {
        if (_services.Narrator.Current is not { } told)
        {
            Refuse(BauCuaMiniWire.ServerMaintain);
            return;
        }

        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);
        if (_socket.Own(balances) is not { } balance)
        {
            // A player without a main account is a bug elsewhere (CLAUDE.md rule 20): no game for it.
            throw new InvalidOperationException($"Player {PlayerId} has no balances.");
        }

        var mine = await _services.Database.BoundedAsync(token => _services.Store.ReadPlayerRoundAsync(told.Round.Id, PlayerId, token), stop);
        _services.Narrator.Watch(this);
        lock (_lock)
        {
            _joined = true;
        }

        var clock = _socket.Services.Clock;
        _socket.SendVersioned(BauCuaMiniWire.JoinGameResult, BauCuaMiniWire.ServiceId, version => BauCuaMiniFrames.JoinGameResult(
            UserId,
            Table(told, version),
            mine.Stakes.Count == 0 ? null : BauCuaMiniFrames.Player(Mine(told, version, mine.Stakes)),
            _services.Narrator.Build,
            told.Pot ?? 0,
            commandId));
        _socket.BalanceChanged(balance);
        await _socket.RenewTokenAsync(stop);
    }

    /// <summary>
    /// <c>client-betting-request</c> (GS:810-830): <c>bettingDetails</c>, one entry a cell with what to ADD there, taken whole
    /// or refused whole by the ledger batch it joins (<see cref="BetRequest"/>, the family's) — never a part of it. Answered
    /// with the player's own frame naming the command, or with one <c>error-pushed</c> (§4.5).
    /// </summary>
    private Task BetAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (!TryReadStakes(data, out var stakes))
        {
            Refuse(BauCuaMiniWire.BetFailed);
            return Task.CompletedTask;
        }

        return PlaceAsync(data, stakes, commandId, stop);
    }

    /// <summary>
    /// <c>client-bettingX2-request</c> (GS:866-884): what the player holds on every cell of the round, again. Its body is the
    /// round's number alone, so the stakes are read here — the round's own row, under the player's id — and placed as one
    /// request. Nothing held is nothing to double: refused, which makes the client give its chips back.
    /// </summary>
    private async Task BetX2Async(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (_services.Rounds.BettingRound() is not { } round || !NamesTheRound(data, round))
        {
            Refuse(BauCuaMiniWire.BetFailed);
            return;
        }

        var mine = await _services.Database.BoundedAsync(token => _services.Store.ReadPlayerRoundAsync(round.Id, PlayerId, token), stop);
        var stakes = mine.Stakes.Where(held => held.Value > 0 && Gates.IsValid(held.Key))
            .Select(held => new BetStake(held.Key, held.Value))
            .ToArray();
        if (stakes.Length == 0)
        {
            Refuse(BauCuaMiniWire.BetFailed);
            return;
        }

        await PlaceAsync(data, stakes, commandId, stop);
    }

    /// <summary>
    /// The request on the round taking bets: a copy under a command id already placed this round is left to the first one's
    /// answer, and a socket with <see cref="MostBetsInFlight"/> waiting is refused at once. Never throws: every bet is
    /// answered (GS:823-830).
    /// </summary>
    private async Task PlaceAsync(JsonObject data, IReadOnlyList<BetStake> stakes, string? commandId, CancellationToken stop)
    {
        if (!Seated || _services.Rounds.BettingRound() is not { } round || !NamesTheRound(data, round))
        {
            Refuse(BauCuaMiniWire.BetFailed);
            return;
        }

        if (commandId is { Length: > 0 })
        {
            lock (_lock)
            {
                if (_placedRound != round.Id)
                {
                    _placedRound = round.Id;
                    _placed.Clear();
                }

                if (!_placed.Add(commandId))
                {
                    Log.CopyLeftToTheFirst(_logger, commandId);
                    return;
                }
            }
        }

        if (Interlocked.Increment(ref _betsInFlight) > MostBetsInFlight)
        {
            Interlocked.Decrement(ref _betsInFlight);
            Refuse(BauCuaMiniWire.BetFailed);
            return;
        }

        try
        {
            var placed = await BauCuaBets.PlaceAsync(LoginId, PlayerId, _services.Rounds, _services.Writer, stakes, stop);
            if (placed is { Round: { } placedRound, Answer: { } answer })
            {
                if (answer.Fate is BauCuaBetFate.Taken or BauCuaBetFate.AlreadyTaken)
                {
                    await TakenAsync(placedRound, commandId, stop);
                }
                else
                {
                    Refuse(CodeFor(answer.Refusal ?? BetRefusal.BettingClosed));
                }
            }
            else
            {
                // Busy, or the batch's fate is not known here: the client is told the bet failed, which is what it can act on
                // (its chips come back). A bet that was in fact taken is paid or refunded with the round.
                Refuse(BauCuaMiniWire.BetFailed);
            }
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Log.BetFailed(_logger, ex);
            Refuse(BauCuaMiniWire.BetFailed);
        }
        finally
        {
            Interlocked.Decrement(ref _betsInFlight);
        }
    }

    /// <summary>The bet went through: the player's cells as they stand now, under the command the client is waiting on.</summary>
    private async Task TakenAsync(BauCuaRoundRecord round, string? commandId, CancellationToken stop)
    {
        var mine = await _services.Database.BoundedAsync(token => _services.Store.ReadPlayerRoundAsync(round.Id, PlayerId, token), stop);
        if (_services.Narrator.Current is not { } told)
        {
            Refuse(BauCuaMiniWire.BetFailed);
            return;
        }

        _socket.SendVersioned(
            BauCuaMiniWire.StateUpdated,
            BauCuaMiniWire.ServiceId,
            version => commandId is { Length: > 0 }
                ? BauCuaMiniFrames.Answer(BauCuaMiniFrames.Player(Mine(told, version, mine.Stakes)), commandId)
                : BauCuaMiniFrames.Pushed(BauCuaMiniFrames.Player(Mine(told, version, mine.Stakes))));
    }

    /// <summary>
    /// <c>chat-message</c> to the game (GS:893-906; live {serviceId "chat-service", chatServiceId, groupId, sender,
    /// senderName, content}): a joined player's line, told by the narrator under the name the LOGIN has — never the one the
    /// request carries — at most <see cref="BauCuaMiniWire.ChatLineLength"/> characters and one every
    /// <see cref="ChatEvery"/>. Nothing answers a line, told or dropped.
    /// </summary>
    private Task ChatAsync(JsonObject data)
    {
        // 5998 writes the sender beside the text, not "<id>:::<text>" as the Sunwin bundles do (§4.6): a line under another
        // id than this socket's is dropped.
        if (Cc30Session.Text(data, "sender") != UserId
            || !FrameValues.TryText(data["content"], out var written)
            || TaiXiuChatCommand.Line(written.Trim()) is not { Length: > 0 } line)
        {
            return Task.CompletedTask;
        }

        lock (_lock)
        {
            if (!_joined || (_lastChatAt != 0 && _services.Time.GetElapsedTime(_lastChatAt) < ChatEvery))
            {
                return Task.CompletedTask;
            }

            _lastChatAt = _services.Time.GetTimestamp();
        }

        _services.Narrator.TellChat(PlayerId, DisplayName, line.Length > BauCuaMiniWire.ChatLineLength ? line[..BauCuaMiniWire.ChatLineLength] : line);
        return Task.CompletedTask;
    }

    /// <summary><c>get-chat-history</c>: the lines the game keeps (GS:606-614). The popup reads its own copy, so it rarely asks.</summary>
    private Task ReadChatAsync()
    {
        _socket.SendPrivate(BauCuaMiniWire.ChatHistory, new JsonObject
        {
            ["groupId"] = BauCuaMiniWire.ServiceId,
            ["listMessageChat"] = _services.Narrator.ChatHistory(),
            ["serviceId"] = BauCuaMiniWire.ServiceId,
        }, BauCuaMiniWire.ServiceId);
        return Task.CompletedTask;
    }

    /// <summary>One <c>error-pushed</c>, one code: gameState reads the last of the array and Director the first (§4.5).</summary>
    private void Refuse(string code) =>
        _socket.SendPrivate(BauCuaMiniWire.Error, new JsonArray { new JsonObject { ["code"] = code } }, BauCuaMiniWire.ServiceId);

    /// <summary>The code 5998 shows for a refusal (MAIN:585-606): the money, the bounds, or "the bet failed" for the rest.</summary>
    private static string CodeFor(BetRefusal refusal) => refusal switch
    {
        BetRefusal.InsufficientFunds => BauCuaMiniWire.NotEnoughMoney,
        BetRefusal.BelowMinimum => BauCuaMiniWire.UnderLeastStake,
        BetRefusal.OverLimit => BauCuaMiniWire.OverMostStake,
        _ => BauCuaMiniWire.BetFailed,
    };

    /// <summary>The round's frame as the join hands it over, at a version BELOW the narrator's next: the next push must raise it (§4.2).</summary>
    private static JsonObject Table(BauCuaMiniNarrator.Told told, long version) =>
        BauCuaMiniFrames.Table(new BauCuaMiniTableFrame(
            BauCuaMiniNarrator.PhaseName(told.Phase),
            version,
            version,
            told.Round.Gn,
            told.Starts,
            told.Ends,
            DateTimeOffset.UnixEpoch.ToUnixTimeMilliseconds(),
            told.Bets,
            told.Dice,
            Pop: told.Pop));

    /// <summary>The player's own cells, as a frame of the running round.</summary>
    private BauCuaMiniPlayerFrame Mine(BauCuaMiniNarrator.Told told, long version, IReadOnlyDictionary<int, long> stakes)
    {
        var byGate = new long[Gates.Count];
        foreach (var (gate, amount) in stakes)
        {
            if (Gates.IsValid(gate))
            {
                byGate[gate] = amount;
            }
        }

        var cells = BauCuaMiniGates.ByCell(gate => byGate[gate]);

        return new BauCuaMiniPlayerFrame(
            BauCuaMiniNarrator.PhaseName(told.Phase),
            version,
            told.Round.Gn,
            told.Ends,
            _socket.Services.Clock.NowMilliseconds,
            Bets: cells);
    }

    private void SendState(Func<long, BauCuaMiniPlayerFrame> frame) =>
        _socket.SendVersioned(
            BauCuaMiniWire.StateUpdated,
            BauCuaMiniWire.ServiceId,
            version => BauCuaMiniFrames.Pushed(BauCuaMiniFrames.Player(frame(version))));

    /// <summary>
    /// A bet names the round it is for: one for another round is refused, never placed (GS:810-822). The client sends back the
    /// very text the table frame gave it (<c>gn: this.tableState.gn</c>, GS:819 and GS:876), so the comparison is against
    /// <see cref="BauCuaMiniFrames.GameNumber"/> — "#1333", not 1333.
    /// </summary>
    private static bool NamesTheRound(JsonObject data, BauCuaRoundRecord round) =>
        Cc30Session.Text(data, "gn") == BauCuaMiniFrames.GameNumber(round.Gn);

    /// <summary><c>bettingDetails</c>: one to six cells, each named once, with what to ADD there (§3.2).</summary>
    private static bool TryReadStakes(JsonObject data, out IReadOnlyList<BetStake> stakes)
    {
        stakes = [];
        if (data["bettingDetails"] is not JsonArray list || list.Count is < 1 or > BauCuaMiniWire.Gates)
        {
            return false;
        }

        var read = new List<BetStake>(list.Count);
        foreach (var item in list)
        {
            if (item is not JsonObject entry
                || !FrameValues.TryInteger(entry["type"], out var cell)
                || !BauCuaMiniGates.IsCell((int)Math.Clamp(cell, 0, BauCuaMiniWire.Gates + 1))
                || !FrameValues.TryInteger(entry["betAmount"], out var amount)
                || amount is < 1 or > MoneyLimits.MaxAbsoluteAmount
                || read.Any(seen => seen.GateId == BauCuaMiniGates.GateOf((int)cell)))
            {
                return false;
            }

            read.Add(new BetStake(BauCuaMiniGates.GateOf((int)cell), amount));
        }

        stakes = read;
        return true;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Bau Cua Mini was sent {Event}, which it does not take")]
        public static partial void Ignored(ILogger logger, string @event);

        [LoggerMessage(Level = LogLevel.Debug, Message = "A copy of the bet under command {CommandId} is left to the first one's answer")]
        public static partial void CopyLeftToTheFirst(ILogger logger, string commandId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bau Cua Mini could not place a bet; the client is told the bet failed")]
        public static partial void BetFailed(ILogger logger, Exception exception);
    }
}
