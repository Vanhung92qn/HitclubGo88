using System.Text.Json.Nodes;
using Games.TienLen;
using Games.TienLen.LightBombs;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using static Platform.GameHost.Tests.TienLen.TestCards;
using static Platform.GameHost.Tests.TienLen.TestTables;

namespace Platform.GameHost.Tests.TienLen;

/// <summary>
/// Tiến Lên Miền Nam behind seam 2 (docs/THIET-KE-P6.md §5.1, §5.10, §9 P6.5a), through the two interfaces alone: what
/// the game states of its tables, and a round as a value — what it tells for each thing the rules say happened, what it
/// answers to anything a player sends, its clocks, a seat's snapshot, and its end. The same game at a real table, by
/// the thousand rounds, is <see cref="TienLenTableRunTests"/>.
/// </summary>
public sealed class TienLenGameTests
{
    private static readonly TienLenGame Game = new(global::Games.TienLen.TienLenVariants.LightBombsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin);

    // Seat 0 (to play first) and seat 1, with the cards a test needs in front; everything else is the weakest cards left.
    private static RoundStep.Moved Begun(Deal deal, long stake = 1_000, bool opening = false) =>
        Assert.IsType<RoundStep.Moved>(Game.Deal(Request(deal, stake, opening), new DealingSource(deal)).Begin());

    private static RoundStep.Moved Moved(RoundStep.Moved from, int seat, string? cards) =>
        Assert.IsType<RoundStep.Moved>(cards is null ? from.Next.Handle(seat, TienLenWire.Pass, Pass()) : from.Next.Handle(seat, TienLenWire.Play, Play(cards)));

    private static string Told(Narration narration) => narration switch
    {
        Narration.Public told => FrameAssert.Json(told.Frame.ToWire()),
        Narration.Private told => FrameAssert.Json(told.Frame.ToWire()),
        _ => throw new Xunit.Sdk.XunitException("Tiến Lên tells a frame to everybody or to one seat."),
    };

    // ---- What the game states.

    [Fact]
    public void The_game_states_its_tables_as_the_owner_decided()
    {
        Assert.Equal(1, Game.GameId);
        var rules = Game.Rules;
        Assert.Equal<IEnumerable<int>>([2, 4], rules.TableSizes);
        // The fifteen tiles of the client's table list (TableListView.ts:411), all served (the owner's answer 8).
        Assert.Equal<IEnumerable<long>>(
            [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000],
            rules.Stakes);
        Assert.Equal(2, rules.MinimumPlayers);
        Assert.IsType<StartPolicy.OwnerStarts>(rules.Start);
        Assert.Equal(1, rules.RulesVersion);
        Assert.Equal(200, rules.RakeBasisPoints);
        Assert.Equal(TimeSpan.FromSeconds(5), rules.ResultDisplay);

        // The client draws the fifteen tiles itself and adds the players of the rows to them (TableListView.ts:414-441).
        Assert.Equal(TableListing.PoolsWithPlayers, rules.Listing);

        // Its own two commands; the frame keeps ready, chat and report, and treats every command of a game as a move.
        Assert.Equal([253L, 254L], Game.RoomCommands.Order());
        var commands = TableCommands.For(Game);
        Assert.Equal(1, commands.GameId);
        Assert.Equal([5L, 102L, 106L, 253L, 254L], commands.Commands.Keys.Order());
        Assert.All(commands.Commands.Values.Where(command => command.Command is not (102 or 106)), command => Assert.Equal(QueueClass.Ordered, command.Queue));
        Assert.Same(TableCommands.MoveBudget, commands.Commands[TienLenWire.Play].Budget);
        Assert.Same(TableCommands.MoveBudget, commands.Commands[TienLenWire.Pass].Budget);
    }

    [Fact]
    public void A_seat_is_held_for_the_most_it_can_lose_one_hundred_stakes_whoever_is_dealt_in()
    {
        foreach (var stake in Game.Rules.Stakes)
        {
            foreach (var dealt in new[] { 2, 3, 4 })
            {
                var hold = Game.HoldFor(stake, dealt);
                Assert.Equal(100 * stake, hold);
                Assert.Equal(LightBombsRules.Prices.MaximumLoss(stake, dealt), hold);
                Assert.True(hold >= stake && hold <= (1L << 53) - 1);
            }
        }
    }

