using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.Frankenstein;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Slots.Frankenstein;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Frankenstein end to end (docs/THIET-KE-SLOT-CC30-RESPIN.md §10.2 step E) — the real game host, a real database, the socket spoken as
/// the vendor's slot library speaks it (docs/HOP-DONG-SLOT-CC30-RESPIN.md §3.1): the join tells the ten totals keyed 1 to 9 and "a", the
/// big wins and the ten GRANDs; a paid spin of a whole Mega pin opens the free game (<c>nm</c> 2), whose five Mini pins send the client to
/// respin (<c>nm</c> 8), each respin framed <c>s</c> 8 with the cells it drew again, to the chain's end; a session left mid-chain is
/// resumed; a respin the session does not wait for is refused <c>0036</c>; a closed game refuses the spin; the history by mode.
/// </summary>
public sealed class FrankensteinGatewayTests(PostgresFixture fixture)
{
    private const string Service = FrankensteinFrames.ServiceId;
    private const long Grant = 200_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_whole_mega_pin_opens_the_free_game_its_pins_respin_to_the_chains_end_and_a_session_left_mid_chain_is_resumed()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("franken01", "frankshow1");
        var token = player.Tokens.AccessToken;
        var userId = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        int version;
        await using (var first = await host.ConnectAsync(token))
        {
            var join = await JoinAsync(first, token);
            Assert.Equal("1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000", join["exD"]!["mb"]!.GetValue<string>());
            Assert.Equal("bw:20;50;80", join["exD"]!["ed"]!.GetValue<string>());
            Assert.Null(join["exD"]!["ec"]);
            Assert.Equal("presence-9765-jackpot", join["gCN"]!.GetValue<string>());
            var pools = join["jp"]!.AsObject();
            Assert.Equal(10, pools.Count);
            Assert.Equal(750_000_000, pools["9765_a_GRAND"]!.GetValue<long>());
            Assert.Equal(750_000, pools["9765_1_GRAND"]!.GetValue<long>());

            // An order's free game with the GRAND: the paid spin of "a0" shows a whole Mega pin and sends the client to the free game.
            await host.OrderAsync(player.PlayerId, FrankensteinOrders.FreeGame, JackpotTier.Grand);
            var spin = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "a0", ["l"] = "VI" });
            Assert.Equal((1, 1, 2, "a0", 10), (spin["v"]!.GetValue<int>(), spin["s"]!.GetValue<int>(), spin["nm"]!.GetValue<int>(), spin["bId"]!.GetValue<string>(), spin["fg"]!.GetValue<int>()));
            Assert.Equal(Megas(spin), Cells(spin, "A"));

            // Free spins and respins as each frame's next mode asks, to a respin whose chain goes on (the order's has one, at least):
            // a free spin is s 2 by 1:2, its trigger tells no nIr; a respin s 8 by 1:2:8, the cells it drew again the frame before's rSi,
            // every pin of that frame held, no free spin spent.
            var step = spin;
            while (true)
            {
                var asked = step["nm"]!.GetValue<int>();
                var frame = await StepAsync(first, token, asked == 8 ? "rg" : "fg", []);
                if (asked == 8)
                {
                    Assert.Equal((8, "1:2:8"), (frame["s"]!.GetValue<int>(), frame["fm"]!.GetValue<string>()));
                    Assert.Equal(step["rSi"]!.ToJsonString(), frame["nIr"]!.ToJsonString());
                    Assert.All(Cells(step, "A1"), cell => Assert.Equal("A1", frame["mx"]![cell]!.GetValue<string>()));
                    Assert.Equal(step["fRe"]?.GetValue<int>(), frame["fRe"]?.GetValue<int>());
                }
                else
                {
                    Assert.Equal((2, "1:2"), (frame["s"]!.GetValue<int>(), frame["fm"]!.GetValue<string>()));
                    Assert.Null(frame["nIr"]);
                }

                Assert.Equal(frame["nm"]!.GetValue<int>() == 8, frame["rSi"] is not null && frame["rRe"] is not null);
                step = frame;
                if (asked == 8 && frame["nm"]!.GetValue<int>() == 8)
                {
                    break;
                }

                Assert.Equal("F", frame["isF"]!.GetValue<string>());
            }

            version = step["v"]!.GetValue<int>();
        }

        // Back on a new socket: the join resumes the chain — its grid, its pins to hold, nm 8 — and the client's rg goes on from it.
        await using var second = await host.ConnectAsync(token);
        var again = await JoinAsync(second, token);
        var resumed = again[userId]!.AsObject();
        Assert.Equal((version, 8, "1:2:8", 8, 1, "a0"), (resumed["v"]!.GetValue<int>(), resumed["s"]!.GetValue<int>(), resumed["fm"]!.GetValue<string>(),
            resumed["nm"]!.GetValue<int>(), resumed["rRe"]!.GetValue<int>(), resumed["bId"]!.GetValue<string>()));
        Assert.Equal(15, resumed["mx"]!.AsArray().Count);
        var next = await StepAsync(second, token, "rg", []);
        Assert.Equal(version + 1, next["v"]!.GetValue<int>());
        var frames = await PlayOutAsync(second, token, next);
        var last = frames[^1];
        Assert.Equal(("T", 1), (last["isF"]!.GetValue<string>(), last["nm"]!.GetValue<int>()));
        Assert.Null(last["fRe"]);
        var pop = Assert.Single(frames.Prepend(next), frame => frame["jp"] is not null);
        Assert.StartsWith("9765_a_GRAND;", pop["jp"]![0]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal((8, 15), (pop["s"]!.GetValue<int>(), Cells(pop, "A1").Count()));
        Assert.True(pop["rta"]!.GetValue<int>() > 0);

        // A glt tells the newest step under its command.
        await second.RequestAsync("glt", new JsonObject { ["stateType"] = Service, ["sId"] = Service, ["objectId"] = userId, ["tkn"] = token, ["cId"] = NewCommand() });
        var pushed = (await second.NextAsync(m => m.Event == "state-pushed", Ct)).Data;
        Assert.Equal(last["cId"]!.GetValue<string>(), pushed["cIdt"]!.GetValue<string>());
        await host.AssertNoCc30MoneyLeftUnbalancedAsync();
    }

    [Fact]
    public async Task A_respin_the_session_does_not_wait_for_is_refused_0036_and_the_paid_game_never_waits_for_one()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("franken02", "frankshow2");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);

        // No session: the client is told there is none.
        Assert.Equal("0007", await RefusedAsync(client, token, "rg"));

        // Six pins ordered: the paid spin pays their cash and ends the session; no respin follows it.
        await host.OrderAsync(player.PlayerId, 6);
        var cash = await StepAsync(client, token, "ng", new JsonObject { ["bId"] = "40" });
        Assert.Equal((1, "T", 50_000L), (cash["nm"]!.GetValue<int>(), cash["isF"]!.GetValue<string>(), cash["icAmt"]!.GetValue<long>()));
        Assert.Equal("0007", await RefusedAsync(client, token, "rg"));

        // A free game waits for a free spin: a respin is refused 0036, the free spin is played.
        await host.OrderAsync(player.PlayerId, FrankensteinOrders.FreeGame);
        await StepAsync(client, token, "ng", new JsonObject { ["bId"] = "40" });
        Assert.Equal("0036", await RefusedAsync(client, token, "rg"));
        var free = await StepAsync(client, token, "fg", []);
        Assert.Equal((2, 9, 10), (free["s"]!.GetValue<int>(), free["fRe"]!.GetValue<int>(), free["fta"]!.GetValue<int>()));
    }

    [Fact]
    public async Task A_closed_game_is_joined_and_its_paid_spin_refused()
    {
        await using var host = await HostAsync(open: false);
        var player = await host.SignUpAsync("franken03", "frankshow3");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        Assert.Equal(10, (await JoinAsync(client, token))["jp"]!.AsObject().Count);

        var command = NewCommand();
        await client.RequestAsync("ng", new JsonObject { ["bId"] = "10", ["tkn"] = token, ["sId"] = Service, ["cId"] = command });
        var refused = (await client.NextAsync(m => m.Event == "error-pushed", Ct)).Payload.AsArray()[0]!.AsObject();
        Assert.Equal((command, "0029"), (refused["cId"]!.GetValue<string>(), refused["cd"]!.GetValue<string>()));
    }

    /// <summary>
    /// The four history calls over the real host (docs/HOP-DONG-SLOT-CC30-RESPIN.md §3.9.3): a player's own finished sessions, a free
    /// game's summary and steps by mode ("normal", "free", "respin"), a respin's detail with <c>result.metaDataDetail</c> and its lines as
    /// an array, and everyone's GRANDs.
    /// </summary>
    [Fact]
    public async Task The_history_tells_frankensteins_sessions_their_free_spins_and_respins_by_mode_and_everyones_grands()
    {
        await using var host = await HostAsync(open: true);
        var a = await host.SignUpAsync("franken04", "frankshow4");
        var store = host.Services.GetRequiredService<Cc30SlotSessionStore>();

        await host.OrderAsync(a.PlayerId, FrankensteinOrders.FreeGame, JackpotTier.Grand);
        var grand = await SpinAsync(host, store, a, "40");
        var steps = await PlayOutAsync(store, a);
        Assert.Contains(steps, step => step.JackpotTier == JackpotTier.Grand);
        using var http = host.CreateClient();

        var page = (await GetAsync(http, a, "/cc30/history/getHistoryUserSpins?serviceId=9765&from=0&size=7&c=VND"))["data"]!;
        Assert.Equal(1, page["total"]!.GetValue<long>());
        Assert.Equal([Id(grand)], page["resultList"]!.AsArray().Select(row => row!["sessionId"]!.GetValue<string>()));
        await Cc30HistoryRows.AssertAsync(host.Db, page, lines: 20, free: [Id(grand)], plain: []);

        var summary = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinSummary?serviceId=9765&psId={Id(grand)}"))["data"]!;
        var scroll = summary["scroll"]!.AsArray().Select(entry => entry!.GetValue<string>()).ToList();
        Assert.Equal("0:normal", scroll[0]);
        Assert.Equal(FrankensteinGame.FreeSpins, scroll.Count(entry => entry.EndsWith(":free", StringComparison.Ordinal)));
        Assert.Equal(steps.Count(step => step.Command == PlayCommand.Respin), scroll.Count(entry => entry.EndsWith(":respin", StringComparison.Ordinal)));
        var total = summary["resultList"]!.AsArray().Single()!;
        Assert.Equal(grand.Paid + steps.Sum(step => step.Paid), total["totalWinAmount"]!.GetValue<long>());
        Assert.True(total["totalJpWinAmount"]!.GetValue<long>() >= 7_500_000);

        var at = steps.FindIndex(step => step.JackpotTier is not null) + 1;
        var popped = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9765&psId={Id(grand)}&from={at}&size=1&scroll=true"))["data"]!["resultList"]![0]!;
        Assert.Equal("respin", popped["mode"]!.GetValue<string>());
        Assert.True(popped["result"]!["metaDataDetail"]!["jpAmt"]!.GetValue<long>() >= 7_500_000);
        Assert.NotNull(popped["paylines"]!.AsArray());
        Assert.Equal(15, popped["matrixResult"]!.AsArray().Count);

        // The popup asks it with no Authorization (slotlib.ts:7088-7099): answered all the same.
        var jackpots = await GetWithoutTokenAsync(http, "/cc30/jackpothistory/slot?serviceId=kts_9765&from=0&size=7&type=GRAND-MAJOR&betIds=1-2-3-4-5-6-7-8-9-a&c=VND");
        Assert.Equal(("frankshow4", "GRAND"), jackpots["data"]!.AsArray().Select(pop => (pop!["dn"]!.GetValue<string>(), pop["jpType"]!.GetValue<string>())).Single());
    }

    private static string Id(Cc30SlotPlayed played) => played.PublicId.ToString("D");

    private static IEnumerable<int> Cells(JsonObject frame, string code) =>
        frame["mx"]!.AsArray().Select((cell, at) => (cell!.GetValue<string>(), at)).Where(entry => entry.Item1 == code).Select(entry => entry.at);

    private static readonly string[] MegaKeys = ["fBi", "hBi"];

    // Every cell the frame's Mega pins cover, whole (fBi) and cut (hBi): the client throws on an "A" none covers.
    private static IEnumerable<int> Megas(JsonObject frame) =>
        MegaKeys.SelectMany(key => frame[key]?.AsArray() ?? [])
            .SelectMany(entry => entry!.GetValue<string>().Split(',').Select(cell => int.Parse(cell, CultureInfo.InvariantCulture))).Order();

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

    /// <summary>A paid spin through the host's own store, under the player's newest login: as the socket plays it.</summary>
    private static async Task<Cc30SlotPlayed> SpinAsync(FrankensteinHost host, Cc30SlotSessionStore store, SignedIn player, string betId)
    {
        var login = await host.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {player.PlayerId}");
        var result = await store.SpinAsync(new Cc30SpinOrder(await store.NextSessionIdAsync(Ct), Guid.NewGuid(), FrankensteinGame.Gid, player.PlayerId, login, betId, NewCommand()), Ct);
        return result.Played ?? throw new Xunit.Sdk.XunitException($"The paid spin was refused: {result.Refusal}.");
    }

    /// <summary>Every later step of the player's open session, through the host's store, to its end.</summary>
    private static async Task<List<Cc30SlotPlayed>> PlayOutAsync(Cc30SlotSessionStore store, SignedIn player)
    {
        var steps = new List<Cc30SlotPlayed>();
        while (await store.OpenSessionOfAsync(player.PlayerId, FrankensteinGame.Gid, Ct) is { } open)
        {
            var result = await store.AdvanceAsync(new Cc30StepOrder(FrankensteinGame.Gid, player.PlayerId, NewCommand(), open.Next, 0), Ct);
            steps.Add(result.Played ?? throw new Xunit.Sdk.XunitException($"A step was refused: {result.Refusal}."));
            Assert.True(steps.Count < 300, "A session ends.");
        }

        return steps;
    }

    /// <summary>The steps the client asks for by each frame's next mode — 8 a respin, 2 a free spin — to the session's end.</summary>
    private static async Task<List<JsonObject>> PlayOutAsync(Cc30Client client, string token, JsonObject last)
    {
        var frames = new List<JsonObject>();
        while (last["isF"]!.GetValue<string>() == "F")
        {
            last = await StepAsync(client, token, last["nm"]!.GetValue<int>() == 8 ? "rg" : "fg", []);
            frames.Add(last);
            Assert.True(frames.Count < 300, "A session ends.");
        }

        return frames;
    }

    private static async Task<string> RefusedAsync(Cc30Client client, string token, string eventName)
    {
        var command = NewCommand();
        await client.RequestAsync(eventName, new JsonObject { ["tkn"] = token, ["sId"] = Service, ["cId"] = command });
        var refused = (await client.NextAsync(m => m.Event == "error-pushed", Ct)).Payload.AsArray()[0]!.AsObject();
        Assert.Equal(command, refused["cId"]!.GetValue<string>());
        return refused["cd"]!.GetValue<string>();
    }

    // The library's join (SL:7859-7872): its code, its env, the token — no eId, which Na Tra's sends.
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
        Assert.Null(message.Data["opt"]);
        return message.Data;
    }

    private static string NewCommand() => "9765---" + Guid.NewGuid().ToString("D");

    private async Task<FrankensteinHost> HostAsync(bool open)
    {
        var db = await fixture.CreateDatabaseAsync();
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(FrankensteinGame.Gid, open: true, "the tests", "open for the tests", Ct));
        }

        return new FrankensteinHost(db);
    }

    /// <summary>The real game host on an in-memory server and a fresh database; public sign-up closed, so an operator's order is laid.</summary>
    private sealed class FrankensteinHost : WebApplicationFactory<Program>
    {
        public FrankensteinHost(TestDatabase db)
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-franken", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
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
                $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES ({FrankensteinGame.Gid}, {playerId}, {kind}, {(tier is { } t ? ((short)t).ToString(CultureInfo.InvariantCulture) : "NULL")}, 'the tests')");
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
