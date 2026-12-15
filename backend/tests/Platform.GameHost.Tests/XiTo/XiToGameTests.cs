using System.Text.Json.Nodes;
using Games.XiTo;
using Games.XiTo.CappedFourStreets;
using Platform.GameHost.Games.XiTo;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.XiTo;
using static Platform.GameHost.Tests.XiTo.XiToKit;

namespace Platform.GameHost.Tests.XiTo;

/// <summary>
/// Xì Tố behind the table seams (seam 2, revision 4; docs/THIET-KE-XI-TO.md §4): what it states of its tables, and one round
/// played through <see cref="ITableGame"/> and <see cref="ITableRound"/> alone — the frames it tells, each written out here
/// as the contract spells it (docs/HOP-DONG-XI-TO.md §3-§4), the clocks it asks for, its refusals, its end and its record.
/// The same three seats every time, stake 100: 1001 at seat 0 with 10,000 chips and A♠ 7♣ K♠ 9♦ 8♥ (nothing), 1002 at
/// seat 2 with 5,000 and K♥ 10♣ K♦ 8♦ 7♦ (a pair of kings), 1003 at seat 4 with 300 and Q♠ J♣ Q♥ J♦ 10♥ (two pairs) —
/// each seat's five cards in the order it gets them.
/// </summary>
public sealed class XiToGameTests
{
    private const long Stake = 100;

    private static readonly int[] Nothing = H("A♠ 7♣ K♠ 9♦ 8♥");
    private static readonly int[] Kings = H("K♥ T♣ K♦ 8♦ 7♦");
    private static readonly int[] TwoPairs = H("Q♠ J♣ Q♥ J♦ T♥");

    private static readonly DealRequest Request = new DealRequest([new(0, 1001), new(2, 1002), new(4, 1003)], Stake, Memory: null) { Chips = [10_000, 5_000, 300] };

    private static readonly TableSnapshot Table = XiToTables.Of(
        Stake,
        TablePhase.Playing,
        XiToTables.Seat(1001, 0, main: 50_000, chips: 10_000, dealt: true, owner: true),
        XiToTables.Seat(1004, 1, main: 2_000, chips: 0),
        XiToTables.Seat(1002, 2, main: 20_000, chips: 5_000, dealt: true),
        XiToTables.Seat(1003, 4, main: 1_000, chips: 300, dealt: true));

    private static RoundStep.Moved Begun() =>
        Assert.IsType<RoundStep.Moved>(new XiToGame(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId, TableWireKind.Sunwin).Deal(Request, Dealing(Nothing, Kings, TwoPairs)).Begin());

    /// <summary>Every seat chose — 7♣, K♥, Q♠ up — and the first street is open, 1002 (K♥) to act.</summary>
    private static RoundStep.Moved Revealed() =>
        Move(Move(Move(Begun(), 0, XiToWire.Reveal, Reveal("7♣")), 2, XiToWire.Reveal, Reveal("K♥")), 4, XiToWire.Reveal, Reveal("Q♠"));

    /// <summary>1002 raises 400, 1003 calls all in, 1001 calls: the second street is open, 1002 to act.</summary>
    private static RoundStep.Moved SecondStreet() =>
        Move(Move(Move(Revealed(), 2, XiToWire.Raise, Raise(400)), 4, XiToWire.Call), 0, XiToWire.Call);

    private static ClockToken Token(RoundStep.Moved step) => Assert.IsType<ClockRequest.For>(step.Clock).Token;

    private static RoundStep.Moved Move(RoundStep.Moved step, int seat, long command, JsonObject? body = null) =>
        Assert.IsType<RoundStep.Moved>(step.Next.Handle(seat, command, body ?? new JsonObject { ["cmd"] = command }));

    private static string Refusal(RoundStep.Moved step, int seat, long command, JsonObject? body = null) =>
        Assert.IsType<RoundStep.Refused>(step.Next.Handle(seat, command, body ?? new JsonObject { ["cmd"] = command })).Words;

