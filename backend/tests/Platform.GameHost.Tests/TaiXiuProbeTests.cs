using System.Text.Json.Nodes;
using Platform.GameHost.Games.TaiXiu;
using Platform.LoadGen;
using Platform.Protocol;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The Tài Xỉu probe's pure parts (Platform.LoadGen, TaiXiuProbe): its schedule and arguments, the side it bets on, the share
/// matched and the summary of a point — and its model of the game, fed the frames the server's own builders write
/// (TaiXiuClassicFrames, TaiXiuMessages) through the codec both ways, as a socket hands them over: what the probe reads is what the
/// server writes. Against servers: LoadGeneratorTests.Probe.
/// </summary>
public sealed class TaiXiuProbeTests
{
    private static readonly DateTimeOffset Wall = DateTimeOffset.UnixEpoch;

    [Fact]
    public void The_schedule_is_a_pass_through_the_points_in_the_order_given_then_the_next_pass()
    {
        var options = new TaiXiuProbeOptions { Points = [new(Ms(15_000), 1_000), new(Ms(2_000), 7_000)], RoundsPerPoint = 3 };

        Assert.Equal(
            [
                new PlannedBet(1, 1, Ms(15_000), 1_000), new PlannedBet(2, 1, Ms(2_000), 7_000),
                new PlannedBet(1, 2, Ms(15_000), 1_000), new PlannedBet(2, 2, Ms(2_000), 7_000),
                new PlannedBet(1, 3, Ms(15_000), 1_000), new PlannedBet(2, 3, Ms(2_000), 7_000),
            ],
            options.Schedule());
    }

    [Fact]
    public void By_default_the_probe_bets_every_offset_with_every_amount_three_times_over()
    {
        var options = new TaiXiuProbeOptions();

        // 15 s, 5 s and 2 s before the close, each with 1, 10 and 70 million (docs/THIET-KE-BOT-CHUNG.md §3.2, step 3).
        Assert.Equal(
            [
                (15, 1_000_000L), (15, 10_000_000L), (15, 70_000_000L), (5, 1_000_000L), (5, 10_000_000L), (5, 70_000_000L),
                (2, 1_000_000L), (2, 10_000_000L), (2, 70_000_000L),
            ],
            options.Points.Select(p => ((int)p.Offset.TotalSeconds, p.Amount)));
        var plan = options.Schedule();
        Assert.Equal(27, plan.Count);
        Assert.Equal(729_000_000, plan.Sum(b => b.Amount));
        Assert.All(Enumerable.Range(1, 9), point => Assert.Equal([1, 2, 3], plan.Where(b => b.Point == point).Select(b => b.Pass)));
    }

