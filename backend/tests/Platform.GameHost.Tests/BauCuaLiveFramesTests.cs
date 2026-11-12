using System.Text.Json.Nodes;
using Games.BauCua.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.BauCua.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Live's frames, pure (docs/THIET-KE-BAU-CUA-LIVE.md §4; docs/HOP-DONG-BAU-CUA-LIVE.md §3): the page's state from the table as the
/// host read it, the betting it is shown never outliving our close, the round it is shown held while the driver may still open the next,
/// and every frame the page reads with its fields spelled as the client reads them.
/// </summary>
public sealed class BauCuaLiveFramesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 1, 0, 0, TimeSpan.Zero);
    private static readonly LiveRoundTiming Timing = LiveRoundTiming.Default;
    private static readonly BauCuaLiveRules Rules = new();

    [Fact]
    public void While_our_round_is_open_the_page_bets_with_the_whole_seconds_left_to_our_close()
    {
        var view = View(Dealer(5, Now.AddSeconds(20.4)), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17.4)), new() { [1] = 10_000, [3] = 0, [5] = 20_000 }, players: 2);

        var scene = BauCuaLiveFrames.SceneOf(view, Now, Timing, last: null);

        Assert.Equal("""{"code":101,"roundNumber":5,"state":"betting","dealerName":"Lan","players":2,"tableBets":{"deer":10000,"crab":20000},"timer":17}""",
            BauCuaLiveFrames.RoundUpdate(scene).ToJsonString());
    }

    [Fact]
    public void Under_a_second_before_our_close_the_page_reads_locked_so_its_last_betting_never_outlives_the_close()
    {
        Assert.Equal(("betting", 1), StateAt(Now.AddSeconds(1)));
        Assert.Equal(("locked", 0), StateAt(Now.AddMilliseconds(999)));
        Assert.Equal(("locked", 0), StateAt(Now));

        var locked = BauCuaLiveFrames.RoundUpdate(BauCuaLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(3)), Ours(5, LiveBetRoundStatus.Open, Now)), Now, Timing, null));
        Assert.False(locked.ContainsKey("timer"));
        Assert.False(locked.ContainsKey("result"));

        static (string, int) StateAt(DateTimeOffset closes)
        {
            var scene = BauCuaLiveFrames.SceneOf(View(Dealer(5, closes.AddSeconds(3)), Ours(5, LiveBetRoundStatus.Open, closes)), Now, Timing, null);
            return (scene.State, scene.Timer);
        }
    }

    [Fact]
    public void A_closed_round_waiting_for_the_dealer_is_locked()
    {
        var scene = BauCuaLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-1)), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-4))), Now, Timing, null);
        Assert.Equal("locked", scene.State);
    }

    [Fact]
    public void The_dealers_result_shows_as_an_array_of_three_animals_and_no_betting_once_it_is_in()
    {
        var settled = BauCuaLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "gourd-fish-deer"), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23))), Now, Timing, null);
        Assert.Equal("""{"code":101,"roundNumber":5,"state":"showResults","dealerName":"Lan","players":0,"tableBets":{},"result":["gourd","fish","deer"]}""",
            BauCuaLiveFrames.RoundUpdate(settled).ToJsonString());
        Assert.Equal("gourd-fish-deer", settled.ResultRaw);

        // A result recorded while our round still says open (the Dealer closed early): no betting is shown.
        var early = BauCuaLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(30), "gourd-fish-deer"), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(27))), Now, Timing, null);
        Assert.Equal("showResults", early.State);

        // A result the rules cannot read is not shown.
        var unread = BauCuaLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "Gourd-fish"), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-23))), Now, Timing, null);
        Assert.Equal("locked", unread.State);
        Assert.Null(unread.Result);
    }

    [Fact]
    public void A_new_dealer_round_without_ours_yet_holds_the_round_shown_while_the_driver_may_still_open_it()
    {
        var shown = BauCuaLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "gourd-fish-deer"), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23))), Now, Timing, null);
        var older = Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23));

        // 30 s of betting left: the driver may open ours ⇒ the page goes on with round 5.
        Assert.Same(shown, BauCuaLiveFrames.SceneOf(View(Dealer(6, Now.AddSeconds(30)), older), Now, Timing, shown));

        // Less than our margin and the least window left: no round of ours will come ⇒ round 6, locked, nobody's money.
        var late = BauCuaLiveFrames.SceneOf(View(Dealer(6, Now.AddSeconds(7.9)), older, new() { [1] = 5 }, players: 3), Now, Timing, shown);
        Assert.Equal((6L, "locked", 0, 0), (late.RoundNumber, late.State, late.Players, late.TableBets.Count));

        // A page that was shown betting is never held in it.
        var betting = BauCuaLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(20)), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17))), Now, Timing, null);
        var held = BauCuaLiveFrames.SceneOf(View(Dealer(6, Now.AddSeconds(30)), older), Now, Timing, betting);
        Assert.Equal((5L, "locked", 0), (held.RoundNumber, held.State, held.Timer));

        // No Dealer round seen yet.
        Assert.Same(BauCuaLiveScene.None, BauCuaLiveFrames.SceneOf(View(null, null), Now, Timing, null));
    }

    [Fact]
    public void The_opening_frame_names_the_table_and_chat_room_the_page_must_use_and_its_last_results_newest_first()
    {
        var scene = BauCuaLiveFrames.SceneOf(View(Dealer(9, Now.AddSeconds(25)), Ours(9, LiveBetRoundStatus.Open, Now.AddSeconds(22)), players: 1), Now, Timing, null);
        LiveResult[] results = [new(8, "crab-deer-chicken", Now, null), new(7, "not-a-result", Now, null), new(6, "gourd-gourd-chicken", Now, null)];

        var initial = BauCuaLiveFrames.Initial(scene, "alice", 9_920_000, results, new Dictionary<short, long> { [3] = 10_000, [1] = 50_000 });

        Assert.Equal(
            """{"code":100,"user":"alice","balance":9920000,"roundNumber":9,"tableId":"77784","chatRoomId":"bau_cua_77784","history":[{"roundNumber":8,"result":"crab-deer-chicken"},{"roundNumber":6,"result":"gourd-gourd-chicken"}],"players":1,"userBets":{"deer":50000,"chicken":10000}}""",
            initial.ToJsonString());

        var many = Enumerable.Range(1, 150).Select(i => new LiveResult(1_000 - i, "deer-deer-deer", Now, null)).ToList();
        Assert.Equal(BauCuaLiveFrames.HistoryLength, BauCuaLiveFrames.Initial(scene, "a", 0, many, new Dictionary<short, long>())["history"]!.AsArray().Count);
    }

    [Fact]
    public void The_money_frames_say_what_the_page_reads()
    {
        Assert.Equal("""{"code":103,"bets":{"deer":50000,"chicken":10000,"crab":20000}}""",
            BauCuaLiveFrames.BetAccepted(new Dictionary<short, long> { [5] = 20_000, [1] = 50_000, [3] = 10_000 }).ToJsonString());
        Assert.Equal("""{"code":102,"balance":9990000}""", BauCuaLiveFrames.Balance(9_990_000).ToJsonString());
        Assert.Equal("""{"code":104,"result":"chicken-chicken-crab","win":{}}""",
            BauCuaLiveFrames.WinResult("chicken-chicken-crab", new Dictionary<short, long>()).ToJsonString());
        Assert.Equal("""{"code":114,"data":[]}""", BauCuaLiveFrames.TipRanking().ToJsonString());
        var error = BauCuaLiveFrames.Error("Cược không hợp lệ");
        Assert.Equal((1, "Cược không hợp lệ"), (error["code"]!.GetValue<int>(), error["message"]!.GetValue<string>()));

        // What each gate brought back, from the rules on the result, only when the gates add up to what the round paid.
        var stakes = new Dictionary<short, long> { [1] = 50_000, [3] = 10_000, [5] = 20_000 };
        var returns = BauCuaLiveFrames.GateReturns(Rules, "chicken-chicken-crab", stakes, returned: 70_000)!;
        Assert.Equal("""{"code":104,"result":"chicken-chicken-crab","win":{"chicken":30000,"crab":40000}}""",
            BauCuaLiveFrames.WinResult("chicken-chicken-crab", BauCuaLiveFrames.Wins(returns)).ToJsonString());
        Assert.Null(BauCuaLiveFrames.GateReturns(Rules, "chicken-chicken-crab", stakes, returned: 70_001));
        Assert.Null(BauCuaLiveFrames.GateReturns(Rules, "chicken-crab", stakes, returned: 70_000));
    }

    [Fact]
    public void The_bet_history_shows_each_gate_of_each_round_in_play_or_settled_and_not_a_refunded_one()
    {
        var at = new DateTimeOffset(2026, 11, 13, 1, 2, 3, 456, TimeSpan.Zero);
        LivePlayerRound[] rounds =
        [
            Round(14, LiveBetRoundStatus.Open, at, new() { [6] = 10_000 }, returned: null, result: null),
            Round(13, LiveBetRoundStatus.Voided, at, new() { [2] = 10_000 }, returned: 10_000, result: null),
            Round(12, LiveBetRoundStatus.Settled, at, new() { [5] = 20_000, [1] = 50_000, [3] = 10_000 }, returned: 70_000, result: "chicken-chicken-crab"),
            Round(11, LiveBetRoundStatus.Settled, at, new() { [1] = 10_000 }, returned: 999, result: "deer-fish-fish"),
        ];
        var notAddingUp = new List<long>();

        var history = BauCuaLiveFrames.BetHistory(Rules, rounds, round => notAddingUp.Add(round.RoundId));

        Assert.Equal(
            """{"code":106,"bets":[""" +
            """{"roundNumber":14,"createdAt":"2026-11-13T01:02:03.456Z","status":"RUNNING","roundResult":"","betOption":"shrimp","betAmount":10000,"winAmount":0},""" +
            """{"roundNumber":12,"createdAt":"2026-11-13T01:02:03.456Z","status":"LOSE","roundResult":"chicken-chicken-crab","betOption":"deer","betAmount":50000,"winAmount":0},""" +
            """{"roundNumber":12,"createdAt":"2026-11-13T01:02:03.456Z","status":"WIN","roundResult":"chicken-chicken-crab","betOption":"chicken","betAmount":10000,"winAmount":30000},""" +
            """{"roundNumber":12,"createdAt":"2026-11-13T01:02:03.456Z","status":"WIN","roundResult":"chicken-chicken-crab","betOption":"crab","betAmount":20000,"winAmount":40000}]}""",
            history.ToJsonString());
        Assert.Equal([1_011L], notAddingUp);
    }

    [Fact]
    public void A_bet_is_one_to_six_animals_each_with_a_whole_positive_amount_and_anything_else_is_no_bet()
    {
        var lines = BauCuaLiveSeat.LinesOf(Command("""[{"type":"chicken","amount":10000},{"type":"crab","amount":20000}]"""))!;
        Assert.Equal([new LiveBetLine(3, 10_000), new LiveBetLine(5, 20_000)], lines);

        foreach (var bets in new[]
                 {
                     "[]",
                     """[{"type":"chicken","amount":10000.5}]""",
                     """[{"type":"chicken","amount":"10000"}]""",
                     """[{"type":"chicken","amount":0}]""",
                     """[{"type":"chicken","amount":-10000}]""",
                     """[{"type":"chicken","amount":9007199254740992}]""",
                     """[{"type":"Chicken","amount":10000}]""",
                     """[{"type":"rooster","amount":10000}]""",
                     """[{"amount":10000}]""",
                     """[10000]""",
                     """[{"type":"deer","amount":1},{"type":"deer","amount":1},{"type":"deer","amount":1},{"type":"deer","amount":1},{"type":"deer","amount":1},{"type":"deer","amount":1},{"type":"deer","amount":1}]""",
                 })
        {
            Assert.Null(BauCuaLiveSeat.LinesOf(Command(bets)));
        }

        Assert.Null(BauCuaLiveSeat.LinesOf(new JsonObject { ["code"] = 200 }));
        Assert.Equal("Số dư của bạn không đủ", BauCuaLiveSeat.RefusalWords(LiveBetRefusal.InsufficientFunds));
        Assert.Equal("Cược tối đa 500M/cửa", BauCuaLiveSeat.RefusalWords(LiveBetRefusal.OverGateLimit));

        static JsonObject Command(string bets) => JsonNode.Parse($$"""{"code":200,"tableId":"77784","bets":{{bets}},"gameId":"bc_77784"}""")!.AsObject();
    }

    private static LiveDealerRound Dealer(long session, DateTimeOffset? closes, string? result = null) =>
        new(session, result is not null, closes, "Lan", result, result is null ? null : Now, null);

    private static LiveBetRoundRecord Ours(long session, LiveBetRoundStatus status, DateTimeOffset closes) =>
        new(1_000 + session, 323, session, status, closes.AddSeconds(-27), closes, closes.AddSeconds(3), null, null, null, null, null);

    private static LiveTableView View(LiveDealerRound? dealer, LiveBetRoundRecord? round, Dictionary<short, long>? totals = null, int players = 0) =>
        new(1, new LiveTableRead(323, dealer, round, totals ?? [], players, new Dictionary<short, int>()), []);

    private static LivePlayerRound Round(long session, LiveBetRoundStatus status, DateTimeOffset at, Dictionary<short, long> stakes, long? returned, string? result) =>
        new(1_000 + session, session, status, null, at, null, stakes, stakes.Values.Sum(), returned, returned is null ? null : 0, result);
}
