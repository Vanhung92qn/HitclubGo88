using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.Momotaro;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Slots.Momotaro;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Momotaro end to end (docs/THIET-KE-SLOT-CC30-RESPIN.md §10.3 step E) — the real game host, a real database, the socket spoken as the slot
/// client speaks it. The join tells the ten totals keyed 1 to 9 and "a", every level's Oni bar with the King's hearts and the bar's top, and
/// the ten GRANDs; a dog's paid spin asks for its respin (<c>rRe</c>), which the client's <c>rg</c> plays as 8 / 81 holding Momotaro and the
/// Oni; a session left at it is resumed with the paid grid and the respin; a full bar opens the free game against the King, and a respin the
/// session does not wait for is refused <c>0036</c>; a closed game refuses the spin; the history tells every step by its mode.
/// </summary>
public sealed class MomotaroGatewayTests(PostgresFixture fixture)
{
    private const string Service = MomotaroFrames.ServiceId;
    private const long Grant = 200_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_dogs_paid_spin_respins_on_rg_holding_momotaro_and_the_oni_and_a_session_left_at_it_is_resumed()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("momo0001", "momoshow1");
        var token = player.Tokens.AccessToken;
        var userId = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        int version;
        await using (var first = await host.ConnectAsync(token))
        {
            var join = await JoinAsync(first, token);
            Assert.Equal("1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000", join["exD"]!["mb"]!.GetValue<string>());
            Assert.Equal("bw:20;50;80#gp:1:0;2:0;3:0;4:0;5:0;6:0;7:0;8:0;9:0;a:0#okh:10#op:10", join["exD"]!["ed"]!.GetValue<string>());
            Assert.Null(join["exD"]!["eb"]);
            Assert.Equal("presence-9812-jackpot", join["gCN"]!.GetValue<string>());
            var pools = join["jp"]!.AsObject();
            Assert.Equal(10, pools.Count);
            Assert.Equal(800_000_000, pools["9812_a_GRAND"]!.GetValue<long>());
            Assert.Equal(800_000, pools["9812_1_GRAND"]!.GetValue<long>());

            // An order's dog: the paid spin of "a0" asks for its respin; rg draws every cell again but Momotaro and the Oni (CHC:660).
            await host.OrderAsync(player.PlayerId, MomotaroOrders.Dog);
            var spin = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "a0" });
            Assert.Equal((1, 1, 1, "a0", 1, 1), (spin["v"]!.GetValue<int>(), spin["s"]!.GetValue<int>(), spin["ss"]!.GetValue<int>(), spin["bId"]!.GetValue<string>(), spin["rRe"]!.GetValue<int>(), spin["rta"]!.GetValue<int>()));
            Assert.Contains(spin["mx"]!.AsArray(), cell => cell!.GetValue<string>() is "R1" or "K1");
            Assert.NotNull(spin["oP"]!.GetValue<string>());
            Assert.Null(spin["bwa"]);
            var respin = await StepAsync(first, token, "rg", []);
            Assert.Equal((2, 8, 81), (respin["v"]!.GetValue<int>(), respin["s"]!.GetValue<int>(), respin["ss"]!.GetValue<int>()));
            var drawn = (respin["mx0"] ?? respin["mx"])!.AsArray();
            Assert.All(Held(spin), cell => Assert.Equal(spin["mx"]![cell]!.GetValue<string>(), drawn[cell]!.GetValue<string>()));
            Assert.Null(respin["rRe"]);
            Assert.Equal("T", respin["isF"]!.GetValue<string>());

            // Another dog, left at its respin.
            await host.OrderAsync(player.PlayerId, MomotaroOrders.Dog);
            version = (await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "a0" }))["v"]!.GetValue<int>();
        }

        // Back on a new socket: the join resumes the respin — the paid grid, rRe, the bar — and the client's rg plays it.
        await using var second = await host.ConnectAsync(token);
        var again = await JoinAsync(second, token);
        var resumed = again[userId]!.AsObject();
        Assert.Equal((version, 8, 1, "a0"), (resumed["v"]!.GetValue<int>(), resumed["s"]!.GetValue<int>(), resumed["rRe"]!.GetValue<int>(), resumed["bId"]!.GetValue<string>()));
        Assert.Equal(24, resumed["nMx"]!.AsArray().Count);
        Assert.NotNull(resumed["oP"]!.GetValue<string>());
        Assert.Null(resumed["mx"]);
        var next = await StepAsync(second, token, "rg", []);
        Assert.Equal(version + 1, next["v"]!.GetValue<int>());
        var last = await PlayOutAsync(second, token, next);
        Assert.Equal("T", last["isF"]!.GetValue<string>());

        // A glt tells the newest step under its command.
        await second.RequestAsync("glt", new JsonObject { ["stateType"] = Service, ["sId"] = Service, ["objectId"] = userId, ["tkn"] = token, ["cId"] = NewCommand() });
        var pushed = (await second.NextAsync(m => m.Event == "state-pushed", Ct)).Data;
        Assert.Equal(last["cId"]!.GetValue<string>(), pushed["cIdt"]!.GetValue<string>());
        await host.AssertNoCc30MoneyLeftUnbalancedAsync();
    }

    [Fact]
    public async Task A_respin_the_session_does_not_wait_for_is_refused_0036_and_a_full_bar_opens_the_free_game_against_the_king()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("momo0002", "momoshow2");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);

        // No session: the client is told there is none.
        Assert.Equal("0007", await RefusedAsync(client, token, "rg"));

        // The bar of "40" at 9 and an order of a free game: the spin slays the tenth Oni and opens five free spins, which take no respin.
        await host.BarAsync(player.PlayerId, 4, 9);
        await host.OrderAsync(player.PlayerId, MomotaroOrders.FreeGame);
        var step = await StepAsync(client, token, "ng", new JsonObject { ["bId"] = "40" });
        Assert.Equal((5, 5, 5, "10", 1), (step["fg"]!.GetValue<int>(), step["fRe"]!.GetValue<int>(), step["fta"]!.GetValue<int>(), step["oP"]!.GetValue<string>(), step["iOP"]!.GetValue<int>()));
        Assert.Null(step["rRe"]);
        Assert.Equal("0036", await RefusedAsync(client, token, "rg"));
        Assert.Equal(0, await host.Db.ScalarAsync<int>($"SELECT (state ->> 'Progress')::int FROM game.cc30_slot_carry WHERE player_id = {player.PlayerId} AND game_id = 432 AND bet_level = 4"));

        // The first free spin: the King where it starts ("0;0"), its hearts and multiplier.
        var free = await StepAsync(client, token, "fg", []);
        Assert.Equal((2, "0;0"), (free["s"]!.GetValue<int>(), free["oKMD"]!.GetValue<string>()));
        var hearts = int.Parse(free["oKH"]!.GetValue<string>(), CultureInfo.InvariantCulture);
        Assert.InRange(hearts, 0, MomotaroGame.Hearts);
        Assert.Equal(MomotaroGame.KingMultiplier(hearts), free["oKM"]!.GetValue<int>());
        Assert.Null(free["oP"]);
        var last = await PlayOutAsync(client, token, free);
        Assert.Equal("T", last["isF"]!.GetValue<string>());
        await host.AssertNoCc30MoneyLeftUnbalancedAsync();
    }

    [Fact]
    public async Task A_closed_game_is_joined_and_its_paid_spin_refused()
    {
        await using var host = await HostAsync(open: false);
        var player = await host.SignUpAsync("momo0003", "momoshow3");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        Assert.Equal(10, (await JoinAsync(client, token))["jp"]!.AsObject().Count);

        var command = NewCommand();
        await client.RequestAsync("ng", new JsonObject { ["bId"] = "10", ["tkn"] = token, ["sId"] = Service, ["cId"] = command });
        var refused = (await client.NextAsync(m => m.Event == "error-pushed", Ct)).Payload.AsArray()[0]!.AsObject();
        Assert.Equal((command, "0029"), (refused["cId"]!.GetValue<string>(), refused["cd"]!.GetValue<string>()));
    }

    /// <summary>
    /// The four history calls over the real host (docs/HOP-DONG-SLOT-CC30-RESPIN.md §4.9.3) for Momotaro: a player's own finished sessions, a
    /// session's summary with the paid game's and the free game's wins (<c>metaData.cna</c>, <c>metaData.tfa</c>), its steps by mode — a respin's
    /// <c>ss</c> 81, a free spin's King — and everyone's GRANDs.
    /// </summary>
    [Fact]
    public async Task The_history_tells_momotaros_sessions_their_respins_and_free_spins_by_mode_and_everyones_grands()
    {
        await using var host = await HostAsync(open: true);
        var a = await host.SignUpAsync("momo0004", "momoshow4");
        var store = host.Services.GetRequiredService<Cc30SlotSessionStore>();

        await host.OrderAsync(a.PlayerId, MomotaroOrders.Nothing);
        var single = await SpinAsync(host, store, a, "10");
        await host.OrderAsync(a.PlayerId, MomotaroOrders.Dog);
        var dog = await SpinAsync(host, store, a, "10");
        var respins = await PlayOutAsync(store, a);
        await host.BarAsync(a.PlayerId, 7, 9);
        await host.OrderAsync(a.PlayerId, MomotaroOrders.FreeGame, JackpotTier.Grand);
        var grand = await SpinAsync(host, store, a, "70");
        var grandSteps = await PlayOutAsync(store, a);
        Assert.Contains(grandSteps, step => step.JackpotTier == JackpotTier.Grand);
        using var http = host.CreateClient();

        var page = (await GetAsync(http, a, "/cc30/history/getHistoryUserSpins?serviceId=9812&from=0&size=6"))["data"]!;
        Assert.Equal(3, page["total"]!.GetValue<long>());
        Assert.Equal([Id(grand), Id(dog), Id(single)], page["resultList"]!.AsArray().Select(row => row!["sessionId"]!.GetValue<string>()));
        await Cc30HistoryRows.AssertAsync(host.Db, page, lines: 25, free: [Id(grand)], plain: [Id(dog), Id(single)]);

        var summary = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinSummary?serviceId=9812&psId={Id(dog)}"))["data"]!;
        Assert.Equal(["0:normal:0:0:0:0", "1:respin:0:0:0:0"], summary["scroll"]!.AsArray().Select(entry => entry!.GetValue<string>()));
        Assert.Equal(2, summary["total"]!.GetValue<int>());
        var dogSummary = summary["resultList"]!.AsArray().Single()!;
        Assert.Equal((dog.Won + respins.Sum(step => step.Won), 0L), (dogSummary["metaData"]!["cna"]!.GetValue<long>(), dogSummary["metaData"]!["tfa"]!.GetValue<long>()));

        var respin = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9812&psId={Id(dog)}&from=1&size=1&scroll=true"))["data"]!["resultList"]![0]!;
        Assert.Equal(("respin", 81), (respin["mode"]!.GetValue<string>(), respin["result"]!["metaDataDetail"]!["ss"]!.GetValue<int>()));
        Assert.NotNull(respin["result"]!["metaDataDetail"]!["oP"]!.GetValue<string>());
        Assert.Equal(24, respin["matrixResult"]!.AsArray().Count);

        var grandSummary = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinSummary?serviceId=9812&psId={Id(grand)}"))["data"]!;
        var scroll = grandSummary["scroll"]!.AsArray().Select(entry => entry!.GetValue<string>()).ToList();
        Assert.Equal(grandSteps.Count(step => step.Command == PlayCommand.FreeSpin), scroll.Count(entry => entry.Contains(":free:", StringComparison.Ordinal)));
        var total = grandSummary["resultList"]!.AsArray().Single()!;
        Assert.Contains(total["metaData"]!["jpInfo"]!.AsArray(), pop => pop!["id"]!.GetValue<string>() == "9812_7_GRAND");
        Assert.Equal(grandSteps.Sum(step => step.Won), total["metaData"]!["tfa"]!.GetValue<long>());
        Assert.True(total["totalJpWinAmount"]!.GetValue<long>() >= 80_000_000);
        var popped = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9812&psId={Id(grand)}&from={grandSteps.Count}&size=1&scroll=true"))["data"]!["resultList"]![0]!;
        Assert.Equal(("0", 10), (popped["result"]!["metaDataDetail"]!["oKH"]!.GetValue<string>(), popped["result"]!["metaDataDetail"]!["oKM"]!.GetValue<int>()));
        Assert.True(popped["latestWinJackpotInfo"]![0]!["jackpotAmount"]!.GetValue<long>() >= 80_000_000);

        var jackpots = await GetAsync(http, a, "/cc30/jackpothistory/slot?serviceId=kts_9812&from=0&size=8&type=GRAND-MAJOR&betIds=10-20-30-40-50-60");
        Assert.Equal(("momoshow4", "GRAND"), jackpots["data"]!.AsArray().Select(pop => (pop!["dn"]!.GetValue<string>(), pop["jpType"]!.GetValue<string>())).Single());
    }

    private static string Id(Cc30SlotPlayed played) => played.PublicId.ToString("D");

    // The cells a respin keeps: Momotaro and the Oni standing (the King too, in the free game).
    private static IEnumerable<int> Held(JsonObject frame) =>
        frame["mx"]!.AsArray().Select((cell, at) => (cell!.GetValue<string>(), at)).Where(entry => entry.Item1 is "K" or "R4" or "JP").Select(entry => entry.at);

    private static async Task<JsonNode> GetAsync(HttpClient http, SignedIn player, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Authorization", player.Tokens.AccessToken);
        using var response = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    /// <summary>A paid spin through the host's own store, under the player's newest login: as the socket plays it.</summary>
    private static async Task<Cc30SlotPlayed> SpinAsync(MomotaroHost host, Cc30SlotSessionStore store, SignedIn player, string betId)
    {
        var login = await host.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {player.PlayerId}");
        var result = await store.SpinAsync(new Cc30SpinOrder(await store.NextSessionIdAsync(Ct), Guid.NewGuid(), MomotaroGame.Gid, player.PlayerId, login, betId, NewCommand()), Ct);
        return result.Played ?? throw new Xunit.Sdk.XunitException($"The paid spin was refused: {result.Refusal}.");
    }

    /// <summary>Every later step of the player's open session, through the host's store, to its end.</summary>
    private static async Task<List<Cc30SlotPlayed>> PlayOutAsync(Cc30SlotSessionStore store, SignedIn player)
    {
        var steps = new List<Cc30SlotPlayed>();
        while (await store.OpenSessionOfAsync(player.PlayerId, MomotaroGame.Gid, Ct) is { } open)
        {
            var result = await store.AdvanceAsync(new Cc30StepOrder(MomotaroGame.Gid, player.PlayerId, NewCommand(), open.Next, 0), Ct);
            steps.Add(result.Played ?? throw new Xunit.Sdk.XunitException($"A step was refused: {result.Refusal}."));
            Assert.True(steps.Count < 300, "A session ends.");
        }

        return steps;
    }

    private static async Task<JsonObject> PlayOutAsync(Cc30Client client, string token, JsonObject last)
    {
        var steps = 0;
        while (last["isF"]!.GetValue<string>() == "F")
        {
            last = await StepAsync(client, token, last["rRe"] is not null ? "rg" : "fg", []);
            Assert.True(++steps < 300, "A session ends.");
        }

        return last;
    }

    private static async Task<string> RefusedAsync(Cc30Client client, string token, string eventName)
    {
        var command = NewCommand();
        await client.RequestAsync(eventName, new JsonObject { ["tkn"] = token, ["sId"] = Service, ["cId"] = command });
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
        return message.Data;
    }

    private static string NewCommand() => "9812---" + Guid.NewGuid().ToString("D");

    private async Task<MomotaroHost> HostAsync(bool open)
    {
        var db = await fixture.CreateDatabaseAsync();
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(MomotaroGame.Gid, open: true, "the tests", "open for the tests", Ct));
        }

        return new MomotaroHost(db);
    }

    /// <summary>The real game host on an in-memory server and a fresh database; public sign-up closed, so an operator's order is laid.</summary>
    private sealed class MomotaroHost : WebApplicationFactory<Program>
    {
        public MomotaroHost(TestDatabase db)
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-momotaro", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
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
                $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES ({MomotaroGame.Gid}, {playerId}, {kind}, {(tier is { } t ? ((short)t).ToString(CultureInfo.InvariantCulture) : "NULL")}, 'the tests')");
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        /// <summary>A level's Oni bar as the runtime role writes it.</summary>
        public async Task BarAsync(long playerId, int betLevel, int progress)
        {
            await using var command = Db.App.CreateCommand(
                $"INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES ({playerId}, {MomotaroGame.Gid}, {betLevel}, '{MomotaroGame.Write(new MomotaroCarry(progress))}')");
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
