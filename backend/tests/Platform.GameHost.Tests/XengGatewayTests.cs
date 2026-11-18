using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Games.Xeng;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Xeng;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Xeng;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xèng end to end — the real game host pipeline beside Sicbo, Baccarat and Roulette on the one cc30 socket path, a real database, the socket spoken as
/// the client speaks it (docs/HOP-DONG-XENG.md §3–8): rounds on a short schedule, a join, bets under the client's command ids, the table's frames in
/// their units, 🔴 the result held back until phase 3, the payouts after the settlement, the ledger after; the admin's result laid at the close; the
/// catch-up in each phase; a refund; the REST calls.
/// </summary>
public sealed class XengGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private const short GameId = 404;

    /// <summary>A round of 10.5 s: the approved phases, shortened, betting kept long enough for a slow host to bet in it.</summary>
    private static readonly RoundSchedule Short = new(
        start: TimeSpan.FromSeconds(1),
        betting: TimeSpan.FromSeconds(6),
        locked: TimeSpan.FromMilliseconds(500),
        show: TimeSpan.FromSeconds(1),
        perPick: TimeSpan.FromMilliseconds(500),
        finish: TimeSpan.FromSeconds(2),
        jackpotFinish: TimeSpan.FromSeconds(3));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The whole way: the join's table, bets as totals under two command ids, the result first in phase 3, the payouts in phase 4 against the ledger.</summary>
    [Fact]
    public async Task A_player_joins_bets_and_is_paid_as_the_frames_tell_and_no_result_comes_before_phase_3()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("xeng001", "xengshow1");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);

        var nlr = await JoinAsync(client, token);
        Assert.Equal(XengRoom.TableId, nlr["userInfo"]!["tableId"]!.GetValue<string>());
        Assert.Equal("presence-3985", nlr["gc"]!.GetValue<string>());
        var row = nlr[player.PlayerId.ToString(CultureInfo.InvariantCulture)]!;
        Assert.Equal(Grant, row["mn"]!.GetValue<long>());
        Assert.Null(row["idx"]);
        var table = nlr[XengRoom.TableId]!;
        Assert.Equal("1000,5000,10000,50000,100000,500000,1000000,2000000,5000000,10000000,50000000", table["rob"]!.GetValue<string>());
        Assert.Equal("1:10", table["j"]!.GetValue<string>());
        Assert.StartsWith("1:3,2:8,3:9,", table["s"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.StartsWith("1:200000000,2:200000000,3:50000000,", table["mxa"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.StartsWith("1|1:2,2|1:2,3|1:15,", table["gr"]!.GetValue<string>(), StringComparison.Ordinal);

        await client.OpenChannelAsync(XengRoom.TableNamespace);
        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        var gn = betting.Data["gn"]!.GetValue<string>();
        Assert.Matches("^#[0-9]{6,}$", gn);

        // Bell and Tài at once, the gates as strings as the client writes them; the same totals again under a new command id (as after a reconnection):
        // each command answered by its own cbr, the money taken once.
        var stakes = Stakes(("7", 2_000), ("1", 1_000));
        await client.RequestAsync("client-betting-request", Bet(token, gn, stakes, Command(1)));
        await client.RequestAsync("client-betting-request", Bet(token, gn, stakes, Command(2)));
        var answered = new List<string>();
        while (answered.Count < 2)
        {
            var cbr = await client.NextAsync(m => m.Event == "cbr", Ct);
            answered.Add(cbr.Data["cId"]!.GetValue<string>());
            Assert.Equal("1:10,7:20", cbr.Data["pbd"]!.GetValue<string>());
            Assert.Equal(3_000, cbr.Data["ttb"]!.GetValue<long>());
            Assert.Equal(Grant - 3_000, cbr.Data["mn"]!.GetValue<long>());
            Assert.Equal(gn, cbr.Data["gn"]!.GetValue<string>());
        }

        Assert.Equal([Command(1), Command(2)], answered.Order());
        Assert.Equal(Grant - 3_000, await BalanceAsync(host, player.PlayerId));
        await WaitForAsync(client, tbd => tbd.Contains("7:20", StringComparison.Ordinal));

        // 🔴 Nothing of the result while the light is still: phase 2 has no r, no p, no gwr.
        var locked = await client.NextAsync(m => m.Event == "pfe" || (m.Event == "tsu" && Phase(m.Data) >= 2), Ct);
        Assert.Equal(("tsu", 2), (locked.Event, Phase(locked.Data)));
        Assert.Null(locked.Data["r"]);
        Assert.Null(locked.Data["p"]);
        Assert.Null(locked.Data["gwr"]);

        // Phase 3: the result and where the light stands, and nothing of the payouts yet.
        var lit = await client.NextAsync(m => m.Event == "pfe" || (m.Event == "tsu" && Phase(m.Data) >= 3), Ct);
        Assert.Equal(("tsu", 3), (lit.Event, Phase(lit.Data)));
        var (score, cells) = Parse(lit.Data["r"]!.GetValue<string>());
        var result = RoundResult.Of(score, cells);
        Assert.InRange(lit.Data["p"]!.GetValue<int>(), 1, 24);
        Assert.Null(lit.Data["gwr"]);

        // Phase 4: the table with the winning gates and the strip with the round in it, then the player's payouts — the settlement committed.
        var finished = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 4, Ct);
        Assert.Equal(string.Join(',', RoundRules.WinningGates(result)), finished.Data["gwr"]!.GetValue<string>());
        Assert.StartsWith(
            string.Create(CultureInfo.InvariantCulture, $"{(int)result.Side}:{(int)Ring.KindAt(result.Stop)}"),
            finished.Data["rh"]!.GetValue<string>(),
            StringComparison.Ordinal);
        var pfe = await client.NextAsync(m => m.Event == "pfe", Ct);
        Assert.Equal(gn, pfe.Data["gn"]!.GetValue<string>());
        var outcome = RoundRules.Settle([new PlacedBet(1, player.PlayerId, 7, 2_000), new PlacedBet(2, player.PlayerId, 1, 1_000)], result);
        Assert.Equal(outcome.TotalReturned, pfe.Data["wam"]!.GetValue<long>());
        Assert.Equal(0, pfe.Data["tam"]!.GetValue<long>());
        Assert.Equal(Grant - 3_000 + outcome.TotalReturned, await BalanceAsync(host, player.PlayerId));

        // The next round from nothing, its gates rebuilt from mxa.
        var start = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 0 && m.Data["gn"]!.GetValue<string>() != gn, Ct);
        Assert.Equal(string.Empty, start.Data["tbd"]!.GetValue<string>());
        Assert.NotNull(start.Data["mxa"]);
        Assert.Null(start.Data["r"]);
    }

    /// <summary>The admin's result (sign-up closed, the lab), laid at the close: LUCKY's two BARs on a 5 — the light shows them, and the money follows them.</summary>
    [Fact]
    public async Task A_set_result_is_the_light_the_table_is_shown_and_paid_by()
    {
        await using var host = await HostAsync(signUpClosed: true);
        var player = await host.SignUpAsync("xeng002", "xengshow2");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(XengRoom.TableNamespace);

        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        await host.Db.ScalarAsync<long>(
            $"INSERT INTO game.xeng_result_override (game_id, score, stop_symbol, lucky_symbols, created_by) VALUES ({GameId}, 5, 19, '{{11,13}}', 'admin:tester') RETURNING id");
        await client.RequestAsync("client-betting-request", Bet(token, betting.Data["gn"]!.GetValue<string>(), Stakes(("8", 1_000), ("2", 1_000)), Command(1)));
        await client.NextAsync(m => m.Event == "cbr", Ct);

        var lit = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 3, Ct);
        Assert.Equal("5|20:11,6,4", lit.Data["r"]!.GetValue<string>());
        var pfe = await client.NextAsync(m => m.Event == "pfe", Ct);
        // BAR 1,000 × (100 + 25) and Xỉu 1,000 × 2.
        Assert.Equal(127_000, pfe.Data["wam"]!.GetValue<long>());
        Assert.Equal("2:10,8:1240", string.Join(',', pfe.Data["brs"]!.GetValue<string>().Split(',').Select(box => string.Join(':', box.Split(':').Take(2)))));
        Assert.Equal(Grant - 2_000 + 127_000, await BalanceAsync(host, player.PlayerId));
    }

    /// <summary>The catch-up tells the result only from phase 3 on, and in phase 4 replays the payouts the client missed (GameWriter3985.ts:267-270).</summary>
    [Fact]
    public async Task The_catch_up_tells_the_result_only_from_phase_3_and_replays_the_payouts_in_phase_4()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("xeng003", "xengshow3");
        var token = player.Tokens.AccessToken;
        var id = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(XengRoom.TableNamespace);

        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        var gn = betting.Data["gn"]!.GetValue<string>();
        await client.RequestAsync("client-betting-request", Bet(token, gn, Stakes(("9", 2_000), ("2", 1_000)), Command(1)));
        await client.NextAsync(m => m.Event == "cbr", Ct);

        var duringBets = await CatchUpAsync(client, token, "g-1");
        Assert.Equal(1, Phase(duringBets[XengRoom.TableId]!.AsObject()));
        Assert.Null(duringBets[XengRoom.TableId]!["r"]);
        Assert.Equal("2:10,9:20", duringBets[id]!["pbd"]!.GetValue<string>());
        Assert.Equal(3_000, duringBets[id]!["ttb"]!.GetValue<long>());
        Assert.Null(duringBets[id]!["idx"]);

        await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 2, Ct);
        var locked = await CatchUpAsync(client, token, "g-2");
        Assert.Equal(2, Phase(locked[XengRoom.TableId]!.AsObject()));
        Assert.Null(locked[XengRoom.TableId]!["r"]);
        Assert.Null(locked[XengRoom.TableId]!["p"]);

        var lit = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 3, Ct);
        var showing = await CatchUpAsync(client, token, "g-3");
        Assert.Equal(3, Phase(showing[XengRoom.TableId]!.AsObject()));
        Assert.Equal(lit.Data["r"]!.GetValue<string>(), showing[XengRoom.TableId]!["r"]!.GetValue<string>());
        Assert.Equal(lit.Data["p"]!.GetValue<int>(), showing[XengRoom.TableId]!["p"]!.GetValue<int>());
        Assert.Null(showing[id]!["brs"]);

        var pfe = await client.NextAsync(m => m.Event == "pfe", Ct);
        var finish = await CatchUpAsync(client, token, "g-4");
        Assert.Equal(4, Phase(finish[XengRoom.TableId]!.AsObject()));
        Assert.Equal(lit.Data["r"]!.GetValue<string>(), finish[XengRoom.TableId]!["r"]!.GetValue<string>());
        Assert.Equal(pfe.Data["gwr"]!.GetValue<string>(), finish[XengRoom.TableId]!["gwr"]!.GetValue<string>());
        Assert.Equal(4, Phase(finish[id]!.AsObject()));
        Assert.Equal(pfe.Data["wam"]!.GetValue<long>(), finish[id]!["wam"]!.GetValue<long>());
        Assert.Equal(pfe.Data["brs"]!.GetValue<string>(), finish[id]!["brs"]!.GetValue<string>());
        Assert.Equal(pfe.Data["prd"]!.GetValue<string>(), finish[id]!["prd"]!.GetValue<string>());
    }

    /// <summary>A refunded round has no result: it stays locked until the next one clears it, never lights the ring, never pays (docs/HOP-DONG-XENG.md §5.6). The money comes home.</summary>
    [Fact]
    public async Task A_refunded_round_is_held_locked_and_never_shows_phase_3()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("xeng004", "xengshow4");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(XengRoom.TableNamespace);
        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        var gn = betting.Data["gn"]!.GetValue<string>();
        await client.RequestAsync("client-betting-request", Bet(token, gn, Stakes(("1", 5_000)), Command(1)));
        await client.NextAsync(m => m.Event == "cbr", Ct);

        // What the driver does when nobody took the lease at a drain: frozen, then voided.
        var driver = host.Services.GetRequiredService<XengDriver>();
        var store = host.Services.GetRequiredService<IXengRoundStore>();
        var round = await store.ReadLatestRoundAsync(Ct);
        Assert.True(await store.FreezeForVoidAsync(driver.Lease!, round!.Id, Ct));

        var heard = await client.NextAsync(m => m.Event == "pfe" || (m.Event == "tsu" && m.Data["gn"]!.GetValue<string>() == gn && Phase(m.Data) != 1), Ct);
        Assert.Equal(("tsu", 2), (heard.Event, Phase(heard.Data)));
        Assert.Null(heard.Data["r"]);

        // The next round comes, and no frame told this one's light or payouts before it.
        var next = await client.NextAsync(
            m => m.Event == "pfe" || (m.Event == "tsu" && (m.Data["gn"]!.GetValue<string>() != gn || Phase(m.Data) >= 3)),
            Ct);
        Assert.Equal("tsu", next.Event);
        Assert.NotEqual(gn, next.Data["gn"]!.GetValue<string>());
        Assert.Equal(Grant, await BalanceAsync(host, player.PlayerId));
    }

    /// <summary>
    /// What the client never sends is refused with the code that makes it take its chips back (0031, BTGameState.ts:857-880), naming the command: an id not of the
    /// client's shape, another round's number, a gate it does not have, a total over the gate's limit. A copy of a command placed this round is left to the first
    /// one's answer: one cbr.
    /// </summary>
    [Fact]
    public async Task What_the_client_never_sends_is_refused_with_0031_and_a_copy_is_answered_once()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("xeng005", "xengshow5");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(XengRoom.TableNamespace);
        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        var gn = betting.Data["gn"]!.GetValue<string>();

        foreach (var (request, commandId) in new[]
                 {
                     (Bet(token, gn, Stakes(("1", 1_000)), "c:1"), "c:1"),
                     (Bet(token, "#999999", Stakes(("1", 1_000)), Command(10)), Command(10)),
                     (Bet(token, gn, Stakes(("11", 1_000)), Command(11)), Command(11)),
                     (Bet(token, gn, Stakes(("3", 50_001_000)), Command(12)), Command(12)),
                 })
        {
            await client.RequestAsync("client-betting-request", request);
            var answer = await client.NextAsync(m => m.Event is "ep" or "cbr", Ct);
            Assert.Equal(("ep", "0031", commandId), (answer.Event, answer.Payload[0]!["code"]!.GetValue<string>(), answer.Payload[0]!["commandId"]!.GetValue<string>()));
        }

        await client.RequestAsync("client-betting-request", Bet(token, gn, Stakes(("5", 1_000)), Command(20)));
        await client.RequestAsync("client-betting-request", Bet(token, gn, Stakes(("5", 1_000)), Command(20)));
        await client.RequestAsync("client-betting-request", Bet(token, gn, Stakes(("6", 1_000)), Command(21)));
        Assert.Equal(Command(20), (await client.NextAsync(m => m.Event is "ep" or "cbr", Ct)).Data["cId"]!.GetValue<string>());
        // The copy of 20 was answered nothing: the next answer is 21's.
        Assert.Equal(Command(21), (await client.NextAsync(m => m.Event is "ep" or "cbr", Ct)).Data["cId"]!.GetValue<string>());
        Assert.Equal(Grant - 2_000, await BalanceAsync(host, player.PlayerId));
    }

    /// <summary>The player's history asks with a token on the path every cc30 bundle shares, by gameId; the players list and the top winners.</summary>
    [Fact]
    public async Task The_history_the_list_and_the_top_answer_the_player()
    {
        await using var host = await HostAsync(signUpClosed: true);
        var player = await host.SignUpAsync("xeng006", "xengshow6");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(XengRoom.TableNamespace);

        using var http = host.CreateClient();
        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        await host.Db.ScalarAsync<long>(
            $"INSERT INTO game.xeng_result_override (game_id, score, stop_symbol, created_by) VALUES ({GameId}, 9, 11, 'admin:tester') RETURNING id");
        await client.RequestAsync("client-betting-request", Bet(token, betting.Data["gn"]!.GetValue<string>(), Stakes(("8", 2_000), ("2", 3_000)), Command(1)));
        await client.NextAsync(m => m.Event == "cbr", Ct);
        await client.NextAsync(m => m.Event == "pfe", Ct);

        using var historyAsk = new HttpRequestMessage(HttpMethod.Get, "/cc30/history/getUserHistory?gameId=ktrng_3985&size=1&curPage=1");
        historyAsk.Headers.TryAddWithoutValidation("Authorization", token);
        using var history = await http.SendAsync(historyAsk, Ct);
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        var page = JsonNode.Parse(await history.Content.ReadAsStringAsync(Ct))!["data"]!;
        var round = page["resultList"]![0]!;
        Assert.Equal(betting.Data["gn"]!.GetValue<string>(), round["gameNum"]!.GetValue<string>());
        // BAR x100 on a 9: BAR 2,000 × 100 back, Xỉu lost.
        Assert.Equal(195_000, round["gain"]!.GetValue<long>());
        Assert.Equal("""[{"code":2,"value":3000,"gain":-3000},{"code":8,"value":2000,"gain":198000}]""", round["items"]!.ToJsonString());
        Assert.Equal("""[{"commonSIds":[11],"scoreSId":22,"score":9}]""", round["result"]!.ToJsonString());
        Assert.Equal(1, page["totalPage"]!.GetValue<int>());

        using var listAsk = new HttpRequestMessage(HttpMethod.Post, XengRest.TablePlayersPath)
        {
            Content = new StringContent("""{"currPage":1,"pageSize":15}""", Encoding.UTF8, "application/json"),
        };
        listAsk.Headers.TryAddWithoutValidation("Authorization", token);
        using var list = await http.SendAsync(listAsk, Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var players = JsonNode.Parse(await list.Content.ReadAsStringAsync(Ct))!["data"]!;
        Assert.Equal(1, players["currPage"]!.GetValue<int>());
        Assert.StartsWith(player.PlayerId.ToString(CultureInfo.InvariantCulture) + ":xengshow6:", players["players"]!.GetValue<string>(), StringComparison.Ordinal);

        using var topAsk = new HttpRequestMessage(HttpMethod.Get, "/" + XengRest.TopWinnersPath.TrimStart('/') + "?size=100");
        topAsk.Headers.TryAddWithoutValidation("Authorization", token);
        using var top = await http.SendAsync(topAsk, Ct);
        Assert.Equal(HttpStatusCode.OK, top.StatusCode);
        var winner = JsonNode.Parse(await top.Content.ReadAsStringAsync(Ct))!["data"]!["winners"]![0]!;
        Assert.Equal("xengshow6", winner["displayName"]!.GetValue<string>());
        Assert.Equal(195_000, winner["winAmount"]!.GetValue<long>());
        Assert.Equal(1, winner["rank"]!.GetValue<int>());
    }

    /// <summary>A command id as the client makes it: 32 hex digits (game-network.ts:1983-1988).</summary>
    private static string Command(int number) => number.ToString("x32", CultureInfo.InvariantCulture);

    private static (int Score, int[] Cells) Parse(string r)
    {
        var parts = r.Split(':');
        return (int.Parse(parts[0].Split('|')[0], CultureInfo.InvariantCulture), [.. parts[1].Split(',').Select(cell => int.Parse(cell, CultureInfo.InvariantCulture))]);
    }

    private static Task<long> BalanceAsync(XengHost host, long playerId) =>
        host.Db.Ledger.ReadPlayerBalancesAsync([playerId], Ct).ContinueWith(read => Assert.Single(read.Result).Gold, Ct, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    private static int Phase(JsonObject data) => int.Parse(data["cs"]!.GetValue<string>().Split(':')[0], CultureInfo.InvariantCulture);

    /// <summary>The table's <c>tbr</c>s until one's <c>tbd</c> says what the test waits for.</summary>
    private static async Task WaitForAsync(Cc30Client client, Func<string, bool> tbd)
    {
        while (!tbd((await client.NextAsync(m => m.Event == "tbr", Ct)).Data["tbd"]!.GetValue<string>()))
        {
        }
    }

    private static async Task<JsonObject> CatchUpAsync(Cc30Client client, string token, string commandId)
    {
        await client.RequestAsync("glt", new JsonObject { ["serviceId"] = "3985", ["token"] = token, ["commandId"] = commandId });
        return (await client.NextAsync(m => m.Event == "mst", Ct)).Data;
    }

    private static JsonArray Stakes(params (string Gate, long Amount)[] stakes)
    {
        var details = new JsonArray();
        foreach (var (gate, amount) in stakes)
        {
            details.Add(new JsonObject { ["type"] = gate, ["betAmount"] = amount });
        }

        return details;
    }

    /// <summary>The client's request as GameState3985.ts:291-314 writes it: no idx, no remains.</summary>
    private static JsonObject Bet(string token, string gn, JsonArray stakes, string commandId) => new()
    {
        ["serviceId"] = "3985",
        ["bettingDetails"] = stakes.DeepClone(),
        ["token"] = token,
        ["gn"] = gn,
        ["commandId"] = commandId,
    };

    /// <summary>Joins Xèng — asked again while the host has no round to show yet (it answers "maintenance" then).</summary>
    private static async Task<JsonObject> JoinAsync(Cc30Client client, string token)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var commandId = "j-" + attempt.ToString(CultureInfo.InvariantCulture);
            await client.RequestAsync("client-join-game-request", new JsonObject
            {
                ["serviceId"] = "3985", ["token"] = token, ["env"] = 0, ["lang"] = "vi", ["commandId"] = commandId,
            });
            var answer = await client.NextAsync(m => m.Event is "nlr" or "ep", Ct);
            if (answer.Event == "nlr")
            {
                Assert.Equal(commandId, answer.Data["cId"]!.GetValue<string>());
                return answer.Data;
            }

            await Task.Delay(200, Ct);
        }

        throw new InvalidOperationException("The table never opened.");
    }

    /// <summary>
    /// The virtual table (docs/THIET-KE-XENG.md §4.12) shown to a real socket and written nowhere: crowd names (kind 3) in the seats, the richest first; the crowd's chips
    /// under "a" in the tbr, whole hundredths; the table's money in the lock's tbd; the end on the set result with the virtual table's wins under "a" in pfe. Then the
    /// database holds the player's rows alone: its bet, its round, the round's gates and escrow its stake alone, and no ledger entry on any name's account but its
    /// sign-up grant.
    /// </summary>
    [Fact]
    public async Task The_virtual_table_is_shown_to_the_player_and_the_database_holds_only_the_players_own()
    {
        const int Names = 40;
        await using var host = await HostAsync(signUpClosed: true, virtualTable: true, crowdNames: Names);
        // Before the host starts: the names are read when it does. A crowd name holds no wallet on production; here they are signed-up players made kind 3, so that
        // an entry on a name's account would show.
        var names = new List<long>();
        for (var i = 1; i <= Names; i++)
        {
            names.Add((await host.SignUpAsync($"xengcrowd{i:00}", $"xengcrowdshow{i:00}")).PlayerId);
        }

        await using (var kind = host.Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', names)})"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        var player = await host.SignUpAsync("xeng008", "xengshow8");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(XengRoom.TableNamespace);
        var id = player.PlayerId.ToString(CultureInfo.InvariantCulture);

        // A round from its start: seven seats, names or the player, the richest first; a count above the people at the table.
        var start = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 0, Ct);
        var seats = start.Data["ps"]!.GetValue<string>().Split(',').Select(seat => seat.Split(':')).ToList();
        Assert.Equal(XengRoom.SeatCount, seats.Count);
        var seatMoney = seats.Select(seat => decimal.Parse(seat[3], CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(seatMoney.OrderByDescending(amount => amount), seatMoney);
        Assert.All(seats.Where(seat => seat[0] != id), seat => Assert.Contains(long.Parse(seat[0], CultureInfo.InvariantCulture), names));
        Assert.True(start.Data["cp"]!.GetValue<int>() > XengRoom.SeatCount, "the count holds the guests and the audience");

        // The player bets on Tài; the round is set to 9 on the watermelon — Tài and the watermelon pay the player and the crowd. Every tbr until the lock: the
        // crowd's chips under "a", whole hundredths.
        var gn = start.Data["gn"]!.GetValue<string>();
        await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1 && m.Data["gn"]!.GetValue<string>() == gn, Ct);
        await host.Db.ScalarAsync<long>($"INSERT INTO game.xeng_result_override (game_id, score, stop_symbol, created_by) VALUES ({GameId}, 9, 3, 'admin:tester') RETURNING id");
        await client.RequestAsync("client-betting-request", Bet(token, gn, Stakes(("1", 10_000)), Command(1)));
        await client.NextAsync(m => m.Event == "cbr", Ct);
        var crowdGates = new HashSet<int>();
        JsonObject locked;
        while (true)
        {
            var frame = await client.NextAsync(m => m.Event == "tbr" || (m.Event == "tsu" && Phase(m.Data) == 2), Ct);
            if (frame.Event == "tsu")
            {
                locked = frame.Data;
                break;
            }

            foreach (var entry in frame.Data["lbd"]!.AsArray().Select(item => item!.AsObject()).Where(item => item.ContainsKey("a")))
            {
                foreach (var gate in entry["a"]!.GetValue<string>().Split(','))
                {
                    crowdGates.Add(int.Parse(gate.Split(':')[0], CultureInfo.InvariantCulture));
                    Assert.True(long.TryParse(gate.Split(':')[1], NumberStyles.None, CultureInfo.InvariantCulture, out _), gate);
                }
            }
        }

        Assert.Contains((int)Gate.Big, crowdGates);
        // The lock's tbd: every frame of the virtual table counted; the player's money on Tài beside the crowd's.
        var money = locked["tbd"]!.GetValue<string>().Split(',').ToDictionary(
            gate => int.Parse(gate.Split(':')[0], CultureInfo.InvariantCulture), gate => long.Parse(gate.Split(':')[1], CultureInfo.InvariantCulture) * 100);
        Assert.True(money[(int)Gate.Big] > 10_000, "the table holds the player's money and the virtual table's");
        Assert.Equal(Gates.All.Select(gate => (int)gate), money.Keys.Order());

        // The end, on the set result: Tài pays the player and the crowd, under "a".
        var pfe = await client.NextAsync(m => m.Event == "pfe", Ct);
        Assert.Contains(pfe.Data["prd"]!.GetValue<string>().Split(','), entry => entry.StartsWith("a:", StringComparison.Ordinal));
        Assert.Equal(20_000, pfe.Data["wam"]!.GetValue<long>());

        // The player's rows alone: its bet and its round; the round's gates its stake alone, no other round's; the escrow took its stake and paid it out, no more;
        // no entry on a name's account but its sign-up grant.
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xeng_bet WHERE player_id = {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xeng_bet WHERE player_id <> {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xeng_round_player WHERE player_id <> {player.PlayerId}"));
        var round = await host.Db.ScalarAsync<long>($"SELECT round_id FROM game.xeng_bet WHERE player_id = {player.PlayerId} LIMIT 1");
        Assert.Equal(10_000L, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(stake), 0)::bigint FROM game.xeng_round_gate WHERE round_id = {round}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xeng_round_gate WHERE round_id <> {round}"));
        var escrows = $"FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id WHERE a.kind = {(short)AccountKind.XengRoundEscrow}";
        Assert.Equal(10_000L, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0)::bigint {escrows}"));
        Assert.Equal(-10_000L, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(e.amount) FILTER (WHERE e.amount < 0), 0)::bigint {escrows}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(
            $"""
            SELECT count(*)
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id
              JOIN ledger."transaction" AS t ON t.id = e.transaction_id
             WHERE a.kind IN ({string.Join(',', new[] { AccountKind.PlayerMain, AccountKind.PlayerSafe, AccountKind.PlayerTableStack }.Select(kind => (short)kind))})
               AND a.owner_id IN ({string.Join(',', names)})
               AND (t.kind <> {(short)TransactionKind.CoinIssue} OR t.reference_kind = {LedgerReferenceKind.XengRound})
            """));
    }

    /// <summary>
    /// A guest of the virtual table talks to the player at this host's table: a crowd name, under its own id written once, its name and its avatar: a line a player
    /// could have sent that the client shows whole, kept in the table's history.
    /// </summary>
    [Fact]
    public async Task A_guest_of_the_virtual_table_talks_to_the_player_at_the_table_under_its_own_id()
    {
        const int Names = 10;
        await using var host = await HostAsync(virtualTable: true, botChat: true, crowdNames: Names);
        var names = new Dictionary<long, string>();
        for (var i = 1; i <= Names; i++)
        {
            var name = $"xengtalk{i:00}";
            names[(await host.SignUpAsync(name, name + "show")).PlayerId] = name + "show";
        }

        await using (var kind = host.Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', names.Keys)})"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        var player = await host.SignUpAsync("xeng009", "xengshow9");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(XengRoom.TableNamespace);

        // The player says nothing: a line is a guest's.
        var line = await client.NextAsync(m => m.Event == "chat-message", Ct);
        var content = line.Data["content"]!.GetValue<string>();
        var writer = long.Parse(content[..content.IndexOf(":::", StringComparison.Ordinal)], CultureInfo.InvariantCulture);
        Assert.True(names.ContainsKey(writer), $"{writer} is no guest");
        Assert.Equal((names[writer], XengRoom.AvatarOf(writer), XengRoom.TableId), (line.Data["senderName"]!.GetValue<string>(), line.Data["av"]!.GetValue<string>(), line.Data["groupId"]!.GetValue<string>()));
        var id = writer.ToString(CultureInfo.InvariantCulture);
        var text = content[(id.Length + 3)..];
        Assert.DoesNotContain(":::", text, StringComparison.Ordinal);
        Assert.Equal(text, XengSession.ChatLine(content, id));
        Assert.InRange(text.Length, 1, XengChatComposer.MaxLength);
    }

    private async Task<XengHost> HostAsync(bool signUpClosed = false, bool virtualTable = false, bool botChat = false, int crowdNames = 0)
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", Ct));
        return new XengHost(db, signUpClosed, virtualTable, botChat, crowdNames);
    }

    /// <summary>The real game host on an in-memory server and a fresh database, Xèng on the short schedule.</summary>
    private sealed class XengHost : WebApplicationFactory<Program>
    {
        private readonly bool _signUpClosed;
        private readonly bool _virtualTable;
        private readonly bool _botChat;
        private readonly int _crowdNames;

        /// <param name="virtualTable">The virtual table on (Xeng:Bots:Enabled): off by default.</param>
        /// <param name="botChat">Its guests' chat on (Xeng:Bots:ChatEnabled), with it.</param>
        /// <param name="crowdNames">When above 0, the crowd's names split for that many (Crowd:Uses naming the game's seats and guests, each name in its place for its
        /// whole stint).</param>
        public XengHost(TestDatabase db, bool signUpClosed, bool virtualTable = false, bool botChat = false, int crowdNames = 0)
        {
            Db = db;
            _signUpClosed = signUpClosed;
            _virtualTable = virtualTable;
            _botChat = botChat;
            _crowdNames = crowdNames;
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-xeng", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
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

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            if (_signUpClosed)
            {
                builder.UseSetting(IdentityOptions.RegistrationOpenKey, "false");
            }

            if (_virtualTable)
            {
                builder.UseSetting(XengBotOptions.EnabledKey, "true");
                builder.UseSetting(XengBotOptions.ChatEnabledKey, _botChat ? "true" : "false");
            }

            if (_crowdNames > 0)
            {
                // Two fifths of the names in the game's seats, two fifths among its guests at the audience's peak, each for its whole stint: of 40, ~16 candidates
                // at any hour.
                var place = $"{CrowdUses.UsesKey}:{XengOptions.TaiXiu.GameId}";
                var size = (_crowdNames * 2 / 5).ToString(CultureInfo.InvariantCulture);
                var stay = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture);
                builder.UseSetting(CrowdUses.ReserveKey, _crowdNames.ToString(CultureInfo.InvariantCulture));
                builder.UseSetting($"{place}:Seats:Size", size);
                builder.UseSetting($"{place}:Seats:StayMinutes", stay);
                builder.UseSetting($"{place}:Guests:Size", size);
                builder.UseSetting($"{place}:Guests:StayMinutes", stay);
            }

            builder.ConfigureServices(services => services.AddSingleton(XengOptions.TaiXiu with { Schedule = Short }));
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
