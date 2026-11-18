using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.LanSinh;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Slots.LanSinh;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Lân Sinh Phú Quý end to end (docs/HOP-DONG-SLOT-CC30-WAYS.md §2; THIET-KE §7.2 step LE) — the real game host, a real database, the
/// socket spoken as the slot client speaks it. The join tells the ten bets, the big wins and every level's Lân (<c>ed</c>) and the 40
/// jackpots; a paid spin's frame carries the stopped grid and the Lân; an operator's Lì Xì opens on the next spin, is left after a pick,
/// resumed on a new socket and won with its pool and two extras; a glt tells the newest step; an operator's free spins play out; a
/// closed game refuses the spin.
/// </summary>
public sealed class LanSinhGatewayTests(PostgresFixture fixture)
{
    private const string Service = LanSinhFrames.ServiceId;
    private const long Grant = 100_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_player_spins_opens_li_xi_leaves_it_comes_back_wins_it_and_plays_free_spins_out()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("lansinh01", "lansinhshow1");
        var token = player.Tokens.AccessToken;
        var userId = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        string lastCell;
        string spinId;
        string openedId;
        await using (var first = await host.ConnectAsync(token))
        {
            var join = await JoinAsync(first, token);
            Assert.Equal("1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000", join["exD"]!["mb"]!.GetValue<string>());
            Assert.Null(join["exD"]!["eb"]);
            Assert.StartsWith("bw:10;20;30#amc:10-0-0;20-0-0;", join["exD"]!["ed"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.EndsWith(";a0-0-0", join["exD"]!["ed"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.Equal("presence-9738-jackpot", join["gCN"]!.GetValue<string>());
            var pools = join["jp"]!.AsObject();
            Assert.Equal(40, pools.Count);
            Assert.Equal(1_000_000_000, pools["9738_a_GRAND"]!.GetValue<long>());
            Assert.Equal(1_000_000, pools["9738_5_MINI"]!.GetValue<long>());
            Assert.Null(join[userId]);

            // A paid spin of "50" that pays nothing: the stopped grid, the grid read, the level's Lân.
            await host.OrderAsync(player.PlayerId, LanSinhOrders.Nothing);
            var spin = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "50" });
            Assert.Equal((1, 1, Service, "50", "T"), (spin["v"]!.GetValue<int>(), spin["s"]!.GetValue<int>(), spin["sId"]!.GetValue<string>(), spin["bId"]!.GetValue<string>(), spin["isF"]!.GetValue<string>()));
            Assert.Equal(20, spin["mx"]!.AsArray().Count);
            Assert.Equal(20, spin["mx0"]!.AsArray()[0]!.GetValue<string>().Split(':').Length);
            Assert.Matches("^0:[0-9]+$", spin["ami"]!.GetValue<string>());
            Assert.Null(spin["pl"]);
            spinId = spin["id"]!.GetValue<string>();

            // An operator's Lì Xì with MAJOR: the spin opens it, twelve envelopes closed; one pick, then the player leaves.
            await host.OrderAsync(player.PlayerId, LanSinhOrders.Envelopes, JackpotTier.Major);
            var opened = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "50" });
            Assert.Equal((1, 1, 1, 11, "F", "0:0"), (opened["bg"]!.GetValue<int>(), opened["bRe"]!.GetValue<int>(), opened["bTa"]!.GetValue<int>(), opened["bpRe"]!.GetValue<int>(), opened["isF"]!.GetValue<string>(), opened["ami"]!.GetValue<string>()));
            Assert.Equal(Enumerable.Range(0, 12), opened["lrea"]!.AsArray().Select(cell => cell!.GetValue<int>()));
            openedId = opened["id"]!.GetValue<string>();
            var pick = await StepAsync(first, token, "mg", new JsonObject { ["cOp"] = 7 });
            Assert.Equal((4, 2), (pick["s"]!.GetValue<int>(), pick["v"]!.GetValue<int>()));
            Assert.StartsWith("7:", Assert.Single(pick["lreu"]!.AsArray())!.GetValue<string>(), StringComparison.Ordinal);
            Assert.DoesNotContain(7, pick["lrea"]!.AsArray().Select(cell => cell!.GetValue<int>()));
            lastCell = pick["lreu"]!.AsArray()[0]!.GetValue<string>();
        }

