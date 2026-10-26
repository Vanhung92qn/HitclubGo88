using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.MauBinh;
using Platform.GameHost.Games.MauBinh;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Tables;
using MauBinhRules = Games.MauBinh;
using TableRandom = Platform.GameHost.Tables.IRandomSource;

namespace Platform.GameHost.Tests.MauBinh;

/// <summary>
/// Mậu Binh behind seam 2 (docs/THIET-KE-MAU-BINH.md §5), through the two interfaces alone: what the game states of its
/// tables, and a round as a value — what it tells for each command, its one clock, a seat's snapshot, and its end.
/// </summary>
public sealed class MauBinhGameTests
{
    private static readonly MauBinhGame Game = new();

    // Seat 0 a dragon, seat 1 thirteen ordinary cards; the dealt order is the wire order of the hand.
    private const string Dragon = "As 2c 3d 4h 5s | 6s 7c 8d 9h Ts | Jc Qd Kh";
    private const string Plain = "Ad Ac 7d 7h 2s | Ks Kd 9c 8h 3s | Qs Jd 4c";

    private static long PlayerAt(int seat) => 1001 + seat;

    private static string Uid(int seat) => PlayerAt(seat).ToString(CultureInfo.InvariantCulture);

    private static Card[] Cards(string hand)
    {
        var faces = new Dictionary<char, int> { ['A'] = 14, ['K'] = 13, ['Q'] = 12, ['J'] = 11, ['T'] = 10 };
        var suits = new Dictionary<char, Suit> { ['s'] = Suit.Spades, ['c'] = Suit.Clubs, ['d'] = Suit.Diamonds, ['h'] = Suit.Hearts };
        return [.. hand.Replace("|", " ", StringComparison.Ordinal).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(c => Card.Of(faces.TryGetValue(c[0], out var face) ? face : c[0] - '0', suits[c[1]]))];
    }

    private static int[] Codes(string hand) => [.. Cards(hand).Select(c => c.Code)];

    private static DealRequest Request(long stake = 1_000, params int[] seats) =>
        new([.. seats.Select(seat => new DealtSeat(seat, PlayerAt(seat)))], stake, Memory: null);

    private static RoundStep.Moved Begun(long stake = 1_000) =>
        Assert.IsType<RoundStep.Moved>(Game.Deal(Request(stake, 0, 1), new Planned(Cards(Dragon), Cards(Plain))).Begin());

    private static JsonObject Body(long command, int[]? cs = null)
    {
        var body = new JsonObject { ["cmd"] = command };
        if (cs is not null)
        {
            body["cs"] = new JsonArray([.. cs.Select(c => (JsonNode)(long)c)]); // as the codecs read them: whole numbers are longs
        }

        return body;
    }

    private static RoundStep.Moved Step(ITableRound round, int seat, long command, int[]? cs = null) =>
        Assert.IsType<RoundStep.Moved>(round.Handle(seat, command, Body(command, cs)));

    private static string Json(TableFrame frame) => FrameAssert.Json(frame.ToWire());

    private static string Json(SeatFrame frame) => FrameAssert.Json(frame.ToWire());

    [Fact]
    public void The_game_states_its_tables_as_the_owner_decided()
    {
        Assert.Equal(4, Game.GameId);
        var rules = Game.Rules;
        Assert.Equal<IEnumerable<int>>([4], rules.TableSizes);
        Assert.Equal<IEnumerable<long>>([100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000], rules.Stakes);
        Assert.Equal(2, rules.MinimumPlayers);
        Assert.Equal(1, rules.RulesVersion);
        Assert.Equal(200, rules.RakeBasisPoints);
        Assert.Equal(TimeSpan.FromSeconds(7), rules.ResultDisplay);
        // The BaseBettingGame start: the frame invites (204), counts down with this game's 607 for 7 s, and takes 698 itself.
        Assert.Equal(new StartPolicy.ReadyThenCountdown(607, TimeSpan.FromSeconds(7)), rules.Start);
        Assert.Equal(TableListing.EveryStake, rules.Listing);
        Assert.DoesNotContain(698L, Game.RoomCommands);
        Assert.Equal([603L, 604L, 605L, 606L], Game.RoomCommands.Order());
        Assert.Equal([5L, 102L, 106L, 603L, 604L, 605L, 606L, 698L], TableCommands.For(Game).Commands.Keys.Order()); // 698 is the frame's, at a countdown table
        Assert.Equal("{}", Game.ParametersOf(Request(1_000, 0, 1)));
    }

