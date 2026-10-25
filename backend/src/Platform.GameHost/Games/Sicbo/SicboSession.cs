using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Games.Sicbo;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Protocol;
using Platform.Protocol.Cc30;
using Platform.Protocol.Sicbo;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>What every Sicbo socket of the host shares.</summary>
internal sealed record SicboServices(
    ISicboRoundStore Store,
    ILedgerAccounts Ledger,
    DatabaseWork Database,
    SicboRoom Room,
    SicboNarrator Narrator,
    SicboBetWriter Writer,
    SicboClock Clock,
    SicboOptions Options,
    TimeProvider Time,
    IIdentityService Identity);

/// <summary>
/// One cc30 socket of a logged-in player (docs/HOP-DONG-SICBO.md §4–5): its requests answered one after the other on its
/// own loop — a bet excepted, which waits for its batch beside the others — and what the table tells it. The socket was
/// admitted on its access token (the player's session); every request names the same token, or is dropped.
/// BGS = cc-common/_restored_scripts/r023/BTGameState.ts, BGT = …/BTGameStateTable.ts.
/// </summary>
internal sealed partial class SicboSession : ICc30Protocol
{
    /// <summary>The <c>v</c> of every server message (live "v4"); the client reads it and drops it (GN:928).</summary>
    public const string MessageVersion = "v4";

    /// <summary>Requests waiting for the socket's loop; one more closes the socket (the client sends a few a second at most).</summary>
    public const int QueueCapacity = 32;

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

