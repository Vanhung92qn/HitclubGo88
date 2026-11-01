using System.Net.WebSockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.LoDe;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.LoDe;

namespace Platform.GameHost.Tests.LoDe.Classic;

/// <summary>
/// Lô Đề's two sockets end to end — the real game host pipeline, a real database: the live board (get-bid's lodeWsEndpoint,
/// docs/HOP-DONG-LO-DE.md §3.9) spoken as WebSocketHandler.ts:283-296 speaks it, and the chat (§3.10) in the room "lode", for
/// players signed up and logged in for real. Every frame compared WHOLE with what the client parses.
/// </summary>
public sealed class LoDeClassicSocketTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private static readonly JsonSerializerOptions Letters = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_live_board_shows_today_s_kept_sheets_at_its_opening_when_asked_and_answers_its_ping()
    {
        await using var host = await HostAsync();
        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        var classic = new LoDeClassicStore(host.Db.App);
        await classic.KeepSheetAsync("mienbac", Region.North, today, LoDeWorld.North28Oct2026, LoDeSheetSource.Sources, Ct);
        // Yesterday's is not today's board.
        await classic.KeepSheetAsync("mienbac", Region.North, today.AddDays(-1), LoDeWorld.North28Oct2026, LoDeSheetSource.Sources, Ct);
        var board = Readable(
            $$$$"""{"command":1,"data":{"{{{{LoDeClassicOptions.KeyOf(today)}}}}-bac-mienbac":{"n":"Miền Bắc","s":"74175","p1":"18190","p2":"62731,30468","p3":"95839,63573,61608,11741,53427,95088","p4":"4748,4683,0750,5861","p5":"5728,8517,1385,6152,3575,1561","p6":"001,997,249","p7":"58,30,05,41"}}}""");

        await using var live = await host.ConnectAsync(LoDeClassicRest.LivePath);
        Assert.Equal(board, Readable(await live.ReceiveAsync()));

        // The board comes again every few seconds on its own: any frame but the answer looked for is that board.
        await live.SendAsync("""{"command":2}""");
        Assert.Equal("""{"command":2,"data":"PONG"}""", await live.ReceiveOtherThanAsync(board));
        await live.SendAsync("""{"command":1}""");
        Assert.Equal(board, Readable(await live.ReceiveAsync()));
    }

    [Fact]
    public async Task The_live_board_comes_again_unasked_every_few_seconds_for_the_popup_that_clears_it_when_it_opens()
    {
        await using var host = await HostAsync();
        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        await new LoDeClassicStore(host.Db.App).KeepSheetAsync("mienbac", Region.North, today, LoDeWorld.North28Oct2026, LoDeSheetSource.Sources, Ct);
        await using var live = await host.ConnectAsync(LoDeClassicRest.LivePath);
        var first = await live.ReceiveAsync();

        // Nothing asked, nothing changed: the client's popup cleared the first board a second after the socket opened
        // (LodeResultLive.ts:84-88), and the same board comes again within the push's period.
        var waited = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(first, await live.ReceiveAsync(LoDeClassicLiveSocket.PushEvery * 2));
        Assert.InRange(waited.Elapsed, LoDeClassicLiveSocket.PushEvery / 2, LoDeClassicLiveSocket.PushEvery * 2);
    }

    [Fact]
    public async Task A_draw_still_running_shows_what_the_live_feeds_share_until_its_kept_sheet_takes_over()
    {
        await using var host = await HostAsync();
        var today = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).BusinessDayOf(DateTimeOffset.UtcNow);
        var classic = new LoDeClassicStore(host.Db.App);
        var notToday = (await classic.ReadStationsAsync(Ct)).First(station => !station.DrawsOn(today));
        var numbers = LiveSheet.Of(SheetLayout.North, (tier, k) => (tier.Prize, k) switch
        {
            (Prize.First, 0) => "18190",
            (Prize.Second, 0) => "62731",
            _ => null,
        });
        var feeds = new Dictionary<string, LiveSheet>
        {
            ["mienbac"] = numbers,
            // A station the calendar does not draw today: a feed's mistake, not shown.
            [notToday.Code] = numbers,
        };
        var drawing = host.Services.GetRequiredService<LoDeLiveDrawing>();
        drawing.TakeXskt(today, feeds);
        drawing.TakeMinhNgoc(today, feeds);

        await using var live = await host.ConnectAsync(LoDeClassicRest.LivePath);

        // Every prize the client splits is there, "" for those with none yet (LC:820-826), and none is a number not drawn.
        Assert.Equal(
            Readable($$$$"""{"command":1,"data":{"{{{{LoDeClassicOptions.KeyOf(today)}}}}-bac-mienbac":{"n":"Miền Bắc","s":"","p1":"18190","p2":"62731","p3":"","p4":"","p5":"","p6":"","p7":""}}}"""),
            Readable(await live.ReceiveAsync()));

        await classic.KeepSheetAsync("mienbac", Region.North, today, LoDeWorld.North28Oct2026, LoDeSheetSource.Sources, Ct);
        await live.SendAsync("""{"command":1}""");
        var kept = Readable(
            $$$$"""{"command":1,"data":{"{{{{LoDeClassicOptions.KeyOf(today)}}}}-bac-mienbac":{"n":"Miền Bắc","s":"74175","p1":"18190","p2":"62731,30468","p3":"95839,63573,61608,11741,53427,95088","p4":"4748,4683,0750,5861","p5":"5728,8517,1385,6152,3575,1561","p6":"001,997,249","p7":"58,30,05,41"}}}""");
        Assert.Equal(kept, Readable(await live.ReceiveFirstAsync(frame => Readable(frame).Contains("74175", StringComparison.Ordinal))));
    }

    [Fact]
    public async Task A_logged_in_player_reads_the_room_lode_and_a_line_reaches_everybody_in_it_but_none_of_the_tickets_room()
    {
        await using var host = await HostAsync();
        var anh = await host.SignUpAsync("lodeclassic01", "anhlode302");
        var binh = await host.SignUpAsync("lodeclassic02", "binhlode302");
        await using var one = await host.ConnectAsync(LoDeClassicRest.SocketPath);
        await using var two = await host.ConnectAsync(LoDeClassicRest.SocketPath);

        await one.SendAsync($$"""{"command":"login","accessToken":"{{anh.Tokens.AccessToken}}"}""");
        Assert.Equal("""{"command":"login"}""", await one.ReceiveAsync());
        await two.SendAsync($$"""{"command":"login","accessToken":"{{binh.Tokens.AccessToken}}"}""");
        Assert.Equal("""{"command":"login"}""", await two.ReceiveAsync());
        await one.SendAsync("""{"command":"fetchChatBox","roomName":"lode"}""");
        Assert.Equal("""{"command":"fetchChatBox","roomName":"lode","messages":[]}""", await one.ReceiveAsync());

        // A ticket as LC:506-515 sends it after an order, to "lode_ticket": kept by nobody, told to nobody (§3.10).
        await one.SendAsync("""{"command":"chat","roomName":"lode_ticket","message":"{\"ticketContent\":{\"gold\":1000,\"channel\":\"cantho\",\"betType\":\"Đề Đặc Biệt\",\"numbers\":\"55\"}}"}""");
        await one.SendAsync("""{"command":"chat","roomName":"lode","message":"{\"chatContent\":\"lô 79 về chưa\"}"}""");
        var told = Readable("""{"command":"chat","roomName":"lode","fromUser":"anhlode302","message":"{\"chatContent\":\"lô 79 về chưa\"}"}""");
        Assert.Equal(told, Readable(await two.ReceiveAsync()));
        Assert.Equal(told, Readable(await one.ReceiveAsync()));
    }

    /// <summary>A frame with its letters unescaped, and the chat line's message (JSON in a string) too: what the client reads.</summary>
    private static string Readable(string json)
    {
        var node = JsonNode.Parse(json)!;
        if (node["message"] is JsonValue message && message.TryGetValue<string>(out var inner))
        {
            node["message"] = JsonNode.Parse(inner)!.ToJsonString(Letters);
        }

        return node.ToJsonString(Letters);
    }

    private async Task<SocketHost> HostAsync() => new(await fixture.CreateDatabaseAsync());

    /// <summary>The real game host on an in-memory server and a fresh database (Lô Đề's switch closed by V130: its driver idles).</summary>
    private sealed class SocketHost : WebApplicationFactory<Program>
    {
        public SocketHost(TestDatabase db)
        {
            Db = db;
            var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = "10000000" })
                .Build());
            Identity = new PostgresIdentityService(
                db.App, db.Ledger, new PasswordHashing(), new SignInThrottle(TimeProvider.System), options,
                new Platform.Infrastructure.Cluster.PostgresClusterBus(db.App, TimeProvider.System, NullLogger<Platform.Infrastructure.Cluster.PostgresClusterBus>.Instance, TestMeterFactory.Shared),
                TimeProvider.System,
                NullLogger<PostgresIdentityService>.Instance);
        }

        public TestDatabase Db { get; }

        public PostgresIdentityService Identity { get; }

        public async Task<SignedIn> SignUpAsync(string username, string displayName)
        {
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-lode", 4, System.Net.IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public async Task<SocketClient> ConnectAsync(string path)
        {
            var client = Server.CreateWebSocketClient();
            return new SocketClient(await client.ConnectAsync(new Uri(Server.BaseAddress, path), Ct));
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            // A test never reads the real feeds, whatever the hour it runs at.
            builder.ConfigureTestServices(services => services.AddSingleton<ILoDeLiveFeeds>(new LoDeLiveDrawingTests.ScriptedFeeds()));
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }

    /// <summary>The client's side of a socket: one JSON object a text message.</summary>
    private sealed class SocketClient(WebSocket socket) : IAsyncDisposable
    {
        public Task SendAsync(string json) =>
            socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, endOfMessage: true, Ct);

        /// <summary>The first frame received that is not <paramref name="board"/> (as the client reads it).</summary>
        public Task<string> ReceiveOtherThanAsync(string board) =>
            ReceiveFirstAsync(frame => Readable(frame) != board);

        /// <summary>
        /// The first frame received that <paramref name="wanted"/> says yes to, within one patience for them all: the board comes
        /// again every few seconds on its own, so a patience for each frame alone would wait for ever for one that never comes.
        /// </summary>
        public async Task<string> ReceiveFirstAsync(Func<string, bool> wanted)
        {
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                var left = Patience - waited.Elapsed;
                Assert.True(left > TimeSpan.Zero, $"No wanted frame within {Patience}.");
                var frame = await ReceiveAsync(left);
                if (wanted(frame))
                {
                    return frame;
                }
            }
        }

        public async Task<string> ReceiveAsync(TimeSpan? within = null)
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            patience.CancelAfter(within ?? Patience);
            var buffer = new byte[16 * 1024];
            var length = 0;
            ValueWebSocketReceiveResult received;
            do
            {
                received = await socket.ReceiveAsync(buffer.AsMemory(length), patience.Token);
                Assert.NotEqual(WebSocketMessageType.Close, received.MessageType);
                length += received.Count;
            }
            while (!received.EndOfMessage);

            return Encoding.UTF8.GetString(buffer, 0, length);
        }

        public async ValueTask DisposeAsync()
        {
            socket.Abort();
            socket.Dispose();
            await Task.CompletedTask;
        }
    }
}
