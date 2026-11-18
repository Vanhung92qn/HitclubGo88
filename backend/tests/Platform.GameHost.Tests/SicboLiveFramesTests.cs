using System.Text.Json.Nodes;
using Games.Sicbo.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.Sicbo.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Live.Shell;
using Platform.Infrastructure.Games.Sicbo.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sicbo Live's frames, pure (docs/THIET-KE-SICBO-LIVE.md §4; docs/HOP-DONG-SICBO-LIVE.md §3): the page's state from the table as the host
/// read it — betting never outliving our close, <c>starting</c> between a result and the next betting (the page clears its board only then),
/// <c>locked</c> otherwise — and every frame the page reads with its fields spelled as the client reads them.
/// </summary>
public sealed class SicboLiveFramesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 1, 0, 0, TimeSpan.Zero);
    private static readonly LiveRoundTiming Timing = LiveRoundTiming.Default;
    private static readonly SicboLiveRules Rules = new();

    [Fact]
    public void While_our_round_is_open_the_page_bets_with_the_whole_seconds_left_to_our_close()
    {
        var view = View(Dealer(5, Now.AddSeconds(20.4)), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17.4)), new() { [3] = 10_000, [1] = 0, [39] = 20_000 }, players: 2);

        var scene = SicboLiveFrames.SceneOf(view, Now, Timing);

        Assert.Equal(
            """{"code":101,"tableId":"77783","roundId":"77783-5","roundNumber":5,"state":"betting","timer":17,"dealerName":"Gol","qbPlayerCount":2,"tableBets":{"big":10000,"points:4":20000}}""",
            SicboLiveFrames.RoundUpdate(scene).ToJsonString());
        Assert.False(scene.Finished);
    }

    [Fact]
    public void Under_a_second_before_our_close_the_page_reads_locked_so_its_last_betting_never_outlives_the_close()
    {
        Assert.Equal(("betting", 1), StateAt(Now.AddSeconds(1)));
        Assert.Equal(("locked", 0), StateAt(Now.AddMilliseconds(999)));
        Assert.Equal(("locked", 0), StateAt(Now));

        static (string, int) StateAt(DateTimeOffset closes)
        {
            var scene = SicboLiveFrames.SceneOf(View(Dealer(5, closes.AddSeconds(3)), Ours(5, LiveBetRoundStatus.Open, closes)), Now, Timing);
            return (scene.State, scene.Timer);
        }
    }

    [Fact]
    public void A_closed_or_frozen_round_waiting_for_the_dealer_is_locked_and_tablebets_is_always_there()
    {
        foreach (var status in new[] { LiveBetRoundStatus.Closed, LiveBetRoundStatus.Voiding })
        {
            var scene = SicboLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-1)), Ours(5, status, Now.AddSeconds(-4))), Now, Timing);
            Assert.Equal("locked", scene.State);
            Assert.False(scene.Finished);
            Assert.Equal("{}", SicboLiveFrames.RoundUpdate(scene)["tableBets"]!.ToJsonString());
        }
    }

    [Fact]
    public void A_result_in_with_our_round_ended_is_finished_and_starting_while_one_still_closed_stays_locked()
    {
        foreach (var ended in new LiveBetRoundRecord?[] { Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23)), Ours(5, LiveBetRoundStatus.Voided, Now.AddSeconds(-23)), null })
        {
            var scene = SicboLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "144"), ended), Now, Timing);
            Assert.Equal("starting", scene.State);
            Assert.True(scene.Finished);
            Assert.Equal("144", scene.ResultRaw);
        }

        // Our round not settled yet: the page waits locked, the 104 is not due.
        var waiting = SicboLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "144"), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-23))), Now, Timing);
        Assert.Equal(("locked", false), (waiting.State, waiting.Finished));

        // A result recorded while our round still says open (the Dealer closed early): no betting.
        var early = SicboLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(30), "144"), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(27))), Now, Timing);
        Assert.Equal("locked", early.State);

        // A result the rules cannot read is never shown and never finished.
        var unread = SicboLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "1,4,4"), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23))), Now, Timing);
        Assert.Equal(("locked", false, (string?)null), (unread.State, unread.Finished, unread.ResultRaw));
    }

    [Fact]
    public void A_new_dealer_round_without_ours_is_starting_while_the_driver_may_still_open_it_and_locked_once_too_late()
    {
        var openable = Now + Timing.CloseMargin + Timing.LeastWindow + TimeSpan.FromSeconds(1);
        var scene = SicboLiveFrames.SceneOf(View(Dealer(6, openable), null), Now, Timing);
        Assert.Equal(("starting", 6L), (scene.State, scene.RoundNumber));

        var late = Now + Timing.CloseMargin + Timing.LeastWindow;
        Assert.Equal("locked", SicboLiveFrames.SceneOf(View(Dealer(6, late), null), Now, Timing).State);
        Assert.Equal("starting", SicboLiveFrames.SceneOf(View(null, null), Now, Timing).State);
    }

    [Fact]
    public void The_opening_frame_names_the_player_the_chat_room_and_the_dealers_readable_results_newest_first()
    {
        var results = new List<LiveResult>
        {
            new(9, "145", Now, null),
            new(8, "1,4,4", Now, null),
            new(7, "444", Now, null),
        };
        var scene = SicboLiveFrames.SceneOf(View(Dealer(10, Now.AddSeconds(20)), Ours(10, LiveBetRoundStatus.Open, Now.AddSeconds(17)), new() { [3] = 50_000 }, players: 4), Now, Timing);

        var frame = SicboLiveFrames.Subscribe(scene, "Hung", results, new Dictionary<short, long> { [3] = 50_000, [39] = 0 });
        Assert.Equal("Hùng", SicboLiveFrames.Subscribe(scene, "Hùng", results, new Dictionary<short, long>())["user"]!.GetValue<string>());

        Assert.Equal(
            """{"code":100,"tableId":"77783","user":"Hung","roundNumber":10,"roundId":"77783-10","chatRoomId":"sicbo_77783","history":[{"roundId":"77783-9","roundNumber":9,"result":"145"},{"roundId":"77783-7","roundNumber":7,"result":"444"}],"qbPlayerCount":4,"userBets":{"big":50000}}""",
            frame.ToJsonString());

        var many = Enumerable.Range(0, 150).Select(i => new LiveResult(1_000 - i, "123", Now, null)).ToList();
        Assert.Equal(SicboLiveFrames.HistoryLength, SicboLiveFrames.Subscribe(scene, "A", many, new Dictionary<short, long>())["history"]!.AsArray().Count);

        // A player called "Anonymous" would read as a dead ticket on the page (r000/C5SBL_WebSocketHandler.ts:18).
        Assert.Equal("Anonymous ", SicboLiveFrames.Subscribe(scene, "Anonymous", results, new Dictionary<short, long>())["user"]!.GetValue<string>());
    }

    [Fact]
    public void The_finish_frame_names_every_winning_gate_and_the_players_wins_with_the_stake()
    {
        var frame = SicboLiveFrames.Finish(843902, "444", SicboLiveFrames.WinOptions(Rules, "444"), new Dictionary<short, long> { [8] = 90_000, [3] = 0 });

        Assert.Equal(
            """{"code":104,"tableId":"77783","roundId":"77783-843902","result":"444","win_options":["s_pair:4","triple","s_triple:4","dice:4","points:12"],"win":{"s_pair:4":90000}}""",
            frame.ToJsonString());
        Assert.Empty(SicboLiveFrames.WinOptions(Rules, "4,4,4"));
    }

    [Fact]
    public void A_settled_rounds_gates_are_priced_by_the_rules_and_must_add_up_to_what_was_paid()
    {
        var stakes = new Dictionary<short, long> { [3] = 100_000, [4] = 50_000, [38] = 10_000 };
        // 156: Tài 2×, Xỉu 0, Mặt 6 once 2×.
        Assert.Equal(new Dictionary<short, long> { [3] = 200_000, [4] = 0, [38] = 20_000 }, SicboLiveFrames.GateReturns(Rules, "156", stakes, 220_000));
        Assert.Null(SicboLiveFrames.GateReturns(Rules, "156", stakes, 219_999));
        Assert.Null(SicboLiveFrames.GateReturns(Rules, "1,5,6", stakes, 220_000));
    }

    [Fact]
    public void The_bet_history_draws_settled_rounds_with_each_gates_return_and_tells_refunded_ones_the_page_leaves_out()
    {
        var notAddingUp = new List<long>();
        var rounds = new List<LivePlayerRound>
        {
            Round(14, LiveBetRoundStatus.Voided, new() { [3] = 10_000 }, returned: 10_000, result: null),
            Round(12, LiveBetRoundStatus.Settled, new() { [8] = 10_000, [3] = 20_000 }, returned: 90_000, result: "444"),
            Round(11, LiveBetRoundStatus.Settled, new() { [3] = 20_000 }, returned: 1, result: "156"),
        };

        var history = SicboLiveFrames.BetHistory(Rules, rounds, round => notAddingUp.Add(round.RoundId));

        Assert.Equal(
            """{"code":116,"rounds":{"data":[""" +
            """{"roundStatus":"REFUNDED","roundNumber":14,"bets":[{"betOption":"big","betAmount":10000,"winAmount":10000}]},""" +
            """{"roundStatus":"CONCLUDED","roundNumber":12,"bets":[{"betOption":"big","betAmount":20000,"winAmount":0},{"betOption":"s_pair:4","betAmount":10000,"winAmount":90000}],"roundResult":"444"}]}}""",
            history.ToJsonString());
        Assert.Equal([1_011L], notAddingUp);
    }

    [Fact]
    public void A_bet_is_one_to_52_named_gates_each_with_a_whole_positive_amount_and_anything_else_is_no_bet()
    {
        var lines = SicboLiveSeat.LinesOf(Command("""[{"type":"big","amount":10000},{"type":"points:4","amount":20000},{"type":"pair:56","amount":10000}]"""))!;
        Assert.Equal([new LiveBetLine(3, 10_000), new LiveBetLine(39, 20_000), new LiveBetLine(32, 10_000)], lines);
        Assert.Equal(52, SicboLiveSeat.LinesOf(Command("[" + string.Join(',', SicboLiveGates.All.Select(gate => $$"""{"type":"{{SicboLiveGates.NameOf(gate)}}","amount":10000}""")) + "]"))!.Count);

        foreach (var bets in new[]
                 {
                     "[]",
                     """[{"type":"big","amount":10000.5}]""",
                     """[{"type":"big","amount":"10000"}]""",
                     """[{"type":"big","amount":0}]""",
                     """[{"type":"big","amount":-10000}]""",
                     """[{"type":"big","amount":9007199254740992}]""",
                     """[{"type":"BIG","amount":10000}]""",
                     """[{"type":"pair:65","amount":10000}]""",
                     """[{"amount":10000}]""",
                     """[10000]""",
                     "[" + string.Join(',', Enumerable.Repeat("""{"type":"big","amount":10000}""", 53)) + "]",
                 })
        {
            Assert.Null(SicboLiveSeat.LinesOf(Command(bets)));
        }

        Assert.Null(SicboLiveSeat.LinesOf(new JsonObject { ["code"] = 200 }));
        Assert.Equal(10_000, SicboLiveSeat.GiftOf(JsonNode.Parse("""{"code":201,"amount":10000}""")!.AsObject()));
        Assert.Null(SicboLiveSeat.GiftOf(JsonNode.Parse("""{"code":201,"amount":15000}""")!.AsObject()));
        Assert.Equal("Bạn không thể cược quá 500M một cửa!", SicboLiveSeat.RefusalWords(LiveBetRefusal.OverGateLimit));
        Assert.Equal("Không thể cược hai cửa đối nhau trong một ván!", SicboLiveSeat.RefusalWords(LiveBetRefusal.ExclusiveGate));

        static JsonObject Command(string bets) => JsonNode.Parse($$"""{"code":200,"tableId":"77783","gameId":"sb_77783","bets":{{bets}}}""")!.AsObject();
    }

    [Fact]
    public void The_bundles_config_points_every_key_its_page_reads_at_the_cores_urls_and_is_listed_once()
    {
        var urls = new C5Urls(
            "https://h/", "https://h/gw/live/sport/", "https://h/api100/gameapi/public/user/refresh-money", "https://h/api100/gameapi/public/ranking?gameId=",
            "wss://h/ws/c5-live", "wss://h/ws/c5-chat", "https://h/gw/live/c5/stream-token");

        Assert.Equal(
            """{"c5_sicbolive_ws_url":"wss://h/ws/c5-live","c5_sicbolive_chat_ws_url":"wss://h/ws/c5-chat","c5_sicbolive_stream_token_api_url":"https://h/gw/live/c5/stream-token","api_domain":"https://h/","sport_domain":"https://h/gw/live/sport/","refresh_money_url":"https://h/api100/gameapi/public/user/refresh-money","ranking_url":"https://h/api100/gameapi/public/ranking?gameId="}""",
            SicboLiveConfig.Keys(urls).ToJsonString());
        Assert.Single(new C5BundleCatalog().All, bundle => bundle.Bundle == "c5-sicbo-livestream");
    }

    private static LiveDealerRound Dealer(long session, DateTimeOffset? closes, string? result = null) =>
        new(session, result is not null, closes, "Gol", result, result is null ? null : Now, null);

    private static LiveBetRoundRecord Ours(long session, LiveBetRoundStatus status, DateTimeOffset closes) =>
        new(1_000 + session, 322, session, status, closes.AddSeconds(-27), closes, closes.AddSeconds(3), null, null, null, null, null);

    private static LiveTableView View(LiveDealerRound? dealer, LiveBetRoundRecord? round, Dictionary<short, long>? totals = null, int players = 0) =>
        new(1, new LiveTableRead(322, dealer, round, totals ?? [], players, new Dictionary<short, int>()), []);

    private static LivePlayerRound Round(long session, LiveBetRoundStatus status, Dictionary<short, long> stakes, long? returned, string? result) =>
        new(1_000 + session, session, status, null, Now, null, stakes, stakes.Values.Sum(), returned, returned is null ? null : 0, result);
}
