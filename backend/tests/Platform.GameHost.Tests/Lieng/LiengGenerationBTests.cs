using System.Text.Json.Nodes;
using Games.Lieng;
using Platform.GameHost.Games.Lieng;
using Platform.GameHost.Tables;
using Platform.Protocol.Lieng;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.Lieng.LiengKit;

namespace Platform.GameHost.Tests.Lieng;

/// <summary>
/// Liêng on the generation-B wire (Hitclub, Go88; docs/cong/go88/HOP-DONG-LIENG.md), behind the table seams: the frames its page reads —
/// the rows of a 700, the bare 701 and the named <c>fP</c> of a round nobody bet in — and the two echoes of its page answered with nothing
/// (§10.2, L-L1): R1, "not your turn" to a seat whose own bet was taken since it was last given the turn; R2, a call with nothing to call
/// from the seat in turn. Everything else is refused as on Sunwin's wire, where R1 and R2 are off. The seats of LiengGameTests: 1001 at
/// seat 0 with 1,000 chips and Q♦ K♦ A♦, 1002 at seat 2 with 500 and 7♠ 7♣ 7♥, 1003 at seat 4 with 300 and 2♣ 5♥ 9♠; stake 100.
/// </summary>
public sealed class LiengGenerationBTests
{
    private const long Stake = 100;
    private const TableWireKind GenerationB = TableWireKind.GenerationB;

    private static readonly int[] Ace = H("Q♦ K♦ A♦");
    private static readonly int[] Triple = H("7♠ 7♣ 7♥");
    private static readonly int[] Six = H("2♣ 5♥ 9♠");

    private static readonly DealRequest Request = new DealRequest([new(0, 1001), new(2, 1002), new(4, 1003)], Stake, Memory: null) { Chips = [1_000, 500, 300] };

    private static readonly DealRequest TwoSeats = new DealRequest([new(0, 1001), new(2, 1002)], Stake, Memory: null) { Chips = [1_000, 500] };

    /// <summary>The squeeze is over and the betting open: <paramref name="first"/> (an index of the request's seats) to act.</summary>
    private static RoundStep.Moved Opened(TableWireKind wire, int gameId = LiengVariants.ThreeBettingRoundsGameId, DealRequest? request = null, int first = 1)
    {
        var dealt = request ?? Request;
        int[][] hands = dealt.Seats.Length == 2 ? [Ace, Triple] : [Ace, Triple, Six];
        var begun = Assert.IsType<RoundStep.Moved>(new LiengGame(gameId, wire).Deal(dealt, Dealing(hands, first)).Begin());
        return Assert.IsType<RoundStep.Moved>(begun.Next.Elapsed(Token(begun)));
    }

    private static ClockToken Token(RoundStep.Moved step) => Assert.IsType<ClockRequest.For>(step.Clock).Token;

    private static RoundStep Say(RoundStep.Moved step, int seat, long command, JsonObject? body = null) =>
        step.Next.Handle(seat, command, body ?? new JsonObject { ["cmd"] = command });

    private static RoundStep.Moved Move(RoundStep.Moved step, int seat, long command, JsonObject? body = null) =>
        Assert.IsType<RoundStep.Moved>(Say(step, seat, command, body));

    private static string Refusal(RoundStep.Moved step, int seat, long command, JsonObject? body = null) =>
        Assert.IsType<RoundStep.Refused>(Say(step, seat, command, body)).Words;

    private static JsonObject Raise(long extra) => new() { ["cmd"] = LiengWire.Raise, ["b"] = extra };

    private static string Told(Narration told) => told switch
    {
        Narration.Public spoken => Text(spoken.Frame.ToWire()),
        Narration.Private spoken => $"seat {spoken.Frame.Seat}: " + Text(spoken.Frame.ToWire()),
        Narration.Undealt spoken => "undealt: " + Text(spoken.Frame.ToWire()),
        _ => throw new Xunit.Sdk.XunitException($"Liêng never tells {told.GetType().Name}."),
    };

    [Fact]
    public void The_deal_tells_every_seat_a_row_of_each_seat_dealt_in()
    {
        var begun = Assert.IsType<RoundStep.Moved>(new LiengGame(LiengVariants.ThreeBettingRoundsGameId, GenerationB).Deal(Request, Dealing([Ace, Triple, Six], 1)).Begin());
        const string Rows = ""","lpi":["1001","1002","1003"],"ps":[{"uid":"1001","pi":true},{"uid":"1002","pi":true},{"uid":"1003","pi":true}]}]""";
        Assert.Equal(
        [
            """seat 0: [5,{"cmd":700,"cs":[46,50,2]""" + Rows,
            """seat 2: [5,{"cmd":700,"cs":[24,25,27]""" + Rows,
            """seat 4: [5,{"cmd":700,"cs":[5,19,32]""" + Rows,
            """undealt: [5,{"cmd":700,"cs":[]""" + Rows,
        ], begun.Tell.Select(Told));
    }

