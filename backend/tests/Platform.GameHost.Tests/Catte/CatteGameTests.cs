using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Nodes;
using Games.Catte;
using Platform.GameHost.Games.Catte;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol;
using Platform.Protocol.Catte;
using Platform.Protocol.Tables;
using SeatResult = Platform.GameHost.Tables.SeatResult;

namespace Platform.GameHost.Tests.Catte;

/// <summary>
/// Catte behind seam 2 (contract: docs/cong/go88/HOP-DONG-CATTE.md), through the two interfaces alone: what the game states of its
/// tables, and a round as a value — what it tells for each thing the rules say happened and to whom, what it answers to anything a
/// player sends, its clocks, a seat's snapshot, and its end. The goldens are written out from the contract.
/// </summary>
public sealed class CatteGameTests
{
    private static readonly CatteGame Game = new();

    private static readonly ImmutableArray<DealtSeat> ThreePlayers = [new(0, 1001), new(1, 1002), new(2, 1003)];

    // Seat 0 (1001) leads. Round 1: K♠, A♠ wins, seat 2 lays 2♦ down. Round 2: 10♥, 3♦ down, J♥ wins. Round 3: 9♣, Q♣ wins, 4♦
    // down. Round 4: 8♠, 5♦ down, Q♠ wins — seat 2 has no trick and is shut out with two aces. Round 5: 7♥, 9♥ wins. Round 6: 2♣
    // first, A♣ beats it.
    private static readonly Deal ThreeSeats = CatteCards.DealOf(0, [(0, "Ks Jh 9c Qs 7h Ac"), (1, "As 10h Qc 8s 9h 2c"), (2, "2d 3d 4d 5d Ad Ah")]);

    private static readonly TableSnapshot ThreeAtTable = new(
        1_000,
        TablePhase.Playing,
        6,
        5_000,
        [
            new TableSeat(1001, 0, "p1", 500_000, IsOwner: true, "Avatar1", IsReady: false, Dealt: true),
            new TableSeat(1002, 1, "p2", 300_000, IsOwner: false, "Avatar2", IsReady: false, Dealt: true),
            new TableSeat(1003, 2, "p3", 250_000, IsOwner: false, "Avatar3", IsReady: false, Dealt: true),
            new TableSeat(1004, 3, "p4", 100_000, IsOwner: false, "Avatar4", IsReady: false),
        ],
        Wire: TableWireKind.GenerationB);

    private static RoundStep.Moved Begun(Deal deal, ImmutableArray<DealtSeat> seats) =>
        Assert.IsType<RoundStep.Moved>(CatteRound.Dealt(new DealRequest(seats, 1_000, Memory: null), deal, 200).Begin());

    private static RoundStep.Moved Begun() => Begun(ThreeSeats, ThreePlayers);

    private static RoundStep.Moved Moved(RoundStep.Moved from, int seat, long command, string body) =>
        Assert.IsType<RoundStep.Moved>(from.Next.Handle(seat, command, Body(command, body)));

    private static RoundStep.Moved Up(RoundStep.Moved from, int seat, int code) => Moved(from, seat, CatteWire.PlayUp, $$"""{"cs":[{{code}}]}""");

    private static RoundStep.Moved Down(RoundStep.Moved from, int seat, int code) => Moved(from, seat, CatteWire.PlayDown, $$"""{"cs":[{{code}}]}""");

    private static void Refused(RoundStep.Moved at, int seat, long command, string body, string words) =>
        Assert.Equal(words, Assert.IsType<RoundStep.Refused>(at.Next.Handle(seat, command, Body(command, body))).Words);

    // As the gateway hands a body over: the client's object with its cmd, decoded from the JSON its page sends.
    private static JsonObject Body(long command, string body)
    {
        var parsed = (JsonObject)JsonNode.Parse(body)!;
        parsed["cmd"] = command;
        return (JsonObject)WireCodec.DecodeJson(Encoding.UTF8.GetBytes(parsed.ToJsonString()))!;
    }

