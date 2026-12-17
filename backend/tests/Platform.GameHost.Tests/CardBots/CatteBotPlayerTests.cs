using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.Catte;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.Catte;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Catte;
using Platform.Protocol;
using Platform.Protocol.Catte;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// A Catte bot made of the frames its seat is told (docs/THIET-KE-BOT-GAME-BAI.md §4.2; contract docs/cong/go88/HOP-DONG-CATTE.md):
/// the frames are built by the server's own round and frame builders and travel as JSON, as the seat receives them; what the bot
/// wants is what a page would send — "ready" as a guest, the start as the owner, never inside the result phase; on its turn one card,
/// face up (1803) or face down (1804), <c>{cs: [code]}</c>.
/// </summary>
public sealed class CatteBotPlayerTests
{
    private const long Me = 9;
    private const long Other = 7;
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

    // 2♠ 5♣ 9♥ J♦ Q♠ A♣ — no instant win.
    private static readonly int[] Six = [.. CatteCards.S("2s 5c 9h Jd Qs Ac").Select(card => card.Code)];

    [Fact]
    public void A_guest_says_ready_and_an_owner_starts_once_every_other_seat_is_ready()
    {
        var guest = Bot();
        guest.Read(Wire(CatteFrames.Snapshot(Waiting(owner: Other))));
        var ready = Assert.IsType<CardBotIntent>(guest.Want(Now));
        Assert.Equal(("ready", TableWire.Ready, CardBotPace.Word), (ready.Key, ready.Command, ready.Pace));

        // A table of six, two seated: the owner waits for more players, 4–9 s from the first "ready" it saw; a full table starts at once.
        var owner = Bot();
        owner.Read(Wire(CatteFrames.Snapshot(Waiting(owner: Me))));
        Assert.Null(owner.Want(Now));
        owner.Read(Wire(TableFrames.Ready(Other)));
        Assert.Null(owner.Want(Now));
        Assert.Null(owner.Want(Now + CardBotOwnerPatience.Least - TimeSpan.FromMilliseconds(1)));
        Assert.Equal("start", Assert.IsType<CardBotIntent>(owner.Want(Now + CardBotOwnerPatience.Most)).Key);

        var full = Bot();
        full.Read(Wire(CatteFrames.Snapshot(Waiting(owner: Me) with { Seats = 2 })));
        full.Read(Wire(TableFrames.Ready(Other)));
        Assert.Equal("start", Assert.IsType<CardBotIntent>(full.Want(Now)).Key);
    }

    [Fact]
    public void It_plays_one_card_on_its_own_turn_alone_and_takes_the_refusal_of_what_it_sent()
    {
        var bot = Bot();
        bot.Read(Wire(CatteFrames.Deal(Six, [Other, Me])));
        Assert.True(bot.InRound);
        Assert.False(bot.NearTheEnd);
        bot.Read(Wire(CatteFrames.FirstTurn(Other)));
        Assert.Null(bot.Want(Now));

        bot.Read(Wire(CatteFrames.FirstTurn(Me)));
        var card = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal((CatteWire.PlayUp, CardBotPace.Move, CardBotEffort.Hard), (card.Command, card.Pace, card.Effort));
        var code = Assert.Single(card.Body["cs"]!.AsArray())!.GetValue<int>();
        Assert.Contains(code, Six);
        Assert.Equal("up:" + code, card.Key);

        // A refusal before it sent anything is nobody's answer; after, it is taken once. The card is not sent twice.
        bot.Read(Wire(TableFrames.Error("Chưa đến lượt.")));
        Assert.Null(bot.TakeRefusal());
        bot.Sent(card, Now);
        Assert.Null(bot.Want(Now.AddSeconds(1)));
        bot.Read(Wire(TableFrames.Error("Chưa đến lượt.")));
        Assert.Equal("Chưa đến lượt.", bot.TakeRefusal());
        Assert.Null(bot.TakeRefusal());
    }