    [Fact]
    public void A_seat_is_held_for_a_hundred_stakes_for_every_other_seat_dealt_in()
    {
        foreach (var stake in Game.Rules.Stakes)
        {
            Assert.Equal((100 * stake, 200 * stake, 300 * stake), (Game.HoldFor(stake, 2), Game.HoldFor(stake, 3), Game.HoldFor(stake, 4)));
        }
    }

    [Fact]
    public void The_deal_tells_each_seat_its_own_thirteen_and_asks_for_one_clock_for_the_whole_table()
    {
        var begun = Begun();
        Assert.Equal(3, begun.Tell.Length);
        var zero = Assert.IsType<Narration.Private>(begun.Tell[0]);
        var one = Assert.IsType<Narration.Private>(begun.Tell[1]);
        var watching = Assert.IsType<Narration.Undealt>(begun.Tell[2]);
        Assert.Equal("""[5,{"cmd":600,"cs":[],"lpi":["1001","1002"]}]""", Json(watching.Frame));
        Assert.Equal((0, 1), (zero.Frame.Seat, one.Frame.Seat));
        Assert.Equal($$"""[5,{"cmd":600,"cs":[{{string.Join(',', Codes(Dragon))}}],"lpi":["1001","1002"]}]""", Json(zero.Frame));
        Assert.Equal($$"""[5,{"cmd":600,"cs":[{{string.Join(',', Codes(Plain))}}],"lpi":["1001","1002"]}]""", Json(one.Frame));

        var clock = Assert.IsType<ClockRequest.For>(begun.Clock);
        Assert.Null(clock.Seat);
        Assert.Equal(TimeSpan.FromSeconds(63), clock.After);
        Assert.Null(begun.Finished);
        Assert.IsType<RoundStep.Unchanged>(begun.Next.Begin());
    }

    [Fact]
    public void The_tables_snapshot_is_gS_1_while_waiting_its_countdown_the_frames_and_gS_4_while_a_round_is_on()
    {
        var waiting = Table() with { Phase = TablePhase.Waiting, CountdownMilliseconds = 4_200 };
        var json = FrameAssert.Json(Game.Snapshot(waiting));
        Assert.StartsWith("""[5,{"cmd":202,"b":1000,"gS":1,"rmT":4200,""", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"cs\"", json, StringComparison.Ordinal);
        Assert.StartsWith("""[5,{"cmd":202,"b":1000,"gS":4,"rmT":0,""", FrameAssert.Json(Game.Snapshot(Table())), StringComparison.Ordinal);
    }

    [Fact]
    public void A_card_moved_is_taken_and_told_to_nobody()
    {
        var begun = Begun();
        var swapped = Codes(Plain);
        (swapped[0], swapped[12]) = (swapped[12], swapped[0]);
        var moved = Step(begun.Next, 1, MauBinhWire.Update, swapped);
        Assert.Empty(moved.Tell);
        Assert.IsType<ClockRequest.Keep>(moved.Clock);
        Assert.Contains($"\"cs\":[{string.Join(',', swapped)}]", Json(moved.Next.ViewOf(1, Table(), TimeSpan.FromSeconds(30))), StringComparison.Ordinal);
    }

    [Fact]
    public void Done_and_arranging_again_are_told_to_everybody_without_a_card()
    {
        var begun = Begun();
        var done = Step(begun.Next, 1, MauBinhWire.Arranged, Codes(Plain));
        Assert.Equal("""[5,{"cmd":603,"uid":"1002","iar":true}]""", Json(Assert.IsType<Narration.Public>(Assert.Single(done.Tell)).Frame));
        Assert.IsType<ClockRequest.Keep>(done.Clock);

        var again = Step(done.Next, 1, MauBinhWire.Rearrange);
        Assert.Equal("""[5,{"cmd":603,"uid":"1002","iar":false}]""", Json(Assert.IsType<Narration.Public>(Assert.Single(again.Tell)).Frame));
    }

    [Fact]
    public void A_declaration_refused_is_the_clients_own_words_to_the_declarer_and_changes_nothing()
    {
        var begun = Begun();
        var refused = Step(begun.Next, 1, MauBinhWire.Declare, Codes(Plain));
        var told = Assert.IsType<Narration.Private>(Assert.Single(refused.Tell));
        Assert.Equal(1, told.Frame.Seat);
        Assert.Equal("""[5,{"cmd":1,"c":600}]""", Json(told.Frame));
        Assert.Same(begun.Next, refused.Next);
        Assert.IsType<ClockRequest.Keep>(refused.Clock);

        // A body that is no hand at all is refused the same way: the client gets Xếp Xong back.
        Assert.Equal("""[5,{"cmd":1,"c":600}]""", Json(Assert.IsType<Narration.Private>(Assert.Single(Step(begun.Next, 1, MauBinhWire.Declare).Tell)).Frame));
    }

