using System.Text.Json.Nodes;
using Games.Baccarat.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Baccarat.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Baccarat Live's frames, pure (docs/THIET-KE-BACCARAT-LIVE.md §4–§5; docs/HOP-DONG-BACCARAT-LIVE.md §3): the page's state from the table as
/// the host read it, the betting it is shown never outliving our close, the round it is shown held while the driver may still open the
/// next, and every frame the page reads with its fields spelled as the client reads them — shaped as the live capture of table 77778.
/// </summary>
public sealed class BaccaratLiveFramesTests
{
    private const string Banker8Player6 = "2-0-s1v7:s4v6:s3v3-s3v11:s4v1:s2v7-";
    private const string Tie0 = "3-0-s1v6:s2v4:s3v12-s4v1:s3v12:s3v9-";
    private const string PlayerPairBankerWins = "2-1-s1v5:s3v5-s3v1:s2v7-";

    // Player opens on a king and a nine of hearts — the jackpot's pattern — and wins a natural nine against Banker's seven.
    private const string KingNine = "1-0-s2v13:s2v9-s1v3:s4v4-";

    private static readonly DateTimeOffset Now = new(2026, 11, 17, 1, 0, 0, TimeSpan.Zero);
    private static readonly LiveRoundTiming Timing = LiveRoundTiming.Default;
    private static readonly BaccaratLiveRules Rules = new();

    [Fact]
    public void While_our_round_is_open_the_page_bets_with_the_whole_seconds_left_to_our_close()
    {
        var view = View(Dealer(720010, Now.AddSeconds(20.4), jackpot: 117_640_080), Ours(720010, LiveBetRoundStatus.Open, Now.AddSeconds(17.4)),
            new() { [2] = 30_000, [3] = 0, [5] = 10_000 }, players: 2);

        var scene = BaccaratLiveFrames.SceneOf(view, Now, Timing, last: null);

        Assert.Equal(
            """{"code":101,"tableId":"77778","roundId":"77778-720010","roundNumber":720010,"state":"betting","timer":17,"dealerName":"HONNEY","players":2,"jackpotAmounts":{"jackpot":117640080},"tableBets":{"banker":30000,"banker_pair":10000},"lastRoundId":"77778-720009"}""",
            BaccaratLiveFrames.RoundUpdate(scene).ToJsonString());
    }

