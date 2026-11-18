using System.Text.Json.Nodes;
using Games.Baccarat.LongBao;
using Platform.Core.Live;
using Platform.GameHost.Games.Baccarat.LongBao;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Baccarat Long Bảo's frames, pure (docs/THIET-KE-BACCARAT-LONG-BAO.md §4–§5; docs/HOP-DONG-BACCARAT-LONG-BAO.md §3): the page's state from the
/// table as the host read it, the betting it is shown never outliving our close, the round it is shown held while the driver may still open the
/// next, the end of a round with no 104, and every frame the page reads with its fields spelled as the client reads them — shaped as the live
/// capture of table 77779.
/// </summary>
public sealed class BaccaratLongBaoFramesTests
{
    private const string BankerBySix = "s1v10-s4v13-s3v10|s2v3-s2v3|banker::1.95-banker_dragon:dragon_6:5-banker_pair::12-either_pair::6-perfect_pair:1_pair:25";
    private const string Tie = "s1v11-s1v4-s2v2|s4v1-s2v2-s1v3|tie::9";
    private const string Lightning = "s1v12-s3v12-s1v1|s2v12-s2v2-s4v12|banker::1.95-player_pair::12-either_pair::15";

    // A natural tie as table 77779 wrote it (the capture of 2026-11-18, round 77779-1794970024806): 9–9 on two cards each.
    private const string NaturalTie = "s2v9-s4v11|s3v7-s2v2|tie::9-player_dragon:natural_tie:1-banker_dragon:natural_tie:1";

    private static readonly DateTimeOffset Now = new(2026, 11, 18, 1, 0, 0, TimeSpan.Zero);
    private static readonly LiveRoundTiming Timing = LiveRoundTiming.Default;
    private static readonly BaccaratLongBaoRules Rules = new();

    [Fact]
    public void While_our_round_is_open_the_page_bets_with_the_whole_seconds_left_to_our_close_and_no_lightning()
    {
        var view = View(Dealer(242738, Now.AddSeconds(20.4)), Ours(242738, LiveBetRoundStatus.Open, Now.AddSeconds(17.4)),
            new() { [2] = 30_000, [3] = 0, [9] = 10_000 }, players: 2);

        var scene = BaccaratLongBaoFrames.SceneOf(view, Now, Timing, last: null);

        Assert.Equal(
            """{"code":101,"tableId":"77779","roundId":"77779-242738","roundNumber":242738,"state":"betting","timer":17,"playerCards":"","bankerCards":"","dealerName":"JUJUBE","players":2,"tableBets":{"banker":30000,"banker_dragon":10000},"multipliers":{},"lastRoundId":"77779-242737"}""",
            BaccaratLongBaoFrames.RoundUpdate(scene).ToJsonString());
    }

    [Fact]
    public void Under_a_second_before_our_close_the_page_reads_locked_with_no_timer_so_its_last_betting_never_outlives_the_close()
    {
        Assert.Equal(("betting", 1), StateAt(Now.AddSeconds(1)));
        Assert.Equal(("locked", 0), StateAt(Now.AddMilliseconds(999)));
        Assert.Equal(("locked", 0), StateAt(Now));

        var locked = BaccaratLongBaoFrames.RoundUpdate(BaccaratLongBaoFrames.SceneOf(View(Dealer(5, Now.AddSeconds(3)), Ours(5, LiveBetRoundStatus.Open, Now)), Now, Timing, null));
        Assert.False(locked.ContainsKey("timer"));
        Assert.False(locked.ContainsKey("result"));
        Assert.Equal(("", ""), ((string)locked["playerCards"]!, (string)locked["bankerCards"]!));
        Assert.Equal("""{}""", locked["tableBets"]!.ToJsonString());
        Assert.Equal("""{}""", locked["multipliers"]!.ToJsonString());

        static (string, int) StateAt(DateTimeOffset closes)
        {
            var scene = BaccaratLongBaoFrames.SceneOf(View(Dealer(5, closes.AddSeconds(3)), Ours(5, LiveBetRoundStatus.Open, closes)), Now, Timing, null);
            return (scene.State, scene.Timer);
        }
    }

