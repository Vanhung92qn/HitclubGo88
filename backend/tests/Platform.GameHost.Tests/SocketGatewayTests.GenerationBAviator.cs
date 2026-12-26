using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.WebSockets;
using System.Reflection;
using System.Text.Json.Nodes;
using Games.Aviator;
using Games.Aviator.Classic;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Aviator;
using Platform.GameHost.Games.Aviator.Classic;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.GameHost.Games.Slots;

namespace Platform.GameHost.Tests;

/// <summary>
/// Aviator Classic (2506) on a generation-B host, on the real database (docs/cong/go88/HOP-DONG-AVIATOR.md): its requests framed as its
/// client writes them — <c>["6","MiniGame","aviatorPlugin",{cmd,…}]</c>, the type as text (ARH:17-75) — and its frames read as AC reads
/// them: a whole round from its bets to its end, the snapshot in the air and after the crash, and every refusal in words.
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>The flight's end and the rest long enough for a snapshot to be asked between the crash and the next round.</summary>
    private static readonly RoundSchedule ClassicTestRounds = new(
        betting: TimeSpan.FromSeconds(2),
        takeOff: TimeSpan.FromMilliseconds(300),
        crashToEnd: TimeSpan.FromMilliseconds(500),
        rest: TimeSpan.FromSeconds(2));

    /// <summary>
    /// Bets taken long enough for every refusal of a test to be asked before the take-off, and no longer than a frame is waited for: nothing
    /// is told while bets are taken and nobody bets, and a test that came in just after a round's 100005 waits out the betting for the next.
    /// </summary>
    private static readonly RoundSchedule ClassicLongBetting = new(
        betting: TimeSpan.FromSeconds(11),
        takeOff: TimeSpan.FromMilliseconds(300),
        crashToEnd: TimeSpan.FromMilliseconds(500),
        rest: TimeSpan.FromSeconds(2));

    [Fact]
    public async Task A_generation_b_aviator_round_is_told_from_its_bets_to_its_end_and_a_snapshot_says_where_it_stands()
    {
        // 1.30: about 4.4 s of flight on Classic's curve.
        await using var host = await GenerationBAviatorHostAsync(crashRate: 130, ClassicTestRounds);
        var player = await host.SignUpAsync("genbav01", "genbavshow1");
        var uid = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        using var mini = await GenerationBMiniAsync(host, player);

        // AC:199: entering the scene. The answer is the snapshot, every array the client reads unguarded an array.
        await SendTextAsync(mini, AviatorText(100_000));
        var first = await ReceiveAviatorAsync(mini, 100_000);
        Assert.Equal(2_000, first["tFB"]!.GetValue<long>());
        Assert.IsType<JsonArray>(first["op"]);
        Assert.IsType<JsonArray>(first["htr"]);
        Assert.IsType<JsonArray>(first["cH"]);
        Assert.False(first.ContainsKey("eI"), "The jackpot is off: no eI.");

        // A round from its start: two bets, the second with its automatic rate (ARH:17-41).
        // The round's frames from its start on, the ones that come while an answer is awaited included.
        var sid = (await ReceiveAviatorAsync(mini, 100_005))["sid"]!.GetValue<long>();
        var told = new List<JsonObject>();
        await SendTextAsync(mini, AviatorText(100_002, $$""","b":10000,"sid":{{sid}},"aid":1,"eid":1"""));
        Assert.Equal("""{"cmd":100002,"eid":1,"b":10000}""", (await ReceiveAviatorAsync(mini, 100_002, told)).ToJsonString());
        await SendTextAsync(mini, AviatorText(100_002, $$""","b":20000,"sid":{{sid}},"odd":1.05,"aid":1,"eid":2"""));
        Assert.Equal("""{"cmd":100002,"eid":2,"b":20000}""", (await ReceiveAviatorAsync(mini, 100_002, told)).ToJsonString());

        JsonObject? inFlight = null;
        JsonObject? hand = null;
        JsonObject? afterCrash = null;
        var askedInFlight = false;
        var cashedByHand = false;
        while (afterCrash is null || !told.Exists(frame => frame["cmd"]!.GetValue<long>() == 100_016))
        {
            var frame = await ReceiveAviatorAsync(mini);
            var cmd = frame["cmd"]!.GetValue<long>();
            if (cmd == 100_000)
            {
                // The first asked in the air, the second after the crash.
                if (inFlight is null)
                {
                    inFlight = frame;
                }
                else
                {
                    afterCrash = frame;
                }

                continue;
            }

            if (cmd == 100_003 && frame["eid"]!.GetValue<long>() == 1)
            {
                hand = frame;
                continue;
            }

            told.Add(frame);
            if (cmd == 100_003 && !askedInFlight)
            {
                // The automatic rate paid, the bird in the air: a snapshot now, then the hand's cash-out.
                askedInFlight = true;
                await SendTextAsync(mini, AviatorText(100_000));
            }
            else if (cmd == 100_009 && inFlight is not null && !cashedByHand)
            {
                cashedByHand = true;
                await SendTextAsync(mini, AviatorText(100_003, $$""","sid":{{sid}},"aid":1,"eid":1"""));
            }
            else if (cmd == 100_007)
            {
                // AC:249: a snapshot after the crash shows it.
                await SendTextAsync(mini, AviatorText(100_000));
            }
        }

        // The round's beat, in order: the take-off, the moments of the flight, the crash, the end (the balances' 317 aside).
        var beat = told.Select(frame => frame["cmd"]!.GetValue<long>()).Where(cmd => cmd is not (100_008 or 100_003 or 317)).Distinct().ToList();
        Assert.Equal([100_006L, 100_009, 100_007, 100_016], beat);
        Assert.Equal("""{"cmd":100006}""", told.Single(frame => frame["cmd"]!.GetValue<long>() == 100_006).ToJsonString());

        // 100008: both bets, the player's own uid as text (LUB:49, 81), no odd for an open bet (§5.4), and the round's stake.
        var placed = told.Where(frame => frame["cmd"]!.GetValue<long>() == 100_008).ToList();
        Assert.Equal(
            [$$"""{"uid":"{{uid}}","eid":1,"dn":"genbavshow1","b":10000}""", $$"""{"uid":"{{uid}}","eid":2,"dn":"genbavshow1","b":20000}"""],
            placed.SelectMany(frame => frame["ps"]!.AsArray()).Select(line => line!.ToJsonString()).Order().ToList());
        Assert.Equal(30_000, placed[^1]["tB"]!.GetValue<long>());

        // 🔴 Every moment of the flight before the crash says less than the crash, and the rate never goes back (§6, §7).
        var moments = told.Where(frame => frame["cmd"]!.GetValue<long>() == 100_009).ToList();
        Assert.True(moments.Count >= 5, $"{moments.Count} moments of a 4.4 s flight");
        var odds = moments.Select(frame => frame["odd"]!.GetValue<double>()).ToList();
        Assert.All(odds, odd => Assert.True(odd < 1.3, string.Join(' ', odds)));
        Assert.Equal(odds.Order(), odds);

        // The automatic rate, paid by the server: its own 100003 (§5.3), and a line of a 100009's ps.
        var auto = told.Single(frame => frame["cmd"]!.GetValue<long>() == 100_003);
        Assert.Equal($$"""{"cmd":100003,"eid":2,"uid":"{{uid}}","dn":"genbavshow1","b":20000,"odd":1.05,"wm":21000}""", auto.ToJsonString());
        var cashLines = moments.SelectMany(frame => frame["ps"]!.AsArray()).Select(line => line!.AsObject()).ToList();
        Assert.Contains(cashLines, line => line.ToJsonString() == $$"""{"eid":2,"uid":"{{uid}}","dn":"genbavshow1","b":20000,"odd":1.05,"wm":21000}""");

        // The snapshot in the air (AC:249 → startGame(true, cCUCO)): how long the bird has flown, the own bets back with their rate.
        Assert.NotNull(inFlight);
        Assert.Equal(3, inFlight["gS"]!.GetValue<long>());
        Assert.InRange(inFlight["cCUCO"]!.GetValue<long>(), 800, 4_400);
        Assert.Equal(sid, inFlight["sid"]!.GetValue<long>());
        Assert.Equal("""[{"b":10000,"eid":1,"wm":0,"aOdd":0},{"b":20000,"eid":2,"wm":21000,"aOdd":1.05}]""", inFlight["pP"]!.ToJsonString());
        Assert.Equal(21_000, inFlight["tWA"]!.GetValue<long>());
        Assert.Equal(30_000, inFlight["b"]!.GetValue<long>());

        // The hand's cash-out, answered after its COMMIT with what it brought back, the stake in (§5.3).
        Assert.NotNull(hand);
        var rate = hand["odd"]!.GetValue<double>();
        Assert.InRange(rate, 1.05, 1.29);
        var won = Payout.Won(10_000, (int)Math.Round(rate * 100), ClassicRules.Version);
        Assert.Equal($$"""{"cmd":100003,"eid":1,"uid":"{{uid}}","dn":"genbavshow1","b":10000,"odd":{{rate.ToString(CultureInfo.InvariantCulture)}},"wm":{{won}}}""", hand.ToJsonString());
        Assert.Contains(cashLines, line => line["eid"]!.GetValue<long>() == 1 && line["wm"]!.GetValue<long>() == won);

        // The crash and the end: odd always (AC:494), tWA what the cash-outs brought back.
        Assert.Equal($$"""{"cmd":100007,"odd":1.3,"tWA":{{21_000 + won}}}""", told.Single(frame => frame["cmd"]!.GetValue<long>() == 100_007).ToJsonString());
        Assert.Equal($$"""{"cmd":100016,"odd":1.3,"tWA":{{21_000 + won}}}""", told.Single(frame => frame["cmd"]!.GetValue<long>() == 100_016).ToJsonString());

        // After the crash: gS 4, the strip's last its rate (endGameFromSub(htr[last]), AC:249), no pP.
        Assert.NotNull(afterCrash);
        Assert.Equal(4, afterCrash["gS"]!.GetValue<long>());
        Assert.Equal(1.3, afterCrash["htr"]!.AsArray()[^1]!["odd"]!.GetValue<double>());
        Assert.False(afterCrash.ContainsKey("pP"));
        Assert.False(afterCrash.ContainsKey("cCUCO"));

        Assert.Equal(Grant - 30_000 + 21_000 + won, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    [Fact]
    public async Task A_generation_b_aviator_request_the_server_does_not_take_is_answered_in_words_and_moves_no_money()
    {
        await using var host = await GenerationBAviatorHostAsync(crashRate: 130, ClassicLongBetting);
        var player = await host.SignUpAsync("genbav02", "genbavshow2");
        using var mini = await GenerationBMiniAsync(host, player);
        await SendTextAsync(mini, AviatorText(100_000));
        await ReceiveAviatorAsync(mini, 100_000);
        var sid = (await ReceiveAviatorAsync(mini, 100_005))["sid"]!.GetValue<long>();

        // §5.7: a round that is not the one taking bets, a panel or a rate no client sends, a stake out of bounds.
        Assert.Equal("Tạm dừng đặt cược", await AviatorWordsAsync(mini, AviatorText(100_002, $$""","b":10000,"sid":{{sid + 1}},"aid":1,"eid":1""")));
        Assert.Equal("Dữ liệu không hợp lệ", await AviatorWordsAsync(mini, AviatorText(100_002, $$""","b":10000,"sid":{{sid}},"aid":1,"eid":3""")));
        Assert.Equal("Dữ liệu không hợp lệ", await AviatorWordsAsync(mini, AviatorText(100_002, $$""","b":10000,"sid":{{sid}},"odd":1.005,"aid":1,"eid":1""")));
        Assert.Equal("Số tiền cược không hợp lệ", await AviatorWordsAsync(mini, AviatorText(100_002, $$""","b":500,"sid":{{sid}},"aid":1,"eid":1""")));
        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // One bet a panel a round: the same one again is the same bet, another stake on its panel is refused.
        await SendTextAsync(mini, AviatorText(100_002, $$""","b":10000,"sid":{{sid}},"aid":1,"eid":1"""));
        Assert.Equal("""{"cmd":100002,"eid":1,"b":10000}""", (await ReceiveAviatorAsync(mini, 100_002)).ToJsonString());
        await SendTextAsync(mini, AviatorText(100_002, $$""","b":10000,"sid":{{sid}},"aid":1,"eid":1"""));
        Assert.Equal("""{"cmd":100002,"eid":1,"b":10000}""", (await ReceiveAviatorAsync(mini, 100_002)).ToJsonString());
        Assert.Equal("Số tiền cược không hợp lệ", await AviatorWordsAsync(mini, AviatorText(100_002, $$""","b":20000,"sid":{{sid}},"aid":1,"eid":1""")));

        // A cash-out on the ground, and one of a round that is gone.
        Assert.Equal("Máy bay chưa cất cánh", await AviatorWordsAsync(mini, AviatorText(100_003, $$""","sid":{{sid}},"aid":1,"eid":1""")));
        Assert.Equal("Máy bay đã nổ", await AviatorWordsAsync(mini, AviatorText(100_003, $$""","sid":{{sid - 1}},"aid":1,"eid":1""")));
        Assert.Equal(Grant - 10_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // §5.5: a line comes back to its writer too, c 0 and the name as text; a long one is refused in Tài Xỉu's words.
        await SendTextAsync(mini, AviatorText(100_010, ""","mgs":"xin chào" """));
        Assert.Equal("""{"cmd":100010,"c":0,"fu":"genbavshow2","mgs":"xin chào"}""", (await ReceiveAviatorAsync(mini, 100_010)).ToJsonString(Unescaped));
        Assert.Equal("Tin nhắn tối đa 50 ký tự.", await AviatorWordsAsync(mini, AviatorText(100_010, $$""","mgs":"{{new string('a', 51)}}" """)));

        // §5.6: the jackpot off, its history an empty array all the same.
        await SendTextAsync(mini, AviatorText(100_014));
        Assert.Equal("""{"cmd":100014,"jpl":[]}""", (await ReceiveAviatorAsync(mini, 100_014)).ToJsonString());

        // The game closed: entering the scene is told so in words.
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(ClassicRules.GameId, open: false, "the tests", "closed for the tests", Ct));
        Assert.Equal("Game đang bảo trì.", await AviatorWordsAsync(mini, AviatorText(100_000)));
    }

    /// <summary>
    /// 🔴 A driver late to settle leaves the round flying in its status past its crash time: the narrator reads the view's
    /// <c>Down</c> and tells no moment past the crash meanwhile, so the client never shows a rate the bird did not reach (§6, §7) — a
    /// snapshot asked then neither: it shows the flight up to the last look that saw the bird alive.
    /// </summary>
    [Fact]
    public async Task A_generation_b_aviator_flight_is_told_no_further_than_its_crash_while_its_settle_is_late()
    {
        // 1.20: about 3 s of flight on Classic's curve, settled about 2 s past its crash.
        var late = new LateSettle(TimeSpan.FromSeconds(5));
        await using var host = await GenerationBAviatorHostAsync(crashRate: 120, ClassicTestRounds, late.Wrap);
        var player = await host.SignUpAsync("genbav03", "genbavshow3");
        using var mini = await GenerationBMiniAsync(host, player);
        await SendTextAsync(mini, AviatorText(100_000));
        await ReceiveAviatorAsync(mini, 100_000);
        var sid = (await ReceiveAviatorAsync(mini, 100_005))["sid"]!.GetValue<long>();
        var told = new List<JsonObject>();
        await SendTextAsync(mini, AviatorText(100_002, $$""","b":10000,"sid":{{sid}},"aid":1,"eid":1"""));
        await ReceiveAviatorAsync(mini, 100_002, told);
        await ReceiveAviatorAsync(mini, 100_006, told);
        var tookOff = Stopwatch.GetTimestamp();

        // A second past the crash, the settle held: the snapshot is of a bird in the air (gS 3), flown less than its crash.
        var crashMs = ClassicRules.Curve.MsOf(120);
        await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, crashMs + 1_000 - Stopwatch.GetElapsedTime(tookOff).TotalMilliseconds)), Ct);
        await SendTextAsync(mini, AviatorText(100_000));
        var down = await ReceiveAviatorAsync(mini, 100_000, told);
        Assert.Equal(3, down["gS"]!.GetValue<int>());
        Assert.InRange(down["cCUCO"]!.GetValue<long>(), crashMs - 1_000, crashMs - 1);
        Assert.False(down["iJp"]!.GetValue<bool>());

        Assert.Equal("""{"cmd":100007,"odd":1.2,"tWA":0}""", (await ReceiveAviatorAsync(mini, 100_007, told)).ToJsonString());

        // The settle was held, its round past its crash time all along: the look saw the window it is about.
        Assert.True(late.Held > 0);
        var odds = told.Where(frame => frame["cmd"]!.GetValue<long>() == 100_009).Select(frame => frame["odd"]!.GetValue<double>()).ToList();
        Assert.True(odds.Count >= 5, $"{odds.Count} moments of a 3 s flight");
        Assert.All(odds, odd => Assert.True(odd < 1.2, string.Join(' ', odds)));
        Assert.Equal(Grant - 10_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    /// <summary>
    /// The generation-B lobby's 10000 (§8): Aviator Classic's row under its client's gid 221 — <c>b</c> 0, the pool at its seed, no <c>lRs</c> —
    /// beside Trên Dưới's, while its jackpot runs and its game is open; its game closed, the row goes at the pump's next reading.
    /// </summary>
    [Fact]
    public async Task A_generation_b_lobby_tells_aviator_classic_s_jackpot_under_221_while_it_runs_and_its_game_is_open()
    {
        await using var host = await GenerationBHostAsync(
            settings: new Dictionary<string, string> { ["Jackpot:Games:2506:Enabled"] = "true", ["Identity:RegistrationOpen"] = "false" });
        var switches = new GameSwitchStore(host.Db.App);
        Assert.NotNull(await switches.SetAsync(TrenDuoiOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        Assert.NotNull(await switches.SetAsync(ClassicRules.GameId, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync("genbav05", "genbavshow5");
        using var mini = await GenerationBMiniAsync(host, player);

        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        Assert.Equal(
            $$"""[5,{"cmd":10000,"Js":[{{GenerationBTrenDuoiRows}},{"J":50000000,"aid":1,"b":0,"gid":221}]}]""",
            await ReceiveLobbyRowsAsync(mini));

        Assert.NotNull(await switches.SetAsync(ClassicRules.GameId, open: false, "the tests", "closed for the tests", Ct));
        host.Clock.Advance(SlotBoard.Every);
        Assert.Equal($$"""[5,{"cmd":10000,"Js":[{{GenerationBTrenDuoiRows}}]}]""", await ReceiveLobbyRowsAsync(mini));
    }

    /// <summary>Its game open, its jackpot off (no switch for it): no row of 221 — one without <c>J</c> would show <c>undefined</c>.</summary>
    [Fact]
    public async Task A_generation_b_lobby_tells_no_aviator_classic_row_while_its_jackpot_is_off()
    {
        await using var host = await GenerationBHostAsync();
        var switches = new GameSwitchStore(host.Db.App);
        Assert.NotNull(await switches.SetAsync(TrenDuoiOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        Assert.NotNull(await switches.SetAsync(ClassicRules.GameId, open: true, "the tests", "open for the tests", Ct));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pool WHERE game_id = {ClassicRules.GameId}"));
        var player = await host.SignUpAsync("genbav06", "genbavshow6");
        using var mini = await GenerationBMiniAsync(host, player);

        await SendTextAsync(mini, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        Assert.Equal($$"""[5,{"cmd":10000,"Js":[{{GenerationBTrenDuoiRows}}]}]""", await ReceiveLobbyRowsAsync(mini));
    }

    /// <summary>
    /// The virtual table on and the jackpot running (§5.8, §8): the crowd's names come among the player's own bet in 100008 and leave in
    /// 100009 at rates of their own, their stakes grow the pool 100006 tells, they talk in the room's chat — and nothing of theirs is a bet, a
    /// ledger entry or an account.
    /// </summary>
    [Fact]
    public async Task A_generation_b_aviator_round_shows_the_crowds_names_betting_and_leaving_and_the_pool_growing_and_writes_nothing_of_theirs()
    {
        // 1.50: about 6.8 s of flight. 60 names, half of them at the table at any hour.
        await using var host = await GenerationBAviatorHostAsync(crashRate: 150, ClassicTestRounds, settings: new Dictionary<string, string>
        {
            ["Jackpot:Games:2506:Enabled"] = "true",
            ["Identity:RegistrationOpen"] = "false",
            [AviatorClassicBotOptions.EnabledKey] = "true",
            [CrowdUses.ReserveKey] = "60",
            [$"{CrowdUses.UsesKey}:{ClassicRules.GameId}:Seats:Size"] = "8",
            [$"{CrowdUses.UsesKey}:{ClassicRules.GameId}:Seats:StayMinutes"] = "20",
            [$"{CrowdUses.UsesKey}:{ClassicRules.GameId}:Guests:Size"] = "21",
            [$"{CrowdUses.UsesKey}:{ClassicRules.GameId}:Guests:StayMinutes"] = "20",
        });
        await AsOwnerAsync(host.Db, CrowdIdentitiesSql(60));
        host.Clock.Advance(AviatorClassicCrowd.RosterEvery);
        var player = await host.SignUpAsync("genbav07", "genbavshow7");
        var uid = player.PlayerId.ToString(CultureInfo.InvariantCulture);
        using var mini = await GenerationBMiniAsync(host, player);
        await SendTextAsync(mini, AviatorText(100_000));
        await ReceiveAviatorAsync(mini, 100_000);

        // From the first round that opens with the names read and takes the player's bet: the betting is 2 s, a busy machine's bet comes late.
        List<JsonObject> told;
        long pool;
        do
        {
            var sid = (await ReceiveAviatorAsync(mini, 100_005))["sid"]!.GetValue<long>();
            pool = await host.Db.ScalarAsync<long>("SELECT amount FROM game.jackpot_pool WHERE game_id = 2506");
            told = [];
            await SendTextAsync(mini, AviatorText(100_002, $$""","b":10000,"sid":{{sid}},"aid":1,"eid":1"""));
            await ReceiveAviatorAsync(mini, 100_016, told);
        }
        while (Lines(100_008).Select(line => line["uid"]!.GetValue<string>() == uid).Distinct().Count() < 2);

        List<JsonObject> Lines(long cmd) =>
            [.. told.Where(frame => frame["cmd"]!.GetValue<long>() == cmd).SelectMany(frame => frame["ps"]!.AsArray()).Select(line => line!.AsObject())];

        var placed = Lines(100_008);
        Assert.Contains(placed, line => line.ToJsonString() == $$"""{"uid":"{{uid}}","eid":1,"dn":"genbavshow7","b":10000}""");
        var guests = placed.Where(line => line["uid"]!.GetValue<string>() != uid).ToList();
        Assert.InRange(guests.Select(line => line["uid"]!.GetValue<string>()).Distinct().Count(), 8, 29);
        Assert.All(guests, line =>
        {
            Assert.StartsWith("crowdshow", line["dn"]!.GetValue<string>(), StringComparison.Ordinal);
            // Its automatic rate is nobody's to see (§5.4).
            Assert.False(line.ContainsKey("odd"), line.ToJsonString());
        });
        var staked = placed.Sum(line => line["b"]!.GetValue<long>());
        Assert.Equal(staked, told.Last(frame => frame["cmd"]!.GetValue<long>() == 100_008)["tB"]!.GetValue<long>());

        // Who left did at rates of its own, none above the rate of the frame that tells it — but the last, told once the round is settled at the
        // moment before its crash, which carries whoever left at the crash's own rate (TellCrashAsync); the round's wins are theirs.
        var out1 = Lines(100_009);
        Assert.True(out1.Select(line => line["odd"]!.GetValue<double>()).Distinct().Count() > 1, $"{out1.Count} of {guests.Count} guests left");
        var moments = told.Where(frame => frame["cmd"]!.GetValue<long>() == 100_009).ToList();
        Assert.All(moments, frame => Assert.All(frame["ps"]!.AsArray(), line =>
            Assert.True(line!["odd"]!.GetValue<double>() <= (frame == moments[^1] ? 1.5 : frame["odd"]!.GetValue<double>()), frame.ToJsonString())));
        Assert.Equal(out1.Sum(line => line["wm"]!.GetValue<long>()), told.Single(frame => frame["cmd"]!.GetValue<long>() == 100_007)["tWA"]!.GetValue<long>());

        // The pool: 6.5 % of everything shown staked, the guests' beside the player's; told at the take-off as the database has it.
        var after = told.Single(frame => frame["cmd"]!.GetValue<long>() == 100_006)["eI"]!["jp"]!.GetValue<long>();
        Assert.InRange(after - pool, (staked * 650 / 10_000) - 1, (staked * 650 / 10_000) + 1);
        Assert.Equal(after, await host.Db.ScalarAsync<long>("SELECT amount FROM game.jackpot_pool WHERE game_id = 2506"));

        // They talk, by the host's clock: a line of one of theirs is told as a person's (100010), and whoever comes in reads it in the
        // snapshot's history.
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        var line = await ReceiveAviatorAsync(mini, 100_010);
        Assert.Equal(0, line["c"]!.GetValue<int>());
        Assert.StartsWith("crowdshow", line["fu"]!.GetValue<string>(), StringComparison.Ordinal);
        await SendTextAsync(mini, AviatorText(100_000));
        var history = (await ReceiveAviatorAsync(mini, 100_000))["cH"]!.AsArray();
        Assert.Contains(history, said => said!["mgs"]!.GetValue<string>() == line["mgs"]!.GetValue<string>() && said["fu"]!.GetValue<string>() == line["fu"]!.GetValue<string>());

        // Nothing of theirs is written: every bet and every account is the player's.
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.aviator_bet WHERE player_id <> {player.PlayerId}"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>("SELECT count(*) FROM ledger.account AS a JOIN identity.player AS p ON p.id = a.owner_id WHERE p.kind = 3"));
    }

    private async Task<GameHostOverDatabase> GenerationBAviatorHostAsync(
        int crashRate, RoundSchedule schedule, Action<IServiceCollection>? services = null, IReadOnlyDictionary<string, string>? settings = null)
    {
        var host = await GenerationBHostAsync(settings: settings, services: registered =>
        {
            // In place of the host's own, under its key (the last registration is the one resolved).
            registered.AddKeyedSingleton(ClassicRules.GameId, AviatorOptions.Of(ClassicRules.GameId) with { Schedule = schedule });
            registered.AddKeyedSingleton<IRandomSource>(ClassicRules.GameId, (_, _) => new CrashAt(crashRate));
            services?.Invoke(registered);
        });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(ClassicRules.GameId, open: true, "the tests", "open for the tests", Ct));
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        return host;
    }

    /// <summary>A request as the client frames it (ARH:17-75): the type as text, the body's <c>cmd</c> a number, <paramref name="rest"/> after it.</summary>
    private static string AviatorText(long cmd, string rest = "") => $$"""["6","MiniGame","aviatorPlugin",{"cmd":{{cmd}}{{rest}}}]""";

    /// <summary>
    /// The body of the next <c>[5,{cmd}]</c>, of <paramref name="cmd"/> when it is given: the bodies of other commands before it are
    /// passed over, into <paramref name="passed"/> when it is given.
    /// </summary>
    private static async Task<JsonObject> ReceiveAviatorAsync(WebSocket mini, long? cmd = null, List<JsonObject>? passed = null)
    {
        for (var frames = 0; frames < 2_000; frames++)
        {
            var frame = JsonNode.Parse(await ReceiveTextAsync(mini))!.AsArray();
            if (frame[0]!.GetValue<long>() == 5 && frame[1] is JsonObject body)
            {
                if (cmd is null || body["cmd"]!.GetValue<long>() == cmd)
                {
                    return body;
                }

                passed?.Add(body);
            }
        }

        throw new InvalidOperationException($"No frame {cmd} among 2,000.");
    }

    /// <summary>
    /// Sends <paramref name="request"/>; the words of the error frame that answers it (§5.7), which never carries a <c>c</c>. Its answer is
    /// the next frame of its own command or of the error's: a request taken fails here, not by a wait that runs out.
    /// </summary>
    private static async Task<string> AviatorWordsAsync(WebSocket mini, string request)
    {
        var asked = JsonNode.Parse(request)![3]!["cmd"]!.GetValue<long>();
        await SendTextAsync(mini, request);
        JsonObject answer;
        do
        {
            answer = await ReceiveAviatorAsync(mini);
        }
        while (answer["cmd"]!.GetValue<long>() is var cmd && cmd != 1 && cmd != asked);

        Assert.True(answer["cmd"]!.GetValue<long>() == 1, $"{request} was answered {answer.ToJsonString()}");
        Assert.False(answer.ContainsKey("c"), answer.ToJsonString());
        return answer["mgs"]!.GetValue<string>();
    }

    /// <summary>
    /// Classic's round store as the host has it, the settle of each round held until <paramref name="wait"/> after the driver first asked
    /// it. The moment is fixed for the round: a driver asks again as soon as it is refused, so a wait for each ask would end, by chance, just
    /// before or just after the crash.
    /// </summary>
    internal sealed class LateSettle(TimeSpan wait)
    {
        private readonly ConcurrentDictionary<long, long> _releaseAt = new();
        private int _held;

        /// <summary>Settles held so far.</summary>
        public int Held => Volatile.Read(ref _held);

        public void Wrap(IServiceCollection services)
        {
            var own = services.Last(service => service.ServiceType == typeof(IAviatorRoundStore) && Equals(service.ServiceKey, ClassicRules.GameId));
            services.AddKeyedSingleton<IAviatorRoundStore>(ClassicRules.GameId, (provider, key) =>
            {
                var store = DispatchProxy.Create<IAviatorRoundStore, LateSettleStore>();
                ((LateSettleStore)(object)store).Bind((IAviatorRoundStore)own.KeyedImplementationFactory!(provider, key), this);
                return store;
            });
        }

        internal async Task<bool> HoldAsync(long roundId, Func<Task<bool>> settle)
        {
            Interlocked.Increment(ref _held);
            var releaseAt = _releaseAt.GetOrAdd(roundId, _ => Stopwatch.GetTimestamp() + (long)(wait.TotalSeconds * Stopwatch.Frequency));
            var left = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), releaseAt);
            if (left > TimeSpan.Zero)
            {
                await Task.Delay(left);
            }

            return await settle();
        }
    }

    /// <summary>Every call through to the store, the settle by way of <see cref="LateSettle"/>: not sealed, made by reflection.</summary>
    [SuppressMessage("Performance", "CA1852:Seal internal types", Justification = "DispatchProxy derives the store's type from it.")]
    [SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "DispatchProxy makes it.")]
    internal class LateSettleStore : DispatchProxy
    {
        private IAviatorRoundStore _store = null!;
        private LateSettle _late = null!;

        public void Bind(IAviatorRoundStore store, LateSettle late)
        {
            _store = store;
            _late = late;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            return targetMethod.Name == nameof(IAviatorRoundStore.SettleAsync)
                ? _late.HoldAsync((long)args![1]!, () => (Task<bool>)targetMethod.Invoke(_store, args)!)
                : targetMethod.Invoke(_store, args);
        }
    }

    /// <summary>The source of a test's crash points: every crash the rate asked, whatever else is drawn from it being a draw like any other.</summary>
    private sealed class CrashAt(int rate) : IRandomSource
    {
        private readonly CryptoRandomSource _others = new();
        private int _draws;

        // A round draws: seed (two below int.MaxValue), crash (two below 2^26). Only the crash's are answered with the point's draw.
        public int NextBelow(int exclusiveMax)
        {
            if (exclusiveMax != 1 << 26)
            {
                return _others.NextBelow(exclusiveMax);
            }

            var draw = DrawFor(rate);
            return _draws++ % 2 == 0 ? (int)(draw >> 26) : (int)(draw & ((1L << 26) - 1));
        }

        private static long DrawFor(int rate)
        {
            var (below, above) = (-1L, CrashPoint.Draws - 1);
            while (above - below > 1)
            {
                var middle = below + ((above - below) / 2);
                if (CrashPoint.FromDraw(middle, CrashPoint.DefaultEdgeBp, ClassicRules.Curve.Cap) >= rate)
                {
                    above = middle;
                }
                else
                {
                    below = middle;
                }
            }

            return above;
        }
    }
}
