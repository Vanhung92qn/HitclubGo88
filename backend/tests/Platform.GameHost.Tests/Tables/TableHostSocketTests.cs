using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.GameHost.Tests.TienLen;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using static Platform.GameHost.Tests.TienLen.TestCards;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// THE GAME HOST WITH ITS TABLES SWITCHED ON, as it runs (the thin slice, step P6.L): the program's own registration
/// (<c>AddCardTables</c>), its endpoint, each socket's read, work and write loops, the gateway's room frames, the host of
/// the slot and its loops, the frame's core and the real Tiến Lên game — two sockets on the slot's own path
/// (<c>/ws/cardgame-s1</c>, where a seat is taken) play one whole round. Below seam 1
/// is the fake store, and the slot's claim and sweep are scripted: the same slice over PostgreSQL is
/// <see cref="TableHostOnPostgresTests"/>. Identity, ledger and bus are fakes and time moves by hand, as in the
/// gateway's own host tests (<see cref="RoomHost"/>), whose sibling this is.
/// </summary>
public sealed class TableHostSocketTests
{
    private const long Stake = 100;
    private const long Funds = 1_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_host_without_the_switch_holds_nothing_of_the_tables()
    {
        // The program calls AddCardTables on every host; without Tables:Slot it adds nothing. (What such a host does
        // with a room frame — ignores it, as before the tables came — is the gateway's test, on this same program.)
        await using var host = await RoomHost.StartAsync(tables: false);

        Assert.Null(host.Services.GetService<RoomServices>());
        Assert.Null(host.Services.GetService<TableHost>());
        Assert.Null(host.Services.GetService<TableHostOptions>());
        Assert.Null(host.Services.GetService<ITableMoney>());
        Assert.DoesNotContain(host.Services.GetServices<IDrainParticipant>(), participant => participant is TableHost);
        Assert.DoesNotContain(host.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>(), service => service is TableHost);
    }

    [Fact]
    public async Task With_the_switch_two_sockets_sit_down_play_one_whole_round_of_Tien_Len_are_paid_and_leave_and_the_host_stops_clean()
    {
        await using var host = new SliceHost();
        host.Dealing.Plan(DealOf(
            firstSeat: 0,
            "3c 4c 5c 6c 7c 8c 9c 10c Jc 3s 9s 10s Qs",
            "3h 4h 5h 6h 7h 8h 9h 10h Jh Ks Kc Kd Kh"));
        var tables = await host.OpenAsync();
        using var owner = await host.LogInAsync(1001, json: false);
        using var guest = await host.LogInAsync(1002, json: true);

        // A tile of the lobby names a pool: the first player opens a table of two, the second is matched to it.
        var pool = new PoolNumber(TienLenWire.GameId, StakeIndex: 0, Seats: 2, CreateNew: false).Encode();
        var tableId = await SliceHost.JoinAsync(owner, pool);
        Assert.Equal(tableId, await SliceHost.JoinAsync(guest, pool));
        host.PastQuiet();

        // The guest says ready, the owner starts: the hold, then thirteen cards each — each socket its own, and no other's.
        await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(tableId, guest, owner);
        await owner.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(tableId, owner, guest);
        var round = Assert.Single(host.Store.Rounds);
        Assert.Equal((100 * Stake, 100 * Stake), (host.Store.StackOf(1001), host.Store.StackOf(1002)));
        Assert.Equal(Codes("3c 4c 5c 6c 7c 8c 9c 10c Jc 3s 9s 10s Qs").Order(), Hand(owner).Order());
        Assert.Equal(Codes("3h 4h 5h 6h 7h 8h 9h 10h Jh Ks Kc Kd Kh").Order(), Hand(guest).Order());

        // The round, move for move, through the sockets: a straight, a higher one, a pass, four kings — and it is over.
        (RoomClient Seat, string? Cards)[] moves =
        [
            (owner, "3c 4c 5c 6c 7c 8c 9c 10c Jc"), (guest, "3h 4h 5h 6h 7h 8h 9h 10h Jh"), (owner, null), (guest, "Ks Kc Kd Kh"),
        ];
        foreach (var (seat, cards) in moves)
        {
            await seat.SendAsync(ClientFrames.Room(tableId, cards is null ? TienLenWire.Pass : TienLenWire.Play, cards is null ? Pass() : Play(cards)));
            await host.SettleAsync(tableId, owner, guest);
        }

        // Settled: the owner owes its four cards, the guest collects them less the rake — and each socket read it.
        Assert.Equal(CardRoundStatus.Settled, host.Store.StatusOf(round));
        Assert.Equal((Funds - (4 * Stake), 0L), (host.Store.MainOf(1001), host.Store.StackOf(1001)));
        Assert.Equal((Funds + (4 * Stake) - 8, 0L), (host.Store.MainOf(1002), host.Store.StackOf(1002)));
        Assert.Equal((8L, 2 * Funds), (host.Store.HouseRake, host.Store.Total));
        foreach (var seat in new[] { owner, guest })
        {
            var result = Assert.Single(seat.Of(TienLenWire.Finish));
            Assert.Equal(("1002", Funds + (4 * Stake) - 8), ((string)result["fP"]!["uid"]!, (long)result["fP"]!["m"]!));
            Assert.Equal(("1001", Funds - (4 * Stake)), ((string)result["ps"]![0]!["uid"]!, (long)result["ps"]![0]!["m"]!));
        }

        // The result phase over, both leave: the table closes, and the registry writer — the host's own loop — ends
        // their rows and closes the table's.
        host.Clock.Advance(TienLenClock.ResultPhase);
        await host.SettleAsync(tableId, owner, guest);
        foreach (var seat in new[] { owner, guest })
        {
            await seat.SendAsync(ClientFrames.Leave(tableId));
            await seat.FlushAsync();
            Assert.Equal("""[4,true,0,0,0,""]""", Assert.Single(seat.OfType(TableWire.LeaveRoomResponse)).ToJsonString());
        }

        await StagedClock.InRealTimeAsync(
            () => host.Store.OpenSeats == 0 && !host.Store.TableIsOpen(tableId) && tables.Directory.Count == 0,
            () => "The seats' rows and the table's were never written, or the host still holds the table.");
        Assert.Equal(["claim", "sweep", "mark"], host.Slots.Calls);
        Assert.Empty(host.Logs.Errors);
    }

