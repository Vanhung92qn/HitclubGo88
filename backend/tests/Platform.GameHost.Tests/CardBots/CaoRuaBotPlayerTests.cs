using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.CaoRua;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.CaoRua;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.CaoRua;
using Platform.Protocol;
using Platform.Protocol.CaoRua;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// A Cào Rùa bot made of the frames its seat is told (docs/THIET-KE-BOT-GAME-BAI.md §4.2; contract docs/cong/go88/HOP-DONG-CAO-RUA.md
/// §16 R7): the frames are built by the server's own round and frame builders and travel as JSON, as the seat receives them; what the
/// bot wants is what a page would send — "ready" when the table invites it; dealt in, its cards turned over as a person turns them, one
/// dragged at a time or with "Lật tất cả" (<c>{uid, cs}</c>, contract §7.1), early enough that the round never waits for its clock.
/// </summary>
public sealed class CaoRuaBotPlayerTests
{
    private const long Me = 9;
    private const long Other = 7;
    private const long Watcher = 999;
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(50);

    [Fact]
    public void Invited_it_says_ready_says_it_again_when_the_table_did_not_echo_it_and_stops_once_it_did()
    {
        // The owner too: the table counts down and deals the ready seats (StartPolicy.ReadyThenCountdown) — there is no start to send.
        foreach (var owner in new[] { Me, Other })
        {
            var bot = Bot();
            Assert.Null(bot.Want(Now));
            bot.Read(Wire(TableFrames.ReadyInvite()));
            var ready = Assert.IsType<CardBotIntent>(bot.Want(Now));
            Assert.Equal(("ready", TableWire.Ready, CardBotPace.Word), (ready.Key, ready.Command, ready.Pace));
            bot.Sent(ready, Now);
            Assert.Null(bot.Want(Now.AddSeconds(2.9)));
            Assert.Equal("ready", Assert.IsType<CardBotIntent>(bot.Want(Now.AddSeconds(3))).Key);
            bot.Read(Wire(TableFrames.Ready(Me)));
            Assert.Null(bot.Want(Now.AddSeconds(10)));

            // A seat that sits down at a waiting table is invited by its snapshot; one that sits down while a result shows is not.
            var seated = Bot();
            seated.Read(Wire(CaoRuaFrames.Snapshot(Waiting(owner))));
            Assert.Equal("ready", Assert.IsType<CardBotIntent>(seated.Want(Now)).Key);
            var echoed = Bot();
            echoed.Read(Wire(CaoRuaFrames.Snapshot(Waiting(owner, ready: true))));
            Assert.Null(echoed.Want(Now));
        }

        var late = Bot();
        late.Read(Wire(CaoRuaFrames.Snapshot(Showing())));
        Assert.False(late.InRound);
        Assert.Null(late.Want(Now));
        late.Read(Wire(TableFrames.ReadyInvite()));
        Assert.Equal("ready", Assert.IsType<CardBotIntent>(late.Want(Now)).Key);
    }

