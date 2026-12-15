using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.Lieng;
using Platform.GameHost.Games.Lieng;
using Platform.GameHost.Tables;
using Platform.Protocol.Lieng;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.Lieng.LiengKit;
using LiengRules = Games.Lieng;

namespace Platform.GameHost.Tests.Lieng;

/// <summary>
/// Liêng behind the table seams (seam 2, revision 4; docs/THIET-KE-LIENG.md §4): what it states of its tables, and one
/// round played through <see cref="ITableGame"/> and <see cref="ITableRound"/> alone — the frames it tells, each written
/// out here as the contract spells it (docs/HOP-DONG-LIENG.md §4, §7), the clocks it asks for, its refusals, its end and
/// its record. The same three seats every time: 1001 at seat 0 with 1,000 chips and Q♦ K♦ A♦ (Liêng), 1002 at seat 2
/// with 500 and 7♠ 7♣ 7♥ (Sáp), 1003 at seat 4 with 300 and 2♣ 5♥ 9♠ (6 points); stake 100; 1002 bets first.
/// </summary>
public sealed class LiengGameTests
{
    private const long Stake = 100;

    private static readonly int[] Ace = H("Q♦ K♦ A♦");
    private static readonly int[] Triple = H("7♠ 7♣ 7♥");
    private static readonly int[] Six = H("2♣ 5♥ 9♠");

    private static readonly DealRequest Request = new DealRequest([new(0, 1001), new(2, 1002), new(4, 1003)], Stake, Memory: null) { Chips = [1_000, 500, 300] };

    private static RoundStep.Moved Begun(DealRequest? request = null, int first = 1) =>
        Assert.IsType<RoundStep.Moved>(new LiengGame(global::Games.Lieng.LiengVariants.OneBettingRoundGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin).Deal(request ?? Request, Dealing([Ace, Triple, Six], first)).Begin());

    /// <summary>The squeeze is over: the betting is open, 1002 to act.</summary>
    private static RoundStep.Moved Opened()
    {
        var begun = Begun();
        return Assert.IsType<RoundStep.Moved>(begun.Next.Elapsed(Token(begun)));
    }

    private static ClockToken Token(RoundStep.Moved step) => Assert.IsType<ClockRequest.For>(step.Clock).Token;

    private static RoundStep.Moved Move(RoundStep.Moved step, int seat, long command, JsonObject? body = null) =>
        Assert.IsType<RoundStep.Moved>(step.Next.Handle(seat, command, body ?? new JsonObject { ["cmd"] = command }));

    private static string Refusal(RoundStep.Moved step, int seat, long command, JsonObject? body = null) =>
        Assert.IsType<RoundStep.Refused>(step.Next.Handle(seat, command, body ?? new JsonObject { ["cmd"] = command })).Words;

    private static JsonObject Raise(long extra) => new() { ["cmd"] = LiengWire.Raise, ["b"] = extra };

    private static JsonObject Show(params int[] cards) => new() { ["cmd"] = LiengWire.Show, ["cs"] = new JsonArray([.. cards.Select(card => JsonValue.Create((long)card))]) };

    private static string Told(Narration told) => told switch
    {
        Narration.Public spoken => Text(spoken.Frame.ToWire()),
        Narration.Private spoken => $"seat {spoken.Frame.Seat}: " + Text(spoken.Frame.ToWire()),
        Narration.Undealt spoken => "undealt: " + Text(spoken.Frame.ToWire()),
        _ => throw new Xunit.Sdk.XunitException($"Liêng never tells {told.GetType().Name}."),
    };