    [Fact]
    public async Task A_host_that_stops_in_mid_round_voids_the_round_tells_its_seats_and_writes_its_book_before_it_closes_their_sockets()
    {
        await using var host = new SliceHost();
        host.Dealing.Plan(DealWith(firstSeat: 0, (0, "3s 4s"), (1, "5s 6s")));
        var tables = await host.OpenAsync();
        using var owner = await host.LogInAsync(1001, json: false);
        using var guest = await host.LogInAsync(1002, json: false);
        var pool = new PoolNumber(TienLenWire.GameId, StakeIndex: 0, Seats: 2, CreateNew: false).Encode();
        var tableId = await SliceHost.JoinAsync(owner, pool);
        await SliceHost.JoinAsync(guest, pool);
        host.PastQuiet();
        await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(tableId, guest, owner);
        await owner.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(tableId, owner, guest);
        var round = Assert.Single(host.Store.Rounds);

        // SIGTERM: the host drains. The tables' part comes before any socket is closed.
        await host.DisposeAsync();

        Assert.Equal((CardRoundStatus.Voided, VoidReason.Stop), (host.Store.StatusOf(round), host.Store.VoidReasonOf(round)));
        Assert.Equal((Funds, 0L, Funds, 0L), (host.Store.MainOf(1001), host.Store.StackOf(1001), host.Store.MainOf(1002), host.Store.StackOf(1002)));
        Assert.Equal(0, host.Store.OpenSeats);
        Assert.False(host.Store.TableIsOpen(tableId));
        Assert.Equal(0, tables.Directory.Count);

        // Each seat read why — a leave frame with the words of a void that committed — and then its socket was closed.
        foreach (var seat in new[] { owner, guest })
        {
            var (status, _) = await seat.ClosedAsync();
            Assert.Equal((System.Net.WebSockets.WebSocketCloseStatus)1012, status);
            Assert.Equal(TableWords.RoundVoidedByFault, (string)Assert.Single(seat.OfType(TableWire.LeaveRoomResponse))[5]!);
        }
    }

    /// <summary>The thirteen cards a socket was dealt: the <c>cs</c> of its 250.</summary>
    private static int[] Hand(RoomClient client) => [.. Assert.Single(client.Of(TienLenWire.Deal))["cs"]!.AsArray().Select(card => (int)(long)card!)];

