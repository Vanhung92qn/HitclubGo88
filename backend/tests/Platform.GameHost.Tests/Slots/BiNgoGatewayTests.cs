using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Slots.BiNgo;
using Games.Slots.Cc30;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Slots.BiNgo;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Bí Ngô end to end (docs/THIET-KE-SLOT-CC30-RESPIN.md §10.1 step E) — the real game host, a real database, the socket spoken as the
/// slot client speaks it. The join tells the ten bets keyed 1 to 9 and "a", every level's moon after the big wins, and the ten GRANDs;
/// a paid spin of "a0" whose Wilds are held sends the client to respin (<c>rg</c>), each respin framed 8 / 81, to the chain's end; a
/// session left mid-chain is resumed with its grid and <c>rg</c>; a respin the session does not wait for is refused <c>0036</c>; a
/// closed game refuses the spin.
/// </summary>
public sealed class BiNgoGatewayTests(PostgresFixture fixture)
{
    private const string Service = BiNgoFrames.ServiceId;
    private const long Grant = 200_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_paid_spin_of_the_tenth_level_respins_to_the_chains_end_and_a_session_left_mid_chain_is_resumed()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("bingo001", "bingoshow1");
        var token = player.Tokens.AccessToken;
        var userId = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        int version;
        await using (var first = await host.ConnectAsync(token))
        {
            var join = await JoinAsync(first, token);
            Assert.Equal("1;1500,2;3000,3;6000,4;15000,5;30000,6;60000,7;150000,8;300000,9;600000,a;1500000", join["exD"]!["mb"]!.GetValue<string>());
            Assert.Equal("bw:20;50;80#gp:10:0;20:0;30:0;40:0;50:0;60:0;70:0;80:0;90:0;a0:0", join["exD"]!["ed"]!.GetValue<string>());
            Assert.Equal("presence-9801-jackpot", join["gCN"]!.GetValue<string>());
            var pools = join["jp"]!.AsObject();
            Assert.Equal(10, pools.Count);
            Assert.Equal(1_000_000_000, pools["9801_a_GRAND"]!.GetValue<long>());
            Assert.Equal(1_000_000, pools["9801_1_GRAND"]!.GetValue<long>());

            // An order's Wild: the paid spin of "a0" holds the grid, rg after rg, each a respin of the paid game, to the chain's end.
            await host.OrderAsync(player.PlayerId, BiNgoOrders.Respin);
            var spin = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "a0" });
            Assert.Equal((1, 1, 1, "a0", 1), (spin["v"]!.GetValue<int>(), spin["s"]!.GetValue<int>(), spin["ss"]!.GetValue<int>(), spin["bId"]!.GetValue<string>(), spin["rg"]!.GetValue<int>()));
            Assert.Contains(spin["mx"]!.AsArray(), cell => cell!.GetValue<string>().StartsWith('K'));
            var respin = await StepAsync(first, token, "rg", []);
            Assert.Equal((2, 8, 81), (respin["v"]!.GetValue<int>(), respin["s"]!.GetValue<int>(), respin["ss"]!.GetValue<int>()));
            Assert.All(Wilds(spin), cell => Assert.StartsWith("K", respin["mx"]![cell]!.GetValue<string>(), StringComparison.Ordinal));
            version = respin["v"]!.GetValue<int>();
            if (respin["rg"] is null)
            {
                // The chain ended at once: play it out and open another, to leave one mid-chain.
                await PlayOutAsync(first, token, respin);
                await host.OrderAsync(player.PlayerId, BiNgoOrders.Respin);
                version = (await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "a0" }))["v"]!.GetValue<int>();
            }
        }

        // Back on a new socket: the join resumes the chain — the paid game's grid, rg — and the client's rg goes on from it.
        await using var second = await host.ConnectAsync(token);
        var again = await JoinAsync(second, token);
        var resumed = again[userId]!.AsObject();
        Assert.Equal((version, 8, 1, "a0"), (resumed["v"]!.GetValue<int>(), resumed["s"]!.GetValue<int>(), resumed["rg"]!.GetValue<int>(), resumed["bId"]!.GetValue<string>()));
        Assert.Equal(15, resumed["nMx"]!.AsArray().Count);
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
    public async Task A_respin_the_session_does_not_wait_for_is_refused_0036_and_a_full_moon_opens_the_free_game_at_the_chains_end()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("bingo002", "bingoshow2");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);

        // No session: the client is told there is none.
        Assert.Equal("0007", await RefusedAsync(client, token, "rg"));

        // The moon of "70" at 3 and an order of a free game: the chain ends in the free game, which takes no respin.
        await host.MoonAsync(player.PlayerId, 7, 3);
        await host.OrderAsync(player.PlayerId, BiNgoOrders.FreeGame);
        var step = await StepAsync(client, token, "ng", new JsonObject { ["bId"] = "70" });
        while (step["rg"] is not null)
        {
            step = await StepAsync(client, token, "rg", []);
        }

        Assert.Equal((8, 8, 8, 4), (step["fg"]!.GetValue<int>(), step["fRe"]!.GetValue<int>(), step["fta"]!.GetValue<int>(), step["tFp"]!.GetValue<int>()));
        Assert.Equal("0036", await RefusedAsync(client, token, "rg"));
        var free = await StepAsync(client, token, "fg", []);
        Assert.Equal((2, 2), (free["s"]!.GetValue<int>(), free["ss"]!.GetValue<int>()));
        Assert.Equal(0, await host.Db.ScalarAsync<int>($"SELECT (state ->> 'Moon')::int FROM game.cc30_slot_carry WHERE player_id = {player.PlayerId} AND game_id = 429 AND bet_level = 7"));
    }

    [Fact]
    public async Task A_closed_game_is_joined_and_its_paid_spin_refused()
    {
        await using var host = await HostAsync(open: false);
        var player = await host.SignUpAsync("bingo003", "bingoshow3");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        Assert.Equal(10, (await JoinAsync(client, token))["jp"]!.AsObject().Count);

        var command = NewCommand();
        await client.RequestAsync("ng", new JsonObject { ["bId"] = "10", ["tkn"] = token, ["sId"] = Service, ["cId"] = command });
        var refused = (await client.NextAsync(m => m.Event == "error-pushed", Ct)).Payload.AsArray()[0]!.AsObject();
        Assert.Equal((command, "0029"), (refused["cId"]!.GetValue<string>(), refused["cd"]!.GetValue<string>()));
    }

    /// <summary>
    /// The four history calls over the real host (docs/HOP-DONG-SLOT-CC30.md §13) for Bí Ngô: a player's own finished sessions, a chain's
    /// summary and steps by mode ("normal", then "respin" each; BN:r003/SlotBetHistoryDetail9801.ts:184-189), a free game's step with
    /// the moon and what it was (<c>result.metaDataDetail</c>), and everyone's GRANDs.
    /// </summary>
    [Fact]
    public async Task The_history_tells_bi_ngos_sessions_their_respins_and_free_spins_by_mode_and_everyones_grands()
    {
        await using var host = await HostAsync(open: true);
        var a = await host.SignUpAsync("bingo004", "bingoshow4");
        var store = host.Services.GetRequiredService<Cc30SlotSessionStore>();

        await host.OrderAsync(a.PlayerId, BiNgoOrders.Nothing);
        var single = await SpinAsync(host, store, a, "10");
        await host.OrderAsync(a.PlayerId, BiNgoOrders.Respin);
        var chain = await SpinAsync(host, store, a, "10");
        var respins = await PlayOutAsync(store, a);
        await host.MoonAsync(a.PlayerId, 7, 3);
        await host.OrderAsync(a.PlayerId, BiNgoOrders.FreeGame, JackpotTier.Grand);
        var grand = await SpinAsync(host, store, a, "70");
        var grandSteps = await PlayOutAsync(store, a);
        Assert.Contains(grandSteps, step => step.JackpotTier == JackpotTier.Grand);
        using var http = host.CreateClient();

        var page = (await GetAsync(http, a, "/cc30/history/getHistoryUserSpins?serviceId=9801&from=0&size=6"))["data"]!;
        Assert.Equal(3, page["total"]!.GetValue<long>());
        Assert.Equal([Id(grand), Id(chain), Id(single)], page["resultList"]!.AsArray().Select(row => row!["sessionId"]!.GetValue<string>()));
        await Cc30HistoryRows.AssertAsync(host.Db, page, lines: 15, free: [Id(grand)], plain: [Id(chain), Id(single)]);

        // Every answer of the detail, the summary's and each step's, as the client reads it: past the page shown, the step after it or total,
        // and its mode (SlotBetHistoryDetail9801.ts:158, 180-189) — a session of one step reads total at once.
        foreach (var (played, steps) in new[] { (single, 1), (chain, 1 + respins.Count) })
        {
            var asked = new List<JsonNode> { (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinSummary?serviceId=9801&psId={Id(played)}"))["data"]! };
            for (var at = 0; at < steps; at++)
            {
                asked.Add((await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9801&psId={Id(played)}&from={at}&size=1&scroll=true"))["data"]!);
            }

            foreach (var (answer, at) in asked.Select((answer, at) => (answer, Math.Max(0, at - 1))))
            {
                Assert.Equal(steps, answer["total"]!.GetValue<int>());
                var after = ModeAfter(answer, at);
                Assert.True(at + 1 < steps ? after is not null : after is null, $"page {at} of {steps}: {after}");
            }
        }

        var none = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinSummary?serviceId=9801&psId={Guid.NewGuid():D}"))["data"]!;
        Assert.Equal((0, 0), (none["resultList"]!.AsArray().Count, none["total"]!.GetValue<int>()));

        var summary = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinSummary?serviceId=9801&psId={Id(chain)}"))["data"]!;
        var scroll = summary["scroll"]!.AsArray().Select(entry => entry!.GetValue<string>()).ToList();
        Assert.Equal("0:normal:0:0:0:0", scroll[0]);
        Assert.Equal(respins.Count(step => step.Command == PlayCommand.Respin), scroll.Count(entry => entry.Contains(":respin:", StringComparison.Ordinal)));
        Assert.Equal(chain.Paid + respins.Sum(step => step.Paid), summary["resultList"]!.AsArray().Single()!["totalWinAmount"]!.GetValue<long>());

        var respin = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9801&psId={Id(chain)}&from=1&size=1&scroll=true"))["data"]!["resultList"]![0]!;
        Assert.Equal(("respin", 81), (respin["mode"]!.GetValue<string>(), respin["result"]!["metaDataDetail"]!["ss"]!.GetValue<int>()));
        Assert.Equal(15, respin["matrixResult"]!.AsArray().Count);

        var grandSummary = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinSummary?serviceId=9801&psId={Id(grand)}"))["data"]!["resultList"]!.AsArray().Single()!;
        Assert.Contains(grandSummary["jpInfo"]!.AsArray(), pop => pop!["id"]!.GetValue<string>() == "9801_7_GRAND");
        Assert.True(grandSummary["totalJpWinAmount"]!.GetValue<long>() >= 100_000_000);

        var jackpots = await GetAsync(http, a, "/cc30/jackpothistory/slot?serviceId=kts_9801&from=0&size=8&type=GRAND&betIds=10-20-30-40-50-60");
        Assert.Equal(("bingoshow4", "GRAND"), jackpots["data"]!.AsArray().Select(pop => (pop!["dn"]!.GetValue<string>(), pop["jpType"]!.GetValue<string>())).Single());
    }

    private static string Id(Cc30SlotPlayed played) => played.PublicId.ToString("D");

    /// <summary>
    /// What Bí Ngô's detail reads past the page it shows (renderButtonSpin, SlotBetHistoryDetail9801.ts:180-189): the step after it in the
    /// list, or else <c>data.total</c>, and that one's mode — a number has none (null); no total at all is the client's TypeError.
    /// </summary>
    private static string? ModeAfter(JsonNode data, int page)
    {
        var scroll = data["scroll"]!.AsArray();
        if (page + 1 < scroll.Count)
        {
            return scroll[page + 1]!.GetValue<string>().Split(':')[1];
        }

        return data["total"] is JsonValue total && total.TryGetValue<int>(out _)
            ? null
            : throw new Xunit.Sdk.XunitException("TypeError: the detail reads the mode of an absent total (SlotBetHistoryDetail9801.ts:181).");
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
    private static async Task<Cc30SlotPlayed> SpinAsync(BiNgoHost host, Cc30SlotSessionStore store, SignedIn player, string betId)
    {
        var login = await host.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {player.PlayerId}");
        var result = await store.SpinAsync(new Cc30SpinOrder(await store.NextSessionIdAsync(Ct), Guid.NewGuid(), BiNgoGame.Gid, player.PlayerId, login, betId, NewCommand()), Ct);
        return result.Played ?? throw new Xunit.Sdk.XunitException($"The paid spin was refused: {result.Refusal}.");
    }

    /// <summary>Every later step of the player's open session, through the host's store, to its end.</summary>
    private static async Task<List<Cc30SlotPlayed>> PlayOutAsync(Cc30SlotSessionStore store, SignedIn player)
    {
        var steps = new List<Cc30SlotPlayed>();
        while (await store.OpenSessionOfAsync(player.PlayerId, BiNgoGame.Gid, Ct) is { } open)
        {
            var result = await store.AdvanceAsync(new Cc30StepOrder(BiNgoGame.Gid, player.PlayerId, NewCommand(), open.Next, 0), Ct);
            steps.Add(result.Played ?? throw new Xunit.Sdk.XunitException($"A step was refused: {result.Refusal}."));
            Assert.True(steps.Count < 300, "A session ends.");
        }

        return steps;
    }

    private static IEnumerable<int> Wilds(JsonObject frame) =>
        frame["mx"]!.AsArray().Select((cell, at) => (cell!.GetValue<string>(), at)).Where(entry => entry.Item1.StartsWith('K')).Select(entry => entry.at);

    private static async Task<JsonObject> PlayOutAsync(Cc30Client client, string token, JsonObject last)
    {
        var steps = 0;
        while (last["isF"]!.GetValue<string>() == "F")
        {
            last = await StepAsync(client, token, last["rg"] is not null ? "rg" : "fg", []);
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

    private static string NewCommand() => "9801---" + Guid.NewGuid().ToString("D");

    private async Task<BiNgoHost> HostAsync(bool open)
    {
        var db = await fixture.CreateDatabaseAsync();
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(BiNgoGame.Gid, open: true, "the tests", "open for the tests", Ct));
        }

        return new BiNgoHost(db);
    }

    /// <summary>The real game host on an in-memory server and a fresh database; public sign-up closed, so an operator's order is laid.</summary>
    private sealed class BiNgoHost : WebApplicationFactory<Program>
    {
        public BiNgoHost(TestDatabase db)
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-bingo", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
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
                $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES ({BiNgoGame.Gid}, {playerId}, {kind}, {(tier is { } t ? ((short)t).ToString(CultureInfo.InvariantCulture) : "NULL")}, 'the tests')");
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        /// <summary>A level's moon as the runtime role writes it.</summary>
        public async Task MoonAsync(long playerId, int betLevel, int moon)
        {
            await using var command = Db.App.CreateCommand(
                $"INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES ({playerId}, {BiNgoGame.Gid}, {betLevel}, '{BiNgoGame.Write(new BiNgoCarry(moon))}')");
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
