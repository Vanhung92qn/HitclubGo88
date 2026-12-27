using System.Globalization;
using System.Text.Json.Nodes;
using Games.Sicbo;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Protocol;
using Platform.Protocol.Cc30;
using Platform.Protocol.Sicbo;
using Platform.Protocol.Sicbo.Dragon;

namespace Platform.GameHost.Games.Sicbo.Dragon;

/// <summary>What every Sicbo Dragon seat of the host shares; what is no game's is the socket's (<see cref="Cc30Services"/>).</summary>
internal sealed record SicboDragonServices(
    ISicboRoundStore Store,
    ILedgerAccounts Ledger,
    DatabaseWork Database,
    SicboRoom Room,
    SicboDragonNarrator Narrator,
    SicboBetWriter Writer,
    Cc30Clock Clock,
    SicboVariant Options,
    TimeProvider Time);

/// <summary>Sicbo Dragon (2407) on the host's cc30 socket (<see cref="ICc30Game"/>, service "3998", the generation-B Ktek bundle).</summary>
internal sealed class SicboDragonGame(SicboDragonServices services, ILoggerFactory loggers) : ICc30Game
{
    private readonly ILogger _logger = loggers.CreateLogger<SicboDragonSession>();

    public string ServiceId => SicboDragonWire.ServiceId;

    /// <inheritdoc />
    public short GameId => services.Options.GameId;

    public ICc30Seat Seat(Cc30Session socket) => new SicboDragonSession(socket, services, _logger);

    /// <summary>
    /// The ban as this bundle shows one: <c>error-pushed</c> 0100, which it reads as "signed in elsewhere" and leaves the game on
    /// (contract §8). The bundle has no box for words, so the ban's are not shown.
    /// </summary>
    public void RefuseBanned(Cc30Session socket, string? commandId, string words) =>
        socket.SendPrivate(SicboDragonWire.Error, KtekTableFrames.Error(SicboDragonWire.KickedPanic, commandId), SicboDragonWire.ServiceId);

    /// <summary>The login ended: <c>error-pushed</c> 0033 — this bundle does not hear the Sunwin <c>ep</c> (contract §8).</summary>
    public void TellLoginEnded(Cc30Session socket) =>
        socket.SendPrivate(SicboDragonWire.Error, KtekTableFrames.Error(SicboDragonWire.LoginGone, null), SicboDragonWire.ServiceId);

    public void Offer(PlayerBalances balances) => services.Room.Offer(balances);
}

/// <summary>
/// Sicbo Dragon's part of one cc30 socket of a logged-in player (docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §2, §4–5, §9): the lobby
/// (the join of the game and the <c>glt</c>), the one public table (its join by id or quick join, bets, chat) and leaving. The
/// table's bookkeeping, the round and the money are the family's — the same <see cref="SicboRoom"/>, the same
/// <see cref="SicboBetWriter"/> and so the same <see cref="BetAdmission"/> rules as Tài Phú — and only the frames differ.
/// <para>
/// 🔴 Two differences from Tài Phú on the money path, both read from this bundle's client:
/// </para>
/// <list type="bullet">
/// <item>A bet carries no <c>idx</c> and no <c>remains</c> (contract §5): the request number the writer keys a round's requests by
///   is this socket's own count. A client that resends a command it got no answer for sends the SAME <c>commandId</c>
///   (game-network.ts CommandManager), so the number is kept BY commandId — a resend reuses the first one's number and can never
///   be charged twice (the writer answers it from the first's answer, or AlreadyTaken). A bet without a commandId is refused:
///   there would be nothing to recognise a resend by.</item>
/// <item>A bet's <c>betAmount</c> is the player's TOTAL on the gate for the round, not an amount to add
///   (betting-gate-3998.js:127-130 getTotalAmountProcessing = processing − failed; betting-gate-manager-3998.js:155-165 sends it for
///   every changed gate) — exactly <see cref="BetRequest"/>'s meaning, so the family's admission is reused whole.</item>
/// </list>
/// GS = Client/hitclub/assets/scripts/T412/gameState3998.js.
/// </summary>
internal sealed partial class SicboDragonSession : ICc30Seat, ISicboMember
{
    /// <summary>A round that ended this long ago with no next one: the game is stopped, and the client is told "maintenance".</summary>
    public static readonly TimeSpan StoppedAfter = TimeSpan.FromSeconds(30);

