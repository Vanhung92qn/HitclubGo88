using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.Phom.FlatEats;
using Games.Phom;
using Platform.GameHost.Games.Phom;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol;
using Platform.Protocol.Phom;
using Platform.Protocol.Tables;
using SeatResult = Platform.GameHost.Tables.SeatResult;

namespace Platform.GameHost.Tests.Phom;

/// <summary>
/// Phỏm behind seam 2 (contract: docs/HOP-DONG-PHOM.md), through the two interfaces alone: what the game states of its
/// tables, and a round as a value — what it tells for each thing the rules say happened and to whom, what it answers to
/// anything a player sends, its clocks, a seat's snapshot, and its end. The same game at a real table, by the hundred
/// rounds, is <see cref="PhomTableRunTests"/>.
/// </summary>
public sealed partial class PhomGameTests
{
    private static readonly PhomGame Game = new(PhomVariants.FlatEatsGameId, TableWireKind.Sunwin);

    private static readonly ImmutableArray<DealtSeat> TwoPlayers = [new(0, 1001), new(1, 1002)];

    // Seat 0 (player 1001) plays first with ten cards; seat 1 (1002) holds K♠ K♣, 10♠ J♠, 5♦ 6♦. The stock in drawing order.
    private static readonly Deal TwoSeats = PhomCards.DealOf(
        0, [(0, "As 2s 3s 7h 8c 9d Jc Qh Kd 5c"), (1, "Ks Kc 4h 6d 10s Js 2h 9c 5d")], "10h 6c 4d Jh Qs 8s 7d");

    private static readonly TableSnapshot TwoAtTable = new(
        1_000,
        TablePhase.Playing,
        4,
        5_000,
        [
            new TableSeat(1001, 0, "player01", 500_000, IsOwner: true, "/a/03.png", IsReady: false),
            new TableSeat(1002, 1, "player02", 300_000, IsOwner: false, "/a/07.png", IsReady: false),
        ]);

    private static RoundStep.Moved Begun() =>
        Assert.IsType<RoundStep.Moved>(PhomRound.Dealt(new DealRequest(TwoPlayers, 1_000, Memory: null), TwoSeats, 200, FlatEatsRules.Rules).Begin());

    private static RoundStep.Moved Moved(RoundStep.Moved from, int seat, long command, string body = "{}") =>
        Assert.IsType<RoundStep.Moved>(from.Next.Handle(seat, command, Body(command, body)));

    private static void Refused(RoundStep.Moved at, int seat, long command, string body, string words) =>
        Assert.Equal(words, Assert.IsType<RoundStep.Refused>(at.Next.Handle(seat, command, Body(command, body))).Words);

