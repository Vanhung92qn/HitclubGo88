using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.Tables;
using Platform.GameHost.Realtime.Dialects;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// The game host as it runs — its endpoint, its sockets' read, work and write loops, its database door — with card
/// tables behind its sockets: the frame's core over the fake store (<see cref="TableBench"/>), or tables a test scripts
/// (<see cref="ScriptedRooms"/>). Identity, ledger and bus are fakes and time moves by hand, as in SocketProtocolTests,
/// whose host this is a sibling of: nothing here waits on real time for what it asserts.
/// </summary>
internal sealed class RoomHost : WebApplicationFactory<Program>
{
    /// <summary>What a player is funded with before its first socket: enough for any toy table.</summary>
    public const long Funds = 1_000_000;

    private readonly bool _tables;
    private readonly bool _tiles;
    private readonly IReadOnlyList<IHouseRoomGame> _houses;
    private readonly IReadOnlyList<HousePath> _housePaths;
    private readonly IReadOnlyList<ITableGame>? _games;
    private MeterRecorder? _realtime;

    /// <param name="scripted">Tables the test scripts, in place of the frame's own.</param>
    /// <param name="tables">False: a host that holds no card table, as every host was before them.</param>
    /// <param name="tiles">
    /// True: the lobby answers the table list, the tiles and the new tables as a host that holds tables does
    /// (<see cref="LobbyTables"/>) — for the two toy games, as table server 1, with <see cref="Serving"/>,
    /// <see cref="Door"/> and the bench's book as the test sets them.
    /// </param>
    /// <param name="houses">House-banked games the host registers (docs/HOP-DONG-PHONG-NHA.md), each a script of the test's.</param>
    /// <param name="housePaths">The paths of house rooms only the host serves.</param>
    /// <param name="games">The games of the host's tables — the bench's and the lobby's: the two toy games, unless a test brings its own.</param>
    public RoomHost(
        ScriptedRooms? scripted = null,
        bool tables = true,
        bool tiles = false,
        IReadOnlyList<IHouseRoomGame>? houses = null,
        IReadOnlyList<HousePath>? housePaths = null,
        IReadOnlyList<ITableGame>? games = null)
    {
        _tables = tables;
        _tiles = tiles;
        _houses = houses ?? [];
        _housePaths = housePaths ?? [];
        _games = games;
        Scripted = scripted;
        Bench = new TableBench(Clock, games);
        Ledger = new RoomLedger(Bench.Store);
    }

    public StagedClock Clock { get; } = new(new DateTimeOffset(2026, 10, 10, 9, 0, 0, TimeSpan.Zero));

    public TableBench Bench { get; }

    public ScriptedRooms? Scripted { get; }

    public ScriptedDoor Door { get; } = new();

    /// <summary>The slots and the games' switches as the lobby reads them (with <c>tiles</c>).</summary>
    public ScriptedServing Serving { get; } = new();

    /// <summary>The games' switches as the house games read them: none has a row until the test sets one.</summary>
    public ScriptedSwitches Switches { get; } = new();

    public FakeRestrictionStore Restrictions { get; } = new();


    public RoomIdentity Identity { get; } = new();

    public RoomLedger Ledger { get; }

    public RoomBus Bus { get; } = new();

    public RoomLogs Logs { get; } = new();

    /// <summary>The gateway's own meters, every measurement since the host started.</summary>
    public MeterRecorder Realtime => _realtime ?? throw new InvalidOperationException("The host has not started.");

    public DatabaseGate Gate => Services.GetRequiredService<DatabaseGate>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<RoomHost> StartAsync(
        ScriptedRooms? scripted = null,
        bool tables = true,
        bool tiles = false,
        IReadOnlyList<IHouseRoomGame>? houses = null,
        IReadOnlyList<HousePath>? housePaths = null,
        IReadOnlyList<ITableGame>? games = null)
    {
        var host = new RoomHost(scripted, tables, tiles, houses, housePaths, games);
        host._realtime = new MeterRecorder(host.Services.GetRequiredService<RealtimeMetrics>().Meter);
        await host.Bench.ReadyAsync();
        return host;
    }

    /// <summary>
    /// A socket of <paramref name="playerId"/>, opened and nothing more: on the path of the table server this host is
    /// (<see cref="TableWorld.Host"/>, slot 1) — where a page opens its socket to sit at a table — or, when
    /// <paramref name="lobby"/>, on the lobby's. The player has funds from here on.
    /// </summary>
    public Task<RoomClient> ConnectAsync(long playerId, bool json = false, bool lobby = false) =>
        OpenAsync((lobby ? "cardgame" : "cardgame-s1") + (json ? "-json" : ""), playerId, json);