    private readonly Cc30Connection _connection;
    private readonly Session _player;
    private readonly SicboTokens _tokens;
    private readonly SicboServices _services;
    private readonly ILogger _logger;
    private readonly Channel<Cc30Request> _work = Channel.CreateBounded<Cc30Request>(
        new BoundedChannelOptions(QueueCapacity) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });

    private readonly Lock _lock = new();

    // The socket's own: its client numbers its requests (idx) on its own, and its remains name ITS requests.
    private readonly Guid _socket = Guid.NewGuid();

    // Held while a private message is built and queued: its version and its place in the queue go together.
    private readonly Lock _sending = new();
    private bool _joined;
    private long _indexRound;
    private long _highestIndex;

    // The bets of the round placed with the writer, by (idx, commandId): a copy of one is left to the first one's answer,
    // which this socket sent, or will send, before anything it could answer the copy with.
    private readonly HashSet<(long Index, string? CommandId)> _placed = [];

    // The requests of the round this socket answered refused, by idx: their commandIds, told again with a refusal of a
    // request naming them (RefuseBet).
    private readonly Dictionary<long, string> _refusedCommands = [];
    private long _walletSeq = -1;
    private long _lastChatAt;
    private int _betsInFlight;

    public SicboSession(Cc30Connection connection, Session player, string token, SicboServices services, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentException.ThrowIfNullOrEmpty(token);
        ArgumentNullException.ThrowIfNull(services);
        _connection = connection;
        _player = player;
        _tokens = new SicboTokens(token, services.Time);
        _services = services;
        _logger = logger;
    }

    public long PlayerId => _player.PlayerId;

    public long LoginId => _player.LoginId;

    public string DisplayName => _player.DisplayName;

    /// <summary>The player's id as the client knows it: its user id (auth/token/login), the key of its row in nlr and mst.</summary>
    public string UserId => _player.PlayerId.ToString(CultureInfo.InvariantCulture);

    /// <summary>A message id or event id: the client drops one it saw among its last 1,000 (GN:401, 472, 702, 928).</summary>
    public static string NewId() => Guid.NewGuid().ToString("N");

    public Closing? OnRequest(Cc30Request request) =>
        _work.Writer.TryWrite(request) ? null : Closing.TooManyRequests;

    public async Task RunAsync(CancellationToken stop)
    {
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var renewing = _tokens.RenewWhileSeatedAsync(Seated, RenewOnScheduleAsync, ended.Token);
        try
        {
            await foreach (var request in _work.Reader.ReadAllAsync(stop))
            {
                try
                {
                    await HandleAsync(request, stop);
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    // A database that failed or did not answer: no answer, and the client asks again — its wait times out
                    // into its panic mode, whose glt reads everything afresh (BGT:367-411).
                    Log.RequestFailed(_logger, ex, request.Event);
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The socket ended.
        }
        finally
        {
            await ended.CancelAsync();
            await renewing;
        }
    }

    // At the table: joined, or back by a glt, and not left since.
    private bool Seated()
    {
        lock (_lock)
        {
            return _joined;
        }
    }

    public void Released() => _services.Room.Leave(this);

    /// <summary>A private message, XOR this socket's key, on its root (live "2" on "/").</summary>
    public void SendPrivate(string eventName, JsonNode data, string serviceId = SicboWire.ServiceId)
    {
        Closing? closing;
        lock (_sending)
        {
            closing = EnqueuePrivate(eventName, data, serviceId);
        }

        if (closing is { } close)
        {
            Close(close);
        }
    }

    /// <summary>
    /// A private message of the player's own row — nlr, mst, cbr, pse, pfe — built under a version taken as it is queued:
    /// the client drops a row whose version is not above the one it holds (BTGameStateTable.ts:248-263, 356-363), so two
    /// of them queued from two threads must reach it in the order of their versions.
    /// </summary>
    public void SendVersioned(string eventName, Func<long, JsonNode> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        Closing? closing;
        lock (_sending)
        {
            closing = EnqueuePrivate(eventName, build(_services.Clock.NextVersion()), SicboWire.ServiceId);
        }

        if (closing is { } close)
        {
            Close(close);
        }
    }

    private Closing? EnqueuePrivate(string eventName, JsonNode data, string serviceId)
    {
        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            NewId(), eventName, SicboWire.Private, _services.Clock.NowMilliseconds, serviceId, NewId(), data, MessageVersion));
        return _connection.Enqueue([.. Cc30Envelope.EncodeXor(SocketIoEncoder.Root, json, _connection.Key)]);
    }

    /// <summary>A message of the table's channel, encoded once for all: queued only once the client opened that channel.</summary>
    public void SendTable(Cc30WireMessage[] group)
    {
        if (_connection.HasOpened(SicboRoom.TableNamespace) && _connection.Enqueue(group) is { } closing)
        {
            Close(closing);
        }
    }

    public void Close(Closing closing) => _ = _connection.CloseAsync(closing);

    /// <summary>The player's balances: <c>wallet-updated</c> when newer than the last this socket was told.</summary>
    public void BalanceChanged(PlayerBalances balances)
    {
        lock (_lock)
        {
            if (balances.GoldSeq <= _walletSeq)
            {
                return;
            }

            _walletSeq = balances.GoldSeq;
        }

        SendPrivate(SicboWire.WalletUpdated, Wallet(balances), SicboWire.WalletServiceId);
    }

    /// <summary>The login ended: the client leaves the game (<c>0033</c>, BGT:178-183), and the socket is closed.</summary>
    public void LoginEnded()
    {
        SendPrivate(SicboWire.Error, SicboFrames.Error(SicboWire.LoginGone, null));
        Close(Closing.LoginEnded);
    }

    private Task HandleAsync(Cc30Request request, CancellationToken stop)
    {
        if (request.Event == SicboWire.ExtendToken && request.Data is JsonObject extend && _tokens.Accepts(Text(extend, "tkn")))
        {
            // exTkn {tkn, cId, sId:"0000"} (GN:876-890): its token is "tkn", not "token".
            return RenewTokenAsync(stop);
        }

        if (request.Data is not JsonObject data || !_tokens.Accepts(Text(data, "token")))
        {
            // Not the client's (it names its token on every request, BGS:580-612), or another login's token on this socket.
            Log.Dropped(_logger, request.Event);
            return Task.CompletedTask;
        }

        // The player's client asked something: the host keeps renewing its token while it does (SicboTokens.ActivityWindow).
        _tokens.Acted();
        var commandId = Text(data, "commandId");
        var serviceId = Text(data, "serviceId");
        return (request.Event, serviceId) switch
        {
            (SicboWire.JoinGame, SicboWire.ServiceId) => JoinAsync(commandId, joining: true, stop),
            (SicboWire.LatestState, SicboWire.ServiceId) => JoinAsync(commandId, joining: false, stop),
            (SicboWire.Bet, SicboWire.ServiceId) => BetAsync(data, commandId),
            (SicboWire.LeaveTable, SicboWire.ServiceId) => LeaveAsync(commandId),
            (SicboWire.ReadChat, SicboWire.ChatServiceId) => ReadChatAsync(),
            (SicboWire.SendChat, SicboWire.ChatServiceId) => ChatAsync(data),
            (SicboWire.StateRequest, SicboWire.WalletServiceId) => WalletAsync(commandId, stop),
            _ => Ignored(request.Event),
        };
    }

    /// <summary>
    /// The join, or a glt — the client's catch-up after a reconnection or a panic, which joins too — and, once at the table,
    /// the socket's token renewed: the one the client came with may be near its end (<see cref="RenewTokenAsync"/>). One
    /// refused (the game stopped) renews nothing: it would spend the renewal.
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
            await RenewTokenAsync(stop);
        }
    }

    /// <summary>
    /// A new access token for the socket's login while it lives (<see cref="IIdentityService.IssueAccessTokenAsync"/>), told as
    /// <c>update-token {token}</c> on "/" (GN:1338-1345): the client sends it from then on — in its requests and the URL it
    /// reconnects with (GN:937-940, 1504-1508), and in its popups' calls, which read the same holder as they go
    /// (PlayerInfoStateManager.getInstance(): BTGameState.ts:32, 212, 1655-1791; BTRestAPI.ts:22, 66, 103). At the join and
    /// at a glt, on the host's own schedule (<see cref="SicboTokens.RenewWhileSeatedAsync"/>), and on an <c>exTkn</c> should a
    /// client ever send one — at most once every <see cref="SicboTokens.RenewEvery"/>; the socket answers to the new token
    /// and the one before it. Before (owner's decision 2026-10-13, "Gia hạn như live"), the lobby's 15-minute token ran out
    /// under a seated player: its popups were refused, and a reconnect — every deploy's drain — lost it the table.
    /// </summary>
    /// <returns>False once the login is gone (no token for it): its sweep tells the socket (<see cref="LoginEnded"/>).</returns>
    private async Task<bool> RenewTokenAsync(CancellationToken stop)
    {
        if (!_tokens.TryStartRenewal())
        {
            return true;
        }

        if (await _services.Database.BoundedAsync(token => _services.Identity.IssueAccessTokenAsync(LoginId, token), stop) is not { } renewed)
        {
            return false;
        }

        _tokens.Renewed(renewed);
        if (_connection.Enqueue([SocketIoEncoder.Event(SocketIoEncoder.Root, SicboWire.UpdateToken, new JsonObject { ["token"] = renewed })]) is { } closing)
        {
            Close(closing);
        }

        return true;
    }

    /// <summary>A renewal on the host's own schedule: a failure (the database) is logged, and the next period tries again.</summary>
    private async Task<bool> RenewOnScheduleAsync(CancellationToken stop)
    {
        try
        {
            return await RenewTokenAsync(stop);
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Log.RenewalFailed(_logger, ex);
            return true;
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
            SendPrivate(SicboWire.Error, SicboFrames.Error(SicboWire.ServerMaintain, commandId));
            return;
        }

        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);
        var mine = await _services.Database.BoundedAsync(token => _services.Store.ReadPlayerRoundAsync(view.Round.Id, PlayerId, token), stop);
        if (Own(balances) is not { } balance)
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
        SendVersioned(joining ? SicboWire.JoinResult : SicboWire.MultiState, version =>
        {
            var player = PlayerState(view, version, mine.Stakes, mine.LastIndex, balance.Gold);
            var row = SicboFrames.Player(player);
            AddResult(row, view);
            var table = SicboFrames.Table(_services.Narrator.TableState(view, Math.Max(1, view.TableVersion - 1)), view.Facts);
            return joining ? SicboFrames.JoinResult(UserId, player, row, table, id) : SicboFrames.MultiState(UserId, SicboRoom.TableId, row, table, id);
        });
        BalanceChanged(balance);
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

        if (view is null || Text(data, "gn") != SicboFrames.GameNumber(view.Round.Gn) || !TryIndex(data, out var index))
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

        _ = PlaceAsync(view, new BetRequest(Guid.NewGuid(), LoginId, PlayerId, index, stakes) { Socket = _socket, Remains = remains }, commandId);
        return Task.CompletedTask;
    }

    /// <summary>Waits for the bet's batch beside the socket's loop, and answers it. Never throws.</summary>
    private async Task PlaceAsync(SicboView view, BetRequest request, string? commandId)
    {
        try
        {
            var placement = await _services.Writer.PlaceAsync(view.Round.Id, request);
            if (placement.Answer is { Fate: SicboBetFate.Taken or SicboBetFate.AlreadyTaken } answer)
            {
                long highest;
                lock (_lock)
                {
                    highest = _indexRound == view.Round.Id ? _highestIndex : request.Index;
                }

                var gold = answer.Balance ?? _services.Room.GoldOf(PlayerId) ?? 0;
                SendVersioned(
                    SicboWire.BetResult,
                    version => SicboFrames.BetResult(PlayerState(view, version, answer.Stakes, highest, gold) with { Index = highest }, [commandId ?? string.Empty]));
            }
            else
            {
                // The writer noted it already (SicboBetWriter.Answer).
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
        SendPrivate(SicboWire.Error, SicboFrames.Error(SicboWire.BettingActionFailed, commandId));

    /// <summary>Refuses request <paramref name="index"/> of the round before it reaches the writer, noted there first.</summary>
    private void RefuseBet(SicboView view, long index, string? commandId, IReadOnlyList<long> remains)
    {
        _services.Writer.NoteRefused(view.Round.Id, _socket, index);
        Refused(view, index, commandId, remains);
    }

    /// <summary>
    /// The <c>ep 0031</c> of request <paramref name="index"/> of the round, kept by its commandId — and naming too the refused
    /// requests its <paramref name="remains"/> name, whose own <c>ep</c> the client may have missed: one in Idle_Mode drops a
    /// 0031 (BTGameStateTable.ts:480-484), the request stays pending there and every later request names it, each refused
    /// (BetRefusal.NamesARefusedRequest) until the round ends. Told again, the client takes its chips back and forgets it;
    /// a refusal it had heard is a commandId it no longer knows, which it passes over (BTGameStateTable.ts:299-322).
    /// </summary>
    private void Refused(SicboView view, long index, string? commandId, IReadOnlyList<long> remains)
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

        SendPrivate(SicboWire.LeaveGameResult, new JsonObject
        {
            ["groupId"] = SicboWire.ServiceId,
            ["serviceId"] = SicboWire.ServiceId,
            ["gc"] = SicboWire.RoomChannel,
            ["cId"] = commandId ?? "null",
        });
        return Task.CompletedTask;
    }

    /// <summary><c>chat-history</c> (live {groupId, listMessageChat, serviceId}; GameWriter3979.ts:451-461).</summary>
    private Task ReadChatAsync()
    {
        SendPrivate(SicboWire.ChatHistory, new JsonObject
        {
            ["groupId"] = SicboRoom.TableId,
            ["listMessageChat"] = _services.Room.ChatHistory(),
            ["serviceId"] = SicboWire.ServiceId,
        });
        return Task.CompletedTask;
    }

    /// <summary>
    /// <c>chat-message</c> to the table (live {senderName, content "&lt;id&gt;:::&lt;text&gt;", groupId, av}; GameWriter3979.ts:429-449):
    /// a joined player's line (<see cref="ChatLine"/>), at most <see cref="ChatMaxLength"/> characters and one every
    /// <see cref="ChatEvery"/>, told by the table under the player's id once (<see cref="SicboRoom.Tell"/>).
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
    /// "&lt;id&gt;:::&lt;text&gt;" (ChatPopup3979.ts:418-425): trimmed and taken as the platform takes a chat line
    /// (<see cref="TaiXiuChatCommand.Line"/>), an emotion only one the client has. Null — the line is dropped — for a line
    /// under another id than <paramref name="userId"/>, an empty one, or an emotion the client does not have. Told with the
    /// id written again, the client stripped one and showed "&lt;id&gt;:::Emotion_23" as text (owner's web test, 2026-10-13).
    /// </summary>
    internal static string? ChatLine(string? content, string userId)
    {
        var prefix = userId + SicboWire.ChatIdSeparator;
        if (content is null || !content.StartsWith(prefix, StringComparison.Ordinal)
            || TaiXiuChatCommand.Line(content[prefix.Length..].Trim()) is not { Length: > 0 } text)
        {
            return null;
        }

        if (!text.StartsWith(SicboWire.EmotionPrefix, StringComparison.Ordinal))
        {
            return text;
        }

        return int.TryParse(text.AsSpan(SicboWire.EmotionPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var emotion)
            && emotion is >= 1 and <= SicboWire.TotalEmotions
                ? text
                : null;
    }

    /// <summary><c>state-pushed</c>: the wallet, with the request's commandId (live, docs/HOP-DONG-SICBO.md §5.7).</summary>
    private async Task WalletAsync(string? commandId, CancellationToken stop)
    {
        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);
        if (Own(balances) is { } balance)
        {
            var wallet = Wallet(balance);
            wallet["commandId"] = commandId ?? string.Empty;
            SendPrivate(SicboWire.StatePushed, wallet, SicboWire.WalletServiceId);
        }
    }

    private PlayerBalances? Own(IReadOnlyList<PlayerBalances> balances) =>
        balances.Where(b => b.PlayerId == PlayerId).Select(b => (PlayerBalances?)b).FirstOrDefault();

    private JsonObject Wallet(PlayerBalances balances) =>
        SicboFrames.Wallet(SicboWallet.Amount(balances.Gold), balances.GoldSeq, _services.Clock.NowMilliseconds);

    private SicboPlayerState PlayerState(SicboView view, long version, IReadOnlyDictionary<int, long> stakes, long lastIndex, long gold)
    {
        long index;
        lock (_lock)
        {
            index = Math.Max(lastIndex, _indexRound == view.Round.Id ? _highestIndex : 0);
        }

        return new SicboPlayerState(
            version,
            view.Round.Gn,
            SicboRoom.TableId,
            new SicboSeat(PlayerId, DisplayName, SicboRoom.AvatarOf(PlayerId), gold),
            stakes,
            index,
            lastIndex);
    }

    /// <summary>
    /// A join or catch-up in phase 3 or 4 carries the result in the player's row, as the client reads it there
    /// (GameWriter3979.ts:187-232, 286-294): phase 3 shows it with its animation, phase 4 as already shown with the wins.
    /// The row's <c>cs</c> comes with it — the client tells the two apart by it.
    /// </summary>
    private void AddResult(JsonObject row, SicboView view)
    {
        if (!view.ResultShown)
        {
            return;
        }

        var version = row["v"]!.DeepClone();
        foreach (var (key, value) in SicboNarrator.ShowResult(view, 0, PlayerId))
        {
            row[key] = value?.DeepClone();
        }

        if (view.Phase == SicboPhase.Finish && view.Wins is not null)
        {
            foreach (var (key, value) in SicboNarrator.Finish(view, 0, PlayerId))
            {
                row[key] = value?.DeepClone();
            }
        }

        row["v"] = version;
    }

    private bool IsStopped(SicboView view) =>
        _services.Narrator.Closed
        || (!view.Round.IsLive && _services.Clock.Now > view.Round.Times.Ends + StoppedAfter);

    private static bool TryIndex(JsonObject data, out long index)
    {
        index = 0;
        return FrameValues.TryInteger(data["idx"], out index) && index is >= 1 and <= int.MaxValue;
    }

    /// <summary>
    /// <c>bettingDetails</c>: [{type: gate 1–52, betAmount: whole coins}] (bt-betting-gate-manager.ts:215-224), 1 to 52 of
    /// them. The client writes the gate as a STRING: its gates are keyed by the ids it read from <c>mxa</c> as strings
    /// (BTGameState.ts:1818-1822 <c>GATE_IDS.push("" + a)</c>, bt-betting-gate-manager.ts:26-27, bt-betting-gate.ts:109) —
    /// read as a number only, every real bet was refused with 0031 and the client gave the chips back (first web test,
    /// 2026-10-12). A number or a string of digits is read, nothing else. What the rules refuse — a gate twice, below the
    /// minimum, over a limit — the batch decides (BetAdmission).
    /// </summary>
    private static bool TryStakes(JsonObject data, out IReadOnlyList<BetStake> stakes)
    {
        stakes = [];
        if (data["bettingDetails"] is not JsonArray { Count: >= 1 and <= 52 } details)
        {
            return false;
        }

        var list = new List<BetStake>(details.Count);
        foreach (var detail in details)
        {
            if (detail is not JsonObject item
                || !TryWhole(item["type"], out var gate) || gate is < 1 or > 52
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

    private static string? Text(JsonObject data, string key) =>
        data[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Sicbo request {Event} failed; the client asks again")]
        public static partial void RequestFailed(ILogger logger, Exception exception, string @event);

        [LoggerMessage(Level = LogLevel.Error, Message = "A Sicbo bet failed outside its batch; refused")]
        public static partial void BetFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Sicbo request {Event} dropped: no data, or not the socket's token")]
        public static partial void Dropped(ILogger logger, string @event);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Sicbo request {Event} ignored")]
        public static partial void Ignored(ILogger logger, string @event);

        [LoggerMessage(Level = LogLevel.Debug, Message = "A copy of Sicbo bet {Index}, placed this round, is left to the first one's answer")]
        public static partial void CopyLeftToTheFirst(ILogger logger, long index);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Sicbo socket's scheduled token renewal failed; the next period tries again")]
        public static partial void RenewalFailed(ILogger logger, Exception exception);
    }
}

/// <summary>
/// The wallet's amount on the cc30 wire. Whole coins until the client's reading of it is confirmed (the REST agent's
/// report on EnumCurrency / the wallet code): the one place to change if it reads hundredths.
/// </summary>
internal static class SicboWallet
{
    public static long Amount(long gold) => gold;
}
