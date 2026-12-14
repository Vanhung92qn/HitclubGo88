using System.Text.Json.Nodes;
using Games.SamLoc;
using Games.SamLoc.FoursOnly;
using Platform.GameHost.Games.SamLoc;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol;
using Platform.Protocol.SamLoc;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.SamLoc.TestCards;
using static Platform.GameHost.Tests.SamLoc.TestTables;

namespace Platform.GameHost.Tests.SamLoc;

/// <summary>
/// Sâm Lốc behind seam 2 (docs/THIET-KE-SAM-LOC.md §4–§6), through the two interfaces alone: what the game states of its
/// tables, and a round as a value — what it tells for each thing the rules say happened, what it answers to anything a
/// player sends, the two clocks of the asking and the turn's, a seat's snapshot, and its end. The same game at a real
/// table is <see cref="SamLocTableRunTests"/>.
/// </summary>
public sealed partial class SamLocGameTests
{
    private static readonly SamLocGame Game = new(SamLocVariants.FoursOnlyGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin);

    // Two seats, nothing in either hand that wins at the deal: seat 0 leads its 2♠, seat 1 chops it with four sevens and
    // goes out on single cards that seat 0 cannot beat when seat 1 is down to one.
    private static readonly Deal ChopDeal = DealOf(
        firstSeat: 0,
        "2s 3c 5d 8h 10s Qc 4h 6s 9d Jh",
        "7s 7c 7d 7h 3s 5s 8s 10c Kd Ah");

    // What a frame says: its payload, as the JSON codec writes it.
    private static string Body(JsonArray frame) => FrameAssert.Json(frame[1]!);

    private static string Told(Narration narration) => narration switch
    {
        Narration.Public told => Body(told.Frame.ToWire()),
        Narration.Private told => Body(told.Frame.ToWire()),
        _ => throw new Xunit.Sdk.XunitException("Sâm tells a frame to everybody or to one seat."),
    };

    private static Run Begun(Deal deal, long stake = 1_000, object? memory = null) =>
        new(Assert.IsType<RoundStep.Moved>(Game.Deal(Request(deal, stake, memory), new DealingSource(deal)).Begin()));

    // ---- What the game states.

    [Fact]
    public void The_game_states_its_tables_as_the_owner_decided()
    {
        Assert.Equal(2, Game.GameId);
        var rules = Game.Rules;
        Assert.Equal<IEnumerable<int>>([2, 5], rules.TableSizes);
        Assert.Equal<IEnumerable<long>>(
            [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000],
            rules.Stakes);
        Assert.Equal(2, rules.MinimumPlayers);
        Assert.IsType<StartPolicy.OwnerStarts>(rules.Start);
        Assert.Equal(1, rules.RulesVersion);
        Assert.Equal(200, rules.RakeBasisPoints);
        Assert.Equal(TimeSpan.FromSeconds(5), rules.ResultDisplay);

        // The client draws its fifteen tiles itself and adds the players of a row to them (TableListView.ts:414-441), as
        // at Tiến Lên's tables: a row for a pool somebody sits in.
        Assert.Equal(TableListing.PoolsWithPlayers, rules.Listing);

        // Its own three commands; the frame keeps ready, chat and report, and treats every command of a game as a move.
        Assert.Equal([704L, 705L, 706L], Game.RoomCommands.Order());
        var commands = TableCommands.For(Game);
        Assert.Equal(2, commands.GameId);
        Assert.Equal([5L, 102L, 106L, 704L, 705L, 706L], commands.Commands.Keys.Order());
        Assert.All(commands.Commands.Values.Where(command => command.Command is not (102 or 106)), command => Assert.Equal(QueueClass.Ordered, command.Queue));
        Assert.All(Game.RoomCommands, command => Assert.Same(TableCommands.MoveBudget, commands.Commands[command].Budget));
    }