    /// <summary>
    /// Rounds of two to nine seats — numbered with gaps, as a table seats them — played to their end through the server's own round and
    /// frames, every seat a bot and one page watching: each bot turns its three cards as a person does — none to three dragged over one
    /// at a time, in an order of its own, the rest with "Lật tất cả" (all three codes, in the order dealt) —, the first 3 to 10 s after
    /// the deal, each next 0.4 to 1.6 s after the one before, by 12 s (or 0.4 s after the one before): the round never waits for its
    /// 15 s clock. The round takes every reveal: nothing is refused, nothing is sent that turns nothing. A bot is near the end exactly
    /// when every other seat has turned its three cards and it has not. The watcher wants nothing, and plays no round.
    /// </summary>
    [Fact]
    public void Every_dealt_seat_turns_its_cards_as_a_person_does_and_the_round_ends_before_its_clock()
    {
        int[][] layouts = [[0, 1], [0, 4, 8], [1, 2, 3, 5, 7], [0, 1, 2, 3, 4, 5, 6, 7, 8], [2, 6], [0, 2, 3, 4, 6, 8], [3, 5, 6, 7]];
        var random = new Seeded(20261217);
        var styles = new int[Deal.HandSize + 1];
        var (rounds, nearTheEnd, extraRounds) = (0, 0, 0);
        var (earliest, latest, longest) = (TimeSpan.MaxValue, TimeSpan.Zero, TimeSpan.Zero);
        for (var played = 0; played < 700; played++)
        {
            var seats = layouts[played % layouts.Length];
            var deal = Deal.Shuffle(seats, random);
            var bots = seats.ToDictionary(seat => seat, seat => new CaoRuaBotPlayer(100 + seat, random.Split()));
            var watcher = new CaoRuaBotPlayer(Watcher, random.Split());
            var step = Begun(deal, seats);
            Tell(step, bots, watcher);
            var turned = seats.ToDictionary(seat => seat, _ => new HashSet<int>());
            var dragged = seats.ToDictionary(seat => seat, _ => 0);
            var last = new Dictionary<int, TimeSpan>();
            ClockRequest.For? ending = null;
            for (var at = TimeSpan.Zero; ending is null; at += Tick)
            {
                Assert.True(at < CaoRuaClock.Reveal, $"Round {played}: the reveal's clock ran out with cards face down.");
                var now = Now + at;
                foreach (var seat in seats)
                {
                    var bot = bots[seat];
                    Assert.True(bot.InRound);
                    var truth = turned[seat].Count < Deal.HandSize && seats.All(other => other == seat || turned[other].Count == Deal.HandSize);
                    Assert.Equal(truth, bot.NearTheEnd);
                    nearTheEnd += truth ? 1 : 0;
                    if (bot.Want(now) is not { } intent)
                    {
                        continue;
                    }

                    // What a page sends: its own uid and one card dragged over, or all three as dealt — the planned moment, now.
                    var codes = Codes(intent);
                    var hand = deal.HandOf(seat).Select(card => card.Code).ToArray();
                    var all = codes.Length == Deal.HandSize;
                    Assert.True(all ? codes.SequenceEqual(hand) : codes.Length == 1 && hand.Contains(codes[0]) && !turned[seat].Contains(codes[0]), $"{intent.Key} of {string.Join(',', hand)}");
                    Assert.Equal((CaoRuaWire.Revealed, CardBotPace.Move, CardBotEffort.Nothing, codes.Length), (intent.Command, intent.Pace, intent.Effort, intent.Cards));
                    Assert.Equal(TableWire.Uid(100 + seat), intent.Body["uid"]!.GetValue<string>());
                    var due = Assert.IsType<DateTimeOffset>(intent.Latest) - Now;
                    Assert.InRange(at - due, TimeSpan.Zero, Tick - TimeSpan.FromTicks(1));
                    if (last.TryGetValue(seat, out var before))
                    {
                        Assert.InRange(due - before, CaoRuaBotPlayer.NextLeast, CaoRuaBotPlayer.NextMost);
                        Assert.True(due <= CaoRuaBotPlayer.LastBy || (all && due == before + CaoRuaBotPlayer.NextLeast), $"A reveal {due} after the deal, {due - before} after the one before.");
                    }
                    else
                    {
                        Assert.InRange(due, CaoRuaBotPlayer.FirstLeast, CaoRuaBotPlayer.FirstMost);
                        earliest = due < earliest ? due : earliest;
                    }

                    last[seat] = due;
                    latest = due > latest ? due : latest;
                    dragged[seat] += all ? 0 : 1;
                    bot.Sent(intent, now);
                    Assert.Null(bot.Want(now));
                    step = Assert.IsType<RoundStep.Moved>(step.Next.Handle(seat, intent.Command, Body(intent)));
                    turned[seat].UnionWith(codes);
                    Tell(step, bots, watcher);
                    if (step.Clock is ClockRequest.For clock)
                    {
                        Assert.True(seats.All(other => turned[other].Count == Deal.HandSize));
                        Assert.Equal(((int?)null, CaoRuaClock.AllRevealed), (clock.Seat, clock.After));
                        ending = clock;
                        longest = at > longest ? at : longest;
                    }
                }

                Assert.False(watcher.InRound);
                Assert.False(watcher.NearTheEnd);
                Assert.Null(watcher.Want(now));
            }

            foreach (var seat in seats)
            {
                styles[dragged[seat]]++;
                Assert.Null(bots[seat].TakeRefusal());
            }

            var end = Assert.IsType<RoundStep.Moved>(step.Next.Elapsed(ending.Token)).Finished!;
            extraRounds += end.ResultPhase > CaoRuaClock.ResultPhase(0) ? 1 : 0;
            var result = Wire(end.Result.Tell([.. end.Seats.Select(row => new SeatPayout(row.Seat, row.Net, 1_000_000 + row.Net))]).ToWire());
            foreach (var bot in bots.Values.Append(watcher))
            {
                bot.Read(result);
                Assert.False(bot.InRound);
                Assert.False(bot.NearTheEnd);
                Assert.Equal(bot == watcher ? 0 : 1, bot.RoundsPlayed);

                // The result phase: the table invites the seats to the next round once it is over (204).
                Assert.Null(bot.Want(Now + CaoRuaClock.Reveal + end.ResultPhase));
                bot.Read(Wire(TableFrames.ReadyInvite()));
                Assert.Equal("ready", Assert.IsType<CardBotIntent>(bot.Want(Now + CaoRuaClock.Reveal + end.ResultPhase)).Key);
            }

            rounds++;
        }

        // Every way of turning the cards, and rounds with draws after a tie; the earliest and the latest reveal span the plan.
        Assert.True(
            rounds == 700 && styles.All(count => count > 400) && nearTheEnd > 2_000 && extraRounds > 20
                && earliest < CaoRuaBotPlayer.FirstLeast + TimeSpan.FromMilliseconds(200) && latest > CaoRuaBotPlayer.LastBy - TimeSpan.FromSeconds(1)
                && longest < CaoRuaBotPlayer.LastBy + CaoRuaBotPlayer.NextLeast + Tick,
            $"{rounds} rounds; dragged none to three: {string.Join(", ", styles)}; {nearTheEnd} looks near the end; {extraRounds} with draws; reveals from {earliest} to {latest}; the last of a round at most {longest}.");
    }