    [Fact]
    public void The_dealers_result_shows_as_the_upstreams_result_state_with_both_card_strings_and_no_timer()
    {
        var results = new[] { Result(242739, BankerBySix), Result(242738, Tie) };
        var settled = BaccaratLongBaoFrames.SceneOf(
            View(Dealer(242739, Now.AddSeconds(-20), BankerBySix), Ours(242739, LiveBetRoundStatus.Settled, Now.AddSeconds(-23)), results: results), Now, Timing, null);

        Assert.Equal(
            $$"""{"code":101,"tableId":"77779","roundId":"77779-242739","roundNumber":242739,"state":"result","playerCards":"s1v10-s4v13-s3v10","bankerCards":"s2v3-s2v3","dealerName":"JUJUBE","players":0,"tableBets":{},"multipliers":{},"result":"{{BankerBySix}}","lastRoundId":"77779-242738"}""",
            BaccaratLongBaoFrames.RoundUpdate(settled).ToJsonString());

        // A result recorded while our round still says open (the Dealer closed early): no betting is shown.
        var early = BaccaratLongBaoFrames.SceneOf(View(Dealer(5, Now.AddSeconds(30), BankerBySix), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(27))), Now, Timing, null);
        Assert.Equal("result", early.State);

        // A result the rules cannot read (here its cards say the Banker wins, it says the Player) is not shown: locked, no cards.
        const string contradiction = "s4v12-s3v5-s1v12|s4v8-s2v8|player::2-banker_pair::12-either_pair::6";
        var unread = BaccaratLongBaoFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), contradiction), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-23))), Now, Timing, null);
        Assert.Equal("locked", unread.State);
        Assert.Null(unread.Result);
        Assert.Equal("", (string)BaccaratLongBaoFrames.RoundUpdate(unread)["playerCards"]!);

        // A natural tie written without its Long Bảo entries is no form of the upstream's: not shown either.
        var bare = BaccaratLongBaoFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "s1v8-s1v13|s2v8-s2v10|tie::9"), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-23))), Now, Timing, null);
        Assert.Equal("locked", bare.State);

        // As the upstream writes it, it is a result like any other.
        var naturalTie = BaccaratLongBaoFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), NaturalTie), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23))), Now, Timing, null);
        Assert.Equal("result", naturalTie.State);
        Assert.True(naturalTie.Result!.Outcome.NaturalTie);
        Assert.Equal(NaturalTie, (string)BaccaratLongBaoFrames.RoundUpdate(naturalTie)["result"]!);
    }

    [Fact]
    public void A_round_that_ended_with_no_104_is_ended_for_the_page_by_its_own_showResults_that_reads_nothing()
    {
        var scene = BaccaratLongBaoFrames.SceneOf(View(Dealer(242740, Now.AddSeconds(-20)), Ours(242740, LiveBetRoundStatus.Voided, Now.AddSeconds(-23)),
            results: [Result(242739, BankerBySix)]), Now, Timing, null);

        var ended = BaccaratLongBaoFrames.RoundEnded(scene);
        Assert.Equal(
            """{"code":101,"tableId":"77779","roundId":"77779-242740","roundNumber":242740,"state":"showResults","playerCards":"","bankerCards":"","dealerName":"JUJUBE","players":0,"tableBets":{},"multipliers":{},"lastRoundId":"77779-242739"}""",
            ended.ToJsonString());

        // The page's own test in showResults (r000/C5_BaccaratLiveLongBaoController.ts:565-567) is false: it reads no result from it.
        Assert.False(PageAnimatesOn(ended));
    }

    [Theory]
    [InlineData(242740L, 242739L, 242739L)]
    [InlineData(1_000_000L, 999_999L, 999_999L)]
    [InlineData(242740L, 42740L, 242741L)]
    [InlineData(242730L, 0L, 242731L)]
    [InlineData(10L, 1L, 11L)]
    public void No_round_ever_names_one_its_number_contains_as_the_round_before(long round, long before, long told)
    {
        Assert.Equal(told, BaccaratLongBaoFrames.LastRoundToTell(round, before));
        var scene = BaccaratLongBaoScene.None with { RoundNumber = round, LastRoundNumber = before };
        Assert.False(PageAnimatesOn(BaccaratLongBaoFrames.RoundEnded(scene)));
        Assert.False(PageAnimatesOn(BaccaratLongBaoFrames.RoundUpdate(scene)));
    }

    [Fact]
    public void A_new_dealer_round_without_ours_yet_holds_the_round_shown_while_the_driver_may_still_open_it()
    {
        var shown = BaccaratLongBaoFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), BankerBySix), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23))), Now, Timing, null);
        var older = Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23));

        Assert.Same(shown, BaccaratLongBaoFrames.SceneOf(View(Dealer(6, Now.AddSeconds(30)), older), Now, Timing, shown));

        var late = BaccaratLongBaoFrames.SceneOf(View(Dealer(6, Now.AddSeconds(5)), older), Now, Timing, shown);
        Assert.Equal((6L, "locked"), (late.RoundNumber, late.State));
    }

    [Fact]
    public void The_opening_names_the_page_its_room_its_road_newest_first_fifty_at_most_and_its_bets()
    {
        var results = Enumerable.Range(0, 60).Select(i => Result(242800 - i, i % 2 == 0 ? BankerBySix : Lightning)).Append(Result(1, "garbage")).ToList();
        var scene = BaccaratLongBaoFrames.SceneOf(View(Dealer(242801, Now.AddSeconds(20)), Ours(242801, LiveBetRoundStatus.Open, Now.AddSeconds(17)), results: results), Now, Timing, null);

        var initial = BaccaratLongBaoFrames.Initial(scene, "lgbshow1", results, new Dictionary<short, long> { [9] = 20_000, [1] = 10_000 });
        Assert.Equal(100, (int)initial["code"]!);
        Assert.Equal(("lgbshow1", "baccarat_77779", "77779"), ((string)initial["user"]!, (string)initial["chatRoomId"]!, (string)initial["tableId"]!));
        Assert.Equal("""{"player":10000,"banker_dragon":20000}""", initial["userBets"]!.ToJsonString());
        var history = initial["history"]!.AsArray();
        Assert.Equal(50, history.Count);
        Assert.Equal(("77779-242800", 242800L, BankerBySix), ((string)history[0]!["roundId"]!, (long)history[0]!["roundNumber"]!, (string)history[0]!["result"]!));
        Assert.Equal(242751L, (long)history[^1]!["roundNumber"]!);
    }

    [Fact]
    public void The_finish_lists_the_entries_as_the_upstream_lists_them_and_each_gate_what_it_brought_back()
    {
        var result = BaccaratLongBaoResult.TryRead(BankerBySix)!;
        var stakes = new Dictionary<short, long> { [2] = 10_000, [1] = 10_000, [6] = 10_000, [7] = 10_000, [9] = 20_000 };
        var returns = Platform.GameHost.Games.Baccarat.Live.BaccaratLiveFrames.GateReturns(Rules, BankerBySix, stakes, 19_500 + 60_000 + 250_000 + 100_000)!;
        var finish = BaccaratLongBaoFrames.Finish(242739, result, BankerBySix, Platform.GameHost.Games.Baccarat.Live.BaccaratLiveFrames.Wins(returns));
        Assert.Equal(
            $$$"""{"code":104,"tableId":"77779","roundId":"77779-242739","result":"{{{BankerBySix}}}","cards":{"player":["s1v10","s4v13","s3v10"],"banker":["s2v3","s2v3"]},"win":{"banker":19500,"either_pair":60000,"perfect_pair":250000,"banker_dragon":100000},"win_options":["banker","banker_dragon:dragon_6","banker_pair","either_pair","perfect_pair:1_pair"],"multipliers":{}}""",
            finish.ToJsonString());

        // The lightning in the string is never paid: either pair returns its six.
        var lit = BaccaratLongBaoFrames.Finish(1, BaccaratLongBaoResult.TryRead(Lightning)!, Lightning,
            Platform.GameHost.Games.Baccarat.Live.BaccaratLiveFrames.Wins(Platform.GameHost.Games.Baccarat.Live.BaccaratLiveFrames.GateReturns(Rules, Lightning, new Dictionary<short, long> { [6] = 10_000 }, 60_000)!));
        Assert.Equal("""{"either_pair":60000}""", lit["win"]!.ToJsonString());
    }

    [Fact]
    public void A_natural_tie_lists_both_long_bao_entries_as_the_upstream_does_and_brings_their_stakes_back()
    {
        // Every gate at 10 000: Con and Cái back, the tie ×9, both Long Bảo back (Hoà tự nhiên: hoàn tiền), the pairs lose.
        var stakes = Enumerable.Range(1, 9).ToDictionary(gate => (short)gate, _ => 10_000L);
        var returns = Platform.GameHost.Games.Baccarat.Live.BaccaratLiveFrames.GateReturns(Rules, NaturalTie, stakes, 10_000 + 10_000 + 90_000 + 10_000 + 10_000)!;
        var finish = BaccaratLongBaoFrames.Finish(1794970024806, BaccaratLongBaoResult.TryRead(NaturalTie)!, NaturalTie,
            Platform.GameHost.Games.Baccarat.Live.BaccaratLiveFrames.Wins(returns));

        Assert.Equal("""{"player":10000,"banker":10000,"tie":90000,"player_dragon":10000,"banker_dragon":10000}""", finish["win"]!.ToJsonString());

        // The captured 104's win_options; the page refunds both Long Bảo boxes on "natural_tie" in the result and lights neither in a tie
        // (r000/C5_BaccaratLiveLongBaoController.ts:739-743).
        Assert.Equal("""["tie","player_dragon:natural_tie","banker_dragon:natural_tie"]""", finish["win_options"]!.ToJsonString());
        Assert.Equal(NaturalTie, (string)finish["result"]!);
    }

    [Fact]
    public void The_bet_history_tells_settled_rounds_only_a_line_a_gate_together_nine_at_most_with_the_stake_in_what_came_back()
    {
        var all = new Dictionary<short, long>();
        for (short gate = 1; gate <= 9; gate++)
        {
            all[gate] = 10_000;
        }

        // Every gate on the Banker by six: banker 19 500, banker pair 120 000, either 60 000, perfect 250 000, banker dragon 50 000.
        var history = BaccaratLongBaoFrames.BetHistory(Rules, [
            Round(242741, LiveBetRoundStatus.Settled, all, 19_500 + 120_000 + 60_000 + 250_000 + 50_000, BankerBySix),
            Round(242740, LiveBetRoundStatus.Voided, new() { [1] = 10_000 }, null, null),
            Round(242739, LiveBetRoundStatus.Settled, new() { [1] = 10_000, [3] = 10_000 }, 10_000 + 90_000, Tie),
        ]);
        var lines = history["bets"]!.AsArray().Select(line => $"{(long)line!["roundNumber"]!}:{(string)line["betOption"]!}:{(string)line["status"]!}:{(long)line["winAmount"]!}").ToList();
        Assert.Equal(
            [
                "242741:player:LOSE:0", "242741:banker:WIN:19500", "242741:tie:LOSE:0", "242741:player_pair:LOSE:0", "242741:banker_pair:WIN:120000",
                "242741:either_pair:WIN:60000", "242741:perfect_pair:WIN:250000", "242741:player_dragon:LOSE:0", "242741:banker_dragon:WIN:50000",
                "242739:player:WIN:10000", "242739:tie:WIN:90000",
            ],
            lines);
        Assert.Equal(106, (int)history["code"]!);

        // A round whose gates do not add up to what it paid is not told, and said.
        var said = new List<long>();
        BaccaratLongBaoFrames.BetHistory(Rules, [Round(9, LiveBetRoundStatus.Settled, new() { [2] = 10_000 }, 1, BankerBySix)], round => said.Add(round.SessionId));
        Assert.Equal([9L], said);
    }

    [Fact]
    public void The_guests_money_and_number_are_added_to_what_the_page_is_shown()
    {
        var scene = BaccaratLongBaoFrames.SceneOf(View(Dealer(5, Now.AddSeconds(20)), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17)), new() { [2] = 10_000 }, players: 1), Now, Timing, null);
        var shown = BaccaratLongBaoFrames.WithGuests(scene, new Dictionary<short, long> { [2] = 50_000, [9] = 20_000 }, 7);
        Assert.Equal("""{"banker":60000,"banker_dragon":20000}""", BaccaratLongBaoFrames.RoundUpdate(shown)["tableBets"]!.ToJsonString());
        Assert.Equal(8, (int)BaccaratLongBaoFrames.RoundUpdate(shown)["players"]!);
    }

    private static bool PageAnimatesOn(JsonObject frame) =>
        ((string)frame["roundId"]!).Split('-')[1].Contains(((string)frame["lastRoundId"]!).Split('-')[1], StringComparison.Ordinal);

    private static LiveDealerRound Dealer(long session, DateTimeOffset? closes, string? result = null) =>
        new(session, result is not null, closes, "JUJUBE", result, result is null ? null : Now, null);

    private static LiveBetRoundRecord Ours(long session, LiveBetRoundStatus status, DateTimeOffset closes) =>
        new(1_000 + session, 328, session, status, closes.AddSeconds(-27), closes, closes.AddSeconds(3), null, null, null, null, null);

    private static LiveResult Result(long session, string raw) => new(session, raw, Now, null);

    private static LiveTableView View(LiveDealerRound? dealer, LiveBetRoundRecord? round, Dictionary<short, long>? totals = null, int players = 0, IReadOnlyList<LiveResult>? results = null) =>
        new(1, new LiveTableRead(328, dealer, round, totals ?? [], players, new Dictionary<short, int>()), results ?? []);

    private static LivePlayerRound Round(long session, LiveBetRoundStatus status, Dictionary<short, long> stakes, long? returned, string? result) =>
        new(1_000 + session, session, status, null, Now, null, stakes, stakes.Values.Sum(), returned, returned is null ? null : 0, result);
}
