using System.Text.Json.Nodes;
using Games.XocDia.C5Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.XocDia.C5;
using Platform.GameHost.Games.XocDia.C5Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Live.Shell;
using Platform.Infrastructure.Games.XocDia.C5Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// The C5 Xóc Đĩa page's frames, pure (docs/THIET-KE-XOC-DIA-C5.md §4; docs/HOP-DONG-XOC-DIA-C5.md §3): the page's state from the table as
/// the host read it — its result state named "result", not Bầu Cua's "showResults" (r000/C5XDLDataManager.ts:58-67) —, the betting it is
/// shown never outliving our close, the round it is shown held while the driver may still open the next, every frame the page reads with its
/// fields spelled as the client reads them, the commands it sends, and the version 321 as the host serves it (its CONFIG, its chat room).
/// </summary>
public sealed class XocDiaC5FramesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 1, 0, 0, TimeSpan.Zero);
    private static readonly LiveRoundTiming Timing = LiveRoundTiming.Default;
    private static readonly XocDiaC5LiveRules Rules = new();

    // The gates as the money layer stores them (the family's Gate + 1): 4_red 1, 3_red 2, even 3, 1_red 4, 0_red 5, odd 6, 2_red 7.
    private const short FourRed = 1;
    private const short Even = 3;
    private const short Odd = 6;
    private const short DoublePair = 7;

    [Fact]
    public void While_our_round_is_open_the_page_bets_with_the_whole_seconds_left_to_our_close()
    {
        var view = View(Dealer(5, Now.AddSeconds(20.4)), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17.4)), new() { [Even] = 10_000, [Odd] = 0, [DoublePair] = 20_000 }, players: 2);

        var scene = XocDiaC5Frames.SceneOf(view, Now, Timing, last: null);

        Assert.Equal("""{"code":101,"roundNumber":5,"state":"betting","dealerName":"Cheez","players":2,"tableBets":{"even":10000,"2_red":20000},"timer":17}""",
            XocDiaC5Frames.RoundUpdate(scene).ToJsonString());
    }

    [Fact]
    public void Under_a_second_before_our_close_the_page_reads_locked_so_its_last_betting_never_outlives_the_close()
    {
        Assert.Equal(("betting", 1), StateAt(Now.AddSeconds(1)));
        Assert.Equal(("locked", 0), StateAt(Now.AddMilliseconds(999)));
        Assert.Equal(("locked", 0), StateAt(Now));

        var locked = XocDiaC5Frames.RoundUpdate(XocDiaC5Frames.SceneOf(View(Dealer(5, Now.AddSeconds(3)), Ours(5, LiveBetRoundStatus.Open, Now)), Now, Timing, null));
        Assert.False(locked.ContainsKey("timer"));
        Assert.False(locked.ContainsKey("result"));
        Assert.False(locked.ContainsKey("multipliers"));

        static (string, int) StateAt(DateTimeOffset closes)
        {
            var scene = XocDiaC5Frames.SceneOf(View(Dealer(5, closes.AddSeconds(3)), Ours(5, LiveBetRoundStatus.Open, closes)), Now, Timing, null);
            return (scene.State, scene.Timer);
        }
    }

    [Fact]
    public void A_closed_round_waiting_for_the_dealer_is_locked()
    {
        var scene = XocDiaC5Frames.SceneOf(View(Dealer(5, Now.AddSeconds(-1)), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-4))), Now, Timing, null);
        Assert.Equal("locked", scene.State);
    }

    [Fact]
    public void The_dealers_result_shows_in_the_result_state_as_the_red_faces_string_and_no_betting_once_it_is_in()
    {
        var settled = XocDiaC5Frames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "2"), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23))), Now, Timing, null);
        Assert.Equal("""{"code":101,"roundNumber":5,"state":"result","dealerName":"Cheez","players":0,"tableBets":{},"result":"2"}""",
            XocDiaC5Frames.RoundUpdate(settled).ToJsonString());

        // A result recorded while our round still says open (the Dealer closed early): no betting is shown.
        var early = XocDiaC5Frames.SceneOf(View(Dealer(5, Now.AddSeconds(30), "0"), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(27))), Now, Timing, null);
        Assert.Equal(("result", "0"), (early.State, early.ResultRaw));

        // A result the page could not read is not shown.
        foreach (var unreadable in new[] { "5", " 2", "02", "even" })
        {
            var unread = XocDiaC5Frames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), unreadable), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-23))), Now, Timing, null);
            Assert.Equal(("locked", null), (unread.State, unread.ResultRaw));
        }
    }

    [Fact]
    public void A_new_dealer_round_without_ours_yet_holds_the_round_shown_while_the_driver_may_still_open_it()
    {
        var shown = XocDiaC5Frames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "3"), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23))), Now, Timing, null);
        var older = Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23));

        // 30 s of betting left: the driver may open ours ⇒ the page goes on with round 5.
        Assert.Same(shown, XocDiaC5Frames.SceneOf(View(Dealer(6, Now.AddSeconds(30)), older), Now, Timing, shown));

        // Less than our margin and the least window left: no round of ours will come ⇒ round 6, locked, nobody's money.
        var late = XocDiaC5Frames.SceneOf(View(Dealer(6, Now.AddSeconds(7.9)), older, new() { [Even] = 5 }, players: 3), Now, Timing, shown);
        Assert.Equal((6L, "locked", 0, 0), (late.RoundNumber, late.State, late.Players, late.TableBets.Count));

        // A page that was shown betting is never held in it.
        var betting = XocDiaC5Frames.SceneOf(View(Dealer(5, Now.AddSeconds(20)), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17))), Now, Timing, null);
        var held = XocDiaC5Frames.SceneOf(View(Dealer(6, Now.AddSeconds(30)), older), Now, Timing, betting);
        Assert.Equal((5L, "locked", 0), (held.RoundNumber, held.State, held.Timer));

        // No Dealer round seen yet.
        Assert.Same(XocDiaC5Scene.None, XocDiaC5Frames.SceneOf(View(null, null), Now, Timing, null));
    }

    [Fact]
    public void The_opening_frame_names_the_table_and_chat_room_the_page_must_use_and_its_last_results_newest_first()
    {
        var scene = XocDiaC5Frames.SceneOf(View(Dealer(9, Now.AddSeconds(25)), Ours(9, LiveBetRoundStatus.Open, Now.AddSeconds(22)), players: 1), Now, Timing, null);
        LiveResult[] results = [new(8, "3", Now, null), new(7, "not-a-result", Now, null), new(6, "0", Now, null)];

        var initial = XocDiaC5Frames.Initial(XocDiaC5Live.Table, scene, "alice", 9_920_000, results, new Dictionary<short, long> { [Even] = 10_000, [FourRed] = 50_000 });

        Assert.Equal(
            """{"code":100,"user":"alice","balance":9920000,"roundNumber":9,"tableId":"77786","chatRoomId":"xocdia_77786","history":[{"roundNumber":8,"result":"3"},{"roundNumber":6,"result":"0"}],"players":1,"userBets":{"4_red":50000,"even":10000}}""",
            initial.ToJsonString());

        var many = Enumerable.Range(1, 150).Select(i => new LiveResult(1_000 - i, "2", Now, null)).ToList();
        Assert.Equal(XocDiaC5Frames.HistoryLength, XocDiaC5Frames.Initial(XocDiaC5Live.Table, scene, "a", 0, many, new Dictionary<short, long>())["history"]!.AsArray().Count);
    }

    [Fact]
    public void The_money_frames_say_what_the_page_reads()
    {
        Assert.Equal("""{"code":103,"bets":{"4_red":50000,"even":10000,"2_red":20000}}""",
            XocDiaC5Frames.BetAccepted(new Dictionary<short, long> { [DoublePair] = 20_000, [FourRed] = 50_000, [Even] = 10_000 }).ToJsonString());
        Assert.Equal("""{"code":102,"balance":9990000}""", XocDiaC5Frames.Balance(9_990_000).ToJsonString());
        Assert.Equal("""{"code":104,"result":"2","win":{}}""", XocDiaC5Frames.WinResult("2", new Dictionary<short, long>()).ToJsonString());
        var error = XocDiaC5Frames.Error("Cược không hợp lệ");
        Assert.Equal((1, "Cược không hợp lệ"), (error["code"]!.GetValue<int>(), error["message"]!.GetValue<string>()));

        // What each gate brought back on "2" (Chẵn 1.96, Sấp Đôi 2.55, 4 Đỏ lost), only when the gates add up to what the round paid.
        var stakes = new Dictionary<short, long> { [FourRed] = 50_000, [Even] = 10_000, [DoublePair] = 20_000 };
        var returns = XocDiaC5Frames.GateReturns(Rules, "2", stakes, returned: 70_600)!;
        Assert.Equal("""{"code":104,"result":"2","win":{"even":19600,"2_red":51000}}""",
            XocDiaC5Frames.WinResult("2", XocDiaC5Frames.Wins(returns)).ToJsonString());
        Assert.Null(XocDiaC5Frames.GateReturns(Rules, "2", stakes, returned: 70_601));
        Assert.Null(XocDiaC5Frames.GateReturns(Rules, "5", stakes, returned: 70_600));

        Assert.Equal("""{"code":114,"data":[{"displayName":"alice","amount":10000}]}""",
            XocDiaC5Frames.TipRanking([new LiveTipper(1, "alice", 10_000)]).ToJsonString());
    }

    [Fact]
    public void The_bet_history_shows_each_gate_of_each_round_in_play_or_settled_and_not_a_refunded_one()
    {
        var at = new DateTimeOffset(2026, 11, 17, 1, 2, 3, 456, TimeSpan.Zero);
        LivePlayerRound[] rounds =
        [
            Round(14, LiveBetRoundStatus.Open, at, new() { [Odd] = 10_000 }, returned: null, result: null),
            Round(13, LiveBetRoundStatus.Voided, at, new() { [Even] = 10_000 }, returned: 10_000, result: null),
            Round(12, LiveBetRoundStatus.Settled, at, new() { [DoublePair] = 20_000, [FourRed] = 50_000, [Even] = 10_000 }, returned: 70_600, result: "2"),
            Round(11, LiveBetRoundStatus.Settled, at, new() { [Even] = 10_000 }, returned: 999, result: "4"),
        ];
        var notAddingUp = new List<long>();

        var history = XocDiaC5Frames.BetHistory(Rules, rounds, round => notAddingUp.Add(round.RoundId));

        Assert.Equal(
            """{"code":106,"bets":[""" +
            """{"roundNumber":14,"createdAt":"2026-11-17T01:02:03.456Z","status":"RUNNING","roundResult":"","betOption":"odd","betAmount":10000,"winAmount":0},""" +
            """{"roundNumber":12,"createdAt":"2026-11-17T01:02:03.456Z","status":"LOSE","roundResult":"2","betOption":"4_red","betAmount":50000,"winAmount":0},""" +
            """{"roundNumber":12,"createdAt":"2026-11-17T01:02:03.456Z","status":"WIN","roundResult":"2","betOption":"even","betAmount":10000,"winAmount":19600},""" +
            """{"roundNumber":12,"createdAt":"2026-11-17T01:02:03.456Z","status":"WIN","roundResult":"2","betOption":"2_red","betAmount":20000,"winAmount":51000}]}""",
            history.ToJsonString());
        Assert.Equal([1_011L], notAddingUp);
    }

    [Fact]
    public void A_bet_is_one_to_seven_gates_each_with_a_whole_positive_amount_and_anything_else_is_no_bet()
    {
        var lines = XocDiaC5Seat<XocDiaC5Live>.LinesOf(Command("""[{"type":"even","amount":10000},{"type":"2_red","amount":20000}]"""))!;
        Assert.Equal([new LiveBetLine(Even, 10_000), new LiveBetLine(DoublePair, 20_000)], lines);

        // The page's rebet of every gate: seven lines.
        Assert.Equal(7, XocDiaC5Seat<XocDiaC5Live>.LinesOf(Command(
            """[{"type":"odd","amount":10000},{"type":"even","amount":10000},{"type":"0_red","amount":10000},{"type":"1_red","amount":10000},{"type":"2_red","amount":10000},{"type":"3_red","amount":10000},{"type":"4_red","amount":10000}]"""))!.Count);

        foreach (var bets in new[]
                 {
                     "[]",
                     """[{"type":"even","amount":10000.5}]""",
                     """[{"type":"even","amount":"10000"}]""",
                     """[{"type":"even","amount":0}]""",
                     """[{"type":"even","amount":-10000}]""",
                     """[{"type":"even","amount":9007199254740992}]""",
                     """[{"type":"Even","amount":10000}]""",
                     """[{"type":"EVEN","amount":10000}]""",
                     """[{"type":"5_red","amount":10000}]""",
                     """[{"amount":10000}]""",
                     """[10000]""",
                     """[{"type":"odd","amount":1},{"type":"odd","amount":1},{"type":"odd","amount":1},{"type":"odd","amount":1},{"type":"odd","amount":1},{"type":"odd","amount":1},{"type":"odd","amount":1},{"type":"odd","amount":1}]""",
                 })
        {
            Assert.Null(XocDiaC5Seat<XocDiaC5Live>.LinesOf(Command(bets)));
        }

        Assert.Null(XocDiaC5Seat<XocDiaC5Live>.LinesOf(new JsonObject { ["code"] = 200 }));
        Assert.Equal("Số dư của bạn không đủ", XocDiaC5Seat<XocDiaC5Live>.RefusalWords(LiveBetRefusal.InsufficientFunds));
        Assert.Equal("Cược tối đa 500M/cửa", XocDiaC5Seat<XocDiaC5Live>.RefusalWords(LiveBetRefusal.OverGateLimit));

        static JsonObject Command(string bets) => JsonNode.Parse($$"""{"code":200,"gameId":"xd_77786","tableId":"77786","bets":{{bets}}}""")!.AsObject();
    }

    [Fact]
    public void A_tip_is_one_of_the_pages_twelve_gifts_and_nothing_else()
    {
        foreach (var gift in new long[] { 1_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000 })
        {
            Assert.Equal(gift, XocDiaC5Seat<XocDiaC5Live>.GiftOf(Tip(gift.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        }

        foreach (var other in new[] { "0", "3000", "-1000", "1000.5", "\"10000\"", "50000000" })
        {
            Assert.Null(XocDiaC5Seat<XocDiaC5Live>.GiftOf(Tip(other)));
        }

        static JsonObject Tip(string amount) =>
            JsonNode.Parse($$"""{"amount":{{amount}},"code":201,"gameId":"xd_77786","roomId":"xocdia_77786","tableId":"77786"}""")!.AsObject();
    }

    [Fact]
    public void Version_321_is_served_on_its_pages_names_with_its_chat_rooms_rules()
    {
        // r007/C5XDLConfig.ts:18, 20, 28, 42; its chat box's 60 (scenes/C5XocDiaLiveScene.scene:12847).
        Assert.Equal(new XocDiaC5Table(321, "xd_77786", "77786", "xocdia_77786", 60, "Xóc Đĩa Techplay", "XocDia:C5Live:Bots"), XocDiaC5Live.Table);
        var room = XocDiaC5Hosting.ChatRoomOf(XocDiaC5Live.Table);
        Assert.Equal((321, "xocdia_77786", 50_001L, 60, (int?)8), (room.GameId, room.C5RoomId, room.Rules.LeastBalance, room.Rules.MostLength, room.Rules.MostWordLength));
    }

    [Fact]
    public void Its_config_gives_the_page_every_key_it_reads_at_the_cores_urls_and_no_video_key()
    {
        var urls = new C5Urls(
            "https://game.example/", "https://game.example/gw/live/sport/", "https://game.example/api100/gameapi/public/user/refresh-money",
            "https://game.example/api100/gameapi/public/ranking?gameId=", "wss://game.example/ws/c5-live", "wss://game.example/ws/c5-chat",
            "https://game.example/gw/live/c5/stream-token");

        // The keys of r000/C5XDLGameController.ts:77-85, the video's two left out.
        Assert.Equal(
            """{"c5_xocdialive_ws_url":"wss://game.example/ws/c5-live","c5_xocdialive_chat_ws_url":"wss://game.example/ws/c5-chat","c5_xocdialive_stream_token_api_url":"https://game.example/gw/live/c5/stream-token","api_domain":"https://game.example/","sport_domain":"https://game.example/gw/live/sport/"}""",
            XocDiaC5LiveConfig.Keys(urls).ToJsonString());

        // The bundle, as the client spells it, listed once in the core's catalog.
        Assert.Single(new C5BundleCatalog().All, bundle => bundle.Bundle == "c5-xocdialivestream");
        Assert.Equal("c5-xocdialivestream", XocDiaC5LiveConfig.Bundle);
    }

    private static LiveDealerRound Dealer(long session, DateTimeOffset? closes, string? result = null) =>
        new(session, result is not null, closes, "Cheez", result, result is null ? null : Now, null);

    private static LiveBetRoundRecord Ours(long session, LiveBetRoundStatus status, DateTimeOffset closes) =>
        new(1_000 + session, 321, session, status, closes.AddSeconds(-27), closes, closes.AddSeconds(3), null, null, null, null, null);

    private static LiveTableView View(LiveDealerRound? dealer, LiveBetRoundRecord? round, Dictionary<short, long>? totals = null, int players = 0) =>
        new(1, new LiveTableRead(321, dealer, round, totals ?? [], players, new Dictionary<short, int>()), []);

    private static LivePlayerRound Round(long session, LiveBetRoundStatus status, DateTimeOffset at, Dictionary<short, long> stakes, long? returned, string? result) =>
        new(1_000 + session, session, status, null, at, null, stakes, stakes.Values.Sum(), returned, returned is null ? null : 0, result);
}