    private static JsonObject Raise(long extra) => new() { ["cmd"] = XiToWire.Raise, ["b"] = extra };

    private static JsonObject Reveal(string card) => new() { ["cmd"] = XiToWire.Reveal, ["cs"] = (long)C(card) };

    private static string Told(Narration told) => told switch
    {
        Narration.Public spoken => Text(spoken.Frame.ToWire()),
        Narration.Private spoken => $"seat {spoken.Frame.Seat}: " + Text(spoken.Frame.ToWire()),
        Narration.Undealt spoken => "undealt: " + Text(spoken.Frame.ToWire()),
        _ => throw new Xunit.Sdk.XunitException($"Xì Tố never tells {told.GetType().Name}."),
    };

    [Fact]
    public void Its_tables_are_the_owners_decisions()
    {
        var game = new XiToGame(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId, TableWireKind.Sunwin);
        Assert.Equal(7, game.GameId);
        Assert.Equal([5], game.Rules.TableSizes);
        Assert.Equal(15, game.Rules.Stakes.Length);
        Assert.Equal((100L, 10_000_000L), (game.Rules.Stakes[0], game.Rules.Stakes[^1]));
        Assert.Equal(2, game.Rules.MinimumPlayers);
        Assert.Equal(new StartPolicy.ReadyThenCountdown(800, TimeSpan.FromSeconds(15)), game.Rules.Start);
        Assert.Equal((1, 200, TimeSpan.FromSeconds(7), TableListing.EveryTable), (game.Rules.RulesVersion, game.Rules.RakeBasisPoints, game.Rules.ResultDisplay, game.Rules.Listing));
        Assert.Equal(new BuyInRules(10, 100), game.Rules.BuyIn);
        Assert.Equal([805L, 808L, 809L, 810L, 811L], game.RoomCommands.Order());
        Assert.Equal(["straight_flush", "four_of_a_kind"], game.NamedHands);
        Assert.Throws<NotSupportedException>(() => game.HoldFor(Stake, 3));
        Assert.Equal("{}", game.ParametersOf(Request));
    }

