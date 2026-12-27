using System.Globalization;
using System.Text.Json.Nodes;
using Games.Baccarat;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Protocol;
using Platform.Protocol.Baccarat.Classic;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.Baccarat.Classic;

/// <summary>What every Baccarat Classic seat of the host shares; what is no game's is the socket's (<see cref="Cc30Services"/>).</summary>
internal sealed record BaccaratClassicServices(
    IBaccaratRoundStore Store,
    ILedgerAccounts Ledger,
    DatabaseWork Database,
    BaccaratRoom Room,
    BaccaratClassicNarrator Narrator,
    BaccaratBetWriter Writer,
    Cc30Clock Clock,
    BaccaratOptions Options,
    TimeProvider Time);

/// <summary>Baccarat Classic (2420) on the host's cc30 socket (<see cref="ICc30Game"/>, service "3997", the Ktek bundle <c>ktek_rng_3997</c>).</summary>
internal sealed class BaccaratClassicGame(BaccaratClassicServices services, ILoggerFactory loggers) : ICc30Game
{
    private readonly ILogger _logger = loggers.CreateLogger<BaccaratClassicSession>();

    public string ServiceId => BaccaratClassicWire.ServiceId;

    /// <inheritdoc />
    public short GameId => services.Options.GameId;

    public ICc30Seat Seat(Cc30Session socket) => new BaccaratClassicSession(socket, services, _logger);

    /// <summary>
    /// The ban as this bundle shows one: <c>error-pushed</c> 0100, which it reads as "signed in elsewhere" and leaves the game on
    /// (GS:647-650). The bundle has no box for words, so the ban's are not shown.
    /// </summary>
    public void RefuseBanned(Cc30Session socket, string? commandId, string words) =>
        socket.SendPrivate(BaccaratClassicWire.Error, KtekTableFrames.Error(BaccaratClassicWire.KickedPanic, commandId), BaccaratClassicWire.ServiceId);

    /// <summary>The login ended: <c>error-pushed</c> 0033 — this bundle does not hear the Sunwin <c>ep</c>.</summary>
    public void TellLoginEnded(Cc30Session socket) =>
        socket.SendPrivate(BaccaratClassicWire.Error, KtekTableFrames.Error(BaccaratClassicWire.LoginGone, null), BaccaratClassicWire.ServiceId);

    public void Offer(PlayerBalances balances) => services.Room.Offer(balances);
}

/// <summary>
/// Baccarat Classic's part of one cc30 socket of a logged-in player (docs/cong/go88/HOP-DONG-BACCARAT-3997.md §2, §6): its one
/// table — the join of the game and the <c>glt</c> both seat the player there, for this client has no table lobby — bets, chat,
/// and leaving, which is leaving the game. The round, the money and the table's bookkeeping are the family's — the same
/// <see cref="BaccaratRoom"/>, the same <see cref="BaccaratBetWriter"/> and so the same <see cref="BetAdmission"/> rules as Kim
/// Tài — and only the frames differ.
/// <para>
/// 🔴 Two differences from Kim Tài on the money path, both read from this bundle's client:
/// </para>
/// <list type="bullet">
/// <item>A bet carries no <c>idx</c> and no <c>remains</c> (GS:1610-1620): the request number the writer keys a round's requests
///   by is this socket's own count. A client that resends a command it got no answer for sends the SAME <c>commandId</c>
///   (game-network CommandManager), so the number is kept BY commandId — a resend reuses the first one's number and can never be
///   charged twice. A bet without a commandId is refused: there would be nothing to recognise a resend by.</item>
/// <item>A bet's <c>betAmount</c> is the player's TOTAL on the gate for the round, not an amount to add
///   (bt-betting-gate.js:131-134 <c>getTotalAmountProcessing</c> = processing − failed; bt-betting-gate-manager.js:202-212 sends
///   it for every changed gate) — exactly <see cref="BetRequest"/>'s meaning, so the family's admission is reused whole.</item>
/// </list>
/// 🔴 And its gate numbers are the BUNDLE's, 1 condoi … 5 caidoi: every <c>type</c> that comes in is translated to the family's
/// gate here (<see cref="BaccaratClassicGates.FamilyOf"/>) before any rule sees it, and nothing below this line knows the other
/// numbering. GS = Client/hitclub/assets/scripts/T181/BTGameState.js.
/// </summary>
internal sealed partial class BaccaratClassicSession : ICc30Seat, ICc30Member
{
    /// <summary>A round that ended this long ago with no next one: the game is stopped, and the client is told "maintenance".</summary>
    public static readonly TimeSpan StoppedAfter = TimeSpan.FromSeconds(30);