    [Fact]
    public void Under_a_second_before_our_close_the_page_reads_locked_with_a_zero_timer_so_its_last_betting_never_outlives_the_close()
    {
        Assert.Equal(("betting", 1), StateAt(Now.AddSeconds(1)));
        Assert.Equal(("locked", 0), StateAt(Now.AddMilliseconds(999)));
        Assert.Equal(("locked", 0), StateAt(Now));

        var locked = BaccaratLiveFrames.RoundUpdate(BaccaratLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(3)), Ours(5, LiveBetRoundStatus.Open, Now)), Now, Timing, null));
        Assert.Equal(0, (int)locked["timer"]!);
        Assert.False(locked.ContainsKey("result"));
        Assert.False(locked.ContainsKey("cards"));
        Assert.Equal("""{}""", locked["tableBets"]!.ToJsonString());
        Assert.Equal(0L, (long)locked["jackpotAmounts"]!["jackpot"]!); // no jackpot in the mirror: 0, never a made-up number (Q5).

        static (string, int) StateAt(DateTimeOffset closes)
        {
            var scene = BaccaratLiveFrames.SceneOf(View(Dealer(5, closes.AddSeconds(3)), Ours(5, LiveBetRoundStatus.Open, closes)), Now, Timing, null);
            return (scene.State, scene.Timer);
        }
    }

    [Fact]
    public void A_closed_round_waiting_for_the_dealer_is_locked()
    {
        var scene = BaccaratLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-1)), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-4))), Now, Timing, null);
        Assert.Equal("locked", scene.State);
    }

    [Fact]
    public void The_dealers_result_shows_with_its_cards_and_no_timer_and_names_the_round_before_as_the_upstream_does()
    {
        var results = new[] { Result(720009, Banker8Player6), Result(720008, Tie0) };
        var settled = BaccaratLiveFrames.SceneOf(
            View(Dealer(720009, Now.AddSeconds(-20), Banker8Player6), Ours(720009, LiveBetRoundStatus.Settled, Now.AddSeconds(-23)), results: results), Now, Timing, null);

        Assert.Equal(
            """{"code":101,"tableId":"77778","roundId":"77778-720009","roundNumber":720009,"state":"showResults","dealerName":"HONNEY","players":0,"jackpotAmounts":{"jackpot":0},"tableBets":{},"cards":{"P":["s1v7","s4v6","s3v3"],"B":["s3v11","s4v1","s2v7"]},"result":"2-0-s1v7:s4v6:s3v3-s3v11:s4v1:s2v7-","lastRoundId":"77778-720008"}""",
            BaccaratLiveFrames.RoundUpdate(settled).ToJsonString());

        // The page's own test (r000/C5_BaccaratLiveController.ts:600-602) is false: its result is shown by the 104 alone, as the upstream's.
        Assert.False(PageAnimatesOn(BaccaratLiveFrames.RoundUpdate(settled)));

        // A result recorded while our round still says open (the Dealer closed early): no betting is shown.
        var early = BaccaratLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(30), Banker8Player6), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(27))), Now, Timing, null);
        Assert.Equal("showResults", early.State);

        // A result the rules cannot read (here its cards say the Player wins) is not shown.
        var unread = BaccaratLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "1-0-s1v7:s4v6:s3v3-s3v11:s4v1:s2v7-"), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-23))), Now, Timing, null);
        Assert.Equal("locked", unread.State);
        Assert.Null(unread.Result);
    }

    [Theory]
    [InlineData(720010L, 720009L)]
    [InlineData(1_000_000L, 999_999L)]
    [InlineData(10L, 9L)]
    [InlineData(1L, 0L)]
    [InlineData(9_000_000_000_000_005L, 9_000_000_000_000_004L)]
    public void No_round_ever_names_one_its_number_contains_as_the_round_before(long round, long before)
    {
        var scene = BaccaratLiveFrames.SceneOf(View(Dealer(round, Now.AddSeconds(10)), null), Now, Timing, null);
        Assert.Equal(before, scene.LastRoundNumber);
        Assert.False(PageAnimatesOn(BaccaratLiveFrames.RoundUpdate(scene)));
        Assert.Equal(before, BaccaratLiveFrames.LastRoundOf(round, [Result(round, Tie0)]));
        Assert.Equal(round - 7, BaccaratLiveFrames.LastRoundOf(round, [Result(round, Tie0), Result(round - 7, Tie0)]));
    }

    [Fact]
    public void A_new_dealer_round_without_ours_yet_holds_the_round_shown_while_the_driver_may_still_open_it()
    {
        var shown = BaccaratLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), Banker8Player6), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23))), Now, Timing, null);
        var older = Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23));

        var held = BaccaratLiveFrames.SceneOf(View(Dealer(6, Now.AddSeconds(30)), older), Now, Timing, shown);
        Assert.Same(shown, held);

        // Too late for the driver: the new round is told, locked.
        var late = BaccaratLiveFrames.SceneOf(View(Dealer(6, Now.AddSeconds(5)), older), Now, Timing, shown);
        Assert.Equal((6L, "locked"), (late.RoundNumber, late.State));

        // A held round that was betting is not shown betting any longer.
        var betting = BaccaratLiveFrames.SceneOf(View(Dealer(5, Now.AddSeconds(20)), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17))), Now, Timing, null);
        var after = BaccaratLiveFrames.SceneOf(View(Dealer(6, Now.AddSeconds(30)), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-1))), Now, Timing, betting);
        Assert.Equal((5L, "locked", 0), (after.RoundNumber, after.State, after.Timer));
    }

    [Fact]
    public void The_opening_frame_names_the_page_its_chat_room_its_ten_newest_results_newest_first_and_its_own_bets()
    {
        var results = Enumerable.Range(0, 14).Select(i => Result(720020 - i, i == 2 ? "garbage" : Banker8Player6)).ToList();
        var scene = BaccaratLiveFrames.SceneOf(View(Dealer(720021, Now.AddSeconds(20)), Ours(720021, LiveBetRoundStatus.Open, Now.AddSeconds(17)), results: results), Now, Timing, null);

        var initial = BaccaratLiveFrames.Initial(scene, "Bé Na", results, new Dictionary<short, long> { [1] = 20_000, [4] = 10_000 });

        Assert.Equal(100, (int)initial["code"]!);
        Assert.Equal("baccarat_77778", (string)initial["chatRoomId"]!);
        Assert.Equal("Bé Na", (string)initial["user"]!);
        Assert.Equal("""{"player":20000,"player_pair":10000}""", initial["userBets"]!.ToJsonString());
        var history = initial["history"]!.AsArray();
        Assert.Equal(10, history.Count);
        Assert.Equal([720020L, 720019L, 720017L, 720016L, 720015L, 720014L, 720013L, 720012L, 720011L, 720010L], history.Select(entry => (long)entry!["roundNumber"]!));
        Assert.Equal("77778-720020", (string)history[0]!["roundId"]!);
        Assert.Equal(Banker8Player6, (string)history[0]!["result"]!);
        Assert.Equal(0L, (long)initial["jackpotAmounts"]!["jackpot"]!);
    }

    [Fact]
    public void The_finish_names_the_winning_gates_and_pays_a_tie_back_on_player_and_banker()
    {
        var tie = BaccaratLiveResult.TryRead(Tie0)!;
        var returns = BaccaratLiveFrames.GateReturns(Rules, Tie0, new Dictionary<short, long> { [1] = 20_000, [2] = 10_000, [3] = 10_000, [5] = 10_000 }, 20_000 + 10_000 + 100_000)!;

        var finish = BaccaratLiveFrames.Finish(720002, tie, Tie0, BaccaratLiveFrames.Wins(returns));

        Assert.Equal(
            """{"code":104,"roundId":"77778-720002","tableId":"77778","result":"3-0-s1v6:s2v4:s3v12-s4v1:s3v12:s3v9-","win_options":["tie"],"isJackpot":false,"win":{"player":20000,"banker":10000,"tie":100000}}""",
            finish.ToJsonString());

        var pair = BaccaratLiveResult.TryRead(PlayerPairBankerWins)!;
        Assert.Equal("""["banker","player_pair"]""", BaccaratLiveFrames.Finish(1, pair, PlayerPairBankerWins, new Dictionary<short, long>())["win_options"]!.ToJsonString());
        Assert.Equal("""{}""", BaccaratLiveFrames.Finish(1, pair, PlayerPairBankerWins, new Dictionary<short, long>())["win"]!.ToJsonString());
        Assert.Null(BaccaratLiveFrames.GateReturns(Rules, Tie0, new Dictionary<short, long> { [3] = 10_000 }, 99_999));
    }

    [Fact]
    public void The_bet_history_lists_settled_rounds_only_each_gates_line_together_what_it_brought_back_with_the_stake()
    {
        var notAddingUp = new List<long>();
        var history = BaccaratLiveFrames.BetHistory(Rules,
        [
            Round(720014, LiveBetRoundStatus.Open, new() { [1] = 10_000 }, null, null),
            Round(720013, LiveBetRoundStatus.Voided, new() { [2] = 10_000 }, 10_000, null),
            Round(720012, LiveBetRoundStatus.Settled, new() { [1] = 50_000, [2] = 20_000, [4] = 10_000 }, 39_000 + 130_000, PlayerPairBankerWins),
            Round(720011, LiveBetRoundStatus.Settled, new() { [1] = 10_000 }, 1, Banker8Player6),
        ], round => notAddingUp.Add(round.RoundId));

        Assert.Equal(
            """{"code":106,"message":"Bets history","bets":[{"roundNumber":720012,"roundResult":"2-1-s1v5:s3v5-s3v1:s2v7-","status":"LOSE","betOption":"player","betAmount":50000,"winAmount":0},{"roundNumber":720012,"roundResult":"2-1-s1v5:s3v5-s3v1:s2v7-","status":"WIN","betOption":"banker","betAmount":20000,"winAmount":39000},{"roundNumber":720012,"roundResult":"2-1-s1v5:s3v5-s3v1:s2v7-","status":"WIN","betOption":"player_pair","betAmount":10000,"winAmount":130000}]}""",
            history.ToJsonString());
        Assert.Equal([1_000 + 720011L], notAddingUp);
    }

    [Fact]
    public void A_bet_is_one_to_five_gates_each_with_a_whole_positive_amount_and_anything_else_is_no_bet()
    {
        var lines = BaccaratLiveSeat.LinesOf(Command("""[{"type":"banker","amount":10000},{"type":"player_pair","amount":20000}]"""))!;
        Assert.Equal([new LiveBetLine(2, 10_000), new LiveBetLine(4, 20_000)], lines);

        foreach (var bets in new[]
                 {
                     "[]",
                     """[{"type":"banker","amount":10000.5}]""",
                     """[{"type":"banker","amount":"10000"}]""",
                     """[{"type":"banker","amount":0}]""",
                     """[{"type":"banker","amount":-10000}]""",
                     """[{"type":"banker","amount":9007199254740992}]""",
                     """[{"type":"Banker","amount":10000}]""",
                     """[{"type":"dragon","amount":10000}]""",
                     """[{"amount":10000}]""",
                     """[10000]""",
                     """[{"type":"tie","amount":1},{"type":"tie","amount":1},{"type":"tie","amount":1},{"type":"tie","amount":1},{"type":"tie","amount":1},{"type":"tie","amount":1}]""",
                 })
        {
            Assert.Null(BaccaratLiveSeat.LinesOf(Command(bets)));
        }

        Assert.Null(BaccaratLiveSeat.LinesOf(new JsonObject { ["code"] = 200 }));
        Assert.Equal("Số dư không đủ để đặt cược!", BaccaratLiveSeat.RefusalWords(LiveBetRefusal.InsufficientFunds));
        Assert.Equal("Bạn không thể cược quá 500M một cửa!", BaccaratLiveSeat.RefusalWords(LiveBetRefusal.OverGateLimit));
        Assert.Equal("Hết thời gian cược!", BaccaratLiveSeat.RefusalWords(LiveBetRefusal.RoundClosed));
        Assert.Equal("Số dư không đủ để tip!", BaccaratLiveSeat.TipRefusalWords(LiveTipRefusal.InsufficientFunds));

        Assert.Equal(10_000, BaccaratLiveSeat.GiftOf(JsonNode.Parse("""{"code":201,"amount":10000}""")!.AsObject()));
        Assert.Null(BaccaratLiveSeat.GiftOf(JsonNode.Parse("""{"code":201,"amount":15000}""")!.AsObject()));
        Assert.Null(BaccaratLiveSeat.GiftOf(JsonNode.Parse("""{"code":201,"amount":"10000"}""")!.AsObject()));

        static JsonObject Command(string bets) => JsonNode.Parse($$"""{"code":200,"tableId":"77778","bets":{{bets}},"gameId":"bacca_77778"}""")!.AsObject();
    }

    [Fact]
    public void A_pop_the_upstream_said_is_told_every_page_and_a_player_its_own_share_under_jackpot()
    {
        var popped = BaccaratLiveResult.TryRead(KingNine)!;

        var bettor = BaccaratLiveFrames.Finish(720030, popped, KingNine, new Dictionary<short, long> { [1] = 6_000_000 }, isJackpot: true, jackpotWon: 15_418_294);

        Assert.Equal(
            """{"code":104,"roundId":"77778-720030","tableId":"77778","result":"1-0-s2v13:s2v9-s1v3:s4v4-","win_options":["player"],"isJackpot":true,"win":{"player":6000000,"jackpot":15418294}}""",
            bettor.ToJsonString());

        // A page that did not bet on the round (or its share is 0): the jackpot's animation, no share.
        var watcher = BaccaratLiveFrames.Finish(720030, popped, KingNine, new Dictionary<short, long>(), isJackpot: true);
        Assert.True((bool)watcher["isJackpot"]!);
        Assert.Equal("{}", watcher["win"]!.ToJsonString());

        // The scene says the round popped only with its result shown.
        var shown = Dealer(720030, Now.AddSeconds(-20), KingNine) with { IsJackpot = true };
        Assert.True(BaccaratLiveFrames.SceneOf(View(shown, Ours(720030, LiveBetRoundStatus.Settled, Now.AddSeconds(-23))), Now, Timing, null).IsJackpot);
        var betting = Dealer(720031, Now.AddSeconds(20)) with { IsJackpot = true };
        Assert.False(BaccaratLiveFrames.SceneOf(View(betting, Ours(720031, LiveBetRoundStatus.Open, Now.AddSeconds(17))), Now, Timing, null).IsJackpot);
    }

    [Fact]
    public void The_jackpot_history_is_the_cores_record_of_the_tables_pops_each_with_its_cards_its_time_and_its_amount()
    {
        var at = new DateTimeOffset(2026, 11, 16, 9, 11, 5, 123, TimeSpan.Zero);
        var pops = new LiveSunwinPops(769, [
            SunwinPop(720030, at, 94_027_771, KingNine),
            // No amount was seen, or the cards are no result: not shown, never a guess.
            SunwinPop(720020, at.AddHours(-2), null, KingNine),
            SunwinPop(720010, at.AddHours(-4), 51_000_000, "1-0-s2v13:s2v9-"),
        ]);

        Assert.Equal(
            """{"code":117,"message":"Jackpot history","history":{"count":769,"docs":[{"id":"720030","number":720030,"result":"1-0-s2v13:s2v9-s1v3:s4v4-","createdAt":"2026-11-16T09:11:05.123Z","jackpotProgressiveAmounts":{"jackpot":94027771}}]}}""",
            BaccaratLiveFrames.JackpotHistory(pops).ToJsonString());
        // Before any pop: an empty page (the popup does not open on it).
        Assert.Equal("""{"code":117,"message":"Jackpot history","history":{"count":0,"docs":[]}}""", BaccaratLiveFrames.JackpotHistory(new LiveSunwinPops(0, [])).ToJsonString());
    }

    [Fact]
    public void A_pops_winners_are_our_tables_players_and_guests_the_most_won_first_seven_a_page()
    {
        LiveJackpotShare[] few = [new(false, 9_001, "khach", 1_000_000, 5_139_431), new(true, 22, "ai0", 500_000, 0), new(true, 21, "bcrshow21", 3_000_000, 15_418_294)];

        Assert.Equal(
            """{"code":118,"message":"Round detail","detail":{"players":{"count":2,"docs":[{"displayName":"bcrshow21","betAmount":3000000,"winJpAmount":15418294},{"displayName":"khach","betAmount":1000000,"winJpAmount":5139431}]}}}""",
            BaccaratLiveFrames.JackpotDetail(Pop(few), page: 1).ToJsonString());

        var many = Pop([.. Enumerable.Range(1, 9).Select(i => new LiveJackpotShare(i % 2 == 0, i, $"p{i}", i * 10_000, i * 50_000))]);
        var first = BaccaratLiveFrames.JackpotDetail(many, page: 1)["detail"]!["players"]!;
        var second = BaccaratLiveFrames.JackpotDetail(many, page: 2)["detail"]!["players"]!;
        Assert.Equal(9, (int)first["count"]!);
        Assert.Equal(["p9", "p8", "p7", "p6", "p5", "p4", "p3"], first["docs"]!.AsArray().Select(doc => (string)doc!["displayName"]!));
        Assert.Equal(["p2", "p1"], second["docs"]!.AsArray().Select(doc => (string)doc!["displayName"]!));
        // Our table had no round on the pop.
        Assert.Equal("""{"code":118,"message":"Round detail","detail":{"players":{"count":0,"docs":[]}}}""", BaccaratLiveFrames.JackpotDetail(null, page: 1).ToJsonString());
    }

    [Fact]
    public void The_tip_ranking_is_always_an_array()
    {
        Assert.Equal("""{"code":114,"message":"Top tips","data":[]}""", BaccaratLiveFrames.TipRanking([]).ToJsonString());
        Assert.Equal("""{"code":114,"message":"Top tips","data":[{"displayName":"An","amount":10000}]}""",
            BaccaratLiveFrames.TipRanking([new LiveTipper(7, "An", 10_000)]).ToJsonString());
        Assert.Equal("""{"code":406,"message":"Hết thời gian cược!"}""", BaccaratLiveFrames.Refused("Hết thời gian cược!").ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.Equal("""{"code":103,"bets":{"player":10000,"tie":20000}}""", BaccaratLiveFrames.BetAccepted(new Dictionary<short, long> { [3] = 20_000, [1] = 10_000, [9] = 5 }).ToJsonString());
    }

    /// <summary>The page's test of a 101 <c>showResults</c> (r000/C5_BaccaratLiveController.ts:600-602).</summary>
    private static bool PageAnimatesOn(JsonObject frame) =>
        ((string)frame["roundId"]!).Split('-')[1].Contains(((string)frame["lastRoundId"]!).Split('-')[1], StringComparison.Ordinal);

    private static LiveDealerRound Dealer(long session, DateTimeOffset? closes, string? result = null, long? jackpot = null) =>
        new(session, result is not null, closes, "HONNEY", result, result is null ? null : Now, null) { JackpotAmount = jackpot };

    private static LiveSunwinPop SunwinPop(long session, DateTimeOffset at, long? jackpot, string raw) =>
        new(324, session, at, null, jackpot, raw, "jp", [1], null);

    private static LiveJackpotPop Pop(IReadOnlyList<LiveJackpotShare> shares) =>
        new(324, 720030, 1_720_030, [1], KingNine, "jp", 94_027_771, shares.Sum(share => share.Stake), shares.Where(share => share.Wallet).Sum(share => share.Won),
            LiveJackpotReason.Shared, Now, shares);

    private static LiveBetRoundRecord Ours(long session, LiveBetRoundStatus status, DateTimeOffset closes) =>
        new(1_000 + session, 324, session, status, closes.AddSeconds(-27), closes, closes.AddSeconds(3), null, null, null, null, null);

    private static LiveResult Result(long session, string raw) => new(session, raw, Now, null);

    private static LiveTableView View(LiveDealerRound? dealer, LiveBetRoundRecord? round, Dictionary<short, long>? totals = null, int players = 0, IReadOnlyList<LiveResult>? results = null) =>
        new(1, new LiveTableRead(324, dealer, round, totals ?? [], players, new Dictionary<short, int>()), results ?? []);

    private static LivePlayerRound Round(long session, LiveBetRoundStatus status, Dictionary<short, long> stakes, long? returned, string? result) =>
        new(1_000 + session, session, status, null, Now, null, stakes, stakes.Values.Sum(), returned, returned is null ? null : 0, result);
}