    [Fact]
    public void A_round_is_told_whether_it_is_the_tables_opening_round_and_the_table_remembers_only_that_one_was_dealt()
    {
        // Seat 0 holds the four threes: an instant win of a table's OPENING round, and of no other.
        const string Threes = "3s 3c 3d 3h 5s 6c 8d 9h Js Qc Kd Ah 2s";
        const string Plain = "4s 4h 5c 6s 7d 8h 9s 10c Jd Qh Ks Ac 2d";
        var deal = DealOf(firstSeat: 1, Threes, Plain);
        var opening = Request(deal, opening: true);
        Assert.Null(opening.Memory);
        Assert.Equal("""{"opening":true}""", Game.ParametersOf(opening));

        var won = Assert.IsType<RoundStep.Moved>(Game.Deal(opening, new DealingSource(deal)).Begin());
        var end = won.Finished ?? throw new Xunit.Sdk.XunitException("Four threes win a table's opening round at the deal.");
        Assert.Equal((int)InstantWinKind.FourThrees, (long)end.Result.Tell(Paid(end)).ToWire()[1]!["ps"]![0]!["whR"]!);
        Assert.NotNull(end.Memory);

        // The same deal at the same table's NEXT round - the memory the first round handed back - is played.
        var next = opening with { Memory = end.Memory };
        Assert.Equal("""{"opening":false}""", Game.ParametersOf(next));
        var played = Assert.IsType<RoundStep.Moved>(Game.Deal(next, new DealingSource(deal)).Begin());
        Assert.Null(played.Finished);
        Assert.Equal(1, Assert.IsType<ClockRequest.For>(played.Clock).Seat);

        // And the four twos the other way round: played in the opening round, an instant win afterwards.
        var twos = DealOf(firstSeat: 1, "2s 2c 2d 2h 4s 5c 6s 7d 8h 10s Jc Kd Ah", "3s 3h 4c 4d 5d 6h 7s 8c 9d 10h Js Qc Ks");
        Assert.Null(Assert.IsType<RoundStep.Moved>(Game.Deal(Request(twos, opening: true), new DealingSource(twos)).Begin()).Finished);
        var later = Assert.IsType<RoundStep.Moved>(Game.Deal(Request(twos, opening: true) with { Memory = end.Memory }, new DealingSource(twos)).Begin());
        Assert.Equal((int)InstantWinKind.FourTwos, (long)later.Finished!.Result.Tell(Paid(later.Finished)).ToWire()[1]!["ps"]![0]!["whR"]!);

        // The memory says nothing of who won - "the first turn is random even when you have just won the round before"
        // (the rule sheet), and the deal draws it anew: a round another seat won leaves the very same memory.
        var swapped = DealOf(firstSeat: 0, Plain, Threes);
        var other = Assert.IsType<RoundStep.Moved>(Game.Deal(Request(swapped, opening: true), new DealingSource(swapped)).Begin());
        Assert.Equal("1002", (string)other.Finished!.Result.Tell(Paid(other.Finished)).ToWire()[1]!["ps"]!.AsArray().Single(row => row!["whR"] is not null)!["uid"]!);
        Assert.Same(end.Memory, other.Finished.Memory);
        Assert.Same(end.Memory, later.Finished.Memory);
    }

    [Fact]
    public void A_deal_draws_fifty_two_numbers_from_the_frames_source_and_nothing_else_decides_it()
    {
        var deal = DealWith(firstSeat: 3, (0, "5s"), (1, "6s"), (3, "7s"));
        var source = new DealingSource(deal);

        var begun = Assert.IsType<RoundStep.Moved>(Game.Deal(Request(deal), source).Begin());

        // 51 for the shuffle, one for the seat that plays first: the planned deal, exactly.
        Assert.Equal((52, 0), (source.Drawn, source.Left));
        Assert.Equal(3, Assert.IsType<ClockRequest.For>(begun.Clock).Seat);
        Assert.Equal(
            deal.Hands.Select(hand => $"{hand.Seat}:{Wire(hand.Hand)}"),
            begun.Tell.Select(told => Assert.IsType<Narration.Private>(told).Frame).Select(frame => $"{frame.Seat}:{frame.ToWire()[1]!["cs"]!.ToJsonString()}"));

        // A source that answers outside its bound deals nothing: the rules fail closed (CLAUDE.md rule 16).
        Assert.Throws<InvalidOperationException>(() => Game.Deal(Request(deal), new OutOfBounds()));
    }

    // ---- The deal → 250.