    /// <summary>
    /// Back in a running round (the 202 a seat is told on its return, contract §9), a bot has its three cards and nothing of what anybody
    /// turned: it turns all three at once, a person's while after it is back, and is never near the end. The round takes it — and says
    /// nothing of a seat whose cards had all been turned before.
    /// </summary>
    [Fact]
    public void Back_in_a_running_round_it_turns_its_three_cards_at_once_and_is_never_near_the_end()
    {
        var random = new Seeded(20261218);
        var (turnedSome, silent) = (0, 0);
        for (var played = 0; played < 60; played++)
        {
            int[] seats = played % 2 == 0 ? [0, 1, 2] : [1, 4, 5, 8];
            var deal = Deal.Shuffle(seats, random);
            var step = Begun(deal, seats);

            // Before it left, the seat turned none, one, or all of its cards; every other seat all of its.
            var seat = seats[played % seats.Length];
            var before = played % 3 == 0 ? 0 : played % 3 == 1 ? 1 : Deal.HandSize;
            var hand = deal.HandOf(seat).Select(card => card.Code).ToArray();
            if (before > 0)
            {
                step = Assert.IsType<RoundStep.Moved>(step.Next.Handle(seat, CaoRuaWire.Revealed, Reveal(hand[..before])));
            }

            foreach (var other in seats.Where(other => other != seat))
            {
                step = Assert.IsType<RoundStep.Moved>(step.Next.Handle(other, CaoRuaWire.Revealed, Reveal([.. deal.HandOf(other).Select(card => card.Code)])));
            }

            var back = new CaoRuaBotPlayer(100 + seat, random.Split());
            back.Read(Wire(step.Next.ViewOf(seat, Playing(seats), TimeSpan.FromSeconds(9)).ToWire()));
            Assert.True(back.InRound);
            Assert.False(back.NearTheEnd);
            Assert.Null(back.Want(Now));
            Assert.Null(back.Want(Now + CaoRuaBotPlayer.NextLeast - TimeSpan.FromMilliseconds(1)));
            var intent = Assert.IsType<CardBotIntent>(back.Want(Now + CaoRuaBotPlayer.NextMost));
            Assert.Equal(hand, Codes(intent));
            Assert.InRange(Assert.IsType<DateTimeOffset>(intent.Latest) - Now, CaoRuaBotPlayer.NextLeast, CaoRuaBotPlayer.NextMost);
            back.Sent(intent, Now + CaoRuaBotPlayer.NextMost);
            Assert.Null(back.Want(Now + TimeSpan.FromSeconds(14)));
            var answered = step.Next.Handle(seat, intent.Command, Body(intent));
            if (before == Deal.HandSize)
            {
                Assert.IsType<RoundStep.Unchanged>(answered);
                silent++;
            }
            else
            {
                var clock = Assert.IsType<ClockRequest.For>(Assert.IsType<RoundStep.Moved>(answered).Clock);
                Assert.Equal(((int?)null, CaoRuaClock.AllRevealed), (clock.Seat, clock.After));
                turnedSome++;
            }

            Assert.False(back.NearTheEnd);
        }

        Assert.True(turnedSome == 40 && silent == 20, $"{turnedSome} reveals taken, {silent} silent.");
    }