    [Fact]
    public void Its_tables_are_the_owners_and_the_leads_decisions()
    {
        var game = new LiengGame(global::Games.Lieng.LiengVariants.OneBettingRoundGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin);
        var rules = game.Rules;

        Assert.Equal(5, game.GameId);
        Assert.Equal([5, 9], rules.TableSizes);
        Assert.Equal([100L, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000], rules.Stakes);
        Assert.Equal(2, rules.MinimumPlayers);
        Assert.Equal(new StartPolicy.ReadyThenCountdown(708, TimeSpan.FromSeconds(15)), rules.Start);
        Assert.Equal((1, 200), (rules.RulesVersion, rules.RakeBasisPoints));
        Assert.Equal(TimeSpan.FromSeconds(7), rules.ResultDisplay);
        Assert.Equal(TableListing.EveryTable, rules.Listing);
        Assert.Equal(new BuyInRules(LeastStakes: 10, MostStakes: 100), rules.BuyIn);
        Assert.Equal([704L, 705, 706, 709, 710], game.RoomCommands.Order());
        Assert.Throws<NotSupportedException>(() => game.HoldFor(Stake, 3));
    }

    [Fact]
    public void A_round_remembers_who_won_the_last_one_and_bets_first_after_that_seat()
    {
        var game = new LiengGame(global::Games.Lieng.LiengVariants.OneBettingRoundGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin);
        Assert.Equal("""{"previousWinner":null}""", game.ParametersOf(Request));
        Assert.Equal("""{"previousWinner":2}""", game.ParametersOf(Request with { Memory = new LiengMemory(2) }));
        Assert.Throws<ArgumentException>(() => game.ParametersOf(Request with { Memory = "a round was dealt here" }));

        // After seat 2 won, seat 4 bets first — and nothing is drawn for it: the script holds the shuffle's answers alone.
        var begun = Assert.IsType<RoundStep.Moved>(game.Deal(Request with { Memory = new LiengMemory(2) }, Dealing([Ace, Triple, Six])).Begin());
        var opened = Assert.IsType<RoundStep.Moved>(begun.Next.Elapsed(Token(begun)));
        Assert.Equal("""[5,{"cmd":701,"tP":{"uid":"1003"}}]""", Told(Assert.Single(opened.Tell)));

        // After seat 4 — the last — it is seat 0, around the table; after a seat nobody sits at, the next one dealt in.
        Assert.Equal(0, Assert.IsType<ClockRequest.For>(Opening(new LiengMemory(4)).Clock).Seat);
        Assert.Equal(2, Assert.IsType<ClockRequest.For>(Opening(new LiengMemory(1)).Clock).Seat);

        static RoundStep.Moved Opening(LiengMemory memory)
        {
            var begun = Assert.IsType<RoundStep.Moved>(new LiengGame(global::Games.Lieng.LiengVariants.OneBettingRoundGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin).Deal(Request with { Memory = memory }, Dealing([Ace, Triple, Six])).Begin());
            return Assert.IsType<RoundStep.Moved>(begun.Next.Elapsed(Token(begun)));
        }
    }