    /// <summary>Bets of one socket waiting for their batches at once; one more is refused at once.</summary>
    public const int MaxBetsInFlight = 16;

    /// <summary>Commands of one round whose numbers this socket keeps; the client sends one command at a time (GS:55).</summary>
    public const int MaxCommandsARound = 4_096;

    /// <summary>A chat line at most this long; the table keeps no line longer.</summary>
    public const int ChatMaxLength = 100;

    private readonly Cc30Session _socket;
    private readonly SicboDragonServices _services;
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

    public SicboDragonSession(Cc30Session socket, SicboDragonServices services, ILogger logger)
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

    /// <summary>The player's id as the client knows it: its <c>eui</c>, the key of its own row in every frame.</summary>
    public string UserId => _socket.UserId;

    /// <summary>At the table: joined it, or back by a glt, and not left since.</summary>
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
    public void SendPrivate(string eventName, JsonNode data, string serviceId = SicboDragonWire.ServiceId) =>
        _socket.SendPrivate(eventName, data, serviceId);

    /// <summary>A private message of the player's own row, versioned as it is queued (<see cref="Cc30Session.SendVersioned"/>).</summary>
    public void SendVersioned(string eventName, Func<long, JsonNode> build) =>
        _socket.SendVersioned(eventName, SicboDragonWire.ServiceId, build);

    /// <summary>
    /// The player's own frame as a private <c>state-updated</c>, NESTED under the service id (GS:545-558), under a version taken
    /// as it is queued: the client drops a player frame whose version is not ABOVE the one it holds (GS:550-552), so two of them
    /// queued from two threads — the narrator's finish and a bet's answer — must reach it in the order of their versions.
    /// </summary>
    public void SendPlayerVersioned(Func<long, SicboDragonPlayer> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        SendVersioned(
            SicboDragonWire.StateUpdated,
            version => KtekTableFrames.Pushed(SicboDragonWire.ServiceId, SicboDragonFrames.Player(build(version))));
    }

    /// <summary>A message of the table's channel, encoded once for all: queued only once the client opened that channel.</summary>
    public void SendTable(Cc30WireMessage[] group) => _socket.SendChannel(_services.Room.TableNamespace, group);

    /// <summary>A request of Sicbo Dragon (its <c>serviceId</c>, or a chat request of the socket's game), its token checked by the socket.</summary>
    public Task HandleAsync(string eventName, JsonObject data, string? commandId, CancellationToken stop) =>
        (eventName, Text(data, "serviceId")) switch
        {
            (SicboDragonWire.JoinGame, SicboDragonWire.ServiceId) => JoinGameAsync(commandId, stop),
            (SicboDragonWire.LatestState, SicboDragonWire.ServiceId) => LatestAsync(commandId, stop),
            (SicboDragonWire.JoinTableWithId, SicboDragonWire.ServiceId) => JoinTableAsync(data, commandId, quick: false, stop),
            (SicboDragonWire.QuickJoinTable, SicboDragonWire.ServiceId) => JoinTableAsync(data, commandId, quick: true, stop),
            (SicboDragonWire.LeaveTable, SicboDragonWire.ServiceId) => LeaveAsync(commandId),
            (SicboDragonWire.Bet, SicboDragonWire.ServiceId) => BetAsync(data, commandId),
            (SicboDragonWire.ReadChat, SicboDragonWire.ChatServiceId) => ReadChatAsync(),
            (SicboDragonWire.SendChat, SicboDragonWire.ChatServiceId) => ChatAsync(data),
            _ => Ignored(eventName),
        };

