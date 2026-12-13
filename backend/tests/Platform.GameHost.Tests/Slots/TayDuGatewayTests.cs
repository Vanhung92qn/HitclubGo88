using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.TayDu;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Slots.TayDu;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Tây Du end to end (docs/HOP-DONG-SLOT-CC30-WAYS.md §3; THIET-KE §7.3 step TE) — the real game host, a real database, the socket spoken
/// as the slot client speaks it. The join tells the six bets and the 18 jackpots; a paid spin's frame carries its thirty cells and the rows
/// it shows; an operator's Tiệc Bàn Đào opens on the next spin, is left after a pick, resumed on a new socket and won with its pool alone;
/// an operator's free game is left after two spins, resumed with its held Wilds and multiplier, and pays its raw sum times the multiplier
/// at its last spin; the history answers every step of a session at once; a closed game refuses the spin.
/// </summary>
public sealed class TayDuGatewayTests(PostgresFixture fixture)
{
    private const string Service = TayDuFrames.ServiceId;
    private const long Grant = 100_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_player_opens_tiec_ban_dao_and_the_free_game_leaves_each_comes_back_and_plays_them_out()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("taydu01", "taydushow1");
        var token = player.Tokens.AccessToken;
        var userId = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        string spinId;
        string peachId;
        await using (var first = await host.ConnectAsync(token))
        {
            var join = await JoinAsync(first, token);
            Assert.Equal("1;2000,2;5000,3;10000,4;50000,5;100000,6;500000", join["exD"]!["mb"]!.GetValue<string>());
            Assert.Null(join["exD"]!["eb"]);
            Assert.Null(join["exD"]!["ed"]);
            Assert.Equal("presence-9956-jackpot", join["gCN"]!.GetValue<string>());
            var pools = join["jp"]!.AsObject();
            Assert.Equal(18, pools.Count);
            Assert.Equal(250_000_000, pools["9956_6_GRAND"]!.GetValue<long>());
            Assert.Equal(2_500_000, pools["9956_5_MINOR"]!.GetValue<long>());
            Assert.Null(join[userId]);

            // A paid spin of "50" that pays nothing: thirty stopped cells, and the bottom rows of each reel shown. The order of nothing
            // opens nothing, but a Kim Đan may still open a row that pays nothing: one blank draw in about 37 shows four rows, not three
            // (TayDuSpin.DrawBlank, 545 of 20,000 draws on 2026-12-13). So the rows are read from the frame, never assumed.
            await host.OrderAsync(player.PlayerId, TayDuOrders.Nothing);
            var spin = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "50" });
            Assert.Equal((1, 1, Service, "50", "T"), (spin["v"]!.GetValue<int>(), spin["s"]!.GetValue<int>(), spin["sId"]!.GetValue<string>(), spin["bId"]!.GetValue<string>(), spin["isF"]!.GetValue<string>()));
            var stopped = spin["mx0"]!.AsArray().Select(cell => cell!.GetValue<string>()).ToList();
            var shown = spin["mx"]!.AsArray().Select(cell => cell!.GetValue<string>()).ToList();
            var rows = shown.Count / TayDuSpin.Reels;
            Assert.Equal(TayDuSpin.Reels * TayDuSpin.AllRows, stopped.Count);
            Assert.InRange(rows, TayDuSpin.LeastRows, TayDuSpin.AllRows - 1);
            var bottomRows = Enumerable.Range(0, TayDuSpin.Reels)
                .SelectMany(reel => stopped.Skip((reel * TayDuSpin.AllRows) + TayDuSpin.AllRows - rows).Take(rows))
                .ToList();
            Assert.Equal(bottomRows, shown);
            Assert.Null(spin["pl"]);
            spinId = spin["id"]!.GetValue<string>();

            // An operator's Tiệc Bàn Đào with MAJOR: the spin opens it; one peach (cOp 5), then the player leaves.
            await host.OrderAsync(player.PlayerId, TayDuOrders.Peaches, JackpotTier.Major);
            var opened = await StepAsync(first, token, "ng", new JsonObject { ["bId"] = "50" });
            Assert.Equal((1, "F"), (opened["bg"]!.GetValue<int>(), opened["isF"]!.GetValue<string>()));
            peachId = opened["id"]!.GetValue<string>();
            var pick = await StepAsync(first, token, "mg", new JsonObject { ["cOp"] = 5 });
            Assert.Equal((4, 2), (pick["s"]!.GetValue<int>(), pick["v"]!.GetValue<int>()));
            var board = pick["bMx"]!.AsArray().Select(cell => cell!.GetValue<int>()).ToList();
            Assert.Equal(int.Parse(pick["symV"]!.GetValue<string>(), CultureInfo.InvariantCulture), board[4]);
            Assert.Equal(8, board.Count(cell => cell == 0));
        }

        // Back on a new socket: the join resumes Tiệc Bàn Đào with the peach opened.
        await using var second = await host.ConnectAsync(token);
        var resumed = (await JoinAsync(second, token))[userId]!.AsObject();
        Assert.Equal(("F", 4, 1, 8), (resumed["isF"]!.GetValue<string>(), resumed["s"]!.GetValue<int>(), resumed["bg"]!.GetValue<int>(), resumed["bpRe"]!.GetValue<int>()));
        Assert.NotEqual(0, resumed["bMx"]!.AsArray()[4]!.GetValue<int>());
        Assert.Equal(30, resumed["mx0"]!.AsArray().Count);
        Assert.Equal(0, resumed["nMx"]!.AsArray().Count % 5);

        // Picked out: MAJOR pops its pool — its seed and 0.5% of the two paid spins of "50" — and nothing more.
        var steps = await PlayOutAsync(second, token, resumed);
        var pop = Assert.Single(steps, step => step["jp"] is not null);
        var told = Assert.Single(pop["jp"]!.AsArray())!.GetValue<string>().Split(';');
        Assert.Equal("9956_5_MAJOR", told[0]);
        var pool = (long)Math.Floor(double.Parse(told[1], CultureInfo.InvariantCulture));
        Assert.Equal(10_000_000 + (2 * 500), pool);
        Assert.Null(pop["wa"]);
        Assert.Equal("T", steps[^1]["isF"]!.GetValue<string>());

        // An operator's free game: fg 8 and the middle Wild's wp; two spins, then a new socket.
        await host.OrderAsync(player.PlayerId, TayDuOrders.FreeGame);
        var free = await StepAsync(second, token, "ng", new JsonObject { ["bId"] = "50" });
        Assert.Equal((8, 8, 8, "7", 30), (free["fg"]!.GetValue<int>(), free["fRe"]!.GetValue<int>(), free["fta"]!.GetValue<int>(), free["wp"]!.GetValue<string>(), free["mx"]!.AsArray().Count));
        var freeId = free["id"]!.GetValue<string>();
        var spins = new List<JsonObject>();
        if (free["bg"] is null)
        {
            spins.Add(await StepAsync(second, token, "fg", new JsonObject()));
            spins.Add(await StepAsync(second, token, "fg", new JsonObject()));
            Assert.Equal("K", spins[^1]["mx"]!.AsArray()[TayDuFreeSpin.MiddleCell]!.GetValue<string>());
        }

        await using var third = await host.ConnectAsync(token);
        var inFree = (await JoinAsync(third, token))[userId]!.AsObject();
        if (free["bg"] is null)
        {
            Assert.Equal((2, 6, 8), (inFree["s"]!.GetValue<int>(), inFree["fRe"]!.GetValue<int>(), inFree["fta"]!.GetValue<int>()));
            Assert.Equal(spins[^1]["mul"]!.GetValue<int>(), inFree["mul"]!.GetValue<int>());
            Assert.Equal(spins[^1]["mx"]!.ToJsonString(), inFree["fMx"]!.ToJsonString());
            Assert.Equal(spins[^1]["fa"]!.GetValue<long>(), inFree["fa"]!.GetValue<long>());
        }

        spins.AddRange((await PlayOutAsync(third, token, inFree)).Where(step => step["s"]!.GetValue<int>() == 2));
        Assert.Equal(TayDuFree.Spins, spins.Count);
        var last = spins[^1];
        Assert.Equal(("T", (JsonNode?)null), (last["isF"]!.GetValue<string>(), last["fRe"]));
        var raw = spins.Sum(step => step["wa"]?.GetValue<long>() ?? 0);
        Assert.Equal(raw * last["mul"]!.GetValue<int>(), last["fa"]!.GetValue<long>());
        if (free["bg"] is null)
        {
            // The paid spin and the free game, nothing else: wat is the two.
            Assert.Equal((free["wa"]?.GetValue<long>() ?? 0) + last["fa"]!.GetValue<long>(), last["wat"]?.GetValue<long>() ?? 0);
        }

        // The history over the real host (docs/HOP-DONG-SLOT-CC30-WAYS.md §3.10): the three sessions newest first; the free game's summary;
        // every step of it in one answer (from 0, size 20), told back its from; everyone's MAJOR among the pops.
        using var http = host.CreateClient();
        var page = (await GetAsync(http, token, "/cc30/history/getHistoryUserSpins?serviceId=9956&from=0&size=11"))["data"]!;
        Assert.Equal(3, page["total"]!.GetValue<long>());
        Assert.Equal([freeId, peachId, spinId], page["resultList"]!.AsArray().Select(row => row!["sessionId"]!.GetValue<string>()));
        await Cc30HistoryRows.AssertAsync(host.Db, page, lines: null, free: [freeId], plain: [peachId, spinId]);
        var summary = (await GetAsync(http, token, $"/cc30/history/getHistoryUserSpinSummary?serviceId=9956&psId={freeId}"))["data"]!["resultList"]![0]!;
        Assert.Equal((100_000L, TayDuFree.Spins, last["fa"]!.GetValue<long>()), (summary["totalBetAmount"]!.GetValue<long>(), summary["freeGameTotal"]!.GetValue<int>(), summary["totalFreeWinAmount"]!.GetValue<long>()));
        var detail = (await GetAsync(http, token, $"/cc30/history/getHistoryUserSpinDetails?serviceId=9956&psId={freeId}&from=0&size=20&scroll=true"))["data"]!;
        var items = detail["resultList"]!.AsArray();
        Assert.Equal((items.Count, 0), (detail["total"]!.GetValue<int>(), detail["from"]!.GetValue<int>()));
        Assert.Equal("normal", items[0]!["mode"]!.GetValue<string>());
        var frees = items.Where(item => item!["mode"]!.GetValue<string>() == "free").ToList();
        Assert.Equal(TayDuFree.Spins, frees.Count);
        Assert.All(items, item => Assert.StartsWith("[", item!["paylines"]?.GetValue<string>() ?? "[", StringComparison.Ordinal));
        Assert.Equal(last["mul"]!.GetValue<int>(), frees[^1]!["multiplier"]!.GetValue<int>());
        var jackpots = await GetAsync(http, token, "/cc30/jackpothistory/slot?serviceId=kts_9956&from=0&size=8&type=GRAND-MAJOR&betIds=10-20-30-40-50-60");
        Assert.Contains(jackpots["data"]!.AsArray(), row => row!["dn"]!.GetValue<string>() == "taydushow1" && row["jpType"]!.GetValue<string>() == "MAJOR");
    }

    [Fact]
    public async Task A_closed_game_is_joined_and_its_paid_spin_refused()
    {
        await using var host = await HostAsync(open: false);
        var player = await host.SignUpAsync("taydu02", "taydushow2");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        var join = await JoinAsync(client, token);
        Assert.Equal(18, join["jp"]!.AsObject().Count);

        var command = NewCommand();
        await client.RequestAsync("ng", new JsonObject { ["bId"] = "50", ["tkn"] = token, ["sId"] = Service, ["cId"] = command });
        var refused = (await client.NextAsync(m => m.Event == "error-pushed", Ct)).Payload.AsArray()[0]!.AsObject();
        Assert.Equal((command, "0029"), (refused["cId"]!.GetValue<string>(), refused["cd"]!.GetValue<string>()));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_session WHERE player_id = {player.PlayerId}"));
    }

    private static async Task<JsonNode> GetAsync(HttpClient http, string token, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Authorization", token);
        using var response = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    // Every later step to the session's end as the client sends it, from the frame it last read: the first closed peach (cOp, its cell
    // plus one) while Tiệc Bàn Đào waits — the paid spin's bg, a pick's board without its third — else a free spin.
    private static async Task<List<JsonObject>> PlayOutAsync(Cc30Client client, string token, JsonObject frame)
    {
        var frames = new List<JsonObject>();
        while (frame["isF"]!.GetValue<string>() != "T")
        {
            var peaches = frame["jp"] is null && (frame["s"]!.GetValue<int>() == 4 || (frame["s"]!.GetValue<int>() == 1 && frame["bg"] is not null));
            if (peaches)
            {
                var board = frame["bMx"]?.AsArray().Select(cell => cell!.GetValue<int>()).ToList() ?? [.. new int[9]];
                frame = await StepAsync(client, token, "mg", new JsonObject { ["cOp"] = board.IndexOf(0) + 1 });
            }
            else
            {
                frame = await StepAsync(client, token, "fg", new JsonObject());
            }

            frames.Add(frame);
            Assert.True(frames.Count < 40, "A session ends.");
            await Task.Delay(50, Ct);
        }

        return frames;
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

    private static string NewCommand() => "9956---" + Guid.NewGuid().ToString("D");

    private async Task<TayDuHost> HostAsync(bool open)
    {
        var db = await fixture.CreateDatabaseAsync();
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(TayDuGame.Gid, open: true, "the tests", "open for the tests", Ct));
        }

        return new TayDuHost(db);
    }

    /// <summary>The real game host on an in-memory server and a fresh database; public sign-up closed, so an operator's order is laid.</summary>
    private sealed class TayDuHost : GameHostFactory
    {
        public TayDuHost(TestDatabase db)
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-taydu", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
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
                $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES ({TayDuGame.Gid}, {playerId}, {kind}, {(tier is { } t ? ((short)t).ToString(CultureInfo.InvariantCulture) : "NULL")}, 'the tests')");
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
