using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Nodes;
using Games.CaoRua;
using Platform.GameHost.Games.CaoRua;
using Platform.GameHost.Tables;
using Platform.Protocol;
using Platform.Protocol.CaoRua;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.CaoRua.CaoRuaCards;
using SeatResult = Platform.GameHost.Tables.SeatResult;
using SeededRandom = Platform.GameHost.Tests.Catte.SeededRandom;

namespace Platform.GameHost.Tests.CaoRua;

/// <summary>
/// Cào Rùa behind seam 2 (contract: docs/cong/go88/HOP-DONG-CAO-RUA.md), through the two interfaces alone: what the game states of its
/// tables, and a round as a value — what it tells and to whom, what it answers to anything a player sends, its one clock, a seat's
/// snapshot, and its end. The goldens are written out from the contract.
/// </summary>
public sealed class CaoRuaGameTests
{
    private const long Stake = 1_000;

    private static readonly CaoRuaGame Game = new();

    private static readonly ImmutableArray<DealtSeat> ThreePlayers = [new(0, 1001), new(1, 1002), new(2, 1003)];

    // Seats 0 and 1 at 9, seat 2 at 7. The tie draws Q♣ and 10♥ — 0 and 0, tied again —, then 4♦ and 6♠: seat 1 wins.
    private static readonly Deal TiedTwice = DealOf([(0, "9s 8c 2d"), (1, "As 3h 5c"), (2, "Kd 10s 7h")], stockFirst: "Qc 10h 4d 6s");

    // Two Ba Tây, J♥ Q♥ K♥ one of them: the tie draws 9♣ and 2♠, seat 0 wins; seat 1 loses its stake and is paid three by the house.
    private static readonly Deal HeartsLose = DealOf([(0, "Js Qc Kd"), (1, "Jh Qh Kh"), (2, "9d 10c As")], stockFirst: "9c 2s");

    private static readonly TableSnapshot ThreeAtTable = new(
        Stake,
        TablePhase.Playing,
        9,
        5_000,
        [
            new TableSeat(1001, 0, "p1", 500_000, IsOwner: true, "/a/1.png", IsReady: false, Dealt: true),
            new TableSeat(1002, 1, "p2", 300_000, IsOwner: false, "/a/2.png", IsReady: false, Dealt: true),
            new TableSeat(1003, 2, "p3", 250_000, IsOwner: false, "/a/3.png", IsReady: false, Dealt: true),
            new TableSeat(1004, 3, "p4", 100_000, IsOwner: false, "/a/4.png", IsReady: false),
        ],
        Wire: TableWireKind.GenerationB);

    private static RoundStep.Moved Begun(Deal deal, ImmutableArray<DealtSeat> seats) =>
        Assert.IsType<RoundStep.Moved>(CaoRuaRound.Dealt(new DealRequest(seats, Stake, Memory: null), deal, 200).Begin());

    private static RoundStep.Moved Begun() => Begun(TiedTwice, ThreePlayers);

    private static RoundStep Send(RoundStep.Moved at, int seat, string body, long command = CaoRuaWire.Revealed) =>
        at.Next.Handle(seat, command, Body(command, body));

    private static RoundStep.Moved Reveal(RoundStep.Moved at, int seat, string cards) =>
        Assert.IsType<RoundStep.Moved>(Send(at, seat, $$"""{"uid":"{{1001 + seat}}","cs":[{{string.Join(',', Codes(cards))}}]}"""));

    private static void Refused(RoundStep.Moved at, int seat, string body, long command = CaoRuaWire.Revealed) =>
        Assert.Equal(CaoRuaWords.BadCards, Assert.IsType<RoundStep.Refused>(Send(at, seat, body, command)).Words);

    private static void Silent(RoundStep.Moved at, int seat, string body) => Assert.IsType<RoundStep.Unchanged>(Send(at, seat, body));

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

    private static ClockRequest.For TableClock(RoundStep.Moved step, TimeSpan after)
    {
        var clock = Assert.IsType<ClockRequest.For>(step.Clock);
        Assert.Equal(((int?)null, after), (clock.Seat, clock.After));
        return clock;
    }

    // ---- What the game states.

