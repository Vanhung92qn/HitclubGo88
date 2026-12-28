using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.Witcher;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.Witcher;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.Cc30;
using Platform.Protocol.Slots;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// The Witcher (620) end to end on a generation-B portal's game host — the real host on its one cc30 socket path, a real database, the
/// socket spoken as the Ktek bundle <c>ktek_slot_9985</c> speaks it (docs/cong/go88/HOP-DONG-WITCHER.md): variant A, so every request and
/// every key is the LONG name and a step rides under the service and a <c>data</c>. The join's bets, wallet and one GRAND pool; the
/// jackpots' channel; a plain paid spin; a free game opened by an order and played out over its eight spins; a socket opened again, which
/// resumes the session from the join alone; a <c>glt</c>; the jackpot popped by an order, with the <c>wallet-updated</c> that ends a
/// session; the four history calls; and the ledger left balanced to the coin.
/// </summary>
public sealed class WitcherGatewayTests(PostgresFixture fixture)
{
    private const string Service = WitcherFrames.ServiceId;

    private const string PortalName = "hitclub";

    private const long Grant = 10_000_000;

    /// <summary>The cheapest bet: bet level 1 ("1") and the one extra level ("0"), 20 coins of 50 (docs/cong/go88/HOP-DONG-WITCHER.md §9).</summary>
    private const string Cheapest = "10";

    private const long CheapestBet = 1_000;

    // Two requests as a client without USE_SHORT_PARAM sends them; the third, the paid spin, has a constant of its own
    // (Cc30SlotWire.NormalSpinLong), and glt is sent as itself. Cc30SlotWire.ShortRequest maps all of them back.
    private const string JoinRequest = "client-join-game-request";

    private const string FreeSpinRequest = "client-free-spin-request";