        // Back on a new socket: the join resumes Lì Xì with the envelope opened.
        await using var second = await host.ConnectAsync(token);
        var again = await JoinAsync(second, token);
        var resumed = again[userId]!.AsObject();
        Assert.Equal(("F", 4, 1), (resumed["isF"]!.GetValue<string>(), resumed["s"]!.GetValue<int>(), resumed["bRe"]!.GetValue<int>()));
        Assert.Equal(lastCell, Assert.Single(resumed["lreu"]!.AsArray())!.GetValue<string>());
        Assert.Equal(20, resumed["nMx"]!.AsArray().Count);

        // Picked out: MAJOR pops with its pool (its seed, and 0.3% of the two paid spins of "50") and two extras of 250 coins.
        var steps = await PlayOutAsync(second, token, resumed);
        var last = steps[^1];
        Assert.Equal("T", last["isF"]!.GetValue<string>());
        var pop = Assert.Single(steps, step => step["jp"] is not null);
        Assert.StartsWith("9738_5_MAJOR;", Assert.Single(pop["jp"]!.AsArray())!.GetValue<string>(), StringComparison.Ordinal);
        var pool = pop["jpAmt"]!.GetValue<long>();
        Assert.Equal(10_000_000 + (2 * 60), pool);
        Assert.Equal(pool + 500_000, pop["wa"]!.GetValue<long>());
        Assert.Null(pop["bRe"]);

        // A glt tells the newest step under its command.
        await second.RequestAsync("glt", new JsonObject { ["stateType"] = Service, ["sId"] = Service, ["objectId"] = userId, ["tkn"] = token, ["cId"] = NewCommand() });
        var pushed = (await second.NextAsync(m => m.Event == "state-pushed", Ct)).Data;
        Assert.Equal(last["cId"]!.GetValue<string>(), pushed["cIdt"]!.GetValue<string>());
        Assert.Equal(last["v"]!.GetValue<int>(), pushed["v"]!.GetValue<int>());

        // An operator's 8 free spins: fg 8, fRe counts down, the last ends the session; the Lân of "50" is in the database as its frames tell.
        await host.OrderAsync(player.PlayerId, LanSinhOrders.FreeSpins8);
        var free = await StepAsync(second, token, "ng", new JsonObject { ["bId"] = "50" });
        Assert.Equal((8, 8, 8, "F"), (free["fg"]!.GetValue<int>(), free["fRe"]!.GetValue<int>(), free["fta"]!.GetValue<int>(), free["isF"]!.GetValue<string>()));
        Assert.StartsWith("A;", Assert.Single(free["pl"]!.AsArray(), line => line!.GetValue<string>().StartsWith("A;", StringComparison.Ordinal))!.GetValue<string>(), StringComparison.Ordinal);
        var end = (await PlayOutAsync(second, token, free))[^1];
        Assert.Equal("T", end["isF"]!.GetValue<string>());
        Assert.Equal(end["ami"]!.GetValue<string>().Split(':')[1], (await CarriedAsync(host, player.PlayerId, 5)).ToString(CultureInfo.InvariantCulture));