    [Fact]
    public void A_seat_is_held_for_the_most_it_can_lose_45_60_75_or_90_stakes_by_the_seats_dealt_in()
    {
        var cards = new Dictionary<int, long> { [2] = 45, [3] = 60, [4] = 75, [5] = 90 };
        foreach (var stake in Game.Rules.Stakes)
        {
            foreach (var (dealt, inCards) in cards)
            {
                var hold = Game.HoldFor(stake, dealt);
                Assert.Equal(inCards * stake, hold);
                Assert.True(hold >= stake && hold <= (1L << 53) - 1);
            }

            Assert.Throws<ArgumentOutOfRangeException>(() => Game.HoldFor(stake, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => Game.HoldFor(stake, 6));
        }
    }

    [Fact]
    public void The_table_snapshot_for_everybody_carries_tfbs_and_no_card()
    {
        var table = new TableSnapshot(1_000, TablePhase.Waiting, 5, 5_000, [new TableSeat(1001, 0, "one", 90_000, true, "a1", false)]);
        var plain = FrameAssert.Json(TableFrames.Snapshot(table));
        Assert.Equal(plain[..^2] + ""","tfbs":10000}]""", FrameAssert.Json(Game.Snapshot(table)));
        var playing = table with { Phase = TablePhase.Playing };
        Assert.Equal(FrameAssert.Json(TableFrames.Snapshot(playing))[..^2] + ""","tfbs":10000}]""", FrameAssert.Json(Game.Snapshot(playing)));
    }

    // ---- The deal, and the asking.

    [Fact]
    public void The_deal_tells_each_seat_its_own_ten_cards_and_who_was_dealt_in_and_asks_for_the_deal_animation_first()
    {
        var deal = DealWith(firstSeat: 2, "3s 4s", "5s 6s", "7s 8s");
        var begun = Begun(deal).Last;

        Assert.Equal(3, begun.Tell.Length);
        foreach (var hand in deal.Hands)
        {
            var told = Assert.IsType<Narration.Private>(begun.Tell[hand.Seat]);
            Assert.Equal(hand.Seat, told.Frame.Seat);
            Assert.Equal($$"""{"cmd":700,"cs":{{Wire(hand.Hand)}},"lpi":["1001","1002","1003"]}""", Body(told.Frame.ToWire()));
        }

        var clock = Assert.IsType<ClockRequest.For>(begun.Clock);
        Assert.Equal((null, TimeSpan.FromMilliseconds(2_500)), (clock.Seat, clock.After));
        Assert.Null(begun.MachineMoveFor);
        Assert.Null(begun.Finished);
    }

    [Fact]
    public void Answers_while_the_deal_animation_runs_are_taken_and_the_clock_runs_on_and_its_end_opens_the_play()
    {
        var run = Begun(DealWith(firstSeat: 2, "3s", "4s", "5s"));
        var animation = run.Clock!;

        // "Không Sâm" is told to everybody at once; "Báo Sâm" is told by nothing until the play opens.
        var declined = run.Does(0, Answer(declare: false));
        Assert.Equal(["""{"cmd":702,"uid":"1001"}"""], declined.Tell.Select(Told));
        Assert.IsType<ClockRequest.Keep>(declined.Clock);
        var declared = run.Does(1, Answer(declare: true));
        Assert.Empty(declared.Tell);
        Assert.IsType<ClockRequest.Keep>(declared.Clock);

        // The approved words (docs/HOP-DONG-SAM-LOC.md §9 d, f, g, b).
        Assert.Equal("Đã có người báo Sâm.", run.Refused(2, Answer(declare: true)));
        Assert.Equal("Bạn đã chọn rồi.", run.Refused(0, Answer(declare: true)));
        Assert.Equal("Bạn đã chọn rồi.", run.Refused(1, Answer(declare: false)));
        Assert.Equal("Đang chờ báo Sâm, chưa đánh được.", run.Refused(1, Play("4s")));
        Assert.Equal("Đang chờ báo Sâm, chưa đánh được.", run.Refused(2, Pass()));
        foreach (var odd in new JsonNode?[] { null, 1, "true", new JsonArray(true), new JsonObject() })
        {
            Assert.Equal("Bài đánh không hợp lệ!", run.Refused(2, new JsonObject { ["cmd"] = SamLocWire.Declare, ["ib"] = odd }));
        }

        Assert.Equal("Bài đánh không hợp lệ!", run.Refused(2, new JsonObject { ["cmd"] = SamLocWire.Declare }));

        // The animation's end: the declarer leads, and its row says so.
        var opened = run.Elapses();
        Assert.Same(animation, run.Previous);
        Assert.Equal(["""{"cmd":703,"tP":{"uid":"1002","ib":true}}"""], opened.Tell.Select(Told));
        var turn = Assert.IsType<ClockRequest.For>(opened.Clock);
        Assert.Equal((1, TimeSpan.FromSeconds(21)), (turn.Seat, turn.After));
        Assert.NotEqual(animation.Token, turn.Token);
        Assert.Null(opened.MachineMoveFor);

        Assert.Equal("Đã hết thời gian báo Sâm.", run.Refused(2, Answer(declare: false)));
        Assert.Equal("Chưa tới lượt của bạn.", run.Refused(0, Play("3s")));
    }

    [Fact]
    public void When_every_seat_declined_during_the_animation_its_end_opens_the_play_for_the_deals_first_seat()
    {
        var run = Begun(DealWith(firstSeat: 1, "3s", "4s"));
        run.Does(1, Answer(declare: false));
        run.Does(0, Answer(declare: false));
        var opened = run.Elapses();
        Assert.Equal(["""{"cmd":703,"tP":{"uid":"1002"}}"""], opened.Tell.Select(Told));
        Assert.Equal(1, Assert.IsType<ClockRequest.For>(opened.Clock).Seat);
    }

    [Fact]
    public void Seats_yet_to_answer_get_the_rest_of_the_bar_and_the_answer_that_settles_the_asking_opens_the_play_at_once()
    {
        var run = Begun(DealWith(firstSeat: 0, "3s", "4s", "5s"));
        var animation = run.Clock!;
        run.Does(0, Answer(declare: false));

        // The animation ends with two seats to answer: nothing is told, the rest of the bar begins.
        var rest = run.Elapses();
        Assert.Empty(rest.Tell);
        var clock = Assert.IsType<ClockRequest.For>(rest.Clock);
        Assert.Equal((null, TimeSpan.FromMilliseconds(9_800)), (clock.Seat, clock.After));
        Assert.IsType<RoundStep.Unchanged>(run.Round.Elapsed(animation.Token));

        // One more "Không Sâm": still a seat to answer. The last one opens the play in the same step.
        Assert.IsType<ClockRequest.Keep>(run.Does(2, Answer(declare: false)).Clock);
        var opened = run.Does(1, Answer(declare: false));
        Assert.Equal(["""{"cmd":702,"uid":"1002"}""", """{"cmd":703,"tP":{"uid":"1001"}}"""], opened.Tell.Select(Told));
        Assert.Equal((0, TimeSpan.FromSeconds(21)), (Assert.IsType<ClockRequest.For>(opened.Clock).Seat, Assert.IsType<ClockRequest.For>(opened.Clock).After));
        Assert.IsType<RoundStep.Unchanged>(run.Round.Elapsed(clock.Token));
    }

    [Fact]
    public void A_declaration_in_the_rest_of_the_bar_opens_the_play_for_the_declarer_and_silence_to_its_end_declares_nothing()
    {
        var declared = Begun(DealWith(firstSeat: 0, "3s", "4s", "5s"));
        declared.Elapses();
        var opened = declared.Does(2, Answer(declare: true));
        Assert.Equal(["""{"cmd":703,"tP":{"uid":"1003","ib":true}}"""], opened.Tell.Select(Told));

        var silent = Begun(DealWith(firstSeat: 1, "3s", "4s", "5s"));
        silent.Elapses();
        var ended = silent.Elapses();
        Assert.Equal(["""{"cmd":703,"tP":{"uid":"1002"}}"""], ended.Tell.Select(Told));
        Assert.Null(ended.MachineMoveFor);
        Assert.Equal(1, Assert.IsType<ClockRequest.For>(ended.Clock).Seat);
    }

    // ---- The play, the machine, and the end.

    [Fact]
    public void A_played_round_tells_each_play_and_pass_puts_a_chops_price_on_its_703_and_pays_what_the_rules_settle()
    {
        var run = Begun(ChopDeal);
        run.Does(0, Answer(declare: false));
        run.Does(1, Answer(declare: false));
        run.Elapses();

        Assert.Equal($$$"""{"cmd":703,"fP":{"uid":"1001","pS":1,"dCs":{{{Wire("2s")}}}},"tP":{"uid":"1002"}}""", Told(Assert.Single(run.Does(0, Play("2s")).Tell)));
        Assert.Equal(
            $$$"""{"cmd":703,"fP":{"uid":"1002","pS":1,"dCs":{{{Wire("7s 7c 7d 7h")}}},"mX":10000},"tP":{"uid":"1001"}}""",
            Told(Assert.Single(run.Does(1, Play("7h 7d 7c 7s")).Tell)));
        Assert.Equal("Bạn đang được đánh trước, hãy ra bài.", Begun(ChopDeal).Then(r => r.Does(0, Answer(declare: false))).Then(r => r.Does(1, Answer(declare: false))).Then(r => r.Elapses()).Refused(0, Pass()));
        Assert.Equal("""{"cmd":703,"fP":{"uid":"1001","pS":2},"tP":{"uid":"1002"}}""", Told(Assert.Single(run.Does(0, Pass()).Tell)));
        foreach (var card in new[] { "3s", "5s", "8s", "10c", "Kd" })
        {
            run.Does(1, Play(card));
            run.Does(0, Pass());
        }

        var finished = run.Does(1, Play("Ah"));
        Assert.Empty(finished.Tell);
        Assert.IsType<ClockRequest.None>(finished.Clock);
        var end = Assert.IsType<RoundEnd>(finished.Finished);

        // Seat 0 owes its nine cards and the chopped two; seat 1 collects the nine less 2% and the chop on top.
        Assert.Equal("0:-19000:0,1:18820:180", string.Join(',', end.Seats.Select(seat => $"{seat.Seat}:{seat.Net}:{seat.RakePaid}")));
        Assert.Equal((9_000, 180), (end.Collected, end.Rake));
        Assert.Equal(TimeSpan.FromMilliseconds(6_500), end.ResultPhase);

        // The record plays the round again to the same end.
        var replayed = SamLocRoundTranscript.Decode(end.Record.Format, end.Record.Bytes.Span).Replay(FoursOnlyRules.Rules);
        Assert.Equal((RoundEnding.WentOut, 1), (replayed.Outcome!.Ending, replayed.Outcome.FinisherSeat));

        Assert.Equal(
            $$"""{"cmd":701,"fP":{"uid":"1002","dCs":{{Wire("Ah")}},"m":518820,"mX":18820,"lt":0},"ps":[{"uid":"1001","m":481000,"mX":-19000,"cs":{{Wire("3c 5d 8h 10s Qc 4h 6s 9d Jh")}},"lt":0}]}""",
            Body(end.Result.Tell(Paid(end)).ToWire()));
    }

    [Fact]
    public void A_declaration_beaten_ends_the_round_on_that_play_and_the_701_shows_the_blockers_cards_and_both_marks()
    {
        var run = Begun(DealWith(firstSeat: 2, "3s 9c", "5c", "4d"));
        run.Does(0, Answer(declare: true));
        run.Elapses();
        run.Does(0, Play("3s"));
        var blocked = run.Does(1, Play("5c"));
        var end = Assert.IsType<RoundEnd>(blocked.Finished);

        // The declarer pays the blocker twenty for each other seat; the blocker pays 2% of it.
        Assert.Equal("0:-40000:0,1:39200:800,2:0:0", string.Join(',', end.Seats.Select(seat => $"{seat.Seat}:{seat.Net}:{seat.RakePaid}")));
        Assert.Equal((40_000, 800), (end.Collected, end.Rake));

        var result = JsonNode.Parse(Body(end.Result.Tell(Paid(end)).ToWire()))!;
        Assert.Equal("1002", (string)result["fP"]!["uid"]!);
        Assert.Equal(9, result["fP"]!["cs"]!.AsArray().Count);
        Assert.Equal(6, (int)result["fP"]!["lt"]!);
        Assert.Equal([("1001", 1, 9), ("1003", 0, 10)], result["ps"]!.AsArray().Select(row => ((string)row!["uid"]!, (int)row["lt"]!, row["cs"]!.AsArray().Count)));
    }

    [Fact]
    public void A_win_at_the_deal_ends_the_round_at_once_and_its_701_shows_every_hand_and_the_banner()
    {
        var deal = DealOf(
            firstSeat: 0,
            "3s 5c 7d 9h Jc Kd 4h 6s 8c 10d",
            "2s 2c 2d 2h 3c 5d 7h 9s Js Kh",
            "4c 6d 8h 10s Qc Ac 4d 6h 8s 10h");
        var begun = Begun(deal).Last;
        Assert.Empty(begun.Tell);
        Assert.IsType<ClockRequest.None>(begun.Clock);
        var end = Assert.IsType<RoundEnd>(begun.Finished);
        Assert.Equal("0:-20000:0,1:39200:800,2:-20000:0", string.Join(',', end.Seats.Select(seat => $"{seat.Seat}:{seat.Net}:{seat.RakePaid}")));
        Assert.Equal(TimeSpan.FromMilliseconds(11_000), end.ResultPhase);
        Assert.Equal(
            $$"""{"cmd":701,"ps":[{"uid":"1001","m":480000,"mX":-20000,"cs":{{Wire(deal.Hands[0].Hand)}}},{"uid":"1002","m":539200,"mX":39200,"cs":{{Wire(deal.Hands[1].Hand)}},"wcr":2},{"uid":"1003","m":480000,"mX":-20000,"cs":{{Wire(deal.Hands[2].Hand)}}}]}""",
            Body(end.Result.Tell(Paid(end)).ToWire()));
    }

    [Fact]
    public void When_a_turn_runs_out_the_machine_plays_for_the_seat_and_the_record_marks_it()
    {
        var run = Begun(DealWith(firstSeat: 0, "3s 9c", "4d", "5h"));
        run.Elapses();
        run.Elapses();
        var moved = run.Elapses();
        Assert.Equal(0, moved.MachineMoveFor);
        Assert.Equal($$$"""{"cmd":703,"fP":{"uid":"1001","pS":1,"dCs":{{{Wire("3s")}}}},"tP":{"uid":"1002"}}""", Told(Assert.Single(moved.Tell)));
        var passed = run.Elapses();
        Assert.Equal(1, passed.MachineMoveFor);
        Assert.Equal("""{"cmd":703,"fP":{"uid":"1002","pS":2},"tP":{"uid":"1003"}}""", Told(Assert.Single(passed.Tell)));
    }

    [Fact]
    public void Whatever_a_seat_sends_it_is_a_refusal_or_a_move_never_an_exception()
    {
        var round = Game.Deal(Request(ChopDeal), new DealingSource(ChopDeal));
        Assert.Equal("Bài đánh không hợp lệ!", Assert.IsType<RoundStep.Refused>(round.Handle(0, SamLocWire.Declare, Answer(declare: false))).Words);

        var run = new Run(Assert.IsType<RoundStep.Moved>(round.Begin()));
        run.Does(0, Answer(declare: false));
        run.Does(1, Answer(declare: false));
        run.Elapses();
        JsonObject[] odd =
        [
            [],
            new() { ["cs"] = "2s" },
            new() { ["cs"] = new JsonArray() },
            new() { ["cs"] = new JsonArray(52) },
            new() { ["cs"] = new JsonArray(-1) },
            new() { ["cs"] = new JsonArray(1.5) },
            new() { ["cs"] = new JsonArray([.. Enumerable.Range(0, 11).Select(code => (JsonNode?)code)]) },
            new() { ["cs"] = new JsonArray(Codes("3s")[0]) },
            new() { ["cs"] = new JsonArray(Codes("2s")[0], Codes("2s")[0]) },
        ];
        foreach (var body in odd)
        {
            Assert.Equal("Bài đánh không hợp lệ!", Assert.IsType<RoundStep.Refused>(run.Round.Handle(0, SamLocWire.Play, body)).Words);
        }

        foreach (var command in new long[] { 0, 1, 5, 700, 701, 703, 707, 253, long.MaxValue })
        {
            Assert.Equal("Bài đánh không hợp lệ!", Assert.IsType<RoundStep.Refused>(run.Round.Handle(0, command, [])).Words);
        }

        Assert.Equal("Chưa tới lượt của bạn.", run.Refused(1, Play("7s")));
        Assert.Equal("Bài đánh không hợp lệ!", run.Refused(4, Play("7s")));
        Assert.False(run.Round.MayLeave(0));
        Assert.False(run.Round.MayLeave(1));
        Assert.True(run.Round.MayLeave(2));
    }

    /// <summary>
    /// What a client sends — 704, 705, 706 — read from its JSON text by the JSON codec and from its MessagePack bytes by
    /// the MessagePack codec, as the gateway decodes either: the round takes and refuses the same (CLAUDE.md §4).
    /// </summary>
    [Fact]
    public void A_seats_commands_are_read_the_same_from_either_codec()
    {
        Func<string, JsonObject>[] codecs =
        [
            text => (JsonObject)WireCodec.DecodeJson(System.Text.Encoding.UTF8.GetBytes(text))!,
            text => (JsonObject)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(JsonNode.Parse(text)!))!,
        ];
        foreach (var decode in codecs)
        {
            var run = Begun(ChopDeal);
            Assert.Equal(["""{"cmd":702,"uid":"1001"}"""], run.Does(0, decode("""{"cmd":704,"ib":false}""")).Tell.Select(Told));
            Assert.Equal("Bài đánh không hợp lệ!", run.Refused(1, decode("""{"cmd":704,"ib":1}""")));
            Assert.Empty(run.Does(1, decode("""{"cmd":704,"ib":true}""")).Tell);
            Assert.Equal(["""{"cmd":703,"tP":{"uid":"1002","ib":true}}"""], run.Elapses().Tell.Select(Told));
            Assert.Equal(
                [$$$"""{"cmd":703,"fP":{"uid":"1002","pS":1,"dCs":{{{Wire("3s")}}}},"tP":{"uid":"1001"}}"""],
                run.Does(1, decode($$"""{"cmd":705,"cs":[{{Codes("3s")[0]}}]}""")).Tell.Select(Told));
            Assert.Equal(["""{"cmd":703,"fP":{"uid":"1001","pS":2},"tP":{"uid":"1002"}}"""], run.Does(0, decode("""{"cmd":706}""")).Tell.Select(Told));
            Assert.Equal("Bài đánh không hợp lệ!", run.Refused(1, decode("""{"cmd":705,"cs":["3s"]}""")));
        }
    }

