using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.Cc30;

/// <summary>What every cc30 socket of the host shares.</summary>
/// <param name="Restrictions">The admin's game bans as the host reads them (part B2): null bans nobody (a bare test host).</param>
/// <param name="RenewsToken">The portal's door renews a socket's token (<see cref="ICc30Dialect.RenewsToken"/>): Sunwin's, as a bare test host.</param>
internal sealed record Cc30Services(
    ILedgerAccounts Ledger,
    DatabaseWork Database,
    Cc30Clock Clock,
    TimeProvider Time,
    IIdentityService Identity,
    PlayerRestrictions? Restrictions = null,
    bool RenewsToken = true);

/// <summary>
/// One cc30 socket of a logged-in player (docs/HOP-DONG-SICBO.md §3–5, docs/THIET-KE-BACCARAT.md §3.1): its requests answered
/// one after the other on its own loop, each naming the socket's token or dropped. What is no game's is answered here — the
/// wallet, the token's renewal, the login's end; a game's request goes to the game's seat (<see cref="ICc30Seat"/>), made at
/// the socket's first request of that game: the game a request names by its <c>serviceId</c> — a chat request by its
/// <c>chatServiceId</c>, and one that names none goes to the socket's game. A socket plays one game: a request of another is
/// dropped. BGS = cc-common/_restored_scripts/r023/BTGameState.ts, BGT = …/BTGameStateTable.ts.
/// </summary>
internal sealed partial class Cc30Session : ICc30Protocol
{
    /// <summary>The <c>v</c> of every server message (live "v4"); the client reads it and drops it (GN:928).</summary>
    public const string MessageVersion = "v4";

    /// <summary>Requests waiting for the socket's loop; one more closes the socket (the client sends a few a second at most).</summary>
    public const int QueueCapacity = 32;

