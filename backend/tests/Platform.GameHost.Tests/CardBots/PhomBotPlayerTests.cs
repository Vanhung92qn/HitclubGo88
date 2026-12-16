using System.Text.Json.Nodes;
using Games.Phom.FlatEats;
using Games.Phom;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.Phom;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Phom;
using Platform.Protocol;
using Platform.Protocol.Phom;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// A Phỏm bot made of the frames its seat is told (docs/THIET-KE-BOT-GAME-BAI.md §4.2, §5.5): the frames are built by the
/// server's own frame builders and travel as JSON, as the seat receives them; what the bot wants is what a client would send
/// — "ready" as a guest, the start as the owner; on its turn one move at a time: a dry win declared, eat when the server says
/// it may, draw otherwise, then throw one card — <c>{cs: code}</c>, one number.
/// </summary>
public sealed class PhomBotPlayerTests
{
    private const long Me = 9;
    private const long Other = 7;
    private static readonly DateTimeOffset Now = new(2026, 10, 28, 9, 0, 0, TimeSpan.Zero);

    // A♠ 2♠ 3♠ 5♣ 5♦ 9♥ J♥ K♦ Q♣ — a run, a pair and odd cards; and the tenth card of the seat that plays first, 7♥.
    private static readonly int[] Nine = [0, 4, 8, 17, 18, 35, 43, 50, 45];
    private static readonly int[] Ten = [.. Nine, 27];

    // A♠ 5♠ 9♠ K♠ 2♣ 6♣ 10♣ 3♦ 7♦ — no meld and no cạ: a dry win.
    private static readonly int[] Dry = [0, 16, 32, 48, 5, 21, 37, 10, 26];

    [Fact]
    public void A_guest_says_ready_and_an_owner_starts_once_every_other_seat_is_ready()
    {
        var guest = Bot();
        guest.Read(Wire(TableFrames.Snapshot(Snapshot(owner: Other))));
        Assert.Equal("ready", Assert.IsType<CardBotIntent>(guest.Want(Now)).Key);

        // A table of four, two seated: the owner waits for one more player, 4–9 s from the first "ready" it saw; a full table
        // starts at once.
        var owner = Bot();
        owner.Read(Wire(TableFrames.Snapshot(Snapshot(owner: Me))));
        Assert.Null(owner.Want(Now));
        owner.Read(Wire(TableFrames.Ready(Other)));
        Assert.Null(owner.Want(Now));
        Assert.Null(owner.Want(Now + CardBotOwnerPatience.Least - TimeSpan.FromMilliseconds(1)));
        Assert.Equal("start", Assert.IsType<CardBotIntent>(owner.Want(Now + CardBotOwnerPatience.Most)).Key);

        var full = Bot();
        full.Read(Wire(TableFrames.Snapshot(Snapshot(owner: Me) with { Seats = 2 })));
        full.Read(Wire(TableFrames.Ready(Other)));
        Assert.Equal("start", Assert.IsType<CardBotIntent>(full.Want(Now)).Key);
    }

    /// <summary>
    /// The steps of a turn share one clock (<see cref="PhomClock.Turn"/>), and so one latest, inside the bar. A hold of the round ended
    /// gave the turn a new clock: the latest starts over from the first look after it, for the step at hand and any after it.
    /// </summary>
    [Fact]
    public void The_steps_of_a_turn_share_a_latest_inside_the_bar_until_the_table_renews_the_clock()
    {
        var bot = Bot();
        bot.Read(Wire(PhomFrames.Deal(new PhomDeal(Ten, FirstPlayerId: Me, [Other, Me], MayDeclare: false))));

        var latest = Assert.IsType<CardBotIntent>(bot.Want(Now)).Latest;
        Assert.NotNull(latest);
        Assert.True(latest > Now && latest < Now + PhomClock.TurnBar, $"The latest of a turn begun at {Now}: {latest}.");
        Assert.Equal(latest, Assert.IsType<CardBotIntent>(bot.Want(Now + TimeSpan.FromSeconds(5))).Latest);

        var renewedAt = Now + TimeSpan.FromSeconds(40);
        bot.ClockRenewed();
        Assert.Equal(renewedAt + (latest - Now), Assert.IsType<CardBotIntent>(bot.Want(renewedAt)).Latest);
        Assert.Equal(renewedAt + (latest - Now), Assert.IsType<CardBotIntent>(bot.Want(renewedAt + TimeSpan.FromSeconds(1))).Latest);
    }