    [Fact]
    public void The_game_states_its_tables_as_the_contract_writes()
    {
        Assert.Equal(604, Game.GameId);
        var rules = Game.Rules;
        Assert.Equal<IEnumerable<int>>([9], rules.TableSizes);
        Assert.Equal<IEnumerable<long>>([100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000], rules.Stakes);
        Assert.Equal(2, rules.MinimumPlayers);

        // The BaseBettingGame start: the frame invites (204), counts down with this game's 1503 for 7 s, and takes 698 itself.
        Assert.Equal(new StartPolicy.ReadyThenCountdown(1503, TimeSpan.FromSeconds(7)), rules.Start);
        Assert.Equal(1, rules.RulesVersion);
        Assert.Equal(200, rules.RakeBasisPoints);
        Assert.Equal(TimeSpan.FromSeconds(5), rules.ResultDisplay);
        Assert.Equal(TableListing.EveryStake, rules.Listing);
        Assert.Null(rules.BuyIn);

        // The house pays three stakes into a round at the most: J♥ Q♥ K♥'s bonus (contract §18; V763 writes the same 3).
        Assert.Equal(3, rules.HouseBonusStakes);

        Assert.Equal([1504L], Game.RoomCommands.Order());
        Assert.Equal([5L, 102L, 106L, 698L, 1504L], TableCommands.For(Game).Commands.Keys.Order());
        Assert.Equal("{}", Game.ParametersOf(new DealRequest(ThreePlayers, Stake, Memory: null)));
        Assert.Equal(["three_faces", "jqk_hearts"], Game.NamedHands);
    }