    /// <summary>A seat that sat down after the deal is told the table (gS 4), no hand: it watches, says nothing, and after the round says "ready" when invited.</summary>
    [Fact]
    public void A_watcher_of_a_running_round_wants_nothing_until_the_next_invitation()
    {
        var table = Playing([0, 1]) with
        {
            Players = [.. Playing([0, 1]).Players, new TableSeat(Me, 2, "p9", 1_000_000, IsOwner: false, "1", IsReady: false)],
        };
        var watcher = Bot();
        watcher.Read(Wire(CaoRuaFrames.Snapshot(table)));
        Assert.False(watcher.InRound);
        Assert.Null(watcher.Want(Now));

        var deal = CaoRuaCards.DealOf([(0, "9s 8c 2d"), (1, "As 3h 5c")]);
        var step = Begun(deal, [0, 1]);
        var end = Assert.IsType<RoundStep.Moved>(step.Next.Elapsed(Assert.IsType<ClockRequest.For>(step.Clock).Token)).Finished!;
        watcher.Read(Wire(end.Result.Tell([.. end.Seats.Select(row => new SeatPayout(row.Seat, row.Net, 1_000_000 + row.Net))]).ToWire()));
        Assert.Equal(0, watcher.RoundsPlayed);
        Assert.Null(watcher.Want(Now.AddMinutes(1)));
        watcher.Read(Wire(TableFrames.ReadyInvite()));
        Assert.Equal("ready", Assert.IsType<CardBotIntent>(watcher.Want(Now.AddMinutes(1))).Key);
    }

    [Fact]
    public void It_takes_the_refusal_of_what_it_sent_and_no_other()
    {
        var bot = Bot();
        bot.Read(Wire(TableFrames.Error("Bài không hợp lệ.")));
        Assert.Null(bot.TakeRefusal());

        bot.Read(Wire(TableFrames.ReadyInvite()));
        bot.Sent(Assert.IsType<CardBotIntent>(bot.Want(Now)), Now);
        bot.Read(Wire(TableFrames.Error("Bài không hợp lệ.")));
        Assert.Equal("Bài không hợp lệ.", bot.TakeRefusal());
        Assert.Null(bot.TakeRefusal());

        // Answered — its own reveal told back — an error after it is nobody's answer.
        var scripted = Scripted(out var hand);
        scripted.Read(DealtTo(hand));
        Assert.Null(scripted.Want(Now));
        var first = Assert.IsType<CardBotIntent>(scripted.Want(Now.AddSeconds(3)));
        scripted.Sent(first, Now.AddSeconds(3));
        scripted.Read(Wire(CaoRuaFrames.Revealed(Me, [hand[0]])));
        scripted.Read(Wire(TableFrames.Error("Bài không hợp lệ.")));
        Assert.Null(scripted.TakeRefusal());
    }