    /// <summary>Bets of one socket waiting for their batches at once; one more is refused at once.</summary>
    public const int MaxBetsInFlight = 16;

    /// <summary>Commands of one round whose numbers this socket keeps; the client sends one command at a time.</summary>
    public const int MaxCommandsARound = 4_096;

    /// <summary>A chat line at most this long; the table keeps no line longer.</summary>
    public const int ChatMaxLength = 100;

    private readonly Cc30Session _socket;
    private readonly BaccaratClassicServices _services;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();

    // The socket's own: its request numbers are this socket's count, so they never meet another socket's.
    private readonly Guid _socketKey = Guid.NewGuid();

    private bool _joined;
    private long _indexRound;
    private long _nextIndex;

    // The number given to each commandId of the round: a resend of a command reuses its first number (see the class remarks).
    private readonly Dictionary<string, long> _numberOf = new(StringComparer.Ordinal);
    private long _lastChatAt;
    private int _betsInFlight;

    public BaccaratClassicSession(Cc30Session socket, BaccaratClassicServices services, ILogger logger)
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

    /// <summary>The player's id as the client knows it: its <c>eui</c>, the key of its own row in every frame.</summary>
    public string UserId => _socket.UserId;

    /// <summary>At the table: joined the game, or back by a glt, and not left since.</summary>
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

    /// <summary>A private message, XOR this socket's key, on its root.</summary>
    public void SendPrivate(string eventName, JsonNode data, string serviceId = BaccaratClassicWire.ServiceId) =>
        _socket.SendPrivate(eventName, data, serviceId);

    /// <summary>A private message of the player's own row, versioned as it is queued (<see cref="Cc30Session.SendVersioned"/>).</summary>
    public void SendVersioned(string eventName, Func<long, JsonNode> build) =>
        _socket.SendVersioned(eventName, BaccaratClassicWire.ServiceId, build);

    /// <summary>
    /// The player's own frame as a private <c>state-updated</c>, NESTED under the service id, under a version taken as it is
    /// queued: the client drops a player frame whose version is not ABOVE the one it holds, so two of them queued from two
    /// threads — the narrator's reveal and a bet's answer — must reach it in the order of their versions.
    /// </summary>
    public void SendPlayerVersioned(Func<long, BaccaratClassicPlayer> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        SendVersioned(
            BaccaratClassicWire.StateUpdated,
            version => KtekTableFrames.Pushed(BaccaratClassicWire.ServiceId, BaccaratClassicFrames.Player(build(version))));
    }

    /// <summary>A message of the table's channel, encoded once for all: queued only once the client opened that channel.</summary>
    public void SendTable(Cc30WireMessage[] group) => _socket.SendChannel(_services.Room.TableNamespace, group);

    /// <summary>A request of Baccarat Classic (its <c>serviceId</c>, or a chat request of the socket's game), its token checked by the socket.</summary>
    public Task HandleAsync(string eventName, JsonObject data, string? commandId, CancellationToken stop) =>
        (eventName, Text(data, "serviceId")) switch
        {
            (BaccaratClassicWire.JoinGame, BaccaratClassicWire.ServiceId) => JoinGameAsync(commandId, stop),
            (BaccaratClassicWire.LatestState, BaccaratClassicWire.ServiceId) => LatestAsync(commandId, stop),
            (BaccaratClassicWire.LeaveTable, BaccaratClassicWire.ServiceId) => LeaveAsync(commandId),
            (BaccaratClassicWire.Bet, BaccaratClassicWire.ServiceId) => BetAsync(data, commandId),
            (BaccaratClassicWire.ReadChat, BaccaratClassicWire.ChatServiceId) => ReadChatAsync(),
            (BaccaratClassicWire.SendChat, BaccaratClassicWire.ChatServiceId) => ChatAsync(data),
            _ => Ignored(eventName),
        };

