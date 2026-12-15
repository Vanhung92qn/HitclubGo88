using System.Text.Json.Nodes;
using Games.Poker;
using Platform.GameHost.Games.Poker;
using Platform.GameHost.Tables;
using Platform.Protocol.Poker;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.Poker.PokerKit;

namespace Platform.GameHost.Tests.Poker;

/// <summary>
/// Poker behind the table seams (seam 2, revision 5; docs/THIET-KE-POKER.md §4): what it states of its tables, and rounds
/// played through <see cref="ITableGame"/> and <see cref="ITableRound"/> alone — the frames it tells, each written out here
/// as the contract spells it (docs/HOP-DONG-POKER.md §4, §7), the clocks it asks for, its refusals, its end and its record.
/// Three seats: 1001 at seat 0 with 10,000 chips and A♠ A♥, 1002 at seat 2 with 5,000 and K♠ K♥, 1003 at seat 4 with 3,000
/// and 7♣ 2♦; the board A♦ K♦ 7♥ 3♣ 9♠; stake 100 (the small blind; the big blind 200); the button on seat 0 — 1002 the
/// small blind, 1003 the big blind, 1001 first to act.
/// </summary>
public sealed class PokerGameTests
{
    private const long Stake = 100;

    private static readonly int[] Aces = H("A♠ A♥");
    private static readonly int[] Kings = H("K♠ K♥");
    private static readonly int[] Sevens = H("7♣ 2♦");
    private static readonly int[] Board = H("A♦ K♦ 7♥ 3♣ 9♠");

    private static readonly DealRequest Request = new DealRequest([new(0, 1001), new(2, 1002), new(4, 1003)], Stake, Memory: null) { Chips = [10_000, 5_000, 3_000] };

    private static RoundStep.Moved Begun(DealRequest? request = null) =>
        Assert.IsType<RoundStep.Moved>(new PokerGame(TableWireKind.Sunwin).Deal(request ?? Request, Dealing([Aces, Kings, Sevens], Board, button: 0)).Begin());

    private static ClockToken Token(RoundStep.Moved step) => Assert.IsType<ClockRequest.For>(step.Clock).Token;

    private static (int? Seat, TimeSpan After) Clock(RoundStep.Moved step) =>
        Assert.IsType<ClockRequest.For>(step.Clock) is var clock ? (clock.Seat, clock.After) : default;

    private static RoundStep.Moved Move(RoundStep.Moved step, int seat, long command, JsonObject? body = null) =>
        Assert.IsType<RoundStep.Moved>(step.Next.Handle(seat, command, body ?? new JsonObject { ["cmd"] = command }));

    private static string Refusal(RoundStep.Moved step, int seat, long command, JsonObject? body = null) =>
        Assert.IsType<RoundStep.Refused>(step.Next.Handle(seat, command, body ?? new JsonObject { ["cmd"] = command })).Words;

    private static JsonObject Raise(long extra) => new() { ["cmd"] = PokerWire.Raise, ["b"] = extra };

    private static string Told(Narration told) => told switch
    {
        Narration.Public spoken => Text(spoken.Frame.ToWire()),
        Narration.Private spoken => $"seat {spoken.Frame.Seat}: " + Text(spoken.Frame.ToWire()),
        Narration.Undealt spoken => "undealt: " + Text(spoken.Frame.ToWire()),
        _ => throw new Xunit.Sdk.XunitException($"Poker never tells {told.GetType().Name}."),
    };

    /// <summary>The flop, 1002 to act: 1001 raised 300 above the big blind, 1002 called, 1003 folded.</summary>
    private static RoundStep.Moved Flop() => Move(Move(Move(Begun(), 0, PokerWire.Raise, Raise(300)), 2, PokerWire.Call), 4, PokerWire.Fold);

    [Fact]
    public void Its_tables_are_the_owners_decisions()
    {
        var game = new PokerGame(TableWireKind.Sunwin);
        var rules = game.Rules;

        Assert.Equal(6, game.GameId);
        Assert.Equal([5, 9], rules.TableSizes);
        Assert.Equal([100L, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000], rules.Stakes);
        Assert.Equal(2, rules.MinimumPlayers);
        Assert.Equal(new StartPolicy.ReadyThenCountdown(754, TimeSpan.FromSeconds(15)), rules.Start);
        Assert.Equal((1, 200), (rules.RulesVersion, rules.RakeBasisPoints));
        Assert.Equal(TimeSpan.FromSeconds(7), rules.ResultDisplay);
        Assert.Equal(TableListing.EveryTable, rules.Listing);
        Assert.Equal(new BuyInRules(LeastStakes: 40, MostStakes: 200, DealtFromStakes: 2), rules.BuyIn);
        Assert.Equal([757L, 758, 759, 760], game.RoomCommands.Order());
        Assert.Throws<NotSupportedException>(() => game.HoldFor(Stake, 3));
    }