    /// <summary>
    /// What a seat knows (<see cref="SeatMemory"/>) is the round as the rules hold it: rounds of two to six seats — numbered with gaps,
    /// as a table seats them — played to their end through the server's own round and frames, every seat a bot that reads what its
    /// seat is told; at each of its decisions, what it knows is what the rules' state shows that seat, numbered by its place among the
    /// seats dealt in. Its own cards laid face down come back to it alone (<c>iGC</c>). In round 5 it is near the end. Once the result
    /// is told, its "ready" waits out the table's result phase — of a showdown, of a last seat standing, of an instant win — and no more.
    /// </summary>
    [Fact]
    public void Every_seat_follows_the_round_from_its_frames_as_the_rules_state_shows_it_and_waits_out_the_result()
    {
        int[][] layouts = [[0, 1], [0, 2, 5], [1, 2, 3, 4], [0, 1, 2, 3, 4, 5], [2, 4], [0, 1, 3, 4, 5]];
        var random = new Random(20261217);
        var deals = new List<(int[] Seats, Deal Deal)>
        {
            // Four aces: an instant win before a card is played.
            ([0, 3], CatteCards.DealOf(0, [(0, "As Ac Ad Ah 2s 3c"), (3, "Ks Jh 9c Qs 7h 10c")])),
        };
        for (var round = 0; round < 300; round++)
        {
            var seats = layouts[round % layouts.Length];
            deals.Add((seats, Deal.Shuffle(seats, seats[random.Next(seats.Length)], new Seeded((ulong)random.NextInt64()))));
        }

        var endings = new Dictionary<RoundEnding, int>();
        var (decisions, faceDown, nearTheEnd, hard) = (0, 0, 0, 0);
        foreach (var (seats, deal) in deals)
        {
            var brains = seats.ToDictionary(seat => seat, _ => new RecordingBrain());
            var bots = seats.ToDictionary(seat => seat, seat => new CatteBotPlayer(100 + seat, brains[seat], new CryptoShuffleSource()));
            var step = Begun(deal, seats);
            var state = Round.Start(deal).State;
            Tell(step, bots);
            while (step.Finished is null)
            {
                var seat = state.TurnSeat!.Value;
                Assert.All(bots.Where(other => other.Key != seat), other => Assert.Null(other.Value.Want(Now)));
                var intent = Assert.IsType<CardBotIntent>(bots[seat].Want(Now));
                var truth = Truth(state, seat, seats);
                Same(truth, Assert.Single(brains[seat].Seen));
                brains[seat].Seen.Clear();
                Assert.Equal(state.RoundNumber == Round.ShowRound, bots[seat].NearTheEnd);
                Assert.Equal(EffortOf(truth), intent.Effort);
                decisions++;
                nearTheEnd += bots[seat].NearTheEnd ? 1 : 0;
                hard += intent.Effort == CardBotEffort.Hard ? 1 : 0;

                bots[seat].Sent(intent, Now);
                Assert.Null(bots[seat].Want(Now));
                var moved = Round.Apply(state, seat, MoveOf(intent));
                Assert.True(moved.Accepted, $"{intent.Key}: {moved.Refusal}");
                state = moved.State;
                step = Assert.IsType<RoundStep.Moved>(step.Next.Handle(seat, intent.Command, Body(intent)));
                Tell(step, bots);
                faceDown += intent.Command == CatteWire.PlayDown ? 1 : 0;
            }

            var ending = state.Outcome!.Ending;
            endings[ending] = endings.GetValueOrDefault(ending) + 1;
            var end = step.Finished;
            var result = Result(end);
            foreach (var bot in bots.Values)
            {
                bot.Read(Wire(result));
                Assert.False(bot.InRound);
                Assert.False(bot.NearTheEnd);
                Assert.Equal(1, bot.RoundsPlayed);
                Assert.Null(bot.Want(Now));
                Assert.Null(bot.Want(Now + end.ResultPhase - TimeSpan.FromMilliseconds(1)));
                Assert.Equal("ready", Assert.IsType<CardBotIntent>(bot.Want(Now + end.ResultPhase)).Key);
            }
        }

        Assert.True(
            decisions > 3_000 && faceDown > 300 && nearTheEnd > 200 && hard > 200
                && endings.GetValueOrDefault(RoundEnding.Showdown) > 50 && endings.GetValueOrDefault(RoundEnding.LastStanding) > 20
                && endings.GetValueOrDefault(RoundEnding.InstantWin) > 0,
            $"{decisions} decisions ({faceDown} face down, {nearTheEnd} in round 5, {hard} hard); endings {string.Join(", ", endings)}");
    }