    // ---------------------------------------------------------------------------------------------------------------------
    // In and out
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>client-join-game-request</c> ⇒ <c>client-join-game-result</c>, FLAT (GS:421-455), with the player AT the table: this
    /// client has no table lobby (GS:374-376 <c>isLobbyMode()</c> is false), so joining the game is joining its one table. Or
    /// <c>error-pushed</c> 0099 while the game is stopped. The socket's token is renewed once it is at the table.
    /// </summary>
    private async Task JoinGameAsync(string? commandId, CancellationToken stop)
    {
        if (StoppedView() is not { } view)
        {
            Refuse(commandId, BaccaratClassicWire.ServerMaintain);
            return;
        }

        var (balance, mine) = await SitAsync(view, stop);
        SendVersioned(BaccaratClassicWire.JoinGameResult, version => KtekTableFrames.JoinGameResult(
            UserId,
            DisplayName,
            Avatar,
            balance.Gold,
            _services.Room.TableId,
            TableFrame(view),
            PlayerFrame(view, version, balance.Gold, mine),
            commandId));
        _socket.BalanceChanged(balance);
        await _socket.RenewTokenAsync(stop);
    }

    /// <summary>
    /// <c>glt</c> ⇒ <c>multi-state-pushed</c>, FLAT — the client's catch-up after a reconnection or a panic: its own frame
    /// (whose <c>tbId</c> names the table) and the table's. A reconnected client asks on a NEW socket, which has joined nothing:
    /// the glt seats it, for an answer without a table takes the client to the room view nobody sees.
    /// </summary>
    private async Task LatestAsync(string? commandId, CancellationToken stop)
    {
        if (StoppedView() is not { } view)
        {
            Refuse(commandId, BaccaratClassicWire.ServerMaintain);
            return;
        }

        var (balance, mine) = await SitAsync(view, stop);
        SendVersioned(BaccaratClassicWire.MultiState, version => KtekTableFrames.MultiState(
            UserId, _services.Room.TableId, TableFrame(view), PlayerFrame(view, version, balance.Gold, mine), commandId));
        _socket.BalanceChanged(balance);
        await _socket.RenewTokenAsync(stop);
    }

    /// <summary>This socket at the table — already there or not — and what the answer tells of its player: the wallet and the stakes.</summary>
    private async Task<(PlayerBalances Balance, BaccaratPlayerStakes Mine)> SitAsync(BaccaratView view, CancellationToken stop)
    {
        var balance = await WalletAsync(stop);
        var mine = await MineAsync(view, stop);
        _services.Room.Join(this, balance);
        lock (_lock)
        {
            _joined = true;
        }

        return (balance, mine);
    }