    private readonly Cc30Connection _connection;
    private readonly Session _player;
    private readonly Cc30Tokens _tokens;
    private readonly Cc30Services _services;
    private readonly Dictionary<string, ICc30Game> _games;
    private readonly ICc30Game _firstGame;
    private readonly ILogger _logger;
    private readonly Channel<Cc30Request> _work = Channel.CreateBounded<Cc30Request>(
        new BoundedChannelOptions(QueueCapacity) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });

    private readonly Lock _lock = new();

    // Held while a private message is built and queued: its version and its place in the queue go together.
    private readonly Lock _sending = new();
    private ICc30Game? _game;
    private ICc30Seat? _seat;
    private long _walletSeq = -1;

    /// <param name="games">The host's cc30 games the door serves (<see cref="ICc30Dialect.Serves"/>), in the order they were registered; at least one.</param>
    public Cc30Session(Cc30Connection connection, Session player, string token, Cc30Services services, IReadOnlyList<ICc30Game> games, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentException.ThrowIfNullOrEmpty(token);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(games);
        if (games.Count == 0)
        {
            throw new ArgumentException("A cc30 socket serves at least one game.", nameof(games));
        }

        _connection = connection;
        _player = player;
        _tokens = new Cc30Tokens(token, services.Time);
        _services = services;
        _games = games.ToDictionary(game => game.ServiceId, StringComparer.Ordinal);
        _firstGame = games[0];
        _logger = logger;
    }

    public long PlayerId => _player.PlayerId;

    public long LoginId => _player.LoginId;

    public string DisplayName => _player.DisplayName;

    /// <summary>The avatar the player is shown with (<see cref="Cc30Rest.AvatarOf"/>): the one it picked, else its id's.</summary>
    public string Avatar => Cc30Rest.AvatarOf(_player.PlayerId, _player.AvatarId);

    /// <summary>The player's id as the client knows it: its user id (auth/token/login), the key of its row in nlr and mst.</summary>
    public string UserId => _player.PlayerId.ToString(CultureInfo.InvariantCulture);

    public Cc30Services Services => _services;

    /// <summary>A message id or event id: the client drops one it saw among its last 1,000 (GN:401, 472, 702, 928).</summary>
    public static string NewId() => Guid.NewGuid().ToString("N");

    public Closing? OnRequest(Cc30Request request) =>
        _work.Writer.TryWrite(request) ? null : Closing.TooManyRequests;

    public async Task RunAsync(CancellationToken stop)
    {
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(stop);
        // A token that lives as long as its login is never renewed (ICc30Dialect.RenewsToken): no schedule.
        var renewing = _services.RenewsToken ? _tokens.RenewWhileSeatedAsync(Seated, RenewOnScheduleAsync, ended.Token) : Task.CompletedTask;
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

    // At the table of its game: joined, or back by a glt, and not left since.
    private bool Seated()
    {
        lock (_lock)
        {
            return _seat?.Seated ?? false;
        }
    }

    public void Released()
    {
        ICc30Seat? seat;
        lock (_lock)
        {
            seat = _seat;
        }

        seat?.Released();
    }

    /// <summary>A private message, XOR this socket's key, on its root (live "2" on "/").</summary>
    public void SendPrivate(string eventName, JsonNode data, string serviceId)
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
    public void SendVersioned(string eventName, string serviceId, Func<long, JsonNode> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        Closing? closing;
        lock (_sending)
        {
            closing = EnqueuePrivate(eventName, build(_services.Clock.NextVersion()), serviceId);
        }

        if (closing is { } close)
        {
            Close(close);
        }
    }

    private Closing? EnqueuePrivate(string eventName, JsonNode data, string serviceId)
    {
        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            NewId(), eventName, Cc30Wire.Private, _services.Clock.NowMilliseconds, serviceId, NewId(), data, MessageVersion));
        return _connection.Enqueue([.. Cc30Envelope.EncodeXor(SocketIoEncoder.Root, json, _connection.Key)]);
    }

    /// <summary>Whether the client has this channel's namespace open: what a message of the channel reaches. Any thread.</summary>
    public bool HasOpened(string namespaceName) => _connection.HasOpened(namespaceName);

    /// <summary>A message of a channel, encoded once for all: queued only once the client opened that channel's namespace.</summary>
    public void SendChannel(string namespaceName, Cc30WireMessage[] group)
    {
        if (_connection.HasOpened(namespaceName) && _connection.Enqueue(group) is { } closing)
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

        SendPrivate(Cc30Wire.WalletUpdated, Wallet(balances), Cc30Wire.WalletServiceId);
    }

    /// <summary>
    /// <c>wallet-updated</c> with the balance as it now stands, even when this socket was told that version already: a cc30 slot
    /// session over (docs/HOP-DONG-SLOT-CC30.md §11.4). The client took the bet off its label as the spin went and opens it again
    /// at the end; a session that paid back exactly its bet moved nothing on the wallet — the ledger nets it away, so no balance
    /// reaches the bus — and the bus is fast, never sure. The client takes a version equal to its own (game-network.ts
    /// setWalletBalance: <c>version &lt;= new version</c>).
    /// </summary>
    public async Task TellWalletAsync(CancellationToken stop)
    {
        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);
        if (Own(balances) is not { } balance)
        {
            return;
        }

        lock (_lock)
        {
            if (balance.GoldSeq < _walletSeq)
            {
                return;
            }

            _walletSeq = balance.GoldSeq;
        }

        SendPrivate(Cc30Wire.WalletUpdated, Wallet(balance), Cc30Wire.WalletServiceId);
    }

    /// <summary>The game this socket plays, if it has one yet.</summary>
    public ICc30Game? Game
    {
        get
        {
            lock (_lock)
            {
                return _game;
            }
        }
    }

    /// <summary>
    /// The admin banned the player from the socket's game (part B2 §4.4) — one that needs nothing of the player once its bet is in
    /// (<see cref="ICc30Game.Stakes"/> null): told as the game tells a closed game, and closed. Its bets settle with their round; the
    /// client back on a new socket is refused (gate G4).
    /// </summary>
    public void BannedFromGame(string words)
    {
        if (Game is { } game)
        {
            game.RefuseBanned(this, null, words);
            Close(Closing.LoginEnded);
        }
    }

    /// <summary>The login ended: the client leaves the game (<see cref="ICc30Game.TellLoginEnded"/>), and the socket is closed.</summary>
    public void LoginEnded()
    {
        ICc30Game game;
        lock (_lock)
        {
            game = _game ?? _firstGame;
        }

        game.TellLoginEnded(this);
        Close(Closing.LoginEnded);
    }

    private async Task HandleAsync(Cc30Request request, CancellationToken stop)
    {
        if (request.Event == Cc30Wire.ExtendToken && request.Data is JsonObject extend && _tokens.Accepts(Text(extend, "tkn")))
        {
            // exTkn {tkn, cId, sId:"0000"} (GN:876-890): its token is "tkn", not "token".
            await RenewTokenAsync(stop);
            return;
        }

        // The slot family's GameStateManager names its keys short: tkn, sId, cId (MsgSendMapping; docs/HOP-DONG-SLOT-CC30.md §2.1).
        // Read only where the long one is absent: a request of the BT family names the long ones, and reads as it always has.
        if (request.Data is not JsonObject data || !await AcceptsAsync(Text(data, "token") ?? Text(data, "tkn"), stop))
        {
            // Not the client's (it names its token on every request, BGS:580-612), or another login's token on this socket.
            Log.Dropped(_logger, request.Event);
            return;
        }

        await HandleAcceptedAsync(request, data, stop);
    }

    /// <summary>
    /// A token this socket answers to: one of its own (<see cref="Cc30Tokens.Accepts"/>), or one the identity store says was issued
    /// to this socket's login, kept from then on (<see cref="Cc30Tokens.Keep"/>). The second is the slot client back on a new socket
    /// after a lost network (or a deploy's drain): it names the token it read as it entered the game, while the socket opened with the
    /// newest — renewed in between every <see cref="Cc30Tokens.RenewalPeriod"/> at the table — and it sends no join to pin it. Asked
    /// once per token: a refused one is remembered.
    /// </summary>
    private async Task<bool> AcceptsAsync(string? token, CancellationToken stop)
    {
        if (_tokens.Accepts(token))
        {
            return true;
        }

        if (string.IsNullOrEmpty(token) || _tokens.WasRefused(token))
        {
            return false;
        }

        if (await _services.Database.BoundedAsync(t => _services.Identity.IsAccessTokenOfLoginAsync(token, LoginId, t), stop) && _tokens.Keep(token))
        {
            Log.KeptToken(_logger, LoginId);
            return true;
        }

        _tokens.Refused(token);
        return false;
    }

    private Task HandleAcceptedAsync(Cc30Request request, JsonObject data, CancellationToken stop)
    {
        // The player's client asked something: the host keeps renewing its token while it does (Cc30Tokens.ActivityWindow).
        _tokens.Acted();
        var commandId = Text(data, "commandId") ?? Text(data, "cId");
        var serviceId = Text(data, "serviceId") ?? Text(data, "sId");
        if ((request.Event, serviceId) == (Cc30Wire.StateRequest, Cc30Wire.WalletServiceId))
        {
            return WalletAsync(commandId, stop);
        }

        var named = serviceId == Cc30Wire.ChatServiceId ? Text(data, "chatServiceId") : serviceId;
        if (SeatFor(named, serviceId == Cc30Wire.ChatServiceId, out var banned) is { } seat)
        {
            // A line of chat of a person whose chat the admin closed (part B3, gate C2): the game's own refusal, the table told nothing.
            if (request.Event == Cc30Wire.SendChat && Game is { } chatted
                && _services.Restrictions?.ChatRefusal(PlayerId, chatted.GameId) is { } muted)
            {
                chatted.RefuseChat(this, commandId, muted);
                return Task.CompletedTask;
            }

            // A request that moves money in, of a person banned from the game (part B2, Q5): refused as it comes; what goes on with a
            // session or a round already entered is served.
            if (serviceId != Cc30Wire.ChatServiceId && Game is { Stakes: { } stakes } played && stakes.Contains(request.Event)
                && _services.Restrictions?.Refusal(PlayerId, played.GameId) is { } refusal)
            {
                played.RefuseBanned(this, commandId, refusal);
                return Task.CompletedTask;
            }

            return seat.HandleAsync(request.Event, data, commandId, stop);
        }

        if (banned is var (game, words))
        {
            // Banned from the game by the admin (part B2, gate G4): no seat made; the client is told the game's "closed" and leaves it.
            game.RefuseBanned(this, commandId, words);
            return Task.CompletedTask;
        }

        return Ignored(request.Event);
    }

    /// <summary>
    /// The seat of the game <paramref name="named"/>, made at the socket's first request of it — or, for a chat request that
    /// names no game of the host, the socket's game (the only game, while the socket has none). Null: a request of no game
    /// of the host, or of another game than the socket's.
    /// </summary>
    private ICc30Seat? SeatFor(string? named, bool chat, out (ICc30Game Game, string Words)? banned)
    {
        banned = null;
        lock (_lock)
        {
            ICc30Game? game = named is not null && _games.TryGetValue(named, out var found)
                ? found
                : chat ? _game ?? (_games.Count == 1 ? _firstGame : null) : null;
            if (game is null || (_game is not null && !ReferenceEquals(game, _game)))
            {
                return null;
            }

            if (_seat is null)
            {
                // A seat is made for a person the admin has not banned from the game (gate G4) — unless the game refuses its stakes
                // itself (ICc30Game.Stakes): a banned person's session or round goes on there. One seated already at a game that does
                // not, when the ban came, is closed by the book (Cc30Sockets.EndBanned).
                if (game.Stakes is null && _services.Restrictions?.Refusal(PlayerId, game.GameId) is { } words)
                {
                    banned = (game, words);
                    return null;
                }

                _game = game;
                _seat = game.Seat(this);
            }

            return _seat;
        }
    }

    /// <summary>
    /// A new access token for the socket's login while it lives (<see cref="IIdentityService.IssueAccessTokenAsync"/>), told as
    /// <c>update-token {token}</c> on "/" (GN:1338-1345): the client sends it from then on — in its requests and the URL it
    /// reconnects with (GN:937-940, 1504-1508), and in its popups' calls, which read the same holder as they go
    /// (PlayerInfoStateManager.getInstance(): BTGameState.ts:32, 212, 1655-1791; BTRestAPI.ts:22, 66, 103). At a game's join
    /// and glt (its seat asks), on the host's own schedule (<see cref="Cc30Tokens.RenewWhileSeatedAsync"/>), and on an
    /// <c>exTkn</c> should a client ever send one — at most once every <see cref="Cc30Tokens.RenewEvery"/>; the socket answers
    /// to the new token and the one before it. Before (owner's decision 2026-10-13, "Gia hạn như live"), the lobby's 15-minute
    /// token ran out under a seated player: its popups were refused, and a reconnect — every deploy's drain — lost it the table.
    /// None on a portal whose token lives as long as its login (<see cref="ICc30Dialect.RenewsToken"/>: the generation-B clients' socket
    /// signature): the socket keeps the one it opened with, and the login's end is the sweep's to tell.
    /// </summary>
    /// <returns>False once the login is gone (no token for it): its sweep tells the socket (<see cref="LoginEnded"/>).</returns>
    public async Task<bool> RenewTokenAsync(CancellationToken stop)
    {
        if (!_services.RenewsToken || !_tokens.TryStartRenewal())
        {
            return true;
        }

        if (await _services.Database.BoundedAsync(token => _services.Identity.IssueAccessTokenAsync(LoginId, token), stop) is not { } renewed)
        {
            return false;
        }

        _tokens.Renewed(renewed);
        if (_connection.Enqueue([SocketIoEncoder.Event(SocketIoEncoder.Root, Cc30Wire.UpdateToken, new JsonObject { ["token"] = renewed })]) is { } closing)
        {
            Close(closing);
        }

        return true;
    }

    /// <summary>
    /// Keeps <paramref name="token"/> answered for the socket's life, beside the newest and the one before it: a game whose client
    /// reads its token once and names it in every request after (the slot family's GameStateManager, gameStateSlot.ts:381, 742)
    /// pins it at its join, so the host may renew the socket's token for the lobby's popups without leaving that client behind.
    /// </summary>
    public void PinToken(string token) => _tokens.Pin(token);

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

    /// <summary><c>state-pushed</c>: the wallet, with the request's commandId (live, docs/HOP-DONG-SICBO.md §5.7).</summary>
    private async Task WalletAsync(string? commandId, CancellationToken stop)
    {
        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);
        if (Own(balances) is { } balance)
        {
            var wallet = Wallet(balance);
            wallet["commandId"] = commandId ?? string.Empty;
            SendPrivate(Cc30Wire.StatePushed, wallet, Cc30Wire.WalletServiceId);
        }
    }

    /// <summary>
    /// The player's gold as the ledger now holds it, in the amount the client reads: what a join must carry for a client that
    /// shows the wallet from its join alone (Director.js:306). Zero only when the ledger holds no account of theirs, which is
    /// truly nothing; a read that FAILS throws from here (CLAUDE.md §3.2 rule 20) — the join is refused, no number made up.
    /// </summary>
    public async Task<long> GoldAsync(CancellationToken stop)
    {
        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);
        return Own(balances) is { } balance ? Cc30Wallet.Amount(balance.Gold) : 0;
    }

    /// <summary>The player's own among <paramref name="balances"/>; none when it is not there.</summary>
    public PlayerBalances? Own(IReadOnlyList<PlayerBalances> balances)
    {
        ArgumentNullException.ThrowIfNull(balances);
        return balances.Where(b => b.PlayerId == PlayerId).Select(b => (PlayerBalances?)b).FirstOrDefault();
    }

    private JsonObject Wallet(PlayerBalances balances) =>
        Cc30Frames.Wallet(Cc30Wallet.Amount(balances.Gold), balances.GoldSeq, _services.Clock.NowMilliseconds);

    /// <summary>A request's text field; null when it is absent or not text.</summary>
    public static string? Text(JsonObject data, string key)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "cc30 request {Event} failed; the client asks again")]
        public static partial void RequestFailed(ILogger logger, Exception exception, string @event);

        [LoggerMessage(Level = LogLevel.Debug, Message = "cc30 request {Event} dropped: no data, or not the socket's token")]
        public static partial void Dropped(ILogger logger, string @event);

        [LoggerMessage(Level = LogLevel.Information, Message = "A cc30 socket of login {LoginId} keeps a token of the login's own from before it (a client back after a lost network)")]
        public static partial void KeptToken(ILogger logger, long loginId);

        [LoggerMessage(Level = LogLevel.Debug, Message = "cc30 request {Event} ignored: no game of the host, or not the socket's game")]
        public static partial void Ignored(ILogger logger, string @event);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A cc30 socket's scheduled token renewal failed; the next period tries again")]
        public static partial void RenewalFailed(ILogger logger, Exception exception);
    }
}

/// <summary>
/// The wallet's amount on the cc30 wire. Whole coins until the client's reading of it is confirmed (the REST agent's
/// report on EnumCurrency / the wallet code): the one place to change if it reads hundredths.
/// </summary>
internal static class Cc30Wallet
{
    public static long Amount(long gold) => gold;
}