    [Fact]
    public void Playing_first_with_ten_cards_it_throws_one_card_as_one_number_and_not_on_anybody_elses_turn()
    {
        var bot = Bot();
        bot.Read(Wire(PhomFrames.Deal(new PhomDeal(Ten, FirstPlayerId: Me, [Other, Me], MayDeclare: false))));
        Assert.True(bot.InRound);

        var thrown = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(PhomWire.Discard, thrown.Command);
        var card = thrown.Body["cs"]!.GetValue<int>();
        Assert.Contains(card, Ten);
        bot.Sent(thrown, Now);
        Assert.Null(bot.Want(Now.AddSeconds(1)));

        bot.Read(Wire(PhomFrames.Turn(Me, card, Other)));
        Assert.Null(bot.Want(Now.AddSeconds(2)));
    }

    [Fact]
    public void On_its_turn_it_eats_when_the_server_says_it_may_and_draws_otherwise_then_throws()
    {
        var eater = Bot();
        eater.Read(Wire(PhomFrames.Deal(new PhomDeal(Nine, FirstPlayerId: Other, [Other, Me], MayDeclare: false))));
        Assert.Null(eater.Want(Now));
        eater.Read(Wire(PhomFrames.Turn(Other, 12, Me, mayEat: true)));
        Assert.Equal(PhomWire.Eat, Assert.IsType<CardBotIntent>(eater.Want(Now)).Command);

        var drawer = Bot();
        drawer.Read(Wire(PhomFrames.Deal(new PhomDeal(Nine, FirstPlayerId: Other, [Other, Me], MayDeclare: false))));
        drawer.Read(Wire(PhomFrames.Turn(Other, 51, Me, mayEat: false)));
        var draw = Assert.IsType<CardBotIntent>(drawer.Want(Now));
        Assert.Equal(PhomWire.Draw, draw.Command);
        drawer.Sent(draw, Now);
        drawer.Read(Wire(PhomFrames.DrawnToDrawer(Me, 27, noMeld: false, new PhomHints([], [], []))));

        // Drawn: the highest card out of a meld goes — the king of diamonds.
        var thrown = Assert.IsType<CardBotIntent>(drawer.Want(Now.AddSeconds(1)));
        Assert.Equal((PhomWire.Discard, 50), (thrown.Command, thrown.Body["cs"]!.GetValue<int>()));
    }

    /// <summary>
    /// A seat that threw its last card has a turn again when its discard is eaten: its hand is empty and the turn is its own, and it
    /// draws — left to the table's clock, that was a machine's turn in about one Phỏm round in two hundred (2026-10-31, measured).
    /// </summary>
    [Fact]
    public void A_seat_with_no_card_left_takes_its_turn_as_any_other()
    {
        var playing = new TableSnapshot(1_000, TablePhase.Playing, 4, 5_000, [.. new[] { Other, Me }.Select((player, seat) => new TableSeat(player, seat, "player" + player, 1_000_000, IsOwner: seat == 0, "1", IsReady: false))]);
        var bot = Bot();
        bot.Read(Wire(PhomFrames.ResumeSnapshot(playing, new PhomResume(
            Me,
            [],
            Me,
            10_000,
            StockLeft: 7,
            [],
            [new PhomSeatProgress(Me, PhomSeatStatus.ToTake, 0, [1, 2, 3], []), new PhomSeatProgress(Other, PhomSeatStatus.Waiting, 5, [], [])],
            new PhomTurnHints(null, new PhomHints([], [], []))))));

        Assert.True(bot.InRound);
        Assert.Equal(PhomWire.Draw, Assert.IsType<CardBotIntent>(bot.Want(Now)).Command);
    }

    [Fact]
    public void Its_round_is_near_the_end_once_the_stock_holds_a_draw_a_seat_or_fewer()
    {
        var hints = new PhomHints([], [], []);
        var bot = Bot();
        bot.Read(Wire(PhomFrames.Deal(new PhomDeal(Nine, FirstPlayerId: Other, [Other, Me], MayDeclare: false))));
        Assert.False(bot.NearTheEnd);

        // Two seats, a stock of seven: four draws leave three, the fifth two — the last lap.
        bot.Read(Wire(PhomFrames.Turn(Other, 51, Me, mayEat: false)));
        bot.Read(Wire(PhomFrames.DrawnToDrawer(Me, 27, noMeld: false, hints)));
        bot.Read(Wire(PhomFrames.Turn(Me, 0, Other)));
        bot.Read(Wire(PhomFrames.Drawn(Other, noMeld: false)));
        bot.Read(Wire(PhomFrames.Turn(Other, 47, Me, mayEat: false)));
        bot.Read(Wire(PhomFrames.DrawnToDrawer(Me, 26, noMeld: false, hints)));
        bot.Read(Wire(PhomFrames.Turn(Me, 4, Other)));
        bot.Read(Wire(PhomFrames.Drawn(Other, noMeld: false)));
        bot.Read(Wire(PhomFrames.Turn(Other, 39, Me, mayEat: false)));
        Assert.False(bot.NearTheEnd);
        bot.Read(Wire(PhomFrames.DrawnToDrawer(Me, 25, noMeld: false, hints)));
        Assert.True(bot.NearTheEnd);
    }