    [Fact]
    public void A_declaration_accepted_tells_the_code_to_the_declarer_alone_and_the_fact_to_the_rest()
    {
        var begun = Begun();
        var declared = Step(begun.Next, 0, MauBinhWire.Declare, Codes(Dragon));
        Assert.Equal(2, declared.Tell.Length);
        var own = Assert.IsType<Narration.Private>(declared.Tell[0]);
        Assert.Equal(0, own.Frame.Seat);
        Assert.Equal("""[5,{"cmd":603,"uid":"1001","iar":true,"r":10}]""", Json(own.Frame));
        var rest = Assert.IsType<Narration.AllExcept>(declared.Tell[1]);
        Assert.Equal(0, rest.Seat);
        Assert.Equal("""[5,{"cmd":603,"uid":"1001","iar":true}]""", Json(rest.Frame));
        Assert.Contains("\"rr\":10", Json(declared.Next.ViewOf(0, Table(), TimeSpan.FromSeconds(30))), StringComparison.Ordinal);
    }

    [Fact]
    public void The_last_seat_done_ends_the_round_at_once_and_its_result_is_told_after_the_settlement()
    {
        var begun = Begun();
        var declared = Step(begun.Next, 0, MauBinhWire.Declare, Codes(Dragon));
        var last = Step(declared.Next, 1, MauBinhWire.Arranged, Codes(Plain));
        Assert.Empty(last.Tell);
        Assert.IsType<ClockRequest.None>(last.Clock);
        Assert.Null(last.MachineMoveFor);
        var end = Assert.IsType<RoundEnd>(last.Finished);

        // The dragon takes 50 from seat 1, which pays it whole; 2% of 50,000 is the rake.
        Assert.Equal([(0, 49_000L, 1_000L), (1, -50_000L, 0L)], end.Seats.Select(s => (s.Seat, s.Net, s.RakePaid)));
        Assert.Equal((50_000L, 1_000L), (end.Collected, end.Rake));
        Assert.Equal(TimeSpan.FromMilliseconds(7_000 + 1_500), end.ResultPhase);
        Assert.Equal(RoundTranscript.Format, end.Record.Format);
        Assert.NotNull(RoundTranscript.Decode(end.Record.Bytes.Span));
        Assert.Null(end.Memory);

        var told = Json(end.Result.Tell([new SeatPayout(0, 49_000, 549_000), new SeatPayout(1, -50_000, 250_000)]));
        Assert.StartsWith("""[5,{"cmd":602,"hb":true,"hsc":false,"hsh":false,"hsl":false,"ps":[{"uid":"1001","cs":[""", told, StringComparison.Ordinal);
        Assert.Contains("\"rp\":50,\"tp\":50,\"rr\":10,\"mX\":49000,\"m\":549000", told, StringComparison.Ordinal);
        Assert.Contains("\"rp\":-50,\"tp\":-50,\"mX\":-50000,\"m\":250000", told, StringComparison.Ordinal);
        Assert.Contains($"\"cs\":[{string.Join(',', Codes(Plain))}]", told, StringComparison.Ordinal); // every card public now
    }

    [Fact]
    public void The_clock_running_out_lays_out_whoever_is_still_arranging_and_names_the_machines_move()
    {
        var begun = Begun();
        var token = Assert.IsType<ClockRequest.For>(begun.Clock).Token;
        var done = Step(begun.Next, 0, MauBinhWire.Arranged, Codes(Dragon));

        Assert.IsType<RoundStep.Unchanged>(done.Next.Elapsed(new ClockToken(token.Value + 1)));
        var elapsed = Assert.IsType<RoundStep.Moved>(done.Next.Elapsed(token));
        Assert.Equal(1, elapsed.MachineMoveFor);
        Assert.Empty(elapsed.Tell);
        var end = Assert.IsType<RoundEnd>(elapsed.Finished);
        Assert.Equal(0, end.Seats.Sum(s => s.Net) + end.Rake);
        var record = RoundTranscript.Decode(end.Record.Bytes.Span)!;
        Assert.Equal([1], record.Arranged);
        Assert.False(record.Plays[1].Arrangement.IsFouled);
    }

