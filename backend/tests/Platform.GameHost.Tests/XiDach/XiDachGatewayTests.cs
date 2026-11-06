using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests.XiDach;

/// <summary>
/// Xì Hoàng Gia end to end at a solo table — the real game host on the one cc30 socket path, a real database, the socket spoken as the client
/// speaks it (docs/HOP-DONG-XI-HOANG-GIA.md §4–8): the lobby, the solo table's jtr, a bet, "Bắt đầu", a stand, the dealer's turn, the
/// settlement against the ledger — and 🔴 no code of the dealer's cards in any frame before the dealer plays.
/// </summary>
public sealed class XiDachGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private const short GameId = 422;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_solo_round_is_played_through_the_socket_and_paid_as_its_frames_tell()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("xidach01", "xidachshow1");
        var token = player.Tokens.AccessToken;
        var me = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var client = await host.ConnectAsync(token);

        // The lobby: six public tables, the solo frame 1K-200M, the player as the table knows it (GS:201-226).
        await client.RequestAsync("client-join-game-request", Request(token, "j-1", new JsonObject { ["env"] = 1, ["lang"] = "vi" }));
        var joined = await client.NextAsync(m => m.Event == "client-join-game-result", Ct);
        Assert.Equal(6, joined.Data["3966"]!["tl"]!.GetValue<string>().Split(',').Length);
        Assert.Equal("1:200000", joined.Data["pt"]!.GetValue<string>());
        Assert.Equal(me, joined.Data["userInfo"]!["mdu"]!["eui"]!.GetValue<string>());

        // The solo table: jtr naming the command, the table under groupId, the player under its id (GS:625-647).
        await client.RequestAsync("join-private-table", Request(token, "p-1"));
        var jtr = await client.NextAsync(m => m.Event == "jtr", Ct);
        var tableId = jtr.Data["groupId"]!.GetValue<string>();
        Assert.Equal("p-1", jtr.Data["cId"]!.GetValue<string>());
        Assert.Equal(1, jtr.Data[tableId]!["pt"]!.GetValue<int>());
        Assert.NotNull(jtr.Data[me]!["pi"]);

        // The driver opens the round; the bet is a total on the middle hand; "Bắt đầu" ends the betting.
        var frames = new List<JsonObject>();
        var betting = await NextStateAsync(client, frames, phase: 4);
        var gn = betting["gn"]!.GetValue<string>();
        await client.RequestAsync("private-betting", Request(token, "b-1", new JsonObject
        {
            ["bettingDetails"] = new JsonArray(new JsonObject { ["betAmount"] = 10_000, ["handId"] = 0 }),
            ["channelId"] = tableId,
            ["tableId"] = tableId,
            ["gn"] = gn,
        }));
        var pbt = await client.NextAsync(m => m.Event is "pbt" or "ep", Ct);
        Assert.Equal("pbt", pbt.Event);
        Assert.Equal("b-1", pbt.Data["cId"]!.GetValue<string>());
        Assert.Equal("0:10000", pbt.Data["pmb"]!.GetValue<string>());
        Assert.Equal(Grant - 10_000, await host.BalanceAsync(player.PlayerId));

        await client.RequestAsync("confirm-bet", Request(token, "c-1"));
        var cb = await client.NextAsync(m => m.Event == "cb", Ct);
        Assert.Equal("c-1", cb.Data["cId"]!.GetValue<string>());

        // Phase 7: its two cards, turned over; it stands at once.
        var drawing = await NextStateAsync(client, frames, phase: 7);
        var hand = Hand(drawing["cr"]!.GetValue<string>(), 0);
        Assert.Equal(("2", "1"), (hand[2], hand[4]));
        Assert.Equal(2, hand[3].Split(',').Length);
        await client.RequestAsync("client-stop-draw-card-request", Request(token, "s-1", new JsonObject { ["channelId"] = tableId, ["tableId"] = tableId }));
        var stood = await client.NextAsync(m => m.Event == "state-updated" && m.Data["cId"]?.GetValue<string>() == "s-1", Ct);
        Assert.Equal("1", Hand(stood.Data["cr"]!.GetValue<string>(), 0)[1]);

        // The dealer plays, the round is paid: phase 10 tells the hand's result, and the wallet moved by exactly its money.
        var finished = await NextStateAsync(client, frames, phase: 10);
        var result = Hand(finished["cr"]!.GetValue<string>(), 0)[7];
        Assert.Contains(result, (string[])["2", "1", "0", "-1", "-2"]);
        var returned = await host.Db.ScalarAsync<long>($"SELECT returned - extra_paid FROM game.xidach_round_player WHERE player_id = {player.PlayerId}");
        Assert.Equal(Grant - 10_000 + returned, await host.BalanceAsync(player.PlayerId));
        Assert.Contains(XiDachWire_MayNextGame, finished["ac"]!.AsArray().Select(a => a!.GetValue<string>()));

        // 🔴 No frame before the dealer's phase carried a code of its cards (dcr: stake-less, its codes the third field).
        var early = frames.Where(f => Phase(f) < 8 && f["dcr"] is not null).ToList();
        Assert.NotEmpty(early);
        Assert.All(early, f => Assert.Equal(string.Empty, f["dcr"]!.GetValue<string>().Split(':')[2]));

        // The history popup through its real path (PH:122-265): the round, a solo one, its hand as the table showed it at the end; its win is the
        // money the round moved — the wallet holds plenty, no double loss is cut short — and its result the frame's, in the history's words.
        using var http = host.CreateClient();
        var page = (await GetAsync(http, "/cc30/history/getUserHistory?gameId=ktrng_3966&size=1&curPage=1&type=1", token))["data"]!;
        Assert.Equal((1, 1), (page["curPage"]!.GetValue<int>(), page["totalPage"]!.GetValue<int>()));
        var told = page["resultList"]!.AsArray().Single()!;
        Assert.Equal((2, gn), (told["tableType"]!.GetValue<int>(), told["gameNum"]!.GetValue<string>()));
        var toldHand = told["hands"]!.AsArray().Single()!;
        Assert.Equal((0, 10_000L, returned - 10_000), (toldHand["handId"]!.GetValue<int>(), toldHand["betAmount"]!.GetValue<long>(), toldHand["winAmount"]!.GetValue<long>()));
        Assert.Equal(HistoryWord(result), toldHand["status"]!.GetValue<string>());
        Assert.Equal(Hand(finished["cr"]!.GetValue<string>(), 0)[3].Split(','), toldHand["cards"]!.AsArray().Select(card => card!.GetValue<string>()));
        Assert.Empty(toldHand["sideBetInfos"]!.AsArray());
        Assert.InRange(told["dealer"]!["cards"]!.AsArray().Count, 2, 5);

        // The day's top winners (PTW:81-126): the player, when the round paid it more than it staked.
        var winners = (await GetAsync(http, "/cc30/action/3966/getTopWinnersInfo?size=100", token))["data"]!["winners"]!.AsArray();
        (int Rank, string Name, long Won)[] top = returned > 10_000 ? [(1, "xidachshow1", returned - 10_000)] : [];
        Assert.Equal(
            top,
            winners.Select(w => (w!["rank"]!.GetValue<int>(), w["displayName"]!.GetValue<string>(), w["winAmount"]!.GetValue<long>())));
    }

    /// <summary>
    /// Two players at one public table (the lobby's second, 1,000 a bet): both stake, one crosses the other's pair; both stand; the round is
    /// paid — and 🔴 no frame of the one shows a code of the other's cards before the dealer turns them over.
    /// </summary>
    [Fact]
    public async Task Two_players_play_a_public_round_one_crossing_the_other_and_see_nothing_of_each_others_cards_before_their_turn_over()
    {
        await using var host = await HostAsync();
        var an = await host.SignUpAsync("xidach02", "xidachshow2");
        var binh = await host.SignUpAsync("xidach03", "xidachshow3");
        var binhId = binh.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var first = await host.ConnectAsync(an.Tokens.AccessToken);
        await using var second = await host.ConnectAsync(binh.Tokens.AccessToken);

        await first.RequestAsync("client-join-game-request", Request(an.Tokens.AccessToken, "j-1", new JsonObject { ["env"] = 1, ["lang"] = "vi" }));
        var lobby = await first.NextAsync(m => m.Event == "client-join-game-result", Ct);
        var tableId = lobby.Data["3966"]!["tl"]!.GetValue<string>().Split(',')[1].Split(':')[0];
        foreach (var (client, player) in new[] { (first, an), (second, binh) })
        {
            await client.RequestAsync("client-join-table-with-id-request", Request(player.Tokens.AccessToken, "t-" + player.PlayerId, new JsonObject { ["tableId"] = tableId, ["lang"] = "vi" }));
            var jtr = await client.NextAsync(m => m.Event is "jtr" or "ep", Ct);
            Assert.Equal("jtr", jtr.Event);
            Assert.Equal(0, jtr.Data[tableId]!["pt"]!.GetValue<int>());
        }

        // The table's chat: a line under its writer's id, on the table's channel, to the others there (PUB:869-891).
        var anId = an.PlayerId.ToString(CultureInfo.InvariantCulture);
        await second.OpenChannelAsync("/p-" + tableId);
        await first.RequestAsync("chat-message", new JsonObject
        {
            ["serviceId"] = "chat-service",
            ["chatServiceId"] = "3966",
            ["groupId"] = tableId,
            ["token"] = an.Tokens.AccessToken,
            ["commandId"] = "m-1",
            ["content"] = anId + ":::Bài này rút tới nái luôn!",
        });
        var said = await second.NextAsync(m => m.Event == "chat-message", Ct);
        Assert.Equal(anId + ":::Bài này rút tới nái luôn!", said.Data["content"]!.GetValue<string>());
        Assert.Equal(tableId, said.Data["groupId"]!.GetValue<string>());

        var anFrames = new List<JsonObject>();
        var betting = await NextStateAsync(first, anFrames, phase: 4);
        var gn = betting["gn"]!.GetValue<string>();
        await second.RequestAsync("client-betting-request", Request(binh.Tokens.AccessToken, "b-2", new JsonObject { ["betAmount"] = 8_000, ["channelId"] = tableId, ["tableId"] = tableId, ["gn"] = gn }));
        Assert.Equal("b-2", (await second.NextAsync(m => m.Event == "state-updated" && m.Data["cId"] is not null, Ct)).Data["cId"]!.GetValue<string>());
        await first.RequestAsync("client-betting-request", Request(an.Tokens.AccessToken, "b-1", new JsonObject { ["betAmount"] = 5_000, ["channelId"] = tableId, ["tableId"] = tableId, ["gn"] = gn }));
        await first.NextAsync(m => m.Event == "state-updated" && m.Data["cId"]?.GetValue<string>() == "b-1", Ct);
        await first.RequestAsync("client-sidebetting-request", Request(an.Tokens.AccessToken, "x-1", new JsonObject
        {
            ["bettingDetails"] = new JsonArray(new JsonObject { ["type"] = 2, ["betAmount"] = 1_000, ["externalId"] = binhId }),
            ["channelId"] = tableId,
            ["tableId"] = tableId,
            ["gn"] = gn,
        }));
        var crossed = await first.NextAsync(m => (m.Event == "state-updated" && m.Data["cId"]?.GetValue<string>() == "x-1") || m.Event == "ep", Ct);
        Assert.Equal("state-updated", crossed.Event);
        Assert.Equal(binhId + ":2|1000", crossed.Data["ob"]!.GetValue<string>());
        Assert.Equal(Grant - 6_000, await host.BalanceAsync(an.PlayerId));
        Assert.Equal(Grant - 8_000, await host.BalanceAsync(binh.PlayerId));

        // Phase 7: each stands; the round runs to its end.
        await NextStateAsync(first, anFrames, phase: 7);

        // A draw sent for another round — its gn not this one's — draws nothing here (GS:689-699 sends it; review 2026-11-06, L2).
        await first.RequestAsync("client-draw-card-request", Request(an.Tokens.AccessToken, "d-old", new JsonObject { ["gn"] = "#0", ["channelId"] = tableId, ["tableId"] = tableId }));
        await first.NextAsync(m => m.Event == "state-updated" && m.Data["cId"]?.GetValue<string>() == "d-old", Ct);
        Assert.Equal(2, await host.Db.ScalarAsync<int>($"SELECT cardinality(cards) FROM game.xidach_hand WHERE player_id = {an.PlayerId}"));
        await first.RequestAsync("client-stop-draw-card-request", Request(an.Tokens.AccessToken, "s-1", new JsonObject { ["channelId"] = tableId, ["tableId"] = tableId }));
        await second.RequestAsync("client-stop-draw-card-request", Request(binh.Tokens.AccessToken, "s-2", new JsonObject { ["channelId"] = tableId, ["tableId"] = tableId }));
        var finished = await NextStateAsync(first, anFrames, phase: 10);
        Assert.NotNull(finished["or"]);

        foreach (var player in new[] { an, binh })
        {
            var back = await host.Db.ScalarAsync<long>($"SELECT returned - extra_paid FROM game.xidach_round_player WHERE player_id = {player.PlayerId}");
            var staked = await host.Db.ScalarAsync<long>($"SELECT stake FROM game.xidach_round_player WHERE player_id = {player.PlayerId}");
            Assert.Equal(Grant - staked + back, await host.BalanceAsync(player.PlayerId));
        }

        // 🔴 The other's line: its count, never its codes, until it is turned over (isShowCards, field 11).
        // A frame An was sent before Bình sat down has no line of Bình's: only the frames that have one are looked at.
        var hidden = anFrames.SelectMany(frame => frame["ps"]!.GetValue<string>().Split(',').Select(line => line.Split(':')).Where(line => line[0] == binhId))
            .Where(line => line[11] == "0")
            .ToList();
        Assert.NotEmpty(hidden);
        Assert.All(hidden, line => Assert.Equal(string.Empty, line[10]));

        // The history popup through its real path (PH:122-265): a public round, An's hand and its main bet, its cross on Bình with Bình's cards; what the
        // gates won adds up to what the round moved on An's wallet.
        using var http = host.CreateClient();
        var told = (await GetAsync(http, "/cc30/history/getUserHistory?gameId=ktrng_3966&size=1&curPage=1&type=1", an.Tokens.AccessToken))["data"]!["resultList"]!.AsArray().Single()!;
        Assert.Equal((1, gn), (told["tableType"]!.GetValue<int>(), told["gameNum"]!.GetValue<string>()));
        var result = told["result"]!.AsArray().Single()!;
        Assert.Equal(0, result["player"]!["handId"]!.GetValue<int>());
        var main = result["betInfos"]!.AsArray().Single()!;
        Assert.Equal((0, 5_000L), (main["gateType"]!.GetValue<int>(), main["betAmount"]!.GetValue<long>()));
        var cross = result["crossBetInfos"]!.AsArray().Single()!;
        Assert.Equal(("xidachshow3", 1_000L), (cross["displayName"]!.GetValue<string>(), cross["betAmount"]!.GetValue<long>()));
        var binhCards = await host.Db.ScalarAsync<string>($"SELECT array_to_string(cards, ',') FROM game.xidach_hand WHERE player_id = {binh.PlayerId}");
        Assert.Equal(binhCards.Split(',').Length, result["crossPlayers"]!.AsArray().Single()!["cards"]!.AsArray().Count);
        var anNet = await host.Db.ScalarAsync<long>($"SELECT returned - extra_paid - stake FROM game.xidach_round_player WHERE player_id = {an.PlayerId}");
        Assert.Equal(anNet, main["winAmount"]!.GetValue<long>() + cross["winAmount"]!.GetValue<long>());
        Assert.Contains(result["status"]!.GetValue<string>(), (string[])["WINx2", "WIN", "TIE", "LOSE", "LOSEx2"]);

        // The day's top winners (PTW:81-126): whoever the round paid more than it staked, best first.
        var nets = new List<(string Name, long Net)>();
        foreach (var (player, name) in new[] { (an, "xidachshow2"), (binh, "xidachshow3") })
        {
            nets.Add((name, await host.Db.ScalarAsync<long>($"SELECT returned - extra_paid - stake FROM game.xidach_round_player WHERE player_id = {player.PlayerId}")));
        }

        var winners = (await GetAsync(http, "/cc30/action/3966/getTopWinnersInfo?size=10", an.Tokens.AccessToken))["data"]!["winners"]!.AsArray();
        Assert.Equal(
            nets.Where(n => n.Net > 0).OrderByDescending(n => n.Net).Select((n, i) => (i + 1, n.Name, n.Net)),
            winners.Select(w => (w!["rank"]!.GetValue<int>(), w["displayName"]!.GetValue<string>(), w["winAmount"]!.GetValue<long>())));
    }

    private const string XiDachWire_MayNextGame = "png";

    /// <summary>A frame's result (MAP_CARD_RESULT, CFG:234-240) in the history's words (CARD_RESULT, CFG:227-233).</summary>
    private static string HistoryWord(string result) => result switch
    {
        "2" => "WINx2",
        "1" => "WIN",
        "0" => "TIE",
        "-1" => "LOSE",
        _ => "LOSEx2",
    };

    /// <summary>A REST call as the popups make it: GET, the raw token in Authorization (SR:85-110).</summary>
    private static async Task<JsonNode> GetAsync(HttpClient http, string path, string token)
    {
        using var ask = new HttpRequestMessage(HttpMethod.Get, path);
        ask.Headers.TryAddWithoutValidation("Authorization", token);
        using var answer = await http.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!;
    }

    private static JsonObject Request(string token, string commandId, JsonObject? data = null)
    {
        var request = data ?? new JsonObject();
        request["serviceId"] = "3966";
        request["token"] = token;
        request["commandId"] = commandId;
        return request;
    }

    /// <summary>The next private state at <paramref name="phase"/> or later, every state seen on the way kept.</summary>
    private static async Task<JsonObject> NextStateAsync(Cc30Client client, List<JsonObject> frames, int phase)
    {
        while (true)
        {
            var message = await client.NextAsync(m => m.Event is "state-updated" or "pbt" or "psb" or "cb" or "pdc" or "png" && m.Payload is JsonObject o && o["cs"] is not null, Ct);
            frames.Add(message.Data);
            if (Phase(message.Data) >= phase)
            {
                return message.Data;
            }
        }
    }

    private static int Phase(JsonObject data) => int.Parse(data["cs"]!.GetValue<string>().Split(':')[0], CultureInfo.InvariantCulture);

    /// <summary>A solo hand's fields from <c>cr</c> (PRV:436-465): stake, isStand, numOfCards, cards, isShowCards, score, strength, result, won.</summary>
    private static string[] Hand(string cr, int handNo) =>
        cr.Split(';').Select(entry => entry.Split('|')).Single(entry => entry[0] == handNo.ToString(CultureInfo.InvariantCulture))[1].Split(':');

    private async Task<XiDachHost> HostAsync()
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", Ct));
        return new XiDachHost(db);
    }

    /// <summary>The real game host on an in-memory server and a fresh database.</summary>
    private sealed class XiDachHost : WebApplicationFactory<Program>
    {
        public XiDachHost(TestDatabase db)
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-xidach", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public Task<long> BalanceAsync(long playerId) => Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = {playerId}");

        public async Task<Cc30Client> ConnectAsync(string token)
        {
            var client = Server.CreateWebSocketClient();
            var query = $"?token={Uri.EscapeDataString(token)}&sv=v5&env=portal&games=all&ssid={Uri.EscapeDataString(token)}&EIO=3&transport=websocket&t=x";
            var socket = await client.ConnectAsync(new Uri(Server.BaseAddress, Cc30Hosting.SocketPath + query), Ct);
            var cc30 = new Cc30Client(socket);
            await cc30.OpenAsync();
            return cc30;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