    [Fact]
    public void A_seat_is_held_for_its_stake_however_many_are_dealt_in()
    {
        foreach (var stake in Game.Rules.Stakes)
        {
            for (var dealt = 2; dealt <= 9; dealt++)
            {
                Assert.Equal(stake, Game.HoldFor(stake, dealt));
            }
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => Game.HoldFor(1_000, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Game.HoldFor(1_000, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => Game.HoldFor(0, 2));
    }

    [Fact]
    public void The_tables_snapshot_is_gS_1_while_waiting_with_its_countdown_and_gS_4_while_the_seats_reveal()
    {
        var waiting = FrameAssert.Json(Game.Snapshot(ThreeAtTable with { Phase = TablePhase.Waiting, CountdownMilliseconds = 4_200 }));
        Assert.StartsWith("""[5,{"cmd":202,"b":1000,"gS":1,"rmT":4200,""", waiting, StringComparison.Ordinal);
        Assert.DoesNotContain("\"cs\"", waiting, StringComparison.Ordinal);
        Assert.StartsWith("""[5,{"cmd":202,"b":1000,"gS":4,"rmT":0,""", FrameAssert.Json(Game.Snapshot(ThreeAtTable)), StringComparison.Ordinal);
    }

    // ---- A round, step by step.

    [Fact]
    public void The_deal_is_three_cards_to_each_seat_none_to_a_page_not_dealt_in_and_one_clock_of_fifteen_seconds_for_the_table()
    {
        var begun = Begun();
        Assert.Equal(
            [
                """seat 0: [5,{"cmd":1500,"cs":[32,29,6],"lpi":["1001","1002","1003"],"T":15000}]""",
                """seat 1: [5,{"cmd":1500,"cs":[0,11,17],"lpi":["1001","1002","1003"],"T":15000}]""",
                """seat 2: [5,{"cmd":1500,"cs":[50,36,27],"lpi":["1001","1002","1003"],"T":15000}]""",
                """undealt: [5,{"cmd":1500,"cs":[],"lpi":["1001","1002","1003"],"T":15000}]""",
            ],
            Told(begun));
        TableClock(begun, TimeSpan.FromSeconds(15));
        Assert.Null(begun.MachineMoveFor);
        Assert.Null(begun.Finished);
        Assert.False(begun.Next.MayLeave(0));
        Assert.False(begun.Next.MayLeave(2));
        Assert.True(begun.Next.MayLeave(3));

        // Begin tells once.
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Begin());
    }

    [Fact]
    public void A_reveal_tells_the_table_the_new_cards_alone_and_a_card_told_before_is_silent()
    {
        // Seat 0 drags 9♠ over: everybody is told that card; the reveal's clock runs on.
        var dragged = Reveal(Begun(), 0, "9s");
        Assert.Equal(["""all: [5,{"cmd":1504,"uid":"1001","cs":[32]}]"""], Told(dragged));
        Assert.IsType<ClockRequest.Keep>(dragged.Clock);

        // Then "Lật tất cả" sends all three: the two not told yet, in the order sent.
        var all = Reveal(dragged, 0, "9s 8c 2d");
        Assert.Equal(["""all: [5,{"cmd":1504,"uid":"1001","cs":[29,6]}]"""], Told(all));
        Assert.IsType<ClockRequest.Keep>(all.Clock);

        // Every card of it told before: nothing to say — no refusal either. Nor for a body without cs, or with none in it.
        Silent(all, 0, """{"uid":"1001","cs":[32,29,6]}""");
        Silent(all, 0, """{"uid":"1001","cs":[6]}""");
        Silent(all, 0, """{"uid":"1001","cs":[]}""");
        Silent(all, 0, """{"uid":"1001"}""");
        Silent(Begun(), 1, "{}");

        // A seat's reveal is its own: the uid of the body is passed over, the seat is the connection's.
        Assert.Equal(["""all: [5,{"cmd":1504,"uid":"1002","cs":[11]}]"""], Told(Assert.IsType<RoundStep.Moved>(Send(all, 1, """{"uid":"1001","cs":[11]}"""))));
    }

    [Fact]
    public void A_card_the_seat_was_not_dealt_or_a_body_that_names_no_cards_is_refused_and_changes_nothing()
    {
        var begun = Begun();
        Refused(begun, 0, """{"cs":[0]}""");                 // seat 1's A♠
        Refused(begun, 0, """{"cs":[32,0]}""");              // its own 9♠ and seat 1's A♠: nothing is turned
        Refused(begun, 0, """{"cs":[52]}""");
        Refused(begun, 0, """{"cs":[-1]}""");
        Refused(begun, 0, """{"cs":["32"]}""");
        Refused(begun, 0, """{"cs":32}""");
        Refused(begun, 0, """{"cs":[32.5]}""");
        Refused(begun, 0, """{"cs":[32,29,6,32]}""");        // more codes than a hand
        Refused(begun, 0, """{"cs":[9007199254740991]}""");
        Refused(begun, 0, """{"cs":[4294967328]}""");          // 2^32 + 32: 9♠ to a cast that keeps the low bits
        Refused(begun, 0, """{"cs":[32]}""", command: 603);  // copied from Mậu Binh, never sent (contract §10)
        Refused(begun, 0, """{"cs":[32]}""", command: 999);

        // None of them turned 9♠: it is new when seat 0 turns it.
        Assert.Equal(["""all: [5,{"cmd":1504,"uid":"1001","cs":[32]}]"""], Told(Reveal(begun, 0, "9s")));
    }

    [Fact]
    public void Every_seat_with_its_three_cards_turned_ends_the_round_a_second_later_and_the_reveals_clock_is_stale()
    {
        var begun = Begun();
        var reveal = TableClock(begun, TimeSpan.FromSeconds(15));
        var step = Reveal(Reveal(begun, 0, "9s 8c 2d"), 1, "As 3h 5c");
        Assert.IsType<ClockRequest.Keep>(step.Clock);

        // The last seat's last cards: told, and the round's clock is now a second.
        step = Reveal(step, 2, "Kd 10s 7h");
        Assert.Equal(["""all: [5,{"cmd":1504,"uid":"1003","cs":[50,36,27]}]"""], Told(step));
        var last = TableClock(step, TimeSpan.FromSeconds(1));
        Assert.Null(step.Finished);

        // Nothing new to turn: silence, and the second runs on.
        Silent(step, 2, """{"cs":[50,36,27]}""");
        Assert.IsType<RoundStep.Unchanged>(step.Next.Elapsed(reveal.Token));
        var end = Assert.IsType<RoundStep.Moved>(step.Next.Elapsed(last.Token));
        Assert.NotNull(end.Finished);
        Assert.Empty(end.Tell);
        Assert.IsType<ClockRequest.None>(end.Clock);
    }

    [Fact]
    public void The_reveals_clock_ends_the_round_whoever_turned_nothing_and_no_machine_plays()
    {
        var begun = Begun();
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Elapsed(new ClockToken(99)));
        var step = Reveal(begun, 1, "3h");
        var end = Assert.IsType<RoundStep.Moved>(step.Next.Elapsed(TableClock(begun, TimeSpan.FromSeconds(15)).Token));
        Assert.NotNull(end.Finished);
        Assert.Null(end.MachineMoveFor);
        Assert.Empty(end.MachineMovesAlsoFor);

        // A round that is over takes nothing more.
        Assert.Equal(CaoRuaWords.RoundOver, Assert.IsType<RoundStep.Refused>(end.Next.Handle(0, CaoRuaWire.Revealed, Body(CaoRuaWire.Revealed, """{"cs":[32]}"""))).Words);
        Assert.IsType<RoundStep.Unchanged>(end.Next.Elapsed(TableClock(begun, TimeSpan.FromSeconds(15)).Token));
        Assert.IsType<RoundStep.Unchanged>(end.Next.Begin());

        // The record is the round: the deal and the one card turned.
        var record = RoundTranscript.Decode(end.Finished.Record.Format, end.Finished.Record.Bytes.Span);
        Assert.Equal([new RecordedReveal(1, C("3h"))], record.Reveals);
        Assert.Equal(TiedTwice.Hands.Select(hand => hand.Seat), record.Deal.Hands.Select(hand => hand.Seat));
        Assert.Equal(TiedTwice.Hands.SelectMany(hand => hand.Cards), record.Deal.Hands.SelectMany(hand => hand.Cards));
    }