    /// <summary>What the GRAND of bet level 1 holds before its first spin: 10,000 coins of 50 (V960).</summary>
    private const long FirstPool = 500_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_session_is_joined_spun_resumed_popped_and_told_by_the_history_as_the_witchers_client_reads_it()
    {
        await using var host = await HostAsync(open: true, Grant);
        var player = await host.SignUpAsync("witcher01", "witchershow1");
        var token = player.Tokens.Signature;
        var userId = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        string freeSession;
        string lastCommand;
        await using (var first = await host.ConnectAsync(token))
        {
            // The jackpots' channel (gCN), opened as its own socket.io namespace: the pump tells a newcomer every pool of the version.
            await first.OpenChannelAsync(Cc30Wire.NamespaceOf(Cc30SlotWire.JackpotChannel(Service)));
            var told = await first.NextAsync(m => m.Event == Cc30SlotWire.JackpotUpdated, Ct);
            Assert.Equal(Cc30Wire.NamespaceOf(Cc30SlotWire.JackpotChannel(Service)), told.Namespace);
            Assert.Equal(Pools(FirstPool), Amounts(told.Data));

            // The join: the five bets, the wallet the client shows from the join alone, the pools, the channel — and no open session.
            var join = await JoinAsync(first, token);
            Assert.Equal("1;1000,2;5000,3;10000,4;30000,5;100000", join["extendData"]!["mBet"]!.GetValue<string>());
            Assert.Equal(Grant, join["extendData"]!["metaDataUser"]!["currentWalletAmount"]!.GetValue<long>());
            Assert.Equal("presence-9985-jackpot", join["groupChannelName"]!.GetValue<string>());
            Assert.Equal(Pools(FirstPool), Amounts(join["jackpot"]!));
            Assert.Null(join[userId]);

            // A plain paid spin, ordered to pay nothing: one step, finished, the grid on the frame and in its own event.
            await host.OrderAsync(player.PlayerId, WitcherOrders.Nothing);
            var plain = await StepAsync(first, token, Cc30SlotWire.NormalSpinLong, new JsonObject { [Cc30SlotWire.BetIdLongKey] = Cheapest });
            Assert.Equal((1, Cheapest, Service, Service), (plain["version"]!.GetValue<int>(), plain["betId"]!.GetValue<string>(),
                plain["serviceId"]!.GetValue<string>(), plain["stateType"]!.GetValue<string>()));
            Assert.True(plain["isFinished"]!.GetValue<bool>());
            Assert.False(plain["isTrialMode"]!.GetValue<bool>());
            Assert.Equal(15, plain["normalGameMatrix"]!.AsArray().Count);
            Assert.Equal("[3,3,3,3,3]", plain["normalGameTableFormat"]!.ToJsonString());
            Assert.Equal(15, plain["lastEvent"]!["normalGameResult"]!["matrix"]!.AsArray().Count);
            Assert.Null(plain["normalGamePayLines"]);
            Assert.Null(plain["winAmount"]);
            Assert.Null(plain["freeGameTotal"]);
            Assert.Equal(Grant - CheapestBet, await host.BalanceAsync(player.PlayerId));

            // "Mã Đáo" of this game: three Scatters open the eight free spins. The paid spin that opens them says so in its own event.
            await host.OrderAsync(player.PlayerId, WitcherOrders.FreeGame);
            var opened = await StepAsync(first, token, Cc30SlotWire.NormalSpinLong, new JsonObject { [Cc30SlotWire.BetIdLongKey] = Cheapest });
            Assert.False(opened["isFinished"]!.GetValue<bool>());
            Assert.Equal((WitcherSpin.FreeSpins, WitcherSpin.FreeSpins), (opened["freeGameTotal"]!.GetValue<int>(), opened["freeGameRemain"]!.GetValue<int>()));
            Assert.Equal(WitcherSpin.FreeSpins, opened["lastEvent"]!["normalGameResult"]!["freeGame"]!.GetValue<int>());
            Assert.Null(opened["freeGameMatrix"]);
            freeSession = opened["id"]!.GetValue<string>();

            // Three of the eight, each a free spin of its own: the free grid, the multiplier the next one uses, the bar after it.
            var step = opened;
            for (var spun = 1; spun <= 3; spun++)
            {
                step = await StepAsync(first, token, FreeSpinRequest, []);
                Assert.Equal((freeSession, spun + 1), (step["id"]!.GetValue<string>(), step["version"]!.GetValue<int>()));
                Assert.Equal((WitcherSpin.FreeSpins, WitcherSpin.FreeSpins - spun), (step["freeGameTotal"]!.GetValue<int>(), step["freeGameRemain"]!.GetValue<int>()));
                Assert.Equal(15, step["freeGameMatrix"]!.AsArray().Count);
                Assert.Equal(15, step["lastEvent"]!["freeGameResult"]!["matrix"]!.AsArray().Count);
                Assert.True(step["extend"]!["fwm"]!.GetValue<int>() >= WitcherFreeSpin.FirstMultiplier);
                Assert.False(step["isFinished"]!.GetValue<bool>());
            }
        }

        // Back on a socket opened again — a lost network: the join alone resumes the session, under <userId>, with no command of its own.
        await using var second = await host.ConnectAsync(token);
        var again = await JoinAsync(second, token);
        var resumed = again[userId]!.AsObject();
        Assert.Equal((freeSession, 4, Cheapest), (resumed["id"]!.GetValue<string>(), resumed["version"]!.GetValue<int>(), resumed["betId"]!.GetValue<string>()));
        Assert.Equal((WitcherSpin.FreeSpins, WitcherSpin.FreeSpins - 3), (resumed["freeGameTotal"]!.GetValue<int>(), resumed["freeGameRemain"]!.GetValue<int>()));
        Assert.Equal(15, resumed["normalGameMatrix"]!.AsArray().Count);
        Assert.Equal(15, resumed["freeGameMatrix"]!.AsArray().Count);
        Assert.False(resumed["isFinished"]!.GetValue<bool>());
        Assert.Null(resumed["commandId"]);

        // The five left, played to the end: the last frame is finished and tells no free spin to come.
        var frames = await PlayOutAsync(second, token, resumed);
        Assert.Equal(WitcherSpin.FreeSpins - 3, frames.Count);
        var last = frames[^1];
        Assert.True(last["isFinished"]!.GetValue<bool>());
        Assert.Null(last["freeGameRemain"]);
        Assert.Null(last["winJackpotAmount"]);
        lastCommand = last["commandId"]!.GetValue<string>();

        // A glt after the panic (GSS:696-708): the newest step, flat — the long dialect carries no cIdt, its own commandId is the match.
        await second.RequestAsync(Cc30SlotWire.LatestState, new JsonObject
        {
            ["stateType"] = Service, ["serviceId"] = Service, ["objectId"] = userId, ["token"] = token, ["commandId"] = NewCommand(),
        });
        var pushed = (await second.NextAsync(m => m.Event == Cc30SlotWire.StatePushed, Ct)).Data;
        Assert.Equal(lastCommand, pushed["commandId"]!.GetValue<string>());
        Assert.Equal(lastCommand, pushed["lastEvent"]!["commandId"]!.GetValue<string>());
        Assert.Null(pushed["cIdt"]);
        Assert.Null(pushed[Service]);

        // "Săn Tiền Thưởng": the twin swords on all five reels pop the one jackpot on the paid spin itself, and the session ends there.
        await host.OrderAsync(player.PlayerId, WitcherOrders.Jackpot, JackpotTier.Grand);
        var popped = await StepAsync(second, token, Cc30SlotWire.NormalSpinLong, new JsonObject { [Cc30SlotWire.BetIdLongKey] = Cheapest });
        var won = popped["winJackpotAmount"]!.GetValue<long>();
        Assert.True(popped["isFinished"]!.GetValue<bool>());
        Assert.InRange(won, FirstPool, FirstPool + CheapestBet);
        Assert.Equal("0;" + won.ToString("0.00", CultureInfo.InvariantCulture), popped["lastEvent"]!["normalGameResult"]!["jpInfo"]!.GetValue<string>());
        Assert.Equal(5, popped["lastEvent"]!["normalGameResult"]!["subSym1"]!.AsArray().Count);
        Assert.True(popped["lastEvent"]!["normalGameResult"]!["winAmount"]!.GetValue<long>() >= won);
        var jackpotSession = popped["id"]!.GetValue<string>();

        // A session over tells the socket its wallet as it now stands (docs/cong/go88/HOP-DONG-WITCHER.md; §11.4 of the family's contract).
        var balance = await host.BalanceAsync(player.PlayerId);
        var wallet = (await second.NextAsync(m => m.Event == Cc30Wire.WalletUpdated, Ct)).Data;
        Assert.Equal((balance, balance), (wallet["amount"]!.GetValue<long>(), wallet["availableAmount"]!.GetValue<long>()));

        // Every coin: the wallet is the grant less what the three sessions staked plus what they paid, and the pool is back at its seed.
        Assert.Equal(
            await host.Db.ScalarAsync<long>(
                $"SELECT ({Grant} + coalesce(sum(won), 0) - coalesce(sum(total_bet), 0))::bigint FROM game.cc30_slot_session WHERE player_id = {player.PlayerId}"),
            balance);
        Assert.Equal(FirstPool, await host.PoolAsync(1));

        // The four history calls, each as its own dialog asks it (docs/cong/go88/HOP-DONG-WITCHER.md §6).
        using var http = host.CreateClient();
        var page = await GetAsync(http, token, $"/cc30/history/getHistoryUserSpins?serviceId={Service}&from=0&size=6&c=VND");
        await Cc30HistoryRows.AssertAsync(host.Db, page["data"]!, lines: null, [freeSession], [jackpotSession]);
        Assert.Equal(won, page["data"]!["resultList"]!.AsArray()
            .Single(row => row!["sessionId"]!.GetValue<string>() == jackpotSession)!["totalJpWinAmount"]!.GetValue<long>());

        var summary = (await GetAsync(http, token, $"/cc30/history/getHistoryUserSpinSummary?serviceId={Service}&psId={freeSession}"))["data"]!;
        Assert.Equal(WitcherSpin.FreeSpins + 1, summary["total"]!.GetValue<int>());
        var scroll = summary["scroll"]!.AsArray().Select(entry => entry!.GetValue<string>()).ToList();
        Assert.Equal("0:normal:0:0:0:0", scroll[0]);
        Assert.Equal(WitcherSpin.FreeSpins, scroll.Count(entry => entry.Split(':')[1] == "free"));
        var item = summary["resultList"]!.AsArray().Single()!;
        Assert.Equal((CheapestBet, 50L, WitcherSpin.FreeSpins), (item["totalBetAmount"]!.GetValue<long>(), item["betDenom"]!.GetValue<long>(),
            item["freeGameTotal"]!.GetValue<int>()));
        Assert.Empty(item["jpInfo"]!.AsArray());

        var detail = (await GetAsync(http, token, $"/cc30/history/getHistoryUserSpinDetails?serviceId={Service}&psId={freeSession}&from=1&size=1&scroll=true"))["data"]!;
        // from rides on the answer even for the one step asked here: Ngộ Không's detail reads it with no check at all.
        Assert.Equal(1, detail["from"]!.GetValue<int>());
        var free = detail["resultList"]![0]!;
        Assert.Equal(("free", 15, 50L), (free["mode"]!.GetValue<string>(), free["matrixResult"]!.AsArray().Count, free["betDenom"]!.GetValue<long>()));
        Assert.True(free["extraData"]!["nextWildFreeMulplier"]!.GetValue<int>() >= WitcherFreeSpin.FirstMultiplier);
        Assert.Null(free["latestWinJackpotInfo"]);

        // The popup of the jackpot history asks with no Authorization at all (slotlib.ts:7088-7099): answered all the same.
        var pops = await GetWithoutTokenAsync(http, $"/cc30/jackpothistory/slot?serviceId=kts_{Service}&from=0&size=8&type=GRAND&betIds=10-20-30-40-50&c=VND");
        var pop = pops["data"]!.AsArray().Single()!;
        Assert.Equal(("witchershow1", "GRAND", CheapestBet, won),
            (pop["dn"]!.GetValue<string>(), pop["jpType"]!.GetValue<string>(), pop["betAmt"]!.GetValue<long>(), pop["jpAmt"]!.GetValue<long>()));

        await host.AssertNoCc30MoneyLeftUnbalancedAsync();
    }

