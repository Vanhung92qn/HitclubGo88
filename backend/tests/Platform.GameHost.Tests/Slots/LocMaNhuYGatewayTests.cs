using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.LocMaNhuY;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Slots.LocMaNhuY;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Lộc Mã Như Ý end to end (docs/THIET-KE-LOC-MA-NHU-Y.md §4 steps E–H) — the real game host, a real database, the socket spoken as the
/// vendor's slot library speaks it: the join tells the ten totals, the big wins after which a "#" and the boards the levels carry, and the
/// ten GRANDs; an order's "Mã Đáo Thành Công" opens the free game on two Scatters, whose spins walk Horses off the grid to the eighth point
/// and the GRAND; a session left mid-game is resumed on its free board and its bar; a glt tells the newest step; the four history calls;
/// a closed game refuses the paid spin.
/// </summary>
public sealed class LocMaNhuYGatewayTests(PostgresFixture fixture)
{
    private const string Service = LocMaNhuYFrames.ServiceId;
    private const long Grant = 200_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_free_game_walks_horses_to_the_grand_a_session_left_mid_game_is_resumed_and_the_history_tells_it()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("locmanhuy01", "locshow1");
        var token = player.Tokens.AccessToken;
        var userId = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        int version;
        string session;
        await using (var first = await host.ConnectAsync(token))
        {
            var join = await JoinAsync(first, token);
            Assert.Equal("1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000", join["exD"]!["mb"]!.GetValue<string>());
            Assert.Equal("bw:20;50;80#", join["exD"]!["ed"]!.GetValue<string>());
            Assert.Null(join["exD"]!["ec"]);
            Assert.Equal("presence-9756-jackpot", join["gCN"]!.GetValue<string>());
            var pools = join["jp"]!.AsObject();
            Assert.Equal(10, pools.Count);
            Assert.Equal(500_000_000, pools["9756_a_GRAND"]!.GetValue<long>());
            Assert.Equal(50_000_000, pools["9756_7_GRAND"]!.GetValue<long>());

            // A plain paid spin: s 1, its board on the frame.
            var plain = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "70", ["l"] = "VI" });
            Assert.Equal((1, "1", "70"), (plain["s"]!.GetValue<int>(), plain["fm"]!.GetValue<string>(), plain["bId"]!.GetValue<string>()));
            Assert.Equal((15, 5, 2), (plain["mx"]!.AsArray().Count, plain["mWr"]!.AsArray().Count, plain["sSm"]!.AsArray().Count));
            Assert.Null(plain["opt"]);
            if (plain["isF"]!.GetValue<string>() == "F")
            {
                await PlayOutAsync(first, token, plain);
            }

            // "Mã Đáo Thành Công": two Scatters open the free game; its spins walk Bronze Horses off the grid.
            await host.OrderAsync(player.PlayerId, LocMaNhuYOrders.FreeGame, JackpotTier.Grand);
            var spin = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "70", ["l"] = "VI" });
            Assert.Equal((1, 2, 8, 8, 8, "F"), (spin["s"]!.GetValue<int>(), spin["nm"]!.GetValue<int>(), spin["fg"]!.GetValue<int>(),
                spin["fRe"]!.GetValue<int>(), spin["fta"]!.GetValue<int>(), spin["isF"]!.GetValue<string>()));
            Assert.Equal("[\"A\",\"A\"]", spin["sSm"]!.ToJsonString());
            session = spin["id"]!.GetValue<string>();
            var step = spin;
            for (var free = 1; free <= 5; free++)
            {
                step = await StepAsync(first, token, "fg", []);
                Assert.Equal((2, "1", 2), (step["s"]!.GetValue<int>(), step["fm"]!.GetValue<string>(), step["nm"]!.GetValue<int>()));
                Assert.Equal("[\"R1\",\"R3\"]", step["sSm"]!.ToJsonString());
                Assert.NotNull(step["mx0"]);
            }

            Assert.Equal(2, step["jPr"]!.GetValue<int>());
            version = step["v"]!.GetValue<int>();
        }

        // Back on a new socket: the join tells level 7's board (its two Scatters) and resumes the free game on its own board and bar.
        await using var second = await host.ConnectAsync(token);
        var again = await JoinAsync(second, token);
        Assert.StartsWith("bw:20;50;80#nmx70@m:", again["exD"]!["ed"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.EndsWith("@s:A,A", again["exD"]!["ed"]!.GetValue<string>(), StringComparison.Ordinal);
        var resumed = again[userId]!.AsObject();
        Assert.Equal((session, version, 2, "1", 2, 2, "70"), (resumed["id"]!.GetValue<string>(), resumed["v"]!.GetValue<int>(), resumed["s"]!.GetValue<int>(),
            resumed["fm"]!.GetValue<string>(), resumed["nm"]!.GetValue<int>(), resumed["jPr"]!.GetValue<int>(), resumed["bId"]!.GetValue<string>()));
        Assert.Equal(15, resumed["fMx"]!.AsArray().Count);
        Assert.Equal(15, resumed["nMx"]!.AsArray().Count);
        var frames = await PlayOutAsync(second, token, resumed);
        Assert.Equal(version + 1, frames[0]["v"]!.GetValue<int>());
        var last = frames[^1];
        Assert.Equal(("T", 1, 8), (last["isF"]!.GetValue<string>(), last["nm"]!.GetValue<int>(), last["jPr"]!.GetValue<int>()));
        Assert.Null(last["fRe"]);
        Assert.Null(last["wa"]);
        Assert.StartsWith("9756_7_GRAND;", last["jp"]![0]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.True(last["jpAmt"]!.GetValue<long>() >= 50_000_000);
        Assert.Single(frames, frame => frame["jp"] is not null);

        // A glt tells the newest step under its command.
        await second.RequestAsync("glt", new JsonObject { ["stateType"] = Service, ["sId"] = Service, ["objectId"] = userId, ["tkn"] = token, ["cId"] = NewCommand() });
        var pushed = (await second.NextAsync(m => m.Event == "state-pushed", Ct)).Data;
        Assert.Equal(last["cId"]!.GetValue<string>(), pushed["cIdt"]!.GetValue<string>());

        // The four history calls: the sessions, the free game's summary and steps by mode, a free spin's board, everyone's GRANDs.
        using var http = host.CreateClient();
        var page = (await GetAsync(http, player, "/cc30/history/getHistoryUserSpins?serviceId=9756&from=0&size=7&c=VND"))["data"]!;
        Assert.Contains(session, page["resultList"]!.AsArray().Select(row => row!["sessionId"]!.GetValue<string>()));
        Assert.Equal(20, page["resultList"]!.AsArray().First(row => row!["sessionId"]!.GetValue<string>() == session)!["bettingLines"]!.GetValue<int>());
        var summary = (await GetAsync(http, player, $"/cc30/history/getHistoryUserSpinSummary?serviceId=9756&psId={session}"))["data"]!;
        var scroll = summary["scroll"]!.AsArray().Select(entry => entry!.GetValue<string>()).ToList();
        Assert.Equal("0:normal", scroll[0]);
        Assert.Equal(5 + frames.Count, scroll.Count(entry => entry.EndsWith(":free", StringComparison.Ordinal)));
        Assert.True(summary["resultList"]!.AsArray().Single()!["totalJpWinAmount"]!.GetValue<long>() >= 50_000_000);
        var detail = (await GetAsync(http, player, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9756&psId={session}&from=3&size=1&scroll=true"))["data"]!["resultList"]![0]!;
        Assert.Equal(("free", 15), (detail["mode"]!.GetValue<string>(), detail["matrixResult"]!.AsArray().Count));
        Assert.Equal("[\"R1\",\"R3\"]", detail["result"]!["metaDataDetail"]!["sSm"]!.ToJsonString());
        Assert.Equal(5, detail["result"]!["metaDataDetail"]!["mWr"]!.AsArray().Count);
        // The popup asks it with no Authorization (slotlib.ts:7088-7099): answered all the same.
        var jackpots = await GetWithoutTokenAsync(http, "/cc30/jackpothistory/slot?serviceId=kts_9756&from=0&size=7&type=GRAND-MAJOR&betIds=1-2-3-4-5-6-7-8-9-a&c=VND");
        Assert.Equal(("locshow1", "GRAND"), jackpots["data"]!.AsArray().Select(pop => (pop!["dn"]!.GetValue<string>(), pop["jpType"]!.GetValue<string>())).Single());
        await host.AssertNoCc30MoneyLeftUnbalancedAsync();
    }

    [Fact]
    public async Task A_closed_game_is_joined_and_its_paid_spin_refused_and_a_step_without_a_session_is_told_there_is_none()
    {
        await using var host = await HostAsync(open: false);
        var player = await host.SignUpAsync("locmanhuy02", "locshow2");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        Assert.Equal(10, (await JoinAsync(client, token))["jp"]!.AsObject().Count);

        var command = NewCommand();
        await client.RequestAsync("ng", new JsonObject { ["bId"] = "10", ["tkn"] = token, ["sId"] = Service, ["cId"] = command });
        var refused = (await client.NextAsync(m => m.Event == "error-pushed", Ct)).Payload.AsArray()[0]!.AsObject();
        Assert.Equal((command, "0029"), (refused["cId"]!.GetValue<string>(), refused["cd"]!.GetValue<string>()));

        var free = NewCommand();
        await client.RequestAsync("fg", new JsonObject { ["tkn"] = token, ["sId"] = Service, ["cId"] = free });
        var none = (await client.NextAsync(m => m.Event == "error-pushed", Ct)).Payload.AsArray()[0]!.AsObject();
        Assert.Equal((free, "0007"), (none["cId"]!.GetValue<string>(), none["cd"]!.GetValue<string>()));
    }

    /// <summary>A call as the slotlib client makes the jackpot history's: no Authorization header at all.</summary>
    private static async Task<JsonNode> GetWithoutTokenAsync(HttpClient http, string path)
    {
        using var response = await http.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    private static async Task<JsonNode> GetAsync(HttpClient http, SignedIn player, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Authorization", player.Tokens.AccessToken);
        using var response = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    /// <summary>The free spins the client asks for while a frame says one waits (nm 2), to the session's end; 200 ms apart (60 frames a burst at most).</summary>
    private static async Task<List<JsonObject>> PlayOutAsync(Cc30Client client, string token, JsonObject last)
    {
        var frames = new List<JsonObject>();
        while (last["isF"]!.GetValue<string>() == "F")
        {
            Assert.Equal(2, last["nm"]!.GetValue<int>());
            last = await StepAsync(client, token, "fg", []);
            frames.Add(last);
            Assert.True(frames.Count < 300, "A session ends.");
            await Task.Delay(200, Ct);
        }

        return frames;
    }

    // The library's join (SL:7859-7872): its code, its env, the token — no eId.
    private static async Task<JsonObject> JoinAsync(Cc30Client client, string token)
    {
        var command = NewCommand();
        await client.RequestAsync("jg", new JsonObject { ["c"] = "", ["env"] = 1, ["tkn"] = token, ["sId"] = Service, ["cId"] = command });
        var join = (await client.NextAsync(m => m.Event == "client-join-game-result", Ct)).Data;
        Assert.Equal(command, join["cId"]!.GetValue<string>());
        return join;
    }

    /// <summary>A command as the slot library sends it, and its <c>state-updated</c>, which must name it.</summary>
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
        return message.Data;
    }

    private static string NewCommand() => "9756---" + Guid.NewGuid().ToString("D");

    private async Task<LocMaNhuYHost> HostAsync(bool open)
    {
        var db = await fixture.CreateDatabaseAsync();
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(LocMaNhuYGame.Gid, open: true, "the tests", "open for the tests", Ct));
        }

        return new LocMaNhuYHost(db);
    }

    /// <summary>The real game host on an in-memory server and a fresh database; public sign-up closed, so an operator's order is laid.</summary>
    private sealed class LocMaNhuYHost : WebApplicationFactory<Program>
    {
        public LocMaNhuYHost(TestDatabase db)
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-locmanhuy", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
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
                $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES ({LocMaNhuYGame.Gid}, {playerId}, {kind}, {(tier is { } t ? ((short)t).ToString(CultureInfo.InvariantCulture) : "NULL")}, 'the tests')");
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
