using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.OngDo;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Slots.OngDo;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Ông Đồ end to end (docs/HOP-DONG-SLOT-CC30.md §18; THIET-KE §16.4 step E) — the real game host, a real database, the socket spoken
/// as the slot client speaks it. The join tells every level's ribbon (<c>ed</c>) and the 16 jackpots; a paid spin slides its level's
/// ribbon and the database keeps it; an operator's free game opens within two spins; a session left in its free game is resumed with
/// every level's paid ribbon under <c>normalBonusRolls</c>; its last spin leaves the level a fresh ribbon; a closed game refuses the spin.
/// </summary>
public sealed class OngDoGatewayTests(PostgresFixture fixture)
{
    private const string Service = OngDoFrames.ServiceId;
    private const long Grant = 100_000_000;
    private const string Starting = "X100;T100;T100;U100;U100;U100;U300";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_player_spins_opens_a_free_game_leaves_it_comes_back_and_plays_it_out()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("ongdo001", "ongdoshow1");
        var token = player.Tokens.AccessToken;
        var userId = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        string free;
        await using (var first = await host.ConnectAsync(token))
        {
            var join = await JoinAsync(first, token);
            Assert.Equal("1;1000,2;5000,3;10000,4;25000,5;50000,6;100000,7;250000,8;1000000", join["exD"]!["mb"]!.GetValue<string>());
            Assert.Null(join["exD"]!["eb"]);
            Assert.Equal(string.Join(',', Enumerable.Range(1, 8).Select(level => $"{level}0:{Starting}")), join["exD"]!["ed"]!.GetValue<string>());
            Assert.Equal("presence-9932-jackpot", join["gCN"]!.GetValue<string>());
            var pools = join["jp"]!.AsObject();
            Assert.Equal(16, pools.Count);
            Assert.Equal(2_000_000_000, pools["9932_8_GRAND"]!.GetValue<long>());
            Assert.Equal(200_000, pools["9932_1_MAJOR"]!.GetValue<long>());
            Assert.Null(join[userId]);

            // A paid spin of "10": its level's ribbon slides, the frame tells it twice (bro, and abro "10"), the database keeps it.
            var spin = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "10" });
            Assert.Equal((1, 1, Service, "10"), (spin["v"]!.GetValue<int>(), spin["s"]!.GetValue<int>(), spin["sId"]!.GetValue<string>(), spin["bId"]!.GetValue<string>()));
            var roll = spin["bro"]!.GetValue<string>();
            Assert.StartsWith("T100;T100;U100;U100;U100;U300;", roll, StringComparison.Ordinal);
            Assert.StartsWith($"10:{roll},20:{Starting}", spin["abro"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.Equal(roll, await CarriedAsync(host, player.PlayerId, 1));
            if (spin["isF"]!.GetValue<string>() == "F")
            {
                await PlayOutAsync(first, token);
            }

            // An operator's free game: the gold sent in unseen, then taken by the level's next spin.
            await host.OrderAsync(player.PlayerId, OngDoOrders.FreeGame);
            var opened = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "10" });
            if (opened["fg"] is null)
            {
                Assert.Equal("T", opened["isF"]!.GetValue<string>());
                opened = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "10" });
            }

            Assert.Equal("F", opened["isF"]!.GetValue<string>());
            Assert.True(opened["fg"]!.GetValue<int>() >= 10);
            free = opened["nxbro"]!.GetValue<string>();
        }

        // Back on a new socket: the join resumes the free game, the free ribbon to flip to, every level's paid ribbon under the long key.
        await using var second = await host.ConnectAsync(token);
        var again = await JoinAsync(second, token);
        var resumed = again[userId]!.AsObject();
        Assert.Equal(("F", 2, free), (resumed["isF"]!.GetValue<string>(), resumed["s"]!.GetValue<int>(), resumed["nxbro"]!.GetValue<string>()));
        Assert.True(resumed["fRe"]!.GetValue<int>() >= 10);
        Assert.Equal(15, resumed["nMx"]!.AsArray().Count);
        var carried = await CarriedAsync(host, player.PlayerId, 1);
        Assert.StartsWith($"10:{carried},", resumed[OngDoFrames.NormalBonusRolls]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(resumed["abro"]!.GetValue<string>(), resumed[OngDoFrames.NormalBonusRolls]!.GetValue<string>());

        // Played out: the level's ribbon stands still until the last spin, which leaves it a fresh one.
        var last = await PlayOutAsync(second, token);
        Assert.Equal(last["nxbro"]!.GetValue<string>(), await CarriedAsync(host, player.PlayerId, 1));
        Assert.StartsWith($"10:{last["nxbro"]!.GetValue<string>()},", last["abro"]!.GetValue<string>(), StringComparison.Ordinal);

        // A glt tells the newest step under its command.
        await second.RequestAsync("glt", new JsonObject { ["stateType"] = Service, ["sId"] = Service, ["objectId"] = userId, ["tkn"] = token, ["cId"] = NewCommand() });
        var pushed = (await second.NextAsync(m => m.Event == "state-pushed", Ct)).Data;
        Assert.Equal(last["cId"]!.GetValue<string>(), pushed["cIdt"]!.GetValue<string>());
        Assert.Equal(last["nxbro"]!.GetValue<string>(), pushed["nxbro"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_closed_game_is_joined_and_its_paid_spin_refused()
    {
        await using var host = await HostAsync(open: false);
        var player = await host.SignUpAsync("ongdo002", "ongdoshow2");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        var join = await JoinAsync(client, token);
        Assert.Equal(16, join["jp"]!.AsObject().Count);

        var command = NewCommand();
        await client.RequestAsync("ng", new JsonObject { ["bId"] = "10", ["tkn"] = token, ["sId"] = Service, ["cId"] = command });
        var refused = (await client.NextAsync(m => m.Event == "error-pushed", Ct)).Payload.AsArray()[0]!.AsObject();
        Assert.Equal((command, "0029"), (refused["cId"]!.GetValue<string>(), refused["cd"]!.GetValue<string>()));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_carry WHERE player_id = {player.PlayerId}"));
    }

    /// <summary>
    /// The four history calls over the real host (docs/HOP-DONG-SLOT-CC30.md §13) for Ông Đồ: a player's own finished sessions, a free
    /// game's summary and steps as its detail reads them (OD:r003/SlotBetTableHistoryDetail9932.ts: the mode, the ribbon, the coin it
    /// shows its credits at), and everyone's pops of the tiers asked.
    /// </summary>
    [Fact]
    public async Task The_history_tells_ong_dos_sessions_their_steps_with_their_ribbons_and_everyones_pops()
    {
        await using var host = await HostAsync(open: true);
        var a = await host.SignUpAsync("ongdo003", "ongdoshow3");
        var b = await host.SignUpAsync("ongdo004", "ongdoshow4");
        var store = host.Services.GetRequiredService<Cc30SlotSessionStore>();

        // a: a free game with Hũ Lộc on "10" — a level never played has no gold, so the order's first spin sends one in — then a plain
        // spin of "20"; b: a free game with Hũ Tài on "10".
        await host.OrderAsync(a.PlayerId, OngDoOrders.FreeGame, JackpotTier.Major);
        var planted = await SpinAsync(host, store, a, "10");
        Assert.True(planted.Finished);
        var free = await SpinAsync(host, store, a, "10");
        Assert.False(free.Finished);
        var freeSteps = await PlayOutAsync(store, a);
        await host.OrderAsync(a.PlayerId, OngDoOrders.Nothing);
        var plain = await SpinAsync(host, store, a, "20");
        await host.OrderAsync(b.PlayerId, OngDoOrders.FreeGame, JackpotTier.Grand);
        Assert.True((await SpinAsync(host, store, b, "10")).Finished);
        Assert.False((await SpinAsync(host, store, b, "10")).Finished);
        var grandSteps = await PlayOutAsync(store, b);
        using var http = host.CreateClient();

        var page = (await GetAsync(http, a, "/cc30/history/getHistoryUserSpins?serviceId=9932&from=0&size=6"))["data"]!;
        Assert.Equal(3, page["total"]!.GetValue<long>());
        Assert.Equal([Id(plain), Id(free), Id(planted)], page["resultList"]!.AsArray().Select(row => row!["sessionId"]!.GetValue<string>()));
        await Cc30HistoryRows.AssertAsync(host.Db, page, lines: null, free: [Id(free)], plain: [Id(plain), Id(planted)]);

        // The free game's summary: its free spins' wins, the whole, Hũ Lộc of "10" among its pops; its steps' list.
        var summary = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinSummary?serviceId=9932&psId={Id(free)}"))["data"]!;
        var item = summary["resultList"]!.AsArray().Single()!;
        Assert.Equal(freeSteps.Sum(step => step.Won), item["totalFreeWinAmount"]!.GetValue<long>());
        Assert.Equal(freeSteps[^1].SessionWon, item["totalWinAmount"]!.GetValue<long>());
        Assert.Contains(item["jpInfo"]!.AsArray(), pop => pop!["id"]!.GetValue<string>() == "9932_1_MAJOR");
        var scroll = summary["scroll"]!.AsArray().Select(entry => entry!.GetValue<string>()).ToList();
        Assert.Equal(1 + freeSteps.Count, scroll.Count);
        Assert.Equal("0:normal:0:0:0:0", scroll[0]);
        Assert.All(scroll.Skip(1), entry => Assert.Matches("^[0-9]+:free:1:0:0:[01]$", entry));

        // Its first free spin as its tab shows it: the free ribbon, its credits at a coin of "10" (20).
        var step = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9932&psId={Id(free)}&from=1&size=1&scroll=true"))["data"]!;
        var spin = step["resultList"]!.AsArray().Single()!;
        Assert.Equal(("free", 20L, freeSteps[0].Won), (spin["mode"]!.GetValue<string>(), spin["betDenom"]!.GetValue<long>(), spin["winAmount"]!.GetValue<long>()));
        Assert.Equal(7, spin["result"]!["bonusRoll"]!.GetValue<string>().Split(';').Length);
        Assert.Equal(15, spin["matrixResult"]!.AsArray().Count);
        var paid = (await GetAsync(http, a, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9932&psId={Id(plain)}&from=0&size=1&scroll=true"))["data"]!["resultList"]![0]!;
        Assert.Equal(("normal", 100L), (paid["mode"]!.GetValue<string>(), paid["betDenom"]!.GetValue<long>()));

        // Everyone's pops of GRAND and MAJOR, newest first: b's Hũ Tài, then a's Hũ Lộc.
        var jackpots = await GetAsync(http, a, "/cc30/jackpothistory/slot?serviceId=kts_9932&from=0&size=8&type=GRAND-MAJOR&betIds=10-20-30-40-50-60");
        var pops = jackpots["data"]!.AsArray().Select(pop => (pop!["dn"]!.GetValue<string>(), pop["jpType"]!.GetValue<string>())).ToList();
        Assert.Equal(("ongdoshow4", "GRAND"), pops[0]);
        Assert.Contains(("ongdoshow3", "MAJOR"), pops);
        Assert.Contains(grandSteps, played => played.JackpotTier == JackpotTier.Grand);
    }

    private static string Id(Cc30SlotPlayed played) => played.PublicId.ToString("D");

    private static async Task<JsonNode> GetAsync(HttpClient http, SignedIn player, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Authorization", player.Tokens.AccessToken);
        using var response = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    /// <summary>A paid spin through the host's own store, under the player's newest login: as the socket plays it.</summary>
    private static async Task<Cc30SlotPlayed> SpinAsync(OngDoHost host, Cc30SlotSessionStore store, SignedIn player, string betId)
    {
        var login = await host.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {player.PlayerId}");
        var result = await store.SpinAsync(new Cc30SpinOrder(await store.NextSessionIdAsync(Ct), Guid.NewGuid(), OngDoGame.Gid, player.PlayerId, login, betId, NewCommand()), Ct);
        return result.Played ?? throw new Xunit.Sdk.XunitException($"The paid spin was refused: {result.Refusal}.");
    }

    /// <summary>Every free spin of the player's open session, through the host's store, to its end.</summary>
    private static async Task<List<Cc30SlotPlayed>> PlayOutAsync(Cc30SlotSessionStore store, SignedIn player)
    {
        var steps = new List<Cc30SlotPlayed>();
        while (await store.OpenSessionOfAsync(player.PlayerId, OngDoGame.Gid, Ct) is not null)
        {
            var result = await store.AdvanceAsync(new Cc30StepOrder(OngDoGame.Gid, player.PlayerId, NewCommand(), PlayCommand.FreeSpin, 0), Ct);
            steps.Add(result.Played ?? throw new Xunit.Sdk.XunitException($"A free spin was refused: {result.Refusal}."));
            Assert.True(steps.Count < 300, "A free game ends.");
        }

        return steps;
    }

    private static async Task<JsonObject> PlayOutAsync(Cc30Client client, string token)
    {
        JsonObject last;
        var spins = 0;
        do
        {
            last = await StepAsync(client, token, "fg", []);
            Assert.Equal(2, last["s"]!.GetValue<int>());
            Assert.True(++spins < 300, "A free game ends.");
        }
        while (last["isF"]!.GetValue<string>() == "F");

        return last;
    }

    private static async Task<string> CarriedAsync(OngDoHost host, long playerId, int level)
    {
        var state = await host.Db.ScalarAsync<string>($"SELECT state::text FROM game.cc30_slot_carry WHERE player_id = {playerId} AND game_id = {OngDoGame.Gid} AND bet_level = {level}");
        return OngDoGame.CarryOf(new Cc30SlotCarries(new Dictionary<int, string> { [level] = state }), level).Roll.ToString();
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

    private static string NewCommand() => "9932---" + Guid.NewGuid().ToString("D");

    private async Task<OngDoHost> HostAsync(bool open)
    {
        var db = await fixture.CreateDatabaseAsync();
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(OngDoGame.Gid, open: true, "the tests", "open for the tests", Ct));
        }

        return new OngDoHost(db);
    }

    /// <summary>The real game host on an in-memory server and a fresh database; public sign-up closed, so an operator's order is laid.</summary>
    private sealed class OngDoHost : WebApplicationFactory<Program>
    {
        public OngDoHost(TestDatabase db)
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-ongdo", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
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
                $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES ({OngDoGame.Gid}, {playerId}, {kind}, {(tier is { } t ? ((short)t).ToString(CultureInfo.InvariantCulture) : "NULL")}, 'the tests')");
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