    [Fact]
    public void Anything_else_a_player_sends_is_refused_and_changes_nothing()
    {
        var begun = Begun();
        var round = begun.Next;
        var other = Codes(Dragon);
        foreach (var body in new[]
        {
            Body(MauBinhWire.Arranged),                                   // no cs
            Body(MauBinhWire.Arranged, Codes(Plain)[..12]),               // twelve cards
            Body(MauBinhWire.Arranged, other),                            // another seat's cards
            new JsonObject { ["cmd"] = 603, ["cs"] = "1,2,3" },           // not an array
            new JsonObject { ["cmd"] = 603, ["cs"] = new JsonArray([.. Enumerable.Range(0, 13).Select(_ => (JsonNode)"x")]) },
        })
        {
            Assert.IsType<RoundStep.Refused>(round.Handle(1, MauBinhWire.Arranged, body));
        }

        Assert.IsType<RoundStep.Refused>(round.Handle(1, MauBinhWire.Rearrange, Body(MauBinhWire.Rearrange)));   // not done yet
        Assert.IsType<RoundStep.Refused>(round.Handle(1, 698, Body(698)));
        Assert.IsType<RoundStep.Refused>(Game.Deal(Request(1_000, 0, 1), new Planned(Cards(Dragon), Cards(Plain))).Handle(1, MauBinhWire.Arranged, Body(MauBinhWire.Arranged, Codes(Plain))));

        var done = Step(round, 1, MauBinhWire.Arranged, Codes(Plain));
        Assert.IsType<RoundStep.Unchanged>(done.Next.Handle(1, MauBinhWire.Update, Body(MauBinhWire.Update, Codes(Plain))));  // a late 606
    }

    [Fact]
    public void A_seat_dealt_in_may_not_leave_and_comes_back_to_its_own_rows()
    {
        var begun = Begun();
        Assert.False(begun.Next.MayLeave(0));
        Assert.True(begun.Next.MayLeave(2));

        var done = Step(begun.Next, 1, MauBinhWire.Arranged, Codes(Plain));
        var view = Json(done.Next.ViewOf(1, Table(), TimeSpan.FromSeconds(33)));
        Assert.Contains("\"gS\":4,\"rmT\":30000,", view, StringComparison.Ordinal);
        Assert.Contains("\"re\":true", view, StringComparison.Ordinal);
        Assert.Contains($"\"pi\":true,\"pS\":3,\"cs\":[{string.Join(',', Codes(Plain))}]", view, StringComparison.Ordinal);
        Assert.Contains("\"uid\":\"1001\",\"sit\":0,\"dn\":\"p0\",\"m\":500000,\"C\":true,\"a\":\"/a/01.png\",\"r\":false,\"pi\":true,\"pS\":2}", view, StringComparison.Ordinal);
        Assert.Contains("\"uid\":\"1003\",\"sit\":2,\"dn\":\"p2\",\"m\":500000,\"C\":false,\"a\":\"/a/01.png\",\"r\":false,\"pi\":false,\"pS\":0}", view, StringComparison.Ordinal);
        Assert.Equal(1, FrameAssert.Keys(done.Next.ViewOf(1, Table(), TimeSpan.Zero).ToWire()).Count(k => k == "ps.cs"));
    }

    // A four-seat table: seats 0 and 1 dealt in, seat 2 watching.
    private static TableSnapshot Table() => new(1_000, TablePhase.Playing, 4, 7_000,
        [.. Enumerable.Range(0, 3).Select(seat => new TableSeat(PlayerAt(seat), seat, $"p{seat}", 500_000, seat == 0, "/a/01.png", false))]);

    /// <summary>
    /// A source that makes <c>Deal.Shuffle</c> give these hands, in this order, to the seats in order: each answer is where
    /// the card wanted at that place lies at that moment. A draw that was not planned throws.
    /// </summary>
    private sealed class Planned : TableRandom
    {
        private readonly Queue<(int Answer, int Bound)> _answers = new();

        public Planned(params Card[][] hands)
        {
            List<int> wanted = [.. hands.SelectMany(hand => hand).Select(card => card.Code)];
            wanted.AddRange(Enumerable.Range(0, Card.DeckSize).Except(wanted).ToList());
            List<int> deck = [.. Enumerable.Range(0, Card.DeckSize)];
            for (var last = deck.Count - 1; last > 0; last--)
            {
                var at = deck.IndexOf(wanted[last], 0, last + 1);
                _answers.Enqueue((at, last + 1));
                (deck[last], deck[at]) = (deck[at], deck[last]);
            }
        }

        public int NextBelow(int exclusiveUpperBound)
        {
            var (answer, bound) = _answers.Dequeue();
            return bound == exclusiveUpperBound ? answer : throw new InvalidOperationException($"Drawn below {exclusiveUpperBound}, planned below {bound}.");
        }
    }
}