    [Fact]
    public void A_round_nobody_can_bet_in_is_told_a_bare_701_and_its_702_names_the_first_seat_dealt_in()
    {
        var request = new DealRequest([new(1, 2001), new(3, 2002)], Stake, Memory: null) { Chips = [100, 100] };
        var begun = Assert.IsType<RoundStep.Moved>(new LiengGame(LiengVariants.ThreeBettingRoundsGameId, GenerationB).Deal(request, Dealing([Six, Ace], first: 1)).Begin());
        var ended = Assert.IsType<RoundStep.Moved>(begun.Next.Elapsed(Token(begun)));

        // The bare 701 first — the page turns its own cards up —, then the 702 after the settlement: fP is 2001, the first of lpi (not
        // the seat that would have bet first, nor the winner), a check with its ante, its result row; and no row of ps is it.
        Assert.Equal(["""[5,{"cmd":701}]"""], ended.Tell.Select(Told));
        var result = ended.Finished!.Result.Tell([new SeatPayout(1, -100, 0, Chips: 0), new SeatPayout(3, 98, 0, Chips: 198)]);
        Assert.Equal(
            """[5,{"cmd":702,"fP":{"uid":"2001","pS":3,"cb":100,"m":0,"mX":-100,"iw":false,"rM":0,"rh":6,"cs":[5,19,32]},"ps":["""
            + """{"uid":"2002","m":198,"mX":98,"iw":true,"rM":198,"rh":11,"cs":[46,50,2]}],"pots":[{"id":0,"m":200,"uid":"2002"}]}]""",
            Text(result.ToWire()));
    }

    [Fact]
    public void A_round_with_a_move_is_told_no_bare_701_and_its_702_names_the_last_move_marking_each_row()
    {
        var raised = Move(Opened(GenerationB, LiengVariants.OneBettingRoundGameId), 2, LiengWire.Raise, Raise(100));
        var ended = Move(Move(raised, 4, LiengWire.Fold), 0, LiengWire.Fold);
        Assert.Empty(ended.Tell);
        var result = ended.Finished!.Result.Tell([new SeatPayout(0, -100, 1, Chips: 900), new SeatPayout(2, 196, 1, Chips: 696), new SeatPayout(4, -100, 1, Chips: 200)]);
        Assert.Equal(
            """[5,{"cmd":702,"fP":{"uid":"1001","pS":1,"cb":100,"m":900,"mX":-100,"iw":false,"rM":901},"ps":"""
            + """[{"uid":"1002","m":696,"mX":196,"iw":true,"rM":697},{"uid":"1003","m":200,"mX":-100,"iw":false,"rM":201}],"pots":"""
            + """[{"id":0,"m":400,"uid":"1002"}]}]""",
            Text(result.ToWire()));
    }

    [Theory]
    [InlineData(LiengWire.Check)]
    [InlineData(LiengWire.Fold)]
    public void R1_the_second_copy_of_a_bet_already_taken_is_answered_with_nothing(long command)
    {
        // 1002 checks — or folds — and the turn goes to 1003; its page's second copy of the same command reads nothing.
        var first = Move(Opened(GenerationB), 2, command);
        Assert.IsType<RoundStep.Unchanged>(Say(first, 2, command));

        // On Sunwin's wire the same second copy reads "not your turn", as it always did.
        var sunwin = Move(Opened(TableWireKind.Sunwin), 2, command);
        Assert.Equal(LiengWords.NotYourTurn, Refusal(sunwin, 2, command));
    }

    [Fact]
    public void R1_marks_only_the_seat_whose_bet_was_taken_and_every_other_refusal_is_told()
    {
        var checkedBy1002 = Move(Opened(GenerationB), 2, LiengWire.Check);

        // 1001 bet nothing yet: its command out of turn is refused with its words.
        Assert.Equal(LiengWords.NotYourTurn, Refusal(checkedBy1002, 0, LiengWire.Call));

        // 1002 carries the mark, and still reads every refusal but "not your turn": a raise of no amount, cards it does not hold.
        Assert.Equal(LiengWords.BadRaise, Refusal(checkedBy1002, 2, LiengWire.Raise, new JsonObject { ["b"] = -1 }));
        Assert.Equal(LiengWords.BadShow, Refusal(checkedBy1002, 2, LiengWire.Show, new JsonObject { ["cs"] = new JsonArray(JsonValue.Create((long)C("A♦"))) }));
        Assert.Equal(LiengWords.BadCommand, Refusal(checkedBy1002, 2, 253));
    }