        // The history over the real host (docs/HOP-DONG-SLOT-CC30-WAYS.md §2.11): the three sessions newest first; Lì Xì's summary, its
        // picks one tab at the last, that tab's envelopes and pool; everyone's MAJOR among the pops.
        using var http = host.CreateClient();
        var page = (await GetAsync(http, token, "/cc30/history/getHistoryUserSpins?serviceId=9738&from=0&size=6"))["data"]!;
        Assert.Equal(3, page["total"]!.GetValue<long>());
        Assert.Equal(
            [free["id"]!.GetValue<string>(), openedId, spinId],
            page["resultList"]!.AsArray().Select(row => row!["sessionId"]!.GetValue<string>()));
        await Cc30HistoryRows.AssertAsync(host.Db, page, lines: null, free: [free["id"]!.GetValue<string>()], plain: [openedId, spinId]);
        var summary = (await GetAsync(http, token, $"/cc30/history/getHistoryUserSpinSummary?serviceId=9738&psId={openedId}"))["data"]!;
        var item = summary["resultList"]!.AsArray().Single()!;
        Assert.Equal(pool + 500_000, item["totalBonusWinAmount"]!.GetValue<long>());
        // The popup's jackpot line (no bonus line in BetHistory9738.prefab): the base's totalJpWinAmount, then the version's metaData over it.
        Assert.Equal(pool + 500_000, item["totalJpWinAmount"]!.GetValue<long>());
        Assert.Equal(pool + 500_000, item["metaData"]!["totalJpBonusWinAmount"]!.GetValue<long>());
        Assert.Contains(item["jpInfo"]!.AsArray(), entry => entry!["id"]!.GetValue<string>() == "9738_5_MAJOR");
        var scroll = summary["scroll"]!.AsArray().Select(entry => entry!.GetValue<string>()).ToList();
        Assert.Equal("0:normal:0:0:0:0", scroll[0]);
        var won = scroll.Single(entry => entry.EndsWith(":" + pool.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        Assert.Contains(":bonus:", won, StringComparison.Ordinal);
        var tab = (await GetAsync(http, token, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9738&psId={openedId}&from={won.Split(':')[0]}&size=1&scroll=true"))["data"]!;
        var bonus = tab["resultList"]!.AsArray().Single()!;
        Assert.Equal(("bonus", 500_000L), (bonus["mode"]!.GetValue<string>(), bonus["winAmount"]!.GetValue<long>()));
        Assert.Equal(("9738_5_MAJOR", pool), (bonus["latestWinJackpotInfo"]![0]!["jackpotId"]!.GetValue<string>(), bonus["latestWinJackpotInfo"]![0]!["jackpotAmount"]!.GetValue<long>()));
        Assert.True(bonus["result"]!["metaDataDetail"]!["lreu"]!.AsArray().Count >= 3);
        var jackpots = await GetAsync(http, token, "/cc30/jackpothistory/slot?serviceId=kts_9738&from=0&size=8&type=GRAND-MAJOR&betIds=10-20-30-40-50-60");
        Assert.Contains(jackpots["data"]!.AsArray(), pop => pop!["dn"]!.GetValue<string>() == "lansinhshow1" && pop["jpType"]!.GetValue<string>() == "MAJOR");
    }

    private static async Task<JsonNode> GetAsync(HttpClient http, string token, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Authorization", token);
        using var response = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    [Fact]
    public async Task A_closed_game_is_joined_and_its_paid_spin_refused()
    {
        await using var host = await HostAsync(open: false);
        var player = await host.SignUpAsync("lansinh02", "lansinhshow2");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        var join = await JoinAsync(client, token);
        Assert.Equal(40, join["jp"]!.AsObject().Count);

        var command = NewCommand();
        await client.RequestAsync("ng", new JsonObject { ["bId"] = "50", ["tkn"] = token, ["sId"] = Service, ["cId"] = command });
        var refused = (await client.NextAsync(m => m.Event == "error-pushed", Ct)).Payload.AsArray()[0]!.AsObject();
        Assert.Equal((command, "0029"), (refused["cId"]!.GetValue<string>(), refused["cd"]!.GetValue<string>()));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_session WHERE player_id = {player.PlayerId}"));
    }

    // Every later step to the session's end as the client sends it, from the frame it last read: a pick of the first closed envelope
    // while Lì Xì waits (bRe), else a free spin.
    private static async Task<List<JsonObject>> PlayOutAsync(Cc30Client client, string token, JsonObject frame)
    {
        var frames = new List<JsonObject>();
        while (frame["isF"]!.GetValue<string>() != "T")
        {
            frame = frame["bRe"] is not null
                ? await StepAsync(client, token, "mg", new JsonObject { ["cOp"] = frame["lrea"]!.AsArray()[0]!.GetValue<int>() })
                : await StepAsync(client, token, "fg", new JsonObject());
            frames.Add(frame);
            Assert.True(frames.Count < 200, "A session ends.");
            await Task.Delay(50, Ct);
        }

        return frames;
    }

    private static async Task<int> CarriedAsync(LanSinhHost host, long playerId, int level)
    {
        var state = await host.Db.ScalarAsync<string>($"SELECT state::text FROM game.cc30_slot_carry WHERE player_id = {playerId} AND game_id = {LanSinhGame.Gid} AND bet_level = {level}");
        return LanSinhGame.CarryOf(new Cc30SlotCarries(new Dictionary<int, string> { [level] = state }), level).Wilds;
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
        return message.Data;
    }

    private static string NewCommand() => "9738---" + Guid.NewGuid().ToString("D");

    private async Task<LanSinhHost> HostAsync(bool open)
    {
        var db = await fixture.CreateDatabaseAsync();
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(LanSinhGame.Gid, open: true, "the tests", "open for the tests", Ct));
        }

        return new LanSinhHost(db);
    }

    /// <summary>The real game host on an in-memory server and a fresh database; public sign-up closed, so an operator's order is laid.</summary>
    private sealed class LanSinhHost : WebApplicationFactory<Program>
    {
        public LanSinhHost(TestDatabase db)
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-lansinh", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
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
                $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES ({LanSinhGame.Gid}, {playerId}, {kind}, {(tier is { } t ? ((short)t).ToString(CultureInfo.InvariantCulture) : "NULL")}, 'the tests')");
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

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