    [Fact]
    public void A_round_takes_from_the_seat_to_act_exactly_the_plays_the_rules_take_whatever_cards_it_sends()
    {
        var random = new Random(20261026);
        var judged = 0;
        for (var trial = 0; trial < 120; trial++)
        {
            var deal = TestCards.RandomDeal(random, [.. Enumerable.Range(0, 2 + random.Next(4))]);
            if (InstantWins.Winner(deal) is not null)
            {
                continue;
            }

            var run = Begun(deal);
            run.Elapses();
            run.Elapses();
            var state = Round.OpenPlay(Round.Start(deal, FoursOnlyRules.Rules).State).State;

            // A few moves into the round, so that the table has a play to beat.
            for (var moves = random.Next(6); moves > 0 && state.TurnSeat is { } toAct; moves--)
            {
                var move = Round.TimeoutMove(state);
                state = Round.Apply(state, toAct, move).State;
                run.Elapses();
            }

            if (state.TurnSeat is not { } seat)
            {
                continue;
            }

            var hand = state.HandOf(seat).ToArray();
            for (var mask = 1; mask < 1 << hand.Length; mask++)
            {
                var cards = CardSet.Of([.. hand.Where((_, bit) => (mask & (1 << bit)) != 0)]);
                var step = run.Round.Handle(seat, SamLocWire.Play, Play(Codes(cards)));
                Assert.Equal(Round.Check(state, seat, Move.Play(cards)) is null, step is RoundStep.Moved);
                judged++;
            }
        }

        Assert.True(judged > 20_000, $"{judged} plays judged");
    }

