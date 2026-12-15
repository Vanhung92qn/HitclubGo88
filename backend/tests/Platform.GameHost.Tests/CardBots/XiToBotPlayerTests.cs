using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.XiTo;
using Games.XiTo.CappedFourStreets;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.XiTo;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.XiTo;
using Platform.Protocol;
using Platform.Protocol.Tables;
using Platform.Protocol.XiTo;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// A Xì Tố bot made of the frames its seat is told (docs/THIET-KE-BOT-GAME-BAI.md §5.7): the frames are built by the server's own
/// frame builders and travel as JSON, as the seat receives them; what the bot wants is what a client would send. Above all, what
/// its reader makes of the frames is what the rules' state shows, on every turn of rounds played at random.
/// </summary>
public sealed class XiToBotPlayerTests
{
    private const long Me = 9;
    private const long Other = 7;
    private const long Stake = 1_000;
    private const long BuyIn = 30_000;
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);

    private static readonly int[] Aces = [XiToKit.C("A♠"), XiToKit.C("A♣")];
    private static readonly int[] Mixed = [XiToKit.C("7♦"), XiToKit.C("K♠")];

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
    public void Dealt_it_chooses_one_of_its_two_cards_as_one_number_once_inside_the_clients_bar()
    {
        var bot = Dealt();
        var choice = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(XiToWire.Reveal, choice.Command);
        Assert.Contains((int)choice.Body["cs"]!.GetValue<long>(), Aces);
        Assert.Equal(CardBotEffort.Easy, choice.Effort);

        // Well before the machine chooses for it (12.5 s), and with some of the client's own bar (1.5 s + 10 s) still to run.
        Assert.Equal(Now + TimeSpan.FromSeconds(10), choice.Latest);
        Assert.Same(choice, bot.Want(Now.AddSeconds(1)));
        bot.Sent(choice, Now.AddSeconds(1));
        Assert.Null(bot.Want(Now.AddSeconds(2)));
    }

    [Fact]
    public void A_seat_that_only_watches_chooses_nothing()
    {
        var bot = Bot();
        bot.Read(Wire(Snapshot(myChips: BuyIn)));
        bot.Read(Wire(XiToFrames.Deal([], [Other, 8])));
        Assert.False(bot.InRound);
        Assert.Null(bot.Want(Now));
    }

    [Fact]
    public void Its_first_bet_waits_for_the_cards_to_land_and_goes_once()
    {
        var bot = Dealt();
        bot.Sent(bot.Want(Now)!, Now);
        bot.Read(Wire(XiToFrames.CardsRevealed([new XiToRevealedCard(Other, Mixed[0])], new XiToRevealedCard(Me, Aces[0]))));

        Assert.Null(bot.Want(Now));
        var move = Assert.IsType<CardBotIntent>(bot.Want(Now + XiToClock.StreetAnimation));
        Assert.Same(move, bot.Want(Now + XiToClock.StreetAnimation + TimeSpan.FromSeconds(1)));
        bot.Sent(move, Now + XiToClock.StreetAnimation);
        Assert.Null(bot.Want(Now + TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData(XiToVariants.CappedFourStreetsGameId, 20 * Stake)]
    [InlineData(XiToVariants.UncappedThreeStreetsGameId, BuyIn - Stake)]
    public void Each_versions_bots_reckon_a_raise_by_its_own_cap(int gameId, long most)
    {
        // The other seat holds 29 stakes after the ante: Sunwin's version raises 20 at the most, Hitclub's and Go88's all 29.
        var game = new XiToBotGame(gameId);
        Assert.Equal(gameId, game.GameId);
        var bot = Assert.IsType<XiToBotPlayer>(game.NewPlayer(Me, CardBotSkill.Novice, BuyIn));
        bot.Read(Wire(Snapshot(myChips: BuyIn)));
        bot.Read(Wire(XiToFrames.Deal(Aces, [Other, Me])));
        bot.Read(Wire(XiToFrames.CardsRevealed([new XiToRevealedCard(Other, Mixed[0])], new XiToRevealedCard(Me, Aces[0]))));
        Assert.Equal(new RaiseRange(Stake, most, BuyIn - Stake), bot.Memory().RaiseRange);
    }

    [Fact]
    public void It_knows_its_hole_card_by_the_card_the_table_turned_for_it()
    {
        var bot = Dealt();
        bot.Read(Wire(XiToFrames.CardsRevealed([new XiToRevealedCard(Me, Aces[1])], new XiToRevealedCard(Other, Mixed[0]))));
        bot.Read(Wire(XiToFrames.Acted(new XiToMove(Other, XiToSeatStatus.Check, Stake, BuyIn - Stake), Me, Stake)));
        var memory = bot.Memory();
        Assert.Equal(Aces[0], memory.Hole.Code);
        Assert.Equal([Aces[1]], memory.UpCards.Select(card => card.Code));
        Assert.Equal(2 * Stake, memory.Pot);
    }

    [Fact]
    public void The_round_is_near_its_end_at_the_last_street_once_every_other_seat_that_can_bet_has_acted()
    {
        var bot = Dealt();
        bot.Read(Wire(XiToFrames.CardsRevealed([new XiToRevealedCard(Other, Mixed[0])], new XiToRevealedCard(Me, Aces[0]))));
        Assert.False(bot.NearTheEnd);
        int[][] mine = [[Aces[0], XiToKit.C("8♠")], [Aces[0], XiToKit.C("8♠"), XiToKit.C("9♠")], [Aces[0], XiToKit.C("8♠"), XiToKit.C("9♠"), XiToKit.C("T♠")]];
        int[][] theirs = [[Mixed[0], XiToKit.C("8♣")], [Mixed[0], XiToKit.C("8♣"), XiToKit.C("9♣")], [Mixed[0], XiToKit.C("8♣"), XiToKit.C("9♣"), XiToKit.C("T♣")]];
        for (var street = 0; street < 3; street++)
        {
            Assert.False(bot.NearTheEnd);
            bot.Read(Wire(XiToFrames.StreetDealt(
                new XiToMove(Other, XiToSeatStatus.Check, street == 0 ? Stake : 0, BuyIn - Stake),
                [new XiToUpCards(Other, theirs[street], BuyIn - Stake), new XiToUpCards(Me, mine[street], BuyIn - Stake)],
                Me,
                [2 * Stake])));
        }

        // Its turn in the last street, the other seat still to act: not yet.
        Assert.False(bot.NearTheEnd);
        bot.Read(Wire(XiToFrames.Acted(new XiToMove(Me, XiToSeatStatus.Check, 0, BuyIn - Stake), Other, 0)));
        Assert.False(bot.NearTheEnd);
        bot.Read(Wire(XiToFrames.Acted(new XiToMove(Other, XiToSeatStatus.Raise, Stake, BuyIn - (2 * Stake)), Me, Stake)));
        Assert.True(bot.NearTheEnd);
    }

    /// <remarks>
    /// On both wires: the generation-B wire's 202 names the hole card -1 before the choice, draws an empty <c>cs</c> on every row with no
    /// card and counts the pots from 1 (docs/cong/go88/HOP-DONG-XI-TO.md §4) — the bot reads the same table from it.
    /// </remarks>
    [Theory]
    [InlineData(TableWireKind.Sunwin)]
    [InlineData(TableWireKind.GenerationB)]
    public void Back_in_a_round_it_chooses_at_once_and_reads_the_table_from_the_snapshot(TableWireKind wire)
    {
        var setup = new RoundSetup(
            CappedFourStreetsRules.Rules,
            new Deal([new SeatCards(0, Hand5("A♠ A♣ 7♠ 8♠ 9♠")), new SeatCards(1, Hand5("K♠ 9♦ 7♣ 8♣ 9♣"))]),
            new Dictionary<int, long> { [0] = BuyIn, [1] = BuyIn },
            Stake,
            200);
        ImmutableArray<DealtSeat> seats = [new(0, Me), new(1, Other)];
        var state = Round.Start(setup).State;
        var table = XiToTables.Of(Stake, TablePhase.Playing, XiToTables.Seat(Me, 0, 1_000_000, BuyIn, dealt: true), XiToTables.Seat(Other, 1, 1_000_000, BuyIn, dealt: true)) with { Wire = wire };

        var bot = Bot();
        bot.Read(Wire(new ResumeFrame(Round.ViewOf(state, 0), seats, table, TimeSpan.Zero).ToWire()));
        Assert.True(bot.InRound);
        var choice = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(Now, choice.Latest);

        state = Round.Reveal(state, 0, XiToKit.C("A♣")).State;
        state = Round.Reveal(state, 1, XiToKit.C("9♦")).State;
        state = Round.Apply(state, state.TurnSeat!.Value, Move.Raise(2 * Stake)).State;
        if (state.TurnSeat != 0)
        {
            state = Round.Apply(state, state.TurnSeat!.Value, Move.Raise(3 * Stake)).State;
        }

        var back = Bot();
        back.Read(Wire(new ResumeFrame(Round.ViewOf(state, 0), seats, table, TimeSpan.FromSeconds(10)).ToWire()));
        Assert.Equal(new Card(XiToKit.C("A♠")), back.Memory().Hole);
        Same(state, 0, back.Memory(), seat => seat == 0 ? Me : Other, raises: null);
        Assert.Equal(Round.RaiseRange(state, 0), back.Memory().RaiseRange);
    }

    /// <remarks>
    /// Under each version (<see cref="XiToVariants"/>): Hitclub's and Go88's 2007 turns the cards and deals the third in one step — an
    /// 802 with no tP, then an 803 that opens the betting with no fP — and caps no raise; its bots read that as the rules' state shows it.
    /// And 2007 on its portals' wire, whose 803 opens the betting with fP of nobody and counts the pots from 1.
    /// </remarks>
    [Theory]
    [InlineData(XiToVariants.CappedFourStreetsGameId, TableWireKind.Sunwin)]
    [InlineData(XiToVariants.UncappedThreeStreetsGameId, TableWireKind.Sunwin)]
    [InlineData(XiToVariants.UncappedThreeStreetsGameId, TableWireKind.GenerationB)]
    public void Every_seat_reads_the_round_as_the_rules_state_shows_it_on_every_turn(int gameId, TableWireKind wire)
    {
        var random = new Random(20261102);
        var variant = XiToVariants.Of(gameId);
        var aboveTwenty = 0;
        var (turns, raises, allIns, folds, streets, machines) = (0, 0, 0, 0, 0, 0);
        for (var round = 0; round < 400; round++)
        {
            var count = random.Next(Deal.MinimumPlayers, Deal.MaximumPlayers + 1);
            var numbers = Enumerable.Range(0, Deal.MaximumPlayers).OrderBy(_ => random.Next()).Take(count).Order().ToArray();
            var chips = numbers.ToDictionary(seat => seat, _ => random.Next(4) == 0 ? Stake * random.Next(1, 4) : Stake * random.Next(4, 101));
            var setup = new RoundSetup(variant.Rules, Deal.Shuffle(numbers, new Seeded(random.Next())), chips, Stake, variant.RakeBasisPoints);
            ImmutableArray<DealtSeat> seats = [.. numbers.Select(seat => new DealtSeat(seat, 100 + seat))];
            var bots = numbers.ToDictionary(seat => seat, seat => new XiToBotPlayer(100 + seat, setup.Rules, new Wild(random.Next()), new CryptoShuffleSource(), BuyIn));
            var table = XiToTables.Of(Stake, TablePhase.Waiting, [.. numbers.Select(seat => XiToTables.Seat(100 + seat, seat, 1_000_000, chips[seat]))]) with { Wire = wire };
            foreach (var bot in bots.Values)
            {
                bot.Read(Wire(XiToFrames.Snapshot(table, 10 * Stake, 100 * Stake, round: null)));
            }

            var state = Round.Start(setup).State;
            var counted = numbers.ToDictionary(seat => seat, _ => 0);
            var request = new DealRequest(seats, Stake, Memory: null) { Chips = [.. numbers.Select(seat => chips[seat])] };
            var step = Assert.IsType<RoundStep.Moved>(XiToRound.Dealt(request, setup, wire).Begin());
            Tell(step, bots);

            // The cards: each seat chooses, one round in six the clock chooses for the last.
            foreach (var seat in numbers)
            {
                if (seat == numbers[^1] && random.Next(6) == 0)
                {
                    state = Round.RevealTimeout(state).State;
                    step = Assert.IsType<RoundStep.Moved>(step.Next.Elapsed(Token(step)));
                    machines++;
                }
                else
                {
                    var choice = Assert.IsType<CardBotIntent>(bots[seat].Want(Now));
                    bots[seat].Sent(choice, Now);
                    state = Round.Reveal(state, seat, choice.Body["cs"]!.GetValue<long>()).State;
                    var after = Assert.IsType<RoundStep.Moved>(step.Next.Handle(seat, choice.Command, Decoded(choice)));
                    step = after.Clock is ClockRequest.Keep ? after with { Clock = step.Clock } : after;
                }

                Tell(step, bots);
            }

            while (step.Finished is null)
            {
                var seat = state.TurnSeat!.Value;
                Same(state, seat, bots[seat].Memory(), other => 100 + other, counted);
                Assert.Equal(Round.RaiseRange(state, seat), bots[seat].Memory().RaiseRange);
                aboveTwenty += bots[seat].Memory().RaiseRange is { Most: > 20 * Stake } ? 1 : 0;
                turns++;

                var street = state.Street;
                var bet = state.MaxBet;
                if (random.Next(12) == 0)
                {
                    state = Round.Apply(state, seat, Round.TimeoutMove(state), byMachine: true).State;
                    step = Assert.IsType<RoundStep.Moved>(step.Next.Elapsed(Token(step)));
                    machines++;
                }
                else
                {
                    // A first look, for cards that have just landed; then what it wants once they are down.
                    bots[seat].Want(Now);
                    var intent = Assert.IsType<CardBotIntent>(bots[seat].Want(Now + XiToClock.StreetAnimation));
                    bots[seat].Sent(intent, Now);
                    var move = MoveOf(intent);
                    var moved = Round.Apply(state, seat, move);
                    Assert.True(moved.Accepted, $"{intent.Key}: {moved.Refusal}");
                    state = moved.State;
                    step = Assert.IsType<RoundStep.Moved>(step.Next.Handle(seat, intent.Command, Decoded(intent)));
                    raises += move.Kind == MoveKind.Raise ? 1 : 0;
                    folds += move.Kind == MoveKind.Fold ? 1 : 0;
                }

                if (!state.IsFinished && state.Street == street && state.MaxBet > bet)
                {
                    counted[seat]++;
                }

                streets += !state.IsFinished && state.Street > street ? 1 : 0;
                allIns += !state.IsFinished && state.SeatOf(seat).IsAllIn ? 1 : 0;
                Tell(step, bots);
            }

            Assert.True(state.IsFinished);
        }

        // Three betting streets bet less than four.
        var (leastTurns, leastStreets) = variant.Rules.FirstBettingStreet == 1 ? (3_000, 300) : (2_000, 200);
        Assert.True(turns > leastTurns && raises > 300 && allIns > 100 && folds > 100 && streets > leastStreets && machines > 100, $"{turns} turns, {raises} raises, {allIns} all in, {folds} folds, {streets} streets, {machines} by the machine");

        // A seat may raise above twenty stakes short of everything anybody could answer only under a version without a cap — and
        // there the bots were offered it.
        Assert.True(variant.Rules.MostRaiseStakes is null == aboveTwenty > 0, $"{aboveTwenty} turns offered a raise above twenty stakes under game {gameId}");
    }

    private static ImmutableArray<Card> Hand5(string cards) => [.. XiToKit.H(cards).Select(code => new Card(code))];

    private static XiToBotPlayer Bot() => new(Me, CappedFourStreetsRules.Rules, new BaselineBrain(), new CryptoShuffleSource(), BuyIn);

    private static XiToBotPlayer Dealt()
    {
        var bot = Bot();
        bot.Read(Wire(Snapshot(myChips: BuyIn)));
        bot.Read(Wire(XiToFrames.Deal(Aces, [Other, Me])));
        Assert.True(bot.InRound);
        return bot;
    }

    private static JsonArray Snapshot(long myChips) => XiToFrames.Snapshot(
        XiToTables.Of(Stake, TablePhase.Waiting, XiToTables.Seat(Other, 0, 1_000_000, BuyIn), XiToTables.Seat(Me, 1, 1_000_000, myChips)),
        10 * Stake,
        100 * Stake,
        round: null);

    // What each seat is told of a step, as the table sends it — its own frames and the table's — as JSON, read back.
    private static void Tell(RoundStep.Moved step, Dictionary<int, XiToBotPlayer> bots)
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

    // The memory, against what the rules' state shows the seat to act. Null raises: a resume, which knows nobody's.
    private static void Same(XiToRoundState state, int seat, SeatMemory memory, Func<int, long> playerOf, Dictionary<int, int>? raises)
    {
        var view = Round.ViewOf(state, seat);
        Assert.Equal(view.Hole, memory.Hole);
        Assert.Equal(view.UpCards, memory.UpCards);
        Assert.Equal(view.Remaining, memory.Remaining);
        Assert.Equal(view.StreetBet, memory.StreetBet);
        Assert.Equal(view.Stake, memory.Stake);
        Assert.Equal(view.MaxBet, memory.MaxBet);
        Assert.Equal(state.Seats.Sum(other => other.Committed), memory.Pot);
        Assert.Equal(raises?[seat] ?? 0, memory.Raises);
        Assert.Equal(view.Others.Length, memory.Opponents.Length);
        foreach (var other in view.Others)
        {
            var seen = Assert.Single(memory.Opponents, opponent => opponent.PlayerId == playerOf(other.Seat));
            Assert.Equal(other.Remaining, seen.Remaining);
            Assert.Equal(other.StreetBet, seen.StreetBet);
            Assert.Equal(other.Folded, seen.Folded);
            Assert.Equal(other.UpCards, seen.UpCards);
            Assert.Equal(raises?[other.Seat] ?? 0, seen.Raises);
        }
    }

    private static ClockToken Token(RoundStep.Moved step) => Assert.IsType<ClockRequest.For>(step.Clock).Token;

    private static Move MoveOf(CardBotIntent intent) => intent.Command switch
    {
        XiToWire.Raise => Move.Raise(intent.Body["b"]!.GetValue<long>()),
        XiToWire.Call => Move.Call,
        XiToWire.Fold => Move.Fold,
        _ => Move.Check,
    };

    // As the table takes a client's body: through the wire codec.
    private static JsonObject Decoded(CardBotIntent intent) => (JsonObject)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(intent.Body))!;

    // As the seat receives a frame: the JSON the table encoded, read back.
    private static JsonArray Wire(JsonArray frame) => (JsonArray)JsonNode.Parse(frame.ToJsonString())!;

    /// <summary>A brain that plays anything the rules take, all in and folds among them: what a reader must keep up with.</summary>
    private sealed class Wild(int seed) : ISeatBrain
    {
        private readonly Random _random = new(seed);

        public Card Reveal(Card first, Card second, IShuffleSource random) => _random.Next(2) == 0 ? first : second;

        public Move Decide(SeatMemory memory, IShuffleSource random)
        {
            var range = memory.RaiseRange;
            return _random.Next(10) switch
            {
                0 when range is { } r => Move.Raise(r.AllIn),
                1 or 2 when range is { } r => Move.Raise(r.Least),
                3 when range is { } r => Move.Raise(r.Most),
                4 when memory.ToCall > 0 => Move.Fold,
                _ => memory.ToCall > 0 ? Move.Call : Move.Check,
            };
        }
    }

    private sealed class Seeded(int seed) : IShuffleSource
    {
        private readonly Random _random = new(seed);

        public int NextBelow(int exclusiveUpperBound) => _random.Next(exclusiveUpperBound);
    }
}