    [Fact]
    public void A_tie_draws_again_until_one_seat_is_alone_and_the_result_tells_every_card_and_every_round_of_draws_after_the_settlement()
    {
        var begun = Begun();
        var end = Assert.IsType<RoundStep.Moved>(begun.Next.Elapsed(TableClock(begun, TimeSpan.FromSeconds(15)).Token)).Finished!;

        // Seat 1 takes the two losers' stakes less 2 %; the house pays nothing.
        Assert.Equal([new SeatResult(0, -1_000, 0), new SeatResult(1, 1_960, 40), new SeatResult(2, -1_000, 0)], end.Seats);
        Assert.Equal((2_000L, 40L, 0L), (end.Collected, end.Rake, end.HousePaid));
        Assert.Null(end.Memory);

        // Two rounds of draws: 5 s and 5 s more each, and the margin.
        Assert.Equal(TimeSpan.FromSeconds(16.5), end.ResultPhase);
        Assert.Equal(
            """[5,{"cmd":1502,"ps":["""
            + """{"uid":"1001","cs":[32,29,6],"tp":9,"mX":-1000,"m":499000},"""
            + """{"uid":"1002","cs":[0,11,17],"tp":9,"mX":1960,"m":301960},"""
            + """{"uid":"1003","cs":[50,36,27],"tp":7,"mX":-1000,"m":249000}],"acps":["""
            + """[{"uid":"1001","cs":45},{"uid":"1002","cs":39}],[{"uid":"1001","cs":14},{"uid":"1002","cs":20}]]}]""",
            FrameAssert.Json(end.Result.Tell([new SeatPayout(0, -1_000, 499_000), new SeatPayout(1, 1_960, 301_960), new SeatPayout(2, -1_000, 249_000)]).ToWire()));
    }

    [Fact]
    public void J_Q_K_of_hearts_is_paid_three_stakes_by_the_house_whether_it_wins_or_loses()
    {
        // Lost on the draw: −1 stake, +3 from the house — +2 stakes, outside the rake's base.
        var lost = Begun(HeartsLose, ThreePlayers);
        var end = Assert.IsType<RoundStep.Moved>(lost.Next.Elapsed(TableClock(lost, TimeSpan.FromSeconds(15)).Token)).Finished!;
        Assert.Equal([new SeatResult(0, 1_960, 40), new SeatResult(1, 2_000, 0), new SeatResult(2, -1_000, 0)], end.Seats);
        Assert.Equal((2_000L, 40L, 3_000L), (end.Collected, end.Rake, end.HousePaid));
        Assert.Equal(end.HousePaid, end.Seats.Sum(seat => seat.Net) + end.Rake);
        Assert.Equal(TimeSpan.FromSeconds(11.5), end.ResultPhase);
        Assert.Equal(
            """[5,{"cmd":1502,"ps":["""
            + """{"uid":"1001","cs":[40,45,50],"tp":999,"mX":1960,"m":501960},"""
            + """{"uid":"1002","cs":[43,47,51],"tp":999,"mX":2000,"m":302000},"""
            + """{"uid":"1003","cs":[34,37,0],"tp":0,"mX":-1000,"m":249000}],"acps":["""
            + """[{"uid":"1001","cs":33},{"uid":"1002","cs":4}]]}]""",
            FrameAssert.Json(end.Result.Tell([new SeatPayout(0, 1_960, 501_960), new SeatPayout(1, 2_000, 302_000), new SeatPayout(2, -1_000, 249_000)]).ToWire()));

        // Won alone: the losers' stake less 2 %, and three from the house.
        var two = ImmutableArray.Create(new DealtSeat(3, 1004), new DealtSeat(7, 1008));
        var won = Begun(DealOf([(3, "Jh Qh Kh"), (7, "9s 9c 10d")]), two);
        var paid = Assert.IsType<RoundStep.Moved>(won.Next.Elapsed(TableClock(won, TimeSpan.FromSeconds(15)).Token)).Finished!;
        Assert.Equal([new SeatResult(3, 3_980, 20), new SeatResult(7, -1_000, 0)], paid.Seats);
        Assert.Equal((1_000L, 20L, 3_000L), (paid.Collected, paid.Rake, paid.HousePaid));
        Assert.Equal(TimeSpan.FromSeconds(6.5), paid.ResultPhase);
    }

