using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Games.RongHo;
using Games.RongHo.Ktek;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.RongHo;
using Platform.GameHost.Games.RongHo.Ktek;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.Cc30;
using Platform.Protocol.RongHo.Ktek;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests;

/// <summary>
/// Rồng Hổ Ktek (2507) end to end on a generation-B portal's game host — the real host on its one cc30 socket path, a real database, the
/// socket spoken as the bundle ktek_rng_3919 speaks it (docs/cong/go88/HOP-DONG-RONG-HO-3919.md): the join of the game that IS the join of
/// its one table, a bet and its copy, the table's and the player's frames through a whole round, the commitment opened by the key, the
/// settlement against the ledger, the leave; the catch-up on a new socket and the chat on the table's language channel; and the four REST
/// calls the bundle's popups make.
/// </summary>
public sealed class RongHoKtekGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private const short GameId = RongHoKtekVariant.GameId;

    private const string PortalName = "go88";

    /// <summary>A round of 9.5 s: the contract's phases, shortened — betting kept long enough for a slow host to bet in it.</summary>
    private static readonly RoundSchedule Short = new(
        start: TimeSpan.FromSeconds(1),
        betting: TimeSpan.FromSeconds(6),
        locked: TimeSpan.FromMilliseconds(500),
        reveal: TimeSpan.FromSeconds(1),
        finish: TimeSpan.FromSeconds(1));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// One player's round: the table on joining the game, a bet on Rồng and on Hòa, the same command sent again (taken once), a second
    /// command raising the TOTAL on a gate, the result with the key that opens the MD5 shown before the bets, the finish with the money,
    /// and the leave to the portal's lobby.
    /// </summary>
    [Fact]
    public async Task A_round_at_the_public_table_is_played_through_the_socket_and_paid_as_its_frames_tell()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("rh2507a", "rongmot");
        await host.PickAvatarAsync(player.PlayerId, "Avatar41");
        var token = player.Tokens.Signature;
        await using var client = await host.ConnectAsync(token);
        var me = player.PlayerId.ToString(CultureInfo.InvariantCulture);

        // 🔴 The join of the game is the table itself: the answer names it, its frame under its id and the player's own under the user's.
        // This bundle has no table lobby — a list of tables would leave the player before an empty background (contract §11.1).
        var nlr = await JoinAsync(client, token);
        Assert.Equal(RongHoKtekWire.TableId, nlr["userInfo"]!["tableId"]!.GetValue<string>());
        Assert.Equal(RongHoKtekWire.NotifyChannel, nlr["gc"]!.GetValue<string>());
        var mdu = nlr["userInfo"]!["mdu"]!;
        Assert.Equal((me, "rongmot", "Avatar41", Grant), (Str(mdu["eui"]), Str(mdu["dn"]), Str(mdu["av"]), mdu["mn"]!.GetValue<long>()));
        var row = nlr[me]!.AsObject();
        var table = nlr[RongHoKtekWire.TableId]!.AsObject();
        Assert.Equal(Grant, row["mn"]!.GetValue<long>());

        // 🔴 pi has SEVEN fields and its uenv is 0: with four the client takes the LOBBY menu and the player has no button to leave.
        var pi = Str(row["pi"]).Split(':');
        Assert.Equal(7, pi.Length);
        Assert.Equal([me, "rongmot", "Avatar41", Grant.ToString(CultureInfo.InvariantCulture), "0", "0", "0"], pi);

        // The table's rules: nineteen caps — the client takes its list of bettable gates from this field alone — and the ten chips.
        Assert.Equal(RongHoKtekGates.Count, Str(table["mxa"]).Split(',').Length);
        Assert.Equal("1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000", Str(table["rob"]));
        Assert.Matches("^[0-9a-f]{32}$", Str(table["md5"]));
        Assert.Null(table["keyR"]);

        await client.OpenChannelAsync(RongHoKtekWire.TableNamespace);
        var betting = await client.NextAsync(m => m.Event == RongHoKtekWire.TableState && Phase(m.Data) == (int)RongHoKtekPhase.Betting, Ct);
        var gn = Str(betting.Data["gn"]);
        var md5 = Str(betting.Data["md5"]);

        // The gates written as STRINGS, as the client writes them; the request sent twice: the copy is left to the first one's answer.
        var stakes = new JsonArray { new JsonObject { ["type"] = "1", ["betAmount"] = 10_000 }, new JsonObject { ["type"] = "3", ["betAmount"] = 5_000 } };
        await client.RequestAsync(RongHoKtekWire.Bet, Bet(token, gn, 1, stakes, "b-1"));
        await client.RequestAsync(RongHoKtekWire.Bet, Bet(token, gn, 1, stakes, "b-1"));
        var cbr = await client.NextAsync(m => m.Event == RongHoKtekWire.BetResult, Ct);
        Assert.Equal("b-1", Str(cbr.Data["cId"]));
        Assert.Equal("1:10000,3:5000", Str(cbr.Data["pbd"]));
        Assert.Equal(15_000, cbr.Data["ttb"]!.GetValue<long>());
        Assert.Equal(Grant - 15_000, cbr.Data["mn"]!.GetValue<long>());

        // 🔴 betAmount is the player's TOTAL on the gate, not what is added: 18,000 on a gate holding 10,000 takes 8,000 more.
        var raised = new JsonArray { new JsonObject { ["type"] = "1", ["betAmount"] = 18_000 } };
        await client.RequestAsync(RongHoKtekWire.Bet, Bet(token, gn, 2, raised, "b-2"));
        var second = await client.NextAsync(m => m.Event == RongHoKtekWire.BetResult && Str(m.Data["cId"]) == "b-2", Ct);
        Assert.Equal("1:18000,3:5000", Str(second.Data["pbd"]));
        Assert.Equal(Grant - 23_000, second.Data["mn"]!.GetValue<long>());

        // Nothing of the coup before phase 3: the lock's tsu carries no card and no key, and no pse comes before it.
        var locked = await client.NextAsync(
            m => m.Event == RongHoKtekWire.ShowResult || (m.Event == RongHoKtekWire.TableState && Phase(m.Data) == (int)RongHoKtekPhase.Locked), Ct);
        Assert.Equal(RongHoKtekWire.TableState, locked.Event);
        Assert.Null(locked.Data["rg"]);
        Assert.Null(locked.Data["key"]);

        // The reveal, private to a player who bet: the cards, the winning gates and the key that opens the hash shown before the bets.
        var pse = await client.NextAsync(m => m.Event == RongHoKtekWire.ShowResult, Ct);
        var coup = CoupOf(Str(pse.Data["rg"]));
        Assert.Equal(coup.ResultCode, int.Parse(Str(pse.Data["rg"]).Split(',')[2], CultureInfo.InvariantCulture));
        Assert.Equal(RongHoKtekCommitment.KeyROf(coup), Str(pse.Data["keyR"]));
        Assert.Equal(md5, RongHoKtekCommitment.Md5Of(coup, Str(pse.Data["key"]), pse.Data["keyI"]!.GetValue<int>()));
        Assert.Equal(RongHoKtekGates.Winning(coup).Order(), Str(pse.Data["gwr"]).Split(',').Select(gate => int.Parse(gate, CultureInfo.InvariantCulture)).Order());
        // 🔴 pwr is the flag the client renders the finish by: without it the pfe renders it a second time.
        Assert.NotNull(pse.Data["pwr"]);
        Assert.InRange(pse.Data["sc"]!.GetValue<int>(), RongHoKtekWire.Dragon, RongHoKtekWire.Tiger);

        // The finish, after the money moved: what the gates paid, and the wallet the ledger holds.
        var pfe = await client.NextAsync(m => m.Event == RongHoKtekWire.Finish, Ct);
        var outcome = RongHoKtekRules.Settle(
            [new PlacedBet(1, player.PlayerId, 1, 18_000), new PlacedBet(2, player.PlayerId, 3, 5_000)], coup);
        var mine = outcome.Players.Single(entry => entry.PlayerId == player.PlayerId);
        Assert.Equal(gn, Str(pfe.Data["gn"]));
        Assert.Equal(mine.Returned, pfe.Data["wam"]!.GetValue<long>() + pfe.Data["tam"]!.GetValue<long>());
        var balance = Assert.Single(await host.Db.Ledger.ReadPlayerBalancesAsync([player.PlayerId], Ct)).Gold;
        Assert.Equal(Grant - 23_000 + mine.Returned, balance);
        // 🔴 mn is the wallet AFTER the payout: the client subtracts wam and tam from it to find where the count-up starts.
        Assert.Equal(balance, pfe.Data["mn"]!.GetValue<long>());

        // 🔴 The leave is out of the GAME, to the portal's lobby: on client-leave-table-result this client would join the game again.
        await client.RequestAsync(RongHoKtekWire.LeaveTable, new JsonObject
        {
            ["serviceId"] = RongHoKtekWire.ServiceId, ["token"] = token, ["commandId"] = "l-1",
        });
        var left = await client.NextAsync(m => m.Event is RongHoKtekWire.LeaveGameResult or Cc30Wire.LeaveTableResult, Ct);
        Assert.Equal(RongHoKtekWire.LeaveGameResult, left.Event);
        Assert.Equal((RongHoKtekWire.ServiceId, RongHoKtekWire.NotifyChannel, "l-1"), (Str(left.Data["serviceId"]), Str(left.Data["gc"]), Str(left.Data["cId"])));
    }

    /// <summary>
    /// The catch-up and the chat: a reconnected client asks on a new socket that has joined nothing and is at the table; a line of its own
    /// is then pushed 🔴 on the table's LANGUAGE channel — presence-&lt;tableId&gt;-vi, which this bundle alone filters by — and kept.
    /// </summary>
    [Fact]
    public async Task A_catch_up_on_a_new_socket_is_at_the_table_and_a_line_rides_the_language_channel()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("rh2507b", "ronghai");
        var token = player.Tokens.Signature;
        await using (var dropped = await host.ConnectAsync(token))
        {
            await JoinAsync(dropped, token);
        }

        // The connection dropped: the client reconnects and asks for the latest state, never for the game again.
        await using var client = await host.ConnectAsync(token);
        var me = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        await client.RequestAsync(RongHoKtekWire.LatestState, new JsonObject
        {
            ["serviceId"] = RongHoKtekWire.ServiceId, ["token"] = token, ["commandId"] = "g-1",
        });
        var mst = await client.NextAsync(m => m.Event == RongHoKtekWire.MultiState, Ct);
        Assert.Equal(("g-1", "g-1"), (Str(mst.Data["cId"]), Str(mst.Data["commandId"])));
        Assert.Equal(RongHoKtekWire.TableId, Str(mst.Data[me]!["tId"]));
        Assert.Equal(RongHoKtekWire.TableId, Str(mst.Data[RongHoKtekWire.TableId]!["tId"]));

        // 🔴 Only the chat's LANGUAGE namespace is opened, never the table's: a frame reaches a socket only through a namespace it has
        // opened (Cc30Session.SendChannel asks HasOpened), so a line that arrives below arrived on presence-<tableId>-vi and nowhere else.
        var chatNamespace = RongHoKtekWire.NamespaceOf(RongHoKtekWire.ChatChannel(RongHoKtekWire.TableId));
        Assert.Equal("/p-" + RongHoKtekWire.TableId + "-" + RongHoKtekWire.ChatLanguage, chatNamespace);
        await client.OpenChannelAsync(chatNamespace);
        await client.RequestAsync(RongHoKtekWire.SendChat, new JsonObject
        {
            ["serviceId"] = Cc30Wire.ChatServiceId,
            ["chatServiceId"] = RongHoKtekWire.ServiceId,
            ["token"] = token,
            ["content"] = me + Cc30Wire.ChatIdSeparator + "chao ca nha",
            ["commandId"] = "c-0",
        });
        var told = await client.NextAsync(m => m.Event == Cc30Wire.SendChat, Ct);
        Assert.Equal(
            ("ronghai", me + Cc30Wire.ChatIdSeparator + "chao ca nha", RongHoKtekWire.ChatGroup(RongHoKtekWire.TableId)),
            (Str(told.Data["senderName"]), Str(told.Data["content"]), Str(told.Data["groupId"])));

        await client.RequestAsync(RongHoKtekWire.ReadChat, new JsonObject
        {
            ["serviceId"] = Cc30Wire.ChatServiceId,
            ["chatServiceId"] = RongHoKtekWire.ServiceId,
            ["token"] = token,
            ["groupId"] = RongHoKtekWire.ChatGroup(RongHoKtekWire.TableId),
            ["numberRecord"] = RongHoKtekWire.ChatHistoryKept,
        });
        var history = await client.NextAsync(m => m.Event == Cc30Wire.ChatHistory, Ct);
        Assert.Equal(RongHoKtekWire.ChatGroup(RongHoKtekWire.TableId), Str(history.Data["groupId"]));
        var kept = Assert.Single(history.Data["listMessageChat"]!.AsArray());
        Assert.Equal(me + Cc30Wire.ChatIdSeparator + "chao ca nha", Str(kept!["content"]));
    }

    /// <summary>
    /// The four REST calls of the bundle's popups (contract §8): the statistics 🔴 with NO token, the player's own rounds with one, the
    /// day's top winners, and the table's player list.
    /// </summary>
    [Fact]
    public async Task The_popups_rest_calls_answer_the_round_the_player_just_played()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("rh2507c", "rongba");
        var token = player.Tokens.Signature;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(RongHoKtekWire.TableNamespace);
        var betting = await client.NextAsync(m => m.Event == RongHoKtekWire.TableState && Phase(m.Data) == (int)RongHoKtekPhase.Betting, Ct);
        var gn = Str(betting.Data["gn"]);
        var stakes = new JsonArray { new JsonObject { ["type"] = "2", ["betAmount"] = 7_000 } };
        await client.RequestAsync(RongHoKtekWire.Bet, Bet(token, gn, 1, stakes, "b-1"));
        await client.NextAsync(m => m.Event == RongHoKtekWire.BetResult, Ct);
        var pfe = await client.NextAsync(m => m.Event == RongHoKtekWire.Finish, Ct);
        var coup = CoupOf(Str(pfe.Data["rg"]));

        using var http = host.CreateClient();

        // The statistics: no Authorization header at all (T256/serviceRest.js get sets none), newest first, with the counters beside them.
        using var statistic = await http.GetAsync(
            $"{Cc30Rest.StatisticHistoryFullPath}?gameId={RongHoKtekWire.HistoryGameKey}&tableId={RongHoKtekWire.TableId}&sizes=120&latestSize=120", Ct);
        Assert.Equal(HttpStatusCode.OK, statistic.StatusCode);
        var data = JsonNode.Parse(await statistic.Content.ReadAsStringAsync(Ct))!["data"]!;
        var latest = data["latestList"]!.AsArray();
        Assert.NotEmpty(latest);
        Assert.Equal(coup.ResultCode, latest[0]!["rs"]!.GetValue<int>());
        Assert.Equal(latest.Count, data["totalItems"]!.GetValue<int>());
        var counters = data["dts"]!.AsArray().ToDictionary(row => row!["type"]!.GetValue<int>(), row => row!["cWin"]!.GetValue<int>());
        Assert.Equal([RongHoKtekWire.Dragon, RongHoKtekWire.Tiger, RongHoKtekWire.Tie], counters.Keys.Order());
        Assert.Equal(latest.Count, counters.Values.Sum());

        // The player's own rounds: one a page, with the cards, the commitment and the gates it bet on, the gate by its ID.
        using var ask = new HttpRequestMessage(HttpMethod.Get, $"{Cc30Rest.UserHistoryPath}?gameId={RongHoKtekWire.HistoryGameKey}&size=1&curPage=1");
        ask.Headers.TryAddWithoutValidation("Authorization", token);
        using var history = await http.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        var mine = JsonNode.Parse(await history.Content.ReadAsStringAsync(Ct))!["data"]!;
        var round = mine["resultList"]![0]!;
        Assert.Equal(gn, Str(round["gameNum"]));
        var result = round["result"]![0]!;
        Assert.Equal(RongHoKtekCards.Code(coup.DragonCard), result["dragonCard"]!["id"]!.GetValue<int>());
        Assert.Equal(coup.DragonCard.Rank, result["dragonScore"]!.GetValue<int>());
        Assert.Equal(RongHoKtekCards.Code(coup.TigerCard), result["tigerCard"]!["id"]!.GetValue<int>());
        Assert.Equal(RongHoKtekCommitment.KeyROf(coup), Str(result["keyR"]));
        Assert.Equal(Str(result["md5"]), RongHoKtekCommitment.Md5Of(coup, Str(result["key"]), result["keyI"]!.GetValue<int>()));
        var item = Assert.Single(round["items"]!.AsArray());
        Assert.Equal((2, 7_000L), (item!["code"]!.GetValue<int>(), item["value"]!.GetValue<long>()));
        Assert.Equal(1, mine["totalPage"]!.GetValue<int>());

        // The day's top winners, if the round paid: the caller's own row is the one marked.
        using var topAsk = new HttpRequestMessage(HttpMethod.Get, RongHoKtekRest.TopWinnersPath + $"?gameId={RongHoKtekWire.HistoryGameKey}&c=VND");
        topAsk.Headers.TryAddWithoutValidation("Authorization", token);
        using var top = await http.SendAsync(topAsk, Ct);
        Assert.Equal(HttpStatusCode.OK, top.StatusCode);
        var winners = JsonNode.Parse(await top.Content.ReadAsStringAsync(Ct))!["data"]!["winners"]!.AsArray();
        Assert.All(winners, winner => Assert.True(winner!["winAmount"]!.GetValue<long>() > 0));
        if (winners.Count > 0)
        {
            Assert.Equal(1, winners[0]!["rank"]!.GetValue<int>());
            Assert.Equal("rongba", Str(winners[0]!["displayName"]));
            Assert.True(winners[0]!["isCU"]!.GetValue<bool>());
        }

        // The table's player list: the page asked for, the player among its rows, written as a seat is.
        using var listAsk = new HttpRequestMessage(HttpMethod.Post, RongHoKtekRest.TablePlayersPath)
        {
            Content = new StringContent("""{"currPage":1,"pageSize":15}""", Encoding.UTF8, "application/json"),
        };
        listAsk.Headers.TryAddWithoutValidation("Authorization", token);
        using var list = await http.SendAsync(listAsk, Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var page = JsonNode.Parse(await list.Content.ReadAsStringAsync(Ct))!["data"]!;
        Assert.Equal((1, 1), (page["currPage"]!.GetValue<int>(), page["totalPage"]!.GetValue<int>()));
        var rows = Str(page["players"]).Split(',').Select(entry => entry.Split(':')).ToList();
        Assert.Equal(player.PlayerId, long.Parse(Assert.Single(rows)[0], CultureInfo.InvariantCulture));
        Assert.Equal("rongba", rows[0][1]);
    }

    private static string Str(JsonNode? node) => node!.GetValue<string>();

    /// <summary>The phase of a frame's <c>cs</c>, "phase:st:nt".</summary>
    private static int Phase(JsonObject data) => int.Parse(Str(data["cs"]).Split(':')[0], CultureInfo.InvariantCulture);

    /// <summary>The coup of an <c>rg</c>: "dragonCode:dragonScore,tigerCode:tigerScore,resultType".</summary>
    private static Coup CoupOf(string rg)
    {
        var parts = rg.Split(',');
        return new Coup(
            RongHoKtekCards.Of(int.Parse(parts[0].Split(':')[0], CultureInfo.InvariantCulture)),
            RongHoKtekCards.Of(int.Parse(parts[1].Split(':')[0], CultureInfo.InvariantCulture)));
    }

    private static JsonObject Bet(string token, string gn, long idx, JsonArray stakes, string commandId) => new()
    {
        ["serviceId"] = RongHoKtekWire.ServiceId,
        ["bettingDetails"] = stakes.DeepClone(),
        ["token"] = token,
        ["gn"] = gn,
        ["idx"] = idx,
        ["commandId"] = commandId,
        ["version"] = 1,
    };

    /// <summary>Joins the game — asked again while the host has no round to show yet (it answers 0099 then).</summary>
    private static async Task<JsonObject> JoinAsync(Cc30Client client, string token)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var commandId = "j-" + attempt.ToString(CultureInfo.InvariantCulture);
            await client.RequestAsync(RongHoKtekWire.JoinGame, new JsonObject
            {
                ["serviceId"] = RongHoKtekWire.ServiceId,
                ["token"] = token,
                ["env"] = 0,
                ["lang"] = "vi",
                ["commandId"] = commandId,
                ["version"] = 1,
            });
            var answer = await client.NextAsync(m => m.Event is RongHoKtekWire.JoinResult or RongHoKtekWire.Error, Ct);
            if (answer.Event == RongHoKtekWire.JoinResult)
            {
                Assert.Equal(commandId, Str(answer.Data["cId"]));
                return answer.Data;
            }

            await Task.Delay(200, Ct);
        }

        throw new InvalidOperationException("The table never opened.");
    }

    private async Task<KtekHost> HostAsync()
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", Ct));
        return new KtekHost(db);
    }

    /// <summary>The real game host of a generation-B portal on an in-memory server and a fresh database, 2507 on the short schedule.</summary>
    private sealed class KtekHost : GameHostFactory
    {
        public KtekHost(TestDatabase db)
        {
            Db = db;
            var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = "10000000" })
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
                new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-rh2507", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        /// <summary>The player picks a frame of the clients' atlas, as the portal's update-info stores it.</summary>
        public async Task PickAvatarAsync(long playerId, string frame) =>
            Assert.True(await Identity.SetAvatarAsync(playerId, AvatarNames.IdOf(frame)!.Value, Ct));

        /// <summary>A socket opened as the Ktek bundle opens it, with the socket signature its lobby wrote.</summary>
        public async Task<Cc30Client> ConnectAsync(string token)
        {
            var client = Server.CreateWebSocketClient();
            var query = $"?token={Uri.EscapeDataString(token)}&stkn=&sv=v5&env=portal&games=all&ssid=x&EIO=3&transport=websocket";
            var socket = await client.ConnectAsync(new Uri(Server.BaseAddress, Cc30Hosting.SocketPath + query), Ct);
            var cc30 = new Cc30Client(socket);
            await cc30.OpenAsync();
            return cc30;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            builder.UseSetting(Portal.ConfigurationKey, PortalName);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IPortalStampReader>(new NamedPortalStamp(PortalName));

                // The version's values with the short schedule: registered after the hosting's, so this is the one its parts read.
                services.AddKeyedSingleton(
                    GameId,
                    new RongHoOptions(GameId, Short, RongHoKtekVariant.MinimumStake, RongHoKtekVariant.Limits));
            });
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
