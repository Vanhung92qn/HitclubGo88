using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Games.BanCa;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>What every Bắn Cá socket of a host uses.</summary>
internal sealed record BanCaServices(
    BanCaSessionStore Store,
    ILedgerAccounts Ledger,
    IGameSwitches Switches,
    DatabaseWork Database,
    BanCaOptions Options,
    TimeProvider Time)
{
    /// <summary>Where every draw that decides money comes from (CLAUDE.md rule 15): the cryptographic generator; tests script it.</summary>
    public IRandomSource Draws { get; init; } = new CryptoRandomSource();

    /// <summary>
    /// The admin's ban of a person from a version of Bắn Cá (its game id) as the host reads it (part B2 of
    /// docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, gate G6): its words, or null. The client shows only codes: a banned person is told the
    /// game's maintenance.
    /// </summary>
    public Func<long, short, string?> Banned { get; init; } = (_, _) => null;

    /// <summary>
    /// A version's room jackpot as this host last read it (<see cref="BanCaJackpots"/>), or null: never read, or a version this host does
    /// not read. For display and a pop's draw only.
    /// </summary>
    public Func<short, RoomKind, long?> JackpotOf { get; init; } = (_, _) => null;

    /// <summary>
    /// A version's god's jackpot (its pot) as this host last read it (<see cref="BanCaJackpots"/>), or null: never read, or none. For
    /// display and a god's draw only: the pop itself reads the jackpot under its lock.
    /// </summary>
    public Func<short, BanCaPot, long?> GodJackpotOf { get; init; } = (_, _) => null;

    /// <summary>Whether the admin's levers act (docs §11): only while public sign-up is closed — none where nobody says so.</summary>
    public Func<bool> LeversOn { get; init; } = () => false;

    /// <summary>The crowd's names the guests take (docs §12), or null: no guest comes.</summary>
    public BanCaCrowd? Crowd { get; init; }

    /// <summary>The frames the host's bundle reads its own way (<see cref="IBanCaDialect.Wire"/>): its desks' 2002, dragon and seats' avatars.</summary>
    public required IBanCaWire Wire { get; init; }
}

/// <summary>
/// The version of Bắn Cá this host serves (docs/cong/go88/HOP-DONG-BAN-CA.md §0), its portal's (<see cref="IBanCaDialect.GameId"/>): its
/// game id, under which the jackpots are read and seeded and the crowd takes its names. A desk, and a desk's socket, go by their own row's
/// game id, never by this.
/// </summary>
internal sealed record BanCaVersion(short GameId);

/// <summary>Bắn Cá's times on a host (docs/THIET-KE-BAN-CA.md §5, Q10). Tests shorten them; production keeps these.</summary>
/// <param name="SeatHold">How long a seat waits for its desk socket after 1006, and for its player after the socket drops.</param>
/// <param name="SweepEvery">How often every host closes the sessions nobody holds any more.</param>
/// <param name="PreRoll">A new desk's world started this long before it opened: the first player finds the sea already full.</param>
/// <param name="IdleKick">Q10: a seat that has not fired for this long is sent away (2019) and paid back.</param>
internal sealed record BanCaOptions(TimeSpan SeatHold, TimeSpan SweepEvery, TimeSpan PreRoll, TimeSpan IdleKick)
{
    public static BanCaOptions FromConfiguration(IConfiguration configuration) => new(
        TimeSpan.FromMilliseconds(configuration.GetValue("BanCa:SeatHoldMs", 60_000)),
        TimeSpan.FromMilliseconds(configuration.GetValue("BanCa:SweepEveryMs", 10_000)),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMilliseconds(configuration.GetValue("BanCa:IdleKickMs", 300_000)));
}

