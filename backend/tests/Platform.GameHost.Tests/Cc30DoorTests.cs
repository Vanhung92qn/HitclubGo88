using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.Cc30;
using Platform.Protocol.XiDach.AutoDrawTo21;
using static Platform.GameHost.Tests.SicboGatewayTests;
using XiDachVariants = global::Games.XiDach.XiDachVariants;

namespace Platform.GameHost.Tests;

/// <summary>
/// The cc30 door by the portal (step X3, docs/cong/THIET-KE-XI-DACH-DOI-B.md §8.2): the token its socket opens with, its token login and its
/// popups' calls are read as the portal's lobby hands it out (<see cref="ICc30Dialect"/>) — Sunwin's access token, renewed while its login
/// lives; the generation-B clients' socket signature, never renewed — and the other portal's token is refused at each. A generation-B door's
/// socket serves the portal's own cc30 game alone (<see cref="ICc30Dialect.Serves"/>).
/// </summary>
public sealed class Cc30DoorTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Sunwin's door (no portal set: Portal.Original) admits the access token its lobby gave (<c>at_…</c>) — the socket, the token login
    /// that answers it back, a popup's call — and refuses the generation-B clients' socket signature at each: 401.
    /// </summary>
    [Fact]
    public async Task Sunwins_door_admits_the_access_token_and_refuses_a_socket_signature()
    {
        await using var host = await HostAsync(portal: null);
        var player = await host.SignUpAsync("cc30door1", "doorshow1");

        await AdmittedAsync(host, player.PlayerId, player.Tokens.AccessToken);
        await RefusedAsync(host, player.Tokens.Signature);
    }

    /// <summary>
    /// A generation-B portal's door (go88's; Hitclub's speaks the same wire) admits the socket signature its lobby wrote to the Ktek bundle's
    /// <c>user_token</c> (<c>sg_…</c>) — the socket, the token login, a popup's call — and refuses the access token and a signature that stands
    /// for no login: 401.
    /// </summary>
    [Fact]
    public async Task A_generation_B_door_admits_the_socket_signature_and_refuses_an_access_token()
    {
        await using var host = await HostAsync(portal: "go88");
        var player = await host.SignUpAsync("cc30door2", "doorshow2");

        await AdmittedAsync(host, player.PlayerId, player.Tokens.Signature);
        await RefusedAsync(host, player.Tokens.AccessToken);
        await RefusedAsync(host, "sg_" + new string('A', 22));
    }

    /// <summary>
    /// A generation-B socket keeps the signature it opened with: no update-token at its join, at a glt, nor on an exTkn — told in the order
    /// asked, the two glts' answers come with nothing between them — and the signature still opens a socket after. Its game is the portal's
    /// own, Xì Dách 7994. (Sunwin's renews at each: SicboGatewayTests.A_socket_renews_its_token_at_the_join_and_answers_to_the_new_one_and_the_one_before.)
    /// </summary>
    [Fact]
    public async Task A_generation_B_socket_never_renews_its_signature()
    {
        await using var host = await HostAsync(portal: "go88");
        var player = await host.SignUpAsync("cc30door3", "doorshow3");
        var signature = player.Tokens.Signature;
        await using var client = await host.ConnectAsync(signature);
        await client.RequestAsync(Cc30Wire.JoinGame, Ask(signature, XiDachAutoDrawTo21Wire.ServiceId, "j-1"));
        var joined = await client.NextAsync(m => m.Event is XiDachAutoDrawTo21Wire.JoinGameResult or "update-token", Ct);
        Assert.Equal(XiDachAutoDrawTo21Wire.JoinGameResult, joined.Event);

        await client.RequestAsync(Cc30Wire.LatestState, Ask(signature, XiDachAutoDrawTo21Wire.ServiceId, "g-1"));
        await client.RequestAsync("exTkn", new JsonObject { ["tkn"] = signature, ["cId"] = "x-1", ["sId"] = "0000" });
        await client.RequestAsync(Cc30Wire.LatestState, Ask(signature, XiDachAutoDrawTo21Wire.ServiceId, "g-2"));
        var told = new List<string>();
        while (told.Count < 2)
        {
            var message = await client.NextAsync(m => m.Event is XiDachAutoDrawTo21Wire.MultiState or "update-token", Ct);
            told.Add(message.Event == XiDachAutoDrawTo21Wire.MultiState ? message.Data["commandId"]!.GetValue<string>() : "update-token");
        }

        Assert.Equal(["g-1", "g-2"], told);
        await using var again = await host.ConnectAsync(signature);
    }

    /// <summary>
    /// 🔴 A generation-B door's socket serves the portal's own cc30 game alone — Xì Dách 2422, service 7994 — never one the host composes
    /// for the line, though its switch is open: a join of Sicbo (3979) or of Xì Hoàng Gia (3966) is answered nothing, as one naming no game of
    /// the host. Asked before 7994's join and glt on the same socket: every message read until the glt's answer is 7994's, and the one join
    /// result is 7994's. (Sunwin's door serves them all: SicboGatewayTests and the Xì Hoàng Gia gateway's run on its host.)
    /// </summary>
    [Fact]
    public async Task A_generation_B_door_serves_its_portals_own_game_alone()
    {
        await using var host = await HostAsync(portal: "go88");
        var player = await host.SignUpAsync("cc30door4", "doorshow4");
        var signature = player.Tokens.Signature;
        await using var client = await host.ConnectAsync(signature);
        // Sicbo's join as its bundle sends it (env 0, SicboGatewayTests.Cc30Client.JoinAsync): answered nlr, or ep before its first round.
        await client.RequestAsync(Cc30Wire.JoinGame, Ask(signature, "3979", "s-1", env: 0));
        await client.RequestAsync(Cc30Wire.JoinGame, Ask(signature, "3966", "h-1"));
        await client.RequestAsync(Cc30Wire.JoinGame, Ask(signature, XiDachAutoDrawTo21Wire.ServiceId, "x-1"));
        await client.RequestAsync(Cc30Wire.LatestState, Ask(signature, XiDachAutoDrawTo21Wire.ServiceId, "x-2"));

        // Read until the glt's answer — or a join answered for another game (Sicbo's nlr or ep; Xì Hoàng Gia's join result, which names no
        // 7994), after which the socket would hold that game and drop every request of 7994's.
        var told = new List<Cc30Message>();
        await client.NextAsync(
            m =>
            {
                told.Add(m);
                return m.Event is "nlr" or "ep"
                    || (m.Event == XiDachAutoDrawTo21Wire.JoinGameResult && m.Data[XiDachAutoDrawTo21Wire.ServiceId] is null)
                    || (m.Event == XiDachAutoDrawTo21Wire.MultiState && m.Data["commandId"]?.GetValue<string>() == "x-2");
            },
            Ct);

        Assert.DoesNotContain(told, m => m.Event is "nlr" or "ep");
        var joined = Assert.Single(told, m => m.Event == XiDachAutoDrawTo21Wire.JoinGameResult);
        Assert.NotNull(joined.Data[XiDachAutoDrawTo21Wire.ServiceId]);
        Assert.Equal(XiDachAutoDrawTo21Wire.MultiState, told[^1].Event);
    }

    /// <summary>A request of the game <paramref name="serviceId"/> as a cc30 bundle sends it: its token, service and command.</summary>
    private static JsonObject Ask(string token, string serviceId, string commandId, int env = 1) =>
        new() { ["token"] = token, ["serviceId"] = serviceId, ["env"] = env, ["lang"] = "vi", ["commandId"] = commandId };

    /// <summary>The socket opens (its engine.io opening read whole), the login answers the token back for the player, a popup's call is answered.</summary>
    private static async Task AdmittedAsync(DoorHost host, long playerId, string token)
    {
        await using (await host.ConnectAsync(token))
        {
        }

        using var http = host.Server.CreateClient();
        using var login = await http.PostAsync(Cc30Rest.LoginPath, Form(token), Ct);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var data = JsonNode.Parse(await login.Content.ReadAsStringAsync(Ct))!["data"]!;
        Assert.Equal((token, playerId.ToString(System.Globalization.CultureInfo.InvariantCulture)), (data["token"]!.GetValue<string>(), data["userId"]!.GetValue<string>()));

        using var history = await http.SendAsync(Popup(token), Ct);
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        Assert.Equal("""{"data":{"resultList":[],"totalPage":0,"curPage":1}}""", await history.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>The socket's upgrade, the login and a popup's call are each refused 401.</summary>
    private static async Task RefusedAsync(DoorHost host, string token)
    {
        var opening = await Assert.ThrowsAsync<InvalidOperationException>(() => host.ConnectAsync(token));
        // TestServer's words for a refused upgrade: "Incomplete handshake, status code: 401".
        Assert.EndsWith("status code: 401", opening.Message, StringComparison.Ordinal);

        using var http = host.Server.CreateClient();
        using var login = await http.PostAsync(Cc30Rest.LoginPath, Form(token), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        using var history = await http.SendAsync(Popup(token), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, history.StatusCode);
    }

    /// <summary>The token login as the Ktek bundle posts it (GN:1116-1159): form fields <c>token</c> and <c>device</c>.</summary>
    private static FormUrlEncodedContent Form(string token) =>
        new([new KeyValuePair<string, string>("token", token), new KeyValuePair<string, string>("device", """{"os":"Windows"}""")]);

    /// <summary>A history popup's call (SR:174-226): the raw token in Authorization; a game id no game serves is answered empty.</summary>
    private static HttpRequestMessage Popup(string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Cc30Rest.UserHistoryPath + "?gameId=ktc_none&size=1&curPage=1");
        request.Headers.TryAddWithoutValidation("Authorization", token);
        return request;
    }

    private async Task<DoorHost> HostAsync(string? portal)
    {
        var db = await fixture.CreateDatabaseAsync();
        // Sicbo and Xì Hoàng Gia, cc30 games every host composes (Sunwin's door serves them, a generation-B door does not), and the
        // generation-B portals' own Xì Dách 2422: each open, so only the door can keep a socket out.
        var switches = new GameSwitchStore(db.App);
        foreach (var game in new[] { SicboRoundStore.GameId, XiDachVariants.HoangGia.GameId, XiDachVariants.AutoDrawTo21GameId })
        {
            Assert.NotNull(await switches.SetAsync(game, open: true, "the tests", "open for the tests", Ct));
        }

        return new DoorHost(db, portal);
    }

    /// <summary>The real game host on an in-memory server and a fresh database, for the portal named (none: Sunwin's).</summary>
    private sealed class DoorHost : GameHostFactory
    {
        private readonly string? _portal;

        public DoorHost(TestDatabase db, string? portal)
        {
            Db = db;
            _portal = portal;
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-cc30door", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public async Task<Cc30Client> ConnectAsync(string token)
        {
            var client = Server.CreateWebSocketClient();
            var query = $"?token={Uri.EscapeDataString(token)}&stkn=&sv=v5&env=portal&games=all&ssid=x&EIO=3&transport=websocket";
            var socket = await client.ConnectAsync(new Uri(Server.BaseAddress, Cc30Hosting.SocketPath + query), Ct);
            var cc30 = new Cc30Client(socket);
            await cc30.OpenAsync();
            return cc30;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            if (_portal is { } portal)
            {
                builder.UseSetting(Portal.ConfigurationKey, portal);
                builder.ConfigureTestServices(services => services.AddSingleton<IPortalStampReader>(new NamedPortalStamp(portal)));
            }
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