    [Fact]
    public void The_button_passes_to_the_next_seat_dealt_in_and_the_blinds_follow_it()
    {
        var game = new PokerGame(TableWireKind.Sunwin);
        Assert.Equal("""{"previousButton":null}""", game.ParametersOf(Request));
        Assert.Equal("""{"previousButton":0}""", game.ParametersOf(Request with { Memory = new PokerMemory(0) }));
        Assert.Throws<ArgumentException>(() => game.ParametersOf(Request with { Memory = "a round was dealt here" }));

        // After the button on seat 0, it is seat 2's — and nothing is drawn for it: the script holds the shuffle's answers
        // alone. Seat 4 the small blind, seat 0 the big blind, seat 2 first to act.
        var begun = Assert.IsType<RoundStep.Moved>(game.Deal(Request with { Memory = new PokerMemory(0) }, Dealing([Aces, Kings, Sevens], Board)).Begin());
        Assert.Equal(
            """undealt: [5,{"cmd":750,"cs":[],"lpi":["1001","1002","1003"],"tP":{"uid":"1002"},"D":"1002","sb":{"uid":"1003"},"bb":{"uid":"1001"}}]""",
            Told(begun.Tell[^1]));

        // After seat 4 — the last — around the table to seat 0; after a seat nobody sits at, the next one dealt in.
        Assert.Contains("\"D\":\"1001\"", Told(Deal(new PokerMemory(4)).Tell[^1]), StringComparison.Ordinal);
        Assert.Contains("\"D\":\"1003\"", Told(Deal(new PokerMemory(3)).Tell[^1]), StringComparison.Ordinal);

        // Heads-up the button is the small blind and acts first before the flop.
        var two = new DealRequest([new(1, 2001), new(3, 2002)], Stake, new PokerMemory(1)) { Chips = [1_000, 600] };
        var headsUp = Assert.IsType<RoundStep.Moved>(game.Deal(two, Dealing([Aces, Kings], Board)).Begin());
        Assert.Equal(
            """undealt: [5,{"cmd":750,"cs":[],"lpi":["2001","2002"],"tP":{"uid":"2002"},"D":"2002","sb":{"uid":"2002"},"bb":{"uid":"2001"}}]""",
            Told(headsUp.Tell[^1]));

        static RoundStep.Moved Deal(PokerMemory memory) =>
            Assert.IsType<RoundStep.Moved>(new PokerGame(TableWireKind.Sunwin).Deal(Request with { Memory = memory }, Dealing([Aces, Kings, Sevens], Board)).Begin());
    }