    // ---- A seat that comes back.

    [Fact]
    public void A_seat_that_comes_back_while_the_seats_are_asked_sees_its_own_cards_the_declines_and_what_is_left_of_the_bar()
    {
        var deal = DealWith(firstSeat: 0, "3s", "4s", "5s");
        var run = Begun(deal);
        run.Does(2, Answer(declare: false));
        var table = Table(1_000, TablePhase.Playing, seats: 5, players: [0, 1, 2, 3]);

        // 2 s into the animation: 0.5 s of it and the 9.8 s after it are left — a full bar (ten steps and the last, 8.8 s)
        // ends more than a margin before the asking does.
        var view = Body(run.Round.ViewOf(1, table, TimeSpan.FromMilliseconds(500)).ToWire());
        var payload = JsonNode.Parse(view)!;
        Assert.Equal((3, 10_000, 10_000, 1), ((int)payload["gS"]!, (int)payload["rmT"]!, (int)payload["tfbs"]!, (int)payload["re"]!));
        Assert.Equal("[]", payload["ldc"]!.ToJsonString());
        var rows = payload["ps"]!.AsArray().Select(row => row!.AsObject()).ToList();
        Assert.Equal([1, 1, 1, 0], rows.Select(row => (int)row["pS"]!));
        Assert.Equal([10, 10, 10, 0], rows.Select(row => (int)row["rmC"]!));
        Assert.Equal([false, false, true, false], rows.Select(row => row.ContainsKey("icbs")));
        Assert.Equal([false, true, false, false], rows.Select(row => row.ContainsKey("cs")));
        Assert.Equal(Wire(deal.Hands[1].Hand), rows[1]["cs"]!.ToJsonString());
        Assert.DoesNotContain(rows, row => row.ContainsKey("ib"));

        // In the rest of the bar, 8 s before the asking ends: seven steps and the last end 6.4 s from now, a margin and more
        // before it.
        var rest = Begun(deal);
        rest.Elapses();
        Assert.Equal(7_000, (int)JsonNode.Parse(Body(rest.Round.ViewOf(1, table, TimeSpan.FromSeconds(8)).ToWire()))!["rmT"]!);

        // A declaration during the animation is shown nowhere until the play opens — not by a row, and not by the bar: the
        // declarer knows the asking is over (what is left of the bar is what is left of the animation), the others' bars
        // run on as if it were not (review finding 1).
        run.Does(0, Answer(declare: true));
        var declarer = JsonNode.Parse(Body(run.Round.ViewOf(0, table, TimeSpan.FromMilliseconds(2_400)).ToWire()))!;
        Assert.Equal(0, (int)declarer["rmT"]!);
        foreach (var other in new[] { 1, 2 })
        {
            var shown = JsonNode.Parse(Body(run.Round.ViewOf(other, table, TimeSpan.FromMilliseconds(2_400)).ToWire()))!;
            Assert.Equal(10_000, (int)shown["rmT"]!);
            Assert.DoesNotContain(shown["ps"]!.AsArray(), row => row!.AsObject().ContainsKey("ib"));
        }

        // Every seat said "Không Sâm" — each told by a 702: everybody knows the asking ends with the animation.
        var declined = Begun(deal);
        foreach (var seat in new[] { 0, 1, 2 })
        {
            declined.Does(seat, Answer(declare: false));
        }

        Assert.Equal(0, (int)JsonNode.Parse(Body(declined.Round.ViewOf(1, table, TimeSpan.FromMilliseconds(2_400)).ToWire()))!["rmT"]!);
    }