    // What a step tells, in order, as "<who>: <frame>".
    private static IReadOnlyList<string> Told(RoundStep.Moved step) => [.. step.Tell.Select(narration => narration switch
    {
        Narration.Public told => "all: " + FrameAssert.Json(told.Frame.ToWire()),
        Narration.Private told => $"seat {told.Frame.Seat}: " + FrameAssert.Json(told.Frame.ToWire()),
        Narration.AllExcept told => $"all but {told.Seat}: " + FrameAssert.Json(told.Frame.ToWire()),
        Narration.Undealt told => "undealt: " + FrameAssert.Json(told.Frame.ToWire()),
        _ => throw new Xunit.Sdk.XunitException("A narration of no known kind."),
    })];

    private static ClockRequest.For Turn(RoundStep.Moved step, int seat)
    {
        var clock = Assert.IsType<ClockRequest.For>(step.Clock);
        Assert.Equal((seat, CatteClock.Turn), (clock.Seat, clock.After));
        return clock;
    }

    // ---- What the game states.

    [Fact]
    public void The_game_states_its_tables_as_the_contract_writes()
    {
        Assert.Equal(603, Game.GameId);
        var rules = Game.Rules;
        Assert.Equal<IEnumerable<int>>([2, 6], rules.TableSizes);
        Assert.Equal<IEnumerable<long>>(
            [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000],
            rules.Stakes);
        Assert.Equal(2, rules.MinimumPlayers);
        Assert.IsType<StartPolicy.OwnerStarts>(rules.Start);
        Assert.Equal(1, rules.RulesVersion);
        Assert.Equal(200, rules.RakeBasisPoints);
        Assert.Equal(TimeSpan.FromSeconds(5), rules.ResultDisplay);
        Assert.Equal(TableListing.PoolsWithPlayers, rules.Listing);
        Assert.Null(rules.BuyIn);

        Assert.Equal([1803L, 1804L], Game.RoomCommands.Order());
        var commands = TableCommands.For(Game);
        Assert.Equal([5L, 102L, 106L, 1803L, 1804L], commands.Commands.Keys.Order());
        Assert.All(Game.RoomCommands, command => Assert.Equal(QueueClass.Ordered, commands.Commands[command].Queue));

        // A snapshot between rounds: the table's, with tfegTb.
        var waiting = ThreeAtTable with { Phase = TablePhase.Waiting };
        Assert.Equal(9_000L, Game.Snapshot(waiting)[1]!["tfegTb"]!.GetValue<long>());
    }

    [Fact]
    public void A_seat_is_held_for_twelve_stakes_however_many_are_dealt_in()
    {
        foreach (var stake in Game.Rules.Stakes)
        {
            for (var dealt = 2; dealt <= 6; dealt++)
            {
                Assert.Equal(12L * stake, Game.HoldFor(stake, dealt));
            }
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => Game.HoldFor(1_000, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Game.HoldFor(1_000, 7));
        Assert.Throws<ArgumentOutOfRangeException>(() => Game.HoldFor(0, 2));
    }

    [Fact]
    public void The_last_winner_leads_when_dealt_in_and_the_first_seat_is_drawn_otherwise()
    {
        var seats = ImmutableArray.Create(new DealtSeat(0, 1001), new DealtSeat(2, 1003), new DealtSeat(3, 1004));
        var remembered = new DealRequest(seats, 1_000, new LastWinner(1003));
        Assert.Equal("""{"firstSeat":2}""", Game.ParametersOf(remembered));
        var first = Assert.IsType<RoundStep.Moved>(Game.Deal(remembered, new SeededRandom(5)).Begin());
        Assert.Contains("""all: [5,{"cmd":1802,"tP":{"uid":"1003","r":0}}]""", Told(first));
        Assert.Equal(2, Assert.IsType<ClockRequest.For>(first.Clock).Seat);

        // The winner left: the seat that leads is drawn — and nothing is drawn before the deal.
        var gone = new DealRequest(seats, 1_000, new LastWinner(1002));
        Assert.Equal("""{"firstSeat":null}""", Game.ParametersOf(gone));
        Assert.Equal("""{"firstSeat":null}""", Game.ParametersOf(new DealRequest(seats, 1_000, Memory: null)));
        Assert.IsType<RoundStep.Moved>(Game.Deal(gone, new SeededRandom(5)).Begin());
    }

    // ---- A round, step by step.

    [Fact]
    public void The_deal_is_six_cards_to_each_seat_none_to_a_page_not_dealt_in_and_the_first_clock_waits_for_the_deal()
    {
        var begun = Begun();
        Assert.Equal(
            [
                """seat 0: [5,{"cmd":1800,"cs":[1,27,33,43,44,48],"lpi":["1001","1002","1003"]}]""",
                """seat 1: [5,{"cmd":1800,"cs":[0,5,28,35,39,45],"lpi":["1001","1002","1003"]}]""",
                """seat 2: [5,{"cmd":1800,"cs":[2,3,6,10,14,18],"lpi":["1001","1002","1003"]}]""",
                """undealt: [5,{"cmd":1800,"cs":[],"lpi":["1001","1002","1003"]}]""",
                """all: [5,{"cmd":1802,"tP":{"uid":"1001","r":0}}]""",
            ],
            Told(begun));
        var clock = Assert.IsType<ClockRequest.For>(begun.Clock);
        Assert.Equal((0, CatteClock.FirstTurn), (clock.Seat, clock.After));
        Assert.Equal(TimeSpan.FromSeconds(23), CatteClock.FirstTurn);
        Assert.Null(begun.MachineMoveFor);
        Assert.Null(begun.Finished);
        Assert.False(begun.Next.MayLeave(0));
        Assert.False(begun.Next.MayLeave(2));
        Assert.True(begun.Next.MayLeave(3));

        // Begin tells once.
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Begin());
    }

