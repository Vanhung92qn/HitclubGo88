using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Games.Keno;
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
using Platform.GameHost.Games.Keno;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Keno;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Keno end to end — the real game host pipeline beside Sicbo, Baccarat and Roulette on the one cc30 socket path, a real database, the socket spoken
/// as the client speaks it (docs/HOP-DONG-KENO.md §3–7): rounds on a short schedule, a join, side bets (a ticket's entry among them skipped), a
/// ticket order and the same tickets again, no ball before phase 3, the player's tickets marked in <c>pse</c>, the ledger after <c>pfe</c>; the
/// catch-up in phase 3; the REST calls, the two shared with Roulette routed by their id.
/// </summary>
public sealed class KenoGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    private const string Er = "2|2:16.5,3|2:3;3:45,4|2:1.5;3:9;4:120,5|3:6;4:35;5:400,6|4:23;5:200,7|4:15;5:30;6:200;7:2000,8|5:38;6:300;7:2000";

    /// <summary>A round of 12.5 s: the approved phases, shortened, betting kept long enough for a slow host to bet and buy in it.</summary>
    private static readonly RoundSchedule Short = new(
        start: TimeSpan.FromSeconds(1),
        betting: TimeSpan.FromSeconds(6),
        locked: TimeSpan.FromMilliseconds(500),
        showing: TimeSpan.FromSeconds(3),
        finish: TimeSpan.FromSeconds(2));

    /// <summary>The numbers of the two tickets the first test buys.</summary>
    private static readonly int[] FirstTicket = [3, 7];

    private static readonly int[] SecondTicket = [1, 2, 3];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The whole way, the balls the table was told checked against the ledger: side bets, tickets, the same tickets again, the end, the REST.</summary>
    [Fact]
    public async Task A_player_bets_buys_tickets_and_is_paid_as_the_frames_tell_and_no_ball_comes_before_phase_3()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("keno001", "kenoshow1");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);

        var nlr = await JoinAsync(client, token);
        Assert.Equal(KenoRoom.TableId, nlr["userInfo"]!["tableId"]!.GetValue<string>());
        Assert.Equal("presence-3995", nlr["gc"]!.GetValue<string>());
        Assert.Equal(Grant, nlr[player.PlayerId.ToString(CultureInfo.InvariantCulture)]!["mn"]!.GetValue<long>());
        var table = nlr[KenoRoom.TableId]!;
        Assert.Equal("1,5,10,50,100,500,1000,5000,10000,50000", table["rob"]!.GetValue<string>());
        Assert.Equal("10,50,100,500,1000", table["ron"]!.GetValue<string>());
        Assert.Equal(Er, table["er"]!.GetValue<string>());
        Assert.StartsWith("1|1:1.95,2|1:1.95,3|1:78,", table["gr"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.EndsWith(",20:500000000,21:10000000", table["mxa"]!.GetValue<string>(), StringComparison.Ordinal);

        await client.OpenChannelAsync(KenoRoom.TableNamespace);
        var betting = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct);
        var gn = betting.Data["gn"]!.GetValue<string>();

        // Tài and Lẻ, with a ticket's entry the client keeps beside the gates: skipped, the gates taken.
        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, Stakes(("1", 2_000), ("11", 1_000), ("ticket_1", 10_000)), "b-1"));
        var cbr = await client.NextAsync(m => m.Event == "cbr", Ct);
        Assert.Equal("b-1", cbr.Data["cId"]!.GetValue<string>());
        Assert.Equal("1:20,11:10", cbr.Data["pbd"]!.GetValue<string>());
        Assert.Equal(3_000, cbr.Data["ttb"]!.GetValue<long>());
        Assert.Null(cbr.Data["bn"]);

        // Two tickets in one command — the second's numbers as strings, as a rebuy sends them —; the answer carries the side stakes too.
        await client.RequestAsync("bet-number-request", Tickets(token, gn, "t-1", (1, 10_000, [3, 7], true), (2, 10_000, ["1", "2", "3"], false)));
        var bought = await client.NextAsync(m => m.Event == "cbr", Ct);
        Assert.Equal("t-1", bought.Data["cId"]!.GetValue<string>());
        Assert.Equal("1|3,7|100;2|1,2,3|100", bought.Data["bn"]!.GetValue<string>());
        Assert.Equal("1:20,11:10", bought.Data["pbd"]!.GetValue<string>());
        Assert.Equal(23_000, bought.Data["ttb"]!.GetValue<long>());
        Assert.Equal(Grant - 23_000, bought.Data["mn"]!.GetValue<long>());

        // The same tickets again under another command: answered as bought, nothing taken.
        await client.RequestAsync("bet-number-request", Tickets(token, gn, "t-2", (1, 10_000, [7, 3], true), (2, 10_000, [1, 2, 3], false)));
        var again = await client.NextAsync(m => m.Event == "cbr", Ct);
        Assert.Equal("t-2", again.Data["cId"]!.GetValue<string>());
        Assert.Equal("1|3,7|100;2|1,2,3|100", again.Data["bn"]!.GetValue<string>());
        Assert.Equal(Grant - 23_000, await BalanceAsync(host, player.PlayerId));

        // Nothing of the balls until phase 3.
        var locked = await client.NextAsync(m => m.Event is "pse" or "pfe" || (m.Event == "tsu" && Phase(m.Data) == 2), Ct);
        Assert.Equal("tsu", locked.Event);
        Assert.Null(locked.Data["br"]);
        Assert.Null(locked.Data["gwr"]);
        var pse = await client.NextAsync(m => m.Event is "pse" or "pfe", Ct);
        Assert.Equal("pse", pse.Event);
        Assert.Equal(gn, pse.Data["gn"]!.GetValue<string>());
        var br = pse.Data["br"]!.GetValue<string>().Split(':');
        var draw = Draw.Of(br[0].Split(',').Select(ball => int.Parse(ball, CultureInfo.InvariantCulture)));
        Assert.Equal(draw.Total.ToString(CultureInfo.InvariantCulture), br[1]);
        Assert.Equal(string.Join(',', Gates.Winning(draw)), pse.Data["gwr"]!.GetValue<string>());
        Assert.Equal(
            $"1|{string.Join(',', FirstTicket.Where(draw.Contains))}|2;2|{string.Join(',', SecondTicket.Where(draw.Contains))}|2",
            pse.Data["bnw"]!.GetValue<string>());

        var pfe = await client.NextAsync(m => m.Event == "pfe", Ct);
        var outcome = RoundRules.Settle(
            draw,
            [new PlacedBet(1, player.PlayerId, 1, 2_000), new PlacedBet(2, player.PlayerId, 11, 1_000)],
            [new PlacedTicket(1, player.PlayerId, 1, [3, 7], 10_000), new PlacedTicket(2, player.PlayerId, 2, [1, 2, 3], 10_000)]);
        Assert.Equal(outcome.TotalReturned, pfe.Data["wam"]!.GetValue<long>());
        Assert.Equal(0, pfe.Data["tam"]!.GetValue<long>());
        Assert.Equal(Grant - 23_000 + outcome.TotalReturned, await BalanceAsync(host, player.PlayerId));

        // The REST of a settled round: the player's history, the saved set, the statistics.
        using var http = host.CreateClient();
        var history = await GetAsync(http, "/cc30/history/getUserHistory?gameId=ktrng_3995&size=1&curPage=1", token);
        var line = history["data"]!["resultList"]![0]!;
        Assert.Equal(gn, line["gameNum"]!.GetValue<string>());
        Assert.Equal(["big", "odd"], line["items"]!.AsArray().Select(item => item!["code"]!.GetValue<string>()));
        Assert.Equal(["3,7", "1,2,3"], line["numbers"]!.AsArray().Select(item => item!["num"]!.GetValue<string>()));
        Assert.Equal(outcome.TotalReturned - 23_000, line["gain"]!.GetValue<long>());
        Assert.Equal(draw.Rising.Select(ball => ball.ToString(CultureInfo.InvariantCulture)), line["result"]![0]!["facesList"]!.AsArray().Select(face => face!.GetValue<string>()));
        Assert.Equal(1, history["data"]!["curPage"]!.GetValue<int>());

        var saved = await PostAsync(http, "/cc30/action/3995/getSaveNumbers", "{}", token);
        var set = Assert.Single(saved["data"]!["numbers"]!.AsArray());
        Assert.Equal("3,7", set!["num"]!.GetValue<string>());
        Assert.Equal(string.Join(',', FirstTicket.Where(draw.Contains)), set["matchNum"]!.GetValue<string>());

        var statistic = await GetAsync(http, "/cc30/history/getStatisticHistoryFull?gameId=ktrng_3995&sizes=50-100-150&tableId=3995000001&latestSize=100", token: null);
        Assert.Equal($"{Gates.TaiXiuCode(draw)},{(draw.Total % 2 == 0 ? 10 : 11)}", statistic["data"]!["latestRsList"]![0]!.GetValue<string>());
        Assert.Equal(3, statistic["data"]!["statistic"]!.AsArray().Count);
        Assert.Equal(40, statistic["data"]!["statistic"]![0]!["numbers"]!.AsArray().Count);
    }

    /// <summary>
    /// The virtual table (docs/THIET-KE-KENO.md §4.14) shown to a real socket and written nowhere: crowd names (kind 3) in the seats, the richest first,
    /// a count above them; the crowd's chips under "a" in every tbr, whole thousands; the crowd's tickets on the "soi số" boxes beside the player's;
    /// the lock's tbd with the player's money and the crowd's; the end with the crowd's wins under "a". Then the database holds the player's rows
    /// alone: its bet, its ticket, its round, the round's gates its stake alone, and no ledger entry on any name's account but its sign-up grant.
    /// </summary>
    [Fact]
    public async Task The_virtual_table_is_shown_to_the_player_and_the_database_holds_only_the_players_own()
    {
        const int Names = 40;
        await using var host = await HostAsync(virtualTable: true, crowdNames: Names);
        // Before the host starts: the names are read when it does. A crowd name holds no wallet on production; here they are signed-up players made
        // kind 3, so that an entry on a name's account would show.
        var names = new List<long>();
        for (var i = 1; i <= Names; i++)
        {
            names.Add((await host.SignUpAsync($"kenocrowd{i:00}", $"kenocrowdshow{i:00}")).PlayerId);
        }

        await using (var kind = host.Db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id IN ({string.Join(',', names)})"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        var player = await host.SignUpAsync("keno008", "kenoshow8");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(KenoRoom.TableNamespace);

        // A round from its start: seven seats, names or the player, the richest first; a count above the people at the table.
        var id = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        var start = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 0, Ct);
        var seats = start.Data["ps"]!.GetValue<string>().Split(',').Select(seat => seat.Split(':')).ToList();
        Assert.Equal(KenoRoom.SeatCount, seats.Count);
        var seatMoney = seats.Select(seat => decimal.Parse(seat[3], CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(seatMoney.OrderByDescending(amount => amount), seatMoney);
        Assert.All(seats.Where(seat => seat[0] != id), seat => Assert.Contains(long.Parse(seat[0], CultureInfo.InvariantCulture), names));
        Assert.True(start.Data["cp"]!.GetValue<int>() > KenoRoom.SeatCount, "the count holds the guests and the audience");

        var gn = start.Data["gn"]!.GetValue<string>();
        await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1 && m.Data["gn"]!.GetValue<string>() == gn, Ct);
        await client.RequestAsync("client-betting-request", Bet(token, gn, 1, Stakes(("1", 10_000)), "v-1"));
        await client.NextAsync(m => m.Event == "cbr", Ct);
        await client.RequestAsync("bet-number-request", Tickets(token, gn, "v-t", (1, 10_000, [1, 2, 3, 4, 5, 6], false)));
        await client.NextAsync(m => m.Event == "cbr" && m.Data["cId"]!.GetValue<string>() == "v-t", Ct);

        // Every tbr until the lock: the crowd's chips under "a", whole thousands (hundredths on the wire); the boxes counting more sixes than the player's one.
        var crowdGates = new HashSet<int>();
        var mostSixes = 0;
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
                    Assert.Equal(0m, decimal.Parse(gate.Split(':')[1], CultureInfo.InvariantCulture) % 10);
                }
            }

            if (frame.Data["hn"] is { } hn)
            {
                mostSixes = Math.Max(mostSixes, int.Parse(hn.GetValue<string>().Split('|')[0].Split(':')[1], CultureInfo.InvariantCulture));
            }
        }

        Assert.Contains(1, crowdGates);
        Assert.Contains(10, crowdGates);
        Assert.True(mostSixes > 1, $"the boxes counted {mostSixes} tickets of six");
        // The lock's tbd: every frame of the virtual table counted; the player's money on Tài beside the crowd's.
        var money = locked["tbd"]!.GetValue<string>().Split(',').ToDictionary(
            gate => int.Parse(gate.Split(':')[0], CultureInfo.InvariantCulture), gate => decimal.Parse(gate.Split(':')[1], CultureInfo.InvariantCulture) * 100);
        Assert.True(money[1] > 10_000, "the table holds the player's money and the virtual table's");

        // The end: Chẵn or Lẻ wins every round, and the crowd is on both: its wins fly under "a".
        var pfe = await client.NextAsync(m => m.Event == "pfe" && m.Data["gn"]!.GetValue<string>() == gn, Ct);
        Assert.Contains(pfe.Data["prd"]!.GetValue<string>().Split(','), entry => entry.StartsWith("a:", StringComparison.Ordinal));

        // The player's rows alone: its bet, its ticket, its round; the round's gates its stake alone; no entry on a name's account but its sign-up grant.
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_bet WHERE player_id <> {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_ticket WHERE player_id <> {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_round_player WHERE player_id <> {player.PlayerId}"));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_ticket WHERE player_id = {player.PlayerId}"));
        var round = await host.Db.ScalarAsync<long>($"SELECT round_id FROM game.keno_bet WHERE player_id = {player.PlayerId} LIMIT 1");
        Assert.Equal(10_000L, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(stake), 0)::bigint FROM game.keno_round_gate WHERE round_id = {round}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.keno_round_gate WHERE round_id <> {round}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(
            $"""
            SELECT count(*)
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id
              JOIN ledger."transaction" AS t ON t.id = e.transaction_id
             WHERE a.kind IN ({string.Join(',', new[] { AccountKind.PlayerMain, AccountKind.PlayerSafe, AccountKind.PlayerTableStack }.Select(kind => (short)kind))})
               AND a.owner_id IN ({string.Join(',', names)})
               AND (t.kind <> {(short)TransactionKind.CoinIssue} OR t.reference_kind = {LedgerReferenceKind.KenoRound})
            """));
    }

    /// <summary>
    /// The jackpots on (docs/THIET-KE-KENO.md §4.15): the two meters at the join; an operator's JP6 ask, laid at the close on the player's six-number ticket —
    /// all its numbers among the balls, its <c>jpd</c> on <c>pse</c> —; <c>pfe</c> with the player's share and numbers, the notice, the JP6 meter back at its
    /// seed; the share on the balance, paid by the house before the settlement; the jackpot's history: a MAJOR row, the player's own share marked.
    /// </summary>
    [Fact]
    public async Task An_operators_JP6_ask_pops_on_the_players_ticket_and_the_share_reaches_its_balance()
    {
        await using var host = await HostAsync(jackpot: true);
        var player = await host.SignUpAsync("keno010", "kenoshow10");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        var nlr = await JoinAsync(client, token);
        Assert.Equal("6:50000000,8:500000000", nlr[KenoRoom.TableId]!["ja"]!.GetValue<string>());
        await client.OpenChannelAsync(KenoRoom.TableNamespace);

        // A round from its start, then its betting.
        var start = await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 0, Ct);
        var gn = start.Data["gn"]!.GetValue<string>();
        Assert.Equal("6:50000000,8:500000000", start.Data["ja"]!.GetValue<string>());
        await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1 && m.Data["gn"]!.GetValue<string>() == gn, Ct);
        await client.RequestAsync("bet-number-request", Tickets(token, gn, "jp-t", (1, 10_000, [1, 2, 3, 4, 5, 6], false)));
        await client.NextAsync(m => m.Event == "cbr" && m.Data["cId"]!.GetValue<string>() == "jp-t", Ct);
        var asked = await new KenoJackpotAsker(host.Db.App).AskAsync(415, 6, "the tests", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);

        // The balls hold the six: the ticket shows its jackpot as they fall.
        var pse = await client.NextAsync(m => m.Event == "pse" && m.Data["gn"]!.GetValue<string>() == gn, Ct);
        var draw = Draw.Of(pse.Data["br"]!.GetValue<string>().Split(':')[0].Split(',').Select(ball => int.Parse(ball, CultureInfo.InvariantCulture)));
        Assert.All([1, 2, 3, 4, 5, 6], number => Assert.True(draw.Contains(number)));
        Assert.Equal("1:6", pse.Data["jpd"]!.GetValue<string>());

        // The pool: the seed and 100 basis points of the round's one six-number ticket — all of it the player's.
        const long Pop = 50_000_000 + 100;
        var pfe = await client.NextAsync(m => m.Event == "pfe" && m.Data["gn"]!.GetValue<string>() == gn, Ct);
        Assert.Equal("6:500001", pfe.Data["jpw"]!.GetValue<string>());
        Assert.Equal("1,2,3,4,5,6", pfe.Data["jpn"]!.GetValue<string>());
        Assert.Equal($"6|kenoshow10:500001:{KenoRoom.AvatarOf(player.PlayerId)}", pfe.Data["jpp"]!.GetValue<string>());
        Assert.Equal("6:50000000,8:500000000", pfe.Data["ja"]!.GetValue<string>());
        Assert.Equal(0, pfe.Data["wam"]!.GetValue<long>());
        Assert.Equal(Grant - 10_000 + Pop, await BalanceAsync(host, player.PlayerId));

        using var http = host.CreateClient();
        var history = await GetAsync(http, "/cc30/jackpothistory/rng?serviceId=ktrng_3995&from=0&size=4&type=GRAND-MAJOR", token);
        Assert.Equal(1, history["total"]!.GetValue<long>());
        var line = history["data"]![0]!;
        Assert.Equal((gn, Pop, "MAJOR"), (line["gn"]!.GetValue<string>(), line["jpAmt"]!.GetValue<long>(), line["jpType"]!.GetValue<string>()));
        Assert.Equal(draw.ToString(), line["extDt"]!["result"]!.GetValue<string>());
        var winner = Assert.Single(line["pl"]!.AsArray())!;
        Assert.Equal(("kenoshow10", Pop, true, "1,2,3,4,5,6"), (winner["dn"]!.GetValue<string>(), winner["winAmt"]!.GetValue<long>(), winner["isCU"]!.GetValue<bool>(), winner["extDt"]!["betNumbers"]![0]!.GetValue<string>()));
    }

    /// <summary>A ticket the rules do not allow, and an index bought as another ticket: <c>ep 0031</c> under the command, nothing taken.</summary>
    [Fact]
    public async Task A_ticket_order_refused_is_answered_0031_and_takes_nothing()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("keno002", "kenoshow2");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(KenoRoom.TableNamespace);
        var gn = (await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct)).Data["gn"]!.GetValue<string>();

        await client.RequestAsync("bet-number-request", Tickets(token, gn, "t-1", (1, 10_000, [5], false)));
        var malformed = await client.NextAsync(m => m.Event is "cbr" or "ep", Ct);
        await client.RequestAsync("bet-number-request", Tickets(token, gn, "t-2", (1, 10_000, [5, 6], false)));
        var bought = await client.NextAsync(m => m.Event is "cbr" or "ep", Ct);
        await client.RequestAsync("bet-number-request", Tickets(token, gn, "t-3", (1, 10_000, [8, 9], false)));
        var taken = await client.NextAsync(m => m.Event is "cbr" or "ep", Ct);

        Assert.Equal(("ep", "0031", "t-1"), Refusal(malformed));
        Assert.Equal("cbr", bought.Event);
        Assert.Equal(("ep", "0031", "t-3"), Refusal(taken));
        Assert.Equal(Grant - 10_000, await BalanceAsync(host, player.PlayerId));
    }

    /// <summary>A glt in phase 3 (the client's catch-up after a panic): the player's row carries the balls and its tickets' marks, the table phase 3.</summary>
    [Fact]
    public async Task A_catch_up_in_phase_3_carries_the_balls_and_the_tickets_marks()
    {
        await using var host = await HostAsync();
        var player = await host.SignUpAsync("keno003", "kenoshow3");
        var token = player.Tokens.AccessToken;
        await using var client = await host.ConnectAsync(token);
        await JoinAsync(client, token);
        await client.OpenChannelAsync(KenoRoom.TableNamespace);
        var gn = (await client.NextAsync(m => m.Event == "tsu" && Phase(m.Data) == 1, Ct)).Data["gn"]!.GetValue<string>();
        await client.RequestAsync("bet-number-request", Tickets(token, gn, "t-1", (1, 10_000, [4, 5, 6], false)));
        await client.NextAsync(m => m.Event == "cbr", Ct);
        await client.NextAsync(m => m.Event == "pse", Ct);

        await client.RequestAsync("glt", new JsonObject { ["serviceId"] = "3995", ["token"] = token, ["commandId"] = "g-1" });
        var mst = (await client.NextAsync(m => m.Event == "mst", Ct)).Data;

        var row = mst[player.PlayerId.ToString(CultureInfo.InvariantCulture)]!;
        Assert.StartsWith("3:", mst[KenoRoom.TableId]!["cs"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.StartsWith("3:", row["cs"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.NotNull(row["br"]);
        Assert.StartsWith("1|", row["bnw"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("1|4,5,6|100", row["bn"]!.GetValue<string>());
        Assert.Null(mst[KenoRoom.TableId]!["br"]);
    }

    /// <summary>
    /// The two paths Roulette's popups call too, each game's by its id (docs/THIET-KE-KENO.md §3.1b): both jackpot histories ask for a token — Keno's
    /// marks the caller's own share (isCU; PopupHistoryJP3995.ts sends it, includeToken) — and Keno's has no pop yet; an id no game serves is answered
    /// empty. Mutation: routed by the wrong parameter, Keno's statistics come back empty and Roulette's jackpot history answers without a token.
    /// </summary>
    [Fact]
    public async Task The_shared_paths_answer_each_game_by_its_id()
    {
        await using var host = await HostAsync();
        using var http = host.CreateClient();

        using (var roulette = await http.GetAsync("/cc30/jackpothistory/rng?serviceId=ktrng_3959&from=0&size=5&type=GRAND", Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, roulette.StatusCode);
        }

        using (var anonymous = await http.GetAsync("/cc30/jackpothistory/rng?serviceId=ktrng_3995&from=0&size=4&type=GRAND-MAJOR", Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        var player = await host.SignUpAsync("keno011", "kenoshow11");
        var keno = await GetAsync(http, "/cc30/jackpothistory/rng?serviceId=ktrng_3995&from=0&size=4&type=GRAND-MAJOR", player.Tokens.AccessToken);
        Assert.Equal("""{"total":0,"data":[]}""", keno.ToJsonString());
        var unknown = await GetAsync(http, "/cc30/jackpothistory/rng?serviceId=ktrng_1&from=0&size=4", token: null);
        Assert.Equal("""{"total":0,"data":[]}""", unknown.ToJsonString());

        var rouletteStatistics = await GetAsync(http, "/cc30/history/getStatisticHistoryFull?gameId=ktrng_3959&tableId=3959000001&sizes=50-100-150&latestSize=100", token: null);
        Assert.NotNull(rouletteStatistics["data"]!["statistic"]);
        var nobody = await GetAsync(http, "/cc30/history/getStatisticHistoryFull?gameId=ktrng_1", token: null);
        Assert.Equal("""{"data":{}}""", nobody.ToJsonString());
    }

    private static (string Event, string? Code, string? CommandId) Refusal(Cc30Message message)
    {
        if (message.Event != "ep")
        {
            return (message.Event, null, null);
        }

        var last = message.Payload.AsArray()[^1]!;
        return ("ep", last["code"]?.GetValue<string>(), last["commandId"]?.GetValue<string>());
    }

    private static async Task<JsonNode> GetAsync(HttpClient http, string path, string? token)
    {
        using var ask = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null)
        {
            ask.Headers.TryAddWithoutValidation("Authorization", token);
        }

        using var answer = await http.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!;
    }

    private static async Task<JsonNode> PostAsync(HttpClient http, string path, string body, string token)
    {
        using var ask = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        ask.Headers.TryAddWithoutValidation("Authorization", token);
        using var answer = await http.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!;
    }

    private static Task<long> BalanceAsync(KenoHost host, long playerId) =>
        host.Db.Ledger.ReadPlayerBalancesAsync([playerId], Ct).ContinueWith(read => Assert.Single(read.Result).Gold, Ct, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    private static int Phase(JsonObject data) => int.Parse(data["cs"]!.GetValue<string>().Split(':')[0], CultureInfo.InvariantCulture);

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
        ["serviceId"] = "3995",
        ["bettingDetails"] = stakes.DeepClone(),
        ["reqType"] = 1,
        ["token"] = token,
        ["gn"] = gn,
        ["idx"] = idx,
        ["commandId"] = commandId,
    };

    /// <summary>A <c>bet-number-request</c> as GameState3995.ts:153-178 sends it: {serviceId, bettingDetails [{index, betAmount, numbers, save}], token, gn, commandId}.</summary>
    private static JsonObject Tickets(string token, string gn, string commandId, params (int Index, long Amount, JsonArray Numbers, bool Save)[] tickets)
    {
        var details = new JsonArray();
        foreach (var (index, amount, numbers, save) in tickets)
        {
            details.Add(new JsonObject { ["index"] = index, ["betAmount"] = amount, ["numbers"] = numbers.DeepClone(), ["save"] = save });
        }

        return new JsonObject { ["serviceId"] = "3995", ["bettingDetails"] = details, ["token"] = token, ["gn"] = gn, ["commandId"] = commandId };
    }

    /// <summary>Joins Keno — asked again while the host has no round to show yet (it answers "maintenance" then).</summary>
    private static async Task<JsonObject> JoinAsync(Cc30Client client, string token)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var commandId = "j-" + attempt.ToString(CultureInfo.InvariantCulture);
            await client.RequestAsync("client-join-game-request", new JsonObject
            {
                ["serviceId"] = "3995", ["token"] = token, ["env"] = 0, ["lang"] = "vi", ["commandId"] = commandId,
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

    /// <param name="virtualTable">The virtual table on (Keno:Bots:Enabled): off by default.</param>
    /// <param name="crowdNames">When above 0, the crowd's names split for that many (Crowd:Uses naming the game's seats and guests, each name in its place for its whole stint).</param>
    /// <param name="jackpot">The jackpots JP6 / JP8 on: the game's switch (Jackpot:Games:415:Enabled) and public sign-up closed — the lab's.</param>
    private async Task<KenoHost> HostAsync(bool virtualTable = false, int crowdNames = 0, bool jackpot = false)
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(415, open: true, "the tests", "open for the tests", Ct));
        return new KenoHost(db, virtualTable, crowdNames, jackpot);
    }

    /// <summary>The real game host on an in-memory server and a fresh database, Keno on the short schedule.</summary>
    private sealed class KenoHost : WebApplicationFactory<Program>
    {
        private readonly bool _virtualTable;
        private readonly int _crowdNames;
        private readonly bool _jackpot;

        public KenoHost(TestDatabase db, bool virtualTable = false, int crowdNames = 0, bool jackpot = false)
        {
            Db = db;
            _virtualTable = virtualTable;
            _crowdNames = crowdNames;
            _jackpot = jackpot;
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
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-keno", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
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
            if (_jackpot)
            {
                builder.UseSetting(Platform.Infrastructure.Identity.IdentityOptions.RegistrationOpenKey, "false");
                builder.UseSetting("Jackpot:Games:415:Enabled", "true");
            }

            if (_virtualTable)
            {
                builder.UseSetting(KenoBotOptions.EnabledKey, "true");
                builder.UseSetting(KenoBotOptions.ChatEnabledKey, "false");
            }

            if (_crowdNames > 0)
            {
                // Two fifths of the names in the game's seats, two fifths among its guests at the audience's peak, each for its whole stint: of 40, ~16 candidates at any hour.
                var place = $"{CrowdUses.UsesKey}:{KenoOptions.Approved.GameId}";
                var size = (_crowdNames * 2 / 5).ToString(CultureInfo.InvariantCulture);
                var stay = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture);
                builder.UseSetting(CrowdUses.ReserveKey, _crowdNames.ToString(CultureInfo.InvariantCulture));
                builder.UseSetting($"{place}:Seats:Size", size);
                builder.UseSetting($"{place}:Seats:StayMinutes", stay);
                builder.UseSetting($"{place}:Guests:Size", size);
                builder.UseSetting($"{place}:Guests:StayMinutes", stay);
            }

            builder.ConfigureServices(services => services.AddSingleton(KenoOptions.Approved with { Schedule = Short }));
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