    [Fact]
    public void A_seat_that_comes_back_to_the_play_sees_its_own_cards_the_play_to_beat_who_passed_who_declared_and_the_turns_bar()
    {
        var deal = DealWith(firstSeat: 2, "3s 9c", "5c 6c", "4d Ks");
        var run = Begun(deal);
        run.Does(1, Answer(declare: false));
        run.Does(2, Answer(declare: false));
        run.Does(0, Answer(declare: false));
        run.Elapses();
        run.Does(2, Play("4d"));
        run.Does(0, Play("9c"));
        run.Does(1, Pass());
        var table = Table(1_000, TablePhase.Playing, seats: 5, players: [0, 1, 2]);

        var payload = JsonNode.Parse(Body(run.Round.ViewOf(0, table, TimeSpan.FromSeconds(30)).ToWire()))!;
        Assert.Equal((4, 20_000), ((int)payload["gS"]!, (int)payload["rmT"]!));
        Assert.Equal(Wire("9c"), payload["ldc"]!.ToJsonString());
        var rows = payload["ps"]!.AsArray().Select(row => row!.AsObject()).ToList();
        Assert.Equal([1, 2, 3], rows.Select(row => (int)row["pS"]!));
        Assert.Equal([9, 10, 9], rows.Select(row => (int)row["rmC"]!));
        Assert.Equal(Wire(deal.Hands[0].Hand.Except(Cards("9c"))), rows[0]["cs"]!.ToJsonString());
        Assert.DoesNotContain(rows, row => row.ContainsKey("icbs") || row.ContainsKey("ib"));
        Assert.Equal(4_500, (int)JsonNode.Parse(Body(run.Round.ViewOf(1, table, TimeSpan.FromMilliseconds(5_500)).ToWire()))!["rmT"]!);

        var declared = Begun(deal);
        declared.Does(1, Answer(declare: true));
        declared.Elapses();
        var shown = JsonNode.Parse(Body(declared.Round.ViewOf(2, table, TimeSpan.FromSeconds(21)).ToWire()))!;
        Assert.Equal([false, true, false], shown["ps"]!.AsArray().Select(row => row!.AsObject().ContainsKey("ib")));
    }