    /// <summary>A socket of <paramref name="playerId"/> on the path <c>/ws/<paramref name="endpoint"/></c>, opened and nothing more.</summary>
    public async Task<RoomClient> OpenAsync(string endpoint, long playerId, bool json = false)
    {
        Fund(playerId);
        var socket = await Server.CreateWebSocketClient().ConnectAsync(new Uri(Server.BaseAddress, $"/ws/{endpoint}?token=ws_fake"), Ct);
        return new RoomClient(socket, json, playerId);
    }

    /// <summary>A socket of <paramref name="playerId"/> whose card-game zone is logged in: the answer, cmd 100 and cmd 104 read.</summary>
    public async Task<RoomClient> LogInAsync(long playerId, bool json = false, long? loginId = null, bool lobby = false)
    {
        var client = await ConnectAsync(playerId, json, lobby);
        await LogInAsync(client, loginId: loginId);
        return client;
    }

    /// <summary>The zone logs in on a socket that is open: the body of its cmd 100.</summary>
    public static async Task<JsonObject> LogInAsync(RoomClient client, long? playerId = null, long? loginId = null)
    {
        await client.SendAsync(ClientFrames.LogIn(TableWire.Zone, RoomIdentity.Signature(playerId ?? client.PlayerId, loginId)));
        Assert.Equal("[1,true]", (await client.NextAsync()).ToJsonString());
        var info = await client.NextAsync(TableWire.UserInfo);
        await client.NextAsync(104);
        return info;
    }

    /// <summary>A logged-in socket joins <paramref name="roomId"/> and is accepted: the table's own id, with the snapshot that follows read.</summary>
    public static async Task<long> JoinAsync(RoomClient client, long roomId)
    {
        await client.SendAsync(ClientFrames.Join(roomId));
        var answer = await client.NextAsync();
        Assert.True(answer.Count == 5 && (long)answer[0]! == 3 && (bool)answer[1]!, $"Expected a join accepted, got {answer.ToJsonString()}.");
        await client.NextAsync(TableWire.Snapshot);
        return (long)answer[3]!;
    }

    /// <summary>A player logs in and joins a scripted table: its socket, the binding the script made for it, and the watch the gateway made.</summary>
    public async Task<(RoomClient Client, RoomBinding Binding, SeatWatch Watch)> BindAsync(ScriptedRooms rooms, long playerId, long roomId, bool json, int seat = 0)
    {
        var client = await LogInAsync(playerId, json);
        var before = rooms.Bound.Count;
        var scripted = rooms.OnJoin;
        if (scripted is null && seat != 0)
        {
            rooms.OnJoin = (request, _) => ValueTask.FromResult<RoomJoin>(rooms.Accept(request, seat: seat));
        }

        await client.SendAsync(ClientFrames.Join(roomId));
        var answer = await client.NextAsync();
        rooms.OnJoin = scripted;
        Assert.True((long)answer[0]! == 3 && (bool)answer[1]!, $"Expected a join accepted, got {answer.ToJsonString()}.");
        Assert.Equal(before + 1, rooms.Bound.Count);
        return (client, rooms.Bound.Last(), Assert.IsType<SeatWatch>(rooms.Joins.Last().Watch));
    }

    /// <summary>A player logs in and sits down in the pool of <paramref name="gameId"/>: its socket, and the table it was given.</summary>
    public async Task<(RoomClient Client, long TableId)> SitAsync(long playerId, int gameId, bool json = false, int seats = 2)
    {
        var client = await LogInAsync(playerId, json);
        return (client, await JoinAsync(client, TableBench.Pool(gameId, seats)));
    }

    /// <summary>
    /// Two players sit down at a table of two of <paramref name="gameId"/>, the guest says "ready", the owner starts, and
    /// every frame of that — the private ones of the deal among them — has reached its socket.
    /// </summary>
    public async Task<TableRound> RoundAsync(int gameId, long ownerId, long guestId, bool json)
    {
        var (owner, tableId) = await SitAsync(ownerId, gameId, json);
        var (guest, same) = await SitAsync(guestId, gameId, json);
        Assert.Equal(tableId, same);
        PastQuiet();
        await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await SettleAsync(guest, owner);
        await owner.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await SettleAsync(owner, guest);
        var dealt = gameId == LowCardPays.Id ? LowCardPays.Hand : TakeTurns.Secret;
        Assert.True(owner.Of(dealt).Count == 1 && guest.Of(dealt).Count == 1, $"No round was dealt: the owner read {owner.Trail}, the guest {guest.Trail}.");
        return new TableRound(tableId, owner, guest);
    }

    /// <summary>
    /// The client's socket is gone, and the host knows: its session ended, its table was told and has taken it in.
    /// </summary>
    public async Task GoneAsync(RoomClient client)
    {
        var open = Realtime.Sum("realtime.sockets");
        client.Dispose();
        await StagedClock.InRealTimeAsync(() => Realtime.Sum("realtime.sockets") == open - 1, () => "The socket never ended.");
        await Bench.QuietAsync();
    }