    [Fact]
    public void The_deal_is_told_to_each_seat_alone_its_own_thirteen_cards_weakest_first()
    {
        var deal = DealOf(
            firstSeat: 1,
            "3s 4c 5d 6h 7s 8c 9d 10h Js Qc Kd Ah 2s",
            "3c 4d 5h 6s 7c 8d 9h 10s Jc Qd Kh As 2c",
            "3d 4h 5s 6c 7d 8h 9s 10c Jd Qh Ks Ac 2d");

        // (Each hand holds every rank: at any round but a table's opening one that wins at the deal, and no 250 is told.)
        var begun = Begun(deal, opening: true);

        Assert.Equal(
            [
                """[5,{"cmd":250,"cs":[8,13,18,23,24,29,34,39,40,45,50,3,4],"tP":{"uid":"1002"},"lpi":["1001","1002","1003"]}]""",
                """[5,{"cmd":250,"cs":[9,14,19,20,25,30,35,36,41,46,51,0,5],"tP":{"uid":"1002"},"lpi":["1001","1002","1003"]}]""",
                """[5,{"cmd":250,"cs":[10,15,16,21,26,31,32,37,42,47,48,1,6],"tP":{"uid":"1002"},"lpi":["1001","1002","1003"]}]""",
            ],
            begun.Tell.Select(Told));
        Assert.Equal([0, 1, 2], begun.Tell.Select(told => Assert.IsType<Narration.Private>(told).Frame.Seat));

        // The first turn's clock: the bar, the margin after it, and the client's own deal animation before it.
        var clock = Assert.IsType<ClockRequest.For>(begun.Clock);
        Assert.Equal((1, TimeSpan.FromMilliseconds(20_000 + 1_000 + 2_500)), (clock.Seat, clock.After));
        Assert.Equal(TienLenClock.FirstTurn, clock.After);
        Assert.Null(begun.MachineMoveFor);
        Assert.Null(begun.Finished);

        // A round begins once: the round after it has nothing to begin.
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Begin());
    }

    // ---- A player's move → 251, or words.

    [Fact]
    public void A_play_is_told_to_everybody_as_the_combination_the_rules_took_and_a_pass_as_a_pass()
    {
        var begun = Begun(DealWith(firstSeat: 0, (0, "5d 6c 7h"), (1, "8s 8c"), (2, "9s")));

        // Sent strongest card first: told weakest first.
        var played = Moved(begun, seat: 0, "7h 5d 6c");
        Assert.Equal(["""[5,{"cmd":251,"fP":{"uid":"1001","pS":1,"dCs":[18,21,27]},"tP":{"uid":"1002"}}]"""], played.Tell.Select(Told));
        Assert.IsType<Narration.Public>(Assert.Single(played.Tell));
        var clock = Assert.IsType<ClockRequest.For>(played.Clock);
        Assert.Equal((1, TimeSpan.FromSeconds(21)), (clock.Seat, clock.After));
        Assert.Equal(TienLenClock.Turn, clock.After);
        Assert.Null(played.MachineMoveFor);
        Assert.Null(played.Finished);

        // A pass: its own shape, no cards at all.
        var passed = Moved(played, seat: 1, cards: null);
        Assert.Equal(["""[5,{"cmd":251,"fP":{"uid":"1002","pS":2},"tP":{"uid":"1003"}}]"""], passed.Tell.Select(Told));
        Assert.Equal(2, Assert.IsType<ClockRequest.For>(passed.Clock).Seat);

        // The pass that ends the trick: ONE frame, the same shape — the client counts passes, nothing says "new trick".
        var reset = Moved(passed, seat: 2, cards: null);
        Assert.Equal(["""[5,{"cmd":251,"fP":{"uid":"1003","pS":2},"tP":{"uid":"1001"}}]"""], reset.Tell.Select(Told));
        Assert.Equal(0, Assert.IsType<ClockRequest.For>(reset.Clock).Seat);

        // Every step asked for a clock of its own: no two tokens are the same.
        Assert.Equal(4, new[] { begun, played, passed, reset }.Select(step => ((ClockRequest.For)step.Clock).Token).Distinct().Count());
    }

    public static TheoryData<string, int, long, string, string> Refusals => new()
    {
        // The seat to act is seat 0, which leads: 3♠ 3♣ 4♠ … Seat 1 holds 3♦ and the rest.
        { "a play out of turn", 1, 253, """{"cs":[10]}""", TienLenWords.NotYourTurn },
        { "a pass out of turn", 1, 254, "{}", TienLenWords.NotYourTurn },
        { "garbage out of turn", 1, 253, """{"cs":"x"}""", TienLenWords.NotYourTurn },
        { "a pass by the seat that leads", 0, 254, "{}", TienLenWords.MustLead },
        { "no cs", 0, 253, "{}", TienLenWords.BadPlay },
        { "cs null", 0, 253, """{"cs":null}""", TienLenWords.BadPlay },
        { "cs a number", 0, 253, """{"cs":8}""", TienLenWords.BadPlay },
        { "cs a string", 0, 253, """{"cs":"8"}""", TienLenWords.BadPlay },
        { "cs an object", 0, 253, """{"cs":{"0":8}}""", TienLenWords.BadPlay },
        { "cs empty", 0, 253, """{"cs":[]}""", TienLenWords.BadPlay },
        { "a card as text", 0, 253, """{"cs":["8"]}""", TienLenWords.BadPlay },
        { "a card as an array", 0, 253, """{"cs":[[8]]}""", TienLenWords.BadPlay },
        { "a card null", 0, 253, """{"cs":[null]}""", TienLenWords.BadPlay },
        { "a card true", 0, 253, """{"cs":[true]}""", TienLenWords.BadPlay },
        { "half a card", 0, 253, """{"cs":[8.5]}""", TienLenWords.BadPlay },
        { "a card below the deck", 0, 253, """{"cs":[-1]}""", TienLenWords.BadPlay },
        { "a card above the deck", 0, 253, """{"cs":[52]}""", TienLenWords.BadPlay },
        { "a card far above the deck", 0, 253, """{"cs":[1099511627776]}""", TienLenWords.BadPlay },
        { "a card beyond any number", 0, 253, """{"cs":[1e40]}""", TienLenWords.BadPlay },
        { "a card twice", 0, 253, """{"cs":[8,8]}""", TienLenWords.BadPlay },
        { "fourteen cards", 0, 253, """{"cs":[8,9,12,16,20,24,28,32,36,40,44,48,0,4]}""", TienLenWords.BadPlay },
        { "a card the seat does not hold", 0, 253, """{"cs":[10]}""", TienLenWords.BadPlay },
        { "cards that make no combination", 0, 253, """{"cs":[8,12]}""", TienLenWords.BadPlay },
        { "a command that is not the game's", 0, 900, """{"cs":[8]}""", TienLenWords.BadPlay },
        { "the frame's own command", 0, 5, "{}", TienLenWords.BadPlay },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void Whatever_is_wrong_with_what_a_player_sends_is_answered_with_the_contracts_words_and_changes_nothing(string what, int seat, long command, string body, string words)
    {
        var begun = Begun(DealWith(firstSeat: 0, (0, "3s 3c 4s"), (1, "3d")));
        var decoded = (JsonObject)JsonNode.Parse(body)!;
        decoded["cmd"] = command;

        var refused = Assert.IsType<RoundStep.Refused>(begun.Next.Handle(seat, command, decoded));

        Assert.True(words == refused.Words, $"{what}: \"{refused.Words}\"");

        // The round is the value it was: the seat that leads still leads, and its pair is still taken.
        var after = Assert.IsType<RoundStep.Moved>(begun.Next.Handle(0, TienLenWire.Play, Play("3c 3s")));
        Assert.Equal(["""[5,{"cmd":251,"fP":{"uid":"1001","pS":1,"dCs":[8,9]},"tP":{"uid":"1002"}}]"""], after.Tell.Select(Told));
    }

    [Fact]
    public void The_three_sentences_are_the_contracts_and_a_play_that_does_not_beat_the_table_is_refused_like_any_bad_play()
    {
        // docs/HOP-DONG-TIEN-LEN.md §12, rows h, i, j — i is the client's own sentence (TienLenFullScreenGameView.ts:461-463).
        Assert.Equal("Chưa tới lượt của bạn.", TienLenWords.NotYourTurn);
        Assert.Equal("Bài đánh không hợp lệ!", TienLenWords.BadPlay);
        Assert.Equal("Bạn đang được đánh trước, hãy ra bài.", TienLenWords.MustLead);

        var led = Moved(Begun(DealWith(firstSeat: 0, (0, "9s"), (1, "8s 10s"))), seat: 0, "9s");
        Assert.Equal(TienLenWords.BadPlay, Assert.IsType<RoundStep.Refused>(led.Next.Handle(1, TienLenWire.Play, Play("8s"))).Words);
        Assert.IsType<RoundStep.Moved>(led.Next.Handle(1, TienLenWire.Play, Play("10s")));

        // A seat that was not dealt in, and a round that is over, are refused too — whatever the frame lets through.
        Assert.IsType<RoundStep.Refused>(led.Next.Handle(seat: 3, TienLenWire.Pass, Pass()));
        Assert.IsType<RoundStep.Refused>(led.Next.Handle(seat: -1, TienLenWire.Play, Play("8s")));
    }

    [Fact]
    public void A_card_code_is_read_as_both_codecs_deliver_it_and_other_keys_of_the_body_are_not_read()
    {
        var begun = Begun(DealWith(firstSeat: 0, (0, "3s 3c 4s"), (1, "3d")));

        // As MessagePack and as JSON decode the client's frame; and a whole number written with a fraction ("8.0").
        foreach (var body in new[]
        {
            (JsonObject)Platform.Protocol.WireCodec.DecodeMessagePack(Platform.Protocol.WireCodec.EncodeMessagePack(Play("3s 3c")))!,
            (JsonObject)Platform.Protocol.WireCodec.DecodeJson("""{"cmd":253,"cs":[8,9]}"""u8.ToArray())!,
            (JsonObject)JsonNode.Parse("""{"cmd":253,"cs":[8.0,9],"x":[1,2,3],"uid":"1002"}""")!,
        })
        {
            var taken = Assert.IsType<RoundStep.Moved>(begun.Next.Handle(0, TienLenWire.Play, body));
            Assert.Equal("[8,9]", Assert.IsType<Narration.Public>(Assert.Single(taken.Tell)).Frame.ToWire()[1]!["fP"]!["dCs"]!.ToJsonString());
        }

        // A pass has nothing to read: whatever comes with it, it is a pass.
        var led = Moved(begun, 0, "3s");
        Assert.IsType<RoundStep.Moved>(led.Next.Handle(1, TienLenWire.Pass, (JsonObject)JsonNode.Parse("""{"cmd":254,"cs":"x","n":[[]]}""")!));
    }

    /// <summary>
    /// Totality at the seam: thousands of arbitrary bodies, commands and seats against rounds in mid-game. Not one
    /// throws; each is answered with one of the three sentences, or it is a move — and it is a move exactly when the
    /// rules take the same cards from the same seat (the rules are asked through their own door, not through the game).
    /// </summary>
    [Fact]
    public void Anything_at_all_sent_to_a_round_in_mid_game_is_a_refusal_in_the_contracts_words_or_a_move_the_rules_take()
    {
        var random = new Random(20261010);
        string[] words = [TienLenWords.NotYourTurn, TienLenWords.BadPlay, TienLenWords.MustLead];
        var refused = new Dictionary<string, int>();
        var moved = 0;
        for (var round = 0; round < 300; round++)
        {
            var players = 2 + random.Next(3);
            int[] seats = [.. Enumerable.Range(0, 4).OrderBy(_ => random.Next()).Take(players).Order()];
            var deal = Deal.Shuffle(seats, new Seeded(random.Next()));
            var shadow = Round.Start(deal, LightBombsRules.OtherRounds).State;
            var step = Begun(deal);
            for (var sent = 0; sent < 120 && step.Finished is null; sent++)
            {
                var turn = shadow.TurnSeat!.Value;
                var seat = random.Next(4) == 0 ? random.Next(-1, 5) : turn;
                var (command, body, codes) = Anything(random, shadow, turn);

                var answer = step.Next.Handle(seat, command, body);

                // What the rules say of the same seat and the same cards.
                var rules = command == TienLenWire.Pass ? Round.Pass(shadow, seat) : command == TienLenWire.Play ? Round.Play(shadow, seat, codes) : null;
                switch (answer)
                {
                    case RoundStep.Refused said:
                        Assert.Contains(said.Words, words);
                        Assert.True(rules is null || !rules.Accepted, $"round {round}: seat {seat} sent {command} {body.ToJsonString()}, a move the rules take, and was refused");
                        refused[said.Words] = refused.GetValueOrDefault(said.Words) + 1;
                        break;
                    case RoundStep.Moved taken:
                        Assert.True(rules is { Accepted: true }, $"round {round}: seat {seat} sent {command} {body.ToJsonString()}, which the rules refuse, and it was taken");
                        shadow = rules.State;
                        step = taken;
                        moved++;
                        break;
                    default:
                        throw new Xunit.Sdk.XunitException($"A command was answered {answer.GetType().Name}.");
                }
            }
        }

        Assert.True(moved > 3_000 && words.All(said => refused.GetValueOrDefault(said) > 300), $"{moved} moves; refused: {string.Join(", ", refused.Select(pair => $"{pair.Value} × \"{pair.Key}\""))}");
    }

    /// <summary>
    /// Numbers at the edge of what a frame can carry, from every kind of seat — the seat to act, a seat that waits, a
    /// seat that was not dealt in, a seat that is no seat (review rg1): each is refused and nothing throws. Among them
    /// 2³² + 8, which a careless narrowing would read as the three of spades the seat holds.
    /// </summary>
    [Fact]
    public void A_card_that_is_no_number_a_frame_can_mean_and_a_seat_that_is_no_seat_are_refused_and_nothing_throws()
    {
        var begun = Begun(DealWith(firstSeat: 0, (0, "3s 4s 5s"), (1, "6h 7h")));
        string[] cards =
        [
            "1e400", "-1e400", "9223372036854775807", "9223372036854775808", "18446744073709551616", "-9223372036854775809",
            "4294967304", "-4294967288", "0.0000001", "8,\"x\"", "8,8.0", "{\"a\":8}",
        ];
        foreach (var seat in new[] { 0, 1, 2, -1, 99, int.MaxValue, int.MinValue })
        {
            foreach (var card in cards)
            {
                var body = (JsonObject)JsonNode.Parse($$"""{"cmd":253,"cs":[{{card}}]}""")!;
                Assert.IsType<RoundStep.Refused>(begun.Next.Handle(seat, TienLenWire.Play, body));
                Assert.IsType<RoundStep.Refused>(begun.Next.Handle(seat, TienLenWire.Pass, body));
                Assert.IsType<RoundStep.Refused>(begun.Next.Handle(seat, 9_999, body));
            }
        }

        // The seat to act still holds its three of spades, and still leads.
        Assert.IsType<RoundStep.Moved>(begun.Next.Handle(0, TienLenWire.Play, Play("3s")));

        // And a clock of nobody: nothing.
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Elapsed(new ClockToken(0)));
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Elapsed(new ClockToken(long.MaxValue)));
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Elapsed(new ClockToken(long.MinValue)));
    }

    // ---- The clock → the machine's move.

    [Fact]
    public void A_clock_that_runs_out_makes_the_machines_move_for_its_seat_and_a_clock_of_before_makes_nothing()
    {
        var begun = Begun(DealWith(firstSeat: 0, (0, "3s 9d"), (1, "8s")));
        var first = Assert.IsType<ClockRequest.For>(begun.Clock);

        // Not this round's clock: nothing.
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Elapsed(new ClockToken(first.Token.Value + 1)));
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Elapsed(new ClockToken(first.Token.Value - 1)));

        // The seat that leads: its lowest card alone, told as any play is — nothing says the machine made it.
        var led = Assert.IsType<RoundStep.Moved>(begun.Next.Elapsed(first.Token));
        Assert.Equal(["""[5,{"cmd":251,"fP":{"uid":"1001","pS":1,"dCs":[8]},"tP":{"uid":"1002"}}]"""], led.Tell.Select(Told));
        Assert.Equal(0, led.MachineMoveFor);
        var second = Assert.IsType<ClockRequest.For>(led.Clock);
        Assert.Equal((1, TienLenClock.Turn), (second.Seat, second.After));

        // The clock of the turn before is no clock of the round after it.
        Assert.IsType<RoundStep.Unchanged>(led.Next.Elapsed(first.Token));

        // A seat that may pass: a pass. A full turn for every seat, absent or not.
        var passed = Assert.IsType<RoundStep.Moved>(led.Next.Elapsed(second.Token));
        Assert.Equal(["""[5,{"cmd":251,"fP":{"uid":"1002","pS":2},"tP":{"uid":"1001"}}]"""], passed.Tell.Select(Told));
        Assert.Equal(1, passed.MachineMoveFor);
        Assert.Equal(TienLenClock.Turn, Assert.IsType<ClockRequest.For>(passed.Clock).After);

        // A player's own move is not the machine's, and the clock it ended is not the round's any more.
        var own = Moved(passed, seat: 0, "9d");
        Assert.Null(own.MachineMoveFor);
        Assert.IsType<RoundStep.Unchanged>(own.Next.Elapsed(((ClockRequest.For)passed.Clock).Token));
    }

    [Fact]
    public void A_round_played_by_the_clock_alone_ends_and_every_one_of_its_moves_is_marked_as_the_machines()
    {
        var deal = Deal.Shuffle([0, 1, 3], new Seeded(7));
        var step = Begun(deal);
        var moves = 0;
        while (step.Finished is null)
        {
            var clock = Assert.IsType<ClockRequest.For>(step.Clock);
            step = Assert.IsType<RoundStep.Moved>(step.Next.Elapsed(clock.Token));
            Assert.Equal(clock.Seat, step.MachineMoveFor);
            moves++;
        }

        // The first seat leads thirteen times and everybody passes: 13 plays, 2 × 12 passes.
        Assert.Equal(13 + 24, moves);
        var record = RoundTranscript.Decode(step.Finished.Record.Format, step.Finished.Record.Bytes.Span);
        Assert.Equal(moves, record.Moves.Length);
        Assert.All(record.Moves, move => Assert.True(move.ByMachine));
    }

    [Fact]
    public void A_step_never_changes_the_round_it_was_asked_of()
    {
        var begun = Begun(DealWith(firstSeat: 0, (0, "3s 4s"), (1, "5s 6s")));
        var early = begun.Next;
        var firstAnswer = Told(Assert.Single(Assert.IsType<RoundStep.Moved>(early.Handle(0, TienLenWire.Play, Play("3s"))).Tell));

        // The round goes on from the same value, a long way.
        var step = begun;
        foreach (var (seat, cards) in new (int, string?)[] { (0, "4s"), (1, "5s"), (0, null), (1, "6s"), (0, null) })
        {
            step = Moved(step, seat, cards);
        }

        // The early value answers as it did: same move, same frame, same view, same clock.
        Assert.Equal(firstAnswer, Told(Assert.Single(Assert.IsType<RoundStep.Moved>(early.Handle(0, TienLenWire.Play, Play("3s"))).Tell)));
        Assert.IsType<RoundStep.Refused>(early.Handle(1, TienLenWire.Play, Play("5s")));
        Assert.Equal(13, early.ViewOf(1, Snapshot(0, 1), TimeSpan.FromSeconds(5)).ToWire()[1]!["ps"]![1]!["cs"]!.AsArray().Count);
        Assert.Equal(11, step.Next.ViewOf(1, Snapshot(0, 1), TimeSpan.FromSeconds(5)).ToWire()[1]!["ps"]![1]!["cs"]!.AsArray().Count);
        Assert.IsType<RoundStep.Moved>(early.Elapsed(((ClockRequest.For)begun.Clock).Token));
    }

    // ---- A seat that comes back → 202 re:1.

    [Fact]
    public void A_seat_that_comes_back_reads_its_own_cards_and_of_the_others_a_status_and_a_count()
    {
        // Four at the table, seats 0, 1 and 3 dealt in; seat 2 watches. Seat 0 leads a pair, seat 1 beats it, seat 3 passes.
        var deal = DealWith(firstSeat: 0, (0, "5s 5c"), (1, "7s 7c"), (3, "3s"));
        var begun = Begun(deal, stake: 2_000);
        var step = Moved(Moved(Moved(begun, 0, "5c 5s"), 1, "7s 7c"), 3, cards: null);

        var view = step.Next.ViewOf(seat: 3, Snapshot(stake: 2_000, 0, 1, 2, 3), clockLeft: TimeSpan.FromMilliseconds(15_500));

        Assert.Equal(3, view.Seat);
        Assert.Equal(
            """[5,{"cmd":202,"b":2000,"gS":3,"rmT":14500,"aid":1,"Mu":4,"hpwd":false,"tfeg":5000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"p1001","m":500000,"C":true,"a":"/a/01.png","r":false,"pS":3,"rmC":11},"""
            + """{"uid":"1002","sit":1,"dn":"p1002","m":500000,"C":false,"a":"/a/01.png","r":false,"pS":1,"rmC":11},"""
            + """{"uid":"1003","sit":2,"dn":"p1003","m":500000,"C":false,"a":"/a/01.png","r":false,"pS":0,"rmC":0},"""
            + $$"""{"uid":"1004","sit":3,"dn":"p1004","m":500000,"C":false,"a":"/a/01.png","r":false,"pS":2,"rmC":13,"cs":{{Wire(deal.Hands[2].Hand)}}}"""
            + """],"re":1,"ldc":[24,25]}]""",
            FrameAssert.Json(view.ToWire()));

        // The seat to act, on the same moment: its own cards, and nobody else's.
        var toAct = step.Next.ViewOf(seat: 0, Snapshot(stake: 2_000, 0, 1, 2, 3), TimeSpan.FromMilliseconds(15_500)).ToWire()[1]!;
        Assert.Equal(["""{"pS":3,"rmC":11,"cs":11}""", """{"pS":1,"rmC":11}""", """{"pS":0,"rmC":0}""", """{"pS":2,"rmC":13}"""], toAct["ps"]!.AsArray().Select(Row));

        // After the trick is over: an empty table and no pass left.
        var reset = Moved(step, 0, cards: null);
        var after = reset.Next.ViewOf(seat: 3, Snapshot(stake: 2_000, 0, 1, 2, 3), TimeSpan.FromSeconds(21)).ToWire()[1]!;
        Assert.Equal("[]", after["ldc"]!.ToJsonString());
        Assert.Equal(["""{"pS":1,"rmC":11}""", """{"pS":3,"rmC":11}""", """{"pS":0,"rmC":0}""", """{"pS":1,"rmC":13,"cs":13}"""], after["ps"]!.AsArray().Select(Row));
    }

    [Theory]
    // What is left of the round's clock → rmT: the bar ends a margin before the clock, and never shows more than 20 s.
    [InlineData(23_500, 20_000)]
    [InlineData(21_600, 20_000)]
    [InlineData(21_000, 20_000)]
    [InlineData(20_999, 19_999)]
    [InlineData(15_500, 14_500)]
    [InlineData(1_001, 1)]
    [InlineData(1_000, 0)]
    [InlineData(400, 0)]
    [InlineData(0, 0)]
    public void What_is_left_of_a_turn_is_told_as_what_is_left_of_the_bar_the_client_draws(int clockLeft, int rmT)
    {
        var begun = Begun(DealWith(firstSeat: 0, (0, "5s"), (1, "7s")));

        var view = begun.Next.ViewOf(seat: 1, Snapshot(0, 1), TimeSpan.FromMilliseconds(clockLeft)).ToWire()[1]!;

        Assert.Equal(rmT, (long)view["rmT"]!);
        Assert.Equal(1, (long)view["re"]!);
        Assert.Equal(3, (long)view["gS"]!);
    }

    [Fact]
    public void There_is_a_view_for_a_seat_of_the_deal_and_for_no_other_and_no_seat_of_the_deal_may_leave()
    {
        var begun = Begun(DealWith(firstSeat: 0, (0, "5s"), (3, "7s")));

        Assert.Throws<ArgumentException>(() => begun.Next.ViewOf(seat: 1, Snapshot(0, 1, 3), TimeSpan.FromSeconds(5)));

        // A view of a seat whose player is not at the table as the frame draws it cannot be built.
        Assert.ThrowsAny<ArgumentException>(() => begun.Next.ViewOf(seat: 3, Snapshot(0, 1), TimeSpan.FromSeconds(5)).ToWire());

        Assert.False(begun.Next.MayLeave(0));
        Assert.False(begun.Next.MayLeave(3));
        Assert.True(begun.Next.MayLeave(1));
        Assert.True(begun.Next.MayLeave(2));
    }

    // ---- The end → RoundEnd, 252, the record.

    [Fact]
    public void A_round_that_is_played_out_ends_with_the_rules_settlement_its_record_and_a_result_built_from_the_settled_rows()
    {
        // Seat 1 leads everything it has in two plays; seat 0 and seat 3 never play a card.
        const string Run = "3c 4d 5c 6d 7c 8d 9c 10d Jc Qd Kc";
        var deal = new Deal(
            [
                new SeatHand(0, Cards("3s 3h 5s 6h 7s 8h 9s 10h Js Qh Ks Ah 2s")),
                new SeatHand(1, Cards(Run + " 2c 2d")),
                new SeatHand(3, Cards("3d 4c 5d 6c 7d 8c 9d 10c Jd Qc Kd Kh 2h")),
            ],
            firstSeat: 1);
        var begun = Begun(deal, stake: 1_000);
        var led = Moved(begun, 1, Run);
        var passed = Assert.IsType<RoundStep.Moved>(Assert.IsType<RoundStep.Moved>(led.Next.Elapsed(((ClockRequest.For)led.Clock).Token)).Next.Handle(0, TienLenWire.Pass, Pass()));

        var last = Moved(passed, 1, "2d 2c");

        // The step that ends the round tells nothing and asks for no clock: the result is told after the settlement.
        Assert.Empty(last.Tell);
        Assert.IsType<ClockRequest.None>(last.Clock);
        var end = last.Finished ?? throw new Xunit.Sdk.XunitException("Seat 1 played its last card.");

        // The money is the rules', seat by seat: both losers never played (26 cards) and hold a black two (3 more),
        // or a red one (6 more); the winner collects them less 2%.
        var outcome = new RoundTranscript(deal)
            .With(1, Move.Play(Cards(Run)), false).With(3, Move.Pass, true).With(0, Move.Pass, false).With(1, Move.Play(Cards("2c 2d")), false)
            .Replay(LightBombsRules.OtherRounds).Outcome!;
        var settled = CardCountSettlement.Settle(outcome, 1_000, 200);
        Assert.Equal(settled.Seats.Select(seat => new SeatResult(seat.Seat, seat.Net, seat.RakePaid)), end.Seats);
        Assert.Equal("0:-29000:0,1:59780:1220,3:-32000:0", string.Join(',', end.Seats.Select(seat => $"{seat.Seat}:{seat.Net}:{seat.RakePaid}")));
        Assert.Equal((61_000, 1_220), (end.Collected, end.Rake));
        Assert.Equal((settled.Collected, settled.Rake), (end.Collected, end.Rake));

        // The result phase: the client's own display of a result, and a margin.
        Assert.Equal(TimeSpan.FromMilliseconds(5_000 + 1_500), end.ResultPhase);

        // The record: the deal, every move, the machine's move marked.
        Assert.Equal(RoundTranscript.Format, end.Record.Format);
        var record = RoundTranscript.Decode(end.Record.Format, end.Record.Bytes.Span);
        Assert.Equal(deal.Hands, record.Deal.Hands);
        Assert.Equal(1, record.Deal.FirstSeat);
        Assert.Equal(
            [
                new RecordedMove(1, Move.Play(Cards(Run)), ByMachine: false),
                new RecordedMove(3, Move.Pass, ByMachine: true),
                new RecordedMove(0, Move.Pass, ByMachine: false),
                new RecordedMove(1, Move.Play(Cards("2c 2d")), ByMachine: false),
            ],
            record.Moves);

        // 252: the seat that went out is fP; every other seat of the deal has a row, by seat, with the cards it holds.
        var told = end.Result.Tell([new SeatPayout(0, -29_000, 471_000), new SeatPayout(1, 59_780, 359_780), new SeatPayout(3, -32_000, 68_000)]);
        Assert.Equal(
            """[5,{"cmd":252,"fP":{"uid":"1002","dCs":[5,6],"m":359780,"mX":59780},"ps":["""
            + $$"""{"uid":"1001","m":471000,"mX":-29000,"cs":{{Wire(deal.Hands[0].Hand)}}},"""
            + $$"""{"uid":"1004","m":68000,"mX":-32000,"cs":{{Wire(deal.Hands[2].Hand)}}}]}]""",
            FrameAssert.Json(told.ToWire()));
    }

    [Fact]
    public void An_instant_win_is_over_at_its_deal_with_a_longer_result_phase_and_a_result_of_every_hand()
    {
        // Seat 3 holds the four twos.
        var deal = DealWith(firstSeat: 0, (0, "3s"), (3, "2s 2c 2d 2h"));
        Assert.Null(InstantWins.Find(deal.Hands[0].Hand, LightBombsRules.OtherRounds.InstantWins));

        var begun = Begun(deal, stake: 500);

        Assert.Empty(begun.Tell);
        Assert.IsType<ClockRequest.None>(begun.Clock);
        Assert.Null(begun.MachineMoveFor);
        var end = begun.Finished ?? throw new Xunit.Sdk.XunitException("Four twos win at the deal.");
        Assert.Equal("0:-13000:0,3:12740:260", string.Join(',', end.Seats.Select(seat => $"{seat.Seat}:{seat.Net}:{seat.RakePaid}")));
        Assert.Equal((13_000, 260), (end.Collected, end.Rake));

        // The client deals by itself (2.5 s), then shows the result for tfeg + 2 s; and the margin.
        Assert.Equal(TimeSpan.FromMilliseconds(5_000 + 2_000 + 2_500 + 1_500), end.ResultPhase);
        Assert.Empty(RoundTranscript.Decode(end.Record.Format, end.Record.Bytes.Span).Moves);

        var told = end.Result.Tell(Paid(end));
        Assert.Equal(
            """[5,{"cmd":252,"ps":["""
            + $$"""{"uid":"1001","m":487000,"mX":-13000,"cs":{{Wire(deal.Hands[0].Hand)}}},"""
            + $$"""{"uid":"1004","m":512740,"mX":12740,"cs":{{Wire(deal.Hands[1].Hand)}},"whR":2}]}]""",
            FrameAssert.Json(told.ToWire()));

        // Nothing follows a round that is over: no move, no clock, no second beginning.
        Assert.IsType<RoundStep.Refused>(begun.Next.Handle(0, TienLenWire.Play, Play("3s")));
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Elapsed(new ClockToken(1)));
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Begin());
        Assert.False(begun.Next.MayLeave(0));
    }

    // The game's own keys of a row of a 202: its status, its count, and how many cards it shows.
    private static string Row(JsonNode? row) =>
        new JsonObject(row!.AsObject().Where(pair => pair.Key is "pS" or "rmC" or "cs")
            .Select(pair => KeyValuePair.Create(pair.Key, pair.Key == "cs" ? (JsonNode?)pair.Value!.AsArray().Count : pair.Value!.DeepClone()))).ToJsonString();

    private static TableSnapshot Snapshot(params int[] seats) => Snapshot(1_000, seats);

    private static TableSnapshot Snapshot(long stake, params int[] seats) => new(
        stake,
        TablePhase.Playing,
        Seats: 4,
        ResultMilliseconds: 5_000,
        [.. seats.Select(seat => new TableSeat(PlayerAt(seat), seat, "p" + PlayerAt(seat), 500_000, seat == 0, "/a/01.png", false))]);

    /// <summary>
    /// A command and a body: sometimes a legal move of the seat to act, sometimes a well-formed one that the rules may
    /// or may not take, mostly garbage. <c>Codes</c> is what a well-formed <c>cs</c> says, or null.
    /// </summary>
    private static (long Command, JsonObject Body, int[]? Codes) Anything(Random random, RoundState shadow, int turn)
    {
        switch (random.Next(10))
        {
            case 0 or 1:
                return (TienLenWire.Pass, Pass(), null);
            case 2 or 3 or 4:
                // The lowest card of the seat to act: legal whenever it leads, often not otherwise.
                int[] lowest = [shadow.HandOf(turn).Lowest.Code];
                return (TienLenWire.Play, Play(lowest), lowest);
            case 5 or 6:
                // A few cards of its hand, of one rank when the dice say so.
                var hand = shadow.HandOf(turn).ToArray();
                var pick = hand[random.Next(hand.Length)];
                int[] some = random.Next(2) == 0
                    ? [.. hand.Where(card => card.Rank == pick.Rank).Take(1 + random.Next(4)).Select(card => card.Code)]
                    : [.. hand.OrderBy(_ => random.Next()).Take(1 + random.Next(3)).Select(card => card.Code)];
                return (TienLenWire.Play, Play(some), some);
            case 7:
                // Well-formed and of nowhere: any codes.
                int[] any = [.. Enumerable.Range(0, 1 + random.Next(3)).Select(_ => random.Next(52))];
                return (TienLenWire.Play, Play(any), any);
            default:
                long[] commands = [TienLenWire.Play, TienLenWire.Play, TienLenWire.Play, 5, 0, -1, 900, 1L << 40];
                var command = commands[random.Next(commands.Length)];
                var body = new JsonObject { ["cmd"] = command };
                string[] keys = ["cs", "cs", "cs", "n", "x"];
                for (var count = random.Next(3); count > 0; count--)
                {
                    body[keys[random.Next(keys.Length)]] = Garbage(random, depth: 0);
                }

                return (command, body, WellFormed(body));
        }
    }

    // What the contract takes as cs (docs/HOP-DONG-TIEN-LEN.md §6.3): an array of 1 to 13 whole numbers. Written here
    // apart from the game's own reader, on purpose.
    private static int[]? WellFormed(JsonObject body)
    {
        if (body["cs"] is not JsonArray { Count: >= 1 and <= 13 } array)
        {
            return null;
        }

        var codes = new List<int>();
        foreach (var item in array)
        {
            if (item is not JsonValue value || value.GetValueKind() != System.Text.Json.JsonValueKind.Number)
            {
                return null;
            }

            var number = value.TryGetValue<long>(out var whole) ? whole : value.GetValue<double>();
            if (number != Math.Floor(number) || number < int.MinValue || number > int.MaxValue)
            {
                return null;
            }

            codes.Add((int)number);
        }

        return [.. codes];
    }

    private static JsonNode? Garbage(Random random, int depth) => random.Next(depth < 2 ? 13 : 9) switch
    {
        0 => (long)random.Next(52),
        1 => (long)random.Next(-5, 60),
        2 => 1L << 40,
        3 => 2.5,
        4 => 1e15,
        5 => "8",
        6 => "",
        7 => random.Next(2) == 0,
        8 => null,
        9 or 10 => new JsonArray([.. Enumerable.Range(0, random.Next(16)).Select(_ => Garbage(random, depth + 1))]),
        11 => new JsonArray([.. Enumerable.Range(0, 1 + random.Next(3)).Select(_ => (JsonNode?)JsonValue.Create((long)random.Next(52)))]),
        _ => new JsonObject { ["cs"] = Garbage(random, depth + 1) },
    };

    private sealed class Seeded(int seed) : IShuffleSource
    {
        private readonly Random _random = new(seed);

        public int NextBelow(int exclusiveUpperBound) => _random.Next(exclusiveUpperBound);
    }

    private sealed class OutOfBounds : IRandomSource
    {
        public int NextBelow(int exclusiveUpperBound) => exclusiveUpperBound;
    }
}
