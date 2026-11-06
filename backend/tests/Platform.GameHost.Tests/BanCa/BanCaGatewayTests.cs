using System.Net;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Protocol;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Tests.BanCa;

/// <summary>
/// Bắn Cá's gateway end to end (docs/HOP-DONG-BAN-CA.md §2–§3, docs/THIET-KE-BAN-CA.md §4, plan step C): the real game host
/// pipeline on an in-memory server, a real database, players signed up for real, every frame sent and read as MessagePack —
/// the gf client's only codec — and compared WHOLE with what the client reads.
/// </summary>
public sealed class BanCaGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_lobby_answers_1031_with_1001_then_1007_on_the_subprotocol_it_offered()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw01", "camap01");
        var offered = Lobby(player.Tokens.AccessToken);
        await using var lobby = await host.ConnectAsync(offered);

        Assert.Equal(offered, lobby.SubProtocol);
        await lobby.SendAsync(BanCaWire.LobbyOpen, new JsonObject { ["promC"] = "", ["lang"] = "en" });
        var login = await lobby.ReceiveAsync();
        var jackpots = await lobby.ReceiveAsync();

        var content = login["content"]!.AsObject();
        Assert.Equal(BanCaWire.LobbyLogin, login["requestId"]!.GetValue<long>());
        Assert.InRange(content["st"]!.GetValue<long>(), DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeMilliseconds(), DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeMilliseconds());
        content.Remove("st");
        Assert.Equal(
            $$"""{"nn":"camap01","wl":{{Grant}},"av":"avatar_{{(player.PlayerId % 20) + 1:00}}","uid":{{player.PlayerId}},"toc":"VND","cr":1,"jpif":[0,0,0,0,0,0],"iuig":false,"bc":[1000,2000,5000,10000,20000,50000,100000,200000,500000,1000000]}""",
            Plain(content));
        Assert.Equal("""{"requestId":1007,"content":[{"kind":1,"am":0},{"kind":3,"am":0},{"kind":4,"am":0}]}""", Plain(jackpots));
    }

    [Fact]
    public async Task A_ping_is_answered_and_what_the_lobby_has_no_answer_for_is_dropped()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw02", "pinger");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));

        await lobby.SendAsync(BanCaWire.LobbyRefresh, null);
        await lobby.SendAsync(BanCaWire.GameHide, new JsonObject());
        await lobby.SendAsync(BanCaWire.Ping, new JsonObject());
        Assert.Equal("""{"requestId":3999,"content":{}}""", Plain(await lobby.ReceiveAsync()));

        await lobby.SendAsync(BanCaWire.LobbyResume, new JsonObject());
        Assert.Equal($$$"""{"requestId":1005,"content":{"wl":{{{Grant}}},"toc":"VND","cr":1,"jpif":[0,0,0,0,0,0]}}""", Plain(await lobby.ReceiveAsync()));
    }

    [Fact]
    public async Task Entering_room_1_opens_a_session_and_its_ticket_opens_the_desk_socket()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw03", "diver01");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));

        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
        var entry = await lobby.ReceiveAsync();

        var content = entry["content"]!.AsObject();
        var ticket = content["tok"]!.GetValue<string>();
        Assert.Equal(BanCaWire.LobbyRoomInfo, entry["requestId"]!.GetValue<long>());
        Assert.Equal("wss://localhost/ws/banca", content["url"]!.GetValue<string>());
        Assert.Equal(1, content["kind"]!.GetValue<long>());
        Assert.Equal(BanCaCredentialKind.Desk, BanCaCredential.Read(ticket).Kind);
        Assert.Equal(
            $"1|0|{Grant}|{Convert.ToHexStringLower(BanCaCredential.HashOf(ticket))}",
            await host.Db.ScalarAsync<string>($"SELECT concat_ws('|', status, seat, buy_in, encode(ticket_hash, 'hex')) FROM game.banca_session WHERE player_id = {player.PlayerId}"));
        Assert.Equal(0, await host.MainAsync(player.PlayerId));

        await using var desk = await host.ConnectAsync(ticket);
        Assert.Equal(ticket, desk.SubProtocol);
        await desk.SendAsync(BanCaWire.Ping, new JsonObject());
        Assert.Equal("""{"requestId":3999,"content":{}}""", Plain(await desk.ReceiveAsync()));
    }

    [Theory]
    [InlineData("2")]
    [InlineData("3")]
    [InlineData("4")]
    [InlineData("x")]
    [InlineData(null)]
    public async Task A_room_not_served_is_refused_with_103(string? kind)
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw04", "lost0001");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));

        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, kind is null ? new JsonObject() : new JsonObject { ["kind"] = kind });

        Assert.Equal("""{"requestId":1002,"content":{"code":103}}""", Plain(await lobby.ReceiveAsync()));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.banca_session"));
        Assert.Equal(Grant, await host.MainAsync(player.PlayerId));
    }

    [Fact]
    public async Task A_closed_game_refuses_entry_with_503()
    {
        await using var host = await HostAsync(open: false);
        var player = await host.SignUpAsync("bancagw05", "early01");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));

        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });

        Assert.Equal("""{"requestId":1002,"content":{"code":503}}""", Plain(await lobby.ReceiveAsync()));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.banca_session"));
        Assert.Equal(Grant, await host.MainAsync(player.PlayerId));
    }

    [Fact]
    public async Task A_wallet_below_the_smallest_bullet_is_refused_with_106()
    {
        await using var host = await HostAsync(grant: 99);
        var player = await host.SignUpAsync("bancagw06", "broke01");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));

        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });

        Assert.Equal("""{"requestId":1002,"content":{"code":106}}""", Plain(await lobby.ReceiveAsync()));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.banca_session"));
        Assert.Equal(99, await host.MainAsync(player.PlayerId));
    }

    [Fact]
    public async Task A_credential_that_does_not_authenticate_is_accepted_then_kicked_with_3000_code_2()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw07", "stale01");
        await using var entering = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        await entering.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
        var ticket = (await entering.ReceiveAsync())["content"]!["tok"]!.GetValue<string>();
        await entering.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
        Assert.Equal(BanCaWire.LobbyRoomInfo, (await entering.ReceiveAsync())["requestId"]!.GetValue<long>());

        // An unknown access token; a ticket never given; the ticket of a session closed since (the second entry closed it).
        foreach (var offered in new[] { Lobby("at_" + new string('A', 43)), BanCaCredential.NewTicket(), ticket, "not a credential" })
        {
            await using var refused = await host.ConnectAsync(offered);

            Assert.Equal(offered, refused.SubProtocol);
            Assert.Equal("""{"requestId":3000,"content":{"code":2}}""", Plain(await refused.ReceiveAsync()));
            await refused.ExpectClosedAsync();
        }
    }

    [Fact]
    public async Task A_second_entry_pays_back_the_first_sitting_before_it_opens_its_own()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw08", "twice01");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));

        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
        var first = (await lobby.ReceiveAsync())["content"]!["tok"]!.GetValue<string>();
        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
        var second = (await lobby.ReceiveAsync())["content"]!["tok"]!.GetValue<string>();

        Assert.NotEqual(first, second);
        Assert.Equal(
            $"2|{Grant},1",
            await host.Db.ScalarAsync<string>($"SELECT string_agg(concat_ws('|', status, cashed_out), ',' ORDER BY id) FROM game.banca_session WHERE player_id = {player.PlayerId}"));
        Assert.Equal(Grant, await host.Db.ScalarAsync<long>($"SELECT buy_in FROM game.banca_session WHERE player_id = {player.PlayerId} AND status = 1"));
        Assert.Equal(0, await host.MainAsync(player.PlayerId));
    }

    [Fact]
    public async Task A_ticket_never_used_is_paid_back_by_the_sweep()
    {
        await using var host = await HostAsync(seatHoldMs: 300, sweepEveryMs: 100);
        var player = await host.SignUpAsync("bancagw09", "gone0001");
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        await lobby.SendAsync(BanCaWire.LobbyRoomInfo, new JsonObject { ["kind"] = "1" });
        Assert.Equal(BanCaWire.LobbyRoomInfo, (await lobby.ReceiveAsync())["requestId"]!.GetValue<long>());
        Assert.Equal(0, await host.MainAsync(player.PlayerId));

        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        patience.CancelAfter(Patience);
        while (await host.MainAsync(player.PlayerId) != Grant)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), patience.Token);
        }

        Assert.Equal($"2|{Grant}", await host.Db.ScalarAsync<string>($"SELECT concat_ws('|', status, cashed_out) FROM game.banca_session WHERE player_id = {player.PlayerId}"));
    }

    [Fact]
    public async Task A_login_replaced_by_another_sign_in_kicks_its_sockets_with_3000_code_1()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("bancagw10", "moved01");
        var session = await host.Identity.AuthenticateAccessTokenAsync(player.Tokens.AccessToken, Ct);
        await using var lobby = await host.ConnectAsync(Lobby(player.Tokens.AccessToken));
        await lobby.SendAsync(BanCaWire.Ping, new JsonObject());
        Assert.Equal(BanCaWire.Ping, (await lobby.ReceiveAsync())["requestId"]!.GetValue<long>());

        host.Services.GetRequiredService<IClusterBus>().Publish(new LoginsEnded([session!.LoginId], LoginEnd.Replaced));

        Assert.Equal("""{"requestId":3000,"content":{"code":1}}""", Plain(await lobby.ReceiveAsync()));
        await lobby.ExpectClosedAsync();
    }

    [Fact]
    public async Task The_path_is_the_games_and_the_remote_config_names_it()
    {
        await using var host = await HostAsync();
        using var http = host.CreateClient();

        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync(new Uri(BanCaWire.Path, UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(new Uri("/ws/banca-nothing", UriKind.Relative), Ct)).StatusCode);
        var config = JsonNode.Parse(await http.GetStringAsync(new Uri("/cc30/config.json", UriKind.Relative), Ct))!;
        Assert.Equal("wss://localhost/ws/banca", config[BanCaWire.ConfigKey]!.GetValue<string>());
    }

    /// <summary>The lobby's subprotocol as the client builds it: encodeURIComponent(token + "|5|1|1|1") (CC/r044/gfMainController.ts:95).</summary>
    private static string Lobby(string accessToken) => Uri.EscapeDataString(accessToken + "|5|1|1|1");

    /// <summary>A frame as JSON, characters as they are (not escaped): what the client's map reads.</summary>
    private static string Plain(JsonNode node) => node.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private async Task<BanCaHost> HostAsync(bool open = true, long grant = Grant, int? seatHoldMs = null, int? sweepEveryMs = null)
    {
        var host = new BanCaHost(await fixture.CreateDatabaseAsync(), grant, seatHoldMs, sweepEveryMs);
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(400, open: true, "the tests", "open for the tests", Ct));
        }

        return host;
    }

    /// <summary>The real game host on an in-memory server and a fresh database.</summary>
    private sealed class BanCaHost : WebApplicationFactory<Program>
    {
        private readonly long _grant;
        private readonly int? _seatHoldMs;
        private readonly int? _sweepEveryMs;

        public BanCaHost(TestDatabase db, long grant, int? seatHoldMs, int? sweepEveryMs)
        {
            Db = db;
            _grant = grant;
            _seatHoldMs = seatHoldMs;
            _sweepEveryMs = sweepEveryMs;
            var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = grant.ToString(System.Globalization.CultureInfo.InvariantCulture) })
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-banca", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public async Task<long> MainAsync(long playerId) =>
            await Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, playerId, Ct) ?? throw new InvalidOperationException("No main account.");

        public async Task<GfClient> ConnectAsync(string subprotocol)
        {
            var client = Server.CreateWebSocketClient();
            client.SubProtocols.Add(subprotocol);
            return new GfClient(await client.ConnectAsync(new Uri(Server.BaseAddress, BanCaWire.Path), Ct));
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", _grant.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (_seatHoldMs is { } hold)
            {
                builder.UseSetting("BanCa:SeatHoldMs", hold.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (_sweepEveryMs is { } sweep)
            {
                builder.UseSetting("BanCa:SweepEveryMs", sweep.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }

    /// <summary>The gf client's side of a socket: binary MessagePack <c>{requestId, content}</c> both ways.</summary>
    private sealed class GfClient(WebSocket socket) : IAsyncDisposable
    {
        public string? SubProtocol => socket.SubProtocol;

        public Task SendAsync(int requestId, JsonObject? content) =>
            socket.SendAsync(WireCodec.EncodeMessagePack(new JsonObject { ["requestId"] = requestId, ["content"] = content }), WebSocketMessageType.Binary, endOfMessage: true, Ct);

        public async Task<JsonObject> ReceiveAsync()
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            patience.CancelAfter(Patience);
            var buffer = new byte[64 * 1024];
            var length = 0;
            ValueWebSocketReceiveResult received;
            do
            {
                received = await socket.ReceiveAsync(buffer.AsMemory(length), patience.Token);
                Assert.Equal(WebSocketMessageType.Binary, received.MessageType);
                length += received.Count;
            }
            while (!received.EndOfMessage);

            return WireCodec.DecodeMessagePack(buffer.AsMemory(0, length), 10_000)!.AsObject();
        }

        public async Task ExpectClosedAsync()
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            patience.CancelAfter(Patience);
            var buffer = new byte[1024];
            var received = await socket.ReceiveAsync(buffer.AsMemory(), patience.Token);
            Assert.Equal(WebSocketMessageType.Close, received.MessageType);
        }

        public async ValueTask DisposeAsync()
        {
            socket.Abort();
            socket.Dispose();
            await Task.CompletedTask;
        }
    }
}