    /// <summary>
    /// The popup of the jackpot history with the crowd in it (V1129): a page of virtual pops, newest first, each at a bet of the game and for
    /// no less than the pool's seed; the next page goes on from it; and a real pop is the first line of all, among them by its time.
    /// </summary>
    [Fact]
    public async Task The_jackpot_history_lists_the_crowds_pops_and_a_real_one_among_them_by_its_time()
    {
        await using var host = await HostAsync(open: true, Grant);
        var crowd = new List<string>();
        for (var i = 1; i <= 3; i++)
        {
            var name = await host.SignUpAsync($"witchcrowd{i}", $"khachxem{i}");
            crowd.Add($"khachxem{i}");
            await using var kind = host.Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id = {name.PlayerId}");
            Assert.Equal(1, await kind.ExecuteNonQueryAsync(Ct));
        }

        var player = await host.SignUpAsync("witcher03", "witchershow3");
        using var http = host.CreateClient();
        async Task<(long Total, List<(long Time, string Name, long Bet, long Won, string Tier)> Rows)> PageAsync(int from)
        {
            var page = await GetWithoutTokenAsync(http, $"/cc30/jackpothistory/slot?serviceId=kts_{Service}&from={from}&size=8&type=GRAND-MAJOR&betIds=10-20-30-40-50&c=VND");
            return (page["total"]!.GetValue<long>(), [.. page["data"]!.AsArray().Select(row => (
                row!["time"]!.GetValue<long>(), row["dn"]!.GetValue<string>(), row["betAmt"]!.GetValue<long>(), row["jpAmt"]!.GetValue<long>(), row["jpType"]!.GetValue<string>()))]);
        }

        var (total, first) = await PageAsync(0);
        var (_, second) = await PageAsync(8);
        Assert.True(total >= 16, $"{total} pops since the epoch: less than two pages.");
        Assert.Equal((8, 8), (first.Count, second.Count));
        var rows = first.Concat(second).ToList();
        Assert.Equal(rows.OrderByDescending(row => row.Time), rows);
        Assert.Equal(16, rows.Distinct().Count());
        Assert.All(rows, row =>
        {
            Assert.Contains(row.Name, crowd);
            Assert.Contains(row.Bet, new long[] { 1_000, 5_000, 10_000, 30_000, 100_000 });
            Assert.True(row is { Won: >= FirstPool, Tier: "GRAND" } && row.Time <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        });

        await using var client = await host.ConnectAsync(player.Tokens.Signature);
        await JoinAsync(client, player.Tokens.Signature);
        await host.OrderAsync(player.PlayerId, WitcherOrders.Jackpot, JackpotTier.Grand);
        var popped = await StepAsync(client, player.Tokens.Signature, Cc30SlotWire.NormalSpinLong, new JsonObject { [Cc30SlotWire.BetIdLongKey] = Cheapest });
        var (after, withReal) = await PageAsync(0);
        Assert.InRange(after, total + 1, total + 2);
        var real = Assert.Single(withReal, row => row.Name == "witchershow3");
        Assert.Equal((CheapestBet, popped["winJackpotAmount"]!.GetValue<long>(), "GRAND"), (real.Bet, real.Won, real.Tier));
        Assert.Equal(withReal.OrderByDescending(row => row.Time), withReal);
        await host.AssertNoCc30MoneyLeftUnbalancedAsync();
    }

    /// <summary>
    /// The three refusals the client reads, on one host: a closed game is joined and its paid spin alone refused (<c>0029</c>, the client
    /// leaves the game); opened, a wallet too small for the cheapest bet is <c>0001</c> (a dialog, and the client plays on); and a free spin
    /// with no session is <c>0007</c>. Every code under the long keys, which is how this client reads an error.
    /// </summary>
    [Fact]
    public async Task A_closed_game_a_wallet_too_small_and_a_free_spin_without_a_session_are_each_told_by_their_own_code()
    {
        await using var host = await HostAsync(open: false, CheapestBet - 1);
        var player = await host.SignUpAsync("witcher02", "witchershow2");
        var token = player.Tokens.Signature;
        await using var client = await host.ConnectAsync(token);
        Assert.Equal(Pools(FirstPool), Amounts((await JoinAsync(client, token))["jackpot"]!));

        Assert.Equal(Cc30SlotWire.Maintenance, await RefusedAsync(client, token, Cc30SlotWire.NormalSpinLong, new JsonObject { [Cc30SlotWire.BetIdLongKey] = Cheapest }));

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(WitcherGame.Gid, open: true, "the tests", "open for the tests", Ct));
        Assert.Equal(Cc30SlotWire.NotEnoughMoney, await RefusedAsync(client, token, Cc30SlotWire.NormalSpinLong, new JsonObject { [Cc30SlotWire.BetIdLongKey] = Cheapest }));
        Assert.Equal(CheapestBet - 1, await host.BalanceAsync(player.PlayerId));

        Assert.Equal(Cc30SlotWire.NoSession, await RefusedAsync(client, token, FreeSpinRequest, []));
        await host.AssertNoCc30MoneyLeftUnbalancedAsync();
    }

