using System.Text.Json.Nodes;
using Games.Roulette.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.Roulette.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Live.Shell;
using Platform.Infrastructure.Games.Roulette.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Roulette C5's frames, pure (docs/THIET-KE-ROULETTE-C5.md §4; docs/HOP-DONG-ROULETTE-C5.md §3): the page's state from the table as the host
/// read it, the betting it is shown never outliving our close, the result read as <c>result</c> then <c>starting</c> with its lucky numbers,
/// the round it is shown held while the driver may still open the next, and every frame the page reads with its fields spelled as the client
/// reads them.
/// </summary>
public sealed class RouletteLiveFramesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 1, 0, 0, TimeSpan.Zero);
    private static readonly LiveRoundTiming Timing = LiveRoundTiming.Default;
    private static readonly RouletteLiveRules Rules = new();
    private static readonly int[] Reds = [1, 3, 5, 7, 9, 12, 14, 16, 18, 19, 21, 23, 25, 27, 30, 32, 34, 36];

    [Fact]
    public void While_our_round_is_open_the_page_bets_with_the_whole_seconds_left_to_our_close()
    {
        var view = View(Dealer(5, Now.AddSeconds(20.4)), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17.4)),
            new() { [Gate("straight:17")] = 10_000, [Gate("red")] = 20_000, [Gate("split:0_1")] = 0 }, players: 2);

        var scene = RouletteLiveFrames.SceneOf(view, Now, Timing, last: null);

        Assert.Equal(
            """{"code":101,"gameId":"lctp_roulette_77886","roundId":"77886-5","roundNumber":5,"state":"betting","dealerName":"Lan","players":2,"tableBets":{"straight:17":10000,"red":20000},"timer":17}""",
            RouletteLiveFrames.RoundUpdate(scene).ToJsonString());
    }

    [Fact]
    public void Under_a_second_before_our_close_the_page_reads_locked_so_its_last_betting_never_outlives_the_close()
    {
        Assert.Equal(("betting", 1), StateAt(Now.AddSeconds(1)));
        Assert.Equal(("locked", 0), StateAt(Now.AddMilliseconds(999)));
        Assert.Equal(("locked", 0), StateAt(Now));

        var locked = RouletteLiveFrames.RoundUpdate(RouletteLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(3)), Ours(5, LiveBetRoundStatus.Open, Now)), Now, Timing, null));
        Assert.False(locked.ContainsKey("timer"));
        Assert.False(locked.ContainsKey("result"));
        Assert.False(locked.ContainsKey("multipliers"));

        static (string, int) StateAt(DateTimeOffset closes)
        {
            var scene = RouletteLiveFrames.SceneOf(View(Dealer(5, closes.AddSeconds(3)), Ours(5, LiveBetRoundStatus.Open, closes)), Now, Timing, null);
            return (scene.State, scene.Timer);
        }
    }

    [Fact]
    public void The_result_reads_result_for_a_second_then_starting_with_its_number_as_a_string_and_its_lucky_numbers()
    {
        const string raw = "19|straight:19=200,straight:33=40";
        var fresh = RouletteLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-60), raw, recorded: Now.AddMilliseconds(-300)), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-63))), Now, Timing, null);
        Assert.Equal(
            """{"code":101,"gameId":"lctp_roulette_77886","roundId":"77886-5","roundNumber":5,"state":"result","dealerName":"Lan","players":0,"tableBets":{},"multipliers":{"straight:19":200,"straight:33":40},"result":"19"}""",
            RouletteLiveFrames.RoundUpdate(fresh).ToJsonString());
        Assert.Equal(raw, fresh.ResultRaw);

        var later = RouletteLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-60), raw, recorded: Now.AddSeconds(-1)), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-63))), Now, Timing, null);
        Assert.Equal(("starting", 19), (later.State, later.Result!.Number));

        // A result recorded while our round still says open (the Dealer closed early): no betting is shown.
        var early = RouletteLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(30), "7|", recorded: Now), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(27))), Now, Timing, null);
        Assert.Equal("result", early.State);
        Assert.Empty(RouletteLiveFrames.RoundUpdate(early)["multipliers"]!.AsObject());

        // A result the rules cannot read — a bare number among them — is not shown.
        foreach (var unreadable in new[] { "19", "37|", "19|straight:5=200,straight:15=40" })
        {
            var unread = RouletteLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), unreadable, recorded: Now), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-23))), Now, Timing, null);
            Assert.Equal(("locked", null, null), (unread.State, unread.Result, unread.ResultRaw));
        }
    }

    [Fact]
    public void A_closed_round_waiting_for_the_dealer_is_locked()
    {
        var scene = RouletteLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-1)), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-4))), Now, Timing, null);
        Assert.Equal("locked", scene.State);
        Assert.Null(scene.Lucky);
    }

    /// <summary>
    /// The Dealer's lock (live-core-11, <see cref="LiveDealerRound.LockedAt"/>): from it the core takes no bet but does not close our round,
    /// so the page must stop betting on the lock itself; the lucky numbers, once the core holds them (<see cref="LiveDealerRound.Lightning"/>,
    /// "" while the Dealer shows '{}'), read 'waiting' and are drawn; a lightning the rules cannot read is never drawn.
    /// </summary>
    [Fact]
    public void From_the_dealers_lock_the_page_never_bets_and_reads_waiting_once_the_lucky_numbers_are_named()
    {
        var open = Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(12));
        var dealer = Dealer(5, Now.AddSeconds(15));
        Assert.Equal("betting", RouletteLiveFrames.SceneOf(View(dealer, open), Now, Timing, null).State);

        var locked = RouletteLiveFrames.SceneOf(View(dealer with { LockedAt = Now.AddSeconds(-1) }, open), Now, Timing, null);
        Assert.Equal(("locked", 0, null), (locked.State, locked.Timer, locked.Lucky));
        var shownNone = RouletteLiveFrames.SceneOf(View(dealer with { LockedAt = Now, Lightning = "" }, open), Now, Timing, null);
        Assert.Equal("locked", shownNone.State);
        Assert.False(RouletteLiveFrames.RoundUpdate(shownNone).ContainsKey("multipliers"));

        var lit = RouletteLiveFrames.SceneOf(View(dealer with { LockedAt = Now, Lightning = "straight:17=200,straight:23=50" }, open), Now, Timing, null);
        Assert.Equal(
            """{"code":101,"gameId":"lctp_roulette_77886","roundId":"77886-5","roundNumber":5,"state":"waiting","dealerName":"Lan","players":0,"tableBets":{},"multipliers":{"straight:17":200,"straight:23":50}}""",
            RouletteLiveFrames.RoundUpdate(lit).ToJsonString());

        var unreadable = RouletteLiveFrames.SceneOf(View(dealer with { LockedAt = Now, Lightning = "straight:17=2000" }, open), Now, Timing, null);
        Assert.Equal(("locked", null), (unreadable.State, unreadable.Lucky));

        // A new Dealer round already locked, ours never opened on it (the core opens none on a locked round): not held on the round shown.
        var shown = RouletteLiveFrames.SceneOf(View(Dealer(4, Now.AddSeconds(-60), "2|", recorded: Now.AddSeconds(-5)), Ours(4, LiveBetRoundStatus.Settled, Now.AddSeconds(-63))), Now, Timing, null);
        var next = RouletteLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(30)) with { LockedAt = Now }, Ours(4, LiveBetRoundStatus.Settled, Now.AddSeconds(-63))), Now, Timing, shown);
        Assert.Equal((5L, "locked"), (next.RoundNumber, next.State));
    }

    [Fact]
    public void A_new_dealer_round_without_ours_yet_holds_the_round_shown_while_the_driver_may_still_open_it()
    {
        var shown = RouletteLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "2|", recorded: Now.AddSeconds(-5)), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23))), Now, Timing, null);
        var older = Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23));

        // 30 s of betting left: the driver may open ours ⇒ the page goes on with round 5.
        Assert.Same(shown, RouletteLiveFrames.SceneOf(View(Dealer(6, Now.AddSeconds(30)), older), Now, Timing, shown));

        // Less than our margin and the least window left: no round of ours will come ⇒ round 6, locked, nobody's money.
        var late = RouletteLiveFrames.SceneOf(View(Dealer(6, Now.AddSeconds(7.9)), older, new() { [1] = 5 }, players: 3), Now, Timing, shown);
        Assert.Equal((6L, "locked", 0, 0), (late.RoundNumber, late.State, late.Players, late.TableBets.Count));

        // A page that was shown betting is never held in it.
        var betting = RouletteLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(20)), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17))), Now, Timing, null);
        var held = RouletteLiveFrames.SceneOf(View(Dealer(6, Now.AddSeconds(30)), older), Now, Timing, betting);
        Assert.Equal((5L, "locked", 0), (held.RoundNumber, held.State, held.Timer));

        // No Dealer round seen yet.
        Assert.Same(RouletteLiveScene.None, RouletteLiveFrames.SceneOf(View(null, null), Now, Timing, null));
    }

    [Fact]
    public void The_opening_frame_names_the_table_and_chat_room_and_its_last_results_newest_first_with_their_lucky_numbers()
    {
        var scene = RouletteLiveFrames.SceneOf(View(Dealer(9, Now.AddSeconds(25)), Ours(9, LiveBetRoundStatus.Open, Now.AddSeconds(22)), players: 1), Now, Timing, null);
        LiveResult[] results =
        [
            new(8, "10|straight:19=40,straight:25=50", Now, null),
            new(7, "32", Now, null),
            new(6, "0|", Now, null),
        ];

        var initial = RouletteLiveFrames.Initial(scene, "alice", 9_920_000, results);

        Assert.Equal(
            """{"code":100,"gameId":"lctp_roulette_77886","tableId":"77886","user":"alice","balance":9920000,"roundNumber":9,"roundId":"77886-9","state":"betting","history":[""" +
            """{"roundId":"77886-8","roundNumber":8,"result":"10","multipliers":{"straight:19":40,"straight:25":50}},""" +
            """{"roundId":"77886-6","roundNumber":6,"result":"0","multipliers":{}}],"players":1,"chatRoomId":"roulette_77886"}""",
            initial.ToJsonString());
        Assert.False(initial.ContainsKey("userBets")); // the page reads none: its bets go in a 103 after the first 101

        var many = Enumerable.Range(1, 150).Select(i => new LiveResult(1_000 - i, "36|", Now, null)).ToList();
        Assert.Equal(RouletteLiveFrames.HistoryLength, RouletteLiveFrames.Initial(scene, "a", 0, many)["history"]!.AsArray().Count);
    }

    [Fact]
    public void The_money_frames_say_what_the_page_reads()
    {
        Assert.Equal("""{"code":103,"bets":{"straight:0":10000,"split:0_1":50000,"trio:0_2_3":10000,"red":20000}}""",
            RouletteLiveFrames.BetAccepted(new Dictionary<short, long>
            {
                [Gate("red")] = 20_000, [Gate("straight:0")] = 10_000, [Gate("trio:0_2_3")] = 10_000, [Gate("split:0_1")] = 50_000,
            }).ToJsonString());
        Assert.Equal("""{"code":102,"balance":9990000}""", RouletteLiveFrames.Balance(9_990_000).ToJsonString());
        Assert.Equal("""{"code":407,"message":"Bet limit reached"}""", RouletteLiveFrames.BetLimitReached().ToJsonString());
        var error = RouletteLiveFrames.Error("Cược không hợp lệ");
        Assert.Equal((1, "Cược không hợp lệ"), (error["code"]!.GetValue<int>(), error["message"]!.GetValue<string>()));

        var result = RouletteLiveResult.TryRead("19|straight:19=200,straight:33=40")!;
        Assert.Equal(
            """{"code":104,"gameId":"lctp_roulette_77886","roundId":"77886-5","tableId":"77886","result":"19","win_options":["straight:19","red","odd","high","dozen_2","column_1"],"win":{}}""",
            RouletteLiveFrames.WinResult(5, result, new Dictionary<short, long>()).ToJsonString());

        // What each gate brought back, from the rules on the result, only when the gates add up to what the round paid: the lucky 19 ×200.
        var stakes = new Dictionary<short, long> { [Gate("straight:19")] = 10_000, [Gate("red")] = 50_000, [Gate("black")] = 20_000, [Gate("split:16_19")] = 10_000 };
        var returns = RouletteLiveFrames.GateReturns(Rules, "19|straight:19=200,straight:33=40", stakes, returned: 2_000_000 + 100_000 + 180_000)!;
        Assert.Equal(
            """{"code":104,"gameId":"lctp_roulette_77886","roundId":"77886-5","tableId":"77886","result":"19","win_options":["straight:19","red","odd","high","dozen_2","column_1"],"win":{"straight:19":2000000,"split:16_19":180000,"red":100000}}""",
            RouletteLiveFrames.WinResult(5, result, RouletteLiveFrames.Wins(returns)).ToJsonString());
        Assert.Null(RouletteLiveFrames.GateReturns(Rules, "19|straight:19=200,straight:33=40", stakes, returned: 2_280_001));
        Assert.Null(RouletteLiveFrames.GateReturns(Rules, "19", stakes, returned: 2_280_000));
    }

    [Fact]
    public void The_win_options_are_the_straight_bet_and_the_five_outside_gates_of_the_number_and_zero_alone()
    {
        for (var number = 0; number <= 36; number++)
        {
            string[] expected = number == 0
                ? ["straight:0"]
                :
                [
                    $"straight:{number}",
                    Reds.Contains(number) ? "red" : "black",
                    number % 2 == 1 ? "odd" : "even",
                    number <= 18 ? "low" : "high",
                    number <= 12 ? "dozen_1" : number <= 24 ? "dozen_2" : "dozen_3",
                    number % 3 == 1 ? "column_1" : number % 3 == 2 ? "column_2" : "column_3",
                ];
            Assert.Equal(expected, RouletteLiveFrames.WinOptions(number));

            // Every one of them is a gate that wins on the number.
            var returns = Rules.Returns($"{number}|")!;
            Assert.All(expected, name => Assert.True(returns[Gate(name)] > 0, $"{number}: {name}"));
        }

        // The Dealer's own 104s (the capture of 2026-11-17).
        Assert.Equal(["straight:2", "black", "even", "low", "dozen_1", "column_2"], RouletteLiveFrames.WinOptions(2));
        Assert.Equal(["straight:24", "black", "even", "high", "dozen_2", "column_3"], RouletteLiveFrames.WinOptions(24));
    }

    [Fact]
    public void The_bet_history_shows_each_gate_of_each_round_in_play_or_settled_with_the_number_and_not_a_refunded_one()
    {
        var at = new DateTimeOffset(2026, 11, 18, 1, 2, 3, 456, TimeSpan.Zero);
        LivePlayerRound[] rounds =
        [
            Round(14, LiveBetRoundStatus.Open, at, new() { [Gate("straight:7")] = 10_000 }, returned: null, result: null),
            Round(13, LiveBetRoundStatus.Voided, at, new() { [Gate("red")] = 10_000 }, returned: 10_000, result: null),
            Round(12, LiveBetRoundStatus.Settled, at, new() { [Gate("straight:19")] = 10_000, [Gate("black")] = 20_000 }, returned: 2_000_000, result: "19|straight:19=200"),
            Round(11, LiveBetRoundStatus.Settled, at, new() { [Gate("red")] = 10_000 }, returned: 999, result: "19|"),
        ];
        var notAddingUp = new List<long>();

        var history = RouletteLiveFrames.BetHistory(Rules, rounds, round => notAddingUp.Add(round.RoundId));

        Assert.Equal(
            """{"code":106,"bets":[""" +
            """{"roundNumber":14,"createdAt":"2026-11-18T01:02:03.456Z","status":"RUNNING","roundResult":"","betOption":"straight:7","betAmount":10000,"winAmount":0},""" +
            """{"roundNumber":12,"createdAt":"2026-11-18T01:02:03.456Z","status":"WIN","roundResult":"19","betOption":"straight:19","betAmount":10000,"winAmount":2000000},""" +
            """{"roundNumber":12,"createdAt":"2026-11-18T01:02:03.456Z","status":"LOSE","roundResult":"19","betOption":"black","betAmount":20000,"winAmount":0}]}""",
            history.ToJsonString());
        Assert.Equal([1_011L], notAddingUp);
    }

    [Fact]
    public void A_bet_is_the_pages_gates_each_with_a_whole_positive_amount_one_line_a_gate_and_anything_else_is_no_bet()
    {
        var lines = RouletteLiveSeat.LinesOf(Command("""[{"type":"trio:0_2_3","amount":10000},{"type":"red","amount":20000},{"type":"trio:0_2_3","amount":50000}]"""))!;
        Assert.Equal([new LiveBetLine(Gate("trio:0_2_3"), 60_000), new LiveBetLine(Gate("red"), 20_000)], lines);

        // The rebet: every gate of the page at once.
        var all = string.Join(',', RouletteLiveGates.All.Select(gate => $$"""{"type":"{{RouletteLiveGates.NameOf(gate)}}","amount":10000}"""));
        Assert.Equal(156, RouletteLiveSeat.LinesOf(Command($"[{all}]"))!.Count);

        foreach (var bets in new[]
                 {
                     "[]",
                     """[{"type":"red","amount":10000.5}]""",
                     """[{"type":"red","amount":"10000"}]""",
                     """[{"type":"red","amount":0}]""",
                     """[{"type":"red","amount":-10000}]""",
                     """[{"type":"red","amount":9007199254740992}]""",
                     """[{"type":"Red","amount":10000}]""",
                     """[{"type":"trio:0_3_2","amount":10000}]""",
                     """[{"type":"straight:0_1_2_3","amount":10000}]""",
                     """[{"type":"corner:0_1_2_3","amount":10000}]""",
                     """[{"amount":10000}]""",
                     """[10000]""",
                     $"[{all},{{\"type\":\"red\",\"amount\":1}}]",
                 })
        {
            Assert.Null(RouletteLiveSeat.LinesOf(Command(bets)));
        }

        Assert.Null(RouletteLiveSeat.LinesOf(new JsonObject { ["code"] = 200 }));
        Assert.Equal("Số dư của bạn không đủ", RouletteLiveSeat.RefusalWords(LiveBetRefusal.InsufficientFunds));
        Assert.Equal(10_000, RouletteLiveSeat.GiftOf(JsonNode.Parse("""{"amount":10000}""")!.AsObject()));
        Assert.Null(RouletteLiveSeat.GiftOf(JsonNode.Parse("""{"amount":15000}""")!.AsObject()));

        static JsonObject Command(string bets) =>
            JsonNode.Parse($$"""{"code":200,"tableId":"77886","gameId":"lctp_roulette_77886","bets":{{bets}}}""")!.AsObject();
    }

    [Fact]
    public void A_player_holds_at_most_32_straight_numbers_a_round_the_rest_of_the_board_free()
    {
        var thirtyTwo = Enumerable.Range(0, 32).Select(n => new LiveBetLine(Gate($"straight:{n}"), 10_000)).ToList();
        Assert.False(RouletteLiveSeat.OverStraightNumbers(new Dictionary<short, long>(), thirtyTwo));
        Assert.True(RouletteLiveSeat.OverStraightNumbers(new Dictionary<short, long>(), [.. thirtyTwo, new LiveBetLine(Gate("straight:32"), 10_000)]));

        // Those already held count; the same number again and the other gates do not.
        var held = Enumerable.Range(0, 31).ToDictionary(n => Gate($"straight:{n}"), _ => 10_000L);
        Assert.False(RouletteLiveSeat.OverStraightNumbers(held, [new LiveBetLine(Gate("straight:31"), 10_000), new LiveBetLine(Gate("straight:0"), 10_000), new LiveBetLine(Gate("red"), 10_000), new LiveBetLine(Gate("split:31_32"), 10_000)]));
        Assert.True(RouletteLiveSeat.OverStraightNumbers(held, [new LiveBetLine(Gate("straight:31"), 10_000), new LiveBetLine(Gate("straight:36"), 10_000)]));
    }

    [Fact]
    public void Its_config_gives_the_page_the_five_keys_it_reads_and_its_chat_room_checks_a_line_as_the_page_does()
    {
        var urls = new C5Urls(
            "https://game.example/", "https://game.example/gw/live/sport/", "https://game.example/api100/gameapi/public/user/refresh-money",
            "https://game.example/api100/gameapi/public/ranking?gameId=", "wss://game.example/ws/c5-live", "wss://game.example/ws/c5-chat",
            "https://game.example/gw/live/c5/stream-token");

        // The keys of r000/C5RoulletGameController.ts:80-86: api_domain and sport_domain have no fallback, the socket is c5_roulletlive_ws_url.
        Assert.Equal(
            """{"c5_roulletlive_ws_url":"wss://game.example/ws/c5-live","c5_chat_ws_url":"wss://game.example/ws/c5-chat","c5_stream_token_api_url":"https://game.example/gw/live/c5/stream-token","api_domain":"https://game.example/","sport_domain":"https://game.example/gw/live/sport/"}""",
            RouletteLiveConfig.Keys(urls).ToJsonString());
        Assert.Single(new C5BundleCatalog().All, bundle => bundle.Bundle == "c5-roullet");

        var room = RouletteLiveHosting.ChatRoom;
        Assert.Equal((435, "roulette_77886", 50_001L, 40, (int?)8), (room.GameId, room.C5RoomId, room.Rules.LeastBalance, room.Rules.MostLength, room.Rules.MostWordLength));
    }

    private static short Gate(string name) =>
        RouletteLiveGates.TryGateOf(name, out var gate) ? gate : throw new InvalidOperationException($"No gate {name}.");

    private static LiveDealerRound Dealer(long session, DateTimeOffset? closes, string? result = null, DateTimeOffset? recorded = null) =>
        new(session, result is not null, closes, "Lan", result, result is null ? null : recorded ?? Now, null);

    private static LiveBetRoundRecord Ours(long session, LiveBetRoundStatus status, DateTimeOffset closes) =>
        new(1_000 + session, 435, session, status, closes.AddSeconds(-27), closes, closes.AddSeconds(3), null, null, null, null, null);

    private static LiveTableView View(LiveDealerRound? dealer, LiveBetRoundRecord? round, Dictionary<short, long>? totals = null, int players = 0) =>
        new(1, new LiveTableRead(435, dealer, round, totals ?? [], players, new Dictionary<short, int>()), []);

    private static LivePlayerRound Round(long session, LiveBetRoundStatus status, DateTimeOffset at, Dictionary<short, long> stakes, long? returned, string? result) =>
        new(1_000 + session, session, status, null, at, null, stakes, stakes.Values.Sum(), returned, returned is null ? null : 0, result);
}