    // ---- Who leads the next round.

    [Fact]
    public void The_winner_of_a_round_leads_the_next_when_it_is_dealt_in_again_in_its_seat_and_the_deal_draws_one_otherwise()
    {
        var first = Request(ChopDeal);
        Assert.Equal("""{"previousWinner":null}""", Game.ParametersOf(first));

        var run = Begun(ChopDeal);
        run.Elapses();
        run.Elapses();
        run.Does(0, Play("2s"));
        run.Does(1, Play("7s 7c 7d 7h"));
        run.Does(0, Pass());
        foreach (var card in new[] { "3s", "5s", "8s", "10c", "Kd" })
        {
            run.Does(1, Play(card));
            run.Does(0, Pass());
        }

        var memory = Assert.IsType<RoundEnd>(run.Does(1, Play("Ah")).Finished).Memory;

        // Seat 1 won: dealt in again, it leads, whichever seat the deal drew.
        var next = DealWith(firstSeat: 0, "3s", "4s", "5s");
        Assert.Equal("""{"previousWinner":1}""", Game.ParametersOf(Request(next, memory: memory)));
        var again = Begun(next, memory: memory);
        again.Elapses();
        Assert.Equal("""{"cmd":703,"tP":{"uid":"1002"}}""", Told(Assert.Single(again.Elapses().Tell)));

        // Another player in that seat, or the seat not dealt in: the deal's own draw.
        var otherPlayer = new DealRequest([new DealtSeat(0, 1001), new DealtSeat(1, 2002)], 1_000, memory);
        Assert.Equal("""{"previousWinner":null}""", Game.ParametersOf(otherPlayer));
        Assert.Equal("""{"previousWinner":null}""", Game.ParametersOf(Request(1_000, memory, 0, 2)));
    }