    /// <summary>
    /// Back in a running round (the 202 a seat is told on its return, contract §8), a bot knows what the page shows: its cards, every
    /// seat's cards played, whose turn — and from them the round, the tricks, the seats shut out and the round's cards so far, a card
    /// beaten in it shown face down as the page shows it. On its turn it plays a card the rules take; on another's it waits.
    /// </summary>
    [Fact]
    public void Back_in_a_running_round_it_knows_what_the_page_shows_and_plays_a_card_the_rules_take()
    {
        int[][] layouts = [[0, 1], [1, 3, 4], [0, 1, 2, 3, 4, 5], [0, 2, 3, 5]];
        var random = new Random(20261218);
        var (resumes, inRoundFive, hidden) = (0, 0, 0);
        for (var played = 0; played < 80; played++)
        {
            var seats = layouts[played % layouts.Length];
            var deal = Deal.Shuffle(seats, seats[random.Next(seats.Length)], new Seeded((ulong)random.NextInt64()));
            var step = Begun(deal, seats);
            var state = Round.Start(deal).State;
            var table = Playing(seats);
            while (step.Finished is null)
            {
                var seat = state.TurnSeat!.Value;
                var brain = new RecordingBrain();
                var back = new CatteBotPlayer(100 + seat, brain, new CryptoShuffleSource());
                back.Read(Wire(step.Next.ViewOf(seat, table, TimeSpan.FromSeconds(12)).ToWire()));
                Assert.True(back.InRound);
                Assert.Equal(state.RoundNumber == Round.ShowRound, back.NearTheEnd);
                var intent = Assert.IsType<CardBotIntent>(back.Want(Now));
                var truth = Truth(state, seat, seats, shown: true);
                Same(truth, Assert.Single(brain.Seen));
                Assert.Null(Round.Check(state, seat, MoveOf(intent)));
                resumes++;
                inRoundFive += state.RoundNumber == Round.ShowRound ? 1 : 0;
                hidden += truth.Trick.Count(card => card.Card is null);

                var waiting = seats.First(other => other != seat);
                var idle = new CatteBotPlayer(100 + waiting, new BaselineBrain(), new CryptoShuffleSource());
                idle.Read(Wire(step.Next.ViewOf(waiting, table, TimeSpan.FromSeconds(12)).ToWire()));
                Assert.True(idle.InRound);
                Assert.Null(idle.Want(Now));

                state = Round.Apply(state, seat, MoveOf(intent)).State;
                step = Assert.IsType<RoundStep.Moved>(step.Next.Handle(seat, intent.Command, Body(intent)));
            }
        }

        Assert.True(resumes > 1_000 && inRoundFive > 50 && hidden > 200, $"{resumes} resumes, {inRoundFive} in round 5, {hidden} cards face down or beaten in a round being played");
    }

    /// <summary>A seat that sat down after the deal is told the table, no hand (CatteGame.Snapshot): it watches, says nothing, and after the result says "ready".</summary>
    [Fact]
    public void A_watcher_of_a_running_round_waits_for_its_end_and_then_says_ready()
    {
        var table = new TableSnapshot(
            1_000,
            TablePhase.Playing,
            6,
            5_000,
            [
                new TableSeat(Other, 0, "p7", 1_000_000, IsOwner: true, "1", IsReady: false, Dealt: true),
                new TableSeat(8, 1, "p8", 1_000_000, IsOwner: false, "1", IsReady: false, Dealt: true),
                new TableSeat(Me, 2, "p9", 1_000_000, IsOwner: false, "1", IsReady: false),
            ],
            Wire: TableWireKind.GenerationB);
        var watcher = Bot();
        watcher.Read(Wire(CatteFrames.Snapshot(table)));
        Assert.False(watcher.InRound);
        Assert.Null(watcher.Want(Now));

        // The round runs out on the machine's moves; the watcher is told its result.
        var step = Begun(CatteCards.DealOf(0, [(0, "Ks Jh 9c Qs 7h Ac"), (1, "As 10h Qc 8s 9h 2c")]), [0, 1]);
        step = OutOfTime(step, until: _ => false);
        var end = Assert.IsType<RoundEnd>(step.Finished);
        watcher.Read(Wire(Result(end)));
        Assert.Equal(0, watcher.RoundsPlayed);
        Assert.Null(watcher.Want(Now));
        Assert.Null(watcher.Want(Now + end.ResultPhase - TimeSpan.FromMilliseconds(1)));
        Assert.Equal("ready", Assert.IsType<CardBotIntent>(watcher.Want(Now + end.ResultPhase)).Key);
    }