    // As the gateway hands a body over: the client's object with its cmd, decoded from the wire.
    private static JsonObject Body(long command, string body)
    {
        var parsed = (JsonObject)JsonNode.Parse(body)!;
        parsed["cmd"] = command;
        return (JsonObject)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(parsed))!;
    }

    // What a step tells, in order, as "to <who>: <frame>".
    private static IReadOnlyList<string> Told(RoundStep.Moved step) => [.. step.Tell.Select(narration => narration switch
    {
        Narration.Public told => "all: " + FrameAssert.Json(told.Frame.ToWire()),
        Narration.Private told => $"seat {told.Frame.Seat}: " + FrameAssert.Json(told.Frame.ToWire()),
        Narration.AllExcept told => $"all but {told.Seat}: " + FrameAssert.Json(told.Frame.ToWire()),
        _ => throw new Xunit.Sdk.XunitException("Phỏm says nothing to the seats not dealt in alone."),
    })];

    // ---- What the game states.

    [Fact]
    public void The_game_states_its_tables_as_the_owner_decided()
    {
        Assert.Equal(8, Game.GameId);
        var rules = Game.Rules;
        Assert.Equal<IEnumerable<int>>([4], rules.TableSizes);
        Assert.Equal<IEnumerable<long>>(
            [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000],
            rules.Stakes);
        Assert.Equal(2, rules.MinimumPlayers);
        Assert.IsType<StartPolicy.OwnerStarts>(rules.Start);
        Assert.Equal(1, rules.RulesVersion);
        Assert.Equal(200, rules.RakeBasisPoints);
        Assert.Equal(TimeSpan.FromSeconds(5), rules.ResultDisplay);

        // The client draws a tile only for a stake a row of 300 names (TableListView.ts:390-412).
        Assert.Equal(TableListing.EveryStake, rules.Listing);

        Assert.Equal([852L, 853L, 854L, 856L, 857L, 858L], Game.RoomCommands.Order());
        var commands = TableCommands.For(Game);
        Assert.Equal([5L, 102L, 106L, 852L, 853L, 854L, 856L, 857L, 858L], commands.Commands.Keys.Order());
        Assert.All(Game.RoomCommands, command => Assert.Equal(QueueClass.Ordered, commands.Commands[command].Queue));
    }

    [Fact]
    public void A_seat_is_held_for_eleven_stakes_for_every_other_seat()
    {
        foreach (var stake in Game.Rules.Stakes)
        {
            foreach (var dealt in new[] { 2, 3, 4 })
            {
                Assert.Equal(11L * (dealt - 1) * stake, Game.HoldFor(stake, dealt));
            }
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => Game.HoldFor(1_000, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => Game.HoldFor(0, 2));
    }

    [Fact]
    public void The_last_winner_plays_first_when_dealt_in_and_the_first_seat_is_drawn_otherwise()
    {
        var seats = ImmutableArray.Create(new DealtSeat(0, 1001), new DealtSeat(2, 1003), new DealtSeat(3, 1004));
        var remembered = new DealRequest(seats, 1_000, new LastWinner(1003));
        Assert.Equal("""{"firstSeat":2}""", Game.ParametersOf(remembered));
        var first = Assert.IsType<RoundStep.Moved>(Game.Deal(remembered, new SeededRandom(5)).Begin());
        Assert.All(Told(first), told => Assert.Contains("\"tP\":{\"uid\":\"1003\"}", told, StringComparison.Ordinal));
        Assert.Equal(2, Assert.IsType<ClockRequest.For>(first.Clock).Seat);

        // The winner left: the seat that plays first is drawn — and nothing is drawn before the deal.
        var gone = new DealRequest(seats, 1_000, new LastWinner(1002));
        Assert.Equal("""{"firstSeat":null}""", Game.ParametersOf(gone));
        Assert.Equal("""{"firstSeat":null}""", Game.ParametersOf(new DealRequest(seats, 1_000, Memory: null)));
        Assert.IsType<RoundStep.Moved>(Game.Deal(gone, new SeededRandom(5)).Begin());
    }

    // ---- A round, step by step.

    [Fact]
    public void The_deal_is_one_hand_to_each_seat_its_own_arranged_and_the_first_clock_waits_for_the_deal()
    {
        var begun = Begun();
        Assert.Equal(
            [
                """seat 0: [5,{"cmd":850,"cs":[0,4,8,17,27,29,34,41,47,50],"tP":{"uid":"1001"},"lpi":["1001","1002"],"cfl":false}]""",
                """seat 1: [5,{"cmd":850,"cs":[7,15,18,22,33,36,40,48,49],"tP":{"uid":"1001"},"lpi":["1001","1002"],"cfl":false}]""",
            ],
            Told(begun));
        var clock = Assert.IsType<ClockRequest.For>(begun.Clock);
        Assert.Equal((0, PhomClock.FirstTurn), (clock.Seat, clock.After));
        Assert.Null(begun.MachineMoveFor);
        Assert.False(begun.Next.MayLeave(0));
        Assert.True(begun.Next.MayLeave(2));
    }

    [Fact]
    public void A_round_tells_each_move_to_whom_it_belongs_keeps_the_clock_through_a_turn_and_ends_on_its_settlement()
    {
        var begun = Begun();
        Refused(begun, 1, PhomWire.Draw, "{}", PhomWords.NotYourTurn);
        Refused(begun, 0, PhomWire.Draw, "{}", PhomWords.BadDraw);
        Refused(begun, 0, PhomWire.Discard, """{"cs":[50]}""", PhomWords.BadDiscard);
        Refused(begun, 0, PhomWire.Discard, """{"cs":"50"}""", PhomWords.BadDiscard);
        Refused(begun, 0, PhomWire.Lay, """{"cs":[0,4,8]}""", PhomWords.BadLay);
        Refused(begun, 0, PhomWire.Declare, "{}", PhomWords.BadDeclaration);
        Refused(begun, 0, 999, "{}", PhomWords.BadDiscard);

        // The first discard: to everybody but the seat to act, and to it with the eat button (it may eat K♦).
        var thrown = Moved(begun, 0, PhomWire.Discard, """{"cs":50}""");
        Assert.Equal(
            [
                """all but 1: [5,{"cmd":851,"fP":{"uid":"1001","dCs":50},"tP":{"uid":"1002"}}]""",
                """seat 1: [5,{"cmd":851,"fP":{"uid":"1001","dCs":50},"tP":{"uid":"1002"},"ssc":true}]""",
            ],
            Told(thrown));
        var turn = Assert.IsType<ClockRequest.For>(thrown.Clock);
        Assert.Equal((1, PhomClock.Turn), (turn.Seat, turn.After));

        // The eat: its price and its card to everybody, the eater's arrangement to the eater alone; the clock runs on.
        var eaten = Moved(thrown, 1, PhomWire.Eat);
        Assert.Equal(
            [
                """all but 1: [5,{"cmd":853,"fP":{"uid":"1002","puid":"1001","mX":1000},"cs":50,"ic":false}]""",
                """seat 1: [5,{"cmd":853,"fP":{"uid":"1002","puid":"1001","mX":1000},"cs":50,"ic":false,"sAC":[48,49,50,7,15,18,22,33,36,40]}]""",
            ],
            Told(eaten));
        Assert.IsType<ClockRequest.Keep>(eaten.Clock);
        Refused(eaten, 1, PhomWire.Discard, """{"cs":48}""", PhomWords.BadDiscard);
        Refused(eaten, 1, PhomWire.Draw, "{}", PhomWords.BadDraw);

        var step = Moved(eaten, 1, PhomWire.Discard, """{"cs":15}""");
        Assert.Contains("""seat 0: [5,{"cmd":851,"fP":{"uid":"1002","dCs":15},"tP":{"uid":"1001"},"ssc":false}]""", Told(step));

        // A draw: the card to the drawer alone.
        var drawn = Moved(step, 0, PhomWire.Draw);
        Assert.Equal(
            [
                """all but 0: [5,{"cmd":852,"uid":"1001","mom":false}]""",
                """seat 0: [5,{"cmd":852,"uid":"1001","cs":39,"mom":false,"sAC":[0,4,8,17,27,29,34,39,41,47]}]""",
            ],
            Told(drawn));
        Assert.IsType<ClockRequest.Keep>(drawn.Clock);

        step = Moved(drawn, 0, PhomWire.Discard, """{"cs":39}""");
        step = Moved(Moved(step, 1, PhomWire.Draw), 1, PhomWire.Discard, """{"cs":21}""");
        step = Moved(Moved(step, 0, PhomWire.Draw), 0, PhomWire.Discard, """{"cs":14}""");
        step = Moved(Moved(step, 1, PhomWire.Draw), 1, PhomWire.Discard, """{"cs":43}""");
        step = Moved(Moved(step, 0, PhomWire.Draw), 0, PhomWire.Discard, """{"cs":44}""");

        // Seat 1's laying turn: Q♠ eaten is the final card — four stakes — and it must lay before it throws.
        var final = Moved(step, 1, PhomWire.Eat);
        Assert.Contains("""all but 1: [5,{"cmd":853,"fP":{"uid":"1002","puid":"1001","mX":4000},"cs":44,"ic":true}]""", Told(final));
        Refused(final, 1, PhomWire.Discard, """{"cs":33}""", PhomWords.LayFirst);
        var laid = Moved(final, 1, PhomWire.Lay, """{"cs":[]}""");
        Assert.Equal(
            [
                """all but 1: [5,{"cmd":854,"uid":"1002","mes":[{"meid":1,"cs":[36,40,44]},{"meid":2,"cs":[48,49,50]}]}]""",
                """seat 1: [5,{"cmd":854,"uid":"1002","mes":[{"meid":1,"cs":[36,40,44]},{"meid":2,"cs":[48,49,50]}]}]""",
            ],
            Told(laid));
        Assert.IsType<ClockRequest.Keep>(laid.Clock);
        Refused(laid, 1, PhomWire.Send, """{"cs":[33]}""", PhomWords.BadSend);

        // Seat 0 plays twice in a row at the end: its two cards were eaten.
        step = Moved(laid, 1, PhomWire.Discard, """{"cs":33}""");
        step = Moved(Moved(step, 0, PhomWire.Draw), 0, PhomWire.Discard, """{"cs":28}""");
        Refused(step, 0, PhomWire.Eat, "{}", PhomWords.BadEat);
        step = Moved(Moved(step, 0, PhomWire.Draw), 0, PhomWire.Lay, """{"cs":[0,4,8]}""");
        var last = Moved(step, 0, PhomWire.Discard, """{"cs":47}""");

        // The end: no 851, the settlement's numbers, the result once it has committed, and the winner remembered.
        Assert.Empty(last.Tell);
        Assert.IsType<ClockRequest.None>(last.Clock);
        var end = last.Finished!;
        Assert.Equal([new SeatResult(0, -6_000, 0), new SeatResult(1, 5_980, 20)], end.Seats);
        Assert.Equal((1_000L, 20L), (end.Collected, end.Rake));
        Assert.Equal(PhomClock.ResultPhase, end.ResultPhase);
        Assert.Equal(new LastWinner(1002), end.Memory);
        Assert.Equal(RoundTranscript.Format, end.Record.Format);
        Assert.Equal(
            """[5,{"cmd":855,"fP":{"uid":"1001","pS":4,"cs":47},"ps":[{"uid":"1001","mX":-6000,"fT":2,"m":494000,"pt":47,"cs":[17,26,27,29,34,41],"mes":[{"meid":3,"cs":[0,4,8]}]},{"uid":"1002","mX":5980,"fT":11,"m":305980,"pt":13,"cs":[7,18,22],"mes":[{"meid":1,"cs":[36,40,44]},{"meid":2,"cs":[48,49,50]}]}]}]""",
            FrameAssert.Json(end.Result.Tell([new SeatPayout(0, -6_000, 494_000), new SeatPayout(1, 5_980, 305_980)]).ToWire()));
    }

    [Fact]
    public void When_the_clock_runs_out_the_machine_plays_the_rest_of_the_turn_and_a_stale_clock_changes_nothing()
    {
        var begun = Begun();
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Elapsed(new ClockToken(0)));

        // Seat 0 holds ten cards: the machine throws the highest card out of a meld, K♦.
        var first = Assert.IsType<RoundStep.Moved>(begun.Next.Elapsed(Assert.IsType<ClockRequest.For>(begun.Clock).Token));
        Assert.Equal(0, first.MachineMoveFor);
        Assert.Contains("""seat 1: [5,{"cmd":851,"fP":{"uid":"1001","dCs":50},"tP":{"uid":"1002"},"ssc":true}]""", Told(first));

        // Seat 1's turn: a draw and a discard, both told, in one step.
        var second = Assert.IsType<RoundStep.Moved>(first.Next.Elapsed(Assert.IsType<ClockRequest.For>(first.Clock).Token));
        Assert.Equal(1, second.MachineMoveFor);
        var told = Told(second);
        Assert.Equal(4, told.Count);
        Assert.StartsWith("all but 1: [5,{\"cmd\":852", told[0], StringComparison.Ordinal);
        Assert.StartsWith("""seat 1: [5,{"cmd":852,"uid":"1002","cs":39""", told[1], StringComparison.Ordinal);
        Assert.StartsWith("all but 0: [5,{\"cmd\":851", told[2], StringComparison.Ordinal);
        Assert.Equal(0, Assert.IsType<ClockRequest.For>(second.Clock).Seat);
        Assert.IsType<RoundStep.Unchanged>(second.Next.Elapsed(Assert.IsType<ClockRequest.For>(first.Clock).Token));
    }

    [Fact]
    public void A_seat_coming_back_sees_its_hand_every_seats_discards_and_the_eat_it_may_make()
    {
        var thrown = Moved(Begun(), 0, PhomWire.Discard, """{"cs":50}""");
        var view = FrameAssert.Json(thrown.Next.ViewOf(1, TwoAtTable, TimeSpan.FromSeconds(10)).ToWire());
        Assert.Equal(
            """[5,{"cmd":202,"b":1000,"gS":3,"rmT":9000,"aid":1,"Mu":4,"hpwd":false,"tfeg":5000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"player01","m":500000,"C":true,"a":"/a/03.png","r":false,"pi":true,"pS":4,"rmC":9,"dCs":[50],"sCs":[]},"""
            + """{"uid":"1002","sit":1,"dn":"player02","m":300000,"C":false,"a":"/a/07.png","r":false,"pi":true,"pS":1,"rmC":9,"dCs":[],"sCs":[],"cs":[7,15,18,22,33,36,40,48,49],"ssc":true,"puid":"1001","sAC":[7,15,18,22,33,36,40,48,49]}],"re":1,"cP":"1002","ns":7,"mes":[]}]""",
            view);

        // The seat that waits: its own cards and no suggestion.
        var other = FrameAssert.Json(thrown.Next.ViewOf(0, TwoAtTable, TimeSpan.FromSeconds(10)).ToWire());
        Assert.Contains("\"cs\":[0,4,8,17,27,29,34,41,47]", other, StringComparison.Ordinal);
        Assert.DoesNotContain("ssc", other, StringComparison.Ordinal);
        Assert.DoesNotContain("[7,15,18,22,33,36,40,48,49]", other, StringComparison.Ordinal);
    }

    [Fact]
    public void A_declared_win_ends_the_round_on_its_melds()
    {
        var deal = PhomCards.DealOf(0, [(0, "As 2s 3s 4c 4d 4h 7h 8h 9h Kd"), (1, "Ks Kc 5h 6d 10s Js 2h 9c 5d")]);
        var begun = Assert.IsType<RoundStep.Moved>(PhomRound.Dealt(new DealRequest(TwoPlayers, 1_000, null), deal, 200, FlatEatsRules.Rules).Begin());
        Assert.Contains("\"cfl\":true", Told(begun)[0], StringComparison.Ordinal);
        var won = Moved(begun, 0, PhomWire.Declare);
        var end = won.Finished!;
        Assert.Equal([new SeatResult(0, 4_900, 100), new SeatResult(1, -5_000, 0)], end.Seats);
        Assert.Equal(PhomClock.WinResultPhase, end.ResultPhase);
        Assert.Equal(
            """[5,{"cmd":855,"fP":{"uid":"1001","pS":6,"lCs":[{"cs":[0,4,8]},{"cs":[13,14,15]},{"cs":[27,31,35]}]},"ps":[{"uid":"1001","mX":4900,"fT":10,"m":504900,"pt":55,"cs":[0,4,8,13,14,15,27,31,35,50]},{"uid":"1002","mX":-5000,"fT":0,"m":295000,"pt":74,"cs":[7,18,19,22,33,36,40,48,49]}]}]""",
            FrameAssert.Json(end.Result.Tell([new SeatPayout(0, 4_900, 504_900), new SeatPayout(1, -5_000, 295_000)]).ToWire()));
    }

    // ---- Total: anything a player sends, at any moment.

    [Fact]
    public void Anything_a_player_sends_is_a_move_or_a_refusal_and_every_round_ends()
    {
        var random = new Random(20261027);
        var commands = new long[] { PhomWire.Draw, PhomWire.Eat, PhomWire.Lay, PhomWire.Send, PhomWire.Discard, PhomWire.Declare, 5, 999 };
        var moved = 0;
        var refused = 0;
        for (var round = 0; round < 400; round++)
        {
            var seats = ImmutableArray.Create(new DealtSeat(0, 1001), new DealtSeat(1, 1002), new DealtSeat(3, 1004));
            var step = Assert.IsType<RoundStep.Moved>(Game.Deal(new DealRequest(seats, 2_000, null), new SeededRandom(random.Next())).Begin());
            for (var calls = 0; step.Finished is null; calls++)
            {
                Assert.True(calls < 5_000, "the round does not end");
                var token = step.Clock is ClockRequest.For clock ? clock.Token : default;
                RoundStep next;
                if (random.Next(4) == 0)
                {
                    next = step.Next.Elapsed(token);
                }
                else
                {
                    var body = Garbage(random);
                    next = step.Next.Handle(seats[random.Next(seats.Length)].Seat, commands[random.Next(commands.Length)], body);
                }

                switch (next)
                {
                    case RoundStep.Moved m:
                        moved++;
                        Assert.All(m.Tell, narration => Assert.NotNull(narration switch
                        {
                            Narration.Public p => p.Frame.ToWire(),
                            Narration.Private p => p.Frame.ToWire(),
                            Narration.AllExcept p => p.Frame.ToWire(),
                            _ => null,
                        }));
                        step = m.Clock is ClockRequest.Keep ? m with { Clock = step.Clock } : m;
                        break;
                    case RoundStep.Refused r:
                        refused++;
                        Assert.False(string.IsNullOrEmpty(r.Words));
                        break;
                }
            }

            Assert.Equal(0, step.Finished.Seats.Sum(seat => seat.Net) + step.Finished.Rake);
        }

        Assert.True(moved > 4_000 && refused > 8_000, $"{moved} moves, {refused} refusals");
    }

    // A body as a hostile client could send it: cs a number, a list, a string, nested, missing, out of range.
    private static JsonObject Garbage(Random random)
    {
        JsonNode? Card() => random.Next(10) switch
        {
            0 => JsonValue.Create(random.Next(-5, 60)),
            1 => JsonValue.Create("7"),
            2 => new JsonArray(JsonValue.Create(random.Next(52))),
            3 => null,
            _ => JsonValue.Create(random.Next(52)),
        };
        var body = new JsonObject();
        switch (random.Next(4))
        {
            case 0:
                body["cs"] = Card();
                break;
            case 1:
                body["cs"] = new JsonArray([.. Enumerable.Range(0, random.Next(12)).Select(_ => Card())]);
                break;
            case 2:
                body["cs"] = new JsonObject { ["x"] = 1 };
                break;
        }

        return (JsonObject)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(body))!;
    }
}