    [Fact]
    public void The_deal_tells_each_seat_its_own_two_cards_and_the_seats_that_watch_the_deal_with_none()
    {
        var begun = Begun();

        Assert.Equal(
        [
            """seat 0: [5,{"cmd":801,"cs":[0,25],"lpi":["1001","1002","1003"]}]""",
            """seat 2: [5,{"cmd":801,"cs":[51,37],"lpi":["1001","1002","1003"]}]""",
            """seat 4: [5,{"cmd":801,"cs":[44,41],"lpi":["1001","1002","1003"]}]""",
            """undealt: [5,{"cmd":801,"cs":[],"lpi":["1001","1002","1003"]}]""",
        ], begun.Tell.Select(Told));

        // The choice: a clock of the whole table — the deal animation, the client's 10 s, a margin — and no seat is to act.
        var clock = Assert.IsType<ClockRequest.For>(begun.Clock);
        Assert.Equal((null, TimeSpan.FromMilliseconds(12_500)), (clock.Seat, clock.After));
        Assert.Null(begun.MachineMoveFor);
        Assert.Null(begun.Finished);
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Begin());
    }

    [Fact]
    public void A_choice_tells_nobody_and_keeps_the_clock_and_the_last_one_turns_every_card_at_once()
    {
        var begun = Begun();
        Assert.Equal("Đang chọn bài tẩy, chưa tới lúc cược.", Refusal(begun, 2, XiToWire.Check));
        Assert.Equal("Không chọn được lá bài này.", Refusal(begun, 0, XiToWire.Reveal, Reveal("K♥")));
        Assert.Equal("Không chọn được lá bài này.", Refusal(begun, 0, XiToWire.Reveal, Reveal("K♠")));   // its third card, not dealt yet
        Assert.Equal("Không chọn được lá bài này.", Refusal(begun, 0, XiToWire.Reveal, new JsonObject { ["cs"] = "25" }));
        Assert.Equal("Không chọn được lá bài này.", Refusal(begun, 0, XiToWire.Reveal, new JsonObject { ["cs"] = new JsonArray(25L) }));

        var chosen = Move(begun, 0, XiToWire.Reveal, Reveal("7♣"));
        Assert.Empty(chosen.Tell);
        Assert.IsType<ClockRequest.Keep>(chosen.Clock);
        Assert.Equal("Không chọn được lá bài này.", Refusal(chosen, 0, XiToWire.Reveal, Reveal("A♠")));

        var turned = Move(Move(chosen, 2, XiToWire.Reveal, Reveal("K♥")), 4, XiToWire.Reveal, Reveal("Q♠"));
        Assert.Equal(["""[5,{"cmd":802,"ps":[{"uid":"1001","cs":25},{"uid":"1003","cs":44}],"tP":{"uid":"1002","cs":51}}]"""], turned.Tell.Select(Told));
        var clock = Assert.IsType<ClockRequest.For>(turned.Clock);
        Assert.Equal(((int?)2, TimeSpan.FromSeconds(21)), (clock.Seat, clock.After));
    }

    [Fact]
    public void When_the_time_to_choose_runs_out_the_machine_turns_up_the_lower_card_of_every_seat_that_did_not_choose()
    {
        var chosen = Move(Begun(), 0, XiToWire.Reveal, Reveal("A♠"));
        var timedOut = Assert.IsType<RoundStep.Moved>(chosen.Next.Elapsed(Token(Begun())));

        // 10♣ under K♥, J♣ under Q♠; A♠ is the best card up: 1001 bets first.
        Assert.Equal(["""[5,{"cmd":802,"ps":[{"uid":"1002","cs":37},{"uid":"1003","cs":41}],"tP":{"uid":"1001","cs":0}}]"""], timedOut.Tell.Select(Told));
        Assert.Equal(2, timedOut.MachineMoveFor);
        Assert.Equal([4], timedOut.MachineMovesAlsoFor);
        Assert.Equal((int?)0, Assert.IsType<ClockRequest.For>(timedOut.Clock).Seat);
        Assert.IsType<RoundStep.Unchanged>(timedOut.Next.Elapsed(Token(Begun())));
    }

    [Fact]
    public void A_bet_is_told_by_an_803_a_streets_end_deals_the_next_card_face_up_and_a_bad_bet_is_refused_with_its_words()
    {
        var revealed = Revealed();
        Assert.Equal("Chưa tới lượt của bạn.", Refusal(revealed, 0, XiToWire.Check));
        Assert.Equal("Mức tố không hợp lệ.", Refusal(revealed, 2, XiToWire.Raise, Raise(2_001)));       // above 20 stakes, not everything
        Assert.Equal("Mức tố không hợp lệ.", Refusal(revealed, 2, XiToWire.Raise, new JsonObject { ["b"] = "400" }));
        Assert.Equal("Lệnh không hợp lệ.", Refusal(revealed, 2, 704));
        Assert.IsType<RoundStep.Moved>(revealed.Next.Handle(2, XiToWire.Raise, Raise(4_900)));         // everything anybody could answer

        var raised = Move(revealed, 2, XiToWire.Raise, Raise(400));
        Assert.Equal(["""[5,{"cmd":803,"fP":{"uid":"1002","pS":4,"cb":500,"m":4500},"tP":{"uid":"1003"},"mb":500}]"""], raised.Tell.Select(Told));
        Assert.Equal("Bạn phải Theo hoặc Úp.", Refusal(raised, 4, XiToWire.Check));

        var allIn = Move(raised, 4, XiToWire.Call);
        Assert.Equal(["""[5,{"cmd":803,"fP":{"uid":"1003","pS":5,"cb":300,"m":0},"tP":{"uid":"1001"},"mb":500}]"""], allIn.Tell.Select(Told));

        var street = Move(allIn, 0, XiToWire.Call);
        Assert.Equal(
            ["""[5,{"cmd":803,"fP":{"uid":"1001","pS":2,"cb":500,"m":9500},"ps":[{"uid":"1001","cs":[25,48],"cb":0,"m":9500},{"uid":"1002","cs":[51,50],"cb":0,"m":4500},{"uid":"1003","cs":[44,47],"cb":0,"m":0}],"tP":{"uid":"1002"},"mb":0,"pots":[{"id":0,"m":900},{"id":1,"m":400}]}]"""],
            street.Tell.Select(Told));

        // The first turn of a street waits for the card's animation too.
        var clock = Assert.IsType<ClockRequest.For>(street.Clock);
        Assert.Equal(((int?)2, TimeSpan.FromSeconds(22)), (clock.Seat, clock.After));
    }

    [Fact]
    public void A_turn_that_runs_out_is_the_machines_check_or_fold_told_as_any_bet()
    {
        var street = SecondStreet();
        var checkedByMachine = Assert.IsType<RoundStep.Moved>(street.Next.Elapsed(Token(street)));
        Assert.Equal(["""[5,{"cmd":803,"fP":{"uid":"1002","pS":3,"cb":0,"m":4500},"tP":{"uid":"1001"},"mb":0}]"""], checkedByMachine.Tell.Select(Told));
        Assert.Equal(2, checkedByMachine.MachineMoveFor);

        var raised = Move(checkedByMachine, 0, XiToWire.Raise, Raise(100));
        var folded = Assert.IsType<RoundStep.Moved>(raised.Next.Elapsed(Token(raised)));
        Assert.Equal(2, folded.MachineMoveFor);
        Assert.NotNull(folded.Finished);   // 1002 folds: 1001 and 1003 (all in) are left, nobody can bet — the hands are shown
    }

    [Fact]
    public void After_the_fourth_street_the_hands_are_shown_and_the_804_is_told_from_the_settlements_rows()
    {
        var step = SecondStreet();
        for (var street = 2; street <= 4; street++)
        {
            step = Move(Move(step, 2, XiToWire.Check), 0, XiToWire.Check);
        }

        // Nothing is told by the step itself: the 804 goes after the settlement. No clock runs.
        Assert.Empty(step.Tell);
        Assert.IsType<ClockRequest.None>(step.Clock);
        var end = step.Finished!;

        // Two pots: 900 (everybody up to 300) to 1003's two pairs, 400 (1001 and 1002 above it) to 1002's kings. The rake is
        // 2 % of what each winner took from the others: 600 and 200.
        Assert.Equal([(0, -500L, 0L), (2, -104L, 4L), (4, 588L, 12L)], end.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)));
        Assert.Equal((800L, 16L), (end.Collected, end.Rake));
        Assert.Equal(TimeSpan.FromMilliseconds(8_500), end.ResultPhase);
        Assert.Null(end.Memory);

        // The record plays the round again to the same end.
        Assert.Equal(XiToRoundTranscript.Format, end.Record.Format);
        var replayed = XiToRoundTranscript.Decode(end.Record.Bytes.Span, CappedFourStreetsRules.Rules).Replay().Outcome!;
        Assert.Equal(end.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)), replayed.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)));

        // The settlement wrote each seat's chips after it and the main balance its lock read: m, mX and rM are those. Each
        // hand shown is five cards, its hole card first.
        var result = end.Result.Tell([new SeatPayout(0, -500, 50_000, Chips: 9_500), new SeatPayout(2, -104, 20_000, Chips: 4_896), new SeatPayout(4, 588, 1_000, Chips: 888)]);
        Assert.Equal(
            """[5,{"cmd":804,"fP":{"uid":"1001","pS":3,"cb":0,"m":9500,"mX":-500,"rM":59500,"rh":0,"cs":[0,25,48,34,31]},"ps":"""
            + """[{"uid":"1002","m":4896,"mX":-104,"rM":24896,"rh":1,"cs":[37,51,50,30,26]},{"uid":"1003","m":888,"mX":588,"rM":1888,"rh":2,"cs":[41,44,47,42,39]}],"pots":"""
            + """[{"id":0,"m":900,"uid":"1003"},{"id":1,"m":400,"uid":"1002"}]}]""",
            Text(result.ToWire()));
    }

    [Fact]
    public void A_seat_left_alone_takes_everything_and_no_hand_is_shown()
    {
        var alone = Move(Move(Move(Revealed(), 2, XiToWire.Raise, Raise(400)), 4, XiToWire.Fold), 0, XiToWire.Fold);
        var end = alone.Finished!;
        Assert.Equal([(0, -100L, 0L), (2, 196L, 4L), (4, -100L, 0L)], end.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)));

        var result = Text(end.Result.Tell([new SeatPayout(0, -100, 1, Chips: 9_900), new SeatPayout(2, 196, 1, Chips: 5_196), new SeatPayout(4, -100, 1, Chips: 200)]).ToWire());
        Assert.StartsWith("""[5,{"cmd":804,"fP":{"uid":"1001","pS":1,"cb":100,"m":9900,"mX":-100,"rM":9901},""", result, StringComparison.Ordinal);
        Assert.DoesNotContain("\"rh\"", result, StringComparison.Ordinal);
        Assert.DoesNotContain("\"cs\"", result, StringComparison.Ordinal);
    }

    [Fact]
    public void A_seat_of_the_deal_may_not_leave_and_comes_back_to_its_own_cards_hole_first_and_everybodys_cards_face_up()
    {
        var street = SecondStreet();
        Assert.False(street.Next.MayLeave(0));
        Assert.False(street.Next.MayLeave(4));
        Assert.True(street.Next.MayLeave(1));

        // 1001 comes back with 15.4 s of 1002's clock left: its bar has 14.4 s — the margin is the server's.
        var view = street.Next.ViewOf(0, Table, TimeSpan.FromMilliseconds(15_400));
        Assert.Equal(0, view.Seat);
        Assert.Equal(
            """[5,{"cmd":202,"b":100,"gS":4,"rmT":14400,"aid":1,"Mu":5,"hpwd":false,"tfeg":7000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"player1001","m":9500,"C":true,"a":"https://cdn.example/avatar/1001.png","r":false,"pid":0,"As":{},"rM":60000,"pS":0,"cb":0,"pi":true,"cs":[0,25,48],"fc":0},"""
            + """{"uid":"1004","sit":1,"dn":"player1004","m":0,"C":false,"a":"https://cdn.example/avatar/1004.png","r":false,"pid":0,"As":{},"rM":2000,"pS":0,"cb":0,"pi":false},"""
            + """{"uid":"1002","sit":2,"dn":"player1002","m":4500,"C":false,"a":"https://cdn.example/avatar/1002.png","r":false,"pid":0,"As":{},"rM":25000,"pS":6,"cb":0,"pi":true,"cs":[51,50]},"""
            + """{"uid":"1003","sit":4,"dn":"player1003","m":0,"C":false,"a":"https://cdn.example/avatar/1003.png","r":false,"pid":0,"As":{},"rM":1300,"pS":5,"cb":0,"pi":true,"cs":[44,47]}],"mMBI":"""
            + """1000,"MMBI":10000,"mb":0,"pots":[{"id":0,"m":900},{"id":1,"m":400}],"re":1}]""",
            Text(view.ToWire()));
    }

    [Fact]
    public void A_seat_that_comes_back_while_the_cards_are_chosen_sees_its_two_cards_and_nobody_elses()
    {
        var begun = Begun();
        var before = Body(begun.Next.ViewOf(2, Table, TimeSpan.FromSeconds(9)).ToWire());
        Assert.Equal(0, (long)before["rmT"]!);
        Assert.Equal([51L, 37L], before["ps"]![2]!["cs"]!.AsArray().Select(card => (long)card!));
        Assert.Null(before["ps"]![2]!["fc"]);   // not chosen: the page opens its choice again
        Assert.Null(before["ps"]![0]!["cs"]);
        Assert.Null(before["ps"]![3]!["cs"]);

        var chosen = Move(begun, 2, XiToWire.Reveal, Reveal("K♥"));
        var after = Body(chosen.Next.ViewOf(2, Table, TimeSpan.FromSeconds(8)).ToWire());
        Assert.Equal([37L, 51L], after["ps"]![2]!["cs"]!.AsArray().Select(card => (long)card!));
        Assert.Equal(37L, (long)after["ps"]![2]!["fc"]!);
        Assert.Null(Body(chosen.Next.ViewOf(0, Table, TimeSpan.FromSeconds(8)).ToWire())["ps"]![2]!["cs"]);   // nobody else learns it
    }

    [Fact]
    public void The_tables_snapshot_draws_chips_and_the_main_balance_with_them_and_a_round_as_it_was_dealt()
    {
        var game = new XiToGame(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId, TableWireKind.Sunwin);
        var waiting = new TableSnapshot(
            Stake,
            TablePhase.Waiting,
            Seats: 5,
            ResultMilliseconds: 7_000,
            [XiToTables.Seat(1001, 0, main: 5_000, chips: 1_000, owner: true, ready: true), XiToTables.Seat(1002, 3, main: 900, chips: 0)],
            CountdownMilliseconds: 12_345);
        Assert.Equal(
            """[5,{"cmd":202,"b":100,"gS":1,"rmT":12345,"aid":1,"Mu":5,"hpwd":false,"tfeg":7000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"player1001","m":1000,"C":true,"a":"https://cdn.example/avatar/1001.png","r":true,"pid":0,"As":{},"rM":6000,"pS":0,"cb":0,"pi":false},"""
            + """{"uid":"1002","sit":3,"dn":"player1002","m":0,"C":false,"a":"https://cdn.example/avatar/1002.png","r":false,"pid":0,"As":{},"rM":900,"pS":0,"cb":0,"pi":false}],"mMBI":"""
            + """1000,"MMBI":10000}]""",
            Text(game.Snapshot(waiting)));

        // Playing, for a page that only watches: gS 4, each seat dealt in with its ante in — nobody's cards anywhere.
        var playing = Body(game.Snapshot(XiToTables.Of(
            500,
            TablePhase.Playing,
            XiToTables.Seat(1001, 0, main: 1, chips: 6_000, dealt: true),
            XiToTables.Seat(1002, 1, main: 1, chips: 0),
            XiToTables.Seat(1003, 2, main: 1, chips: 500, dealt: true))));
        Assert.Equal((4L, 500L, 5_000L, 50_000L), ((long)playing["gS"]!, (long)playing["mb"]!, (long)playing["mMBI"]!, (long)playing["MMBI"]!));
        Assert.Empty(playing["pots"]!.AsArray());
        Assert.Null(playing["re"]);
        Assert.Equal(
            [(5_500L, 500L, true), (0L, 0L, false), (0L, 500L, true)],
            playing["ps"]!.AsArray().Select(row => ((long)row!["m"]!, (long)row["cb"]!, (bool)row["pi"]!)));
        Assert.DoesNotContain(playing["ps"]!.AsArray(), row => row!["cs"] is not null || row["fc"] is not null);
    }

    [Fact]
    public void Whatever_a_seat_sends_the_round_answers_with_a_refusal_or_a_step_and_never_throws()
    {
        var hostile = new JsonNode?[] { null, "", "808", 1.5, -1, 0, 25, 51, 4, long.MaxValue, long.MinValue, 9_007_199_254_740_993d, true, new JsonArray(), new JsonObject(), new JsonArray(25), new JsonArray("1") };
        var commands = new long[] { XiToWire.Reveal, XiToWire.Raise, XiToWire.Call, XiToWire.Fold, XiToWire.Check, 0, 5, 699, 698, 801, 704, long.MaxValue };
        var random = new Random(20261028);
        for (var round = 0; round < 300; round++)
        {
            ITableRound current = new XiToGame(global::Games.XiTo.XiToVariants.CappedFourStreetsGameId, TableWireKind.Sunwin).Deal(Request, new SeededDraws(round)).Begin() is RoundStep.Moved begun ? begun.Next : throw new Xunit.Sdk.XunitException("no deal");
            ClockToken? token = new ClockToken(1);
            for (var step = 0; step < 300; step++)
            {
                var body = new JsonObject { ["b"] = hostile[random.Next(hostile.Length)]?.DeepClone(), ["cs"] = hostile[random.Next(hostile.Length)]?.DeepClone() };
                var answer = random.Next(8) == 0 && token is { } due
                    ? current.Elapsed(due)
                    : current.Handle(random.Next(6), commands[random.Next(commands.Length)], body);
                if (answer is RoundStep.Moved moved)
                {
                    Assert.All(moved.Tell, told => Told(told));
                    if (moved.Finished is not null)
                    {
                        break;
                    }

                    current = moved.Next;
                    token = moved.Clock is ClockRequest.For clock ? clock.Token : token;
                }
            }
        }
    }

    [Fact]
    public void Hitclubs_and_Go88s_version_turns_the_cards_deals_the_third_and_opens_the_betting_on_two_cards_up_with_no_cap()
    {
        var game = new XiToGame(global::Games.XiTo.XiToVariants.UncappedThreeStreetsGameId, TableWireKind.Sunwin);
        Assert.Equal(2007, game.GameId);
        Assert.Equal((1, 200, new BuyInRules(10, 100)), (game.Rules.RulesVersion, game.Rules.RakeBasisPoints, game.Rules.BuyIn));
        var begun = Assert.IsType<RoundStep.Moved>(game.Deal(Request, Dealing(Nothing, Kings, TwoPairs)).Begin());

        // The same choices as Sunwin's round above: 7♣, K♥, Q♠ up. Nobody bets on one card: the 802 names no tP, and in the same step
        // the third card is dealt face up — an 803 with ps and no fP, no move closed the antes' street —, the antes are the pot, and
        // the best two cards up bet first: 1002's kings.
        var turned = Move(Move(Move(begun, 0, XiToWire.Reveal, Reveal("7♣")), 2, XiToWire.Reveal, Reveal("K♥")), 4, XiToWire.Reveal, Reveal("Q♠"));
        Assert.Equal(
        [
            """[5,{"cmd":802,"ps":[{"uid":"1001","cs":25},{"uid":"1002","cs":51},{"uid":"1003","cs":44}]}]""",
            """[5,{"cmd":803,"ps":[{"uid":"1001","cs":[25,48],"cb":0,"m":9900},{"uid":"1002","cs":[51,50],"cb":0,"m":4900},{"uid":"1003","cs":[44,47],"cb":0,"m":200}],"tP":{"uid":"1002"},"mb":0,"pots":[{"id":0,"m":300}]}]""",
        ], turned.Tell.Select(Told));

        // The opener's turn waits for the card's animation, as every street's first turn does.
        var clock = Assert.IsType<ClockRequest.For>(turned.Clock);
        Assert.Equal(((int?)2, TimeSpan.FromSeconds(22)), (clock.Seat, clock.After));

        // No cap on a raise: twenty-one stakes, which Sunwin's version refuses (above), is a bet.
        var raised = Move(turned, 2, XiToWire.Raise, Raise(2_100));
        Assert.Equal(["""[5,{"cmd":803,"fP":{"uid":"1002","pS":4,"cb":2100,"m":2800},"tP":{"uid":"1003"},"mb":2100}]"""], raised.Tell.Select(Told));
    }
}