    [Fact]
    public void The_next_ready_waits_out_the_tables_result_phase_and_a_declared_wins_longer_one()
    {
        PhomResultRow[] rows = [new(Other, 1_010_000, 10_000, Place: 2, Points: 0, [], []), new(Me, 990_000, -10_000, Place: 3, Points: 30, [0, 4], [])];

        // Played out: the table's whole result phase — a word inside it is refused "busy" to an owner.
        var bot = Bot();
        bot.Read(Wire(PhomFrames.Deal(new PhomDeal(Nine, FirstPlayerId: Other, [Other, Me], MayDeclare: false))));
        bot.Read(Wire(PhomFrames.LastDiscard(Other, 51, rows)));
        Assert.Null(bot.Want(Now));
        Assert.Null(bot.Want(Now + PhomClock.ResultPhase - TimeSpan.FromMilliseconds(1)));
        Assert.Equal("ready", Assert.IsType<CardBotIntent>(bot.Want(Now + PhomClock.ResultPhase)).Key);

        // A declared win lays the winner's melds out first: longer.
        var won = Bot();
        won.Read(Wire(PhomFrames.Deal(new PhomDeal(Nine, FirstPlayerId: Other, [Other, Me], MayDeclare: false))));
        won.Read(Wire(PhomFrames.Declared(Other, [], rows)));
        Assert.Null(won.Want(Now));
        Assert.Null(won.Want(Now + PhomClock.WinResultPhase - TimeSpan.FromMilliseconds(1)));
        Assert.Equal("ready", Assert.IsType<CardBotIntent>(won.Want(Now + PhomClock.WinResultPhase)).Key);
    }

    [Fact]
    public void A_dry_win_is_declared_before_any_move_whoever_is_to_act()
    {
        var bot = Bot();
        bot.Read(Wire(PhomFrames.Deal(new PhomDeal(Dry, FirstPlayerId: Other, [Other, Me], MayDeclare: true))));
        Assert.Equal(PhomWire.Declare, Assert.IsType<CardBotIntent>(bot.Want(Now)).Command);
    }

    /// <summary>
    /// The whole table a seat follows for the expert (<see cref="SeenTable"/>) is the table as the rules hold it: rounds of two
    /// to four seats — numbered with gaps, as a table seats them — played to their end through the server's own round and
    /// frames, every seat a bot that reads what its seat is told; at each of its decisions, what it knows is what the rules'
    /// state shows the whole table, numbered from it. Eats, final eats, lays and sends all happen, or the check saw nothing. Each
    /// version under its own rules (<see cref="PhomVariants"/>): at Hitclub's and Go88's an eat is told at its own price, which the
    /// seat's sight prices again, and a round may end on a lay or a send down to one card.
    /// </summary>
    [Theory]
    [InlineData(PhomVariants.FlatEatsGameId)]
    [InlineData(PhomVariants.RisingEatsGameId)]
    public void Every_seat_follows_the_whole_table_from_its_frames_as_the_rules_state_shows_it(int gameId)
    {
        var rules = PhomVariants.Of(gameId).Rules;
        int[][] layouts = [[0, 2], [1, 2, 3], [0, 1, 2, 3], [0, 3], [0, 2, 3]];
        var random = new Random(20261029);
        var (decisions, eats, finalEats, lays, sends) = (0, 0, 0, 0, 0);
        for (var round = 0; round < 150; round++)
        {
            var seats = layouts[round % layouts.Length];
            var deal = Deal.Shuffle(seats, seats[random.Next(seats.Length)], new Seeded(random.Next()));
            var brains = seats.ToDictionary(seat => seat, _ => new RecordingBrain());
            var bots = seats.ToDictionary(seat => seat, seat => new PhomBotPlayer(100 + seat, rules, brains[seat], new CryptoShuffleSource()));
            var request = new DealRequest([.. seats.Select(seat => new DealtSeat(seat, 100 + seat))], 1_000, Memory: null);
            var step = Assert.IsType<RoundStep.Moved>(PhomRound.Dealt(request, deal, 0, rules).Begin());
            var state = Round.Start(deal, rules).State;
            Tell(step, bots);
            while (step.Finished is null)
            {
                var seat = state.TurnSeat!.Value;
                var intent = Assert.IsType<CardBotIntent>(bots[seat].Want(Now));
                Same(Truth(state, seat, seats), Assert.Single(brains[seat].Seen));
                brains[seat].Seen.Clear();
                decisions++;

                bots[seat].Sent(intent, Now);
                var moved = Round.Apply(state, seat, MoveOf(intent));
                Assert.True(moved.Accepted, $"{intent.Key}: {moved.Refusal}");
                state = moved.State;
                step = Assert.IsType<RoundStep.Moved>(step.Next.Handle(seat, intent.Command, Body(intent)));
                Tell(step, bots);
                sends += intent.Command == PhomWire.Send ? 1 : 0;
            }

            Assert.True(state.IsFinished);
            eats += state.Eats.Length;
            finalEats += state.Eats.Count(eat => eat.IsFinal);
            lays += state.Seats.Count(seat => seat.HasLaid);
        }

        Assert.True(decisions > 3_000 && eats > 100 && finalEats > 10 && lays > 100 && sends > 10, $"{decisions} decisions, {eats} eats ({finalEats} final), {lays} lays, {sends} sends");
    }