    /// <summary>
    /// The real game host on an in-memory server with <c>Tables:Slot</c> set: everything the program registers, with the
    /// fake store below seam 1, the slot's claim and sweep scripted, the game's switch open, and the deals a test plans.
    /// </summary>
    private sealed class SliceHost : WebApplicationFactory<Program>
    {
        private readonly HashSet<long> _funded = [];
        private bool _disposed;

        public SliceHost()
        {
            Store = new FakeTableStore(Clock);
            Slots = new ScriptedSlots(Store);
            Ledger = new RoomLedger(Store);
            Switches.Open[TienLenWire.GameId] = true;
        }

        public StagedClock Clock { get; } = new(new DateTimeOffset(2026, 10, 11, 9, 0, 0, TimeSpan.Zero));

        public FakeTableStore Store { get; }

        public ScriptedSlots Slots { get; }

        public ScriptedSwitches Switches { get; } = new();

        public DealingSource Dealing { get; } = new();

        public FakeRestrictionStore Restrictions { get; } = new();


        public RoomIdentity Identity { get; } = new();

        public RoomLedger Ledger { get; }

        public RoomBus Bus { get; } = new();

        public RoomLogs Logs { get; } = new();

        /// <summary>The host is up and its slot is swept: the tables it serves.</summary>
        public async Task<ServedTables> OpenAsync()
        {
            var tables = Services.GetRequiredService<TableHost>();
            await StagedClock.InRealTimeAsync(() => tables.Serving is not null, () => "The slot's door never opened.");
            await StagedClock.InRealTimeAsync(() => Services.GetRequiredService<TableServices>().RoundIds.Left > 0, () => "The pool of round ids was never filled.");
            return tables.Serving!;
        }

        public async Task<RoomClient> LogInAsync(long playerId, bool json)
        {
            if (_funded.Add(playerId))
            {
                Store.Fund(playerId, Funds);
            }

            // The slot's own path: a seat is taken through it alone (the lobby's path reads where a player stands).
            var socket = await Server.CreateWebSocketClient().ConnectAsync(new Uri(Server.BaseAddress, (json ? "/ws/cardgame-s1-json" : "/ws/cardgame-s1") + "?token=ws_fake"), Ct);
            var client = new RoomClient(socket, json, playerId);
            await RoomHost.LogInAsync(client);
            return client;
        }

        public static Task<long> JoinAsync(RoomClient client, long roomId) => RoomHost.JoinAsync(client, roomId);

        /// <summary>The quiet of every snapshot told so far is over.</summary>
        public void PastQuiet() => Clock.Advance(TablePolicy.Default.SnapshotQuiet + TimeSpan.FromMilliseconds(2));

        /// <summary>
        /// Everything that was sent has had its effect: each socket's work loop took what its client sent, the table
        /// handled it, and each socket's work loop sent what the table told.
        /// </summary>
        public async Task SettleAsync(long tableId, params RoomClient[] clients)
        {
            foreach (var client in clients)
            {
                await client.FlushAsync();
            }

            var directory = Services.GetRequiredService<TableHost>().Serving!.Directory;
            await StagedClock.InRealTimeAsync(() => directory.Find(tableId) is null or { Idle: true }, () => "The table never came to rest.");
            foreach (var client in clients)
            {
                await client.FlushAsync();
            }
        }

        /// <summary>The host's stop drains over a window of its clock: the clock moves while it stops. Once.</summary>
        public override async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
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
            }
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", "Host=unused.invalid;Database=unused;Username=unused");
            builder.UseSetting("Identity:SignupGrant", "10000000");
            builder.UseSetting(TableHostOptions.SlotKey, "1");
            builder.ConfigureLogging(logging =>
            {
                logging.AddProvider(Logs);
                logging.AddFilter<RoomLogs>(null, LogLevel.Error);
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

                // Below seam 1, in place of the store on PostgreSQL: the last registration is the one resolved.
                services.AddSingleton<ITableMoney>(Store);
                services.AddSingleton<ISeatRegistry>(Store);
                services.AddKeyedSingleton<ISeatRegistry>(Platform.GameHost.Games.CardTableHosting.StandingKey, Store);
                services.AddSingleton<ITableSlots>(Slots);
                services.AddKeyedSingleton<ITableSlots>(Platform.GameHost.Games.CardTableHosting.HeartbeatKey, Slots);
                services.AddSingleton<IGameSwitches>(Switches);
                services.AddSingleton<IRandomSource>(Dealing);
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
}