    [Fact]
    public void Nobody_leads_by_right_after_a_round_that_went_out_on_a_two()
    {
        var run = Begun(DealWith(firstSeat: 0, "2s", "3c 4c"));
        run.Elapses();
        run.Elapses();
        foreach (var card in DealWith(firstSeat: 0, "2s", "3c 4c").Hands[0].Hand.Except(Cards("2s")))
        {
            run.Does(0, Play(Codes(CardSet.Of(card))));
            if (run.Last.Finished is null)
            {
                run.Does(1, Pass());
            }
        }

        var end = Assert.IsType<RoundEnd>(run.Does(0, Play("2s")).Finished);
        Assert.Equal("""{"previousWinner":null}""", Game.ParametersOf(Request(1_000, end.Memory, 0, 1)));
    }

    private static TableSnapshot Table(long stake, TablePhase phase, int seats, int[] players) =>
        new(stake, phase, seats, 5_000, [.. players.Select(seat => new TableSeat(PlayerAt(seat), seat, "player" + seat, 100_000, seat == 0, "a" + seat, false))]);

    /// <summary>A round played step by step as the frame plays it: the round after each step, and the clock that runs.</summary>
    private sealed class Run
    {
        private readonly List<RoundStep.Moved> _steps = [];

        public Run(RoundStep.Moved begun)
        {
            Round = begun.Next;
            Take(begun);
        }