    /// <summary>
    /// Each version's bots, at every skill, read the table and think under its own rules (<see cref="PhomVariants"/>): the
    /// player's sight and every brain take the one rule set of the version's id; an id no version has is no bot game.
    /// </summary>
    [Theory]
    [InlineData(PhomVariants.FlatEatsGameId)]
    [InlineData(PhomVariants.RisingEatsGameId)]
    public void Each_versions_bots_play_under_its_own_rules(int gameId)
    {
        var game = new PhomBotGame(gameId);
        Assert.Equal(gameId, game.GameId);
        foreach (var skill in new[] { CardBotSkill.Novice, CardBotSkill.Baseline, CardBotSkill.Expert })
        {
            Assert.Same(PhomVariants.Of(gameId).Rules, Assert.IsType<PhomBotPlayer>(game.NewPlayer(Me, skill, buyIn: 1_000_000)).Rules);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => new PhomBotGame(1008));
    }

    /// <summary>
    /// A 202 of a running round reads alike on both wires: Sunwin's says <c>gS</c> 3 and <c>re</c> 1, the generation-B wire's (Hitclub,
    /// Go88; 2008's tables) <c>gS</c> 4 and <c>re</c> true (TableFrames.Snapshot, TableFrames.ResumeMark). A seat back in its round
    /// takes its turn; a seat that watches it says nothing — no "ready" while the round runs.
    /// </summary>
    [Theory]
    [InlineData(TableWireKind.Sunwin)]
    [InlineData(TableWireKind.GenerationB)]
    public void A_running_round_reads_alike_on_either_wire_a_seat_back_in_it_plays_its_turn_and_a_watcher_waits(TableWireKind wire)
    {
        var seats = new[] { Other, Me, 8 }.Select((player, seat) => new TableSeat(player, seat, "player" + player, 1_000_000, IsOwner: seat == 0, "1", IsReady: false)).ToArray();
        var progress = new[]
        {
            new PhomSeatProgress(Me, PhomSeatStatus.ToTake, 9, [], []), new PhomSeatProgress(Other, PhomSeatStatus.Waiting, 9, [51], []),
        };
        var playing = new TableSnapshot(1_000, TablePhase.Playing, 4, 5_000, [seats[0] with { Dealt = true }, seats[1] with { Dealt = true }]) { Wire = wire };
        var resume = Wire(PhomFrames.ResumeSnapshot(playing, new PhomResume(
            Me, Nine, Me, 10_000, StockLeft: 7, [], progress, new PhomTurnHints(null, new PhomHints([], [], [])))));
        Assert.Equal(wire == TableWireKind.GenerationB ? (4, "true") : (3, "1"), ((int)resume[1]!["gS"]!, resume[1]!["re"]!.ToJsonString()));

        var bot = Bot();
        bot.Read(resume);
        Assert.True(bot.InRound);
        Assert.Equal(PhomWire.Draw, Assert.IsType<CardBotIntent>(bot.Want(Now)).Command);

        // The third seat sat down after the deal: a watcher's 202, no hand — it is not in the round, and the round is on.
        var watching = new TableSnapshot(1_000, TablePhase.Playing, 4, 5_000, [seats[0] with { Dealt = true }, seats[1] with { Dealt = true }, seats[2]]) { Wire = wire };
        var watcher = new PhomBotPlayer(8, FlatEatsRules.Rules, new BaselineBrain(), new CryptoShuffleSource());
        watcher.Read(Wire(PhomFrames.WatchSnapshot(watching, new PhomWatch(8, Me, 10_000, StockLeft: 7, [], [.. progress, new PhomSeatProgress(8, PhomSeatStatus.NotDealt, 0, [], [])]))));
        Assert.False(watcher.InRound);
        Assert.Null(watcher.Want(Now));
    }