    [Fact]
    public void A_seat_coming_back_reads_its_own_three_cards_how_many_were_dealt_in_and_what_is_left_of_the_reveal()
    {
        var step = Reveal(Begun(), 0, "9s");
        var frame = step.Next.ViewOf(1, ThreeAtTable, TimeSpan.FromSeconds(10));
        Assert.Equal(1, frame.Seat);
        var payload = (JsonObject)JsonNode.Parse(FrameAssert.Json(frame.ToWire()))!.AsArray()[1]!;
        Assert.Equal((202L, 4L, 10_000L, true), (payload["cmd"]!.GetValue<long>(), payload["gS"]!.GetValue<long>(), payload["rmT"]!.GetValue<long>(), payload["re"]!.GetValue<bool>()));
        var rows = payload["ps"]!.AsArray().Select(row => (JsonObject)row!).ToList();
        Assert.Equal(["1001", "1002", "1003", "1004"], rows.Select(row => row["uid"]!.GetValue<string>()));

        // Its own row alone carries cards — all three, in deal order — and rr, the seats dealt in. 9♠ that seat 0 turned is not there.
        Assert.Equal("[0,11,17]", rows[1]["cs"]!.ToJsonString());
        Assert.Equal(3, rows[1]["rr"]!.GetValue<long>());
        Assert.All(new[] { rows[0], rows[2], rows[3] }, row => Assert.False(row.ContainsKey("cs") || row.ContainsKey("rr")));
        Assert.Equal([2L, 2L, 2L, 0L], rows.Select(row => row["pS"]!.GetValue<long>()));
        Assert.Equal([true, true, true, false], rows.Select(row => row["pi"]!.GetValue<bool>()));

        // Another seat's: its own hand, not this one's. rmT within the reveal.
        var other = FrameAssert.Json(step.Next.ViewOf(2, ThreeAtTable, TimeSpan.FromSeconds(20)).ToWire());
        Assert.Contains("\"cs\":[50,36,27],\"rr\":3", other, StringComparison.Ordinal);
        Assert.DoesNotContain("[0,11,17]", other, StringComparison.Ordinal);
        Assert.Contains("\"rmT\":15000,", other, StringComparison.Ordinal);
        Assert.Contains("\"rmT\":0,", FrameAssert.Json(step.Next.ViewOf(0, ThreeAtTable, TimeSpan.Zero).ToWire()), StringComparison.Ordinal);
    }

    // ---- Total: anything a player sends, at any moment.

