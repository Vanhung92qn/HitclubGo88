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

namespace Platform.GameHost.Tests.Poker;

/// <summary>
/// Poker AOF end to end — the real game host on the one cc30 socket path, a real database, the socket spoken as the client speaks it
/// (docs/HOP-DONG-POKER-AOF.md §4–8): the lobby's groups, two players at one table of two by its group, the phases told as events named
/// after them, both all in, the showdown, the settlement against the ledger, the finish — and 🔴 no frame before phase 5 carrying a code
/// of the other's hole.
/// </summary>
public sealed class PokerAofGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private const short GameId = 426;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_players_sit_by_the_group_go_all_in_and_see_each_others_hole_only_from_the_showdown()
    {
        await using var host = await HostAsync();
        var an = await host.SignUpAsync("aof00001", "aofshow1");
        var binh = await host.SignUpAsync("aof00002", "aofshow2");
        await using var first = await host.ConnectAsync(an.Tokens.AccessToken);
        await using var second = await host.ConnectAsync(binh.Tokens.AccessToken);
        var seen = new Dictionary<long, List<Cc30Message>> { [an.PlayerId] = [], [binh.PlayerId] = [] };

        // The lobby: the sixteen groups (LobbyWriter7985 _parseGroupData), the player as the table knows it.
        await first.RequestAsync("client-join-game-request", Request(an.Tokens.AccessToken, "j-1", new JsonObject { ["env"] = 1, ["lang"] = "vi" }));
        var lobby = await first.NextAsync(m => m.Event == "jg", Ct);
        var groups = lobby.Data["7985"]!["tg"]!.GetValue<string>().Split(',');
        Assert.Equal(16, groups.Length);
        Assert.Contains("21:2:250:500:4000:0:0", groups);
        Assert.Equal(Eid(an), lobby.Data["extendData"]!["mdu"]!["eui"]!.GetValue<string>());

        // Both by the group of two at level 1: one table, a place each, bought in with 4,000 (jt names the command by cId).
        string? tableId = null;
        foreach (var (client, player) in new[] { (first, an), (second, binh) })
        {
            await client.RequestAsync("client-join-table-request", Request(player.Tokens.AccessToken, "t-" + player.PlayerId, new JsonObject { ["roomId"] = null, ["tableGroupId"] = "21" }));
            var jt = await client.NextAsync(m => m.Event is "jt" or "ep", Ct);
            Assert.Equal("jt", jt.Event);
            Assert.Equal("t-" + player.PlayerId, jt.Data["cId"]!.GetValue<string>());
            tableId ??= jt.Data["groupId"]!.GetValue<string>();
            Assert.Equal(tableId, jt.Data["groupId"]!.GetValue<string>());
            Assert.Equal(2, jt.Data[tableId]!["ts"]!.GetValue<int>());
            Assert.Equal("250:500", jt.Data[tableId]!["ti"]!.GetValue<string>());
            Assert.True(int.Parse(jt.Data[Eid(player)]!["pi"]!.GetValue<string>().Split(':')[5], CultureInfo.InvariantCulture) > 0);
            Assert.Equal(Grant - 4_000, await host.BalanceAsync(player.PlayerId));
        }

        // The driver deals: phase 1 (the blinds), 3 (the holes), 4 (the turns).
        var dealt = await UntilAsync(first, seen[an.PlayerId], m => m.Event == "pse");
        await UntilAsync(second, seen[binh.PlayerId], m => m.Event == "pse");
        Assert.Contains(seen[an.PlayerId], m => m.Event == "ise");
        var deal = seen[an.PlayerId].Single(m => m.Event == "dpse").Data;
        var mine = deal["mhc"]!.GetValue<string>().Split(':');
        Assert.Equal(Eid(an), mine[0]);
        Assert.All(mine[1].Split('|'), card => Assert.InRange(int.Parse(card, CultureInfo.InvariantCulture), 0, 51));
        Assert.Equal($"{Eid(binh)}:-1|-1:0", deal["ohc"]!.GetValue<string>());

        // Both all in, the seat to act first; each answer is pai naming its command.
        var turn = dealt.Data["cp"]!.GetValue<string>().Split(':')[0];
        var (opener, openerClient, other, otherClient) = turn == Eid(an) ? (an, first, binh, second) : (binh, second, an, first);
        await openerClient.RequestAsync("player-allin", Request(opener.Tokens.AccessToken, "a-1", new JsonObject { ["type"] = 5 }));
        var pai = await UntilAsync(openerClient, seen[opener.PlayerId], m => m.Event is "pai" or "ep");
        Assert.Equal(("pai", "a-1"), (pai.Event, pai.Data["cId"]!.GetValue<string>()));
        await UntilAsync(otherClient, seen[other.PlayerId], m => m.Event == "ptu" && m.Data["cp"]?.GetValue<string>().StartsWith(Eid(other) + ":", StringComparison.Ordinal) == true);
        await otherClient.RequestAsync("player-allin", Request(other.Tokens.AccessToken, "a-2", new JsonObject { ["type"] = 5 }));
        Assert.Equal("pai", (await UntilAsync(otherClient, seen[other.PlayerId], m => m.Event is "pai" or "ep")).Event);

        // The showdown: each sees the other's hole now, and the board after it; the hand is settled in the ledger.
        var showdown = await UntilAsync(first, seen[an.PlayerId], m => m.Event == "sse");
        var theirs = showdown.Data["ohc"]!.GetValue<string>().Split(':');
        Assert.Equal(Eid(binh), theirs[0]);
        Assert.All(theirs[1].Split('|'), card => Assert.InRange(int.Parse(card, CultureInfo.InvariantCulture), 0, 51));
        var board = await UntilAsync(first, seen[an.PlayerId], m => m.Event == "sre");
        Assert.Equal(5, board.Data["cc"]!.GetValue<string>().Split(':').Length);

        var rake = await SettledRakeAsync(host);
        Assert.Equal(8_000 - rake, await host.StackAsync(an.PlayerId) + await host.StackAsync(binh.PlayerId));
        Assert.InRange(rake, 0, 80);

        // 🔴 Before the showdown, no frame of either carried a code of the other's hole: its cards only ever as two backs.
        foreach (var (player, rival) in new[] { (an, binh), (binh, an) })
        {
            var early = seen[player.PlayerId].TakeWhile(m => m.Event != "sse").Where(m => m.Payload is JsonObject o && o["ohc"] is not null).ToList();
            Assert.NotEmpty(early);
            Assert.All(early, m => Assert.Equal($"{Eid(rival)}:-1|-1:0", m.Data["ohc"]!.GetValue<string>()));
            Assert.DoesNotContain(seen[player.PlayerId].TakeWhile(m => m.Event != "sse"), m => m.Payload is JsonObject o && o["cc"] is not null);
        }

        // The finish tells each its stack after the hand: what the ledger holds.
        var finish = await UntilAsync(first, seen[an.PlayerId], m => m.Event == "fsr");
        var won = finish.Data["mwa"]!.GetValue<string>().Split(':');
        Assert.Equal(await host.StackAsync(an.PlayerId), long.Parse(won[1], CultureInfo.InvariantCulture) + long.Parse(won[2], CultureInfo.InvariantCulture));

        // The table's history button (PopupGameHistory7985.ts:255-273): the hand, both holes turned at the showdown, the board.
        using var http = host.CreateClient();
        using var ask = new HttpRequestMessage(HttpMethod.Get, $"/cc30/history/getPokerHandSummary?gameId=7985&tableId={tableId}&size=1&curPage=1");
        ask.Headers.TryAddWithoutValidation("Authorization", an.Tokens.AccessToken);
        using var answer = await http.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var page = JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!["data"]!;
        Assert.Equal((1, 1), (page["curPage"]!.GetValue<int>(), page["totalPage"]!.GetValue<int>()));
        var told = page["resultList"]!.AsArray().Single()!;
        Assert.Equal("250/500", told["blind"]!.GetValue<string>());
        Assert.Equal(5, told["communityCards"]!.AsArray().Count);
        Assert.All(told["detailLogs"]!.AsArray(), log => Assert.Equal(2, log!["handCards"]!.AsArray().Count));
        Assert.Equal(1, told["detailLogs"]!.AsArray().Count(log => log!["isCu"]!.GetValue<int>() == 1));
    }

    private static string Eid(SignedIn player) => player.PlayerId.ToString(CultureInfo.InvariantCulture);

    /// <summary>Every private message read until one matches, each kept.</summary>
    private static async Task<Cc30Message> UntilAsync(Cc30Client client, List<Cc30Message> seen, Func<Cc30Message, bool> match)
    {
        while (true)
        {
            var message = await client.NextAsync(m => m.Channel == "private", Ct);
            seen.Add(message);
            if (match(message))
            {
                return message;
            }
        }
    }

    // The table's one hand settled: its rake, once the driver paid it.
    private static async Task<long> SettledRakeAsync(PokerAofHost host)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.poker_hand WHERE status = 3") == 1)
            {
                return await host.Db.ScalarAsync<long>("SELECT rake FROM game.poker_hand WHERE status = 3");
            }

            await Task.Delay(100, Ct);
        }

        throw new InvalidOperationException("The hand was not settled.");
    }

    private static JsonObject Request(string token, string commandId, JsonObject? data = null)
    {
        var request = data ?? new JsonObject();
        request["serviceId"] = "7985";
        request["token"] = token;
        request["commandId"] = commandId;
        return request;
    }

    private async Task<PokerAofHost> HostAsync()
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", Ct));
        return new PokerAofHost(db);
    }

    /// <summary>The real game host on an in-memory server and a fresh database.</summary>
    private sealed class PokerAofHost : WebApplicationFactory<Program>
    {
        public PokerAofHost(TestDatabase db)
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-aof", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public Task<long> BalanceAsync(long playerId) => Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = {playerId}");

        public Task<long> StackAsync(long playerId) => Db.ScalarAsync<long>($"SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = 69 AND owner_id = {playerId}), 0)");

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