    [Fact]
    public void A_round_tells_each_card_to_whom_it_belongs_and_ends_on_its_settlement()
    {
        var step = Up(Begun(), 0, 48);
        Assert.Equal(["""all: [5,{"cmd":1802,"fP":{"uid":"1001","r":1,"c":48},"tP":{"uid":"1002","r":0}}]"""], Told(step));
        Turn(step, 1);

        step = Up(step, 1, 0);
        Assert.Equal(["""all: [5,{"cmd":1802,"fP":{"uid":"1002","r":1,"c":0},"tP":{"uid":"1003","r":0}}]"""], Told(step));

        // A card face down: that a card was laid to everybody else, the card to its seat alone. A♠ won the round: seat 1 leads round 2.
        step = Down(step, 2, 6);
        Assert.Equal(
            [
                """all but 2: [5,{"cmd":1802,"fP":{"uid":"1003","r":1,"c":-1},"tP":{"uid":"1002","r":1}}]""",
                """seat 2: [5,{"cmd":1802,"fP":{"uid":"1003","r":1,"c":-1,"iGC":6},"tP":{"uid":"1002","r":1}}]""",
            ],
            Told(step));
        Turn(step, 1);

        step = Up(step, 1, 39);
        step = Down(step, 2, 10);
        Assert.Equal(
            [
                """all but 2: [5,{"cmd":1802,"fP":{"uid":"1003","r":2,"c":-1},"tP":{"uid":"1001","r":1}}]""",
                """seat 2: [5,{"cmd":1802,"fP":{"uid":"1003","r":2,"c":-1,"iGC":10},"tP":{"uid":"1001","r":1}}]""",
            ],
            Told(step));
        step = Up(step, 0, 43);
        Assert.Equal(["""all: [5,{"cmd":1802,"fP":{"uid":"1001","r":2,"c":43},"tP":{"uid":"1001","r":2}}]"""], Told(step));

        step = Down(Up(Up(step, 0, 33), 1, 45), 2, 14);
        Assert.Contains("""all but 2: [5,{"cmd":1802,"fP":{"uid":"1003","r":3,"c":-1},"tP":{"uid":"1002","r":3}}]""", Told(step));
        step = Down(Up(step, 1, 28), 2, 18);

        // The card that ends round 4: seat 2 has no trick and is shut out; seat 0 won round 4 and leads round 5 ("trưng").
        step = Up(step, 0, 44);
        Assert.Equal(["""all: [5,{"cmd":1802,"fP":{"uid":"1001","r":4,"c":44},"tP":{"uid":"1001","r":4},"iDTA":["1003"]}]"""], Told(step));
        Turn(step, 0);
        Refused(step, 2, CatteWire.PlayUp, """{"cs":[2]}""", CatteWords.NotYourTurn);
        Refused(step, 0, CatteWire.PlayDown, """{"cs":[27]}""", CatteWords.NoFoldInShowRound);

        step = Up(step, 0, 27);
        Assert.Equal(["""all: [5,{"cmd":1802,"fP":{"uid":"1001","r":5,"c":27},"tP":{"uid":"1002","r":4}}]"""], Told(step));
        Refused(step, 1, CatteWire.PlayDown, """{"cs":[35]}""", CatteWords.NoFoldInShowRound);

        // The last card of round 5 is told — nobody is to play — and the round ends: round 6 is the machine's. 9♥ won round 5: seat 1
        // shows 2♣ first, A♣ beats it. Seat 1 pays 6 less its two tricks; seat 2, shut out, 8 and 2 for each of its two aces.
        var last = Up(step, 1, 35);
        Assert.Equal(["""all: [5,{"cmd":1802,"fP":{"uid":"1002","r":5,"c":35}}]"""], Told(last));
        Assert.IsType<ClockRequest.None>(last.Clock);
        var end = last.Finished!;
        Assert.Equal([new SeatResult(0, 15_680, 320), new SeatResult(1, -4_000, 0), new SeatResult(2, -12_000, 0)], end.Seats);
        Assert.Equal((16_000L, 320L), (end.Collected, end.Rake));
        Assert.Equal(TimeSpan.FromSeconds(14.5), end.ResultPhase);
        Assert.Equal(new LastWinner(1001), end.Memory);
        Assert.Equal(RoundTranscript.Format, end.Record.Format);
        Assert.Equal(
            """[5,{"cmd":1801,"fP":{"uid":"1002","c":5,"mX":-4000,"m":296000},"ps":[{"uid":"1001","c":1,"mX":15680,"m":515680},{"uid":"1003","lt":2,"mX":-12000,"m":238000}]}]""",
            FrameAssert.Json(end.Result.Tell([new SeatPayout(0, 15_680, 515_680), new SeatPayout(1, -4_000, 296_000), new SeatPayout(2, -12_000, 238_000)]).ToWire()));

        // The record is the round: replayed by the rules, it ends where the round did.
        var replayed = RoundTranscript.Decode(end.Record.Format, end.Record.Bytes.Span).Replay();
        Assert.Equal((RoundEnding.Showdown, 0, (int?)1), (replayed.Outcome!.Ending, replayed.Outcome.WinnerSeat, replayed.Outcome.ShowdownLeader));

        // A round that is over takes nothing more.
        Refused(last, 0, CatteWire.PlayUp, """{"cs":[1]}""", CatteWords.RoundOver);
        Assert.IsType<RoundStep.Unchanged>(last.Next.Elapsed(new ClockToken(99)));
    }