    [Fact]
    public void The_deal_tells_each_seat_its_own_two_cards_and_the_seats_that_watch_the_deal_with_none()
    {
        var begun = Begun();

        Assert.Equal(
        [
            """seat 0: [5,{"cmd":750,"cs":[0,3],"lpi":["1001","1002","1003"],"tP":{"uid":"1001"},"D":"1001","sb":{"uid":"1002"},"bb":{"uid":"1003"}}]""",
            """seat 2: [5,{"cmd":750,"cs":[48,51],"lpi":["1001","1002","1003"],"tP":{"uid":"1001"},"D":"1001","sb":{"uid":"1002"},"bb":{"uid":"1003"}}]""",
            """seat 4: [5,{"cmd":750,"cs":[25,6],"lpi":["1001","1002","1003"],"tP":{"uid":"1001"},"D":"1001","sb":{"uid":"1002"},"bb":{"uid":"1003"}}]""",
            """undealt: [5,{"cmd":750,"cs":[],"lpi":["1001","1002","1003"],"tP":{"uid":"1001"},"D":"1001","sb":{"uid":"1002"},"bb":{"uid":"1003"}}]""",
        ], begun.Tell.Select(Told));

        // No board card anywhere: a 750 has no place for one, and the five dealt stay in the round.
        Assert.All(begun.Tell, told => Assert.DoesNotContain("cmc", Told(told), StringComparison.Ordinal));

        // The first turn: the deal's animation for three seats (0.8 + 0.18 × 5 s and its slack), the 20 s bar, a margin.
        Assert.Equal((0, TimeSpan.FromMilliseconds(1_900 + 21_000)), Clock(begun));
        Assert.Null(begun.MachineMoveFor);
        Assert.Null(begun.Finished);
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Begin());
    }

    [Fact]
    public void A_move_is_told_by_a_751_the_street_that_closes_by_a_753_and_a_bad_move_is_refused_with_its_words()
    {
        var begun = Begun();

        Assert.Equal(PokerWords.NotYourTurn, Refusal(begun, 2, PokerWire.Call));
        Assert.Equal(PokerWords.MustCallOrFold, Refusal(begun, 0, PokerWire.Check));
        Assert.Equal(PokerWords.BadRaise, Refusal(begun, 0, PokerWire.Raise, Raise(99)));
        Assert.Equal(PokerWords.BadRaise, Refusal(begun, 0, PokerWire.Raise, Raise(4_801)));
        Assert.Equal(PokerWords.BadRaise, Refusal(begun, 0, PokerWire.Raise, new JsonObject { ["b"] = "300" }));
        Assert.Equal(PokerWords.BadRaise, Refusal(begun, 0, PokerWire.Raise, new JsonObject { ["b"] = 150.5 }));
        Assert.Equal(PokerWords.BadRaise, Refusal(begun, 0, PokerWire.Raise, new JsonObject()));
        Assert.Equal(PokerWords.BadCommand, Refusal(begun, 0, 709));
        Assert.Equal(PokerWords.BadCommand, Refusal(begun, 0, 253));

        // 1001 raises 300 above the big blind — the most is 4,800, what 1002 has after calling; 1002 calls; 1003 folds.
        var raised = Move(begun, 0, PokerWire.Raise, Raise(300));
        Assert.Equal("""[5,{"cmd":751,"fP":{"uid":"1001","pS":4,"cb":500,"m":9500},"tP":{"uid":"1002"},"mb":500}]""", Told(Assert.Single(raised.Tell)));
        Assert.Equal((2, TimeSpan.FromSeconds(21)), Clock(raised));

        var called = Move(raised, 2, PokerWire.Call);
        Assert.Equal("""[5,{"cmd":751,"fP":{"uid":"1002","pS":2,"cb":500,"m":4500},"tP":{"uid":"1003"},"mb":500}]""", Told(Assert.Single(called.Tell)));

        // The fold closes the street: one 753 with the fold, the flop, everything bet so far in one pot, and the first seat
        // still in after the button to act once the three cards have turned.
        var flop = Move(called, 4, PokerWire.Fold);
        Assert.Equal(
            """[5,{"cmd":753,"fP":{"uid":"1003","pS":1,"cb":200,"m":2800},"tP":{"uid":"1002"},"cmc":[2,50,27],"pots":[{"id":0,"m":1200}],"mb":0}]""",
            Told(Assert.Single(flop.Tell)));
        Assert.Equal((2, TimeSpan.FromMilliseconds(850 + 21_000)), Clock(flop));
        Assert.Equal(PokerWords.Folded, Refusal(flop, 4, PokerWire.Check));
        Assert.Null(flop.MachineMoveFor);
    }

    [Fact]
    public void A_turn_that_runs_out_is_the_machines_check_or_fold_told_as_any_move()
    {
        var flop = Flop();

        // 1002 has the street's bet (nothing): the machine checks for it.
        var checkedFor = Assert.IsType<RoundStep.Moved>(flop.Next.Elapsed(Token(flop)));
        Assert.Equal(2, checkedFor.MachineMoveFor);
        Assert.Equal("""[5,{"cmd":751,"fP":{"uid":"1002","pS":3,"cb":0,"m":4500},"tP":{"uid":"1001"},"mb":0}]""", Told(Assert.Single(checkedFor.Tell)));

        // 1001 bets 100; 1002's time runs out below the street's bet: the machine folds for it, and 1001 is left alone.
        var bet = Move(checkedFor, 0, PokerWire.Raise, Raise(100));
        Assert.Equal("""[5,{"cmd":751,"fP":{"uid":"1001","pS":4,"cb":100,"m":9400},"tP":{"uid":"1002"},"mb":100}]""", Told(Assert.Single(bet.Tell)));
        var folded = Assert.IsType<RoundStep.Moved>(bet.Next.Elapsed(Token(bet)));
        Assert.Equal(2, folded.MachineMoveFor);
        Assert.Empty(folded.Tell);
        Assert.IsType<ClockRequest.None>(folded.Clock);
        Assert.IsType<RoundStep.Unchanged>(bet.Next.Elapsed(Token(flop)));

        // One pot of 1,300, 1001's: its own 600 back with no rake, the others' 700 with 2 % — 14. No hand is shown.
        var end = folded.Finished!;
        Assert.Equal([(0, 686L, 14L), (2, -500L, 0L), (4, -200L, 0L)], end.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)));
        Assert.Equal((700L, 14L), (end.Collected, end.Rake));
        var result = end.Result.Tell([new SeatPayout(0, 686, 1, Chips: 10_686), new SeatPayout(2, -500, 1, Chips: 4_500), new SeatPayout(4, -200, 1, Chips: 2_800)]);
        Assert.Equal(
            """[5,{"cmd":752,"fP":{"uid":"1002","pS":1,"cb":0,"m":4500,"mX":-500,"rM":4501},"ps":"""
            + """[{"uid":"1001","m":10686,"mX":686,"rM":10687},{"uid":"1003","m":2800,"mX":-200,"rM":2801}],"cmc":[2,50,27],"pots":"""
            + """[{"id":0,"m":1300,"wns":["1001"]}]}]""",
            Text(result.ToWire()));
    }

    [Fact]
    public void A_showdown_ends_on_the_rivers_last_check_and_its_752_is_told_from_the_settlements_rows()
    {
        var flop = Move(Move(Move(Begun(), 0, PokerWire.Raise, Raise(300)), 2, PokerWire.Call), 4, PokerWire.Call);
        Assert.Equal(
            """[5,{"cmd":753,"fP":{"uid":"1003","pS":2,"cb":500,"m":2500},"tP":{"uid":"1002"},"cmc":[2,50,27],"pots":[{"id":0,"m":1500}],"mb":0}]""",
            Told(Assert.Single(flop.Tell)));

        var turn = Move(Move(Move(flop, 2, PokerWire.Check), 4, PokerWire.Check), 0, PokerWire.Check);
        Assert.Equal(
            """[5,{"cmd":753,"fP":{"uid":"1001","pS":3,"cb":0,"m":9500},"tP":{"uid":"1002"},"cmc":[2,50,27,9],"pots":[{"id":0,"m":1500}],"mb":0}]""",
            Told(Assert.Single(turn.Tell)));
        Assert.Equal((2, TimeSpan.FromMilliseconds(690 + 21_000)), Clock(turn));

        var river = Move(Move(Move(turn, 2, PokerWire.Check), 4, PokerWire.Check), 0, PokerWire.Check);
        Assert.Contains("\"cmc\":[2,50,27,9,32]", Told(Assert.Single(river.Tell)), StringComparison.Ordinal);

        // The last check ends the round: nothing is told by the step itself — the 752 goes after the settlement.
        var ended = Move(Move(Move(river, 2, PokerWire.Check), 4, PokerWire.Check), 0, PokerWire.Check);
        Assert.Empty(ended.Tell);
        Assert.IsType<ClockRequest.None>(ended.Clock);
        var end = ended.Finished!;

        // Three aces beat three kings: the pot of 1,500 is 1001's, the rake 2 % of the 1,000 it took from the others.
        Assert.Equal([(0, 980L, 20L), (2, -500L, 0L), (4, -500L, 0L)], end.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)));
        Assert.Equal((1_000L, 20L), (end.Collected, end.Rake));
        Assert.Equal(TimeSpan.FromMilliseconds(8_500), end.ResultPhase);
        Assert.Equal(new PokerMemory(0), end.Memory);

        // The record plays the round again to the same end.
        Assert.Equal(PokerRoundTranscript.Format, end.Record.Format);
        var replayed = PokerRoundTranscript.Decode(end.Record.Bytes.Span).Replay().Outcome!;
        Assert.Equal(end.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)), replayed.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)));

        // The settlement wrote each seat's chips after it and the main balance its lock read: m, mX and rM are those. Every
        // hand of the showdown is shown: its label, its two cards, the five it is made of.
        var result = end.Result.Tell([new SeatPayout(0, 980, 9_000, Chips: 10_980), new SeatPayout(2, -500, 9_500, Chips: 4_500), new SeatPayout(4, -500, 9_700, Chips: 2_500)]);
        Assert.Equal(
            """[5,{"cmd":752,"fP":{"uid":"1001","pS":3,"cb":0,"m":10980,"mX":980,"rM":19980,"rh":3,"cs":[0,3],"ph":[0,3,2,50,32]},"ps":"""
            + """[{"uid":"1002","m":4500,"mX":-500,"rM":14000,"rh":3,"cs":[48,51],"ph":[48,51,2,50,32]},"""
            + """{"uid":"1003","m":2500,"mX":-500,"rM":12200,"rh":1,"cs":[25,6],"ph":[25,2,50,27,32]}],"cmc":[2,50,27,9,32],"pots":"""
            + """[{"id":0,"m":1500,"wns":["1001"]}]}]""",
            Text(result.ToWire()));
    }

    [Fact]
    public void When_nobody_can_bet_the_board_runs_out_street_by_street_with_nobody_to_act()
    {
        // Heads-up: 2001 (1,000 chips) has the button and the small blind; 2002 (600) the big blind, which puts all in.
        var request = new DealRequest([new(1, 2001), new(3, 2002)], Stake, Memory: null) { Chips = [1_000, 600] };
        var board = H("2♣ 7♦ 9♠ J♥ 4♣");
        var begun = Assert.IsType<RoundStep.Moved>(new PokerGame(TableWireKind.Sunwin).Deal(request, Dealing([Aces, Kings], board, button: 0)).Begin());
        Assert.Equal(
            """seat 1: [5,{"cmd":750,"cs":[0,3],"lpi":["2001","2002"],"tP":{"uid":"2001"},"D":"2001","sb":{"uid":"2001"},"bb":{"uid":"2002"}}]""",
            Told(begun.Tell[0]));

        var limped = Move(begun, 1, PokerWire.Call);
        Assert.Equal("""[5,{"cmd":751,"fP":{"uid":"2001","pS":2,"cb":200,"m":800},"tP":{"uid":"2002"},"mb":200}]""", Told(Assert.Single(limped.Tell)));
        var allIn = Move(limped, 3, PokerWire.Raise, Raise(400));
        Assert.Equal("""[5,{"cmd":751,"fP":{"uid":"2002","pS":5,"cb":600,"m":0},"tP":{"uid":"2001"},"mb":600}]""", Told(Assert.Single(allIn.Tell)));

        // The call: the flop comes with it and nobody to act — a clock of the whole table turns the rest.
        var flop = Move(allIn, 1, PokerWire.Call);
        Assert.Equal(
            """[5,{"cmd":753,"fP":{"uid":"2001","pS":2,"cb":600,"m":400},"cmc":[5,26,32],"pots":[{"id":0,"m":1200}],"mb":0}]""",
            Told(Assert.Single(flop.Tell)));
        Assert.Equal((null, TimeSpan.FromMilliseconds(850 + 1_500)), Clock(flop));
        Assert.Equal(PokerWords.NotBetting, Refusal(flop, 1, PokerWire.Check));
        Assert.Equal(PokerWords.NotBetting, Refusal(flop, 3, PokerWire.Fold));

        var turn = Assert.IsType<RoundStep.Moved>(flop.Next.Elapsed(Token(flop)));
        Assert.Equal("""[5,{"cmd":753,"cmc":[5,26,32,43],"pots":[{"id":0,"m":1200}],"mb":0}]""", Told(Assert.Single(turn.Tell)));
        Assert.Equal((null, TimeSpan.FromMilliseconds(690 + 1_500)), Clock(turn));
        Assert.Null(turn.MachineMoveFor);
        var river = Assert.IsType<RoundStep.Moved>(turn.Next.Elapsed(Token(turn)));
        Assert.Equal("""[5,{"cmd":753,"cmc":[5,26,32,43,13],"pots":[{"id":0,"m":1200}],"mb":0}]""", Told(Assert.Single(river.Tell)));

        // After the river the hands are shown: no fP, the two hands in the 752.
        var ended = Assert.IsType<RoundStep.Moved>(river.Next.Elapsed(Token(river)));
        Assert.Empty(ended.Tell);
        Assert.Null(ended.MachineMoveFor);
        var end = ended.Finished!;
        Assert.Equal([(1, 588L, 12L), (3, -600L, 0L)], end.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)));
        var result = end.Result.Tell([new SeatPayout(1, 588, 0, Chips: 1_588), new SeatPayout(3, -600, 0, Chips: 0)]);
        Assert.Equal(
            """[5,{"cmd":752,"ps":[{"uid":"2001","m":1588,"mX":588,"rM":1588,"rh":1,"cs":[0,3],"ph":[0,3,26,32,43]},"""
            + """{"uid":"2002","m":0,"mX":-600,"rM":0,"rh":1,"cs":[48,51],"ph":[48,51,26,32,43]}],"cmc":[5,26,32,43,13],"pots":[{"id":0,"m":1200,"wns":["2001"]}]}]""",
            Text(result.ToWire()));
    }

    [Fact]
    public void A_seat_of_the_deal_may_not_leave_and_comes_back_to_its_own_cards_the_board_and_everybodys_bets()
    {
        var bet = Move(Flop(), 2, PokerWire.Raise, Raise(200));
        Assert.False(bet.Next.MayLeave(0));
        Assert.False(bet.Next.MayLeave(4));
        Assert.True(bet.Next.MayLeave(1));

        var table = PokerTables.Of(
            Stake,
            TablePhase.Playing,
            PokerTables.Seat(1001, 0, main: 5_000, chips: 10_000, dealt: true, owner: true),
            PokerTables.Seat(1004, 1, main: 2_000, chips: 0),
            PokerTables.Seat(1002, 2, main: 7_000, chips: 5_000, dealt: true),
            PokerTables.Seat(1003, 4, main: 0, chips: 3_000, dealt: true));

        // 1001 comes back with 15.4 s of its clock left: its bar has 14.4 s — the margin is the server's. The board of the
        // flop, the marks as strings, the street's bets, the pot of the street before, its own two cards and nobody else's.
        var view = bet.Next.ViewOf(0, table, TimeSpan.FromMilliseconds(15_400));
        Assert.Equal(0, view.Seat);
        Assert.Equal(
            """[5,{"cmd":202,"b":100,"gS":4,"rmT":14400,"aid":1,"Mu":5,"hpwd":false,"tfeg":7000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"player1001","m":9500,"C":true,"a":"https://cdn.example/avatar/1001.png","r":false,"pid":0,"As":{},"rM":15000,"pS":6,"cb":0,"pi":true,"cs":[0,3]},"""
            + """{"uid":"1004","sit":1,"dn":"player1004","m":0,"C":false,"a":"https://cdn.example/avatar/1004.png","r":false,"pid":0,"As":{},"rM":2000,"pS":0,"cb":0,"pi":false},"""
            + """{"uid":"1002","sit":2,"dn":"player1002","m":4300,"C":false,"a":"https://cdn.example/avatar/1002.png","r":false,"pid":0,"As":{},"rM":12000,"pS":4,"cb":200,"pi":true},"""
            + """{"uid":"1003","sit":4,"dn":"player1003","m":2800,"C":false,"a":"https://cdn.example/avatar/1003.png","r":false,"pid":0,"As":{},"rM":3000,"pS":1,"cb":0,"pi":true}],"mMBI":"""
            + """4000,"MMBI":20000,"cmc":[2,50,27],"D":"1001","sb":"1002","bb":"1003","mb":200,"pots":[{"id":0,"m":1200}],"re":1}]""",
            Text(view.ToWire()));

        // 1002 comes back off its turn: its own cards, nobody else's, no card of a street to come, and the bar of 1001's turn.
        var other = Text(bet.Next.ViewOf(2, table, TimeSpan.FromSeconds(21)).ToWire());
        Assert.Contains("\"rmT\":20000", other, StringComparison.Ordinal);
        Assert.Contains("\"cs\":[48,51]", other, StringComparison.Ordinal);
        Assert.DoesNotContain("\"cs\":[0,3]", other, StringComparison.Ordinal);
        Assert.DoesNotContain("\"cs\":[25,6]", other, StringComparison.Ordinal);
        Assert.Contains("\"cmc\":[2,50,27]", other, StringComparison.Ordinal);
    }

    [Fact]
    public void A_seat_that_comes_back_while_the_board_runs_out_has_no_bar_to_run()
    {
        var request = new DealRequest([new(1, 2001), new(3, 2002)], Stake, Memory: null) { Chips = [1_000, 600] };
        var begun = Assert.IsType<RoundStep.Moved>(new PokerGame(TableWireKind.Sunwin).Deal(request, Dealing([Aces, Kings], H("2♣ 7♦ 9♠ J♥ 4♣"), button: 0)).Begin());
        var flop = Move(Move(Move(begun, 1, PokerWire.Call), 3, PokerWire.Raise, Raise(400)), 1, PokerWire.Call);
        var table = PokerTables.Of(
            Stake,
            TablePhase.Playing,
            PokerTables.Seat(2001, 1, main: 1, chips: 1_000, dealt: true),
            PokerTables.Seat(2002, 3, main: 1, chips: 600, dealt: true));

        var view = Body(flop.Next.ViewOf(3, table, TimeSpan.FromSeconds(2)).ToWire());
        Assert.Equal(0, (long)view["rmT"]!);
        Assert.DoesNotContain(view["ps"]!.AsArray(), row => (long)row!["pS"]! == 6);
        Assert.Equal(Kings.Select(card => (long)card), view["ps"]![1]!["cs"]!.AsArray().Select(card => (long)card!));
        Assert.Equal([5L, 26, 32], view["cmc"]!.AsArray().Select(card => (long)card!));
    }

    [Fact]
    public void The_tables_snapshot_draws_chips_and_the_main_balance_with_them_and_a_round_with_nothing_of_it()
    {
        var game = new PokerGame(TableWireKind.Sunwin);

        // Waiting: m the chips, rM the main balance and the chips, gS 1, the countdown's rmT, the buy-in's bounds.
        var waiting = new TableSnapshot(
            Stake,
            TablePhase.Waiting,
            Seats: 9,
            ResultMilliseconds: 7_000,
            [PokerTables.Seat(1001, 0, main: 5_000, chips: 10_000, owner: true, ready: true), PokerTables.Seat(1002, 3, main: 900, chips: 0)],
            CountdownMilliseconds: 12_345);
        Assert.Equal(
            """[5,{"cmd":202,"b":100,"gS":1,"rmT":12345,"aid":1,"Mu":9,"hpwd":false,"tfeg":7000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"player1001","m":10000,"C":true,"a":"https://cdn.example/avatar/1001.png","r":true,"pid":0,"As":{},"rM":15000,"pS":0,"cb":0,"pi":false},"""
            + """{"uid":"1002","sit":3,"dn":"player1002","m":0,"C":false,"a":"https://cdn.example/avatar/1002.png","r":false,"pid":0,"As":{},"rM":900,"pS":0,"cb":0,"pi":false}],"mMBI":"""
            + """4000,"MMBI":20000}]""",
            Text(game.Snapshot(waiting)));

        // Playing, for a page that only watches (§4.3): gS 4, each seat dealt in at its chips of the deal with no bet — and
        // no board, no marks, no pots, nobody's cards.
        var playing = Body(game.Snapshot(PokerTables.Of(
            500,
            TablePhase.Playing,
            PokerTables.Seat(1001, 0, main: 1, chips: 60_000, dealt: true),
            PokerTables.Seat(1002, 1, main: 1, chips: 0),
            PokerTables.Seat(1003, 2, main: 1, chips: 20_000, dealt: true))));
        Assert.Equal((4L, 20_000L, 100_000L), ((long)playing["gS"]!, (long)playing["mMBI"]!, (long)playing["MMBI"]!));
        foreach (var absent in new[] { "cmc", "D", "sb", "bb", "mb", "pots", "re" })
        {
            Assert.Null(playing[absent]);
        }

        Assert.Equal(
            [(60_000L, 0L, true), (0L, 0L, false), (20_000L, 0L, true)],
            playing["ps"]!.AsArray().Select(row => ((long)row!["m"]!, (long)row["cb"]!, (bool)row["pi"]!)));
        Assert.DoesNotContain(playing["ps"]!.AsArray(), row => row!["cs"] is not null);
    }

    [Fact]
    public void A_set_hand_reads_the_final_hand_with_the_whole_board_as_the_showdown_compares_it()
    {
        var game = new PokerGame(TableWireKind.Sunwin);
        var drawn = game.Draw(Request, Dealing([Aces, Kings, Sevens], Board, button: 0));

        // Three aces over three kings over a pair: the strengths order as the showdown does.
        Assert.True(game.Strength(drawn, 0) > game.Strength(drawn, 2));
        Assert.True(game.Strength(drawn, 2) > game.Strength(drawn, 4));
        Assert.All([0, 2, 4], seat => Assert.InRange(game.Strength(drawn, seat), 0, (1L << 53) - 1));
        Assert.Equal([PokerGame.FourOfAKindHand, PokerGame.StraightFlushHand], game.NamedHands);
        Assert.False(game.Holds(drawn, 0, PokerGame.FourOfAKindHand));

        // The board makes four aces for 1001, and for 1002 a straight of four spades — no straight flush.
        var made = game.Draw(Request, Dealing([Aces, H("K♠ Q♠"), Sevens], H("A♦ A♣ J♠ T♠ 9♥"), button: 0));
        Assert.True(game.Holds(made, 0, PokerGame.FourOfAKindHand));
        Assert.False(game.Holds(made, 0, PokerGame.StraightFlushHand));
        Assert.False(game.Holds(made, 2, PokerGame.StraightFlushHand));
        var straight = game.Draw(Request, Dealing([Aces, H("K♠ Q♠"), Sevens], H("A♣ J♠ T♠ 9♥ 2♣"), button: 0));
        Assert.False(game.Holds(straight, 2, PokerGame.StraightFlushHand));

        // A royal flush is a straight flush — and stronger than four aces of another deal.
        var royal = game.Draw(Request, Dealing([H("2♥ 3♥"), H("K♠ Q♠"), Sevens], H("A♠ J♠ T♠ 9♥ 2♣"), button: 0));
        Assert.True(game.Holds(royal, 2, PokerGame.StraightFlushHand));
        Assert.True(game.Strength(royal, 2) > game.Strength(made, 0));

        // The round of what was drawn is the round of the deal: the same frames.
        var dealt = Assert.IsType<RoundStep.Moved>(game.Deal(Request, Dealing([Aces, Kings, Sevens], Board, button: 0)).Begin());
        var steered = Assert.IsType<RoundStep.Moved>(game.Round(Request, game.Draw(Request, Dealing([Aces, Kings, Sevens], Board, button: 0))).Begin());
        Assert.Equal(dealt.Tell.Select(Told), steered.Tell.Select(Told));
    }

    [Fact]
    public void Whatever_a_seat_sends_the_round_answers_with_a_refusal_or_a_step_and_never_throws()
    {
        var hostile = new JsonNode?[] { null, "", "757", 1.5, -1, 0, 1, 100, 4_800, long.MaxValue, long.MinValue, 9_007_199_254_740_993d, true, new JsonArray(), new JsonObject(), new JsonArray(1, 2, 3) };
        var commands = new long[] { PokerWire.Raise, PokerWire.Call, PokerWire.Fold, PokerWire.Check, 0, 5, 699, 698, 709, 750, long.MaxValue };
        var random = new Random(20261029);
        var finished = 0;
        for (var round = 0; round < 300; round++)
        {
            ITableRound current = new PokerGame(TableWireKind.Sunwin).Deal(Request, new SeededDraws(round)).Begin() is RoundStep.Moved begun ? begun.Next : throw new Xunit.Sdk.XunitException("no deal");
            ClockToken? token = new ClockToken(1);
            for (var step = 0; step < 300; step++)
            {
                var body = new JsonObject { ["b"] = hostile[random.Next(hostile.Length)]?.DeepClone() };
                var answer = random.Next(6) == 0 && token is { } due
                    ? current.Elapsed(due)
                    : current.Handle(random.Next(6), commands[random.Next(commands.Length)], body);
                if (answer is RoundStep.Moved moved)
                {
                    Assert.All(moved.Tell, told => Told(told));
                    if (moved.Finished is not null)
                    {
                        finished += 1;
                        break;
                    }

                    current = moved.Next;
                    token = moved.Clock is ClockRequest.For clock ? clock.Token : token;
                }
            }
        }

        // A check that looked at no round's end proves little: most rounds end within their steps.
        Assert.True(finished > 200, $"{finished} of 300 rounds ended");
    }
}
