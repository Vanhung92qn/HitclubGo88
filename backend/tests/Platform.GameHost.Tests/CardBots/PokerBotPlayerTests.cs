using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.Poker;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.Poker;
using Platform.GameHost.Tables;
using Platform.Protocol;
using Platform.Protocol.Poker;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// A Poker bot made of the frames its seat is told (docs/THIET-KE-BOT-GAME-BAI.md §4.2, §5.6): the frames are built by the server's own
/// frame builders and travel as JSON, as the seat receives them; what the bot wants is what a client would send — its chips bought when
/// it has fewer than a big blind, "ready" when invited and holding chips, its brain's bet on its turn, once, after the page has turned
/// the street's cards. And over whole rounds of the real game, what it reads from its frames is what the rules' state says.
/// </summary>
public sealed class PokerBotPlayerTests
{
    private const long Me = 9;
    private const long Other = 7;
    private const long Stake = 100;
    private const long BigBlind = 2 * Stake;
    private const long BuyIn = 13_000;
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);

    // A♠ A♥; 7♠ 2♦.
    private static readonly int[] Aces = [0, 3];
    private static readonly int[] Trash = [24, 6];

    [Fact]
    public void Sat_down_with_no_chips_it_buys_them_then_says_ready()
    {
        var bot = Bot();
        bot.Read(Wire(Snapshot(myChips: 0)));
        var buy = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(("buy-in", TableWire.BuyIn, BuyIn), (buy.Key, buy.Command, buy.Body["m"]!.GetValue<long>()));
        bot.Sent(buy, Now);
        Assert.Null(bot.Want(Now.AddSeconds(1)));

        bot.Read(Wire(TableFrames.BoughtIn(Me, BuyIn)));
        var ready = Assert.IsType<CardBotIntent>(bot.Want(Now.AddSeconds(2)));
        Assert.Equal("ready", ready.Key);
        bot.Sent(ready, Now.AddSeconds(2));
        bot.Read(Wire(TableFrames.Ready(Me)));
        Assert.Null(bot.Want(Now.AddSeconds(10)));
    }

    [Theory]
    [InlineData(BigBlind - 1, true)]
    [InlineData(BigBlind, false)]
    public void Below_a_big_blind_a_seat_is_dealt_no_cards_so_it_buys_at_a_big_blind_it_does_not(long chips, bool buys)
    {
        var bot = Bot();
        bot.Read(Wire(Snapshot(chips)));
        var wanted = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(buys ? TableWire.BuyIn : TableWire.Ready, wanted.Command);
    }

    [Fact]
    public void A_buy_in_refused_twice_is_not_asked_again()
    {
        var bot = Bot();
        bot.Read(Wire(Snapshot(myChips: 0)));
        for (var i = 0; i < 2; i++)
        {
            bot.Sent(bot.Want(Now.AddSeconds(10 * i))!, Now.AddSeconds(10 * i));
            bot.Read(Wire(TableFrames.Error("Số dư không đủ.")));
            Assert.NotNull(bot.TakeRefusal());
        }

        Assert.Null(bot.Want(Now.AddSeconds(30)));
    }

    [Fact]
    public void On_its_turn_it_bets_its_brains_move_once()
    {
        var bot = Bot();
        Dealt(bot, Aces, first: Other);
        Assert.True(bot.InRound);
        Assert.Null(bot.Want(Now));

        bot.Read(Wire(PokerFrames.Acted(new PokerMove(Other, PokerSeatStatus.Raise, 600, BuyIn - 600), Me, maxBet: 600)));
        var raise = Assert.IsType<CardBotIntent>(bot.Want(Now.AddSeconds(1)));
        Assert.Equal(PokerWire.Raise, raise.Command);
        Assert.InRange(raise.Body["b"]!.GetValue<long>(), Stake, BuyIn - 600);
        Assert.Same(raise, bot.Want(Now.AddSeconds(2)));
        bot.Sent(raise, Now.AddSeconds(2));
        Assert.Null(bot.Want(Now.AddSeconds(3)));
    }

    [Fact]
    public void Trash_folds_to_a_big_raise_and_a_free_look_is_taken_as_an_easy_move()
    {
        var bot = Bot();
        Dealt(bot, Trash, first: Other);
        bot.Read(Wire(PokerFrames.Acted(new PokerMove(Other, PokerSeatStatus.Raise, 6_000, BuyIn - 6_000), Me, maxBet: 6_000)));
        Assert.Equal(PokerWire.Fold, Assert.IsType<CardBotIntent>(bot.Want(Now)).Command);

        bot = Bot();
        Dealt(bot, Trash, first: Other);
        bot.Read(Wire(PokerFrames.Acted(new PokerMove(Other, PokerSeatStatus.Call, BigBlind, BuyIn - BigBlind), Me, maxBet: BigBlind)));
        var check = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal((PokerWire.Check, CardBotEffort.Easy), (check.Command, check.Effort));
    }

    [Fact]
    public void It_does_not_move_before_the_page_has_turned_the_cards_of_a_street()
    {
        var bot = Bot();
        Dealt(bot, Trash, first: Other);
        bot.Read(Wire(PokerFrames.Street(new PokerMove(Other, PokerSeatStatus.Check, BigBlind, BuyIn - BigBlind), Me, Flop, [2 * BigBlind])));
        Assert.Null(bot.Want(Now));
        Assert.Null(bot.Want(Now + PokerClock.Flop - TimeSpan.FromMilliseconds(1)));
        Assert.NotNull(bot.Want(Now + PokerClock.Flop));

        // One card is quicker, and a move on a street already turned waits for nothing.
        bot = Bot();
        Dealt(bot, Trash, first: Me);
        bot.Read(Wire(PokerFrames.Street(new PokerMove(Other, PokerSeatStatus.Check, BigBlind, BuyIn - BigBlind), Other, Flop, [2 * BigBlind])));
        bot.Read(Wire(PokerFrames.Acted(new PokerMove(Other, PokerSeatStatus.Check, 0, BuyIn - BigBlind), Me, maxBet: 0)));
        Assert.NotNull(bot.Want(Now));

        bot = Bot();
        Dealt(bot, Trash, first: Me);
        bot.Read(Wire(PokerFrames.Street(null, Other, Flop, [2 * BigBlind])));
        bot.Read(Wire(PokerFrames.Street(new PokerMove(Other, PokerSeatStatus.Check, 0, BuyIn - BigBlind), Me, [.. Flop, 20], [2 * BigBlind])));
        Assert.Null(bot.Want(Now));
        Assert.NotNull(bot.Want(Now + PokerClock.OneCard));
    }

    /// <summary>
    /// The generation-B wire names nobody to act with <c>{uid:""}</c> (docs/cong/go88/HOP-DONG-POKER.md §6, §8, §9): a turn of nobody ends
    /// the turn of before — the bot's own call that closed the street and put the board running out is not its turn again —, a move of
    /// nobody changes no seat, a result row of nobody is passed over, and nothing of it throws.
    /// </summary>
    [Fact]
    public void On_the_generation_b_wire_a_turn_of_nobody_is_nobodys_and_the_bot_wants_nothing_while_the_board_runs_out()
    {
        const TableWireKind GenerationB = TableWireKind.GenerationB;
        var bot = Bot();
        bot.Read(Wire(PokerFrames.Snapshot(Table(TablePhase.Waiting, BuyIn) with { Wire = GenerationB }, 40 * Stake, 200 * Stake)));
        bot.Read(Wire(PokerFrames.Deal(Trash, [Other, Me], Other, Other, Me, firstPlayerId: null, GenerationB)));
        Assert.Contains("\"tP\":{\"uid\":\"\"}", Wire(PokerFrames.Deal(Trash, [Other, Me], Other, Other, Me, firstPlayerId: null, GenerationB)).ToJsonString(), StringComparison.Ordinal);
        Assert.True(bot.InRound);
        WantsNothing(bot, Now.AddMinutes(1));

        // Its turn: it calls the other's all in, which closes the street — the flop is turned, and nobody is to act.
        bot.Read(Wire(PokerFrames.Acted(new PokerMove(Other, PokerSeatStatus.AllIn, BuyIn, 0), Me, maxBet: BuyIn)));
        var call = Assert.IsType<CardBotIntent>(bot.Want(Now));
        bot.Sent(call, Now);
        bot.Read(Wire(PokerFrames.Street(new PokerMove(Me, PokerSeatStatus.Call, BuyIn, 0), nextPlayerId: null, Flop, [2 * BuyIn], GenerationB)));
        WantsNothing(bot, Now.AddMinutes(1));

        // The turn and the river: no move, nobody to act.
        bot.Read(Wire(PokerFrames.Street(closing: null, nextPlayerId: null, [.. Flop, 20], [2 * BuyIn], GenerationB)));
        WantsNothing(bot, Now.AddMinutes(2));
        bot.Read(Wire(PokerFrames.Street(closing: null, nextPlayerId: null, [.. Flop, 20, 21], [2 * BuyIn], GenerationB)));
        WantsNothing(bot, Now.AddMinutes(3));
        Assert.True(bot.InRound);

        // The showdown after the run-out: fP names nobody; the rows say the chips.
        bot.Read(Wire(PokerFrames.Finished(
            last: null,
            [new PokerSeatResult(Other, 0, 1_000_000, -BuyIn, new PokerShownHand(0, [1, 46], [1, 46, 8, 13, 30])), new PokerSeatResult(Me, 2 * BuyIn - 260, 1_000_000 + 2 * BuyIn - 260, BuyIn - 260, new PokerShownHand(1, Trash, [24, 6, 8, 13, 30]))],
            [.. Flop, 20, 21],
            [new PokerPot(2 * BuyIn, [Me])],
            GenerationB)));
        Assert.Equal((1, false), (bot.RoundsPlayed, bot.InRound));
    }

    /// <summary>
    /// Nothing wanted at <paramref name="at"/>, nor once the street's cards have been turned on the page: a turn's first ask only starts the
    /// wait for them (<c>Want</c>'s <c>_shownAt</c>), so one ask alone would read nothing from a bot that thinks it holds the turn.
    /// </summary>
    private static void WantsNothing(PokerBotPlayer bot, DateTimeOffset at)
    {
        Assert.Null(bot.Want(at));
        Assert.Null(bot.Want(at + PokerClock.Flop));
    }

    [Fact]
    public void Its_turn_is_near_the_end_only_on_the_river_once_every_other_seat_that_can_bet_has_moved_on_it()
    {
        var bot = Bot();
        Dealt(bot, Trash, first: Other);
        bot.Read(Wire(PokerFrames.Acted(new PokerMove(Other, PokerSeatStatus.Call, BigBlind, BuyIn - BigBlind), Me, maxBet: BigBlind)));
        Assert.False(bot.NearTheEnd);

        bot.Read(Wire(PokerFrames.Street(null, Me, [.. Flop, 20, 21], [2 * BigBlind])));
        Assert.False(bot.NearTheEnd);

        bot.Read(Wire(PokerFrames.Street(null, Other, [.. Flop, 20, 21], [2 * BigBlind])));
        bot.Read(Wire(PokerFrames.Acted(new PokerMove(Other, PokerSeatStatus.Check, 0, BuyIn - BigBlind), Me, maxBet: 0)));
        Assert.True(bot.NearTheEnd);

        bot.Read(Wire(PokerFrames.Acted(new PokerMove(Me, PokerSeatStatus.Raise, 400, BuyIn - BigBlind - 400), Other, maxBet: 400)));
        Assert.False(bot.NearTheEnd);
    }

    [Fact]
    public void The_end_of_a_round_counts_it_and_a_seat_left_short_buys_again()
    {
        var bot = Bot();
        Dealt(bot, Trash, first: Other);
        bot.Read(Wire(PokerFrames.Finished(
            new PokerLastMove(PokerSeatStatus.AllIn, BuyIn, new PokerSeatResult(Other, 2 * BuyIn, 1_000_000, BuyIn, Shown: null)),
            [new PokerSeatResult(Me, Stake, 970_000, Stake - BuyIn, Shown: null)],
            [],
            [new PokerPot(2 * BuyIn, [Other])])));

        Assert.Equal((1, false), (bot.RoundsPlayed, bot.InRound));
        Assert.Equal(TableWire.BuyIn, Assert.IsType<CardBotIntent>(bot.Want(Now)).Command);
    }

    [Fact]
    public void A_round_it_only_watches_asks_nothing_of_it()
    {
        var bot = Bot();
        bot.Read(Wire(PokerFrames.Snapshot(Table(TablePhase.Playing, myChips: BuyIn), 40 * Stake, 200 * Stake)));
        Assert.Equal((false, (CardBotIntent?)null), (bot.InRound, bot.Want(Now)));
    }

    [Fact]
    public void Back_in_a_round_it_reads_its_hole_the_board_the_pots_and_the_turn_from_the_resume()
    {
        var brain = new RecordingBrain();
        var bot = new PokerBotPlayer(Me, brain, new CryptoShuffleSource(), BuyIn);
        var table = Table(TablePhase.Playing, myChips: BuyIn - 600) with
        {
            Players =
            [
                new TableSeat(Other, 0, "player7", 1_000_000, IsOwner: true, "1", IsReady: false, Chips: BuyIn - 900, Dealt: true),
                new TableSeat(Me, 1, "player9", 1_000_000, IsOwner: false, "1", IsReady: false, Chips: BuyIn - 600, Dealt: true),
            ],
        };
        bot.Read(Wire(PokerFrames.ResumeSnapshot(
            table,
            40 * Stake,
            200 * Stake,
            new PokerRoundOnTable(
                300,
                Flop,
                Other,
                Other,
                Me,
                [1_200],
                [new PokerSeatInRound(Other, PokerSeatStatus.Raise, 300, BuyIn - 900), new PokerSeatInRound(Me, PokerSeatStatus.ToAct, 0, BuyIn - 600)]),
            new PokerResume(Me, Trash, 15_000))));
        Assert.True(bot.InRound);
        Assert.NotNull(bot.Want(Now));
        var memory = Assert.Single(brain.Seen);
        Assert.Equal((new Hole(new Card(Trash[0]), new Card(Trash[1])), 3, BuyIn - 600, 0L, 300L, 1_200L), (memory.Hole, memory.Board.Length, memory.Remaining, memory.StreetBet, memory.MaxBet, memory.Gathered));
        var other = Assert.Single(memory.Opponents);
        Assert.Equal((BuyIn - 900, 300L, 0), (other.Remaining, other.StreetBet, other.Raises));
    }

    /// <summary>
    /// Whole rounds of the real game at tables of two to nine, short stacks and all-ins among them, every seat a bot told exactly what the
    /// table tells that seat — on Sunwin's wire and on the generation-B wire, whose run-outs name nobody to act (<c>{uid:""}</c>): at each
    /// decision its memory is what the rules' state says, and how every other seat has bet what a count of the moves says; while the board
    /// runs out no seat wants to move. The rounds must have reached every street, all-ins and side pots, or they prove little.
    /// </summary>
    [Theory]
    [InlineData(TableWireKind.Sunwin)]
    [InlineData(TableWireKind.GenerationB)]
    public void Every_seat_follows_the_whole_table_from_its_frames_as_the_rules_state_shows_it(TableWireKind wire)
    {
        var random = new Random(20261102);
        var (decisions, rivers, runOuts, sidePots, raises) = (0, 0, 0, 0, 0);
        for (var round = 0; round < 150; round++)
        {
            var count = 2 + random.Next(8);
            var seats = Enumerable.Range(0, count).ToArray();
            var chips = seats.ToImmutableDictionary(seat => seat, _ => random.Next(4) == 0 ? BigBlind + random.Next(1, 40) * Stake : random.Next(40, 201) * Stake);
            var deal = Deal.Shuffle(seats, new Seeded(random.Next()));
            var setup = new RoundSetup(deal, chips, Stake, 200, seats[random.Next(count)]);
            var moving = new Seeded(random.Next());
            var brains = seats.ToDictionary(seat => seat, _ => new RecordingBrain(moving));
            var bots = seats.ToDictionary(seat => seat, seat => new PokerBotPlayer(100 + seat, brains[seat], new CryptoShuffleSource(), BuyIn));
            foreach (var bot in bots.Values)
            {
                bot.Read(Wire(PokerFrames.Snapshot(WaitingTable(seats, chips) with { Wire = wire }, 40 * Stake, 200 * Stake)));
            }

            var request = new DealRequest([.. seats.Select(seat => new DealtSeat(seat, 100 + seat))], Stake, Memory: null);
            var state = Round.Start(setup).State;
            var step = Assert.IsType<RoundStep.Moved>(PokerRound.Dealt(request, setup, wire).Begin());
            Tell(step, bots);
            var counted = new Counted(count);
            var now = Now;
            while (step.Finished is null)
            {
                if (state.Phase == RoundPhase.RunOut)
                {
                    // Nobody can bet: nobody is told to act, and no seat — not the one whose move closed the street — wants to.
                    Assert.All(bots.Values, bot => WantsNothing(bot, now.AddSeconds(30)));
                    runOuts++;
                    state = Round.RunOut(state).State;
                    step = Assert.IsType<RoundStep.Moved>(step.Next.Elapsed(Assert.IsType<ClockRequest.For>(step.Clock).Token));
                    Tell(step, bots);
                    continue;
                }

                var seat = state.TurnSeat!.Value;
                now = now.AddSeconds(5);
                Assert.Null(bots[(seat + 1) % count].Want(now));
                bots[seat].Want(now);
                now = now.AddSeconds(2);
                var intent = Assert.IsType<CardBotIntent>(bots[seat].Want(now));
                Same(state, seat, counted, Assert.Single(brains[seat].Seen));
                brains[seat].Seen.Clear();
                decisions++;

                bots[seat].Sent(intent, now);
                var move = MoveOf(intent);
                var moved = Round.Apply(state, seat, move);
                Assert.True(moved.Accepted, $"{intent.Key}: {moved.Refusal}");
                counted.Saw(state, moved.State, seat, move);
                raises += moved.State.MaxBet > state.MaxBet && moved.State.Street == state.Street ? 1 : 0;
                state = moved.State;
                step = Assert.IsType<RoundStep.Moved>(step.Next.Handle(seat, intent.Command, Body(intent)));
                Tell(step, bots);
            }

            rivers += state.Street == Street.River ? 1 : 0;
            sidePots += state.Outcome!.Pots.Length > 1 ? 1 : 0;
        }

        Assert.True(decisions > 1_500 && rivers > 20 && runOuts > 20 && sidePots > 5 && raises > 200, $"{decisions} decisions, {rivers} rivers, {runOuts} streets run out, {sidePots} side pots, {raises} raises");
    }

    // What the rules' state shows the seat to act; how each seat has bet, by a count of the moves: what its reader must have made of the frames.
    private static void Same(PokerRoundState state, int seat, Counted counted, SeatMemory seen)
    {
        var own = state.SeatOf(seat);
        Assert.Equal(own.Hole, seen.Hole);
        Assert.Equal(state.Setup.Deal.Board.Take(Round.Revealed(state.Street)), seen.Board);
        Assert.Equal((own.Remaining, own.StreetBet, state.Setup.Stake, state.MaxBet), (seen.Remaining, seen.StreetBet, seen.Stake, seen.MaxBet));
        Assert.Equal(state.Seats.Sum(s => s.Committed - s.StreetBet), seen.Gathered);
        Assert.Equal(state.Seats.Sum(s => s.Committed), seen.Pot);
        Assert.Equal(counted.StreetRaises[seat], seen.StreetRaises);
        Assert.Equal(Round.RaiseRange(state, seat), seen.RaiseRange);
        Assert.Equal(
            state.Seats.Where(s => s.Seat != seat).Select(s => (100L + s.Seat, s.Remaining, s.StreetBet, s.Folded, counted.Preflop[s.Seat], counted.Later[s.Seat], counted.Called[s.Seat], s.HasActed)).OrderBy(row => row.Item1).ToArray(),
            seen.Opponents.Select(o => (o.PlayerId, o.Remaining, o.StreetBet, o.Folded, o.PreflopRaises, o.LaterRaises, o.CalledABet, o.ActedThisStreet)).OrderBy(row => row.Item1).ToArray());
    }

    private static Move MoveOf(CardBotIntent intent) => intent.Command switch
    {
        PokerWire.Raise => Move.Raise(intent.Body["b"]!.GetValue<long>()),
        PokerWire.Call => Move.Call,
        PokerWire.Fold => Move.Fold,
        PokerWire.Check => Move.Check,
        _ => throw new Xunit.Sdk.XunitException($"No move is asked by {intent.Command}."),
    };

    // What each seat is told of a step, as the table sends it — its own frames and the table's — as JSON, read back.
    private static void Tell(RoundStep.Moved step, Dictionary<int, PokerBotPlayer> bots)
    {
        foreach (var narration in step.Tell)
        {
            foreach (var (seat, bot) in bots)
            {
                var frame = narration switch
                {
                    Narration.Public told => told.Frame.ToWire(),
                    Narration.Private told when told.Frame.Seat == seat => told.Frame.ToWire(),
                    _ => null,
                };
                if (frame is not null)
                {
                    bot.Read(Wire(frame));
                }
            }
        }
    }

    // As the gateway hands a body over: the client's object with its cmd, decoded from the wire.
    private static JsonObject Body(CardBotIntent intent) => (JsonObject)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(intent.Body))!;

    private static TableSnapshot WaitingTable(int[] seats, ImmutableDictionary<int, long> chips) => new(
        Stake: Stake,
        Phase: TablePhase.Waiting,
        Seats: 9,
        ResultMilliseconds: 7_000,
        Players: [.. seats.Select(seat => new TableSeat(100 + seat, seat, "player" + seat, 1_000_000, IsOwner: seat == 0, "1", IsReady: true, Chips: chips[seat], Dealt: false))]);

    private static PokerBotPlayer Bot() => new(Me, new BaselineBrain(), new CryptoShuffleSource(), BuyIn);

    private static readonly int[] Flop = [8, 13, 30];

    private static void Dealt(PokerBotPlayer bot, int[] hole, long first)
    {
        bot.Read(Wire(Table2Seats()));
        bot.Read(Wire(PokerFrames.Deal(hole, [Other, Me], Other, Other, Me, first)));
    }

    private static JsonArray Table2Seats() => PokerFrames.Snapshot(Table(TablePhase.Waiting, BuyIn), 40 * Stake, 200 * Stake);

    private static JsonArray Snapshot(long myChips) => PokerFrames.Snapshot(Table(TablePhase.Waiting, myChips), 40 * Stake, 200 * Stake);

    private static TableSnapshot Table(TablePhase phase, long myChips) => new(
        Stake: Stake,
        Phase: phase,
        Seats: 5,
        ResultMilliseconds: 7_000,
        Players:
        [
            new TableSeat(Other, 0, "player7", 1_000_000, IsOwner: true, "1", IsReady: false, Chips: BuyIn, Dealt: phase == TablePhase.Playing),
            new TableSeat(Me, 1, "player9", 1_000_000, IsOwner: false, "1", IsReady: false, Chips: myChips, Dealt: false),
        ]);

    // As the seat receives a frame: the JSON the table encoded, read back.
    private static JsonArray Wire(JsonArray frame) => (JsonArray)JsonNode.Parse(frame.ToJsonString())!;

    /// <summary>How each seat has bet, counted from the rules' own steps as a seat at the table sees them.</summary>
    private sealed class Counted(int seats)
    {
        public int[] Preflop { get; } = new int[seats];

        public int[] Later { get; } = new int[seats];

        public bool[] Called { get; } = new bool[seats];

        public int[] StreetRaises { get; } = new int[seats];

        public void Saw(PokerRoundState before, PokerRoundState after, int seat, Move move)
        {
            var mine = before.SeatOf(seat);
            var bet = after.Street == before.Street ? after.SeatOf(seat).StreetBet : mine.StreetBet + (after.SeatOf(seat).Committed - mine.Committed);
            if (bet > before.MaxBet)
            {
                (before.Street == Street.Preflop ? Preflop : Later)[seat]++;
            }
            else if (bet > mine.StreetBet && before.MaxBet > (before.Street == Street.Preflop ? before.Setup.BigBlind : 0))
            {
                Called[seat] = true;
            }

            StreetRaises[seat] += move.Kind == MoveKind.Raise ? 1 : 0;
            if (after.Street != before.Street)
            {
                Array.Clear(StreetRaises);
            }
        }
    }

    /// <summary>A brain that plays the novice's moves, all in now and then, and keeps every memory it was asked with.</summary>
    private sealed class RecordingBrain(IShuffleSource? moving = null) : ISeatBrain
    {
        public List<SeatMemory> Seen { get; } = [];

        public Move Decide(SeatMemory memory, IShuffleSource random)
        {
            Seen.Add(memory);
            var source = moving ?? random;
            return moving is not null && memory.RaiseRange is { } range && source.NextBelow(12) == 0 ? Move.Raise(range.Most) : new NoviceBrain().Decide(memory, source);
        }
    }

    private sealed class Seeded(int seed) : IShuffleSource
    {
        private readonly Random _random = new(seed);

        public int NextBelow(int exclusiveUpperBound) => _random.Next(exclusiveUpperBound);
    }
}