    /// <summary>
    /// The ONE GRAND as the client keys it: <c>TWITCHER_JP_GRAND</c>, no bet level in the key, the same number whatever the bet
    /// (WitcherFrames.PoolKey — Jackpot9985.renderJackpot reads that one key, T553/Jackpot9985.js:20-31).
    /// </summary>
    private static Dictionary<string, long> Pools(long holds) =>
        new(StringComparer.Ordinal) { [WitcherFrames.PoolKey] = holds };

    private static Dictionary<string, long> Amounts(JsonNode pools) =>
        pools.AsObject().ToDictionary(entry => entry.Key, entry => entry.Value!.GetValue<long>(), StringComparer.Ordinal);

    /// <summary>The free spins the client asks for while the session says one waits, to its end; 200 ms apart, as its own pacing is.</summary>
    private static async Task<List<JsonObject>> PlayOutAsync(Cc30Client client, string token, JsonObject last)
    {
        var frames = new List<JsonObject>();
        while (!last["isFinished"]!.GetValue<bool>())
        {
            last = await StepAsync(client, token, FreeSpinRequest, []);
            frames.Add(last);
            Assert.True(frames.Count <= WitcherSpin.FreeSpins, "A free game ends within its eight spins.");
            await Task.Delay(200, Ct);
        }

        return frames;
    }

