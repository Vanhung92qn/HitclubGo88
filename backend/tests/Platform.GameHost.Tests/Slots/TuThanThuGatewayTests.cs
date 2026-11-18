using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.TuThanThu;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Slots.TuThanThu;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Tứ Thần Thú end to end (docs/THIET-KE-SLOT-CC30-CASCADE.md §9.1 step E) — the real game host, a real database, the socket spoken as the
/// slot client speaks it. The join tells the eight bets, the bar's thresholds and the eight GRANDs; a paid spin an order leads to the GRAND
/// tumbles and frees every guardian, each step one fg framed s 2 with v + 1, the pop on the step whose bar reaches 350; a session left
/// mid-chain is resumed with its grid, its bar and rf; a glt tells the newest step; a closed game refuses the spin. One host for it all:
/// each host takes long to stop.
/// </summary>
public sealed class TuThanThuGatewayTests(PostgresFixture fixture)
{
    private const string Service = TuThanThuFrames.ServiceId;
    private const long Grant = 200_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_chain_led_to_the_grand_steps_fg_by_fg_resumes_on_a_new_socket_and_a_closed_game_refuses_the_spin()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("tuthan001", "tuthanshow1");
        var token = player.Tokens.AccessToken;
        var userId = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        var seen = new List<JsonObject>();
        await using (var first = await host.ConnectAsync(token))
        {
            var join = await JoinAsync(first, token);
            Assert.Equal("1;1000,2;5000,3;10000,4;20000,5;50000,6;100000,7;200000,8;500000", join["exD"]!["mb"]!.GetValue<string>());
            Assert.Equal("1;10,2;30,3;50,4;70,5;350", join["exD"]!["ed"]!.GetValue<string>());
            Assert.Equal("presence-9966-jackpot", join["gCN"]!.GetValue<string>());
            var pools = join["jp"]!.AsObject();
            Assert.Equal(8, pools.Count);
            Assert.Equal(20_000_000, pools["9966_4_GRAND"]!.GetValue<long>());
            Assert.Equal(500_000_000, pools["9966_8_GRAND"]!.GetValue<long>());

            // An order leads the chain to 350: the paid spin pays, then fg after fg until Chu Tước acts.
            await host.OrderAsync(player.PlayerId, TuThanThuOrders.Jackpot, JackpotTier.Grand);
            var step = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "40" });
            Assert.Equal((1, 1, "40", "F"), (step["v"]!.GetValue<int>(), step["s"]!.GetValue<int>(), step["bId"]!.GetValue<string>(), step["isF"]!.GetValue<string>()));
            Assert.NotNull(step["pl"]);
            seen.Add(step);
            while (step["fr"]?.GetValue<string>() is not { } fr || !fr.StartsWith('4'))
            {
                step = await StepAsync(first, token, "fg", []);
                Assert.Equal((seen[^1]["v"]!.GetValue<int>() + 1, 2), (step["v"]!.GetValue<int>(), step["s"]!.GetValue<int>()));
                seen.Add(step);
                Assert.True(seen.Count < 120, "Chu Tước acts.");
            }
        }

        // Every guardian acted on its own step, told first by uf on a frame with no cluster.
        foreach (var guardian in new[] { 1, 2, 3, 4 })
        {
            var at = seen.FindIndex(frame => frame["fr"]?.GetValue<string>().StartsWith(guardian.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) == true);
            Assert.True(at > 0, $"guardian {guardian}");
            Assert.Equal(guardian, seen[at - 1]["uf"]!.GetValue<int>());
            Assert.Null(seen[at - 1]["pl"]);
        }

        // Back on a new socket: the join resumes the chain where it stands, the client's fg goes on from it, to the pop and the end.
        await using var second = await host.ConnectAsync(token);
        var resumed = (await JoinAsync(second, token))[userId]!.AsObject();
        Assert.Equal((seen[^1]["v"]!.GetValue<int>(), 2, 4, "40"), (resumed["v"]!.GetValue<int>(), resumed["s"]!.GetValue<int>(), resumed["rf"]!.GetValue<int>(), resumed["bId"]!.GetValue<string>()));
        Assert.Equal(seen[^1]["mx"]!.ToJsonString(), resumed["mx"]!.ToJsonString());
        Assert.Equal(seen[^1]["wst"]!.GetValue<int>(), resumed["wst"]!.GetValue<int>());
        var last = seen[^1];
        while (last["isF"]!.GetValue<string>() == "F")
        {
            last = await StepAsync(second, token, "fg", []);
            seen.Add(last);
            Assert.True(seen.Count < 300, "A session ends.");
        }

        // One pop in the session, on a later step (the client reads jp only there), wherever in the chain it fell.
        var popped = Assert.Single(seen, frame => frame["jp"] is not null);
        Assert.Equal(2, popped["s"]!.GetValue<int>());
        Assert.StartsWith("9966_4_GRAND;", popped["jp"]![0]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.True(popped["wst"]!.GetValue<int>() >= TuThanThuGame.JackpotAt);

        // A glt tells the newest step under its command.
        await second.RequestAsync("glt", new JsonObject { ["stateType"] = Service, ["sId"] = Service, ["objectId"] = userId, ["tkn"] = token, ["cId"] = NewCommand() });
        var pushed = (await second.NextAsync(m => m.Event == "state-pushed", Ct)).Data;
        Assert.Equal(last["cId"]!.GetValue<string>(), pushed["cIdt"]!.GetValue<string>());
        await host.AssertNoCc30MoneyLeftUnbalancedAsync();

        // The history over the real host (HOP-DONG-SLOT-CC30-CASCADE §2.12): the session, its steps four at a time with their total, the
        // clusters as one string, the bar's thresholds, and the pop in everyone's jackpot history with its player's name.
        using var http = host.CreateClient();
        var sessionId = seen[0]["id"]!.GetValue<string>();
        var page = (await GetAsync(http, token, "/cc30/history/getHistoryUserSpins?serviceId=9966&from=0&size=11"))["data"]!;
        Assert.Equal(sessionId, page["resultList"]![0]!["sessionId"]!.GetValue<string>());
        // Tứ Thần Thú plays its chain's falls as fg: they count, and its row shows no dot to light (SlotBetCellHistory9948.ts:34).
        await Cc30HistoryRows.AssertAsync(host.Db, page, lines: null, free: [sessionId], plain: []);
        var detail = (await GetAsync(http, token, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9966&psId={sessionId}&from=0&size=4&scroll=true"))["data"]!;
        Assert.Equal(seen.Count, detail["total"]!.GetValue<int>());
        Assert.Equal(seen.Count, detail["scroll"]!.AsArray().Count);
        var items = detail["resultList"]!.AsArray();
        Assert.Equal(4, items.Count);
        Assert.Equal("normal", items[0]!["mode"]!.GetValue<string>());
        Assert.Equal("[" + string.Join(", ", seen[0]["pl"]!.AsArray().Select(line => line!.GetValue<string>())) + "]", items[0]!["paylines"]!.GetValue<string>());
        Assert.All(items.Skip(1), item => Assert.Equal("free", item!["mode"]!.GetValue<string>()));
        Assert.Equal(5, items[0]!["result"]!["configFeature"]!.AsArray().Count);
        var tail = (await GetAsync(http, token, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9966&psId={sessionId}&from={seen.Count - 2}&size=4&scroll=true"))["data"]!;
        Assert.Equal(2, tail["resultList"]!.AsArray().Count);
        var jackpots = await GetAsync(http, token, "/cc30/jackpothistory/slot?serviceId=kts_9966&from=0&size=11&type=GRAND-MAJOR&betIds=10-20-30-40-50-60");
        Assert.Equal(("tuthanshow1", "GRAND"), jackpots["data"]!.AsArray().Select(pop => (pop!["dn"]!.GetValue<string>(), pop["jpType"]!.GetValue<string>())).Single());

        // No session left: a free spin is told there is none. Closed: the join still answers, the paid spin is refused 0029.
        Assert.Equal("0007", await RefusedAsync(second, token, "fg", []));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TuThanThuGame.Gid, open: false, "the tests", "closed for the tests", Ct));
        Assert.Equal(8, (await JoinAsync(second, token))["jp"]!.AsObject().Count);
        Assert.Equal("0029", await RefusedAsync(second, token, "ng", new JsonObject { ["bId"] = "10" }));
    }

    private static async Task<JsonNode> GetAsync(HttpClient http, string token, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Authorization", token);
        using var response = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    private static async Task<string> RefusedAsync(Cc30Client client, string token, string eventName, JsonObject data)
    {
        var command = NewCommand();
        data["tkn"] = token;
        data["sId"] = Service;
        data["cId"] = command;
        await client.RequestAsync(eventName, data);
        var refused = (await client.NextAsync(m => m.Event == "error-pushed", Ct)).Payload.AsArray()[0]!.AsObject();
        Assert.Equal(command, refused["cId"]!.GetValue<string>());
        return refused["cd"]!.GetValue<string>();
    }

    private static async Task<JsonObject> JoinAsync(Cc30Client client, string token)
    {
        var command = NewCommand();
        await client.RequestAsync("jg", new JsonObject { ["c"] = "", ["env"] = 1, ["eId"] = "0", ["tkn"] = token, ["sId"] = Service, ["cId"] = command });
        var join = (await client.NextAsync(m => m.Event == "client-join-game-result", Ct)).Data;
        Assert.Equal(command, join["cId"]!.GetValue<string>());
        return join;
    }

    /// <summary>A command as the slot client sends it, and its <c>state-updated</c>, which must name it.</summary>
    private static async Task<JsonObject> StepAsync(Cc30Client client, string token, string eventName, JsonObject data)
    {
        var command = NewCommand();
        data["tkn"] = token;
        data["sId"] = Service;
        data["cId"] = command;
        await client.RequestAsync(eventName, data);
        var message = await client.NextAsync(m => m.Event is "state-updated" or "error-pushed", Ct);
        Assert.True(message.Event == "state-updated", $"{eventName} was refused: {message.Payload.ToJsonString()}");
        Assert.Equal(command, message.Data["cId"]!.GetValue<string>());

        // More than 60 messages in a row close a cc30 socket ("too many frames"): a long chain is paced.
        await Task.Delay(TimeSpan.FromMilliseconds(200), Ct);
        return message.Data;
    }

    private static string NewCommand() => "9966---" + Guid.NewGuid().ToString("D");

    private async Task<TuThanThuHost> HostAsync()
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(TuThanThuGame.Gid, open: true, "the tests", "open for the tests", Ct));
        return new TuThanThuHost(db);
    }

    /// <summary>The real game host on an in-memory server and a fresh database; public sign-up closed, so an operator's order is laid.</summary>
    private sealed class TuThanThuHost : WebApplicationFactory<Program>
    {
        public TuThanThuHost(TestDatabase db)
        {
            Db = db;
            var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = Grant.ToString(CultureInfo.InvariantCulture) })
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-tuthan", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public async Task<Cc30Client> ConnectAsync(string token)
        {
            var client = Server.CreateWebSocketClient();
            var query = $"?token={Uri.EscapeDataString(token)}&sv=v5&env=portal&games=all&ssid={Uri.EscapeDataString(token)}&EIO=3&transport=websocket&t=x";
            var socket = await client.ConnectAsync(new Uri(Server.BaseAddress, Cc30Hosting.SocketPath + query), Ct);
            var cc30 = new Cc30Client(socket);
            await cc30.OpenAsync();
            return cc30;
        }

        /// <summary>An operator's order for the player's next paid spin, written as the admin host writes it.</summary>
        public async Task OrderAsync(long playerId, short kind, JackpotTier? tier = null)
        {
            await using var command = Db.Admin.CreateCommand(
                $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES ({TuThanThuGame.Gid}, {playerId}, {kind}, {(tier is { } t ? ((short)t).ToString(CultureInfo.InvariantCulture) : "NULL")}, 'the tests')");
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        /// <summary>Every transaction of the family's sessions sums to zero.</summary>
        public async Task AssertNoCc30MoneyLeftUnbalancedAsync() => Assert.Equal(0L, await Db.ScalarAsync<long>(
            """
            SELECT count(*) FROM (SELECT t.id FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id
                                   WHERE t.reference_kind = 25 GROUP BY t.id HAVING sum(e.amount) <> 0) AS x
            """));

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", Grant.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting(IdentityOptions.RegistrationOpenKey, "false");
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
