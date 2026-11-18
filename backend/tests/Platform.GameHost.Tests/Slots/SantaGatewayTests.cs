using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.Santa;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Slots.Santa;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Santa end to end (docs/THIET-KE-SLOT-CC30-CASCADE.md §9.2 step E) — the real game host, a real database, the socket spoken as the slot
/// client speaks it: it sends <c>rg</c> on a frame with <c>rRe</c> and <c>fg</c> for each free spin. The join tells the ten bets, the bought
/// free game and the ten GRANDs; a paid spin an order leads to the GRAND opens eight free spins, tumbles and spins each a step with v + 1,
/// the pop on a sleigh's spin with its JP cell; a session left mid-game is resumed with the paid grid; the free game is bought for 100
/// total bets; the history and the jackpot history answer over REST; a closed game refuses the spin. One host for it all: each host takes
/// long to stop.
/// </summary>
public sealed class SantaGatewayTests(PostgresFixture fixture)
{
    private const string Service = SantaFrames.ServiceId;
    private const long Grant = 200_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_free_game_led_to_the_grand_tumbles_and_spins_step_by_step_resumes_on_a_new_socket_and_is_bought_and_a_closed_game_refuses_the_spin()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("santa001", "santashow1");
        var token = player.Tokens.AccessToken;
        var userId = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        var seen = new List<JsonObject>();
        await using (var first = await host.ConnectAsync(token))
        {
            var join = await JoinAsync(first, token);
            Assert.Equal("1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000", join["exD"]!["mb"]!.GetValue<string>());
            Assert.Equal("0;1,1;100", join["exD"]!["eb"]!.GetValue<string>());
            Assert.Equal("", join["exD"]!["ec"]!.GetValue<string>());
            Assert.StartsWith("presence-9780", join["gCN"]!.GetValue<string>(), StringComparison.Ordinal);
            var pools = join["jp"]!.AsObject();
            Assert.Equal(10, pools.Count);
            Assert.Equal(5_000_000, pools["9780_4_GRAND"]!.GetValue<long>());
            Assert.Equal(500_000_000, pools["9780_a_GRAND"]!.GetValue<long>());

            // An order: three Scatters, eight free spins, the GRAND on one of them. The client tumbles on rRe and spins on what is left.
            await host.OrderAsync(player.PlayerId, SantaOrders.FreeGame, JackpotTier.Grand);
            var step = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "40" });
            Assert.Equal((1, 1, "40", "F"), (step["v"]!.GetValue<int>(), step["s"]!.GetValue<int>(), step["bId"]!.GetValue<string>(), step["isF"]!.GetValue<string>()));
            Assert.Equal(3, step["mx"]!.AsArray().Count(cell => cell!.GetValue<string>() == "A"));
            seen.Add(step);
            // Left inside the free game (its frames carry fm): at a tumble of a free spin, or else after its third spin.
            seen.AddRange(await PlayAsync(first, token, step, until: frame => frame["fm"] is not null && (frame["rRe"] is not null || frame["fRe"]?.GetValue<int>() <= 5)));
        }

        // Every step was its own frame, v + 1, a tumble s 8 and a free spin s 2; the paid spin's last step opened eight spins.
        Assert.Equal(Enumerable.Range(1, seen.Count), seen.Select(frame => frame["v"]!.GetValue<int>()));
        Assert.Equal(8, seen.First(frame => frame["fg"] is not null)["fg"]!.GetValue<int>());

        // Back on a new socket: the join resumes the session where it stands — the paid grid always — and the client goes on from it.
        await using var second = await host.ConnectAsync(token);
        var resumed = (await JoinAsync(second, token))[userId]!.AsObject();
        Assert.Equal((seen[^1]["v"]!.GetValue<int>(), "40", "F"), (resumed["v"]!.GetValue<int>(), resumed["bId"]!.GetValue<string>(), resumed["isF"]!.GetValue<string>()));
        Assert.Equal(20, resumed["nMx"]!.AsArray().Count);
        Assert.Equal(seen[^1]["rRe"] is not null, resumed["rRe"] is not null);
        Assert.Equal(seen[^1]["fta"]!.GetValue<int>(), resumed["fta"]!.GetValue<int>());
        seen.AddRange(await PlayAsync(second, token, seen[^1], until: _ => false));
        Assert.Equal("T", seen[^1]["isF"]!.GetValue<string>());

        // One pop in the session, on a free spin's last step (no rRe), its pool told with the JP cell among the gifts.
        var popped = Assert.Single(seen, frame => frame["jp"] is not null);
        Assert.Null(popped["rRe"]);
        Assert.Contains(popped["mx"]!.AsArray(), cell => cell!.GetValue<string>() == "JP");
        Assert.StartsWith("9780_4_GRAND;", popped["jp"]![0]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.NotNull(popped["mx0F"]);

        // A glt tells the newest step under its command.
        await second.RequestAsync("glt", new JsonObject { ["stateType"] = Service, ["sId"] = Service, ["objectId"] = userId, ["tkn"] = token, ["cId"] = NewCommand() });
        var pushed = (await second.NextAsync(m => m.Event == "state-pushed", Ct)).Data;
        Assert.Equal(seen[^1]["cId"]!.GetValue<string>(), pushed["cIdt"]!.GetValue<string>());

        // The free game bought: bId "41", charged 100 total bets, three Scatters laid, played out by the same commands.
        var bought = await StepAsync(second, token, "ng", new JsonObject { ["bId"] = "41" });
        Assert.Equal(("41", 1, 3), (bought["bId"]!.GetValue<string>(), bought["v"]!.GetValue<int>(), bought["mx"]!.AsArray().Count(cell => cell!.GetValue<string>() == "A")));
        var boughtSteps = await PlayAsync(second, token, bought, until: _ => false);
        Assert.Equal("T", boughtSteps[^1]["isF"]!.GetValue<string>());
        var boughtId = bought["id"]!.GetValue<string>();
        Assert.Equal(1_000_000L, await host.Db.ScalarAsync<long>($"SELECT total_bet FROM game.cc30_slot_session WHERE public_id = '{boughtId}'"));
        await host.AssertNoCc30MoneyLeftUnbalancedAsync();

        // The history over the real host (HOP-DONG-SLOT-CC30-CASCADE §3.15): the sessions, a summary with its scroll and the bought one's
        // eb, a step by its index with its mode, its grid on five reels of four and its short keys; the pop in everyone's jackpot history.
        using var http = host.CreateClient();
        var sessionId = seen[0]["id"]!.GetValue<string>();
        var page = (await GetAsync(http, token, "/cc30/history/getHistoryUserSpins?serviceId=9780&from=0&size=11"))["data"]!;
        Assert.Equal([boughtId, sessionId], page["resultList"]!.AsArray().Select(row => row!["sessionId"]!.GetValue<string>()));
        await Cc30HistoryRows.AssertAsync(host.Db, page, lines: null, free: [boughtId, sessionId], plain: []);
        Assert.Equal([100, 1], page["resultList"]!.AsArray().Select(row => row!["metaData"]!["eb"]!.GetValue<int>()));
        Assert.Equal(1_000_000L, page["resultList"]![0]!["totalBetAmount"]!.GetValue<long>());
        var summary = (await GetAsync(http, token, $"/cc30/history/getHistoryUserSpinSummary?serviceId=9780&psId={boughtId}"))["data"]!;
        Assert.Equal(100, summary["resultList"]![0]!["metaData"]!["eb"]!.GetValue<int>());
        Assert.Equal(1 + boughtSteps.Count, summary["scroll"]!.AsArray().Count);
        var detail = (await GetAsync(http, token, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9780&psId={sessionId}&from=1&size=1&scroll=true"))["data"]!;
        var item = Assert.Single(detail["resultList"]!.AsArray())!;
        Assert.Equal(seen[1]["s"]!.GetValue<int>() == 8 ? "respin" : "free", item["mode"]!.GetValue<string>());
        Assert.Equal([4, 4, 4, 4, 4], item["matrixFormat"]!.AsArray().Select(size => size!.GetValue<int>()));
        Assert.Equal(seen[1]["ss"]!.GetValue<int>(), item["result"]!["metaDataDetail"]!["ss"]!.GetValue<int>());
        Assert.Equal(seen.Count, detail["scroll"]!.AsArray().Count);
        var jackpots = await GetAsync(http, token, "/cc30/jackpothistory/slot?serviceId=kts_9780&from=0&size=11&type=GRAND-MAJOR&betIds=10-20-30-40-50-60");
        // The ordered pop, and the bought game's own if its draws popped one (about 1 in 100).
        var pops = jackpots["data"]!.AsArray().Select(pop => (pop!["dn"]!.GetValue<string>(), pop["jpType"]!.GetValue<string>())).ToList();
        Assert.Equal(1 + boughtSteps.Count(frame => frame["jp"] is not null), pops.Count);
        Assert.All(pops, pop => Assert.Equal(("santashow1", "GRAND"), pop));

        // No session left: a free spin and a tumble are told there is none. Closed: the join still answers, the paid spin is refused 0029.
        Assert.Equal("0007", await RefusedAsync(second, token, "fg", []));
        Assert.Equal("0007", await RefusedAsync(second, token, "rg", []));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(SantaGame.Gid, open: false, "the tests", "closed for the tests", Ct));
        Assert.Equal(10, (await JoinAsync(second, token))["jp"]!.AsObject().Count);
        Assert.Equal("0029", await RefusedAsync(second, token, "ng", new JsonObject { ["bId"] = "41" }));
    }

    /// <summary>The client's own loop: <c>rg</c> on a frame with <c>rRe</c>, <c>fg</c> while spins are left, until the session ends or the test says stop.</summary>
    private static async Task<List<JsonObject>> PlayAsync(Cc30Client client, string token, JsonObject last, Func<JsonObject, bool> until)
    {
        var steps = new List<JsonObject>();
        while (last["isF"]!.GetValue<string>() == "F" && !until(last))
        {
            last = await StepAsync(client, token, last["rRe"] is not null ? "rg" : "fg", []);
            var tumble = last["s"]!.GetValue<int>() == 8;
            Assert.True(!tumble || last["ss"]!.GetValue<int>() is 81 or 82, last.ToJsonString());
            steps.Add(last);
            Assert.True(steps.Count < 300, "A session ends.");
        }

        return steps;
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

        // More than 60 messages in a row close a cc30 socket ("too many frames"): a long session is paced.
        await Task.Delay(TimeSpan.FromMilliseconds(200), Ct);
        return message.Data;
    }

    private static string NewCommand() => "9780---" + Guid.NewGuid().ToString("D");

    private async Task<SantaHost> HostAsync()
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(SantaGame.Gid, open: true, "the tests", "open for the tests", Ct));
        return new SantaHost(db);
    }

    /// <summary>The real game host on an in-memory server and a fresh database; public sign-up closed, so an operator's order is laid.</summary>
    private sealed class SantaHost : WebApplicationFactory<Program>
    {
        public SantaHost(TestDatabase db)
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-santa", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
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
                $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES ({SantaGame.Gid}, {playerId}, {kind}, {(tier is { } t ? ((short)t).ToString(CultureInfo.InvariantCulture) : "NULL")}, 'the tests')");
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
