using System.Text.Json.Nodes;
using Games.RongHo.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.RongHo.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Live.Shell;
using Platform.Infrastructure.Games.RongHo.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Rồng Hổ Live's frames, pure (docs/THIET-KE-RONG-HO-LIVE.md §4; docs/HOP-DONG-RONG-HO-LIVE.md §3–§4): the stage of the page from the table as
/// the host read it, the betting it is shown never outliving our close, the gap between rounds held while the driver may still open the next,
/// and every frame the page reads with its fields spelled as the client reads them (the real upstream's frames, HOP-DONG §11, give the order).
/// </summary>
public sealed class RongHoLiveFramesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 1, 0, 0, TimeSpan.Zero);
    private static readonly LiveRoundTiming Timing = LiveRoundTiming.Default;
    private static readonly RongHoLiveRules Rules = new();

    [Fact]
    public void While_our_round_is_open_the_page_bets_with_the_whole_seconds_left_to_our_close()
    {
        var view = View(Dealer(5, Now.AddSeconds(20.4)), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17.4)), new() { [1] = 10_000, [3] = 0, [4] = 20_000 }, players: 2);

        var scene = RongHoLiveFrames.SceneOf(view, Now, Timing, last: null);

        Assert.Equal((RongHoLiveStage.Betting, 17), (scene.Stage, scene.Timer));
        Assert.Equal(
            """{"code":101,"tableId":"314","roundId":"5","roundNumber":5,"state":"betting","timer":17,"dealerName":"HINNY","players":2,"tableBets":{"dragon":10000,"suited_tie":20000}}""",
            RongHoLiveFrames.RoundUpdate(scene, "betting").ToJsonString());
    }

    [Fact]
    public void Under_a_second_before_our_close_the_page_is_closed_so_its_last_betting_never_outlives_the_close()
    {
        Assert.Equal((RongHoLiveStage.Betting, 1), StageAt(Now.AddSeconds(1)));
        Assert.Equal((RongHoLiveStage.Closed, 0), StageAt(Now.AddMilliseconds(999)));
        Assert.Equal((RongHoLiveStage.Closed, 0), StageAt(Now));

        var scene = RongHoLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(3)), Ours(5, LiveBetRoundStatus.Open, Now)), Now, Timing, null);
        var locked = RongHoLiveFrames.RoundUpdate(scene, "locked");
        Assert.False(locked.ContainsKey("timer"));
        Assert.False(locked.ContainsKey("result"));
        Assert.Equal(0, RongHoLiveFrames.RoundUpdate(scene, "waiting")["timer"]!.GetValue<int>());

        static (RongHoLiveStage, int) StageAt(DateTimeOffset closes)
        {
            var scene = RongHoLiveFrames.SceneOf(View(Dealer(5, closes.AddSeconds(3)), Ours(5, LiveBetRoundStatus.Open, closes)), Now, Timing, null);
            return (scene.Stage, scene.Timer);
        }
    }

    [Theory]
    [InlineData(LiveBetRoundStatus.Closed)]
    [InlineData(LiveBetRoundStatus.Voiding)]
    public void A_round_of_ours_closed_or_frozen_is_closed_until_it_ends(LiveBetRoundStatus status)
    {
        Assert.Equal(RongHoLiveStage.Closed, RongHoLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-1)), Ours(5, status, Now.AddSeconds(-4))), Now, Timing, null).Stage);

        // Its result in while ours still settles (or still says open: the Dealer closed early): no result shown yet, and no betting.
        Assert.Equal(RongHoLiveStage.Closed, RongHoLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-1), "tiger"), Ours(5, status, Now.AddSeconds(-4))), Now, Timing, null).Stage);
        Assert.Equal(RongHoLiveStage.Closed, RongHoLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(30), "tiger"), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(27))), Now, Timing, null).Stage);
    }

    [Theory]
    [InlineData(LiveBetRoundStatus.Settled)]
    [InlineData(LiveBetRoundStatus.Voided)]
    public void Once_our_round_has_ended_the_dealers_result_shows_as_the_gate_alone_and_the_gap_after_it_carries_it_too(LiveBetRoundStatus status)
    {
        var scene = RongHoLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "suited_tie"), Ours(5, status, Now.AddSeconds(-23))), Now, Timing, null);

        Assert.Equal((RongHoLiveStage.Shown, "suited_tie"), (scene.Stage, scene.Result));
        Assert.Equal(
            """{"code":101,"tableId":"314","roundId":"5","roundNumber":5,"state":"result","dealerName":"HINNY","players":0,"tableBets":{},"result":"suited_tie"}""",
            RongHoLiveFrames.RoundUpdate(scene, "result").ToJsonString());
        Assert.Equal(
            """{"code":101,"tableId":"314","roundId":"5","roundNumber":5,"state":"starting","timer":0,"dealerName":"HINNY","players":0,"tableBets":{},"result":"suited_tie"}""",
            RongHoLiveFrames.RoundUpdate(scene, "starting").ToJsonString());
        Assert.False(RongHoLiveFrames.RoundUpdate(scene, "waiting").ContainsKey("result"));
    }

    [Fact]
    public void A_result_with_no_round_of_ours_shows_and_one_the_rules_cannot_read_never_does()
    {
        Assert.Equal(RongHoLiveStage.Shown, RongHoLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "dragon"), null), Now, Timing, null).Stage);

        var unread = RongHoLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "dragon-s1v10:s1v9"), Ours(5, LiveBetRoundStatus.Voided, Now.AddSeconds(-23))), Now, Timing, null);
        Assert.Equal((RongHoLiveStage.Closed, null), (unread.Stage, unread.Result));
    }

    [Fact]
    public void A_new_dealer_round_without_ours_yet_is_the_gap_between_rounds_while_the_driver_may_still_open_it()
    {
        var shown = RongHoLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "tiger"), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23))), Now, Timing, null);
        var older = Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23));

        // Round 6 opened upstream, its close 30 s away: the page goes on with round 5's result (its 104 still to tell, if not told).
        var held = RongHoLiveFrames.SceneOf(View(Dealer(6, Now.AddSeconds(30)), older), Now, Timing, shown);
        Assert.Same(shown, held);

        // Shown betting last (a page that missed nothing but the result is impossible): the gap is starting, never a betting of an old round.
        var betting = shown with { Stage = RongHoLiveStage.Betting, Timer = 9 };
        Assert.Equal((5L, RongHoLiveStage.Starting, 0), Of(RongHoLiveFrames.SceneOf(View(Dealer(6, Now.AddSeconds(30)), older), Now, Timing, betting)));

        // A page that just opened, nothing told before: round 6 as the gap.
        Assert.Equal((6L, RongHoLiveStage.Starting, 0), Of(RongHoLiveFrames.SceneOf(View(Dealer(6, Now.AddSeconds(30)), older), Now, Timing, null)));

        // Too late for the driver to open ours (under the 3 s margin and the 5 s least window): closed — the page only watches.
        Assert.Equal((6L, RongHoLiveStage.Closed, 0), Of(RongHoLiveFrames.SceneOf(View(Dealer(6, Now.AddSeconds(7.9)), older), Now, Timing, shown)));

        static (long, RongHoLiveStage, int) Of(RongHoLiveScene scene) => (scene.RoundNumber, scene.Stage, scene.Timer);
    }

    [Fact]
    public void A_page_is_told_starting_before_the_first_betting_of_a_round_locked_once_and_its_result_once()
    {
        var betting = Scene(7, RongHoLiveStage.Betting);
        var closed = Scene(7, RongHoLiveStage.Closed);
        var shown = Scene(7, RongHoLiveStage.Shown);

        // Told round 6's result last (not the gap): the page must see a starting before round 7's betting, or it keeps 6's bets drawn.
        var told = Told(RongHoLiveTold.Nothing, Scene(6, RongHoLiveStage.Shown), "result");
        Assert.Equal(["starting", "betting"], RongHoLiveFrames.StatesOf(betting, told));
        told = Told(told, betting, "starting", "betting");
        Assert.Equal(["betting"], RongHoLiveFrames.StatesOf(betting, told));

        // In the gap already, or a page told nothing yet (its 100 clears it): betting straight away.
        Assert.Equal(["betting"], RongHoLiveFrames.StatesOf(betting, Told(RongHoLiveTold.Nothing, Scene(6, RongHoLiveStage.Starting), "starting")));
        Assert.Equal(["betting"], RongHoLiveFrames.StatesOf(betting, RongHoLiveTold.Nothing));

        // Closed: locked once, then waiting at every tell.
        Assert.Equal(["locked"], RongHoLiveFrames.StatesOf(closed, told));
        told = Told(told, closed, "locked");
        Assert.Equal(["waiting"], RongHoLiveFrames.StatesOf(closed, told));
        told = Told(told, closed, "waiting");
        Assert.Equal(["waiting"], RongHoLiveFrames.StatesOf(closed, told));

        // The result once (its 104 follows), then the gap.
        Assert.Equal(["result"], RongHoLiveFrames.StatesOf(shown, told));
        told = Told(told, shown, "result");
        Assert.Equal(["starting"], RongHoLiveFrames.StatesOf(shown, told));
        Assert.Equal(["starting"], RongHoLiveFrames.StatesOf(Scene(8, RongHoLiveStage.Starting), told));
        Assert.Equal((7L, 7L), (told.LockedRound, told.ResultRound));

        static RongHoLiveScene Scene(long round, RongHoLiveStage stage) => RongHoLiveScene.None with { RoundNumber = round, Stage = stage };

        static RongHoLiveTold Told(RongHoLiveTold told, RongHoLiveScene scene, params string[] states) =>
            states.Aggregate(told, (sofar, state) => RongHoLiveFrames.After(sofar, scene, state));
    }

    [Fact]
    public void The_opening_names_the_player_the_round_the_roads_newest_35_results_and_the_players_own_bets_but_no_state_nor_balance()
    {
        var results = new List<LiveResult> { new(9, "dragon-s1v10:s1v9", Now, null) };
        for (var session = 8L; session > 0; session--)
        {
            results.Add(new LiveResult(session, session % 2 == 0 ? "tiger" : "tie", Now, null));
        }

        results.AddRange(Enumerable.Range(0, 40).Select(i => new LiveResult(-i, "suited_tie", Now, null)));
        var scene = RongHoLiveFrames.SceneOf(View(Dealer(10, Now.AddSeconds(20)), Ours(10, LiveBetRoundStatus.Open, Now.AddSeconds(17)), players: 1), Now, Timing, null);

        var initial = RongHoLiveFrames.Initial(scene, "rhshow1", results, new Dictionary<short, long> { [2] = 50_000, [1] = 10_000 });

        Assert.StartsWith(
            """{"code":100,"tableId":"314","user":"rhshow1","roundNumber":10,"roundId":"10","dealerName":"HINNY","players":1,"history":[{"roundId":"8","roundNumber":8,"result":"tiger"},""",
            initial.ToJsonString(), StringComparison.Ordinal);
        var history = initial["history"]!.AsArray();
        Assert.Equal(RongHoLiveFrames.HistoryLength, history.Count);
        Assert.DoesNotContain(history, row => row!["result"]!.GetValue<string>().Contains('-', StringComparison.Ordinal));
        Assert.Equal("""{"dragon":10000,"tiger":50000}""", initial["userBets"]!.ToJsonString());
        Assert.False(initial.ContainsKey("state"));
        Assert.False(initial.ContainsKey("balance"));
    }

    [Fact]
    public void The_answers_the_page_reads_are_spelled_as_it_reads_them()
    {
        Assert.Equal("""{"code":103,"bets":{"dragon":10000,"tie":20000}}""", RongHoLiveFrames.BetAccepted(new Dictionary<short, long> { [3] = 20_000, [1] = 10_000 }).ToJsonString());
        Assert.Equal(
            """{"code":104,"tableId":"314","roundId":"5","result":"suited_tie","win":{"dragon":5000,"tie":110000,"suited_tie":510000}}""",
            RongHoLiveFrames.RoundResult(5, "suited_tie", new Dictionary<short, long> { [4] = 510_000, [1] = 5_000, [3] = 110_000 }).ToJsonString());
        Assert.Equal("""{"code":104,"tableId":"314","roundId":"5","result":"tiger","win":{}}""", RongHoLiveFrames.RoundResult(5, "tiger", new Dictionary<short, long>()).ToJsonString());
        Assert.Equal("""{"code":406}""", RongHoLiveFrames.BetInsufficientBalance().ToJsonString());
        Assert.Equal("""{"code":417}""", RongHoLiveFrames.NoMessageReceived().ToJsonString());
        Assert.Equal("""{"code":108}""", RongHoLiveFrames.TipAccepted().ToJsonString());
        Assert.Equal("""{"code":412}""", RongHoLiveFrames.TipTransactionFailed().ToJsonString());
        Assert.Equal("""{"code":413}""", RongHoLiveFrames.TipInsufficientBalance().ToJsonString());
        Assert.Equal("""{"code":114,"data":[{"displayName":"rhshow1","amount":10000}]}""", RongHoLiveFrames.TipRanking([new LiveTipper(1, "rhshow1", 10_000)]).ToJsonString());
    }

    [Fact]
    public void A_win_is_priced_gate_by_gate_and_only_when_the_gates_add_up_to_what_was_paid()
    {
        var stakes = new Dictionary<short, long> { [1] = 250_000, [4] = 200_000, [2] = 10_000 };

        var returns = RongHoLiveFrames.GateReturns(Rules, "suited_tie", stakes, 10_330_000)!;
        Assert.Equal(new Dictionary<short, long> { [1] = 125_000, [4] = 10_200_000, [2] = 5_000 }, returns);
        Assert.Null(RongHoLiveFrames.GateReturns(Rules, "suited_tie", stakes, 10_330_001));
        Assert.Null(RongHoLiveFrames.GateReturns(Rules, "Suited_tie", stakes, 10_330_000));
        Assert.Equal(new Dictionary<short, long> { [2] = 20_000 }, RongHoLiveFrames.Wins(RongHoLiveFrames.GateReturns(Rules, "tiger", stakes, 20_000)!));
    }

    [Fact]
    public void The_bet_history_lists_each_gate_of_each_ended_round_newest_first_and_never_a_round_in_play()
    {
        var at = new DateTimeOffset(2026, 11, 17, 2, 3, 4, 567, TimeSpan.Zero);
        LivePlayerRound[] rounds =
        [
            Round(12, LiveBetRoundStatus.Closed, at, new() { [1] = 10_000 }, null, null),
            Round(11, LiveBetRoundStatus.Settled, at, new() { [3] = 10_000, [1] = 100_000, [2] = 50_000 }, 50_000 + 25_000 + 110_000, "tie"),
            Round(10, LiveBetRoundStatus.Voided, at, new() { [4] = 20_000 }, 20_000, null),
            Round(9, LiveBetRoundStatus.Settled, at, new() { [1] = 10_000 }, 1, "dragon"),
        ];
        var mismatched = new List<long>();

        var bets = RongHoLiveFrames.BetHistory(Rules, rounds, round => mismatched.Add(round.SessionId))["bets"]!.AsArray();

        Assert.Equal(
            ["11 dragon 100000 50000 WIN tie", "11 tiger 50000 25000 WIN tie", "11 tie 10000 110000 WIN tie", "10 suited_tie 20000 20000 REFUND "],
            bets.Select(bet => $"{bet!["roundNumber"]} {bet["betOption"]} {bet["betAmount"]} {bet["winAmount"]} {bet["status"]} {bet["roundResult"]}"));
        Assert.Equal(
            """{"betAmount":100000,"betOption":"dragon","createdAt":"2026-11-17T02:03:04.567Z","roundNumber":11,"roundResult":"tie","status":"WIN","winAmount":50000}""",
            bets[0]!.ToJsonString());
        Assert.Equal([9L], mismatched);
    }

    [Fact]
    public void A_bet_is_one_to_four_lines_of_a_gate_and_a_whole_amount_and_a_tip_one_of_the_pages_gifts()
    {
        Assert.Equal(
            [new LiveBetLine(4, 10_000), new LiveBetLine(1, 20_000)],
            RongHoLiveSeat.LinesOf(Command("""{"code":200,"tableId":"314","gameId":"dt_314","bets":[{"type":"suited_tie","amount":10000},{"type":"dragon","amount":20000}]}""")));
        Assert.Null(RongHoLiveSeat.LinesOf(Command("""{"code":200,"bets":[]}""")));
        Assert.Null(RongHoLiveSeat.LinesOf(Command("""{"code":200,"bets":[{"type":"Dragon","amount":10000}]}""")));
        Assert.Null(RongHoLiveSeat.LinesOf(Command("""{"code":200,"bets":[{"type":"banker","amount":10000}]}""")));
        Assert.Null(RongHoLiveSeat.LinesOf(Command("""{"code":200,"bets":[{"type":"tie","amount":-10000}]}""")));
        Assert.Null(RongHoLiveSeat.LinesOf(Command("""{"code":200,"bets":[{"type":"tie","amount":10000.5}]}""")));
        Assert.Null(RongHoLiveSeat.LinesOf(Command("""{"code":200,"bets":[{"type":"tie","amount":"10000"}]}""")));
        Assert.Null(RongHoLiveSeat.LinesOf(Command(
            """{"code":200,"bets":[{"type":"tie","amount":1},{"type":"tie","amount":1},{"type":"tie","amount":1},{"type":"tie","amount":1},{"type":"tie","amount":1}]}""")));

        Assert.Equal(20_000_000, RongHoLiveSeat.GiftOf(Command("""{"code":201,"amount":20000000,"roomId":"dragontiger_314"}""")));
        Assert.Null(RongHoLiveSeat.GiftOf(Command("""{"code":201,"amount":2000000}""")));
        Assert.Null(RongHoLiveSeat.GiftOf(Command("""{"code":201,"amount":3000}""")));
    }

    [Fact]
    public void The_bundles_config_names_every_key_as_its_page_reads_it_and_no_video_page()
    {
        var urls = new C5Urls("https://h/", "https://h/gw/live/sport/", "https://h/rm", "https://h/rank?gameId=", "wss://h/ws/c5-live", "wss://h/ws/c5-chat", "https://h/st");

        Assert.Equal(
            """{"c5_rongholive_ws_url":"wss://h/ws/c5-live","c5_rongholive_chat_ws_url":"wss://h/ws/c5-chat","api_domain":"https://h/","sport_domain":"https://h/gw/live/sport/","refresh_money_api_url":"https://h/rm","c5_rongholive_stream_token_api_url":"https://h/st","chat_ws_room_name":"dragontiger_314"}""",
            RongHoLiveConfig.Keys(urls).ToJsonString());
        Assert.Single(new C5BundleCatalog().All, bundle => bundle.Bundle == "c5-rongho-livestream");
        Assert.Equal(RongHoLiveConfig.ChatRoomId, RongHoLiveHosting.ChatRoom.C5RoomId);
    }

    private static JsonObject Command(string json) => JsonNode.Parse(json)!.AsObject();

    private static LiveDealerRound Dealer(long session, DateTimeOffset? closes, string? result = null) =>
        new(session, result is not null, closes, "HINNY", result, result is null ? null : Now, null);

    private static LiveBetRoundRecord Ours(long session, LiveBetRoundStatus status, DateTimeOffset closes) =>
        new(1_000 + session, RongHoLiveRules.Id, session, status, closes.AddSeconds(-17), closes, closes.AddSeconds(3), null, null, null, null, null);

    private static LiveTableView View(LiveDealerRound? dealer, LiveBetRoundRecord? round, Dictionary<short, long>? totals = null, int players = 0) =>
        new(1, new LiveTableRead(RongHoLiveRules.Id, dealer, round, totals ?? [], players, new Dictionary<short, int>()), []);

    private static LivePlayerRound Round(long session, LiveBetRoundStatus status, DateTimeOffset at, Dictionary<short, long> stakes, long? returned, string? result) =>
        new(1_000 + session, session, status, null, at, null, stakes, stakes.Values.Sum(), returned, returned is null ? null : 0, result);
}