    public void Fund(long playerId)
    {
        if (!_funded.Add(playerId))
        {
            return;
        }

        Bench.Store.Fund(playerId, Funds);
    }

    private readonly HashSet<long> _funded = [];

    /// <summary>The quiet of every snapshot told so far is over: what the tables told since reaches its sockets.</summary>
    public void PastQuiet() => Clock.Advance(TablePolicy.Default.SnapshotQuiet + TimeSpan.FromMilliseconds(2));

    /// <summary>
    /// Everything that was sent has had its effect: each socket's work loop took what the client sent, the tables handled
    /// it, and each socket's work loop sent what the tables told. What every client was sent by now is in its
    /// <see cref="RoomClient.Seen"/>.
    /// </summary>
    public async Task SettleAsync(params RoomClient[] clients)
    {
        foreach (var client in clients)
        {
            await client.FlushAsync();
        }

        await Bench.QuietAsync();
        foreach (var client in clients)
        {
            await client.FlushAsync();
        }
    }

    /// <summary>The login of a player ended somewhere: every socket of it is kicked, as the bus tells them.</summary>
    public async Task KickAsync(long playerId, LoginEnd reason = LoginEnd.SignedOut)
    {
        var login = RoomIdentity.LoginOf(playerId);
        Identity.Ended[login] = reason;
        await Bus.DeliverAsync(new LoginsEnded([login], reason));
    }

    /// <summary>The host's stop drains its sockets over a window of its clock (SocketDrain): the clock moves while it stops.</summary>
    public override async ValueTask DisposeAsync()
    {
        using var moving = new CancellationTokenSource();
        var mover = MoveClockAsync(moving.Token);
        try
        {
            await base.DisposeAsync();
        }
        finally
        {
            await moving.CancelAsync();
            await mover;
            _realtime?.Dispose();
            await Bench.DisposeAsync();
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Platform", "Host=unused.invalid;Database=unused;Username=unused");
        builder.UseSetting("Identity:SignupGrant", "10000000");
        builder.ConfigureLogging(logging =>
        {
            logging.AddProvider(Logs);
            logging.AddFilter<RoomLogs>(null, LogLevel.Error);
            logging.AddFilter<RoomLogs>(typeof(SocketSession).FullName, LogLevel.Debug);
        });
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<Platform.Infrastructure.Hosting.IPortalStampReader>(new OriginalPortalStamp());
            services.AddSingleton<IIdentityService>(Identity);
            services.AddSingleton<Platform.Infrastructure.Identity.IPlayerRestrictionStore>(Restrictions);
            services.AddSingleton<ILedgerAccounts>(Ledger);
            services.AddSingleton<Platform.Infrastructure.Lobby.ILobbyBadges>(new NoLobbyBadges());
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton(RetryJitter.None);
            services.AddSingleton<IClusterBus>(Bus);
            services.AddNoXocDia();
            services.AddSingleton<ITaiXiuRoundStore>(new NoTaiXiuRounds());
            services.AddSingleton<ITaiXiuChat>(new NoTaiXiuChat());
            services.AddNoBauCua();
            if (_tables)
            {
                services.AddSingleton(new RoomServices(Scripted is null ? Bench.Rooms : Scripted, Bench.Book, Door));
            }

            // The games' switches as the test sets them: a game without an entry has no row, so the classic Bầu Cua's room is
            // shown closed.
            services.AddSingleton<IGameSwitches>(Switches);

            // A test that brings house games and paths has them as the host's only ones: the production ones Program.cs
            // registers (the classic Bầu Cua and its ws_bc, the classic Xóc Đĩa) are taken out, as the scripted games take their gids.
            if (_houses.Count > 0 || _housePaths.Count > 0)
            {
                services.RemoveAll<IHouseRoomGame>();
                services.RemoveAll<HousePath>();
                foreach (var house in _houses)
                {
                    services.AddSingleton(house);
                }

                foreach (var path in _housePaths)
                {
                    services.AddSingleton(path);
                }
            }

            if (_tiles)
            {
                services.AddSingleton(provider => new LobbyTables(
                    TableWorld.Host.Slot,
                    Serving,
                    provider.GetRequiredService<RoomServices>(),
                    _games ?? [new LowCardPays(), new TakeTurns()],
                    provider.GetRequiredService<DatabaseWork>(),
                    provider.GetRequiredService<RealtimeMetrics>(),
                    Clock,
                    Logs));
            }
        });
    }

    private async Task MoveClockAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                Clock.Advance(TimeSpan.FromMilliseconds(500));
                await Task.Delay(5, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The host stopped.
        }
    }
}