    [Fact]
    public void Anything_but_a_card_the_rules_take_is_refused_in_the_contracts_words()
    {
        var begun = Begun();
        Refused(begun, 1, CatteWire.PlayUp, """{"cs":[0]}""", CatteWords.NotYourTurn);
        Refused(begun, 3, CatteWire.PlayUp, """{"cs":[0]}""", CatteWords.NotYourTurn);
        Refused(begun, 0, CatteWire.PlayDown, """{"cs":[48]}""", CatteWords.NoFoldToLead);
        Refused(begun, 0, CatteWire.PlayUp, """{"cs":[0]}""", CatteWords.BadCard);
        Refused(begun, 0, CatteWire.PlayUp, """{"cs":48}""", CatteWords.BadCard);
        Refused(begun, 0, CatteWire.PlayUp, """{"cs":[48,44]}""", CatteWords.BadCard);
        Refused(begun, 0, CatteWire.PlayUp, """{"cs":["48"]}""", CatteWords.BadCard);
        Refused(begun, 0, CatteWire.PlayUp, """{"cs":[60]}""", CatteWords.BadCard);
        Refused(begun, 0, CatteWire.PlayUp, """{"cs":[-1]}""", CatteWords.BadCard);
        Refused(begun, 0, CatteWire.PlayUp, """{"cs":[48.5]}""", CatteWords.BadCard);
        Refused(begun, 0, CatteWire.PlayUp, "{}", CatteWords.BadCard);
        Refused(begun, 0, 999, """{"cs":[48]}""", CatteWords.BadCard);
        Refused(begun, 0, 5, """{"cs":[48]}""", CatteWords.BadCard);

        // After the lead, face up only above the highest of its suit.
        var led = Up(begun, 0, 48);
        Refused(led, 1, CatteWire.PlayUp, """{"cs":[45]}""", CatteWords.MustBeat);
        Refused(led, 1, CatteWire.PlayUp, """{"cs":[28]}""", CatteWords.MustBeat);

        // Seat 1 may lay a card face down though it could beat (the lead's answer, Q4).
        Assert.IsType<RoundStep.Moved>(led.Next.Handle(1, CatteWire.PlayDown, Body(CatteWire.PlayDown, """{"cs":[0]}""")));
    }