    /// <summary>
    /// A planned round, step by step (the source scripted): it drags its first card over 3 s after the deal, and turns the rest with
    /// "Lật tất cả" — all three codes — 1 s later. Held near the end at a table of bots alone, the round's clock then runs again a whole
    /// reveal (<see cref="ICardBotPlayer.ClockRenewed"/>): what is left goes from then, a person's while apart. A card the table told
    /// turned already is not sent again.
    /// </summary>
    [Fact]
    public void It_drags_and_turns_the_rest_as_planned_and_from_a_renewed_clock_goes_on_from_then()
    {
        var bot = Scripted(out var hand);
        bot.Read(DealtTo(hand));
        Assert.Null(bot.Want(Now));
        Assert.Null(bot.Want(Now.AddSeconds(3) - TimeSpan.FromMilliseconds(1)));
        var first = Assert.IsType<CardBotIntent>(bot.Want(Now.AddSeconds(3)));
        Assert.Equal(($"reveal:{hand[0]}", 1, Now.AddSeconds(3)), (first.Key, first.Cards, first.Latest));

        // Held (not sent), then the clock is a whole reveal again, half an hour later.
        var renewed = Now.AddMinutes(30);
        bot.ClockRenewed();
        var again = Assert.IsType<CardBotIntent>(bot.Want(renewed));
        Assert.Equal((first.Key, renewed), (again.Key, again.Latest));
        bot.Sent(again, renewed);
        bot.Read(Wire(CaoRuaFrames.Revealed(Me, [hand[0]])));
        Assert.Null(bot.Want(renewed.AddSeconds(1.6) - TimeSpan.FromMilliseconds(1)));
        var all = Assert.IsType<CardBotIntent>(bot.Want(renewed.AddSeconds(1.6)));
        Assert.Equal(hand, Codes(all));
        Assert.Equal(3, all.Cards);

        // A card told turned before it was sent — its page's own drag — is passed over; the rest goes as planned.
        var told = Scripted(out var dealt);
        told.Read(DealtTo(dealt));
        Assert.Null(told.Want(Now));
        told.Read(Wire(CaoRuaFrames.Revealed(Me, [dealt[0]])));
        Assert.Null(told.Want(Now.AddSeconds(3)));
        Assert.Equal(dealt, Codes(Assert.IsType<CardBotIntent>(told.Want(Now.AddSeconds(4)))));
    }

    private static CaoRuaBotPlayer Bot() => new(Me, new Seeded(1));

    // A bot whose plan is fixed: the hand kept in its order (2 then 1 for the shuffle), one card dragged, the first reveal 3 s after
    // the deal (0 of 1,000), the next 1 s later (500 of 1,000) — and, from a renewed clock, 1.6 s apart (1,000 of 1,000).
    private static CaoRuaBotPlayer Scripted(out int[] hand)
    {
        hand = CaoRuaCards.Codes("9s 8c 2d");
        return new CaoRuaBotPlayer(Me, new Script(2, 1, 1, 0, 500, 1_000, 1_000));
    }

    // The deal of a round of two, Me in it, as its seat is told it.
    private static JsonArray DealtTo(int[] hand) => Wire(CaoRuaFrames.Deal(hand, [Me, Other]));

    private static RoundStep.Moved Begun(Deal deal, int[] seats) =>
        Assert.IsType<RoundStep.Moved>(CaoRuaRound.Dealt(new DealRequest([.. seats.Select(seat => new DealtSeat(seat, 100 + seat))], 1_000, Memory: null), deal, 200).Begin());

    // What each seat is told of a step, as the table sends it — its own frames and the table's — as JSON, read back; the deal's frame
    // with no cards to the watcher, as to every page not dealt in.
    private static void Tell(RoundStep.Moved step, Dictionary<int, CaoRuaBotPlayer> bots, CaoRuaBotPlayer watcher)
    {
        foreach (var narration in step.Tell)
        {
            foreach (var (seat, bot) in bots)
            {
                var frame = narration switch
                {
                    Narration.Public told => told.Frame.ToWire(),
                    Narration.Private told when told.Frame.Seat == seat => told.Frame.ToWire(),
                    Narration.AllExcept told when told.Seat != seat => told.Frame.ToWire(),
                    _ => null,
                };
                if (frame is not null)
                {
                    bot.Read(Wire(frame));
                }
            }

            if (narration is Narration.Public or Narration.AllExcept or Narration.Undealt)
            {
                watcher.Read(Wire(narration switch
                {
                    Narration.Public told => told.Frame.ToWire(),
                    Narration.AllExcept told => told.Frame.ToWire(),
                    Narration.Undealt told => told.Frame.ToWire(),
                    _ => throw new InvalidOperationException(),
                }));
            }
        }
    }