    [Fact]
    public void Points_are_read_as_a_time_before_the_close_and_a_whole_number_of_coins_and_nothing_else_is_taken()
    {
        Assert.Equal(
            [new ProbePoint(Ms(15_000), 1_000_000), new ProbePoint(Ms(500), 2_000), new ProbePoint(Ms(120_000), 9_007_199_254_740_991)],
            TaiXiuProbeOptions.ParsePoints("15s:1000000,500ms:2000,2m:9007199254740991"));

        foreach (var bad in new[] { "15s", "15s:", ":1000", "15:1000", "0s:1000", "15s:0", "15s:-5", "15s:1.5", "15s:1e6", "15s:9007199254740992", "15s:1000,", "15s:1000:2" })
        {
            var refused = Assert.Throws<ArgumentException>(() => TaiXiuProbeOptions.ParsePoints(bad));
            Assert.StartsWith("--points: ", refused.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_options_come_from_the_command_line_with_the_defaults_where_it_is_silent()
    {
        var defaults = TaiXiuProbeOptions.From(Arguments.Parse([]));
        Assert.Equal((TaiXiuProbeOptions.DefaultPoints, 3, false), (defaults.Points, defaults.RoundsPerPoint, defaults.Json));

        var given = TaiXiuProbeOptions.From(Arguments.Parse(["--points", "1s:5000", "--rounds-per-point", "5", "--codec", "json"]));
        Assert.Equal([new ProbePoint(Ms(1_000), 5_000)], given.Points);
        Assert.Equal((5, true), (given.RoundsPerPoint, given.Json));

        Assert.Throws<ArgumentException>(() => TaiXiuProbeOptions.From(Arguments.Parse(["--rounds-per-point", "0"])));
        Assert.Throws<ArgumentException>(() => TaiXiuProbeOptions.From(Arguments.Parse(["--codec", "xml"])));
        Assert.Throws<ArgumentException>(() => TaiXiuProbeOptions.From(Arguments.Parse(["--points", "soon:1000"])));
    }

    [Fact]
    public void The_heavier_side_is_the_one_with_more_money_and_Tai_on_a_tie()
    {
        Assert.Equal(ProbeSide.Tai, TaiXiuProbeModel.HeavierSide(taiStake: 9_000_001, xiuStake: 9_000_000));
        Assert.Equal(ProbeSide.Xiu, TaiXiuProbeModel.HeavierSide(taiStake: 9_000_000, xiuStake: 9_000_001));
        Assert.Equal(ProbeSide.Tai, TaiXiuProbeModel.HeavierSide(taiStake: 5_000, xiuStake: 5_000));
        Assert.Equal(ProbeSide.Tai, TaiXiuProbeModel.HeavierSide(taiStake: 0, xiuStake: 0));
        // The side is the wire's eid (TaiXiuGameView.ts:340-341).
        Assert.Equal((TaiXiuClassicWire.Tai, TaiXiuClassicWire.Xiu), ((int)ProbeSide.Tai, (int)ProbeSide.Xiu));
    }

    [Fact]
    public void The_matched_share_of_a_bet_is_what_the_balancing_did_not_refund()
    {
        Assert.Equal(1.0, TaiXiuProbeModel.MatchedFraction(70_000_000, refund: 0));
        Assert.Equal(0.75, TaiXiuProbeModel.MatchedFraction(1_000_000, refund: 250_000));
        Assert.Equal(0.0, TaiXiuProbeModel.MatchedFraction(10_000_000, refund: 10_000_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => TaiXiuProbeModel.MatchedFraction(0, refund: 0));
    }

    [Fact]
    public void A_points_summary_counts_its_bets_and_takes_the_mean_least_and_most_of_their_matched_shares()
    {
        var points = new[] { new ProbePoint(Ms(15_000), 1_000), new ProbePoint(Ms(2_000), 2_000) };
        ProbeBet[] bets =
        [
            Bet(point: 1, ProbeAnswer.Taken, ProbeEnd.Settled, matched: 1.0),
            Bet(point: 1, ProbeAnswer.Taken, ProbeEnd.Settled, matched: 0.5),
            Bet(point: 1, ProbeAnswer.Refused, ProbeEnd.None, matched: null),
            Bet(point: 2, ProbeAnswer.Taken, ProbeEnd.Voided, matched: null),
            Bet(point: 2, ProbeAnswer.Insufficient, end: null, matched: null),
            Bet(point: 2, ProbeAnswer.Unanswered, ProbeEnd.Unsettled, matched: null),
            Bet(point: 2, ProbeAnswer.Snapshot, ProbeEnd.Settled, matched: 0.25),
        ];

        var summaries = ProbePointSummary.Of(points, roundsPerPoint: 4, bets);

        Assert.Equal(
            [
                new ProbePointSummary(1, 15_000, 1_000, 4, Placed: 3, Count: 2, 0.75, 0.5, 1.0, Refused: 1, Voided: 0, Insufficient: 0, Unknown: 0),
                new ProbePointSummary(2, 2_000, 2_000, 4, Placed: 3, Count: 1, 0.25, 0.25, 0.25, Refused: 0, Voided: 1, Insufficient: 1, Unknown: 1),
            ],
            summaries);
        // A point no bet reached has no mean to show: nothing, not a zero.
        var none = Assert.Single(ProbePointSummary.Of([new ProbePoint(Ms(5_000), 3_000)], 3, []));
        Assert.Equal((3, 0, 0), (none.Planned, none.Placed, none.Count));
        Assert.Null(none.MeanMatched);
        Assert.Null(none.MinMatched);
        Assert.Null(none.MaxMatched);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_round_a_1002_opens_is_bet_its_offset_before_the_close_on_the_side_the_room_shows_heavier_and_its_1004_tells_the_refund(bool json)
    {
        var model = new TaiXiuProbeModel([new PlannedBet(1, 1, Ms(15_000), 1_000_000)]);
        // Subscribed while round 10 shows its result: nothing to bet on, the betting time told (50 s).
        Assert.Null(model.Read(Wire(Snapshot(10, TaiXiuPhase.Result, remaining: 9_000), json), Ms(0)));
        Assert.Equal((10L, false, 50_000L), (model.Sid, model.Betting, model.BettingMilliseconds!.Value));
        Assert.Null(model.DueAt);
        // Round 11 opens at 1 s, the client counting 50 s from then; the room fills, Xỉu heavier.
        model.Read(Wire(TaiXiuClassicFrames.NewRound(11), json), Ms(1_000));
        model.Read(Wire(TaiXiuClassicFrames.Totals(new(0, 0), new(0, 0)), json), Ms(1_000));
        model.Read(Wire(TaiXiuClassicFrames.Totals(new(5_000_000, 40), new(9_000_000, 50)), json), Ms(20_000));
        Assert.Equal<TimeSpan?>(Ms(36_000), model.DueAt);

        var bet = model.Place(Ms(36_002), Wall, balance: 100_000_000);

        Assert.Equal((11L, ProbeSide.Xiu, 5_000_000L, 9_000_000L, 1_000_000L, 100_000_000L), (bet.Sid, bet.Side, bet.TaiTotal, bet.XiuTotal, bet.Amount, bet.Balance));
        Assert.Equal((1, 1, 15_000L, 14_998L), (bet.Point, bet.Pass, bet.OffsetMs, bet.BeforeCloseMs));
        Assert.Equal(ProbeAnswer.Unanswered, bet.Answer);
        // One bet a round.
        Assert.Null(model.DueAt);

        Assert.Null(model.Read(Wire(TaiXiuClassicFrames.BetAccepted(TaiXiuClassicWire.Xiu, 1_000_000, 10_000_000, 51), json), Ms(36_052)));
        Assert.Equal((ProbeAnswer.Taken, 50.0, 14_948L), (bet.Answer, bet.AnswerMs!.Value, bet.AnsweredBeforeCloseMs!.Value));
        Assert.False(model.Finished);

        // The close: a quarter of the bet refunded by the balancing.
        var ended = model.Read(Wire(TaiXiuClassicFrames.SettlementForBettor(returned: 1_720_000, refund: 250_000, stake: 1_000_000, matched: 9_750_000), json), Ms(51_300));

        Assert.Same(bet, ended);
        Assert.Equal((ProbeEnd.Settled, 250_000L, 1_000_000L, 1_720_000L, 9_750_000L), (bet.End!.Value, bet.Refund!.Value, bet.Stake!.Value, bet.Returned!.Value, bet.MatchedTotal!.Value));
        Assert.Equal(0.75, bet.Matched!.Value);
        Assert.False(model.Betting);
        Assert.True(model.Finished);
        Assert.Equal(0, model.Strays);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_round_joined_with_less_betting_left_than_the_offset_is_not_bet_on_and_one_joined_in_time_is(bool json)
    {
        var model = new TaiXiuProbeModel([new PlannedBet(1, 1, Ms(15_000), 1_000)]);
        // Joined round 20 with 10 s of its betting left: too late for a bet 15 s before its close — then, or later in it.
        model.Read(Wire(Snapshot(20, TaiXiuPhase.Betting, remaining: 10_000, tai: 7_000, xiu: 3_000), json), Ms(0));
        Assert.Equal((true, 7_000L, 3_000L), (model.Betting, model.TaiStake, model.XiuStake));
        Assert.Equal<TimeSpan?>(Ms(10_000), model.ClosesAt);
        Assert.Null(model.DueAt);
        model.Read(Wire(TaiXiuClassicFrames.Totals(new(8_000, 2), new(4_000, 2)), json), Ms(4_000));
        Assert.Null(model.DueAt);

        // Round 21, joined by a snapshot with 20 s left: due 15 s before its close.
        model.Read(Wire(Snapshot(21, TaiXiuPhase.Betting, remaining: 20_000), json), Ms(30_000));
        Assert.Equal<TimeSpan?>(Ms(35_000), model.DueAt);
        Assert.Equal((0L, 0L), (model.TaiStake, model.XiuStake));
        Assert.Equal(2, model.RoundsOpened);
    }

    [Fact]
    public void A_1002_before_any_snapshot_told_the_betting_time_is_not_bet_on()
    {
        var model = new TaiXiuProbeModel([new PlannedBet(1, 1, Ms(5_000), 1_000)]);

        model.Read(Wire(TaiXiuClassicFrames.NewRound(5), json: false), Ms(0));

        Assert.True(model.Betting);
        Assert.Null(model.ClosesAt);
        Assert.Null(model.DueAt);
    }

    [Fact]
    public void Each_planned_bet_takes_a_round_of_its_own_and_waits_for_the_next_round_after_one_is_placed()
    {
        var model = new TaiXiuProbeModel([new PlannedBet(1, 1, Ms(15_000), 1_000), new PlannedBet(2, 1, Ms(5_000), 2_000)]);
        model.Read(Wire(Snapshot(30, TaiXiuPhase.Betting, remaining: 40_000), json: false), Ms(0));
        var first = model.Place(Ms(25_000), Wall, balance: 10_000);

        // The second planned bet is 5 s before a close too, but not this round's: the probe bets once a round.
        Assert.Null(model.DueAt);
        model.Read(Wire(TaiXiuClassicFrames.BetAccepted(TaiXiuClassicWire.Tai, 1_000, 1_000, 1), json: false), Ms(25_040));
        Assert.Same(first, model.Read(Wire(TaiXiuClassicFrames.SettlementForBettor(0, 0, 1_000, 1_000), json: false), Ms(40_200)));
        Assert.Null(model.DueAt);
        Assert.False(model.Finished);

        model.Read(Wire(TaiXiuClassicFrames.NewRound(31), json: false), Ms(55_000));
        Assert.Equal<TimeSpan?>(Ms(100_000), model.DueAt);
        var second = model.Place(Ms(100_000), Wall, balance: 10_000);
        Assert.Equal((31L, 2, 2_000L), (second.Sid, second.Point, second.Amount));
        Assert.Null(model.DueAt);
    }

    [Fact]
    public void A_bet_above_the_balance_the_lobby_was_told_is_never_sent_and_takes_its_round_all_the_same()
    {
        var model = new TaiXiuProbeModel([new PlannedBet(1, 1, Ms(15_000), 70_000_000), new PlannedBet(2, 1, Ms(15_000), 1_000_000)]);
        model.Read(Wire(Snapshot(40, TaiXiuPhase.Betting, remaining: 30_000), json: false), Ms(0));

        var skipped = model.Place(Ms(15_000), Wall, balance: 50_000_000);

        Assert.Equal((ProbeAnswer.Insufficient, 50_000_000L), (skipped.Answer, skipped.Balance));
        Assert.Null(model.DueAt);
        // Never sent: no answer and no round's end is ever its — a 1004 of the round is nobody's here.
        Assert.Null(model.Read(Wire(TaiXiuClassicFrames.SettlementForWatcher(9_000_000), json: false), Ms(30_300)));
        Assert.Null(skipped.End);
        Assert.Null(model.Read(Wire(TaiXiuClassicFrames.NewRound(41), json: false), Ms(45_000)));
        Assert.Null(skipped.End);

        Assert.Equal<TimeSpan?>(Ms(80_000), model.DueAt);
        // The whole balance is not more than the balance: sent.
        var placed = model.Place(Ms(80_000), Wall, balance: 1_000_000);
        Assert.Equal((ProbeAnswer.Unanswered, 41L), (placed.Answer, placed.Sid));
    }

    [Fact]
    public void A_refused_bet_keeps_the_servers_reason_and_words_and_its_round_ends_without_a_position()
    {
        var model = new TaiXiuProbeModel([new PlannedBet(1, 1, Ms(2_000), 1_000)]);
        model.Read(Wire(Snapshot(50, TaiXiuPhase.Betting, remaining: 30_000), json: true), Ms(0));
        var bet = model.Place(Ms(28_000), Wall, balance: 10_000);

        Assert.Null(model.Read(Wire(TaiXiuClassicFrames.Error(TaiXiuMessages.BettingClosed), json: true), Ms(28_040)));

        Assert.Equal((ProbeAnswer.Refused, "closed", TaiXiuMessages.BettingClosed), (bet.Answer, bet.Refusal, bet.Message));
        // The round's end is still to come: a refused bet may yet be in the round (busy: its fate unknown).
        Assert.False(model.Finished);
        Assert.Same(bet, model.Read(Wire(TaiXiuClassicFrames.SettlementForWatcher(3_000_000), json: true), Ms(30_400)));
        Assert.Equal((ProbeEnd.None, 3_000_000L), (bet.End!.Value, bet.MatchedTotal!.Value));
        Assert.Null(bet.Matched);
        Assert.True(model.Finished);
    }

    [Fact]
    public void The_notice_of_a_round_refunded_whole_voids_the_bet_of_that_round_only_and_answers_no_bet()
    {
        var model = new TaiXiuProbeModel([new PlannedBet(1, 1, Ms(5_000), 1_000)]);
        model.Read(Wire(Snapshot(60, TaiXiuPhase.Betting, remaining: 30_000), json: false), Ms(0));
        var bet = model.Place(Ms(25_000), Wall, balance: 10_000);

        // Another round's notice, between the bet and its answer: no answer, and not this bet's.
        Assert.Null(model.Read(Wire(TaiXiuClassicFrames.Error(TaiXiuMessages.Voided(59)), json: false), Ms(25_010)));
        Assert.Equal(ProbeAnswer.Unanswered, bet.Answer);
        Assert.Null(bet.End);
        model.Read(Wire(TaiXiuClassicFrames.BetAccepted(TaiXiuClassicWire.Tai, 1_000, 1_000, 1), json: false), Ms(25_050));
        Assert.Equal(ProbeAnswer.Taken, bet.Answer);

        Assert.Same(bet, model.Read(Wire(TaiXiuClassicFrames.Error(TaiXiuMessages.Voided(60)), json: false), Ms(29_000)));

        Assert.Equal(ProbeEnd.Voided, bet.End);
        Assert.Null(bet.Matched);
        Assert.True(model.Finished);
        Assert.Equal(0, model.Strays);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_bet_the_server_knew_of_only_late_is_answered_by_a_snapshot_and_settled_by_its_own_1004_before_it(bool json)
    {
        var model = new TaiXiuProbeModel([new PlannedBet(1, 1, Ms(2_000), 1_000)]);
        model.Read(Wire(Snapshot(70, TaiXiuPhase.Betting, remaining: 30_000), json), Ms(0));
        var bet = model.Place(Ms(28_000), Wall, balance: 10_000);

        // Its fate learned after the close (docs/HOP-DONG-TAI-XIU.md §3.4): the player's own 1004, then the snapshot of the
        // round closed, in place of the 1000.
        Assert.Null(model.Read(Wire(TaiXiuClassicFrames.SettlementForBettor(returned: 400, refund: 400, stake: 1_000, matched: 600), json), Ms(31_000)));
        Assert.Equal(ProbeEnd.Settled, bet.End);
        var ended = model.Read(Wire(Snapshot(70, TaiXiuPhase.Result, remaining: 14_000, tai: 600, xiu: 600, own: new TaiXiuOwnBet(TaiXiuClassicWire.Tai, 600)), json), Ms(31_000));

        Assert.Same(bet, ended);
        Assert.Equal((ProbeAnswer.Snapshot, 400L, 0.6), (bet.Answer, bet.Refund!.Value, bet.Matched!.Value));
        Assert.True(model.Finished);
    }

    [Fact]
    public void A_snapshot_of_the_round_closed_settles_a_bet_by_what_remained_of_it_when_no_1004_came()
    {
        var model = new TaiXiuProbeModel([new PlannedBet(1, 1, Ms(2_000), 1_000)]);
        model.Read(Wire(Snapshot(80, TaiXiuPhase.Betting, remaining: 30_000), json: false), Ms(0));
        var bet = model.Place(Ms(28_000), Wall, balance: 10_000);

        // The round settled before the server knew of the bet: the snapshot alone, b = stake − refund (§3.1).
        var ended = model.Read(Wire(Snapshot(80, TaiXiuPhase.Result, remaining: 5_000, tai: 9_700, xiu: 9_700, own: new TaiXiuOwnBet(TaiXiuClassicWire.Xiu, 700)), json: false), Ms(40_000));

        Assert.Same(bet, ended);
        Assert.Equal((ProbeAnswer.Snapshot, ProbeEnd.Settled, 300L, 0.7, 9_700L), (bet.Answer, bet.End!.Value, bet.Refund!.Value, bet.Matched!.Value, bet.MatchedTotal!.Value));
        Assert.Null(bet.Stake);
    }

    [Fact]
    public void A_newer_round_ends_a_bet_nothing_was_told_of_as_unanswered_and_unsettled()
    {
        var model = new TaiXiuProbeModel([new PlannedBet(1, 1, Ms(5_000), 1_000)]);
        model.Read(Wire(Snapshot(90, TaiXiuPhase.Betting, remaining: 30_000), json: false), Ms(0));
        var bet = model.Place(Ms(25_000), Wall, balance: 10_000);

        var ended = model.Read(Wire(TaiXiuClassicFrames.NewRound(91), json: false), Ms(45_000));

        Assert.Same(bet, ended);
        Assert.Equal((ProbeAnswer.Unanswered, ProbeEnd.Unsettled), (bet.Answer, bet.End!.Value));
        Assert.Null(bet.AnswerMs);
        Assert.True(model.Finished);
        // An answer that comes after is nobody's.
        model.Read(Wire(TaiXiuClassicFrames.BetAccepted(TaiXiuClassicWire.Tai, 1_000, 1_000, 1), json: false), Ms(45_100));
        Assert.Equal((ProbeAnswer.Unanswered, 1), (bet.Answer, model.Strays));
    }

    [Fact]
    public void The_room_shows_its_totals_while_it_takes_bets_from_zero_at_each_1002_and_keeps_them_once_it_closed()
    {
        var model = new TaiXiuProbeModel([]);
        model.Read(Wire(Snapshot(100, TaiXiuPhase.Betting, remaining: 30_000, tai: 1_000, xiu: 2_000), json: false), Ms(0));
        Assert.Equal((1_000L, 2_000L), (model.TaiStake, model.XiuStake));
        model.Read(Wire(TaiXiuClassicFrames.Totals(new(5_000, 3), new(4_000, 2)), json: false), Ms(1_000));
        Assert.Equal((5_000L, 4_000L), (model.TaiStake, model.XiuStake));

        // After the close a 1008 shows the sides unbalanced again (§3.2): betting is over, nothing is bet on them.
        model.Read(Wire(TaiXiuClassicFrames.SettlementForWatcher(4_000), json: false), Ms(30_200));
        model.Read(Wire(TaiXiuClassicFrames.Result(1, 2, 3), json: false), Ms(30_200));
        model.Read(Wire(TaiXiuClassicFrames.Totals(new(9_000, 3), new(1_000, 2)), json: false), Ms(30_500));
        Assert.Equal((false, 5_000L, 4_000L), (model.Betting, model.TaiStake, model.XiuStake));

        model.Read(Wire(TaiXiuClassicFrames.NewRound(101), json: false), Ms(45_000));
        Assert.Equal((true, 0L, 0L), (model.Betting, model.TaiStake, model.XiuStake));
    }

    [Fact]
    public void An_answer_no_bet_awaits_is_a_stray_and_frames_of_other_shapes_are_passed_over()
    {
        var model = new TaiXiuProbeModel([new PlannedBet(1, 1, Ms(5_000), 1_000)]);

        model.Read(Wire(TaiXiuClassicFrames.BetAccepted(TaiXiuClassicWire.Tai, 1_000, 1_000, 1), json: false), Ms(0));
        model.Read(Wire(TaiXiuClassicFrames.Error(TaiXiuMessages.Busy), json: false), Ms(0));
        model.Read(Wire(TaiXiuClassicFrames.Chat("player01", "tai"), json: false), Ms(0));
        model.Read([6, 1], Ms(0));
        model.Read([5, new JsonObject { ["sid"] = 3 }], Ms(0));

        Assert.Equal((2, 0L, 0), (model.Strays, model.Sid, model.Bets.Count));
    }

    private static TimeSpan Ms(long milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    /// <summary>The frame as a socket speaking <paramref name="json"/> hands it over: the server's encoding, decoded.</summary>
    private static JsonArray Wire(JsonArray frame, bool json) =>
        (JsonArray)(json ? WireCodec.DecodeJson(WireCodec.EncodeJson(frame)) : WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame)))!;

    /// <summary>A 1005 of <paramref name="sid"/> with a betting time of 50 s.</summary>
    private static JsonArray Snapshot(long sid, TaiXiuPhase phase, long remaining, long tai = 0, long xiu = 0, TaiXiuOwnBet? own = null) =>
        TaiXiuClassicFrames.Snapshot(new TaiXiuSnapshot(sid, phase, remaining, BettingMilliseconds: 50_000, PayingMilliseconds: 15_000, [], new(tai, 1), new(xiu, 1), own, []));

    private static ProbeBet Bet(int point, ProbeAnswer answer, ProbeEnd? end, double? matched) => new()
    {
        Point = point,
        Pass = 1,
        OffsetMs = 0,
        Amount = 1_000,
        Sid = 1,
        Side = ProbeSide.Tai,
        TaiTotal = 0,
        XiuTotal = 0,
        Balance = 10_000,
        PlacedAt = Wall,
        BeforeCloseMs = 0,
        Answer = answer,
        End = end,
        Matched = matched,
    };
}