    /// <summary>The join as a client without USE_SHORT_PARAM sends it: the long event, the long keys, the raw token.</summary>
    private static async Task<JsonObject> JoinAsync(Cc30Client client, string token)
    {
        var command = NewCommand();
        await client.RequestAsync(JoinRequest, new JsonObject
        {
            ["code"] = string.Empty, ["env"] = 1, ["lang"] = "vi", ["token"] = token, ["serviceId"] = Service, ["commandId"] = command,
        });
        var join = (await client.NextAsync(m => m.Event == Cc30SlotWire.JoinResult, Ct)).Data;
        Assert.Equal(command, join["commandId"]!.GetValue<string>());
        return join;
    }

    /// <summary>A command and the step it is answered with: <c>state-updated</c>, whose step rides under the service and a <c>data</c>.</summary>
    private static async Task<JsonObject> StepAsync(Cc30Client client, string token, string eventName, JsonObject data)
    {
        var (command, message) = await SendAsync(client, token, eventName, data);
        Assert.True(message.Event == Cc30SlotWire.StateUpdated, $"{eventName} was refused: {message.Payload.ToJsonString()}");
        var step = message.Data[Service]!["data"]!.AsObject();
        Assert.Equal(command, step["commandId"]!.GetValue<string>());
        return step;
    }

    /// <summary>A command refused: the code of its <c>error-pushed</c> entry, which names the command under the long key.</summary>
    private static async Task<string> RefusedAsync(Cc30Client client, string token, string eventName, JsonObject data)
    {
        var (command, message) = await SendAsync(client, token, eventName, data);
        Assert.True(message.Event == Cc30SlotWire.Error, $"{eventName} was served: {message.Payload.ToJsonString()}");
        var refused = message.Payload.AsArray()[0]!.AsObject();
        Assert.Equal(command, refused["commandId"]!.GetValue<string>());
        return refused["code"]!.GetValue<string>();
    }