    /// <summary>
    /// With the whole truth of its round that fits its frames (its table's sight, docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F), the bot
    /// plays the super-expert's move for every hand — the person's marked — and for the round's intent: to win it, or to give it to the
    /// person. Its own sight is never asked. The intent changes the move at some decisions, or the check would not tell them apart.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void With_a_truth_that_fits_it_plays_the_super_experts_move_for_every_hand_and_the_rounds_intent(bool give)
    {
        const int PersonSeat = 0;
        var expert = new SuperExpertBrain(playouts: 3);
        var random = new Random(give ? 20261219 : 20261220);
        var (decisions, intentMatters) = (0, 0);
        for (var played = 0; played < 40; played++)
        {
            int[] seats = played % 2 == 0 ? [0, 1, 2] : [0, 2, 3, 5];
            var deal = Deal.Shuffle(seats, seats[random.Next(seats.Length)], new Seeded((ulong)random.NextInt64()));
            var step = Begun(deal, seats);
            var state = Round.Start(deal).State;
            var table = Playing(seats);
            var brains = seats.ToDictionary(seat => seat, _ => new RecordingBrain());
            var seeds = seats.ToDictionary(seat => seat, _ => (ulong)random.NextInt64());
            var twins = seats.ToDictionary(seat => seat, seat => new Seeded(seeds[seat]));
            var bots = seats.Where(seat => seat != PersonSeat)
                .ToDictionary(seat => seat, seat => new CatteBotPlayer(100 + seat, brains[seat], new Seeded(seeds[seat]), expert));
            var person = new Seeded((ulong)random.NextInt64());
            Tell(step, bots);
            while (step.Finished is null)
            {
                var seat = state.TurnSeat!.Value;
                CardBotIntent intent;
                if (seat == PersonSeat)
                {
                    var move = new BaselineBrain().Decide(Truth(state, seat, seats), person);
                    intent = new CardBotIntent("person", move.FaceUp ? CatteWire.PlayUp : CatteWire.PlayDown, new JsonObject { ["cs"] = new JsonArray((JsonNode)move.Card.Code) }, CardBotPace.Move);
                }
                else
                {
                    var bot = bots[seat];
                    bot.See(Sight(step, seats, table, give, person: 100 + PersonSeat));
                    intent = Assert.IsType<CardBotIntent>(bot.Want(Now));
                    var truth = Truth(state, seat, seats);
                    var others = OthersOf(state, seat, seats, PersonSeat);
                    var probe = twins[seat].Copy();
                    var expected = expert.Decide(truth, others, give ? RoundIntent.Give : RoundIntent.Win, twins[seat]);
                    Assert.Equal(expected, MoveOf(intent));
                    Assert.Empty(brains[seat].Seen);
                    intentMatters += expert.Decide(truth, others, give ? RoundIntent.Win : RoundIntent.Give, probe) != expected ? 1 : 0;
                    decisions++;
                    bot.Sent(intent, Now);
                }

                state = Round.Apply(state, seat, MoveOf(intent)).State;
                step = Assert.IsType<RoundStep.Moved>(step.Next.Handle(seat, intent.Command, Body(intent)));
                Tell(step, bots);
            }
        }

        Assert.True(decisions > 300 && intentMatters > 10, $"{decisions} decisions, the intent changing {intentMatters}");
    }