    [Fact]
    public void When_the_clock_runs_out_the_machine_plays_for_the_seat_and_a_stale_clock_changes_nothing()
    {
        var begun = Begun();
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Elapsed(new ClockToken(0)));

        // Seat 0 leads: the machine plays its lowest card face up, 7♥.
        var first = Assert.IsType<RoundStep.Moved>(begun.Next.Elapsed(Assert.IsType<ClockRequest.For>(begun.Clock).Token));
        Assert.Equal(0, first.MachineMoveFor);
        Assert.Equal(["""all: [5,{"cmd":1802,"fP":{"uid":"1001","r":1,"c":27},"tP":{"uid":"1002","r":0}}]"""], Told(first));

        // Seat 1 follows: the machine lays its lowest card face down, 2♣ — told to seat 1 with the card, to the others without.
        var second = Assert.IsType<RoundStep.Moved>(first.Next.Elapsed(Turn(first, 1).Token));
        Assert.Equal(1, second.MachineMoveFor);
        Assert.Equal(
            [
                """all but 1: [5,{"cmd":1802,"fP":{"uid":"1002","r":1,"c":-1},"tP":{"uid":"1003","r":0}}]""",
                """seat 1: [5,{"cmd":1802,"fP":{"uid":"1002","r":1,"c":-1,"iGC":5},"tP":{"uid":"1003","r":0}}]""",
            ],
            Told(second));
        Assert.IsType<RoundStep.Unchanged>(second.Next.Elapsed(Assert.IsType<ClockRequest.For>(first.Clock).Token));
        Assert.IsType<RoundStep.Unchanged>(second.Next.Elapsed(Assert.IsType<ClockRequest.For>(begun.Clock).Token));