    // ---------------------------------------------------------------------------------------------------------------------
    // The lobby
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>client-join-game-request</c> ⇒ <c>client-join-game-result</c>, FLAT (GS:346-381): the player as the lobby shows it and
    /// the room's one public table. A socket already at the table — the client joined the game again after a panic — goes straight
    /// back there, its table frame and its own frame beside. The socket's token is renewed once it is at the table.
    /// </summary>
    private async Task JoinGameAsync(string? commandId, CancellationToken stop)
    {
        if (StoppedView() is not { } view)
        {
            Refuse(commandId, SicboDragonWire.ServerMaintain);
            return;
        }

        var balance = await WalletAsync(stop);
        var tables = Listed();
        if (!Seated)
        {
            SendPrivate(
                SicboDragonWire.JoinGameResult,
                KtekTableFrames.JoinGameResult(
                    SicboDragonWire.ServiceId, tables, UserId, DisplayName, SicboRoom.AvatarOf(PlayerId), balance.Gold, null, commandId));
            return;
        }

        var mine = await MineAsync(view, stop);
        SendVersioned(SicboDragonWire.JoinGameResult, version => KtekTableFrames.JoinGameResult(
            SicboDragonWire.ServiceId,
            tables,
            UserId,
            DisplayName,
            SicboRoom.AvatarOf(PlayerId),
            balance.Gold,
            (_services.Room.TableId, TableFrame(view), PlayerFrame(view, version, balance.Gold, mine)),
            commandId));
        await _socket.RenewTokenAsync(stop);
    }

    /// <summary>
    /// <c>glt</c> ⇒ <c>multi-state-pushed</c>, FLAT (GS:832-867) — the client's catch-up after a reconnection or a panic: at the
    /// table, its own frame (whose <c>tbId</c> names the table) and the table's; in the lobby, the room.
    /// </summary>
    private async Task LatestAsync(string? commandId, CancellationToken stop)
    {
        if (StoppedView() is not { } view)
        {
            Refuse(commandId, SicboDragonWire.ServerMaintain);
            return;
        }

        if (!Seated)
        {
            SendPrivate(
                SicboDragonWire.MultiState,
                KtekTableFrames.MultiState(SicboDragonWire.ServiceId, UserId, Listed(), null, commandId));
            return;
        }

        var balance = await WalletAsync(stop);
        var mine = await MineAsync(view, stop);
        SendVersioned(SicboDragonWire.MultiState, version => KtekTableFrames.MultiState(
            SicboDragonWire.ServiceId,
            UserId,
            [],
            (_services.Room.TableId, TableFrame(view), PlayerFrame(view, version, balance.Gold, mine)),
            commandId));
        await _socket.RenewTokenAsync(stop);
    }

    /// <summary>
    /// The table: a lobby row's <c>client-join-table-with-id-request</c> {tableId} (RoomItem3998.js:54) or the "Vào nhanh" button's
    /// <c>client-quick-join-table-request</c> (RV:150-153) — this server opens ONE public table (contract §2, L-D1), so both reach
    /// the same one and the quick join names none. Answered <c>client-join-table-result</c>, FLAT (GS:1091-1108), or
    /// <c>error-pushed</c> 0099 while the game is stopped.
    /// </summary>
    private async Task JoinTableAsync(JsonObject data, string? commandId, bool quick, CancellationToken stop)
    {
        if (StoppedView() is not { } view)
        {
            Refuse(commandId, SicboDragonWire.ServerMaintain);
            return;
        }

        if (!quick && Text(data, "tableId") != _services.Room.TableId)
        {
            // No other table exists; the client never asks for one.
            Refuse(commandId, SicboDragonWire.ServerMaintain);
            return;
        }

        var balance = await WalletAsync(stop);
        var mine = await MineAsync(view, stop);
        _services.Room.Join(this, balance);
        lock (_lock)
        {
            _joined = true;
        }

        SendVersioned(SicboDragonWire.JoinTableResult, version => KtekTableFrames.JoinTableResult(
            UserId, _services.Room.TableId, TableFrame(view), PlayerFrame(view, version, balance.Gold, mine), commandId));
        _socket.BalanceChanged(balance);
        await _socket.RenewTokenAsync(stop);
    }