    [Fact]
    public void After_a_resume_or_a_turn_that_is_not_the_next_seats_it_plays_without_the_table()
    {
        // Back in a running round: the 202 tells the seat its own cards and what the table shows now — not the eats it missed.
        var deal = PhomCards.DealOf(0, [(0, "As 2s 3s 7h 8c 9d Jc Qh Kd 5c"), (1, "Ks Kc 4h 6d 10s Js 2h 9c 5d")]);
        var request = new DealRequest([new DealtSeat(0, Other), new DealtSeat(1, Me)], 1_000, Memory: null);
        var begun = Assert.IsType<RoundStep.Moved>(PhomRound.Dealt(request, deal, 0, FlatEatsRules.Rules).Begin());
        var thrown = Assert.IsType<RoundStep.Moved>(begun.Next.Handle(0, PhomWire.Discard, Body(PhomWire.Discard, 50)));
        var playing = new TableSnapshot(1_000, TablePhase.Playing, 4, 5_000, [.. new[] { Other, Me }.Select((player, seat) => new TableSeat(player, seat, "player" + player, 1_000_000, IsOwner: seat == 0, "1", IsReady: false))]);
        var resumed = new RecordingBrain();
        var back = new PhomBotPlayer(Me, FlatEatsRules.Rules, resumed, new CryptoShuffleSource());
        back.Read(Wire(thrown.Next.ViewOf(1, playing, TimeSpan.FromSeconds(10)).ToWire()));
        Assert.NotNull(back.Want(Now));
        Assert.Null(Assert.Single(resumed.Seen).Table);

        // Three seats: the seat after the thrower is the next to act, never another — a frame that says so loses the table.
        var followed = new RecordingBrain();
        var bot = new PhomBotPlayer(Me, FlatEatsRules.Rules, followed, new CryptoShuffleSource());
        bot.Read(Wire(PhomFrames.Deal(new PhomDeal(Nine, FirstPlayerId: Other, [Other, 8, Me], MayDeclare: false))));
        bot.Read(Wire(PhomFrames.Turn(Other, 51, Me, mayEat: false)));
        Assert.NotNull(bot.Want(Now));
        Assert.Null(Assert.Single(followed.Seen).Table);

        var inTurn = new RecordingBrain();
        bot = new PhomBotPlayer(Me, FlatEatsRules.Rules, inTurn, new CryptoShuffleSource());
        bot.Read(Wire(PhomFrames.Deal(new PhomDeal(Nine, FirstPlayerId: Other, [Other, Me, 8], MayDeclare: false))));
        bot.Read(Wire(PhomFrames.Turn(Other, 51, Me, mayEat: false)));
        Assert.NotNull(bot.Want(Now));
        var table = Assert.IsType<SeenTable>(Assert.Single(inTurn.Seen).Table);
        Assert.Equal([9, 9, 9], table.Seats.Select(seat => seat.Cards));
        Assert.Equal((2, new Card(51)), table.LastDiscard);
        Assert.Equal(Deal.StockSize(3), table.Stock);
    }

    private static PhomBotPlayer Bot() => new(Me, FlatEatsRules.Rules, new BaselineBrain(), new CryptoShuffleSource());

    // What each seat is told of a step, as the table sends it — its own frames and the table's — as JSON, read back.
    private static void Tell(RoundStep.Moved step, Dictionary<int, PhomBotPlayer> bots)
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