        // A move by the seat itself starts a new clock too: the machine's token of before names no turn.
        var own = Down(second, 2, 6);
        Assert.IsType<RoundStep.Unchanged>(own.Next.Elapsed(Assert.IsType<ClockRequest.For>(second.Clock).Token));
        Assert.Null(own.MachineMoveFor);
    }

    [Fact]
    public void A_seat_coming_back_sees_its_hand_and_every_card_played_as_its_page_showed_it()
    {
        // Round 2: seat 1 led 10♥, seat 2 laid 3♦ down; seat 0 is to play. K♠ of round 1 was beaten by A♠: face down on every page.
        var step = Down(Up(Down(Up(Up(Begun(), 0, 48), 1, 0), 2, 6), 1, 39), 2, 10);
        Assert.Equal(
            """[5,{"cmd":202,"b":1000,"gS":4,"rmT":7000,"aid":1,"Mu":6,"hpwd":false,"tfeg":5000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"p1","m":500000,"C":true,"a":"Avatar1","r":false,"As":{},"pi":true,"dCs":[-1],"iTn":true,"cs":[1,27,33,43,44]},"""
            + """{"uid":"1002","sit":1,"dn":"p2","m":300000,"C":false,"a":"Avatar2","r":false,"As":{},"pi":true,"dCs":[0,39]},"""
            + """{"uid":"1003","sit":2,"dn":"p3","m":250000,"C":false,"a":"Avatar3","r":false,"As":{},"pi":true,"dCs":[-1,-1]},"""
            + """{"uid":"1004","sit":3,"dn":"p4","m":100000,"C":false,"a":"Avatar4","r":false,"As":{},"pi":false}],"tfegTb":9000,"re":true}]""",
            FrameAssert.Json(step.Next.ViewOf(0, ThreeAtTable, TimeSpan.FromSeconds(10)).ToWire()));

        // The seat that laid cards down: its own hand alone, its own cards down as its page shows them.
        var other = FrameAssert.Json(step.Next.ViewOf(2, ThreeAtTable, TimeSpan.FromSeconds(1)).ToWire());
        Assert.Contains("\"dCs\":[-1,-1],\"cs\":[2,3,14,18]", other, StringComparison.Ordinal);
        Assert.Contains("\"rmT\":0,", other, StringComparison.Ordinal);
        Assert.DoesNotContain("[1,27,33,43,44]", other, StringComparison.Ordinal);
        Assert.Equal(2, step.Next.ViewOf(2, ThreeAtTable, TimeSpan.Zero).Seat);
    }

    [Fact]
    public void An_instant_win_ends_the_round_at_the_deal_and_tells_every_hand_after_the_settlement()
    {
        var two = ImmutableArray.Create(new DealtSeat(0, 1001), new DealtSeat(1, 1002));
        var deal = CatteCards.DealOf(0, [(0, "As Ks Qh Jd 9c 8c"), (1, "7s 7c 7d 7h 2s 3c")]);
        var begun = Begun(deal, two);
        Assert.Empty(begun.Tell);
        Assert.IsType<ClockRequest.None>(begun.Clock);
        var end = begun.Finished!;
        Assert.Equal([new SeatResult(0, -12_000, 0), new SeatResult(1, 11_760, 240)], end.Seats);
        Assert.Equal((12_000L, 240L), (end.Collected, end.Rake));
        Assert.Equal(TimeSpan.FromSeconds(11.5), end.ResultPhase);
        Assert.Equal(new LastWinner(1002), end.Memory);
        Assert.Equal(
            """[5,{"cmd":1801,"ps":[{"uid":"1001","cs":[0,29,33,42,47,48],"lt":1,"mX":-12000,"m":488000},{"uid":"1002","cs":[4,9,24,25,26,27],"wcr":3,"mX":11760,"m":311760}]}]""",
            FrameAssert.Json(end.Result.Tell([new SeatPayout(0, -12_000, 488_000), new SeatPayout(1, 11_760, 311_760)]).ToWire()));
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Begin());
        Refused(begun, 0, CatteWire.PlayUp, """{"cs":[0]}""", CatteWords.RoundOver);
    }

    [Fact]
    public void One_seat_left_after_round_four_wins_at_once_and_a_card_face_down_may_end_the_round()
    {
        var two = ImmutableArray.Create(new DealtSeat(0, 1001), new DealtSeat(1, 1002));
        var deal = CatteCards.DealOf(0, [(0, "Ks Qs Js 10s 9h 8h"), (1, "2c 3c 4c 5c Ad Ah")]);
        var step = Down(Up(Down(Up(Down(Up(Begun(deal, two), 0, 48), 1, 5), 0, 44), 1, 9), 0, 40), 1, 13);
        step = Up(step, 0, 36);

        // Seat 1's card face down ends round 4: no trick, shut out, two aces in hand — the one seat left wins.
        var last = Down(step, 1, 17);
        Assert.Equal(
            [
                """all but 1: [5,{"cmd":1802,"fP":{"uid":"1002","r":4,"c":-1},"iDTA":["1002"]}]""",
                """seat 1: [5,{"cmd":1802,"fP":{"uid":"1002","r":4,"c":-1,"iGC":17},"iDTA":["1002"]}]""",
            ],
            Told(last));
        Assert.IsType<ClockRequest.None>(last.Clock);
        var end = last.Finished!;
        Assert.Equal([new SeatResult(0, 11_760, 240), new SeatResult(1, -12_000, 0)], end.Seats);
        Assert.Equal(TimeSpan.FromSeconds(10.5), end.ResultPhase);
        Assert.Equal(
            """[5,{"cmd":1801,"fP":{"uid":"1001","mX":11760,"m":511760},"ps":[{"uid":"1002","lt":2,"mX":-12000,"m":288000}]}]""",
            FrameAssert.Json(end.Result.Tell([new SeatPayout(0, 11_760, 511_760), new SeatPayout(1, -12_000, 288_000)]).ToWire()));
    }

    // ---- Total: anything a player sends, at any moment.

    [Fact]
    public void Anything_a_player_sends_is_a_move_or_a_refusal_every_round_ends_and_a_card_face_down_is_told_alike_but_its_code()
    {
        var random = new Random(20261217);
        var commands = new long[] { CatteWire.PlayUp, CatteWire.PlayDown, CatteWire.PlayUp, CatteWire.PlayDown, 5, 999 };
        var moved = 0;
        var refused = 0;
        var folds = 0;
        var endings = new HashSet<RoundEnding>();
        for (var round = 0; round < 600; round++)
        {
            var count = random.Next(2, 7);
            var seats = Enumerable.Range(0, 6).OrderBy(_ => random.Next()).Take(count).Order()
                .Select(seat => new DealtSeat(seat, 1001 + seat)).ToImmutableArray();
            var dealt = Assert.IsType<RoundStep.Moved>(Game.Deal(new DealRequest(seats, 2_000, null), new SeededRandom(random.Next())).Begin());
            var step = dealt;
            for (var calls = 0; step.Finished is null; calls++)
            {
                Assert.True(calls < 20_000, "the round does not end");
                var token = Assert.IsType<ClockRequest.For>(step.Clock).Token;
                RoundStep next = random.Next(3) == 0
                    ? step.Next.Elapsed(token)
                    : step.Next.Handle(seats[random.Next(seats.Length)].Seat, commands[random.Next(commands.Length)], Garbage(random));
                switch (next)
                {
                    case RoundStep.Moved m:
                        moved++;
                        folds += FoldsToldAlike(m);
                        step = m;
                        break;
                    case RoundStep.Refused r:
                        refused++;
                        Assert.False(string.IsNullOrEmpty(r.Words));
                        break;
                    default:
                        Assert.Fail($"A step of {next.GetType().Name}.");
                        break;
                }
            }

            var end = step.Finished;
            Assert.Equal(0, end.Seats.Sum(seat => seat.Net) + end.Rake);
            Assert.All(end.Seats, seat => Assert.True(seat.Net >= -Game.HoldFor(2_000, count), $"seat {seat.Seat} lost {seat.Net}"));
            endings.Add(RoundTranscript.Decode(end.Record.Format, end.Record.Bytes.Span).Replay().Outcome!.Ending);
        }

        Assert.True(moved > 8_000 && refused > 8_000 && folds > 2_000, $"{moved} moves, {refused} refusals, {folds} cards face down");
        Assert.Contains(RoundEnding.LastStanding, endings);
        Assert.Contains(RoundEnding.Showdown, endings);
    }

    // Every card face down of a step: the frame of its seat is the others' frame and iGC, nothing else.
    private static int FoldsToldAlike(RoundStep.Moved step)
    {
        var folds = 0;
        for (var i = 0; i < step.Tell.Length; i++)
        {
            switch (step.Tell[i])
            {
                case Narration.AllExcept others:
                    var own = Assert.IsType<Narration.Private>(step.Tell[i + 1]);
                    Assert.Equal(others.Seat, own.Frame.Seat);
                    var ownFrame = own.Frame.ToWire();
                    var from = (JsonObject)ownFrame[1]!["fP"]!;
                    Assert.True(from.Remove("iGC"));
                    Assert.Equal(FrameAssert.Json(others.Frame.ToWire()), FrameAssert.Json(ownFrame));
                    folds++;
                    i++;
                    break;
                case Narration.Public told:
                    Assert.DoesNotContain("iGC", FrameAssert.Json(told.Frame.ToWire()), StringComparison.Ordinal);
                    break;
                case Narration.Private told:
                    Assert.Equal(CatteWire.Deal, told.Frame.ToWire()[1]!["cmd"]!.GetValue<long>());
                    break;
            }
        }

        return folds;
    }

    // A body as a hostile client could send it — mostly one code, which the rules take now and then.
    private static JsonObject Garbage(Random random)
    {
        var body = new JsonObject();
        switch (random.Next(8))
        {
            case 0:
                body["cs"] = random.Next(52);
                break;
            case 1:
                body["cs"] = new JsonArray(random.Next(52), random.Next(52));
                break;
            case 2:
                body["cs"] = new JsonArray("7");
                break;
            case 3:
                body["cs"] = new JsonArray(random.Next(-5, 60));
                break;
            case 4:
                break;
            default:
                body["cs"] = new JsonArray(random.Next(52));
                break;
        }

        return (JsonObject)WireCodec.DecodeJson(Encoding.UTF8.GetBytes(body.ToJsonString()))!;
    }
}
