using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Keno.TwentyOfEighty;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Keno.TwentyOfEighty;

namespace Platform.GameHost.Tests;

/// <summary>
/// Keno 2415 on a generation-B host (docs/cong/go88/HOP-DONG-KENO.md §4–§5), through its routes as the client calls them — POST, a JSON body,
/// the session in <c>X-TOKEN</c> — and its socket. The rounds are moved by the test's own store over the host's database (the host's driver
/// taken out), so a phase is a step of the test: the balls of a round closed and not yet settled never reach the wire (§3.4); once settled
/// they do, as numbers, its bets told by a STRING status. One test lets the host's own driver play the rounds, on a short schedule.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private static readonly int[] KenoFirstTwenty = [.. Enumerable.Range(1, 20)];

    /// <summary>A first attempt whose answer was lost, then its resend by the ledger's key.</summary>
    private static readonly string[] KenoFirstThenAgain = ["first", "again"];

    [Fact]
    public async Task Keno_2415_tells_the_table_takes_bets_and_publishes_a_rounds_balls_only_once_it_is_settled()
    {
        await using var host = await KenoTwentyOfEightyHostAsync(driven: false);
        var world = await KenoTwentyOfEightyWorld.CreateAsync(host.Db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await host.SignUpAsync("keno80a1", "kenoshow80a");
        using var http = KenoClient(host, player.Tokens.RefreshToken);
        var narrator = host.Services.GetRequiredService<KenoTwentyOfEightyNarrator>();
        using var page = await host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, KenoTwentyOfEightyRoutes.Socket), Ct);
        await page.SendAsync("""{"connect":"1"}"""u8.ToArray(), WebSocketMessageType.Text, true, Ct);
        await EventuallyAsync(() => narrator.Primed && narrator.Count == 1);

        // A round opens: the socket is told, its rates and times, no ball.
        var round = await world.OpenAsync(lease, Ct);
        var created = await ReceiveKenoAsync(page, "created_game");
        Assert.Equal(round.Id, created["round"]!["id"]!.GetValue<long>());
        Assert.Equal(1.92m, created["odds"]!["big"]!.GetValue<decimal>());
        Assert.Equal(3.8m, created["odds"]!["small_even"]!.GetValue<decimal>());
        Assert.DoesNotContain("\"no1\"", created.ToJsonString(), StringComparison.Ordinal);

        // user/auth: the login as the session, the wallet in whole K, the one table.
        var (status, auth) = await KenoPostAsync(http, "/keno/user/auth", new JsonObject { ["operator_id"] = 2000, ["token"] = player.Tokens.Signature });
        Assert.Equal(HttpStatusCode.OK, status);
        var session = auth["data"]!["session_id"]!.GetValue<string>();
        Assert.Equal(10_000, auth["data"]!["balance"]!.GetValue<long>());
        Assert.Equal(player.PlayerId, auth["data"]!["member_id"]!.GetValue<long>());
        var table = Assert.Single(auth["data"]!["tables"]!.AsArray())!;
        Assert.Equal((1, "Quick Keno 1", 38, 3, 2, 30, 73), (
            table["id"]!.GetValue<int>(), table["name"]!.GetValue<string>(), table["time_bet"]!.GetValue<int>(), table["time_stop_bet"]!.GetValue<int>(),
            table["time_display_ball"]!.GetValue<int>(), table["time_create_game"]!.GetValue<int>(), table["time_schedule"]!.GetValue<int>()));
        var calendar = host.Services.GetRequiredService<BusinessCalendar>();
        Assert.Equal(KenoTwentyOfEightyBodies.Time(round.SettlesAt, calendar), table["next_time"]!.GetValue<string>());

        // odds: the open round.
        (status, var odds) = await KenoPostAsync(http, "/keno/odds", new JsonObject { ["operator_id"] = 2000, ["table_id"] = 1 });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(round.Id, odds["data"]!["round"]!["id"]!.GetValue<long>());
        Assert.Equal(round.Counter.ToString(CultureInfo.InvariantCulture), odds["data"]!["round"]!["name"]!.GetValue<string>());

        // Three bets: big 10 K, small 20 K, up 5 K — each taken after its COMMIT, the stake in K, the rate the gate's.
        foreach (var (gate, amount, rate) in new[] { ("big", 10, 1.92m), ("small", 20, 1.92m), ("up", 5, 2.41m) })
        {
            (status, var taken) = await KenoPostAsync(http, "/keno/bet", KenoBet(session, round.Id, gate, amount, rate));
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal((gate, (decimal)amount, rate, round.Id), (
                taken["data"]!["bet_type"]!.GetValue<string>(), taken["data"]!["amount"]!.GetValue<decimal>(), taken["data"]!["rate"]!.GetValue<decimal>(),
                taken["data"]!["round_id"]!.GetValue<long>()));
        }

        var accounts = host.Services.GetRequiredService<ILedgerAccounts>();
        Assert.Equal(10_000_000 - 35_000, await accounts.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // Closed, its balls drawn (1..20), not settled: no route tells one of them.
        await world.CloseAsync(lease, round.Id, Ct);
        await world.LayBallsAsync(round.Id, KenoFirstTwenty, Ct);
        await AssertKenoUnpublishedAsync(http, session, round, calendar);

        // Settled: the socket is told the result after the COMMIT; every route now tells it.
        await world.SettleAsync(lease, round.Id, Ct);
        var told = await ReceiveKenoAsync(page, "game_result");
        Assert.Equal(round.Id, told["round_id"]!.GetValue<long>());
        AssertKenoFirstTwenty(told);
        (status, var one) = await KenoPostAsync(http, "/keno/result/get", new JsonObject { ["operator_id"] = 2000, ["round_id"] = round.Id });
        Assert.Equal(HttpStatusCode.OK, status);
        AssertKenoFirstTwenty(one["data"]!.AsObject());
        Assert.Equal(told.ToJsonString(), one["data"]!.ToJsonString());

        var today = calendar.BusinessDayOf(DateTimeOffset.UtcNow);
        foreach (var (date, count) in new[] { ((string?)null, 1), ($"{today.Year}-{today.Month}-{today.Day}", 1), (today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 1), (today.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 0) })
        {
            var asked = new JsonObject { ["operator_id"] = 2000, ["q"] = new JsonObject { ["table_id"] = 1 } };
            if (date is not null)
            {
                asked["date"] = date;
            }

            (status, var page2) = await KenoPostAsync(http, "/keno/result?offset=0&limit=5", asked);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal(count, page2["total"]!.GetValue<long>());
            Assert.Equal(count, page2["data"]!.AsArray().Count);
        }

        // The day: 35 K staked; big lost 10, small won 20 × 0.92 = 18.4, up won 5 × 1.41 = 7.05 — 15.45 net.
        (status, var days) = await KenoPostAsync(http, "/keno/bet/ofday?offset=0&limit=20", new JsonObject { ["session_id"] = session });
        Assert.Equal(HttpStatusCode.OK, status);
        var day = Assert.Single(days["data"]!.AsArray())!;
        var dayId = KenoTwentyOfEightyBodies.DayId(today);
        Assert.Equal((dayId, 35m, 15.45m), (day["id"]!.GetValue<int>(), day["amount"]!.GetValue<decimal>(), day["amount_total"]!.GetValue<decimal>()));
        Assert.StartsWith(today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), day["created_date"]!.GetValue<string>(), StringComparison.Ordinal);

        (status, var detail) = await KenoPostAsync(http, $"/keno/bet/detail/{dayId}?offset=0&limit=5&reverse=false", new JsonObject { ["session_id"] = session });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(3, detail["total"]!.GetValue<long>());
        var lines = detail["data"]!.AsArray().Select(line => (
            line!["bet_type"]!.GetValue<string>(), line["status"]!.GetValue<string>(), line["amount_win"]!.GetValue<decimal>(), line["round_id2"]!.GetValue<long>(),
            line["table_name"]!.GetValue<string>())).ToList();
        Assert.Equal(
            [("big", "3", -10m, round.Counter, "Quick Keno 1"), ("small", "2", 18.4m, round.Counter, "Quick Keno 1"), ("up", "2", 7.05m, round.Counter, "Quick Keno 1")],
            lines);
        Assert.All(detail["data"]!.AsArray(), line => Assert.Equal(JsonValueKind.String, line!["status"]!.GetValueKind()));
        (status, var newest) = await KenoPostAsync(http, $"/keno/bet/detail/{dayId}?offset=0&limit=1&reverse=true", new JsonObject { ["session_id"] = session });
        Assert.Equal("up", Assert.Single(newest["data"]!.AsArray())!["bet_type"]!.GetValue<string>());

        // Paid in the ledger: 38,400 and 12,050 back.
        Assert.Equal(10_000_000 - 35_000 + 38_400 + 12_050, await accounts.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // The page leaves: the server closes the socket.
        await page.SendAsync("""{"disconnect":"1"}"""u8.ToArray(), WebSocketMessageType.Text, true, Ct);
        var buffer = new byte[1024];
        WebSocketReceiveResult last;
        do
        {
            last = await page.ReceiveAsync(buffer, Ct);
        }
        while (last.MessageType != WebSocketMessageType.Close);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, last.CloseStatus);
        await EventuallyAsync(() => narrator.Count == 0);
    }

    [Fact]
    public async Task Keno_2415_refuses_what_is_not_a_bet_of_this_session_on_the_open_round_in_the_clients_own_words()
    {
        await using var host = await KenoTwentyOfEightyHostAsync(driven: false);
        var world = await KenoTwentyOfEightyWorld.CreateAsync(host.Db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await host.SignUpAsync("keno80b1", "kenoshow80b");
        using var http = KenoClient(host, player.Tokens.RefreshToken);
        var round = await world.OpenAsync(lease, Ct);
        var (status, auth) = await KenoPostAsync(http, "/keno/user/auth", new JsonObject { ["operator_id"] = 2000, ["token"] = player.Tokens.Signature });
        Assert.Equal(HttpStatusCode.OK, status);
        var session = auth["data"]!["session_id"]!.GetValue<string>();

        // Each refusal: its status, in the body too, and its words.
        foreach (var (body, expected, words) in new (JsonObject, HttpStatusCode, string)[]
        {
            (KenoBet(session + "9", round.Id, "big", 10, 1.92m), HttpStatusCode.Unauthorized, KenoTwentyOfEightyBodies.SessionEnded),
            (KenoBet(session, round.Id, "jackpot", 10, 1.92m), HttpStatusCode.BadRequest, KenoTwentyOfEightyBodies.GateInvalid),
            (KenoBet(session, round.Id, "big", 0, 1.92m), HttpStatusCode.BadRequest, "Tiền cược của bạn thấp hơn mức tối thiểu 1K!"),
            (KenoBet(session, round.Id, "big", 50_001, 1.92m), HttpStatusCode.BadRequest, "Tiền cược của bạn lớn hơn mức tối đa 50M!"),
            (KenoBet(session, round.Id, "big", 10, 1.9m), HttpStatusCode.Conflict, KenoTwentyOfEightyBodies.RateChanged),
            (KenoBet(session, round.Id + 1, "big", 10, 1.92m), HttpStatusCode.Conflict, "Đã hết thời gian đặt cược!"),
            (KenoBet(session, round.Id, "big", 50_000, 1.92m), HttpStatusCode.Conflict, "Tiền trong ví của bạn không đủ!"),
        })
        {
            var (refused, answer) = await KenoPostAsync(http, "/keno/bet", body);
            Assert.Equal(expected, refused);
            Assert.Equal((int)expected, answer["status"]!.GetValue<int>());
            Assert.Equal(words, answer["message"]!.GetValue<string>());
        }

        var fraction = KenoBet(session, round.Id, "big", 10, 1.92m);
        fraction["amount"] = 1.5m;
        Assert.Equal(HttpStatusCode.BadRequest, (await KenoPostAsync(http, "/keno/bet", fraction)).Status);

        // Nothing was taken: the wallet is whole.
        Assert.Equal(10_000_000, await host.Services.GetRequiredService<ILedgerAccounts>().FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // After the close: too late.
        await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(HttpStatusCode.Conflict, (await KenoPostAsync(http, "/keno/bet", KenoBet(session, round.Id, "big", 10, 1.92m))).Status);

        // No session, a session that is not one, a socket signature of another login: 401 on every route.
        var other = await host.SignUpAsync("keno80b2", "kenoshow80c");
        using var anonymous = host.Server.CreateClient();
        using var stranger = KenoClient(host, "not-a-session");
        var routes = new (string Path, JsonObject Body)[]
        {
            ("/keno/user/auth", new JsonObject { ["operator_id"] = 2000, ["token"] = player.Tokens.Signature }),
            ("/keno/odds", new JsonObject { ["operator_id"] = 2000, ["table_id"] = 1 }),
            ("/keno/bet", KenoBet(session, round.Id, "big", 10, 1.92m)),
            ("/keno/result/get", new JsonObject { ["operator_id"] = 2000, ["round_id"] = round.Id }),
            ("/keno/result?offset=0&limit=20", new JsonObject { ["operator_id"] = 2000, ["q"] = new JsonObject { ["table_id"] = 1 } }),
            ("/keno/bet/ofday?offset=0&limit=20", new JsonObject { ["session_id"] = session }),
            ("/keno/bet/detail/20261216?offset=0&limit=5&reverse=false", new JsonObject { ["session_id"] = session }),
        };
        foreach (var (path, body) in routes)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await KenoPostAsync(anonymous, path, body)).Status);
            Assert.Equal(HttpStatusCode.Unauthorized, (await KenoPostAsync(stranger, path, body)).Status);
        }

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await KenoPostAsync(http, "/keno/user/auth", new JsonObject { ["operator_id"] = 2000, ["token"] = other.Tokens.Signature })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await KenoPostAsync(http, "/keno/user/auth", new JsonObject { ["operator_id"] = 1, ["token"] = player.Tokens.Signature })).Status);

        // A table that does not play: odds 404, its results none.
        Assert.Equal(HttpStatusCode.NotFound, (await KenoPostAsync(http, "/keno/odds", new JsonObject { ["operator_id"] = 2000, ["table_id"] = 2 })).Status);
        var (_, none) = await KenoPostAsync(http, "/keno/result?offset=0&limit=20", new JsonObject { ["operator_id"] = 2000, ["q"] = new JsonObject { ["table_id"] = 2 } });
        Assert.Equal((0, 0L), (none["data"]!.AsArray().Count, none["total"]!.GetValue<long>()));

        // The paths the client names and this game does not serve: 404 — no client changes a balance.
        foreach (var path in new[] { "/keno/member/getBalance", "/keno/member/changeBalance", "/keno/bet/getBetResult", "/keno/history/bet" })
        {
            using var answer = await http.PostAsync(path, new StringContent("{}", Encoding.UTF8, "application/json"), Ct);
            Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
        }

        // The game switched off: user/auth says maintenance.
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TwentyOfEightyGame.GameId, open: false, "the tests", "closed", Ct));
        var (closed, maintenance) = await KenoPostAsync(http, "/keno/user/auth", new JsonObject { ["operator_id"] = 2000, ["token"] = player.Tokens.Signature });
        Assert.Equal((HttpStatusCode.ServiceUnavailable, KenoTwentyOfEightyBodies.Maintenance), (closed, maintenance["message"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Keno_2415_rounds_played_by_the_hosts_own_driver_are_told_on_the_socket_and_settle_the_bets_as_the_result_says()
    {
        await using var host = await KenoTwentyOfEightyHostAsync(driven: true);
        var player = await host.SignUpAsync("keno80c1", "kenoshow80d");
        using var http = KenoClient(host, player.Tokens.RefreshToken);
        var narrator = host.Services.GetRequiredService<KenoTwentyOfEightyNarrator>();
        using var page = await host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, KenoTwentyOfEightyRoutes.Socket), Ct);
        await EventuallyAsync(() => narrator.Primed && narrator.Count == 1);

        // The switch opened: the driver opens a round, the socket is told; a bet on it; its result told after the settlement.
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TwentyOfEightyGame.GameId, open: true, "the tests", "open", Ct));
        var created = await ReceiveKenoAsync(page, "created_game");
        var roundId = created["round"]!["id"]!.GetValue<long>();
        var (status, auth) = await KenoPostAsync(http, "/keno/user/auth", new JsonObject { ["operator_id"] = 2000, ["token"] = player.Tokens.Signature });
        Assert.Equal(HttpStatusCode.OK, status);
        var session = auth["data"]!["session_id"]!.GetValue<string>();
        (status, _) = await KenoPostAsync(http, "/keno/bet", KenoBet(session, roundId, "even", 7, 1.92m));
        Assert.Equal(HttpStatusCode.OK, status);

        var result = await ReceiveKenoAsync(page, "game_result");
        Assert.Equal(roundId, result["round_id"]!.GetValue<long>());
        var balls = Enumerable.Range(1, 20).Select(i => result[$"no{i}"]!.GetValue<int>()).ToList();
        var outcome = TwentyOfEightyOutcome.Of(TwentyOfEightyDraw.FromOrder(balls));
        Assert.Equal(TwentyOfEightyBetTypes.WireName(outcome.EvenOdd), result["even_odd"]!.GetValue<string>());
        var won = outcome.EvenOdd == TwentyOfEightyBetType.Even;
        var dayId = KenoTwentyOfEightyBodies.DayId(host.Services.GetRequiredService<BusinessCalendar>().BusinessDayOf(DateTimeOffset.UtcNow));
        (status, var detail) = await KenoPostAsync(http, $"/keno/bet/detail/{dayId}?offset=0&limit=5&reverse=false", new JsonObject { ["session_id"] = session });
        var line = Assert.Single(detail["data"]!.AsArray())!;
        Assert.Equal((won ? "2" : "3", won ? 6.44m : -7m), (line["status"]!.GetValue<string>(), line["amount_win"]!.GetValue<decimal>()));
        Assert.Equal(
            10_000_000 - 7_000 + (won ? 13_440 : 0),
            await host.Services.GetRequiredService<ILedgerAccounts>().FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    /// <summary>
    /// A bet whose first attempt committed and whose answer was lost (CLAUDE.md rule 10), its round closed before the route sent it again. The
    /// route resends it by <see cref="IKenoTwentyOfEightyRoundStore.PlaceBetAgainAsync"/> — the ledger's key decides — and tells it taken, its
    /// stake out of the wallet. Resent as a first attempt, the look before the ledger told "Đã hết thời gian đặt cược!" of a stake the escrow
    /// held (the lead's review of 16/12).
    /// </summary>
    [Fact]
    public async Task Keno_2415_tells_a_bet_whose_first_answer_was_lost_taken_though_its_round_closed_before_the_resend()
    {
        KenoLostAnswerStore? lost = null;
        await using var host = await KenoTwentyOfEightyHostAsync(driven: false, store: inner => lost = new KenoLostAnswerStore(inner));
        var world = await KenoTwentyOfEightyWorld.CreateAsync(host.Db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await host.SignUpAsync("keno80d1", "kenoshow80e");
        using var http = KenoClient(host, player.Tokens.RefreshToken);
        var round = await world.OpenAsync(lease, Ct);
        var (status, auth) = await KenoPostAsync(http, "/keno/user/auth", new JsonObject { ["operator_id"] = 2000, ["token"] = player.Tokens.Signature });
        Assert.Equal(HttpStatusCode.OK, status);
        var session = auth["data"]!["session_id"]!.GetValue<string>();
        Assert.Same(lost, host.Services.GetRequiredService<IKenoTwentyOfEightyRoundStore>());
        lost!.AfterFirst = () => world.CloseAsync(lease, round.Id, Ct);

        (status, var taken) = await KenoPostAsync(http, "/keno/bet", KenoBet(session, round.Id, "big", 10, 1.92m));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(("big", 10m, round.Id), (
            taken["data"]!["bet_type"]!.GetValue<string>(), taken["data"]!["amount"]!.GetValue<decimal>(), taken["data"]!["round_id"]!.GetValue<long>()));
        Assert.Equal(KenoFirstThenAgain, lost.Calls);
        Assert.Equal(10_000_000 - 10_000, await host.Services.GetRequiredService<ILedgerAccounts>().FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>A round closed with its balls drawn and not settled: result/get null, no result listed, its bets pending with nothing won, no ball anywhere.</summary>
    private static async Task AssertKenoUnpublishedAsync(HttpClient http, string session, KenoTwentyOfEightyRoundRecord round, BusinessCalendar calendar)
    {
        var (status, one) = await KenoPostAsync(http, "/keno/result/get", new JsonObject { ["operator_id"] = 2000, ["round_id"] = round.Id });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Null(one["data"]);
        (status, var listed) = await KenoPostAsync(http, "/keno/result?offset=0&limit=20", new JsonObject { ["operator_id"] = 2000, ["q"] = new JsonObject { ["table_id"] = 1 } });
        Assert.Equal((HttpStatusCode.OK, 0, 0L), (status, listed["data"]!.AsArray().Count, listed["total"]!.GetValue<long>()));
        (status, var odds) = await KenoPostAsync(http, "/keno/odds", new JsonObject { ["operator_id"] = 2000, ["table_id"] = 1 });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(round.Id, odds["data"]!["round"]!["id"]!.GetValue<long>());
        var dayId = KenoTwentyOfEightyBodies.DayId(calendar.BusinessDayOf(DateTimeOffset.UtcNow));
        (status, var detail) = await KenoPostAsync(http, $"/keno/bet/detail/{dayId}?offset=0&limit=5", new JsonObject { ["session_id"] = session });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(3, detail["data"]!.AsArray().Count);
        Assert.All(detail["data"]!.AsArray(), line => Assert.Equal(("1", 0m), (line!["status"]!.GetValue<string>(), line["amount_win"]!.GetValue<decimal>())));
        (status, var days) = await KenoPostAsync(http, "/keno/bet/ofday?offset=0&limit=20", new JsonObject { ["session_id"] = session });
        Assert.Equal(0m, Assert.Single(days["data"]!.AsArray())!["amount_total"]!.GetValue<decimal>());
        foreach (var body in new[] { one, listed, odds, detail, days })
        {
            Assert.DoesNotContain("\"no1\"", body.ToJsonString(), StringComparison.Ordinal);
        }
    }

    /// <summary>The result of balls 1..20 in order: each a NUMBER, the total 210, and each group's winner.</summary>
    private static void AssertKenoFirstTwenty(JsonObject row)
    {
        Assert.All(Enumerable.Range(1, 20), i => Assert.Equal(JsonValueKind.Number, row[$"no{i}"]!.GetValueKind()));
        Assert.Equal(KenoFirstTwenty, Enumerable.Range(1, 20).Select(i => row[$"no{i}"]!.GetValue<int>()));
        Assert.Equal(
            (210, "small", "even", "up", "dragon", "gold", "small_even"),
            (row["total"]!.GetValue<int>(), row["big_small"]!.GetValue<string>(), row["even_odd"]!.GetValue<string>(), row["up_down"]!.GetValue<string>(),
                row["dragon_tiger"]!.GetValue<string>(), row["five_elements"]!.GetValue<string>(), row["double_odds"]!.GetValue<string>()));
    }

    /// <summary>
    /// A generation-B host (hitclub) with Keno 2415; <paramref name="driven"/>: its own driver plays the rounds on a short schedule (bets for 3 s,
    /// settled at 4 s, the next at 6 s); otherwise the driver is taken out and the test's store moves the rounds. <paramref name="store"/>: the
    /// store the host's routes are given, made over its own (a test's decorator).
    /// </summary>
    private Task<GameHostOverDatabase> KenoTwentyOfEightyHostAsync(
        bool driven, Func<IKenoTwentyOfEightyRoundStore, IKenoTwentyOfEightyRoundStore>? store = null) => HostAsync(
        settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
        services: services =>
        {
            services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
            services.AddSingleton(TimeProvider.System);
            if (driven)
            {
                services.AddSingleton<IKenoTwentyOfEightyRoundStore>(provider => new KenoTwentyOfEightyRoundStore(
                    provider.GetRequiredService<Npgsql.NpgsqlDataSource>(),
                    provider.GetRequiredService<Platform.Infrastructure.Ledger.PostgresLedger>(),
                    provider.GetRequiredService<TimeProvider>())
                {
                    Schedule = new TwentyOfEightySchedule(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(6)),
                });
                return;
            }

            for (var i = services.Count - 1; i >= 0; i--)
            {
                if (services[i].ServiceType == typeof(IHostedService) && services[i].ImplementationFactory is Func<IServiceProvider, KenoTwentyOfEightyDriver>)
                {
                    services.RemoveAt(i);
                }
            }

            if (store is not null)
            {
                services.AddSingleton(provider => store(new KenoTwentyOfEightyRoundStore(
                    provider.GetRequiredService<Npgsql.NpgsqlDataSource>(),
                    provider.GetRequiredService<Platform.Infrastructure.Ledger.PostgresLedger>(),
                    provider.GetRequiredService<TimeProvider>())));
            }
        });

    /// <summary>
    /// The host's store, but the answer of the first bet is lost after its COMMIT: the bet taken, <see cref="AfterFirst"/> run, then
    /// <see cref="LedgerOutcomeUnknownException"/> — as a COMMIT the database applied and never answered. Every call is the store's.
    /// </summary>
    private sealed class KenoLostAnswerStore(IKenoTwentyOfEightyRoundStore inner) : IKenoTwentyOfEightyRoundStore
    {
        private readonly ConcurrentQueue<string> _calls = new();

        public Func<Task> AfterFirst { get; set; } = () => Task.CompletedTask;

        /// <summary>The bets asked of the store, in order: "first" for <see cref="PlaceBetAsync"/>, "again" for <see cref="PlaceBetAgainAsync"/>.</summary>
        public IReadOnlyList<string> Calls => [.. _calls];

        public async Task<KenoTwentyOfEightyBetOutcome> PlaceBetAsync(KenoTwentyOfEightyBetRequest request, CancellationToken cancellationToken)
        {
            _calls.Enqueue("first");
            var outcome = await inner.PlaceBetAsync(request, cancellationToken);
            if (_calls.Count > 1)
            {
                return outcome;
            }

            Assert.Equal(KenoTwentyOfEightyBetVerdict.Taken, outcome.Verdict);
            await AfterFirst();
            throw new LedgerOutcomeUnknownException(IdempotencyKey.From($"kn80:bet:{request.RequestId:N}"), new TimeoutException("The test lost the answer."));
        }

        public Task<KenoTwentyOfEightyBetOutcome> PlaceBetAgainAsync(KenoTwentyOfEightyBetRequest request, CancellationToken cancellationToken)
        {
            _calls.Enqueue("again");
            return inner.PlaceBetAgainAsync(request, cancellationToken);
        }

        public Task<KenoTwentyOfEightyLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken) =>
            inner.TryAcquireLeaseAsync(host, holderId, lifetime, cancellationToken);

        public Task<bool> RenewLeaseAsync(KenoTwentyOfEightyLease lease, TimeSpan lifetime, CancellationToken cancellationToken) =>
            inner.RenewLeaseAsync(lease, lifetime, cancellationToken);

        public Task<bool> OfferLeaseAsync(KenoTwentyOfEightyLease lease, CancellationToken cancellationToken) => inner.OfferLeaseAsync(lease, cancellationToken);

        public Task<KenoTwentyOfEightyStanding> ReadStandingAsync(CancellationToken cancellationToken) => inner.ReadStandingAsync(cancellationToken);

        public Task<KenoTwentyOfEightyRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken) => inner.ReadLatestRoundAsync(cancellationToken);

        public Task<KenoTwentyOfEightyRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken) =>
            inner.ReadRoundAsync(roundId, cancellationToken);

        public Task<KenoTwentyOfEightyRoundRecord?> OpenAsync(KenoTwentyOfEightyLease lease, CancellationToken cancellationToken) =>
            inner.OpenAsync(lease, cancellationToken);

        public Task<KenoTwentyOfEightyClose> CloseAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken) =>
            inner.CloseAsync(lease, roundId, cancellationToken);

        public Task<bool> FreezeForVoidAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken) =>
            inner.FreezeForVoidAsync(lease, roundId, cancellationToken);

        public Task<bool> FreezeMissedCloseAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken) =>
            inner.FreezeMissedCloseAsync(lease, roundId, cancellationToken);

        public Task<bool> SettleAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken) =>
            inner.SettleAsync(lease, roundId, cancellationToken);

        public Task<bool> VoidAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken) =>
            inner.VoidAsync(lease, roundId, cancellationToken);
    }

    private static HttpClient KenoClient(GameHostOverDatabase host, string session)
    {
        var http = host.Server.CreateClient();
        http.DefaultRequestHeaders.Add(KenoTwentyOfEightyRoutes.SessionHeader, session);
        return http;
    }

    private static JsonObject KenoBet(string session, long roundId, string gate, long amount, decimal rate) => new()
    {
        ["session_id"] = session,
        ["odds_id"] = roundId,
        ["round_id"] = roundId,
        ["amount"] = amount,
        ["rate"] = rate,
        ["bet_type"] = gate,
        ["ip"] = "127.0.0.1",
    };

    /// <summary>A POST as the client sends it (GHM:233-238): its status, and its body read as JSON.</summary>
    private static async Task<(HttpStatusCode Status, JsonNode Body)> KenoPostAsync(HttpClient http, string path, JsonObject body)
    {
        using var answer = await http.PostAsync(path, new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), Ct);
        return (answer.StatusCode, JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!);
    }

    /// <summary>The next frame of <paramref name="kind"/> on the Keno socket (frames of another kind skipped): its value.</summary>
    private static async Task<JsonObject> ReceiveKenoAsync(WebSocket socket, string kind)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        patience.CancelAfter(TimeSpan.FromSeconds(20));
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var length = 0;
            WebSocketReceiveResult received;
            do
            {
                received = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), patience.Token);
                length += received.Count;
            }
            while (!received.EndOfMessage);

            Assert.Equal(WebSocketMessageType.Text, received.MessageType);
            var frame = JsonNode.Parse(Encoding.UTF8.GetString(buffer, 0, length))!.AsObject();
            if (frame[kind] is JsonObject value)
            {
                return value;
            }
        }
    }
}
