using System.Text.Json.Nodes;
using Games.TaiXiu.C5Jackpot;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.TaiXiu.C5Jackpot;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu Jackpot's frames, pure (docs/THIET-KE-TAI-XIU-JACKPOT.md §4; docs/HOP-DONG-TAI-XIU-JACKPOT.md §3–§4): the page's state from the table as
/// the host read it, in the upstream's own order (betting → locked → waiting → starting with the result), the betting it is shown never outliving
/// our close, a "starting" before every round's betting, and every frame the page reads with its fields spelled as the client reads them.
/// </summary>
public sealed class TaiXiuC5JackpotFramesTests
{
    private const short Tai = 1;
    private const short Xiu = 2;
    private const short Even = 3;
    private const short Odd = 4;

    private static readonly DateTimeOffset Now = new(2026, 11, 17, 1, 0, 0, TimeSpan.Zero);
    private static readonly LiveRoundTiming Timing = LiveRoundTiming.Default;
    private static readonly TaiXiuC5JackpotRules Rules = new();

    [Fact]
    public void While_our_round_is_open_the_page_bets_with_the_whole_seconds_left_and_every_gates_money_and_players()
    {
        var view = View(Dealer(5, Now.AddSeconds(20.4)), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17.4)), new() { [Tai] = 10_000, [Odd] = 20_000, [Even] = 0 }, new() { [Tai] = 1, [Odd] = 2 });

        var scene = TaiXiuC5JackpotFrames.SceneOf(view, Now, Timing, last: null);

        Assert.Equal(
            """{"code":101,"roundNumber":5,"state":"betting","timer":17,"dealerName":"FIONA","tableBets":{"big":10000,"small":0,"even":0,"odd":20000},"tableBetsPlayers":{"big":1,"small":0,"even":0,"odd":2}}""",
            TaiXiuC5JackpotFrames.RoundUpdate(scene).ToJsonString());
    }

    [Fact]
    public void Under_a_second_before_our_close_the_page_reads_locked_so_its_last_betting_never_outlives_the_close()
    {
        Assert.Equal(("betting", 1), StateAt(Now.AddSeconds(1)));
        Assert.Equal(("locked", 0), StateAt(Now.AddMilliseconds(999)));
        Assert.Equal(("locked", 0), StateAt(Now));

        static (string, int) StateAt(DateTimeOffset closes)
        {
            var scene = TaiXiuC5JackpotFrames.SceneOf(View(Dealer(5, closes.AddSeconds(3)), Ours(5, LiveBetRoundStatus.Open, closes)), Now, Timing, null);
            return (scene.State, scene.Timer);
        }
    }

    [Fact]
    public void After_our_close_the_page_is_locked_to_five_seconds_past_the_dealers_close_then_waits()
    {
        Assert.Equal("locked", StateAt(dealerCloses: Now.AddSeconds(2)));
        Assert.Equal("locked", StateAt(dealerCloses: Now.AddSeconds(-4.9)));
        Assert.Equal("waiting", StateAt(dealerCloses: Now.AddSeconds(-5)));
        Assert.Equal("waiting", StateAt(dealerCloses: Now.AddSeconds(-30)));

        static string StateAt(DateTimeOffset dealerCloses) =>
            TaiXiuC5JackpotFrames.SceneOf(View(Dealer(5, dealerCloses), Ours(5, LiveBetRoundStatus.Closed, dealerCloses.AddSeconds(-3))), Now, Timing, null).State;
    }

    [Fact]
    public void The_dealers_result_shows_in_starting_with_the_result_and_one_the_rules_cannot_read_is_not_shown()
    {
        var settled = TaiXiuC5JackpotFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "2,5,6"), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23))), Now, Timing, null);
        Assert.Equal(("starting", "2,5,6"), (settled.State, settled.ResultRaw));
        Assert.Equal("2,5,6", TaiXiuC5JackpotFrames.RoundUpdate(settled)["result"]!.GetValue<string>());

        var unread = TaiXiuC5JackpotFrames.SceneOf(View(Dealer(5, Now.AddSeconds(-20), "256"), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-23))), Now, Timing, null);
        Assert.Equal(("waiting", null), (unread.State, unread.ResultRaw));
        Assert.False(TaiXiuC5JackpotFrames.RoundUpdate(unread).ContainsKey("result"));
    }

    [Fact]
    public void A_new_dealer_round_waits_in_starting_while_our_driver_can_still_open_it_and_is_locked_when_it_cannot()
    {
        // 20 s to the Dealer's close: 3 s of margin and 5 s of least window leave 12 s to open ours.
        var early = TaiXiuC5JackpotFrames.SceneOf(View(Dealer(6, Now.AddSeconds(20)), Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-40))), Now, Timing, null);
        Assert.Equal(("starting", 6L, (string?)null), (early.State, early.RoundNumber, early.ResultRaw));
        Assert.Null(early.Round);
        Assert.Empty(early.TableBets);

        var late = TaiXiuC5JackpotFrames.SceneOf(View(Dealer(6, Now.AddSeconds(7.9)), null), Now, Timing, null);
        Assert.Equal("locked", late.State);
        var later = TaiXiuC5JackpotFrames.SceneOf(View(Dealer(6, Now.AddSeconds(-6)), null), Now, Timing, null);
        Assert.Equal("waiting", later.State);
    }

    [Theory]
    [InlineData("locked", true)]
    [InlineData("waiting", true)]
    [InlineData("starting", false)]
    [InlineData("betting", false)]
    [InlineData(null, false)]
    public void A_rounds_betting_comes_after_a_starting_always(string? last, bool inserted)
    {
        var betting = TaiXiuC5JackpotFrames.SceneOf(View(Dealer(6, Now.AddSeconds(20)), Ours(6, LiveBetRoundStatus.Open, Now.AddSeconds(17))), Now, Timing, null);

        var frames = TaiXiuC5JackpotFrames.FramesOf(betting, last);

        Assert.Equal(inserted ? ["starting", "betting"] : ["betting"], frames.Select(frame => frame["state"]!.GetValue<string>()));
        Assert.All(frames, frame => Assert.Equal(101, frame["code"]!.GetValue<int>()));
        if (inserted)
        {
            Assert.Equal(0, frames[0]["timer"]!.GetValue<int>());
            Assert.False(frames[0].ContainsKey("result"));
        }
    }

    [Fact]
    public void The_opening_carries_who_the_page_is_the_round_its_readable_results_and_its_bets()
    {
        var scene = TaiXiuC5JackpotFrames.SceneOf(View(Dealer(7, Now.AddSeconds(20)), Ours(7, LiveBetRoundStatus.Open, Now.AddSeconds(17))), Now, Timing, null);
        LiveResult[] results = [new(6, "1,1,5", Now, null), new(5, "335", Now, null), new(4, "6,6,6", Now, null)];

        var initial = TaiXiuC5JackpotFrames.Initial(scene, "alice", results, new Dictionary<short, long> { [Xiu] = 20_000, [Tai] = 0 });

        Assert.Equal(
            """{"code":100,"roundNumber":7,"state":"betting","timer":17,"dealerName":"FIONA","tableBets":{"big":0,"small":0,"even":0,"odd":0},"tableBetsPlayers":{"big":0,"small":0,"even":0,"odd":0},"user":"alice","history":[{"roundNumber":6,"result":"1,1,5"},{"roundNumber":4,"result":"6,6,6"}],"userBets":{"big":0,"small":20000}}""",
            initial.ToJsonString());
    }

    [Fact]
    public void The_result_frame_names_the_winning_gates_and_what_each_of_the_players_brought_back()
    {
        Assert.Equal(
            """{"code":104,"result":"2,5,6","isJackpot":false,"win_options":["big","odd"],"win":{"big":19500,"odd":39000}}""",
            TaiXiuC5JackpotFrames.RoundResult("2,5,6", new Dictionary<short, long> { [Odd] = 39_000, [Tai] = 19_500, [Xiu] = 0 })!.ToJsonString());
        Assert.Equal(
            """{"code":104,"result":"1,1,1","isJackpot":false,"win_options":["small","odd"],"win":{}}""",
            TaiXiuC5JackpotFrames.RoundResult("1,1,1", new Dictionary<short, long>())!.ToJsonString());
        Assert.Null(TaiXiuC5JackpotFrames.RoundResult("111", new Dictionary<short, long>()));
    }

    [Fact]
    public void The_upstreams_running_jackpot_rides_every_frame_once_the_feed_has_it()
    {
        var withMeter = Dealer(5, Now.AddSeconds(20.4)) with { JackpotAmount = 1_234_567_890 };
        var betting = TaiXiuC5JackpotFrames.SceneOf(View(withMeter, Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17.4))), Now, Timing, null);
        Assert.Equal(1_234_567_890, TaiXiuC5JackpotFrames.RoundUpdate(betting)["jackpotAmounts"]!["jackpot"]!.GetValue<long>());
        Assert.Equal(1_234_567_890, TaiXiuC5JackpotFrames.Initial(betting, "alice", [], new Dictionary<short, long>())["jackpotAmounts"]!["jackpot"]!.GetValue<long>());

        // Not seen yet: no meter (the page keeps the one it shows).
        var none = TaiXiuC5JackpotFrames.SceneOf(View(Dealer(5, Now.AddSeconds(20.4)), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17.4))), Now, Timing, null);
        Assert.False(TaiXiuC5JackpotFrames.RoundUpdate(none).ContainsKey("jackpotAmounts"));
    }

    [Fact]
    public void The_slots_faces_show_once_the_mirror_has_them_never_while_betting_and_no_pop_is_told_before_the_cores_step_b()
    {
        // The upstream's slot rides from its lock: shown locked, waiting and with the result, as two strings.
        var locked = TaiXiuC5JackpotFrames.SceneOf(View(Slot(Dealer(5, Now.AddSeconds(-1)), "6,6"), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-4))), Now, Timing, null);
        Assert.Equal(("locked", "6,6"), (locked.State, locked.Slot));
        Assert.Equal("""["6","6"]""", TaiXiuC5JackpotFrames.RoundUpdate(locked)["jackpot"]!.ToJsonString());
        var result = TaiXiuC5JackpotFrames.SceneOf(View(Slot(Dealer(5, Now.AddSeconds(-20), "6,6,6"), "6,6") with { IsJackpot = true }, Ours(5, LiveBetRoundStatus.Settled, Now.AddSeconds(-23))), Now, Timing, null);
        Assert.Equal(("starting", "6,6"), (result.State, result.Slot));

        // 🔴 Never on a betting frame: the page would stop the reels it spins for the round.
        var betting = TaiXiuC5JackpotFrames.SceneOf(View(Slot(Dealer(5, Now.AddSeconds(20.4)), "1,1"), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17.4))), Now, Timing, null);
        Assert.Equal(("betting", null), (betting.State, betting.Slot));
        Assert.All(TaiXiuC5JackpotFrames.FramesOf(betting, "locked"), frame => Assert.False(frame.ContainsKey("jackpot")));

        // A slot not this game's (a slotless table's placeholder, two faces unjoined) is not shown.
        Assert.Null(TaiXiuC5JackpotFrames.SceneOf(View(Slot(Dealer(5, Now.AddSeconds(-1)), "jp"), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-4))), Now, Timing, null).Slot);
        Assert.Null(TaiXiuC5JackpotFrames.SceneOf(View(Slot(Dealer(5, Now.AddSeconds(-1)), "66"), Ours(5, LiveBetRoundStatus.Closed, Now.AddSeconds(-4))), Now, Timing, null).Slot);

        // 104 carries the slot; the upstream's pop (IsJackpot) is not told until a share of it is ours.
        Assert.Equal(
            """{"code":104,"result":"6,6,6","isJackpot":false,"win_options":["big","even"],"win":{"big":19500},"jackpot":["6","6"]}""",
            TaiXiuC5JackpotFrames.RoundResult("6,6,6", new Dictionary<short, long> { [Tai] = 19_500 }, result.Slot)!.ToJsonString());

        static LiveDealerRound Slot(LiveDealerRound dealer, string raw) => dealer with { JackpotRaw = raw };
    }

    [Fact]
    public void Every_other_frame_is_spelled_as_the_page_reads_it()
    {
        Assert.Equal("""{"code":103,"bets":{"big":10000,"odd":50000}}""", TaiXiuC5JackpotFrames.BetAccepted(new Dictionary<short, long> { [Odd] = 50_000, [Tai] = 10_000, [Even] = 0 }).ToJsonString());
        Assert.Equal("""{"code":406}""", TaiXiuC5JackpotFrames.Code(TaiXiuC5JackpotWire.BetInsufficientBalance).ToJsonString());
        Assert.Equal("""{"code":108}""", TaiXiuC5JackpotFrames.Code(TaiXiuC5JackpotWire.TipAccepted).ToJsonString());
        Assert.Equal("""{"code":413}""", TaiXiuC5JackpotFrames.Code(TaiXiuC5JackpotWire.TipInsufficientBalance).ToJsonString());
        Assert.Equal("""{"code":417}""", TaiXiuC5JackpotFrames.Code(TaiXiuC5JackpotWire.NoMessageReceived).ToJsonString());
        Assert.Equal("""{"code":117,"history":{"count":0,"docs":[]}}""", TaiXiuC5JackpotFrames.NoJackpotHistory().ToJsonString());
        Assert.Equal(
            """{"code":114,"data":[{"displayName":"bob","amount":20000}]}""",
            TaiXiuC5JackpotFrames.TopTips([new LiveTipper(8, "bob", 20_000)]).ToJsonString());
    }

    [Fact]
    public void The_bet_history_lists_ended_rounds_a_gate_an_entry_with_what_each_brought_back()
    {
        LivePlayerRound[] rounds =
        [
            Round(9, LiveBetRoundStatus.Settled, new() { [Tai] = 10_000, [Xiu] = 20_000, [Odd] = 30_000 }, returned: 19_500 + 58_500, "2,5,6"),
            Round(8, LiveBetRoundStatus.Voided, new() { [Even] = 40_000 }, returned: 40_000, null),
            Round(7, LiveBetRoundStatus.Open, new() { [Tai] = 10_000 }, returned: null, null),
            Round(6, LiveBetRoundStatus.Settled, new() { [Tai] = 10_000 }, returned: 1, "4,5,6"),
        ];
        var unpriced = new List<long>();

        var bets = TaiXiuC5JackpotFrames.BetHistory(Rules, rounds, round => unpriced.Add(round.SessionId))["bets"]!.AsArray();

        Assert.Equal(
            ["9:big:WIN:10000:19500:2,5,6", "9:small:LOSE:20000:0:2,5,6", "9:odd:WIN:30000:58500:2,5,6", "8:even:REFUND:40000:40000:"],
            bets.Select(bet => $"{bet!["roundNumber"]}:{bet["betOption"]}:{bet["status"]}:{bet["betAmount"]}:{bet["winAmount"]}:{bet["roundResult"]}"));
        Assert.Equal([6L], unpriced);
        Assert.All(bets, bet => Assert.Equal("2026-11-17T01:00:00.000Z", bet!["createdAt"]!.GetValue<string>()));
    }

    [Fact]
    public void The_guests_money_and_number_are_added_to_what_the_page_is_shown()
    {
        var scene = TaiXiuC5JackpotFrames.SceneOf(View(Dealer(5, Now.AddSeconds(20)), Ours(5, LiveBetRoundStatus.Open, Now.AddSeconds(17)), new() { [Tai] = 10_000 }, new() { [Tai] = 1 }), Now, Timing, null);

        var shown = TaiXiuC5JackpotFrames.WithGuests(scene, new Dictionary<short, long> { [Tai] = 500_000, [Odd] = 100_000 }, new Dictionary<short, int> { [Tai] = 3, [Odd] = 1 });

        Assert.Equal("""{"big":510000,"small":0,"even":0,"odd":100000}""", TaiXiuC5JackpotFrames.RoundUpdate(shown)["tableBets"]!.ToJsonString());
        Assert.Equal("""{"big":4,"small":0,"even":0,"odd":1}""", TaiXiuC5JackpotFrames.RoundUpdate(shown)["tableBetsPlayers"]!.ToJsonString());
        Assert.Same(scene, TaiXiuC5JackpotFrames.WithGuests(scene, new Dictionary<short, long>(), new Dictionary<short, int>()));
    }

    [Fact]
    public void A_bet_is_one_to_four_lines_of_the_four_gates_and_a_tip_one_of_the_pages_gifts()
    {
        Assert.Equal([(Tai, 10_000L), (Odd, 50_000L)], TaiXiuC5JackpotSeat.LinesOf(Command("""[{"type":"big","amount":10000},{"type":"odd","amount":50000}]"""))!.Select(line => (line.Gate, line.Amount)));
        Assert.Null(TaiXiuC5JackpotSeat.LinesOf(Command("[]")));
        Assert.Null(TaiXiuC5JackpotSeat.LinesOf(Command("""[{"type":"big","amount":1},{"type":"big","amount":1},{"type":"big","amount":1},{"type":"big","amount":1},{"type":"big","amount":1}]""")));
        Assert.Null(TaiXiuC5JackpotSeat.LinesOf(Command("""[{"type":"Big","amount":10000}]""")));
        Assert.Null(TaiXiuC5JackpotSeat.LinesOf(Command("""[{"type":"tai","amount":10000}]""")));
        Assert.Null(TaiXiuC5JackpotSeat.LinesOf(Command("""[{"type":"big","amount":0}]""")));
        Assert.Null(TaiXiuC5JackpotSeat.LinesOf(Command("""[{"type":"big","amount":"10000"}]""")));
        Assert.Null(TaiXiuC5JackpotSeat.LinesOf(Command("""[{"type":"big","amount":9007199254740992}]""")));

        Assert.Equal(10_000, TaiXiuC5JackpotSeat.GiftOf(JsonNode.Parse("""{"code":201,"amount":10000}""")!.AsObject()));
        Assert.Null(TaiXiuC5JackpotSeat.GiftOf(JsonNode.Parse("""{"code":201,"amount":2000000}""")!.AsObject()));
        Assert.Null(TaiXiuC5JackpotSeat.GiftOf(JsonNode.Parse("""{"code":201,"amount":15000}""")!.AsObject()));

        static JsonObject Command(string bets) => JsonNode.Parse($$"""{"code":200,"tableId":"77782","gameId":"sb_77782","bets":{{bets}}}""")!.AsObject();
    }

    private static LiveDealerRound Dealer(long session, DateTimeOffset? closes, string? result = null) =>
        new(session, result is not null, closes, "FIONA", result, result is null ? null : Now, null);

    private static LiveBetRoundRecord Ours(long session, LiveBetRoundStatus status, DateTimeOffset closes) =>
        new(1_000 + session, 327, session, status, closes.AddSeconds(-17), closes, closes.AddSeconds(3), null, null, null, null, null);

    private static LiveTableView View(
        LiveDealerRound? dealer, LiveBetRoundRecord? round, Dictionary<short, long>? totals = null, Dictionary<short, int>? players = null) =>
        new(1, new LiveTableRead(327, dealer, round, totals ?? [], players?.Values.Sum() ?? 0, players ?? []), []);

    private static LivePlayerRound Round(long session, LiveBetRoundStatus status, Dictionary<short, long> stakes, long? returned, string? result) =>
        new(1_000 + session, session, status, null, Now, null, stakes, stakes.Values.Sum(), returned, returned is null ? null : 0, result);
}