/// <summary>
/// The lobby socket of one player (docs/HOP-DONG-BAN-CA.md §3), of the version its portal's dialect serves: every 1031 is answered with
/// 1001 then 1007 — one that does not carry the dialect's version tag is told 3000 <c>{code:2}</c> and closed —; 1006 picks a seat,
/// opens the player's session — the whole main balance into its escrow — and hands the desk's ticket (1006), or refuses with
/// 1002 and the code the client has words for (§14). Requests are answered one at a time, in order, off the read loop: the
/// pings never wait behind them.
/// </summary>
internal sealed partial class BanCaLobby(BanCaConnection connection, Session player, IBanCaDialect dialect, string deskUrl, BanCaServices services, ILogger logger)
    : IBanCaProtocol, IBanCaSocket
{
    /// <summary>Requests waiting for their turn. The client sends one 1031 per opening and one 1006 per click: 32 is a flood.</summary>
    private const int QueueCapacity = 32;

    /// <summary>Attempts at a seat another player took between the read and the open (the session's unique seat decides).</summary>
    private const int SeatAttempts = 4;

    /// <summary>
    /// The rooms served: the version's (<see cref="BanCaRules.Rooms"/>) — Thiềm Thừ's normal one, the dragon's and the frog's; Hải Thần's
    /// normal one, the dragon's and the gods'.
    /// </summary>
    private readonly IReadOnlyList<RoomKind> _rooms = BanCaRules.Of(dialect.GameId).Rooms;

    /// <summary>The version's room of the gods (<see cref="RoomBoss.Gods"/>: Hải Thần's room 4), or null: none.</summary>
    private readonly RoomKind? _godsRoom = BanCaRules.Of(dialect.GameId).RoomOf(RoomBoss.Gods);

    private readonly Channel<BanCaRequest> _requests = Channel.CreateBounded<BanCaRequest>(
        new BoundedChannelOptions(QueueCapacity) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });

    public long PlayerId => player.PlayerId;

    public long LoginId => player.LoginId;

    /// <summary>The version this lobby serves: the switch, the ban, the jackpots and the seats it reads are this game id's.</summary>
    public short GameId => dialect.GameId;

    public Closing? OnRequest(BanCaRequest request)
    {
        switch (request.RequestId)
        {
            case BanCaWire.LobbyOpen or BanCaWire.LobbyRoomInfo or BanCaWire.LobbyResume:
                return _requests.Writer.TryWrite(request) ? null : Closing.TooManyRequests;

            default:
                // 1010 (a refresh: nothing to tell), 2052 (sent on the lobby too, gfGameLayer.ts:42-60), and the rest: dropped.
                return null;
        }
    }

    public async Task RunAsync(CancellationToken stop)
    {
        try
        {
            await foreach (var request in _requests.Reader.ReadAllAsync(stop))
            {
                if (request.RequestId == BanCaWire.LobbyOpen && dialect.GameTag is { } tag && request.Text(BanCaWire.GameTagKey) != tag)
                {
                    // Another version's bundle, or none: it would read this version's frames wrong. It stops, as for a stale login.
                    Log.AnotherVersion(logger, player.PlayerId, GameId);
                    connection.Kick(BanCaWire.KickCodes.Unauthenticated, Closing.NoLogin);
                    return;
                }

                JsonObject[] answer;
                try
                {
                    answer = await AnswerAsync(request, stop);
                }
                catch (SessionEndedException)
                {
                    connection.Kick(BanCaWire.KickCodes.Unauthenticated, Closing.NoLogin);
                    return;
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    // An entry whose session may have opened all the same is held and swept back (BanCaSweeper): nothing is lost.
                    var transient = DatabaseWork.IsTransient(ex);
                    if (transient)
                    {
                        Log.Transient(logger, request.RequestId, DatabaseWork.Describe(ex));
                    }
                    else
                    {
                        Log.Failed(logger, request.RequestId, ex);
                    }

                    answer = [BanCaFrames.SystemMessage(transient ? BanCaWire.Codes.ServerUnavailable : BanCaWire.Codes.Failed)];
                }

                if (connection.Send(answer) is { } closing)
                {
                    await connection.CloseAsync(closing);
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The socket ended.
        }
    }

    public void Released() => _requests.Writer.TryComplete();

    public void Kick(int code, Closing closing) => connection.Kick(code, closing);

    public void Close(Closing closing) => _ = connection.CloseAsync(closing);

    /// <summary>The gods' jackpots' labels when they moved (1012), the jackpots' when they moved (1007), and a notice for each pop (1008).</summary>
    public void Jackpots(BanCaJackpotNews news)
    {
        ArgumentNullException.ThrowIfNull(news);
        var frames = new List<JsonObject>();
        if (news.GodsMoved)
        {
            frames.AddRange(dialect.Wire.GodJackpots(BanCaWire.LobbyGodJackpot, news.Gods));
        }

        if (news.Moved)
        {
            frames.Add(dialect.Wire.LobbyJackpots(news.Amounts));
        }

        frames.AddRange(news.Pops.Select(pop => dialect.Wire.JackpotNotice(BanCaWire.LobbyNotify, pop)).OfType<JsonObject>());
        if (frames.Count > 0 && connection.Send([.. frames]) is { } closing)
        {
            _ = connection.CloseAsync(closing);
        }
    }

    private Task<JsonObject[]> AnswerAsync(BanCaRequest request, CancellationToken cancellationToken) => request.RequestId switch
    {
        BanCaWire.LobbyOpen => LoginAsync(cancellationToken),
        BanCaWire.LobbyResume => ResumeAsync(cancellationToken),
        _ => EnterAsync(request.Text("kind"), cancellationToken),
    };

    /// <summary>
    /// 1031 ⇒ 1001 then 1007 (docs §3.1–§3.3): the client waits for 1001 with no limit; 1007 comes before any room. With a room of the
    /// gods (HĐ-B §2.1, §2.2): 1001 carries their jackpots' ceilings, and their labels (1012, one a god) come BEFORE 1007 — 1007 relabels
    /// both gods from what 1012 left (F9/T339/LobbyJackpotHandler1999.js:60-104).
    /// </summary>
    private async Task<JsonObject[]> LoginAsync(CancellationToken cancellationToken)
    {
        var wallet = await WalletAsync(cancellationToken);
        var rooms = await services.Database.BoundedAsync(ct => services.Store.ReadRoomsAsync(GameId, ct), cancellationToken);
        var jackpots = await services.Database.BoundedAsync(ct => services.Store.ReadJackpotsAsync(GameId, ct), cancellationToken);
        var gods = await services.Database.BoundedAsync(ct => services.Store.ReadGodJackpotsAsync(GameId, ct), cancellationToken);
        var lobbyPlayer = new BanCaLobbyPlayer(player.PlayerId, player.DisplayName, dialect.Wire.AvatarOf(player.PlayerId, player.AvatarId), wallet);
        var login = BanCaFrames.LobbyLogin(
            lobbyPlayer,
            services.Time.GetUtcNow().ToUnixTimeMilliseconds(),
            // Only the jackpot history's betIDs (docs §13): the levels of the two jackpot rooms.
            Rooms.Of(rooms, RoomKind.Dragon).Bets,
            DragonBalls.InfoPage(Rooms.Of(rooms, RoomKind.Dragon)));
        return [await WithGodCeilingsAsync(login, cancellationToken), .. dialect.Wire.GodJackpots(BanCaWire.LobbyGodJackpot, gods), dialect.Wire.LobbyJackpots(jackpots)];
    }

    /// <summary>1005: the app shown again in the lobby (CC/r054/gfLobbyLayer.ts:95-97) — the wallet, read again; the gods' ceilings as 1001's.</summary>
    private async Task<JsonObject[]> ResumeAsync(CancellationToken cancellationToken)
    {
        var rooms = await services.Database.BoundedAsync(ct => services.Store.ReadRoomsAsync(GameId, ct), cancellationToken);
        return [await WithGodCeilingsAsync(BanCaFrames.LobbyResume(await WalletAsync(cancellationToken), DragonBalls.InfoPage(Rooms.Of(rooms, RoomKind.Dragon))), cancellationToken)];
    }

    /// <summary>The frame with the room of the gods' ceilings (<see cref="IBanCaWire.WithGodCeilings"/>); as it is without such a room.</summary>
    private async Task<JsonObject> WithGodCeilingsAsync(JsonObject frame, CancellationToken cancellationToken)
    {
        if (_godsRoom is not { } room)
        {
            return frame;
        }

        var pots = await services.Database.BoundedAsync(ct => services.Store.ReadPotsAsync(GameId, room, ct), cancellationToken);
        return dialect.Wire.WithGodCeilings(frame, pots);
    }

    /// <summary>
    /// 1006 <c>{kind}</c> (docs §3.4, THIET-KE §5.1): a room served now, the game open, a seat at the fullest desk of the room
    /// that has one (or a new desk), the session opened there with a new ticket. A sitting of the player still open — another
    /// page's, or one its own page left behind — is closed and paid back first: one session per player.
    /// </summary>
    private async Task<JsonObject[]> EnterAsync(string? kind, CancellationToken cancellationToken)
    {
        if (!Rooms.TryParse(kind ?? string.Empty, out var room) || !_rooms.Contains(room))
        {
            return [BanCaFrames.SystemMessage(BanCaWire.Codes.NoSuchRoom)];
        }

        if (await services.Database.BoundedAsync(ct => services.Switches.ReadAsync(GameId, ct), cancellationToken) is not { Open: true })
        {
            return [BanCaFrames.SystemMessage(BanCaWire.Codes.Maintenance)];
        }

        // Banned from the game by the admin (gate G6): no session opened, no money bought in; the lobby's maintenance popup.
        if (services.Banned(player.PlayerId, GameId) is not null)
        {
            return [BanCaFrames.SystemMessage(BanCaWire.Codes.Maintenance)];
        }

        var rules = Rooms.Of(await services.Database.BoundedAsync(ct => services.Store.ReadRoomsAsync(GameId, ct), cancellationToken), room);
        if (await services.Database.BoundedAsync(ct => services.Store.FindOpenAsync(player.PlayerId, ct), cancellationToken) is { } open)
        {
            var closed = await services.Database.BoundedAsync(ct => services.Store.CloseAsync(open.Id, ct), cancellationToken);
            Log.ClosedOnEntry(logger, open.Id, closed.CashedOut);
        }

        for (var attempt = 0; attempt < SeatAttempts; attempt++)
        {
            if (await services.Database.BoundedAsync(ct => services.Store.FindSeatAsync(GameId, room, ct), cancellationToken) is not { } place)
            {
                var desk = await services.Database.BoundedAsync(ct => services.Store.OpenDeskAsync(GameId, room, NewSeed(), services.Options.PreRoll, ct), cancellationToken);
                place = (desk.Id, 0);
            }

            var (deskId, seat) = place;
            var ticket = BanCaCredential.NewTicket();
            var request = new BanCaOpenRequest(player.PlayerId, player.LoginId, deskId, seat, rules.LeastBet, BanCaCredential.HashOf(ticket), services.Options.SeatHold);
            var opened = await services.Database.BoundedAsync(ct => services.Store.OpenAsync(request, ct), cancellationToken);
            switch (opened.Refusal)
            {
                case BanCaOpenRefusal.None:
                    Log.Entered(logger, player.PlayerId, opened.Session!.SessionId, deskId, seat, opened.Session.BuyIn);
                    return [BanCaFrames.RoomInfo(deskUrl, ticket, (int)room)];
                case BanCaOpenRefusal.SeatTaken:
                    continue;
                case BanCaOpenRefusal.InsufficientFunds:
                    return [BanCaFrames.SystemMessage(BanCaWire.Codes.NotEnoughToEnter)];
                case BanCaOpenRefusal.Closed:
                    return [BanCaFrames.SystemMessage(BanCaWire.Codes.Maintenance)];
                case BanCaOpenRefusal.AlreadyOpen:
                    // Another page of the player entered at this very moment: that one stands.
                    return [BanCaFrames.SystemMessage(BanCaWire.Codes.Failed)];
                case BanCaOpenRefusal.SessionEnded:
                    throw new SessionEndedException();
                default:
                    throw new InvalidOperationException($"Unknown refusal {opened.Refusal}.");
            }
        }

        return [BanCaFrames.SystemMessage(BanCaWire.Codes.RoomFull)];
    }

    /// <summary>The main balance as the ledger holds it; never a default (rule 20).</summary>
    private async Task<long> WalletAsync(CancellationToken cancellationToken)
    {
        var balances = await services.Database.BoundedAsync(ct => services.Ledger.ReadPlayerBalancesAsync([player.PlayerId], ct), cancellationToken);
        foreach (var balance in balances)
        {
            if (balance.PlayerId == player.PlayerId)
            {
                return balance.Gold;
            }
        }

        throw new InvalidOperationException($"Player {player.PlayerId} has no balances.");
    }

    /// <summary>A desk's world seed: 64 bits of the cryptographic generator (it decides no money, docs §2.4).</summary>
    private static long NewSeed() => BitConverter.ToInt64(RandomNumberGenerator.GetBytes(sizeof(long)));

    private sealed class SessionEndedException : Exception;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Bắn Cá: player {PlayerId} sat at desk {DeskId} seat {Seat} (session {SessionId}, {BuyIn} into its escrow)")]
        public static partial void Entered(ILogger logger, long playerId, long sessionId, long deskId, short seat, long buyIn);

        [LoggerMessage(Level = LogLevel.Information, Message = "Bắn Cá: session {SessionId}, still open at a new entry, closed and paid back {CashedOut}")]
        public static partial void ClosedOnEntry(ILogger logger, long sessionId, long cashedOut);

        [LoggerMessage(Level = LogLevel.Information, Message = "Bắn Cá: player {PlayerId}'s lobby opened without the tag of version {GameId}, told 3000 and closed")]
        public static partial void AnotherVersion(ILogger logger, long playerId, short gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Bắn Cá lobby request {RequestId} failed for a passing reason, answered 105: {Reason}")]
        public static partial void Transient(ILogger logger, int requestId, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bắn Cá lobby request {RequestId} failed, answered 300")]
        public static partial void Failed(ILogger logger, int requestId, Exception exception);
    }
}

/// <summary>
/// A socket refused after its upgrade: 3000 <c>{code}</c>, then closed — the client leaves for good. Refused at the upgrade
/// instead, the client would count it a network error and try five times (docs/THIET-KE-BAN-CA.md §4).
/// </summary>
internal sealed class BanCaRefusal(BanCaConnection connection, int code, Closing closing) : IBanCaProtocol
{
    public Closing? OnRequest(BanCaRequest request) => null;

    public Task RunAsync(CancellationToken stop)
    {
        connection.Kick(code, closing);
        return Task.CompletedTask;
    }

    public void Released()
    {
    }
}