    /// <summary>
    /// <c>client-leave-table-request</c> ⇒ <c>client-leave-table-result</c>: the client drops both channels and goes to its lobby,
    /// which it asks for by joining the game again. The money already in the round plays on — Sicbo pays a round's bets whether
    /// their bettor is still at the table or not.
    /// </summary>
    private Task LeaveAsync(string? commandId)
    {
        _services.Room.Leave(this);
        lock (_lock)
        {
            _joined = false;
        }

        SendPrivate(SicboDragonWire.LeaveTableResult, KtekTableFrames.LeaveTableResult(SicboDragonWire.ServiceId, commandId));
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Betting
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>client-betting-request</c> {serviceId, bettingDetails, token, skin, gn} (GS:1208-1246): taken whole or refused whole by
    /// the ledger batch it joins (<see cref="SicboBetWriter"/>), and answered with the player's own frame naming the command — the
    /// client waits 3 s for a private <c>state-updated</c> whose body carries its commandId, and goes to panic without it
    /// (GS:1228-1240) — or with <c>error-pushed</c> 0031, which makes it give the chips back (contract §8).
    /// </summary>
    private Task BetAsync(JsonObject data, string? commandId)
    {
        var view = _services.Narrator.Current;
        var joined = Seated;
        if (view is null || commandId is null || Text(data, "gn") != SicboDragonFrames.GameNumber(view.Round.Gn))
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
    private async Task PlaceAsync(SicboView view, BetRequest request, string commandId)
    {
        try
        {
            var placement = await _services.Writer.PlaceAsync(view.Round.Id, request);
            if (placement.Answer is { Fate: SicboBetFate.Taken or SicboBetFate.AlreadyTaken } answer)
            {
                var gold = answer.Balance ?? _services.Room.GoldOf(PlayerId) ?? 0;
                SendPlayerVersioned(version =>
                    SicboDragonNarrator.PlayerState(view, version, PlayerId, DisplayName, gold, answer.Stakes, commandId));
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
    /// this socket's round is taken under that number afterwards (<see cref="SicboBetWriter.NoteRefused"/>). The client takes its
    /// chips back and forgets the command (contract §8).
    /// </summary>
    private void RefuseBet(SicboView view, string commandId)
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

    private void RefuseBet(string? commandId) => Refuse(commandId, SicboDragonWire.BettingActionFailed);

    // ---------------------------------------------------------------------------------------------------------------------
    // Chat
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary><c>chat-history</c>: the lines the table kept, under its group id (contract §9).</summary>
    private Task ReadChatAsync()
    {
        SendPrivate(SicboDragonWire.ChatHistory, new JsonObject
        {
            ["groupId"] = _services.Room.TableId,
            ["listMessageChat"] = _services.Room.ChatHistory(),
            ["serviceId"] = SicboDragonWire.ServiceId,
        });
        return Task.CompletedTask;
    }

    /// <summary>
    /// <c>chat-message</c> to the table, under the player's own id, at most <see cref="ChatMaxLength"/> characters and one every
    /// <see cref="SicboDragonWire.ChatEvery"/> — five seconds here, not the Sunwin bundles' two (CFG:299). Only a joined player's,
    /// and only from a wallet of at least <see cref="SicboDragonWire.ChatLeastBalance"/>, which is what its own client allows
    /// (CFG:300): a socket under it is not its client.
    /// </summary>
    private Task ChatAsync(JsonObject data)
    {
        var text = ChatLine(Text(data, "content"), UserId);
        lock (_lock)
        {
            if (!_joined || text is null || (_lastChatAt != 0 && _services.Time.GetElapsedTime(_lastChatAt) < SicboDragonWire.ChatEvery))
            {
                return Task.CompletedTask;
            }

            _lastChatAt = _services.Time.GetTimestamp();
        }

        if ((_services.Room.GoldOf(PlayerId) ?? 0) < SicboDragonWire.ChatLeastBalance)
        {
            return Task.CompletedTask;
        }

        _services.Room.Tell(PlayerId, DisplayName, text.Length > ChatMaxLength ? text[..ChatMaxLength] : text);
        return Task.CompletedTask;
    }

    /// <summary>
    /// The text of a <c>chat-message</c>'s <paramref name="content"/>, which the client writes under its own id,
    /// "&lt;id&gt;:::&lt;text&gt;": trimmed and taken as the platform takes a chat line (<see cref="TaiXiuChatCommand.Line"/>), an
    /// emotion only one this bundle HAS — twelve, not the thirty of the Sunwin bundles (<see cref="SicboDragonWire.TotalEmotions"/>,
    /// CFG:302). Null — the line is dropped — for a line under another id, an empty one, or an emotion out of that range.
    /// </summary>
    internal static string? ChatLine(string? content, string userId)
    {
        var prefix = userId + SicboDragonWire.ChatIdSeparator;
        if (content is null || !content.StartsWith(prefix, StringComparison.Ordinal)
            || TaiXiuChatCommand.Line(content[prefix.Length..].Trim()) is not { Length: > 0 } text)
        {
            return null;
        }

        if (!text.StartsWith(SicboDragonWire.EmotionPrefix, StringComparison.Ordinal))
        {
            return text;
        }

        return int.TryParse(text.AsSpan(SicboDragonWire.EmotionPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var emotion)
            && emotion is >= 1 and <= SicboDragonWire.TotalEmotions
                ? text
                : null;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Shared
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The lobby's list: the ONE public table (contract §2, L-D1). A public row shows its <c>most</c> and the people at it and
    /// nothing else — RoomItem3998.js:38-56 leaves the stake blank for a public row and fills its bar from
    /// <c>min(seated / 100, 0.95)</c>, not from the seats — so <c>most</c> is the most one player may hold on any gate of this
    /// version, and <c>seated</c> is everybody at the table, the virtual table's guests and crowd included.
    /// </summary>
    private IReadOnlyList<KtekListedTable> Listed() =>
        [new KtekListedTable(
            _services.Room.TableId,
            _services.Options.MinimumStake,
            MostOnAGate(_services.Options),
            SicboRoom.SeatCount,
            _services.Narrator.PlayerCount())];

    /// <summary>The most one player may hold on any gate of a version: the lobby row's <c>most</c>.</summary>
    internal static long MostOnAGate(SicboVariant options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var most = 0L;
        foreach (var gate in Gates.All)
        {
            most = Math.Max(most, options.Limits.Of(gate.Id));
        }

        return most;
    }

    /// <summary>The table's frame of a view, one version BELOW the last the narrator pushed, so that its next push is still taken (GS:767).</summary>
    private JsonObject TableFrame(SicboView view) =>
        SicboDragonFrames.Table(_services.Narrator.TableState(view, Math.Max(1, view.TableVersion - 1)));

    /// <summary>The player's own frame of a view, with the result and the money of a finished round in it (contract §3, GS:671-697).</summary>
    private JsonObject PlayerFrame(SicboView view, long version, long gold, SicboPlayerStakes mine) =>
        SicboDragonFrames.Player(SicboDragonNarrator.PlayerState(view, version, PlayerId, DisplayName, gold, mine.Stakes, null));

    /// <summary>The player's stakes in the view's round, read from the database.</summary>
    private Task<SicboPlayerStakes> MineAsync(SicboView view, CancellationToken stop) =>
        _services.Database.BoundedAsync(token => _services.Store.ReadPlayerRoundAsync(view.Round.Id, PlayerId, token), stop);

    private async Task<PlayerBalances> WalletAsync(CancellationToken stop)
    {
        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);

        // A player without a main account is a bug elsewhere (CLAUDE.md rule 20): no table for it.
        return _socket.Own(balances) ?? throw new InvalidOperationException($"Player {PlayerId} has no balances.");
    }

    /// <summary>The table as it is told now, or null when the game is stopped: no database is read per join to find that out.</summary>
    private SicboView? StoppedView() =>
        _services.Narrator.Current is { } view
        && !_services.Narrator.Closed
        && (view.Round.IsLive || _services.Clock.Now <= view.Round.Times.Ends + StoppedAfter)
            ? view
            : null;

    /// <summary><c>error-pushed</c> naming the command: the client reads the array's LAST element (GS:742-761).</summary>
    private void Refuse(string? commandId, string code) =>
        SendPrivate(SicboDragonWire.Error, KtekTableFrames.Error(code, commandId));

    /// <summary>
    /// <c>bettingDetails</c>: [{type: gate 1–52, betAmount: the player's TOTAL on it, whole coins}], 1 to 52 of them. The gate may
    /// come as a number or as a string of digits — this bundle's own gate ids are read from <c>mxa</c>, whose field it splits into
    /// strings — and so may the amount. What the rules refuse (a gate twice, below the minimum, over a limit) the batch decides.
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
                || !TryWhole(item["type"], out var gate) || gate < 1 || gate > Gates.Count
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

    private Task Ignored(string eventName)
    {
        Log.Ignored(_logger, eventName);
        return Task.CompletedTask;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "A Sicbo Dragon bet failed outside its batch; refused")]
        public static partial void BetFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Sicbo Dragon request {Event} ignored")]
        public static partial void Ignored(ILogger logger, string @event);
    }
}