    private static int[] Codes(CardBotIntent intent) => [.. intent.Body["cs"]!.AsArray().Select(code => code!.GetValue<int>())];

    // A page's 1504 as the gateway hands it over: whole numbers as the codec decodes them.
    private static JsonObject Reveal(int[] codes) => new() { ["cmd"] = CaoRuaWire.Revealed, ["cs"] = new JsonArray([.. codes.Select(code => (JsonNode)(long)code)]) };

    // As the gateway hands a body over: the client's object with its cmd, decoded from the wire.
    private static JsonObject Body(CardBotIntent intent)
    {
        var body = (JsonObject)intent.Body.DeepClone();
        body["cmd"] = intent.Command;
        return (JsonObject)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(body))!;
    }

    private static TableSnapshot Waiting(long owner, bool ready = false) => new(
        Stake: 1_000,
        Phase: TablePhase.Waiting,
        Seats: 9,
        ResultMilliseconds: 5_000,
        Players: [.. new[] { Other, Me }.Select((player, seat) => new TableSeat(player, seat, "player" + player, 1_000_000, IsOwner: player == owner, "1", IsReady: ready && player == Me))],
        Wire: TableWireKind.GenerationB);

    // A table showing the result of a round of two (gS 5): its 1502 and what is left of the phase.
    private static TableSnapshot Showing()
    {
        var deal = CaoRuaCards.DealOf([(0, "9s 8c 2d"), (1, "As 3h 5c")]);
        var step = Begun(deal, [0, 1]);
        var end = Assert.IsType<RoundStep.Moved>(step.Next.Elapsed(Assert.IsType<ClockRequest.For>(step.Clock).Token)).Finished!;
        var result = end.Result.Tell([.. end.Seats.Select(row => new SeatPayout(row.Seat, row.Net, 1_000_000 + row.Net))]).ToWire();
        return new TableSnapshot(
            1_000,
            TablePhase.Waiting,
            9,
            5_000,
            [
                new TableSeat(100, 0, "p0", 1_000_000, IsOwner: true, "1", IsReady: false, Dealt: true),
                new TableSeat(101, 1, "p1", 1_000_000, IsOwner: false, "1", IsReady: false, Dealt: true),
                new TableSeat(Me, 2, "p9", 1_000_000, IsOwner: false, "1", IsReady: false),
            ],
            Wire: TableWireKind.GenerationB) { Result = result, ResultLeftMilliseconds = 4_000 };
    }

    private static TableSnapshot Playing(int[] seats) => new(
        1_000,
        TablePhase.Playing,
        9,
        5_000,
        [.. seats.Select(seat => new TableSeat(100 + seat, seat, "p" + seat, 1_000_000, IsOwner: seat == seats[0], "1", IsReady: false, Dealt: true))],
        Wire: TableWireKind.GenerationB);

    // As the seat receives a frame: the JSON the table encoded, read back.
    private static JsonArray Wire(JsonArray frame) => (JsonArray)JsonNode.Parse(frame.ToJsonString())!;

    // A seeded source (SplitMix64), for the deals and the bots alike. Never for money.
    private sealed class Seeded(ulong seed) : IShuffleSource, IRandomSource
    {
        private ulong _state = seed;

        public Seeded Split() => new(Next());

        public int NextBelow(int exclusiveUpperBound) => (int)(Next() % (ulong)exclusiveUpperBound);

        private ulong Next()
        {
            _state += 0x9E3779B97F4A7C15;
            var mixed = _state;
            mixed = (mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9;
            mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EB;
            return mixed ^ (mixed >> 31);
        }
    }

    // The numbers a test chose, in order; one more than planned throws.
    private sealed class Script(params int[] numbers) : IRandomSource
    {
        private readonly Queue<int> _numbers = new(numbers);

        public int NextBelow(int exclusiveUpperBound)
        {
            var number = _numbers.Dequeue();
            Assert.InRange(number, 0, exclusiveUpperBound - 1);
            return number;
        }
    }
}