    /// <summary>
    /// A truth that does not fit what the seat's frames say — a dealt seat missing from it, its own cards not those the frames left it
    /// (another round's truth, a stale one) — is left: the bot plays as its seat sees, with its own brain.
    /// </summary>
    [Fact]
    public void A_truth_that_does_not_fit_its_frames_is_left_and_it_plays_as_its_seat_sees()
    {
        int[] seats = [0, 1, 2];
        var deal = CatteCards.DealOf(1, [(0, "Ks Jh 9c Qs 7h Ac"), (1, "As 10h Qc 8s 9h 2c"), (2, "2d 3d 4d 5d Ad Ah")]);
        var other = CatteCards.DealOf(1, [(0, "2s 3s 4s 5s 6s 8h"), (1, "Kh Kd Jc 10d 9s 3h"), (2, "7c 8c 10s Js Qh Qd")]);
        var table = Playing(seats);
        var step = Begun(deal, seats);
        var stranger = Begun(other, seats);

        (string Name, CardBotSight? Sight)[] cases =
        [
            ("none", null),
            ("a seat missing", new CardBotSight([.. seats.Where(seat => seat != 2).Select(seat => TableAudience.Prepare(step.Next.ViewOf(seat, table, TimeSpan.Zero)))], give: false, _ => true)),
            ("another round's", Sight(stranger, seats, table, give: false, person: 0)),
            ("its own, fitting", Sight(step, seats, table, give: false, person: 0)),
        ];
        foreach (var (name, sight) in cases)
        {
            var brain = new RecordingBrain();
            var bot = new CatteBotPlayer(101, brain, new CryptoShuffleSource(), new SuperExpertBrain(playouts: 2));
            Tell(step, new Dictionary<int, CatteBotPlayer> { [1] = bot });
            if (sight is not null)
            {
                bot.See(sight);
            }

            Assert.NotNull(bot.Want(Now));
            Assert.True((brain.Seen.Count == 1) == (name != "its own, fitting"), $"{name}: its own brain asked {brain.Seen.Count} time(s).");
        }

        // After its card the truth it was shown is stale — its own cards are one fewer — and it is left for the next turn.
        var played = new RecordingBrain();
        var player = new CatteBotPlayer(101, played, new CryptoShuffleSource(), new SuperExpertBrain(playouts: 2));
        var seat1 = new Dictionary<int, CatteBotPlayer> { [1] = player };
        Tell(step, seat1);
        var stale = Sight(step, seats, table, give: false, person: 0);
        player.See(stale);
        var first = Assert.IsType<CardBotIntent>(player.Want(Now));
        Assert.Empty(played.Seen);
        player.Sent(first, Now);
        var after = Assert.IsType<RoundStep.Moved>(step.Next.Handle(1, first.Command, Body(first)));
        Tell(after, seat1);

        // Seats 2 and 0 run out of time — their lowest card face down —: seat 1 took round 1, and leads round 2 on that truth.
        var next = OutOfTime(after, until: seat => seat == 1, seat1);
        Assert.Null(next.Finished);
        Assert.NotNull(player.Want(Now.AddSeconds(5)));
        Assert.Single(played.Seen);
    }

    private static CatteBotPlayer Bot() => new(Me, new BaselineBrain(), new CryptoShuffleSource());

    private static RoundStep.Moved Begun(Deal deal, int[] seats) =>
        Assert.IsType<RoundStep.Moved>(CatteRound.Dealt(new DealRequest([.. seats.Select(seat => new DealtSeat(seat, 100 + seat))], 1_000, Memory: null), deal, 200).Begin());

    // The turns run out, the machine playing each (CatteRound.Elapsed), until the round ends or the seat to play is one that stops it.
    private static RoundStep.Moved OutOfTime(RoundStep.Moved step, Func<int, bool> until, Dictionary<int, CatteBotPlayer>? told = null)
    {
        while (step.Finished is null && Assert.IsType<ClockRequest.For>(step.Clock) is var clock && !until(clock.Seat!.Value))
        {
            step = Assert.IsType<RoundStep.Moved>(step.Next.Elapsed(clock.Token));
            if (told is not null)
            {
                Tell(step, told);
            }
        }

        return step;
    }

    // The truth the table shows a bot (TableActor: every dealt seat's own view), each seat a player 100 + seat.
    private static CardBotSight Sight(RoundStep.Moved step, int[] seats, TableSnapshot table, bool give, long person) =>
        new([.. seats.Select(seat => TableAudience.Prepare(step.Next.ViewOf(seat, table, TimeSpan.FromSeconds(12))))], give, player => player != person);