    [Fact]
    public void R1_the_turn_given_again_clears_the_mark_so_a_late_command_after_the_machines_move_is_told_not_your_turn()
    {
        // 2005: 1002 checks (its mark), 1003 and 1001 check — the betting round closes, the next opens at 1002: the mark is gone.
        var reopened = Move(Move(Move(Opened(GenerationB), 2, LiengWire.Check), 4, LiengWire.Check), 0, LiengWire.Check);
        Assert.Equal(2, Assert.IsType<ClockRequest.For>(reopened.Clock).Seat);

        // Its time runs out: the machine checks for it — and marks nothing. Its page's late check is told "not your turn".
        var machine = Assert.IsType<RoundStep.Moved>(reopened.Next.Elapsed(Token(reopened)));
        Assert.Equal(2, machine.MachineMoveFor);
        Assert.Equal(LiengWords.NotYourTurn, Refusal(machine, 2, LiengWire.Check));
    }

    [Fact]
    public void R1_a_round_starts_with_no_mark_and_a_page_that_came_back_has_its_first_command_of_its_turn_taken()
    {
        // A new round: nobody's bet was taken — a command out of turn is told "not your turn".
        var opened = Opened(GenerationB);
        Assert.Equal(LiengWords.NotYourTurn, Refusal(opened, 4, LiengWire.Check));

        // 1002 checks (its mark), its page comes back on a new socket — which changes nothing of the round —, the betting round closes and
        // the next opens at 1002: its first command is taken.
        var checkedBy1002 = Move(opened, 2, LiengWire.Check);
        var table = LiengTables.Of(
            Stake,
            TablePhase.Playing,
            LiengTables.Seat(1001, 0, main: 1, chips: 1_000, dealt: true),
            LiengTables.Seat(1002, 2, main: 1, chips: 500, dealt: true),
            LiengTables.Seat(1003, 4, main: 1, chips: 300, dealt: true)) with { Wire = GenerationB };
        Assert.Contains("\"re\":true", Text(checkedBy1002.Next.ViewOf(2, table, TimeSpan.FromSeconds(5)).ToWire()), StringComparison.Ordinal);
        var reopened = Move(Move(checkedBy1002, 4, LiengWire.Check), 0, LiengWire.Check);
        var taken = Move(reopened, 2, LiengWire.Check);
        Assert.Equal("""[5,{"cmd":701,"fP":{"uid":"1002","pS":3,"cb":100,"m":400},"tP":{"uid":"1003"},"mb":100}]""", Told(Assert.Single(taken.Tell)));
    }

    [Fact]
    public void R2_the_second_copy_of_a_call_that_closed_a_betting_round_spends_nothing_of_the_next_one_opening_at_that_seat()
    {
        // Two seats, 2005, 1001 first: it checks, 1002 raises, 1001 calls — twice, its page's automatic box — and the call closes the
        // betting round; the next opens at 1001, its bet the table's.
        var raised = Move(Move(Opened(GenerationB, request: TwoSeats, first: 0), 0, LiengWire.Check), 2, LiengWire.Raise, Raise(100));
        var called = Move(raised, 0, LiengWire.Call);
        Assert.Equal("""[5,{"cmd":701,"fP":{"uid":"1001","pS":2,"cb":200,"m":800},"tP":{"uid":"1001"},"mb":200}]""", Told(Assert.Single(called.Tell)));

        // The second copy: nothing — the turn and its clock stay 1001's, and 1001 decides the new betting round itself.
        Assert.IsType<RoundStep.Unchanged>(Say(called, 0, LiengWire.Call));
        var raisedAgain = Move(called, 0, LiengWire.Raise, Raise(100));
        Assert.Equal("""[5,{"cmd":701,"fP":{"uid":"1001","pS":4,"cb":300,"m":700},"tP":{"uid":"1002"},"mb":300}]""", Told(Assert.Single(raisedAgain.Tell)));

        // On Sunwin's wire a call with nothing to call is a check: the copy spends 1001's turn.
        var sunwin = Move(Move(Move(Opened(TableWireKind.Sunwin, request: TwoSeats, first: 0), 0, LiengWire.Check), 2, LiengWire.Raise, Raise(100)), 0, LiengWire.Call);
        Assert.Equal("""[5,{"cmd":701,"fP":{"uid":"1001","pS":3,"cb":200,"m":800},"tP":{"uid":"1002"},"mb":200}]""", Told(Assert.Single(Move(sunwin, 0, LiengWire.Call).Tell)));
    }

    [Fact]
    public void R2_a_call_with_something_to_call_is_a_call()
    {
        // 1002 raises: 1003 folds, and 1001 — below the table's bet — calls: its first command of the turn, taken as a call.
        var raised = Move(Move(Opened(GenerationB), 2, LiengWire.Raise, Raise(100)), 4, LiengWire.Fold);
        var called = Move(raised, 0, LiengWire.Call);
        Assert.Equal("""[5,{"cmd":701,"fP":{"uid":"1001","pS":2,"cb":200,"m":800},"tP":{"uid":"1002"},"mb":200}]""", Told(Assert.Single(called.Tell)));
    }
}