    /// <summary>
    /// <c>client-leave-table-request</c> ⇒ <c>client-leave-game-result</c>: the client leaves the game for the portal's lobby
    /// (GS:1363, 1382-1396). The money already in the round plays on — Baccarat pays a round's bets whether their bettor is
    /// still at the table or not.
    /// </summary>
    private Task LeaveAsync(string? commandId)
    {
        _services.Room.Leave(this);
        lock (_lock)
        {
            _joined = false;
        }

        SendPrivate(BaccaratClassicWire.LeaveGameResult, KtekTableFrames.LeaveGameResult(BaccaratClassicWire.ServiceId, commandId));
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Betting
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>client-betting-request</c> {serviceId, bettingDetails, token, gn} (GS:1610-1620): taken whole or refused whole by the
    /// ledger batch it joins (<see cref="BaccaratBetWriter"/>), and answered with the player's own frame naming the command —
    /// the client waits 3 s for a private <c>state-updated</c> whose body carries its commandId, and goes to panic without it
    /// (GS:1621-1648) — or with <c>error-pushed</c> 0031, which makes it give the chips back.
    /// </summary>
    private Task BetAsync(JsonObject data, string? commandId)
    {
        var view = _services.Narrator.Current;
        var joined = Seated;
        if (view is null || commandId is null || Text(data, "gn") != BaccaratClassicFrames.GameNumber(view.Round.Gn))
        {
            RefuseBet(commandId);
            return Task.CompletedTask;
        }

        if (!joined || !TryStakes(data, out var stakes))
        {
            RefuseBet(view, commandId);
            return Task.CompletedTask;
        }

        long index;
        lock (_lock)
        {
            if (_indexRound != view.Round.Id)
            {
                _indexRound = view.Round.Id;
                _nextIndex = 0;
                _numberOf.Clear();
            }

            if (!_numberOf.TryGetValue(commandId, out index))
            {
                if (_numberOf.Count >= MaxCommandsARound)
                {
                    // The client sends one command at a time: a socket past this is not its client.
                    RefuseBet(view, commandId);
                    return Task.CompletedTask;
                }

                index = ++_nextIndex;
                _numberOf[commandId] = index;
            }
        }

        if (Interlocked.Increment(ref _betsInFlight) > MaxBetsInFlight)
        {
            Interlocked.Decrement(ref _betsInFlight);
            RefuseBet(view, commandId);
            return Task.CompletedTask;
        }

        _ = PlaceAsync(view, new BetRequest(Guid.NewGuid(), LoginId, PlayerId, index, stakes) { Socket = _socketKey }, commandId);
        return Task.CompletedTask;
    }

    /// <summary>Waits for the bet's batch beside the socket's loop, and answers it. Never throws.</summary>
    private async Task PlaceAsync(BaccaratView view, BetRequest request, string commandId)
    {
        try
        {
            var placement = await _services.Writer.PlaceAsync(view.Round.Id, request);
            if (placement.Answer is { Fate: BaccaratBetFate.Taken or BaccaratBetFate.AlreadyTaken } answer)
            {
                var gold = answer.Balance ?? _services.Room.GoldOf(PlayerId) ?? 0;
                SendPlayerVersioned(version => BaccaratClassicNarrator.PlayerState(
                    view, _services.Room.TableId, version, PlayerId, DisplayName, Avatar, gold, answer.Stakes, commandId));
            }
            else
            {
                RefuseBet(view, commandId);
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

    /// <summary>
    /// The <c>error-pushed</c> 0031 of a bet the writer never saw, or refused: noted with the writer first, so that nothing of
    /// this socket's round is taken under that number afterwards (<see cref="BaccaratBetWriter.NoteRefused"/>). The client takes
    /// its chips back and forgets the command.
    /// </summary>
    private void RefuseBet(BaccaratView view, string commandId)
    {
        long index;
        lock (_lock)
        {
            index = _indexRound == view.Round.Id ? _numberOf.GetValueOrDefault(commandId) : 0;
        }

        if (index > 0)
        {
            _services.Writer.NoteRefused(view.Round.Id, _socketKey, index);
        }

        RefuseBet(commandId);
    }

    private void RefuseBet(string? commandId) => Refuse(commandId, BaccaratClassicWire.BettingActionFailed);

    // ---------------------------------------------------------------------------------------------------------------------
    // Chat
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary><c>chat-history</c>: the lines the table kept, under its group id (contract §6.6).</summary>
    private Task ReadChatAsync()
    {
        SendPrivate(BaccaratClassicWire.ChatHistory, new JsonObject
        {
            ["groupId"] = _services.Room.TableId,
            ["listMessageChat"] = _services.Room.ChatHistory(),
            ["serviceId"] = BaccaratClassicWire.ServiceId,
        });
        return Task.CompletedTask;
    }

    /// <summary>
    /// <c>chat-message</c> to the table, under the player's own id, at most <see cref="ChatMaxLength"/> characters and one every
    /// <see cref="BaccaratClassicWire.ChatEvery"/> (CFG:169 <c>CHAT_DELAY_IN_SECONDS</c>). Only a joined player's, and only from
    /// a wallet of at least <see cref="BaccaratClassicWire.ChatLeastBalance"/>, which is what its own client allows: a socket
    /// under it is not its client.
    /// </summary>
    private Task ChatAsync(JsonObject data)
    {
        var text = ChatLine(Text(data, "content"), UserId);
        lock (_lock)
        {
            if (!_joined || text is null
                || (_lastChatAt != 0 && _services.Time.GetElapsedTime(_lastChatAt) < BaccaratClassicWire.ChatEvery))
            {
                return Task.CompletedTask;
            }

            _lastChatAt = _services.Time.GetTimestamp();
        }

        if ((_services.Room.GoldOf(PlayerId) ?? 0) < BaccaratClassicWire.ChatLeastBalance)
        {
            return Task.CompletedTask;
        }

        _services.Room.Tell(PlayerId, DisplayName, text.Length > ChatMaxLength ? text[..ChatMaxLength] : text);
        return Task.CompletedTask;
    }

    /// <summary>
    /// The text of a <c>chat-message</c>'s <paramref name="content"/>, which the client writes under its own id,
    /// "&lt;id&gt;:::&lt;text&gt;" (GW97:132-134): trimmed and taken as the platform takes a chat line
    /// (<see cref="TaiXiuChatCommand.Line"/>), an emotion only one this bundle HAS — twelve, not the thirty of the Sunwin
    /// bundles (<see cref="BaccaratClassicWire.TotalEmotions"/>, CFG:302). Null — the line is dropped — for a line under
    /// another id, an empty one, or an emotion out of that range.
    /// </summary>
    internal static string? ChatLine(string? content, string userId)
    {
        var prefix = userId + BaccaratClassicWire.ChatIdSeparator;
        if (content is null || !content.StartsWith(prefix, StringComparison.Ordinal)
            || TaiXiuChatCommand.Line(content[prefix.Length..].Trim()) is not { Length: > 0 } text)
        {
            return null;
        }

        if (!text.StartsWith(BaccaratClassicWire.EmotionPrefix, StringComparison.Ordinal))
        {
            return text;
        }

        return int.TryParse(text.AsSpan(BaccaratClassicWire.EmotionPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var emotion)
            && emotion is >= 1 and <= BaccaratClassicWire.TotalEmotions
                ? text
                : null;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Shared
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The table's frame of a view, one version BELOW the last the narrator pushed, so that its next push is still taken.</summary>
    private JsonObject TableFrame(BaccaratView view) =>
        BaccaratClassicFrames.Table(_services.Narrator.TableState(view, Math.Max(1, view.TableVersion - 1)));

    /// <summary>The player's own frame of a view, with the coup and the money of a finished round in it (contract §8).</summary>
    private JsonObject PlayerFrame(BaccaratView view, long version, long gold, BaccaratPlayerStakes mine) =>
        BaccaratClassicFrames.Player(BaccaratClassicNarrator.PlayerState(
            view, _services.Room.TableId, version, PlayerId, DisplayName, Avatar, gold, mine.Stakes, null));

    /// <summary>The player's stakes in the view's round, read from the database.</summary>
    private Task<BaccaratPlayerStakes> MineAsync(BaccaratView view, CancellationToken stop) =>
        _services.Database.BoundedAsync(token => _services.Store.ReadPlayerRoundAsync(view.Round.Id, PlayerId, token), stop);

    private async Task<PlayerBalances> WalletAsync(CancellationToken stop)
    {
        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);

        // A player without a main account is a bug elsewhere (CLAUDE.md rule 20): no table for it.
        return _socket.Own(balances) ?? throw new InvalidOperationException($"Player {PlayerId} has no balances.");
    }

    /// <summary>The table as it is told now, or null when the game is stopped: no database is read per join to find that out.</summary>
    private BaccaratView? StoppedView() =>
        _services.Narrator.Current is { } view
        && !_services.Narrator.Closed
        && (view.Round.IsLive || _services.Clock.Now <= view.Round.Times.Ends + StoppedAfter)
            ? view
            : null;

    /// <summary><c>error-pushed</c> naming the command: the client reads the array's LAST element.</summary>
    private void Refuse(string? commandId, string code) =>
        SendPrivate(BaccaratClassicWire.Error, KtekTableFrames.Error(code, commandId));

    /// <summary>
    /// <c>bettingDetails</c>: [{type: a WIRE gate 1–5, betAmount: the player's TOTAL on it, whole coins}], 1 to 5 of them. Both
    /// may come as a number or as a string of digits — the client keys its gates by the ids it split out of <c>mxa</c>, which
    /// are strings (GS:2159-2171). 🔴 The gate is translated to the family's here, and only here. What the rules refuse (a gate
    /// twice, below the minimum, over a limit) the batch decides.
    /// </summary>
    private static bool TryStakes(JsonObject data, out IReadOnlyList<BetStake> stakes)
    {
        stakes = [];
        if (data["bettingDetails"] is not JsonArray { Count: >= 1 and <= BaccaratClassicWire.GateCount } details)
        {
            return false;
        }

        var list = new List<BetStake>(details.Count);
        foreach (var detail in details)
        {
            if (detail is not JsonObject item
                || !TryWhole(item["type"], out var wireGate)
                || wireGate is < 1 or > BaccaratClassicWire.GateCount
                || BaccaratClassicGates.FamilyOf((int)wireGate) is not (> 0 and var gate)
                || !TryWhole(item["betAmount"], out var amount) || amount < 1)
            {
                return false;
            }

            list.Add(new BetStake(gate, amount));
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

    private Task Ignored(string eventName)
    {
        Log.Ignored(_logger, eventName);
        return Task.CompletedTask;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "A Baccarat Classic bet failed outside its batch; refused")]
        public static partial void BetFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Baccarat Classic request {Event} ignored")]
        public static partial void Ignored(ILogger logger, string @event);
    }
}