    [Fact]
    public void Anything_a_player_sends_is_a_step_a_refusal_or_silence_every_round_ends_and_only_cards_a_seat_turned_are_told()
    {
        var random = new Random(20261217);
        var commands = new long[] { CaoRuaWire.Revealed, CaoRuaWire.Revealed, CaoRuaWire.Revealed, CaoRuaWire.Revealed, 603, 5 };
        var (moved, refused, silent, early, paid) = (0, 0, 0, 0, 0);
        for (var round = 0; round < 1_500; round++)
        {
            var count = random.Next(2, 10);
            var seats = Enumerable.Range(0, 9).OrderBy(_ => random.Next()).Take(count).Order()
                .Select(seat => new DealtSeat(seat, 1001 + seat)).ToImmutableArray();
            var stake = Game.Rules.Stakes[random.Next(Game.Rules.Stakes.Length)];
            var step = Assert.IsType<RoundStep.Moved>(Game.Deal(new DealRequest(seats, stake, null), new SeededRandom(random.Next())).Begin());

            // The hands as the deal told them, each to its own seat.
            var hands = step.Tell.OfType<Narration.Private>().ToDictionary(
                told => told.Frame.Seat, told => told.Frame.ToWire()[1]!["cs"]!.AsArray().Select(code => (int)code!.GetValue<long>()).ToArray());
            Assert.Equal(seats.Select(dealt => dealt.Seat), hands.Keys.Order());
            var told = seats.ToDictionary(dealt => dealt.PlayerId, _ => new List<int>());
            var clock = Assert.IsType<ClockRequest.For>(step.Clock);
            var stale = new List<ClockToken>();
            for (var calls = 0; step.Finished is null; calls++)
            {
                Assert.True(calls < 500, "the round does not end");
                var seat = seats[random.Next(seats.Length)].Seat;
                RoundStep next = random.Next(25) == 0 ? step.Next.Elapsed(clock.Token)
                    : stale.Count > 0 && random.Next(8) == 0 ? step.Next.Elapsed(stale[random.Next(stale.Count)])
                    : step.Next.Handle(seat, commands[random.Next(commands.Length)], Garbage(random, hands[seat], hands));
                switch (next)
                {
                    case RoundStep.Moved m:
                        moved++;
                        foreach (var narration in m.Tell)
                        {
                            // A 1504, to everybody, of the seat that sent it: cards of its own hand nobody was told.
                            var frame = Assert.IsType<Narration.Public>(narration).Frame.ToWire()[1]!;
                            Assert.Equal(CaoRuaWire.Revealed, frame["cmd"]!.GetValue<long>());
                            Assert.Equal((1001 + seat).ToString(System.Globalization.CultureInfo.InvariantCulture), frame["uid"]!.GetValue<string>());
                            var cards = frame["cs"]!.AsArray().Select(code => (int)code!.GetValue<long>()).ToList();
                            Assert.All(cards, code => Assert.Contains(code, hands[seat]));
                            Assert.Empty(cards.Intersect(told[1001 + seat]));
                            told[1001 + seat].AddRange(cards);
                        }

                        if (m.Clock is ClockRequest.For again)
                        {
                            // A new clock only when every seat has turned its three cards: the second before the end.
                            Assert.Equal(CaoRuaClock.AllRevealed, again.After);
                            Assert.All(told.Values, cards => Assert.Equal(3, cards.Count));
                            stale.Add(clock.Token);
                            clock = again;
                            early++;
                        }

                        step = m;
                        break;
                    case RoundStep.Refused r:
                        refused++;
                        Assert.Equal(CaoRuaWords.BadCards, r.Words);
                        break;
                    case RoundStep.Unchanged:
                        silent++;
                        break;
                    default:
                        Assert.Fail($"A step of {next.GetType().Name}.");
                        break;
                }
            }

            // The money: within the hold, the house's three stakes to the seat of J♥ Q♥ K♥ alone; the record holds every card told.
            var end = step.Finished;
            var hearts = hands.Values.Any(hand => hand.Order().SequenceEqual([43, 47, 51]));
            Assert.Equal(hearts ? 3 * stake : 0, end.HousePaid);
            Assert.Equal(end.HousePaid, end.Seats.Sum(seat => seat.Net) + end.Rake);
            Assert.All(end.Seats, seat => Assert.True(seat.Net >= -Game.HoldFor(stake, count), $"seat {seat.Seat} lost {seat.Net}"));
            paid += hearts ? 1 : 0;
            var record = RoundTranscript.Decode(end.Record.Format, end.Record.Bytes.Span);
            Assert.Equal(told.Values.Sum(cards => cards.Count), record.Reveals.Length);
        }

        Assert.True(moved > 5_000 && refused > 5_000 && silent > 2_000 && early > 100, $"{moved} moves, {refused} refusals, {silent} silent, {early} early ends, {paid} paid by the house");
    }

    // A body as a client could send it — mostly codes of the seat's own hand, now and then another seat's, or no reveal at all.
    private static JsonObject Garbage(Random random, int[] own, Dictionary<int, int[]> hands)
    {
        var body = new JsonObject();
        switch (random.Next(10))
        {
            case 0:
                body["cs"] = own[random.Next(3)];
                break;
            case 1:
                body["cs"] = new JsonArray(hands.Values.ElementAt(random.Next(hands.Count))[random.Next(3)]);
                break;
            case 2:
                body["cs"] = new JsonArray("7");
                break;
            case 3:
                body["cs"] = new JsonArray(random.Next(-5, 60));
                break;
            case 4:
                break;
            case 5:
                body["cs"] = new JsonArray([.. own.Select(code => (JsonNode)code), own[0]]);
                break;
            default:
                body["cs"] = new JsonArray([.. own.OrderBy(_ => random.Next()).Take(random.Next(1, 4)).Select(code => (JsonNode)code)]);
                break;
        }

        return (JsonObject)WireCodec.DecodeJson(Encoding.UTF8.GetBytes(body.ToJsonString()))!;
    }
}