        public ITableRound Round { get; private set; }

        /// <summary>The clock that runs now; null once the round is over.</summary>
        public ClockRequest.For? Clock { get; private set; }

        /// <summary>The clock that ran before the last one was asked for.</summary>
        public ClockRequest.For? Previous { get; private set; }

        public RoundStep.Moved Last => _steps[^1];

        public RoundStep.Moved Does(int seat, JsonObject body) => Assert.IsType<RoundStep.Moved>(Say(seat, body));

        public string Refused(int seat, JsonObject body) => Assert.IsType<RoundStep.Refused>(Say(seat, body)).Words;

        public RoundStep.Moved Elapses()
        {
            var step = Assert.IsType<RoundStep.Moved>(Round.Elapsed((Clock ?? throw new Xunit.Sdk.XunitException("No clock runs.")).Token));
            Take(step);
            return step;
        }

        public Run Then(Action<Run> step)
        {
            step(this);
            return this;
        }

        private RoundStep Say(int seat, JsonObject body)
        {
            var step = Round.Handle(seat, (long)body["cmd"]!, body);
            if (step is RoundStep.Moved moved)
            {
                Take(moved);
            }

            return step;
        }

        private void Take(RoundStep.Moved step)
        {
            Round = step.Next;
            switch (step.Clock)
            {
                case ClockRequest.For clock:
                    Previous = Clock;
                    Clock = clock;
                    break;
                case ClockRequest.None:
                    Previous = Clock;
                    Clock = null;
                    break;
                default:
                    break;
            }

            _steps.Add(step);
        }
    }
}