/// <summary>
/// ONE session built without a host, on a table server's path (or the lobby's), over a socket in memory — its read, work
/// and write loops as a host runs them, started with no synchronization context: what a socket is met with on a slot's
/// path is decided by the session, and the endpoint's part of it (which path names which slot) is another step's.
/// </summary>
internal sealed class DirectSocket : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop;
    private readonly WebSocket _server;
    private readonly Task _run;

    private DirectSocket(RoomClient client, WebSocket server, SocketSession session, CancellationTokenSource stop, Task run)
    {
        Client = client;
        Session = session;
        _server = server;
        _stop = stop;
        _run = run;
    }

    public RoomClient Client { get; }

    public SocketSession Session { get; }

    public static DirectSocket Open(
        StagedClock clock, IIdentityService identity, ILedgerAccounts ledger, RoomServices rooms, int? slot, long playerId, ILogger logger, bool json = false)
    {
        var (server, client) = SocketPair.Create();
        var session = new SocketSession(server, identity, new SocketRegistry(), clock, logger, SocketServices.Standalone(SunwinSocketDialect.Instance, ledger, clock, rooms), slot);
        var stop = new CancellationTokenSource();

        // As a host runs it: on the pool, under no synchronization context of the test's.
        return new DirectSocket(new RoomClient(client, json, playerId), server, session, stop, Task.Run(() => session.RunAsync(stop.Token)));
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        Client.Dispose();
        try
        {
            await _run.WaitAsync(TimeSpan.FromSeconds(15));
        }
        catch (Exception ended) when (ended is OperationCanceledException or WebSocketException or IOException)
        {
            // The session ended with its socket.
        }

        _server.Dispose();
        _stop.Dispose();
    }
}

/// <summary>A round under way at a table of two: the table's own id, and the sockets of its two seats.</summary>
internal sealed record TableRound(long TableId, RoomClient Owner, RoomClient Guest);

/// <summary>
/// Sessions built without a host over the frame's core, each on the path a test gives it — a table server's slot, or the
/// lobby's — with the table host's door as the test sets it. Time moves by hand.
/// </summary>
internal sealed class SlotBench : IAsyncDisposable
{
    private readonly List<DirectSocket> _sockets = [];
    private readonly HashSet<long> _funded = [];

    private SlotBench()
    {
        Tables = new TableBench(Clock);
        Ledger = new RoomLedger(Tables.Store);
    }

    public StagedClock Clock { get; } = new(new DateTimeOffset(2026, 10, 10, 9, 0, 0, TimeSpan.Zero));

    public TableBench Tables { get; }

    public ScriptedDoor Door { get; } = new();

    public RoomIdentity Identity { get; } = new();

    public RoomLedger Ledger { get; }

    public RoomLogs Logs { get; } = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<SlotBench> StartAsync()
    {
        var bench = new SlotBench();
        await bench.Tables.ReadyAsync();
        return bench;
    }

    /// <summary>A socket of <paramref name="playerId"/> on the path of <paramref name="slot"/> (null: the lobby's), opened and nothing more.</summary>
    public DirectSocket Open(int? slot, long playerId, bool json)
    {
        Fund(playerId);
        var socket = DirectSocket.Open(Clock, Identity, Ledger, new RoomServices(Tables.Rooms, Tables.Book, Door), slot, playerId, Logs, json);
        _sockets.Add(socket);
        return socket;
    }

    /// <summary>A player with a seat at a table of this host, bound to no socket of the test: seated as a join seats it.</summary>
    /// <remarks>
    /// From here on the tables sleep on the clock by themselves — a reservation's deadline, a waiting table's look at its
    /// seats every few seconds — and the count of loops asleep (<see cref="StagedClock.AsleepAsync"/>) is no longer the
    /// test's sockets' own: a test that moves the clock a step at a time, each once ITS loop sleeps, does so before it
    /// seats anybody (T-17).
    /// </remarks>
    public async Task<RoomJoin.Joined> SeatAsync(long playerId)
    {
        Fund(playerId);
        var request = new RoomJoinRequest(RoomIdentity.SessionOf(playerId), TableBench.Pool(LowCardPays.Id), new RecordingWatch(Clock));

        // As a socket's work loop calls it: under no synchronization context of the test's.
        return Assert.IsType<RoomJoin.Joined>(await Task.Run(() => Tables.Rooms.JoinAsync(request, Ct).AsTask(), Ct));
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var socket in _sockets)
        {
            await socket.DisposeAsync();
        }

        await Tables.DisposeAsync();
    }

    private void Fund(long playerId)
    {
        if (_funded.Add(playerId))
        {
            Tables.Store.Fund(playerId, RoomHost.Funds);
        }
    }
}