    [Fact]
    public void The_deal_tells_each_seat_its_own_cards_and_the_seats_that_watch_the_deal_with_none()
    {
        var begun = Begun();

        Assert.Equal(
        [
            """seat 0: [5,{"cmd":700,"cs":[46,50,2],"lpi":["1001","1002","1003"]}]""",
            """seat 2: [5,{"cmd":700,"cs":[24,25,27],"lpi":["1001","1002","1003"]}]""",
            """seat 4: [5,{"cmd":700,"cs":[5,19,32],"lpi":["1001","1002","1003"]}]""",
            """undealt: [5,{"cmd":700,"cs":[],"lpi":["1001","1002","1003"]}]""",
        ], begun.Tell.Select(Told));

        // The squeeze: a clock of the whole table — the deal animation, the client's 8 s, a margin — and no seat is to act.
        var clock = Assert.IsType<ClockRequest.For>(begun.Clock);
        Assert.Equal((null, TimeSpan.FromMilliseconds(10_500)), (clock.Seat, clock.After));
        Assert.Null(begun.MachineMoveFor);
        Assert.Null(begun.Finished);
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Begin());
    }

    [Fact]
    public void In_the_squeeze_cards_are_shown_and_nothing_is_bet_and_its_end_opens_the_betting()
    {
        var begun = Begun();

        Assert.Equal(LiengWords.Squeezing, Refusal(begun, 2, LiengWire.Call));
        Assert.Equal(LiengWords.Squeezing, Refusal(begun, 2, LiengWire.Raise, Raise(100)));

        // A card shown is told to everybody, and keeps the squeeze's clock running: showing never lengthens it.
        var shown = Move(begun, 4, LiengWire.Show, Show(C("9♠")));
        Assert.Equal("""[5,{"cmd":709,"uid":"1003","cs":[32]}]""", Told(Assert.Single(shown.Tell)));
        Assert.IsType<ClockRequest.Keep>(shown.Clock);
        Assert.Equal(LiengWords.BadShow, Refusal(shown, 4, LiengWire.Show, Show(C("9♠"))));
        Assert.Equal(LiengWords.BadShow, Refusal(shown, 4, LiengWire.Show, Show(C("7♠"))));
        Assert.Equal(LiengWords.TooManyShown, Refusal(shown, 4, LiengWire.Show, Show(C("2♣"), C("5♥"))));
        Assert.Equal(LiengWords.BadShow, Refusal(shown, 4, LiengWire.Show, new JsonObject { ["cs"] = "2♣" }));
        Assert.Equal(LiengWords.BadShow, Refusal(shown, 4, LiengWire.Show, Show(C("2♣"), C("5♥"), C("9♠"))));

        // The clock that runs is still the deal's: the token of the step before the show ends the squeeze.
        Assert.IsType<RoundStep.Unchanged>(shown.Next.Elapsed(new ClockToken(Token(begun).Value + 1)));
        var opened = Assert.IsType<RoundStep.Moved>(shown.Next.Elapsed(Token(begun)));
        Assert.Equal("""[5,{"cmd":701,"tP":{"uid":"1002"}}]""", Told(Assert.Single(opened.Tell)));
        var turn = Assert.IsType<ClockRequest.For>(opened.Clock);
        Assert.Equal((2, TimeSpan.FromSeconds(21)), (turn.Seat, turn.After));
        Assert.Null(opened.MachineMoveFor);
    }

    [Fact]
    public void A_bet_is_told_by_a_701_and_a_bad_one_is_refused_with_its_words()
    {
        var opened = Opened();

        Assert.Equal(LiengWords.NotYourTurn, Refusal(opened, 0, LiengWire.Call));
        Assert.Equal(LiengWords.BadRaise, Refusal(opened, 2, LiengWire.Raise, Raise(401)));
        Assert.Equal(LiengWords.BadRaise, Refusal(opened, 2, LiengWire.Raise, Raise(99)));
        Assert.Equal(LiengWords.BadRaise, Refusal(opened, 2, LiengWire.Raise, new JsonObject { ["b"] = "200" }));
        Assert.Equal(LiengWords.BadRaise, Refusal(opened, 2, LiengWire.Raise, new JsonObject { ["b"] = 150.5 }));
        Assert.Equal(LiengWords.BadRaise, Refusal(opened, 2, LiengWire.Raise, new JsonObject()));
        Assert.Equal(LiengWords.BadCommand, Refusal(opened, 2, 253));

        // 1002 raises 200 above the call; 1003 calls with all it has; 1001 raises 200 — the most 1002 can answer.
        var raised = Move(opened, 2, LiengWire.Raise, Raise(200));
        Assert.Equal("""[5,{"cmd":701,"fP":{"uid":"1002","pS":4,"cb":300,"m":200},"tP":{"uid":"1003"},"mb":300}]""", Told(Assert.Single(raised.Tell)));
        Assert.Equal((4, TimeSpan.FromSeconds(21)), (Assert.IsType<ClockRequest.For>(raised.Clock).Seat, Assert.IsType<ClockRequest.For>(raised.Clock).After));
        Assert.Equal(LiengWords.MustCallOrFold, Refusal(raised, 4, LiengWire.Check));
        Assert.Equal(LiengWords.BadRaise, Refusal(raised, 4, LiengWire.Raise, Raise(100)));

        var called = Move(raised, 4, LiengWire.Call);
        Assert.Equal("""[5,{"cmd":701,"fP":{"uid":"1003","pS":5,"cb":300,"m":0},"tP":{"uid":"1001"},"mb":300}]""", Told(Assert.Single(called.Tell)));
        Assert.Equal(LiengWords.BadRaise, Refusal(called, 0, LiengWire.Raise, Raise(201)));

        var reraised = Move(called, 0, LiengWire.Raise, Raise(200));
        Assert.Equal("""[5,{"cmd":701,"fP":{"uid":"1001","pS":4,"cb":500,"m":500},"tP":{"uid":"1002"},"mb":500}]""", Told(Assert.Single(reraised.Tell)));
        Assert.Null(reraised.MachineMoveFor);
    }

    [Fact]
    public void A_turn_that_runs_out_is_the_machines_check_or_fold_told_as_any_bet()
    {
        var opened = Opened();

        // 1002 has the table's bet: the machine checks for it.
        var checkedFor = Assert.IsType<RoundStep.Moved>(opened.Next.Elapsed(Token(opened)));
        Assert.Equal(2, checkedFor.MachineMoveFor);
        Assert.Equal("""[5,{"cmd":701,"fP":{"uid":"1002","pS":3,"cb":100,"m":400},"tP":{"uid":"1003"},"mb":100}]""", Told(Assert.Single(checkedFor.Tell)));

        // 1003 raises; 1001's time runs out below the table's bet: the machine folds for it.
        var raised = Move(checkedFor, 4, LiengWire.Raise, Raise(100));
        var folded = Assert.IsType<RoundStep.Moved>(raised.Next.Elapsed(Token(raised)));
        Assert.Equal(0, folded.MachineMoveFor);
        Assert.Equal("""[5,{"cmd":701,"fP":{"uid":"1001","pS":1,"cb":100,"m":900},"tP":{"uid":"1002"},"mb":200}]""", Told(Assert.Single(folded.Tell)));
        Assert.Equal(LiengWords.Folded, Refusal(folded, 0, LiengWire.Show, Show(C("A♦"))));
        Assert.IsType<RoundStep.Unchanged>(folded.Next.Elapsed(Token(raised)));
    }

    [Fact]
    public void The_round_ends_on_its_last_bet_and_its_702_is_told_from_the_settlements_rows()
    {
        var raised = Move(Move(Move(Opened(), 2, LiengWire.Raise, Raise(200)), 4, LiengWire.Call), 0, LiengWire.Raise, Raise(200));
        var ended = Move(raised, 2, LiengWire.Call);

        // Nothing is told by the step itself: the 702 goes after the settlement. No clock runs.
        Assert.Empty(ended.Tell);
        Assert.IsType<ClockRequest.None>(ended.Clock);
        var end = ended.Finished!;

        // Two pots: 900 (everybody up to 300) and 400 (1001 and 1002 above it), both 1002's — Sáp. The rake is 2 % of
        // what 1002 took from the others in each: 600 and 200.
        Assert.Equal([(0, -500L, 0L), (2, 784L, 16L), (4, -300L, 0L)], end.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)));
        Assert.Equal((800L, 16L), (end.Collected, end.Rake));
        Assert.Equal(TimeSpan.FromMilliseconds(8_500), end.ResultPhase);
        Assert.Equal(new LiengMemory(2), end.Memory);

        // The record plays the round again to the same end.
        Assert.Equal(LiengRoundTranscript.Format, end.Record.Format);
        var replayed = LiengRoundTranscript.Decode(end.Record.Bytes.Span, LiengVariants.Of(LiengVariants.OneBettingRoundGameId).Rules).Replay().Outcome!;
        Assert.Equal(end.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)), replayed.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)));

        // The settlement wrote each seat's chips after it and the main balance its lock read: m, mX and rM are those.
        var result = end.Result.Tell([new SeatPayout(0, -500, 9_000, Chips: 500), new SeatPayout(2, 784, 9_500, Chips: 1_284), new SeatPayout(4, -300, 9_700, Chips: 0)]);
        Assert.Equal(
            """[5,{"cmd":702,"fP":{"uid":"1002","pS":5,"cb":500,"m":1284,"mX":784,"rM":10784,"rh":12,"cs":[24,25,27]},"ps":"""
            + """[{"uid":"1001","m":500,"mX":-500,"rM":9500,"rh":11,"cs":[46,50,2]},{"uid":"1003","m":0,"mX":-300,"rM":9700,"rh":6,"cs":[5,19,32]}],"pots":"""
            + """[{"id":0,"m":900,"uid":"1002"},{"id":1,"m":400,"uid":"1002"}]}]""",
            Text(result.ToWire()));
    }

    [Fact]
    public void A_seat_left_alone_takes_everything_and_no_hand_is_shown()
    {
        var raised = Move(Opened(), 2, LiengWire.Raise, Raise(100));
        var ended = Move(Move(raised, 4, LiengWire.Fold), 0, LiengWire.Fold);
        var end = ended.Finished!;

        // One pot, 1002's: its own 200 back with no rake, the others' 200 with 2 % — 4.
        Assert.Equal([(0, -100L, 0L), (2, 196L, 4L), (4, -100L, 0L)], end.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)));
        Assert.Equal((200L, 4L), (end.Collected, end.Rake));
        var result = end.Result.Tell([new SeatPayout(0, -100, 1, Chips: 900), new SeatPayout(2, 196, 1, Chips: 696), new SeatPayout(4, -100, 1, Chips: 200)]);
        Assert.Equal(
            """[5,{"cmd":702,"fP":{"uid":"1001","pS":1,"cb":100,"m":900,"mX":-100,"rM":901},"ps":"""
            + """[{"uid":"1002","m":696,"mX":196,"rM":697},{"uid":"1003","m":200,"mX":-100,"rM":201}],"pots":"""
            + """[{"id":0,"m":400,"uid":"1002"}]}]""",
            Text(result.ToWire()));
    }

    [Fact]
    public void When_nobody_can_bet_after_the_antes_the_hands_are_shown_at_the_end_of_the_squeeze()
    {
        var request = new DealRequest([new(1, 2001), new(3, 2002)], Stake, Memory: null) { Chips = [100, 100] };
        var begun = Assert.IsType<RoundStep.Moved>(new LiengGame(global::Games.Lieng.LiengVariants.OneBettingRoundGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin).Deal(request, Dealing([Ace, Six], first: 0)).Begin());
        var ended = Assert.IsType<RoundStep.Moved>(begun.Next.Elapsed(Token(begun)));

        // No 701 and no fP: the 702 alone, the two hands in it.
        Assert.Empty(ended.Tell);
        var result = ended.Finished!.Result.Tell([new SeatPayout(1, 98, 0, Chips: 198), new SeatPayout(3, -100, 0, Chips: 0)]);
        Assert.Equal(
            """[5,{"cmd":702,"ps":[{"uid":"2001","m":198,"mX":98,"rM":198,"rh":11,"cs":[46,50,2]},{"uid":"2002","m":0,"mX":-100,"rM":0,"rh":6,"cs":[5,19,32]}],"pots":[{"id":0,"m":200,"uid":"2001"}]}]""",
            Text(result.ToWire()));
    }

    [Fact]
    public void A_seat_of_the_deal_may_not_leave_and_comes_back_to_its_own_cards_and_everybodys_bets()
    {
        var shown = Move(Move(Move(Opened(), 2, LiengWire.Raise, Raise(200)), 4, LiengWire.Show, Show(C("5♥"))), 4, LiengWire.Call);
        Assert.False(shown.Next.MayLeave(0));
        Assert.False(shown.Next.MayLeave(4));
        Assert.True(shown.Next.MayLeave(1));

        var table = LiengTables.Of(
            Stake,
            TablePhase.Playing,
            LiengTables.Seat(1001, 0, main: 5_000, chips: 1_000, dealt: true, owner: true),
            LiengTables.Seat(1004, 1, main: 2_000, chips: 0),
            LiengTables.Seat(1002, 2, main: 7_000, chips: 500, dealt: true),
            LiengTables.Seat(1003, 4, main: 0, chips: 300, dealt: true));

        // 1001 comes back with 15.4 s of its clock left: its bar has 14.4 s — the margin is the server's.
        var view = shown.Next.ViewOf(0, table, TimeSpan.FromMilliseconds(15_400));
        Assert.Equal(0, view.Seat);
        Assert.Equal(
            """[5,{"cmd":202,"b":100,"gS":4,"rmT":14400,"aid":1,"Mu":5,"hpwd":false,"tfeg":7000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"player1001","m":900,"C":true,"a":"https://cdn.example/avatar/1001.png","r":false,"pid":0,"As":{},"rM":6000,"pS":6,"cb":100,"pi":true,"cs":[46,50,2]},"""
            + """{"uid":"1004","sit":1,"dn":"player1004","m":0,"C":false,"a":"https://cdn.example/avatar/1004.png","r":false,"pid":0,"As":{},"rM":2000,"pS":0,"cb":0,"pi":false},"""
            + """{"uid":"1002","sit":2,"dn":"player1002","m":200,"C":false,"a":"https://cdn.example/avatar/1002.png","r":false,"pid":0,"As":{},"rM":7500,"pS":4,"cb":300,"pi":true},"""
            + """{"uid":"1003","sit":4,"dn":"player1003","m":0,"C":false,"a":"https://cdn.example/avatar/1003.png","r":false,"pid":0,"As":{},"rM":300,"pS":5,"cb":300,"pi":true,"fc":[19]}],"mMBI":"""
            + """1000,"MMBI":10000,"mb":300,"pots":[],"re":1}]""",
            Text(view.ToWire()));

        // 1003 comes back off its turn: its own cards, nobody's else, and the bar of 1001's turn.
        var other = Text(shown.Next.ViewOf(4, table, TimeSpan.FromSeconds(21)).ToWire());
        Assert.Contains("\"rmT\":20000", other, StringComparison.Ordinal);
        Assert.Contains("\"cs\":[5,19,32]", other, StringComparison.Ordinal);
        Assert.DoesNotContain("\"cs\":[46", other, StringComparison.Ordinal);
        Assert.DoesNotContain("\"cs\":[24", other, StringComparison.Ordinal);
    }

    [Fact]
    public void A_seat_that_comes_back_in_the_squeeze_has_no_bar_to_run()
    {
        var begun = Begun();
        var table = LiengTables.Of(
            Stake,
            TablePhase.Playing,
            LiengTables.Seat(1001, 0, main: 1, chips: 1_000, dealt: true),
            LiengTables.Seat(1002, 2, main: 1, chips: 500, dealt: true),
            LiengTables.Seat(1003, 4, main: 1, chips: 300, dealt: true));

        var view = Body(begun.Next.ViewOf(2, table, TimeSpan.FromSeconds(9)).ToWire());
        Assert.Equal(0, (long)view["rmT"]!);
        Assert.All(view["ps"]!.AsArray(), row => Assert.Equal(0, (long)row!["pS"]!));
        Assert.Equal(Triple.Select(card => (long)card), view["ps"]![1]!["cs"]!.AsArray().Select(card => (long)card!));
    }

    [Fact]
    public void The_tables_snapshot_draws_chips_and_the_main_balance_with_them_and_a_round_as_it_was_dealt()
    {
        var game = new LiengGame(global::Games.Lieng.LiengVariants.OneBettingRoundGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin);

        // Waiting: m the chips, rM the main balance and the chips, gS 1, the countdown's rmT, the buy-in's bounds.
        var waiting = new TableSnapshot(
            Stake,
            TablePhase.Waiting,
            Seats: 9,
            ResultMilliseconds: 7_000,
            [LiengTables.Seat(1001, 0, main: 5_000, chips: 1_000, owner: true, ready: true), LiengTables.Seat(1002, 3, main: 900, chips: 0)],
            CountdownMilliseconds: 12_345);
        Assert.Equal(
            """[5,{"cmd":202,"b":100,"gS":1,"rmT":12345,"aid":1,"Mu":9,"hpwd":false,"tfeg":7000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"player1001","m":1000,"C":true,"a":"https://cdn.example/avatar/1001.png","r":true,"pid":0,"As":{},"rM":6000,"pS":0,"cb":0,"pi":false},"""
            + """{"uid":"1002","sit":3,"dn":"player1002","m":0,"C":false,"a":"https://cdn.example/avatar/1002.png","r":false,"pid":0,"As":{},"rM":900,"pS":0,"cb":0,"pi":false}],"mMBI":"""
            + """1000,"MMBI":10000}]""",
            Text(game.Snapshot(waiting)));

        // Playing, for a page that only watches: gS 4, each seat dealt in with its ante in — nobody's cards anywhere.
        var playing = Body(game.Snapshot(LiengTables.Of(
            500,
            TablePhase.Playing,
            LiengTables.Seat(1001, 0, main: 1, chips: 6_000, dealt: true),
            LiengTables.Seat(1002, 1, main: 1, chips: 0),
            LiengTables.Seat(1003, 2, main: 1, chips: 500, dealt: true))));
        Assert.Equal((4L, 500L, 5_000L, 50_000L), ((long)playing["gS"]!, (long)playing["mb"]!, (long)playing["mMBI"]!, (long)playing["MMBI"]!));
        Assert.Empty(playing["pots"]!.AsArray());
        Assert.Null(playing["re"]);
        Assert.Equal(
            [(5_500L, 500L, true), (0L, 0L, false), (0L, 500L, true)],
            playing["ps"]!.AsArray().Select(row => ((long)row!["m"]!, (long)row["cb"]!, (bool)row["pi"]!)));
        Assert.DoesNotContain(playing["ps"]!.AsArray(), row => row!["cs"] is not null);
    }

    [Fact]
    public void Whatever_a_seat_sends_the_round_answers_with_a_refusal_or_a_step_and_never_throws()
    {
        var hostile = new JsonNode?[] { null, "", "704", 1.5, -1, 0, long.MaxValue, long.MinValue, 9_007_199_254_740_993d, true, new JsonArray(), new JsonObject(), new JsonArray(1, 2, 3), new JsonArray(-1), new JsonArray(52), new JsonArray("1") };
        var commands = new long[] { LiengWire.Raise, LiengWire.Call, LiengWire.Fold, LiengWire.Check, LiengWire.Show, 0, 5, 699, 698, 700, long.MaxValue };
        var random = new Random(20261027);
        for (var round = 0; round < 300; round++)
        {
            ITableRound current = new LiengGame(global::Games.Lieng.LiengVariants.OneBettingRoundGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin).Deal(Request, new SeededRandom(round)).Begin() is RoundStep.Moved begun ? begun.Next : throw new Xunit.Sdk.XunitException("no deal");
            ClockToken? token = new ClockToken(1);
            for (var step = 0; step < 200; step++)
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
}