    private static async Task<(string Command, Cc30Message Message)> SendAsync(Cc30Client client, string token, string eventName, JsonObject data)
    {
        var command = NewCommand();
        data["token"] = token;
        data["serviceId"] = Service;
        data["commandId"] = command;
        await client.RequestAsync(eventName, data);
        return (command, await client.NextAsync(m => m.Event is Cc30SlotWire.StateUpdated or Cc30SlotWire.Error, Ct));
    }

    /// <summary>A command id as the client writes it: the service, three dashes and a uuid (Cc30SlotSessionStore.IsCommandId).</summary>
    private static string NewCommand() => Service + "---" + Guid.NewGuid().ToString("D");

    private async Task<WitcherHost> HostAsync(bool open, long grant)
    {
        var db = await fixture.CreateDatabaseAsync();
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(WitcherGame.Gid, open: true, "the tests", "open for the tests", Ct));
        }

        return new WitcherHost(db, grant);
    }

    private static async Task<JsonNode> GetAsync(HttpClient http, string token, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Authorization", token);
        using var response = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    private static async Task<JsonNode> GetWithoutTokenAsync(HttpClient http, string path)
    {
        using var response = await http.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    /// <summary>The real game host of a generation-B portal on an in-memory server and a fresh database; public sign-up closed.</summary>
    private sealed class WitcherHost : GameHostFactory
    {
        private readonly string _grant;

        public WitcherHost(TestDatabase db, long grant)
        {
            Db = db;
            _grant = grant.ToString(CultureInfo.InvariantCulture);
            var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = _grant })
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
            var result = await Identity.SignUpAsync(
                new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-witcher", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public Task<long> BalanceAsync(long playerId) => Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = {playerId}");

        /// <summary>What a GRAND of the bet level holds, its seed before its first spin (Cc30SlotPoolReader reads it the same way).</summary>
        public Task<long> PoolAsync(int betLevel) => Db.ScalarAsync<long>(
            $"""
             SELECT greatest(coalesce(a.balance, 0), p.seed) FROM game.cc30_slot_pool AS p
               LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
              WHERE p.game_id = {WitcherGame.Gid} AND p.bet_level = {betLevel}
             """);

        /// <summary>A socket opened as the Ktek bundle opens it, with the socket signature the lobby wrote (docs/cong/THIET-KE-XI-DACH-DOI-B.md §8.2).</summary>
        public async Task<Cc30Client> ConnectAsync(string token)
        {
            var client = Server.CreateWebSocketClient();
            var query = $"?token={Uri.EscapeDataString(token)}&stkn=&sv=v5&env=portal&games=all&ssid=x&EIO=3&transport=websocket";
            var socket = await client.ConnectAsync(new Uri(Server.BaseAddress, Cc30Hosting.SocketPath + query), Ct);
            var cc30 = new Cc30Client(socket);
            await cc30.OpenAsync();
            return cc30;
        }

        /// <summary>An operator's order for the player's next paid spin, written as the admin host writes it (docs/TINH-NANG-CHO-PHEP.md).</summary>
        public async Task OrderAsync(long playerId, short kind, JackpotTier? tier = null)
        {
            await using var command = Db.Admin.CreateCommand(
                $"INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES ({WitcherGame.Gid}, {playerId}, {kind}, {(tier is { } t ? ((short)t).ToString(CultureInfo.InvariantCulture) : "NULL")}, 'the tests')");
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        /// <summary>Every transaction of the family's sessions sums to zero (CLAUDE.md §3.2 rule 7).</summary>
        public async Task AssertNoCc30MoneyLeftUnbalancedAsync() => Assert.Equal(0L, await Db.ScalarAsync<long>(
            """
            SELECT count(*) FROM (SELECT t.id FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id
                                   WHERE t.reference_kind = 25 GROUP BY t.id HAVING sum(e.amount) <> 0) AS x
            """));

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", _grant);
            builder.UseSetting(IdentityOptions.RegistrationOpenKey, "false");
            builder.UseSetting(Portal.ConfigurationKey, PortalName);
            builder.ConfigureTestServices(services => services.AddSingleton<IPortalStampReader>(new NamedPortalStamp(PortalName)));
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
