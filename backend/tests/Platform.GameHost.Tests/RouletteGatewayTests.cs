using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Games.Roulette;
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
using Platform.GameHost.Games.Roulette;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.Roulette;
using static Platform.GameHost.Tests.SicboGatewayTests;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Roulette 3D end to end — the real game host pipeline beside Sicbo and Baccarat on the one cc30 socket path, a real database, the socket spoken as the client speaks it
/// (docs/HOP-DONG-ROULETTE.md §3–7): rounds on a short schedule, a join, bets, a cancel and bets again, the table's frames in their units, the number held back until phase 4,
/// the ledger after; the admin's number laid at the close; the catch-up in each phase; the REST calls.
/// </summary>
public sealed class RouletteGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private const string Gg = "1:35:50,2:17:100,3:11:150,4:8:200,5:5:300,6:2:500,7:2:500,8:1:1000,9:1:1000,10:1:1000";

    /// <summary>A round of 9.5 s: the approved phases, shortened, betting kept long enough for a slow host to bet and cancel in it.</summary>
    private static readonly RoundSchedule Short = new(
        start: TimeSpan.FromSeconds(1),
        betting: TimeSpan.FromSeconds(6),
        locked: TimeSpan.FromMilliseconds(500),
        finish: TimeSpan.FromSeconds(2));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The whole way, with the number the table was told checked against the ledger: bets on two groups, the cancel, bets again, the end.</summary>
    [Fact]
    public async Task A_player_joins_bets_cancels_bets_again_and_is_paid_as_the_frames_tell_and_no_number_comes_before_phase_4()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("roul001", "roulshow1");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);

        var nlr = await JoinAsync(client, token);
        Assert.Equal(RouletteRoom.TableId, nlr["userInfo"]!["tableId"]!.GetValue<string>());
        Assert.Equal("presence-3959", nlr["gc"]!.GetValue<string>());
        var row = nlr[player.PlayerId.ToString(CultureInfo.InvariantCulture)]!;
        Assert.Equal(Grant, row["mn"]!.GetValue<long>());
        Assert.Null(row["dr"]);
        var table = nlr[RouletteRoom.TableId]!;
        Assert.Equal("1,5,10,50,100,500,1000,5000,10000,50000", table["rob"]!.GetValue<string>());
        Assert.Equal(Gg, table["gg"]!.GetValue<string>());

        await client.OpenChannelAsync(RouletteRoom.TableNamespace);
        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        var gn = betting.Data["gn"]!.GetValue<string>();

        // A straight and a side at once, the gates as strings as the client writes them, the request sent twice: answered twice, taken once.
        var first = Stakes(("18", 2_000), ("155", 5_000));
        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, first, "b-1"));
        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, first, "b-2"));
        var answered = new List<string>();
        while (answered.Count < 2)
        {
            var cbr = await client.NextAsync(m => m.Event == "cbr", Ct);
            answered.Add(cbr.Data["cId"]!.GetValue<string>());
            // Thousands on this client's wire, not Sicbo's hundredths; the total and the wallet in whole coins.
            Assert.Equal("18:2,155:5", cbr.Data["pbd"]!.GetValue<string>());
            Assert.Equal(7_000, cbr.Data["ttb"]!.GetValue<long>());
            Assert.Equal(Grant - 7_000, cbr.Data["mn"]!.GetValue<long>());
        }

        Assert.Equal(["b-1", "b-2"], answered.Order());
        await WaitForAsync(client, tbd => tbd.Contains("155:5", StringComparison.Ordinal));

        // The cancel: the whole of it back, gate by gate, under its own command; the table hears both gates at 0.
        await client.RequestAsync("cancel-bet", Cancel(token, gn, "c-1"));
        var cbs = await client.NextAsync(m => m.Event == "cbs", Ct);
        Assert.Equal("18:2,155:5", cbs.Data["cbd"]!.GetValue<string>());
        Assert.Equal(0, cbs.Data["ttb"]!.GetValue<long>());
        Assert.Equal("c-1", cbs.Data["cId"]!.GetValue<string>());
        Assert.Equal("c-1", cbs.Data["commandId"]!.GetValue<string>());
        Assert.Equal(gn, cbs.Data["gn"]!.GetValue<string>());
        Assert.Equal(Grant, await BalanceAsync(host, player.PlayerId));
        await WaitForAsync(client, tbd => tbd.Contains("18:0", StringComparison.Ordinal) && tbd.Contains("155:0", StringComparison.Ordinal));

        // Bets again from nothing, the client numbering on: only these are settled.
        await client.RequestAsync("client-betting-request", Bet(token, gn, 2, Stakes(("157", 3_000), ("158", 3_000)), "b-3"));
        var again = await client.NextAsync(m => m.Event == "cbr", Ct);
        Assert.Equal("157:3,158:3", again.Data["pbd"]!.GetValue<string>());
        Assert.Equal(Grant - 6_000, again.Data["mn"]!.GetValue<long>());

        // Nothing of the number until phase 4; and no frame on the way in phase 3, which this client does not have.
        var locked = await client.NextAsync(m => m.Event == "pfe" || (m.Event == "tsu" && Phase(m.Data) == 2), Ct);
        Assert.Equal("tsu", locked.Event);
        Assert.Null(locked.Data["dr"]);
        Assert.Null(locked.Data["gwr"]);
        var next = await client.NextAsync(m => m.Event == "pfe" || (m.Event == "tsu" && Phase(m.Data) != 2), Ct);
        Assert.Equal(4, Phase(next.Data));

        var pfe = next.Event == "pfe" ? next : await client.NextAsync(m => m.Event == "pfe", Ct);
        Assert.Equal(gn, pfe.Data["gn"]!.GetValue<string>());
        var number = pfe.Data["dr"]!.GetValue<int>();
        Assert.InRange(number, 0, 36);
        Assert.Equal(string.Join(',', Gates.Winning(number).Order()), pfe.Data["gwr"]!.GetValue<string>());

        var outcome = RoundRules.Settle([new PlacedBet(1, player.PlayerId, 157, 3_000), new PlacedBet(2, player.PlayerId, 158, 3_000)], number);
        Assert.Equal(outcome.TotalReturned, pfe.Data["wam"]!.GetValue<long>());
        var settled = Grant - 6_000 + outcome.TotalReturned;
        Assert.Equal(settled, await BalanceAsync(host, player.PlayerId));
        // What the wallet holds, the settlement committed: the client shows it less the win until the ball lands (GameWriter3959.ts:230-245).
        Assert.Equal(settled, pfe.Data["mn"]!.GetValue<long>());
        // Zero loses Odd and Even both; any other number pays one of them, twice its stake.
        Assert.Equal(number == 0 ? string.Empty : (number % 2 == 1 ? "157:6" : "158:6"), pfe.Data["pbr"]!.GetValue<string>());

        // The next round from nothing, with the last number on its road.
        var start = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 0 && m.Data["gn"]!.GetValue<string>() != gn, Ct);
        Assert.Equal(string.Empty, start.Data["tbd"]!.GetValue<string>());
        Assert.StartsWith(number.ToString(CultureInfo.InvariantCulture) + ":0:0", start.Data["rh"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.NotNull(start.Data["hc"]);
        Assert.Equal(Gg, start.Data["gg"]!.GetValue<string>());
    }

    /// <summary>The admin's number (sign-up closed, the lab), laid at the close: the table is shown it, and paid by it.</summary>
    [Fact]
    public async Task A_set_result_is_the_number_the_table_is_shown_and_paid_by()
    {
        await using var host = await HostAsync(signUpClosed: true);
        var player = await host.SignUpAsync("roul002", "roulshow2");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(RouletteRoom.TableNamespace);

        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        await host.Db.ScalarAsync<long>("INSERT INTO game.roulette_result_override (game_id, number, created_by) VALUES (427, 17, 'admin:tester') RETURNING id");
        await client.RequestAsync("client-betting-request", Bet(token, betting.Data["gn"]!.GetValue<string>(), 1, Stakes(("18", 2_000)), "b-1"));
        await client.NextAsync(m => m.Event == "cbr", Ct);

        var pfe = await client.NextAsync(m => m.Event == "pfe", Ct);
        Assert.Equal(17, pfe.Data["dr"]!.GetValue<int>());
        Assert.Equal("18:72", pfe.Data["pbr"]!.GetValue<string>());
        Assert.Equal(72_000, pfe.Data["wam"]!.GetValue<long>());
        Assert.Equal(Grant + 70_000, await BalanceAsync(host, player.PlayerId));
    }

    /// <summary>
    /// A cancel of nothing is a <c>0039</c>, never an empty <c>cbs</c>: the client walks <c>cbd</c> unchecked (BetWriter3959.ts:181, 188), and 0039 clears its pending cancel with no toast
    /// (GameState3959.ts:260-266). A copy of a cancel is left to the first one's answer: a second <c>cbs</c> sends the client to panic (GameState3959.ts:245). A cancel of another round
    /// than the one being played, or under a command the table cannot keep, fails: <c>0049</c>.
    /// </summary>
    [Fact]
    public async Task A_cancel_of_nothing_fails_and_a_copy_is_answered_once()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("roul003", "roulshow3");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(RouletteRoom.TableNamespace);
        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        var gn = betting.Data["gn"]!.GetValue<string>();

        await client.RequestAsync("cancel-bet", Cancel(token, gn, "c-nothing"));
        var nothing = await client.NextAsync(m => m.Event is "cbs" or "ep", Ct);
        Assert.Equal("ep", nothing.Event);
        Assert.Contains("0039", nothing.Payload.ToJsonString(), StringComparison.Ordinal);
        Assert.Contains("c-nothing", nothing.Payload.ToJsonString(), StringComparison.Ordinal);

        await client.RequestAsync("cancel-bet", Cancel(token, "#1", "c-old"));
        var old = await client.NextAsync(m => m.Event is "cbs" or "ep", Ct);
        Assert.Equal("ep", old.Event);
        Assert.Contains("0049", old.Payload.ToJsonString(), StringComparison.Ordinal);
        Assert.Contains("c-old", old.Payload.ToJsonString(), StringComparison.Ordinal);

        var tooLong = new string('c', RouletteWire.CancelCommandMaxLength + 1);
        await client.RequestAsync("cancel-bet", Cancel(token, gn, tooLong));
        var refused = await client.NextAsync(m => m.Event is "cbs" or "ep", Ct);
        Assert.Equal("ep", refused.Event);
        Assert.Contains("0049", refused.Payload.ToJsonString(), StringComparison.Ordinal);

        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, Stakes(("1", 4_000)), "b-1"));
        await client.NextAsync(m => m.Event == "cbr", Ct);

        // The same command twice, as the client's resend writes it: one cbs, the money back once.
        await client.RequestAsync("cancel-bet", Cancel(token, gn, "c-1"));
        await client.RequestAsync("cancel-bet", Cancel(token, gn, "c-1"));
        var cbs = await client.NextAsync(m => m.Event == "cbs", Ct);
        Assert.Equal("1:4", cbs.Data["cbd"]!.GetValue<string>());
        Assert.Equal(Grant, await BalanceAsync(host, player.PlayerId));

        // A later command: the next answer the socket gets is about it, so no second cbs of the copy was on its way.
        await client.RequestAsync("cancel-bet", Cancel(token, gn, "c-2"));
        var after = await client.NextAsync(m => m.Event is "cbs" or "ep", Ct);
        Assert.Equal("ep", after.Event);
        Assert.Contains("0039", after.Payload.ToJsonString(), StringComparison.Ordinal);
        Assert.Contains("c-2", after.Payload.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.roulette_cancel WHERE player_id = {player.PlayerId}"));
    }

    /// <summary>
    /// The catch-up (glt) in each phase: before phase 4 a row with no number, whatever the round holds already; in phase 4 🔴 a row with its <c>dr</c> and <c>cs</c>
    /// (GameWriter3959.ts:165, 210, 350), and what the player staked after a cancel: its live bets only.
    /// </summary>
    [Fact]
    public async Task The_catch_up_tells_the_number_only_in_phase_4_with_what_the_client_needs_to_throw_the_ball()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("roul004", "roulshow4");
        var token = player.Tokens.AccessToken;
        var id = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(RouletteRoom.TableNamespace);

        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        var gn = betting.Data["gn"]!.GetValue<string>();
        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, Stakes(("155", 5_000)), "b-1"));
        await client.NextAsync(m => m.Event == "cbr", Ct);
        await client.RequestAsync("cancel-bet", Cancel(token, gn, "c-1"));
        await client.NextAsync(m => m.Event == "cbs", Ct);
        await client.RequestAsync("client-betting-request", Bet(token, gn, 2, Stakes(("156", 1_000), ("155", 1_000)), "b-2"));
        await client.NextAsync(m => m.Event == "cbr", Ct);

        var duringBets = await CatchUpAsync(client, token, "g-1");
        Assert.Equal(1, Phase(duringBets[RouletteRoom.TableId]!.AsObject()));
        Assert.Null(duringBets[id]!["dr"]);
        Assert.Equal("155:1,156:1", duringBets[id]!["pbd"]!.GetValue<string>());
        Assert.Equal(2_000, duringBets[id]!["ttb"]!.GetValue<long>());
        Assert.Equal("2:2", duringBets[id]!["idx"]!.GetValue<string>());

        await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 2, Ct);
        var locked = await CatchUpAsync(client, token, "g-2");
        Assert.Equal(2, Phase(locked[RouletteRoom.TableId]!.AsObject()));
        Assert.Null(locked[id]!["dr"]);
        Assert.Null(locked[id]!["cs"]);

        var pfe = await client.NextAsync(m => m.Event == "pfe", Ct);
        var finish = await CatchUpAsync(client, token, "g-3");
        Assert.Equal(4, Phase(finish[RouletteRoom.TableId]!.AsObject()));
        Assert.Equal(pfe.Data["dr"]!.GetValue<int>(), finish[id]!["dr"]!.GetValue<int>());
        Assert.Equal(4, Phase(finish[id]!.AsObject()));
        Assert.Equal(pfe.Data["gwr"]!.GetValue<string>(), finish[id]!["gwr"]!.GetValue<string>());
        Assert.Equal(pfe.Data["wam"]!.GetValue<long>(), finish[id]!["wam"]!.GetValue<long>());
        Assert.Equal(pfe.Data["pbr"]!.GetValue<string>(), finish[id]!["pbr"]!.GetValue<string>());
        Assert.Equal(await BalanceAsync(host, player.PlayerId), finish[id]!["mn"]!.GetValue<long>());
    }

    /// <summary>A refunded round has no number: it stays locked until the next one clears it, and never tells phase 4 (docs/HOP-DONG-ROULETTE.md §4.6). The money comes home.</summary>
    [Fact]
    public async Task A_refunded_round_is_held_locked_and_never_shows_phase_4()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("roul005", "roulshow5");
        var token = player.Tokens.AccessToken;
        var id = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(RouletteRoom.TableNamespace);
        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        var gn = betting.Data["gn"]!.GetValue<string>();
        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, Stakes(("155", 5_000)), "b-1"));
        await client.NextAsync(m => m.Event == "cbr", Ct);

        // What the driver does when nobody took the lease at a drain: frozen, then voided.
        var driver = host.Services.GetRequiredService<RouletteDriver>();
        var store = host.Services.GetRequiredService<Platform.Infrastructure.Games.Roulette.IRouletteRoundStore>();
        var round = await store.ReadLatestRoundAsync(Ct);
        Assert.True(await store.FreezeForVoidAsync(driver.Lease!, round!.Id, Ct));

        var heard = await client.NextAsync(m => m.Event == "pfe" || (m.Event == "tsu" && m.Data["gn"]!.GetValue<string>() == gn && Phase(m.Data) != 1), Ct);
        Assert.Equal("tsu", heard.Event);
        Assert.Equal(2, Phase(heard.Data));
        var caughtUp = await CatchUpAsync(client, token, "g-1");
        Assert.Equal(2, Phase(caughtUp[RouletteRoom.TableId]!.AsObject()));
        Assert.Null(caughtUp[id]!["dr"]);

        // The next round comes, and no frame told this one's end before it.
        var next = await client.NextAsync(
            m => m.Event == "pfe" || (m.Event == "tsu" && (m.Data["gn"]!.GetValue<string>() != gn || Phase(m.Data) == 4)),
            Ct);
        Assert.Equal("tsu", next.Event);
        Assert.NotEqual(gn, next.Data["gn"]!.GetValue<string>());
        Assert.Equal(Grant, await BalanceAsync(host, player.PlayerId));
    }

    /// <summary>
    /// The statistics popups ask without a token (PopupAnalytic3959.ts:135-155) and are answered; the player's history asks with one, on the path Sicbo and Baccarat share, by gameId;
    /// the players list and the top winners.
    /// </summary>
    [Fact]
    public async Task The_statistics_answer_without_a_token_and_the_history_the_list_and_the_top_answer_the_player()
    {
        await using var host = await HostAsync(signUpClosed: true);
        var player = await host.SignUpAsync("roul006", "roulshow6");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(RouletteRoom.TableNamespace);

        using var http = host.CreateClient();
        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        await host.Db.ScalarAsync<long>("INSERT INTO game.roulette_result_override (game_id, number, created_by) VALUES (427, 17, 'admin:tester') RETURNING id");
        await client.RequestAsync("client-betting-request", Bet(token, betting.Data["gn"]!.GetValue<string>(), 1, Stakes(("18", 2_000), ("155", 3_000)), "b-1"));
        await client.NextAsync(m => m.Event == "cbr", Ct);

        // The number is laid at the close and told at phase 4: the popups, asked by anybody, have no sight of it until then. Rounds may have ended before this one.
        var before = (await StatisticAsync(http))["latestRsList"]!.AsArray().Count;
        await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 2, Ct);
        Assert.Equal(before, (await StatisticAsync(http))["latestRsList"]!.AsArray().Count);

        await client.NextAsync(m => m.Event == "pfe", Ct);

        var data = await StatisticAsync(http);
        Assert.Equal(3, data["statistic"]!.AsArray().Count);
        var latest = data["latestRsList"]!.AsArray();
        Assert.Equal(before + 1, latest.Count);
        Assert.Equal(17, latest[0]!["type"]!.GetValue<int>());

        // Every field where the popups read it (NumberAnalytic3959.ts:39-57), by the rules' own count over the same numbers.
        var counted = RoundStatistics.Of([.. latest.Select(cell => cell!["type"]!.GetValue<int>())], 50);
        var block = data["statistic"]![0]!;
        Assert.Equal(counted.Hot, block["hot"]!.AsArray().Select(number => number!.GetValue<int>()));
        Assert.Equal(counted.Cold, block["cold"]!.AsArray().Select(number => number!.GetValue<int>()));
        Assert.Equal(37, block["numberDetails"]!.AsArray().Count);
        Assert.Equal(counted.Numbers[17].Percent, block["numberDetails"]![17]!["per"]!.GetValue<double>());
        Assert.True(counted.Numbers[17].Percent > 0);
        Assert.Equal(counted.Red.Percent, block["blackRed"]![0]!["per"]!.GetValue<double>());
        Assert.Equal(counted.Black.Percent, block["blackRed"]![1]!["per"]!.GetValue<double>());
        Assert.Equal(counted.Odd.Percent, block["evenOdd"]![0]!["per"]!.GetValue<double>());
        Assert.Equal(counted.Even.Percent, block["evenOdd"]![1]!["per"]!.GetValue<double>());
        Assert.Equal(counted.Low.Percent, block["numbers"]![0]!["per"]!.GetValue<double>());
        Assert.Equal(counted.High.Percent, block["numbers"]![1]!["per"]!.GetValue<double>());
        Assert.Equal(5, block["dozens"]!.AsArray().Count);
        Assert.Equal(counted.Dozens[1].Percent, block["dozens"]![3]!["per"]!.GetValue<double>());
        Assert.Equal(counted.Columns[1].Percent, block["columns"]![1]!["per"]!.GetValue<double>());

        using var historyAsk = new HttpRequestMessage(HttpMethod.Get, "/cc30/history/getUserHistory?gameId=ktrng_3959&size=1&curPage=1");
        historyAsk.Headers.TryAddWithoutValidation("Authorization", token);
        using var history = await http.SendAsync(historyAsk, Ct);
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        var page = JsonNode.Parse(await history.Content.ReadAsStringAsync(Ct))!["data"]!;
        var round = page["resultList"]![0]!;
        Assert.Equal(betting.Data["gn"]!.GetValue<string>(), round["gameNum"]!.GetValue<string>());
        Assert.Equal(17, round["result"]![0]!["type"]!.GetValue<int>());
        Assert.Equal(67_000, round["gain"]!.GetValue<long>());
        Assert.Equal("""[{"code":18,"value":2000,"gain":70000},{"code":155,"value":3000,"gain":-3000}]""", round["items"]!.ToJsonString());
        Assert.Equal(1, page["totalPage"]!.GetValue<int>());

        using var listAsk = new HttpRequestMessage(HttpMethod.Post, RouletteRest.TablePlayersPath)
        {
            Content = new StringContent("""{"currPage":1,"pageSize":15}""", Encoding.UTF8, "application/json"),
        };
        listAsk.Headers.TryAddWithoutValidation("Authorization", token);
        using var list = await http.SendAsync(listAsk, Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var players = JsonNode.Parse(await list.Content.ReadAsStringAsync(Ct))!["data"]!;
        Assert.Equal(1, players["currPage"]!.GetValue<int>());
        Assert.Equal(1, players["totalPage"]!.GetValue<int>());
        Assert.StartsWith(player.PlayerId.ToString(CultureInfo.InvariantCulture) + ":roulshow6:", players["players"]!.GetValue<string>(), StringComparison.Ordinal);

        using var topAsk = new HttpRequestMessage(HttpMethod.Get, "/" + RouletteRest.TopWinnersPath.TrimStart('/') + "?size=100");
        topAsk.Headers.TryAddWithoutValidation("Authorization", token);
        using var top = await http.SendAsync(topAsk, Ct);
        Assert.Equal(HttpStatusCode.OK, top.StatusCode);
        var winner = JsonNode.Parse(await top.Content.ReadAsStringAsync(Ct))!["data"]!["winners"]![0]!;
        Assert.Equal("roulshow6", winner["displayName"]!.GetValue<string>());
        Assert.Equal(67_000, winner["winAmount"]!.GetValue<long>());
        Assert.Equal(1, winner["rank"]!.GetValue<int>());
    }

    /// <summary>No round has ended: both lists empty, which the popups say as "no statistics" (PopupAnalytic3959.ts:196).</summary>
    [Fact]
    public async Task The_statistics_of_a_game_that_has_played_nothing_are_empty()
    {
        await using var host = await HostAsync(open: false);
        using var http = host.CreateClient();

        var data = await StatisticAsync(http);

        Assert.Empty(data["statistic"]!.AsArray());
        Assert.Empty(data["latestRsList"]!.AsArray());
    }

    /// <summary>
    /// The virtual table (docs/THIET-KE-ROULETTE.md §4.14) shown to a real socket and written nowhere: crowd names (kind 3) in the seats, the richest first; the crowd's chips under "a", the table's money in tbd, in thousands; the
    /// end of the round on its own number with the virtual table's wins in pfe. Then the database holds the player's rows alone: its bets, its round, the round's gates and escrow its stake alone, and no ledger entry on any name's
    /// account but its sign-up grant.
    /// </summary>
    [Fact]
    public async Task The_virtual_table_is_shown_to_the_player_and_the_database_holds_only_the_players_own()
    {
        const int Names = 40;
        await using var host = await HostAsync(signUpClosed: true, virtualTable: true, crowdNames: Names);
        // Before the host starts: the names are read when it does. A crowd name holds no wallet on production; here they are signed-up players made kind 3, so that an entry on a name's account would show.
        var names = new List<long>();
        for (var i = 1; i <= Names; i++)
        {
            names.Add((await host.SignUpAsync($"roulcrowd{i:00}", $"roulcrowdshow{i:00}")).PlayerId);
        }

        await using (var kind = host.Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', names)})"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        var player = await host.SignUpAsync("roul008", "roulshow8");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(RouletteRoom.TableNamespace);
        var id = player.PlayerId.ToString(CultureInfo.InvariantCulture);

        // A round from its start: seven seats, names or the player, the richest first; a count above the people at the table.
        var start = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 0, Ct);
        var seats = start.Data["ps"]!.GetValue<string>().Split(',').Select(seat => seat.Split(':')).ToList();
        Assert.Equal(RouletteRoom.SeatCount, seats.Count);
        var seatMoney = seats.Select(seat => decimal.Parse(seat[3], CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(seatMoney.OrderByDescending(amount => amount), seatMoney);
        Assert.All(seats.Where(seat => seat[0] != id), seat => Assert.Contains(long.Parse(seat[0], CultureInfo.InvariantCulture), names));
        Assert.True(start.Data["cp"]!.GetValue<int>() > RouletteRoom.SeatCount, "the count holds the guests and the audience");

        // The player bets and cancels part of what the table shows; the crowd's money stays. Every tbr until the lock: the crowd's chips under "a", whole thousands.
        var gn = start.Data["gn"]!.GetValue<string>();
        await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1 && m.Data["gn"]!.GetValue<string>() == gn, Ct);
        await host.Db.ScalarAsync<long>("INSERT INTO game.roulette_result_override (game_id, number, created_by) VALUES (427, 17, 'admin:tester') RETURNING id");
        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, Stakes(("155", 10_000)), "v-1"));
        await client.NextAsync(m => m.Event == "cbr", Ct);
        await client.RequestAsync("cancel-bet", Cancel(token, gn, "v-c"));
        await client.NextAsync(m => m.Event == "cbs", Ct);
        await client.RequestAsync("client-betting-request", Bet(token, gn, 2, Stakes(("156", 5_000), ("18", 1_000)), "v-2"));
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

        Assert.Contains(156, crowdGates);
        // The lock's tbd: every frame of the virtual table counted; the player's money on black beside the crowd's.
        var money = locked["tbd"]!.GetValue<string>().Split(',').ToDictionary(
            gate => int.Parse(gate.Split(':')[0], CultureInfo.InvariantCulture), gate => decimal.Parse(gate.Split(':')[1], CultureInfo.InvariantCulture) * 1_000);
        Assert.True(money[156] > 5_000, "the table holds the player's money and the virtual table's");

        // The end, on the set number: black pays the player and the crowd, under "a".
        var pfe = await client.NextAsync(m => m.Event == "pfe", Ct);
        Assert.Equal(17, pfe.Data["dr"]!.GetValue<int>());
        Assert.Contains(pfe.Data["prd"]!.GetValue<string>().Split(','), entry => entry.StartsWith("a:", StringComparison.Ordinal));
        Assert.Equal(46_000, pfe.Data["wam"]!.GetValue<long>());

        // The player's rows alone: its three bets and its round; the round's gates its stake alone, no other round's; the escrow took its stakes and paid them out, no more; no entry on a name's account but its sign-up grant.
        Assert.Equal(3L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.roulette_bet WHERE player_id = {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.roulette_bet WHERE player_id <> {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.roulette_round_player WHERE player_id <> {player.PlayerId}"));
        var round = await host.Db.ScalarAsync<long>($"SELECT round_id FROM game.roulette_bet WHERE player_id = {player.PlayerId} LIMIT 1");
        Assert.Equal(6_000L, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(stake), 0)::bigint FROM game.roulette_round_gate WHERE round_id = {round}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.roulette_round_gate WHERE round_id <> {round}"));
        var escrows = $"FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id WHERE a.kind = {(short)AccountKind.RouletteRoundEscrow}";
        Assert.Equal(16_000L, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0)::bigint {escrows}"));
        Assert.Equal(-16_000L, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(e.amount) FILTER (WHERE e.amount < 0), 0)::bigint {escrows}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(
            $"""
            SELECT count(*)
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id
              JOIN ledger."transaction" AS t ON t.id = e.transaction_id
             WHERE a.kind IN ({string.Join(',', new[] { AccountKind.PlayerMain, AccountKind.PlayerSafe, AccountKind.PlayerTableStack }.Select(kind => (short)kind))})
               AND a.owner_id IN ({string.Join(',', names)})
               AND (t.kind <> {(short)TransactionKind.CoinIssue} OR t.reference_kind = {LedgerReferenceKind.RouletteRound})
            """));
    }

    /// <summary>A guest of the virtual table talks to the player at this host's table: a crowd name, under its own id written once, its name and its avatar: a line a player could have sent that fits the client's box, kept in the table's history.</summary>
    [Fact]
    public async Task A_guest_of_the_virtual_table_talks_to_the_player_at_the_table_under_its_own_id()
    {
        const int Names = 10;
        await using var host = await HostAsync(virtualTable: true, botChat: true, crowdNames: Names);
        var names = new Dictionary<long, string>();
        for (var i = 1; i <= Names; i++)
        {
            var name = $"roultalk{i:00}";
            names[(await host.SignUpAsync(name, name + "show")).PlayerId] = name + "show";
        }

        await using (var kind = host.Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', names.Keys)})"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        var player = await host.SignUpAsync("roul009", "roulshow9");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(RouletteRoom.TableNamespace);

        // The player says nothing: a line is a guest's.
        var line = await client.NextAsync(m => m.Event == "chat-message", Ct);
        var content = line.Data["content"]!.GetValue<string>();
        var writer = long.Parse(content[..content.IndexOf(":::", StringComparison.Ordinal)], CultureInfo.InvariantCulture);
        Assert.True(names.ContainsKey(writer), $"{writer} is no guest");
        Assert.Equal((names[writer], RouletteRoom.AvatarOf(writer), RouletteRoom.TableId), (line.Data["senderName"]!.GetValue<string>(), line.Data["av"]!.GetValue<string>(), line.Data["groupId"]!.GetValue<string>()));
        var id = writer.ToString(CultureInfo.InvariantCulture);
        var text = content[(id.Length + 3)..];
        Assert.DoesNotContain(":::", text, StringComparison.Ordinal);
        Assert.Equal(text, RouletteSession.ChatLine(content, id));
        Assert.InRange(text.Length, 1, RouletteChatComposer.MaxLength);
    }

    /// <summary>
    /// The jackpot end to end (docs/THIET-KE-ROULETTE.md §4.15): the meter at the join, an operator's ask on 17, the round thrown on it, the gold and the title in pfe, the meter back at the seed, the cell of the road framed, the
    /// history popup. The player's bet on another gate is settled by the number and the pool takes it; no share reaches it.
    /// </summary>
    [Fact]
    public async Task An_operators_ask_pops_the_jackpot_on_its_number_shared_to_the_virtual_tables_names()
    {
        const int Names = 40;
        await using var host = await HostAsync(signUpClosed: true, virtualTable: true, crowdNames: Names, jackpot: true);
        var names = new List<long>();
        for (var i = 1; i <= Names; i++)
        {
            names.Add((await host.SignUpAsync($"roulpot{i:00}", $"roulpotshow{i:00}")).PlayerId);
        }

        await using (var kind = host.Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', names)})"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        var player = await host.SignUpAsync("roul010", "roulshow10");
        var token = player.Tokens.AccessToken;
        var id = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var client = await host.ConnectAsync(token);
        var nlr = await JoinAsync(client, token);
        Assert.True(nlr[RouletteRoom.TableId]!["ja"]!.GetValue<long>() >= 50_000_000);
        await client.OpenChannelAsync(RouletteRoom.TableNamespace);

        // A round from its start: its guests are seated by then.
        var start = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 0, Ct);
        var gn = start.Data["gn"]!.GetValue<string>();
        await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1 && m.Data["gn"]!.GetValue<string>() == gn, Ct);
        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, Stakes(("157", 5_000)), "b-1"));
        await client.NextAsync(m => m.Event == "cbr", Ct);
        var asked = await new Platform.Infrastructure.Games.Roulette.RouletteJackpotAsker(host.Db.App).AskAsync(427, 18, "the tests", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);

        var pfe = await client.NextAsync(m => m.Event == "pfe" && m.Data["gn"]!.GetValue<string>() == gn, Ct);
        Assert.Equal(17, pfe.Data["dr"]!.GetValue<int>());
        Assert.Equal("17", pfe.Data["nw"]!.GetValue<string>());
        var popped = pfe.Data["jp"]!.GetValue<long>();
        Assert.True(popped > 50_000_000, $"{popped}");
        Assert.Equal(popped, pfe.Data["ja"]!.GetValue<long>());
        Assert.Equal(50_000_000, pfe.Data["jaw"]!.GetValue<long>());
        Assert.Null(pfe.Data["jpw"]);
        // 17 is odd: its bet pays twice, and only that.
        Assert.Equal(10_000, pfe.Data["wam"]!.GetValue<long>());
        Assert.Equal(Grant + 5_000, await BalanceAsync(host, player.PlayerId));

        var caughtUp = await CatchUpAsync(client, token, "g-1");
        Assert.Equal("17", caughtUp[id]!["nw"]!.GetValue<string>());
        Assert.Equal(popped, caughtUp[id]!["jp"]!.GetValue<long>());

        // The next round: the road's cell framed, the meter at the seed or what the next close will add.
        var next = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 0 && m.Data["gn"]!.GetValue<string>() != gn, Ct);
        Assert.StartsWith("17:5:1", next.Data["rh"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(50_000_000, next.Data["ja"]!.GetValue<long>());

        using var http = host.CreateClient();
        using var ask = new HttpRequestMessage(HttpMethod.Get, "/cc30/jackpothistory/rng?serviceId=ktrng_3959&from=0&size=5&type=GRAND");
        ask.Headers.TryAddWithoutValidation("Authorization", token);
        using var answer = await http.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var history = JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal(1, history["total"]!.GetValue<long>());
        var line = history["data"]![0]!;
        Assert.Equal(gn, line["gn"]!.GetValue<string>());
        Assert.Equal(popped, line["jpAmt"]!.GetValue<long>());
        Assert.Equal(18, line["extDt"]!["gate"]!.GetValue<int>());
        Assert.NotEmpty(line["pl"]!.AsArray());
        Assert.All(line["pl"]!.AsArray(), winner => Assert.StartsWith("roulpotshow", winner!["dn"]!.GetValue<string>(), StringComparison.Ordinal));
        Assert.Equal(popped, line["pl"]!.AsArray().Sum(winner => winner!["winAmt"]!.GetValue<long>()));
    }

    /// <summary>A chat line of the table, under its writer's id, the id written once (as Sicbo's and Baccarat's).</summary>
    [Fact]
    public async Task A_chat_line_is_told_to_the_table_and_kept()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("roul007", "roulshow7");
        var token = player.Tokens.AccessToken;
        var id = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(RouletteRoom.TableNamespace);

        await client.RequestAsync("chat-message", new JsonObject
        {
            ["serviceId"] = "chat-service", ["token"] = token, ["chatServiceId"] = "3959", ["groupId"] = RouletteRoom.TableId, ["content"] = id + ":::Đỏ thôi",
        });
        var line = await client.NextAsync(m => m.Event == "chat-message", Ct);
        Assert.Equal(id + ":::Đỏ thôi", line.Data["content"]!.GetValue<string>());
        Assert.Equal("roulshow7", line.Data["senderName"]!.GetValue<string>());
        Assert.Equal(RouletteRoom.TableId, line.Data["groupId"]!.GetValue<string>());

        await client.RequestAsync("get-chat-history", new JsonObject
        {
            ["serviceId"] = "chat-service", ["token"] = token, ["chatServiceId"] = "3959", ["groupId"] = RouletteRoom.TableId, ["numberRecord"] = 40,
        });
        var history = await client.NextAsync(m => m.Event == "chat-history", Ct);
        Assert.Contains(id + ":::Đỏ thôi", history.Data["listMessageChat"]!.AsArray().Select(row => row!["content"]!.GetValue<string>()));
    }

    private static Task<long> BalanceAsync(RouletteHost host, long playerId) =>
        host.Db.Ledger.ReadPlayerBalancesAsync([playerId], Ct).ContinueWith(read => Assert.Single(read.Result).Gold, Ct, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    /// <summary>The statistics popups' call, with no token, as they ask it.</summary>
    private static async Task<JsonNode> StatisticAsync(HttpClient http)
    {
        using var answer = await http.GetAsync("/cc30/history/getStatisticHistoryFull?gameId=ktrng_3959&tableId=3959000001&sizes=50-100-150&latestSize=100", Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!["data"]!;
    }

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
        await client.RequestAsync("glt", new JsonObject { ["serviceId"] = "3959", ["token"] = token, ["commandId"] = commandId });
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

    private static JsonObject Bet(string token, string gn, long idx, JsonArray stakes, string commandId) => new()
    {
        ["serviceId"] = "3959",
        ["bettingDetails"] = stakes.DeepClone(),
        ["reqType"] = 1,
        ["token"] = token,
        ["gn"] = gn,
        ["idx"] = idx,
        ["commandId"] = commandId,
    };

    private static JsonObject Cancel(string token, string gn, string commandId) => new()
    {
        ["serviceId"] = "3959",
        ["token"] = token,
        ["gn"] = gn,
        ["commandId"] = commandId,
    };

    /// <summary>Joins Roulette — asked again while the host has no round to show yet (it answers "maintenance" then).</summary>
    private static async Task<JsonObject> JoinAsync(Cc30Client client, string token)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var commandId = "j-" + attempt.ToString(CultureInfo.InvariantCulture);
            await client.RequestAsync("client-join-game-request", new JsonObject
            {
                ["serviceId"] = "3959", ["token"] = token, ["env"] = 0, ["lang"] = "vi", ["commandId"] = commandId,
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

    /// <param name="open">The game's switch opened for the test; it comes in closed from its migration, and then no round is played.</param>
    /// <param name="virtualTable">The virtual table on (Roulette:Bots:Enabled): off by default.</param>
    /// <param name="botChat">Its chat on too.</param>
    /// <param name="jackpot">The game's jackpot on: it runs only with sign-up closed.</param>
    /// <param name="crowdNames">When above 0, the crowd's names split for that many (Crowd:Uses naming the game's seats and guests, each name in its place for its whole stint).</param>
    private async Task<RouletteHost> HostAsync(bool signUpClosed = false, bool open = true, bool virtualTable = false, bool botChat = false, int crowdNames = 0, bool jackpot = false)
    {
        var db = await fixture.CreateDatabaseAsync();
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(427, open: true, "the tests", "open for the tests", Ct));
        }

        return new RouletteHost(db, signUpClosed, virtualTable, botChat, crowdNames, jackpot);
    }

    /// <summary>The real game host on an in-memory server and a fresh database, Roulette on the short schedule.</summary>
    private sealed class RouletteHost : WebApplicationFactory<Program>
    {
        private readonly bool _signUpClosed;
        private readonly bool _virtualTable;
        private readonly bool _botChat;
        private readonly int _crowdNames;
        private readonly bool _jackpot;

        public RouletteHost(TestDatabase db, bool signUpClosed, bool virtualTable, bool botChat, int crowdNames, bool jackpot)
        {
            _jackpot = jackpot;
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-roul", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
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

            if (_jackpot)
            {
                builder.UseSetting("Jackpot:Games:427:Enabled", "true");
            }

            if (_virtualTable)
            {
                builder.UseSetting(RouletteBotOptions.EnabledKey, "true");
                builder.UseSetting(RouletteBotOptions.ChatEnabledKey, _botChat ? "true" : "false");
            }

            if (_crowdNames > 0)
            {
                // Two fifths of the names in the game's seats, two fifths among its guests at the audience's peak, each for its whole stint: of 40, ~16 candidates at any hour.
                var place = $"{CrowdUses.UsesKey}:{RouletteOptions.ThreeD.GameId}";
                var size = (_crowdNames * 2 / 5).ToString(CultureInfo.InvariantCulture);
                var stay = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture);
                builder.UseSetting(CrowdUses.ReserveKey, _crowdNames.ToString(CultureInfo.InvariantCulture));
                builder.UseSetting($"{place}:Seats:Size", size);
                builder.UseSetting($"{place}:Seats:StayMinutes", stay);
                builder.UseSetting($"{place}:Guests:Size", size);
                builder.UseSetting($"{place}:Guests:StayMinutes", stay);
            }

            builder.ConfigureServices(services => services.AddSingleton(RouletteOptions.ThreeD with { Schedule = Short }));
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