    // What the rules' state shows the seat to act, numbered from it in the order of play: what its reader must have made of the frames.
    private static SeatMemory Truth(RoundState state, int seat, int[] seats)
    {
        var count = seats.Length;
        var me = Array.IndexOf(seats, seat);
        int From(int other) => (((Array.IndexOf(seats, other) - me) % count) + count) % count;
        var own = state.SeatOf(seat);
        var table = new SeenTable(
            [.. Enumerable.Range(0, count).Select(step => state.SeatOf(seats[(me + step) % count])).Select(s => new SeenSeat(s.Hand.Count, s.Eaten, s.Discards, s.LaidOrder, s.HasActed))],
            [.. state.Table.Select(laid => laid with { Seat = From(laid.Seat) })],
            state.Stock.Length,
            state.LastDiscard is { } discard ? (From(discard.Seat), discard.Card) : null,
            [.. state.Eats.Select(eat => eat with { EaterSeat = From(eat.EaterSeat), VictimSeat = From(eat.VictimSeat) })],
            state.LastMove,
            state.LastMove == MoveKind.Draw ? state.Drawn : null);
        return new SeatMemory(
            own.Hand, own.Eaten, own.HasLaid, own.Discards.Length, state.Step, state.Step == TurnStep.Take && Round.Check(state, seat, Move.Eat) is null,
            MayDeclareDry: false, [.. state.Table.Where(meld => meld.Seat != seat)]) { Table = table };
    }

    // Field by field: an ImmutableArray equals another only when it is the same array.
    private static void Same(SeatMemory truth, SeatMemory seen)
    {
        Assert.Equal((truth.Hand, truth.Eaten, truth.HasLaid, truth.Discards, truth.Step, truth.MayEat), (seen.Hand, seen.Eaten, seen.HasLaid, seen.Discards, seen.Step, seen.MayEat));
        Assert.Equal(truth.OthersMelds.Select(meld => (meld.Id, meld.Meld)).ToArray(), seen.OthersMelds.Select(meld => (meld.Id, meld.Meld)).ToArray());
        var expected = truth.Table!;
        var table = Assert.IsType<SeenTable>(seen.Table);
        Assert.Equal(expected.Seats.Select(s => (s.Cards, s.Eaten, s.LaidOrder, s.HasActed, string.Join(',', s.Discards))).ToArray(), table.Seats.Select(s => (s.Cards, s.Eaten, s.LaidOrder, s.HasActed, string.Join(',', s.Discards))).ToArray());
        Assert.Equal(expected.Melds.ToArray(), table.Melds.ToArray());
        Assert.Equal(expected.Eats.ToArray(), table.Eats.ToArray());
        Assert.Equal((expected.Stock, expected.LastDiscard, expected.LastMove, expected.Drawn), (table.Stock, table.LastDiscard, table.LastMove, table.Drawn));
    }

    // The move a bot's command asks the rules for.
    private static Move MoveOf(CardBotIntent intent) => intent.Command switch
    {
        PhomWire.Draw => Move.Draw,
        PhomWire.Eat => Move.Eat,
        PhomWire.Declare => Move.Declare,
        PhomWire.Lay => Move.Lay(CardSet.Of([.. intent.Body["cs"]!.AsArray().Select(code => new Card(code!.GetValue<int>()))])),
        PhomWire.Send => Move.Send(CardSet.Of([.. intent.Body["cs"]!.AsArray().Select(code => new Card(code!.GetValue<int>()))])),
        PhomWire.Discard => Move.Discard(new Card(intent.Body["cs"]!.GetValue<int>())),
        _ => throw new Xunit.Sdk.XunitException($"No move is asked by {intent.Command}."),
    };

    // As the gateway hands a body over: the client's object with its cmd, decoded from the wire.
    private static JsonObject Body(CardBotIntent intent) => (JsonObject)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(intent.Body))!;

    private static JsonObject Body(long command, int card) =>
        (JsonObject)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(new JsonObject { ["cmd"] = command, ["cs"] = card }))!;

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

    private sealed class Seeded(int seed) : IShuffleSource
    {
        private readonly Random _random = new(seed);

        public int NextBelow(int exclusiveUpperBound) => _random.Next(exclusiveUpperBound);
    }

    private static TableSnapshot Snapshot(long owner) => new(
        Stake: 1_000,
        Phase: TablePhase.Waiting,
        Seats: 4,
        ResultMilliseconds: 5_000,
        Players: [.. new[] { Other, Me }.Select((player, seat) => new TableSeat(player, seat, "player" + player, 1_000_000, IsOwner: player == owner, "1", IsReady: false))]);

    // As the seat receives a frame: the JSON the table encoded, read back.
    private static JsonArray Wire(JsonArray frame) => (JsonArray)JsonNode.Parse(frame.ToJsonString())!;
}