    // What each seat is told of a step, as the table sends it — its own frames and the table's — as JSON, read back.
    private static void Tell(RoundStep.Moved step, Dictionary<int, CatteBotPlayer> bots)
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
        }
    }

    // The result (1801) as the table tells it once the round is settled.
    private static JsonArray Result(RoundEnd end) =>
        end.Result.Tell([.. end.Seats.Select(row => new SeatPayout(row.Seat, row.Net, 1_000_000 + row.Net))]).ToWire();

    // What the rules' state shows the seat to act, numbered by its place among the seats dealt in: what its reader must have made of
    // the frames. Shown: as a page back in the round draws it — a card beaten in rounds 1 to 4 is face down.
    private static SeatMemory Truth(RoundState state, int seat, int[] seats, bool shown = false)
    {
        int Place(int other) => Array.IndexOf(seats, other);
        var index = state.RoundNumber - 1;
        return new SeatMemory(
            Place(seat),
            state.HandOf(seat),
            state.RoundNumber,
            [.. state.Trick.Select(other => state.SeatOf(other).Played[index] is var card && (shown ? card.Showing(state.RoundNumber) : card.FaceUp)
                ? new TrickCard(Place(other), card.Card)
                : new TrickCard(Place(other), null))],
            [.. state.Seats.Select(other => new SeenSeat(Place(other.Seat), other.Hand.Count, other.TricksWon, other.ShutOut))]);
    }

    // Every other seat's cards as the truth holds them, numbered as the seat's frames number them.
    private static ImmutableArray<SeenHand> OthersOf(RoundState state, int seat, int[] seats, int personSeat) =>
        [.. state.Seats.Where(other => other.Seat != seat).Select(other => new SeenHand(Array.IndexOf(seats, other.Seat), other.Hand, other.Seat == personSeat))];

    // The lead of round 1 is weighed hard; every other card as a usual move — never one alone to play (two at the least).
    private static CardBotEffort EffortOf(SeatMemory memory)
    {
        Assert.True(memory.LegalMoves().Length >= 2, $"A seat with {memory.LegalMoves().Length} move(s) in round {memory.RoundNumber}.");
        return memory.Leading && memory.RoundNumber == 1 ? CardBotEffort.Hard : CardBotEffort.Usual;
    }

    // Field by field: an ImmutableArray equals another only when it is the same array.
    private static void Same(SeatMemory truth, SeatMemory seen)
    {
        Assert.Equal((truth.Seat, truth.Hand, truth.RoundNumber), (seen.Seat, seen.Hand, seen.RoundNumber));
        Assert.Equal(truth.Trick.ToArray(), seen.Trick.ToArray());
        Assert.Equal(truth.Seats.ToArray(), seen.Seats.ToArray());
    }

    // The move a bot's command asks the rules for.
    private static Move MoveOf(CardBotIntent intent)
    {
        var card = new Card(Assert.Single(intent.Body["cs"]!.AsArray())!.GetValue<int>());
        return intent.Command switch
        {
            CatteWire.PlayUp => Move.Up(card),
            CatteWire.PlayDown => Move.Down(card),
            _ => throw new Xunit.Sdk.XunitException($"No card is played by {intent.Command}."),
        };
    }

    // As the gateway hands a body over: the client's object with its cmd, decoded from the wire.
    private static JsonObject Body(CardBotIntent intent)
    {
        var body = (JsonObject)intent.Body.DeepClone();
        body["cmd"] = intent.Command;
        return (JsonObject)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(body))!;
    }

    private static TableSnapshot Waiting(long owner) => new(
        Stake: 1_000,
        Phase: TablePhase.Waiting,
        Seats: 6,
        ResultMilliseconds: 5_000,
        Players: [.. new[] { Other, Me }.Select((player, seat) => new TableSeat(player, seat, "player" + player, 1_000_000, IsOwner: player == owner, "1", IsReady: false))],
        Wire: TableWireKind.GenerationB);

    private static TableSnapshot Playing(int[] seats) => new(
        1_000,
        TablePhase.Playing,
        6,
        5_000,
        [.. seats.Select(seat => new TableSeat(100 + seat, seat, "p" + seat, 1_000_000, IsOwner: seat == seats[0], "1", IsReady: false, Dealt: true))],
        Wire: TableWireKind.GenerationB);

    // As the seat receives a frame: the JSON the table encoded, read back.
    private static JsonArray Wire(JsonArray frame) => (JsonArray)JsonNode.Parse(frame.ToJsonString())!;

    // The baseline, and every memory it was handed.
    private sealed class RecordingBrain : ISeatBrain
    {
        private readonly BaselineBrain _baseline = new();

        public List<SeatMemory> Seen { get; } = [];

        public Move Decide(SeatMemory memory, IShuffleSource random)
        {
            Seen.Add(memory);
            return _baseline.Decide(memory, random);
        }
    }

    // A seeded source whose state can be copied (SplitMix64): a twin answers the same draws as the bot's own. Never for money.
    private sealed class Seeded(ulong seed) : IShuffleSource
    {
        private ulong _state = seed;

        public Seeded Copy() => new(_state);

        public int NextBelow(int exclusiveUpperBound)
        {
            _state += 0x9E3779B97F4A7C15;
            var mixed = _state;
            mixed = (mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9;
            mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EB;
            mixed ^= mixed >> 31;
            return (int)(mixed % (ulong)exclusiveUpperBound);
        }
    }
}
