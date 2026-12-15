using System.Collections.Immutable;
using Games.XiTo.CappedFourStreets;
using static Games.XiTo.Tests.TestCards;

namespace Games.XiTo.Tests;

/// <summary>
/// The bots' brains at Xì Tố (docs/THIET-KE-BOT-GAME-BAI.md §5.7): the odds and the hand table against the rules' own judgement,
/// a seat's memory against the rules' own reckoning on every turn of random rounds, and what each brain comes to through the
/// real rules and the real settlement.
/// </summary>
public sealed class BotBrainTests(ITestOutputHelper output)
{
    private const long Stake = 1_000;

    private static readonly IShuffleSource AlwaysLow = new ScriptedShuffleSource(_ => 0);
    private static readonly IShuffleSource AlwaysHigh = new ScriptedShuffleSource(bound => bound - 1);

    private static ImmutableArray<Card> Cards(params string[] cards) => [.. cards.Select(C)];

    [Fact]
    public void The_table_of_keys_says_what_the_rules_say_of_every_hand()
    {
        var deck = Card.Deck;
        var hands = 0;
        Span<int> places = stackalloc int[Hand.Size];
        for (var a = 0; a < deck.Length; a++)
        {
            for (var b = a + 1; b < deck.Length; b++)
            {
                for (var c = b + 1; c < deck.Length; c++)
                {
                    for (var d = c + 1; d < deck.Length; d++)
                    {
                        for (var e = d + 1; e < deck.Length; e++)
                        {
                            (places[0], places[1], places[2], places[3], places[4]) = (HandKeys.Place(deck[e]), HandKeys.Place(deck[a]), HandKeys.Place(deck[d]), HandKeys.Place(deck[b]), HandKeys.Place(deck[c]));
                            Assert.Equal(new Hand([deck[a], deck[b], deck[c], deck[d], deck[e]]).Key, HandKeys.KeyOf(places));
                            hands++;
                        }
                    }
                }
            }
        }

        // Every hand, its places out of order: a check that looked at nothing proves nothing.
        Assert.Equal(201_376, hands);
    }

    [Fact]
    public void Every_card_has_its_own_place_in_the_deck()
    {
        Assert.Equal(Enumerable.Range(0, Card.DeckSize), Card.Deck.Select(HandKeys.Place).Order());
        Assert.Equal(0, HandKeys.Place(C("A♠")));
        Assert.Equal(4, HandKeys.Place(C("7♠")));
        Assert.Equal(31, HandKeys.Place(C("K♥")));
    }

    [Fact]
    public void With_every_card_known_the_chances_are_the_showdowns_answer()
    {
        var pair = Cards("A♠", "A♣", "7♦", "8♦", "9♠");
        var nothing = Cards("K♠", "Q♣", "J♦", "9♦", "7♠");
        Assert.Equal([1.0, 0.0], XiToOdds.Chances([pair, nothing], [], 300, new SeededShuffleSource(1)));
        Assert.Equal([0.0, 1.0], XiToOdds.Chances([nothing, pair], [], 300, new SeededShuffleSource(1)));
    }

    [Fact]
    public void The_chances_of_the_seats_sum_to_one_and_known_cards_are_never_dealt()
    {
        var seats = new[] { Cards("A♠", "A♣"), Cards("7♦", "8♠"), Cards("K♠") };
        var chances = XiToOdds.Chances(seats, Cards("A♦", "A♥"), 2_000, new SeededShuffleSource(2));
        Assert.Equal(1.0, chances.Sum(), precision: 9);
        Assert.True(chances[0] > chances[1], $"{chances[0]} against {chances[1]}");

        // Three of the four aces out, and every other card of the deck dealt or folded but those the hands lack: it never throws on a card twice.
        var folded = Card.Deck.Except(Cards("A♠", "A♣", "7♦", "8♠", "9♠", "10♠", "J♠", "Q♠", "K♠", "A♦")).ToArray();
        Assert.Equal(1.0, XiToOdds.Chances([Cards("A♠", "A♣"), Cards("7♦", "8♠")], folded, 500, new SeededShuffleSource(3)).Sum(), precision: 9);
    }

    [Fact]
    public void The_cards_of_a_folded_seat_change_the_chances()
    {
        // Two seats wait on the last spade; the folded seat holds three of them.
        var flushing = Cards("A♠", "K♠", "Q♠", "J♠");
        var open = XiToOdds.Chances([flushing, Cards("7♦", "7♣", "7♥", "8♣")], [], 20_000, new SeededShuffleSource(4))[0];
        var spent = XiToOdds.Chances([flushing, Cards("7♦", "7♣", "7♥", "8♣")], Cards("10♠", "9♠", "8♠"), 20_000, new SeededShuffleSource(4))[0];
        Assert.True(open > spent + 0.05, $"{open} against {spent}");
    }

    [Fact]
    public void A_seats_memory_reckons_as_the_rules_on_every_turn_of_random_rounds()
    {
        var random = new Random(20261102);
        var turns = 0;
        var capped = 0;
        for (var i = 0; i < 3_000; i++)
        {
            var setup = RandomRounds.Setup(random, random.Next(Deal.MinimumPlayers, Deal.MaximumPlayers + 1));
            var state = Round.Start(setup).State;
            foreach (var seat in state.Seats)
            {
                state = Round.Reveal(state, seat.Seat, seat.Cards[random.Next(2)].Code).State;
            }

            while (!state.IsFinished)
            {
                var seat = state.TurnSeat!.Value;
                var memory = MemoryOf(state, seat, raises: new int[128]);
                var range = Round.RaiseRange(state, seat);
                Assert.Equal(range, memory.RaiseRange);
                Assert.Equal(state.SeatOf(seat).Committed + state.Seats.Where(other => other.Seat != seat).Sum(other => other.Committed), memory.Pot);
                Assert.Equal(state.Street, memory.Street);
                turns++;
                capped += range is { } r && r.Most < r.AllIn ? 1 : 0;
                var (move, byMachine) = RandomRounds.Choose(state, seat, range, random);
                var next = Round.Apply(state, seat, move, byMachine);
                state = next.Accepted ? next.State : Round.Apply(state, seat, Round.TimeoutMove(state), byMachine: true).State;
            }
        }

        // The cap must have been in play, or this proves nothing of it.
        Assert.True(turns > 10_000 && capped > 500, $"{turns} turns, {capped} under the cap.");
    }

    [Fact]
    public void The_baseline_keeps_the_higher_card_hidden_and_the_super_expert_most_of_the_time()
    {
        var (low, high) = (C("7♣"), C("A♠"));
        Assert.Equal(low, new BaselineBrain().Reveal(high, low, AlwaysLow));
        Assert.Equal(low, new BaselineBrain().Reveal(low, high, AlwaysHigh));
        Assert.Equal(low, SuperExpertBrain.Reveal(high, low, AlwaysHigh));
        Assert.Equal(high, SuperExpertBrain.Reveal(high, low, AlwaysLow));

        var random = new SeededShuffleSource(5);
        var shown = Enumerable.Range(0, 2_000).Count(_ => SuperExpertBrain.Reveal(low, high, random) == high);
        Assert.InRange(shown, 300, 500);
    }

    [Fact]
    public void Facing_a_bet_the_baseline_answers_what_the_pot_covers_and_raises_what_it_is_sure_of()
    {
        var brain = new BaselineBrain();
        var random = new SeededShuffleSource(6);

        // Four aces against a seat showing nothing: raised. Nothing against four cards of a monster, a big bet to answer: folded.
        var sure = Memory(Cards("A♠", "A♣", "A♦", "A♥"), [Other(Cards("7♠", "9♦", "J♣"))]);
        Assert.Equal(MoveKind.Raise, brain.Decide(sure, random).Kind);
        var lost = Memory(Cards("7♠", "8♦", "10♣", "Q♥"), [Other(Cards("A♠", "A♣", "A♦"), streetBet: 20 * Stake)], maxBet: 20 * Stake, pot: 22 * Stake);
        Assert.Equal(MoveKind.Fold, brain.Decide(lost, random).Kind);
    }

    [Fact]
    public void A_raise_of_the_baseline_stays_within_twenty_stakes_and_what_can_be_answered()
    {
        var sure = Memory(Cards("A♠", "A♣", "A♦", "A♥"), [Other(Cards("7♠", "9♦", "J♣"), remaining: 1_500)]);
        Assert.Equal(Move.Raise(1_500), new BaselineBrain().Decide(sure, new SeededShuffleSource(7)));
    }

    [Fact]
    public void Ahead_of_a_weak_hand_the_super_expert_bets_little_and_ahead_of_a_monster_everything()
    {
        var brain = new SuperExpertBrain();
        var mine = Cards("A♠", "A♣", "A♦", "A♥", "K♠");

        var weak = brain.Decide(Memory(mine, [Other(Cards("K♦", "Q♦", "J♣", "9♣"))]), Sees(Cards("7♠", "K♦", "Q♦", "J♣", "9♣")), RoundIntent.Win, AlwaysLow);
        Assert.Equal(MoveKind.Raise, weak.Kind);
        Assert.InRange(weak.Extra, Stake, 2 * Stake);

        var monster = brain.Decide(Memory(mine, [Other(Cards("K♦", "K♣", "9♦", "9♣"))]), Sees(Cards("K♥", "K♦", "K♣", "9♦", "9♣")), RoundIntent.Win, AlwaysLow);
        Assert.Equal(Move.Raise(50 * Stake), monster);
    }

    [Fact]
    public void Ahead_of_the_table_it_does_not_raise_at_every_chance_and_checks_some_of_its_winners()
    {
        // A sure winner draws 0–99 and raises below its chance: a hand that is not sure sometimes only checks.
        var brain = new SuperExpertBrain();
        var random = new SeededShuffleSource(8);
        var moves = Enumerable.Range(0, 400)
            .Select(_ => brain.Decide(Memory(Cards("A♠", "K♦"), [Other(Cards("Q♣"))]), Sees(Cards("9♣", "Q♣")), RoundIntent.Win, random).Kind)
            .ToArray();
        Assert.Contains(MoveKind.Raise, moves);
        Assert.Contains(MoveKind.Check, moves);
    }

    [Fact]
    public void Behind_a_person_it_folds_most_big_bets_and_not_every_small_one()
    {
        var brain = new SuperExpertBrain();
        var beaten = Cards("7♠", "8♦", "10♣", "Q♥", "K♣");
        var seen = Sees(Cards("A♠", "A♣", "A♦", "J♠", "J♦"));
        var showing = Other(Cards("A♣", "A♦", "J♠", "J♦"), streetBet: 5 * Stake);
        Assert.Equal(MoveKind.Fold, brain.Decide(Memory(beaten, [showing], maxBet: 5 * Stake, pot: 7 * Stake), seen, RoundIntent.Win, AlwaysLow).Kind);

        // A small bet before the last street: called now and then.
        var early = Cards("7♠", "8♦", "10♣");
        var small = Other(Cards("A♣", "A♦"), streetBet: Stake);
        var random = new SeededShuffleSource(9);
        var moves = Enumerable.Range(0, 400)
            .Select(_ => brain.Decide(Memory(early, [small], maxBet: Stake, pot: 3 * Stake), Sees(Cards("A♠", "A♣", "A♦")), RoundIntent.Win, random).Kind)
            .ToArray();
        Assert.Contains(MoveKind.Fold, moves);
        Assert.Contains(MoveKind.Call, moves);
    }

    [Fact]
    public void A_person_holding_a_pair_at_the_most_is_bet_out_now_and_then_and_three_of_a_face_never()
    {
        var behind = Cards("7♠", "8♦", "9♣");
        var brain = new SuperExpertBrain(bluffPercent: 50);
        var showing = Memory(behind, [Other(Cards("A♣", "K♦"))]);
        Assert.Equal(MoveKind.Raise, brain.Decide(showing, Sees(Cards("A♠", "A♣", "K♦")), RoundIntent.Win, AlwaysLow).Kind);
        Assert.Equal(Move.Check, brain.Decide(showing, Sees(Cards("A♠", "A♣", "K♦")), RoundIntent.Win, AlwaysHigh));

        // Three aces are more than a pair: not bet out, whatever the draw.
        Assert.Equal(Move.Check, brain.Decide(showing, Sees(Cards("A♠", "A♣", "A♦")), RoundIntent.Win, AlwaysLow));
    }

    [Fact]
    public void Another_bot_ahead_it_keeps_out_of_the_way()
    {
        var brain = new SuperExpertBrain();
        var seen = new Dictionary<long, SeenHand>
        {
            [7] = new(Cards("7♠", "8♠", "10♦", "J♣", "Q♣"), IsPerson: true),
            [8] = new(Cards("A♠", "A♣", "A♦", "A♥", "K♠"), IsPerson: false),
        };
        var others = ImmutableArray.Create(Other(Cards("8♠", "10♦", "J♣", "Q♣"), id: 7), Other(Cards("A♣", "A♦", "A♥", "K♠"), id: 8));
        var mine = Cards("K♦", "K♣", "9♦", "9♣", "7♦");
        Assert.Equal(Move.Check, brain.Decide(Memory(mine, others), seen, RoundIntent.Win, AlwaysLow));
        Assert.Equal(Move.Call, brain.Decide(Memory(mine, others, maxBet: Stake, pot: 3 * Stake), seen, RoundIntent.Win, AlwaysLow));
        Assert.Equal(Move.Fold, brain.Decide(Memory(mine, others, maxBet: 9 * Stake, pot: 11 * Stake), seen, RoundIntent.Win, AlwaysLow));
    }

    [Fact]
    public void Told_to_give_the_round_a_hand_that_would_win_folds_at_the_last_street_and_none_ever_raises()
    {
        var brain = new SuperExpertBrain();
        var winner = Cards("A♠", "A♣", "A♦", "A♥", "K♠");
        var loser = Cards("7♠", "8♦", "10♣", "Q♥", "K♣");
        var seenWeak = Sees(Cards("9♠", "9♦", "J♣", "J♦", "7♣"));
        var showing = Other(Cards("9♦", "J♣", "J♦", "7♣"));
        Assert.Equal(Move.Fold, brain.Decide(Memory(winner, [showing]), seenWeak, RoundIntent.Give, AlwaysHigh));
        Assert.Equal(Move.Check, brain.Decide(Memory(loser, [showing]), seenWeak, RoundIntent.Give, AlwaysHigh));
        Assert.Equal(Move.Call, brain.Decide(Memory(loser, [showing], maxBet: Stake, pot: 3 * Stake), seenWeak, RoundIntent.Give, AlwaysHigh));
        Assert.Equal(Move.Fold, brain.Decide(Memory(loser, [showing], maxBet: 20 * Stake, pot: 22 * Stake), seenWeak, RoundIntent.Give, AlwaysHigh));

        // Before the last street a free look is taken, whatever the hand: folding there would tell.
        Assert.Equal(Move.Check, brain.Decide(Memory(Cards("A♠", "A♣"), [Other(Cards("9♦"))]), Sees(Cards("7♠", "9♦")), RoundIntent.Give, AlwaysHigh));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void The_baseline_takes_the_novices_money_and_every_move_is_a_legal_one(int seats)
    {
        var nets = Arena(seats, seat => seat == 0 ? new BaselineBrain() : new NoviceBrain(), rounds: 400, seed: 20261102 + seats);
        output.WriteLine($"{seats} seats, the baseline: {nets / 400.0 / Stake:N2} stakes a round");
        Assert.True(nets > 0, $"The baseline came to {nets}.");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void Bots_that_see_take_the_money_of_a_player_that_cannot(int seats)
    {
        var (wins, net) = Against(seats, RoundIntent.Win, rounds: 600, seed: 20261103 + seats);
        output.WriteLine($"{seats} seats, the person's seat (baseline): won {wins}/600, {net / 600.0 / Stake:N2} stakes a round");
        Assert.True(net < 0, $"The person took {net}.");
        Assert.True(wins * seats < 600 * 1.2, $"The person won {wins} of 600: more than a fair share.");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void Bots_told_to_give_the_round_let_the_person_win(int seats)
    {
        var (wins, net) = Against(seats, RoundIntent.Give, rounds: 400, seed: 20261104 + seats);
        output.WriteLine($"{seats} seats, the person's seat (baseline) given the round: won {wins}/400, {net / 400.0 / Stake:N2} stakes a round");
        Assert.True(wins * 10 >= 400 * 9, $"The person won {wins} of 400.");
        Assert.True(net > 0, $"The person came to {net}.");
    }

    [Fact]
    public void Bots_alone_play_a_staged_round_to_the_last_street()
    {
        var brain = new SuperExpertBrain();
        var random = new SeededShuffleSource(20261105);
        var reached = 0;
        for (var round = 0; round < 300; round++)
        {
            var state = Dealt(5, random);
            while (!state.IsFinished)
            {
                var seat = state.TurnSeat!.Value;
                reached = state.Street == Round.Streets ? reached + 1 : reached;
                var move = brain.Decide(MemoryOf(state, seat, new int[128]), Truth(state, seat, _ => false), RoundIntent.Win, random);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"A move the rules refuse: {move} {result.Refusal}");
                state = result.State;
            }

            Assert.True(state.Outcome!.Showdown, "A round of bots alone that ended before its showdown.");
        }

        Assert.True(reached > 0);
    }

    private static long Arena(int seats, Func<int, ISeatBrain> brainOf, int rounds, int seed)
    {
        var random = new SeededShuffleSource(seed);
        long net = 0;
        for (var round = 0; round < rounds; round++)
        {
            var first = round % seats;
            ISeatBrain Brain(int seat) => brainOf(((seat - first) % seats + seats) % seats);
            var state = Dealt(seats, random, seat => Brain(seat));
            var raises = new int[128];
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves < 300, "A round that does not end.");
                var seat = state.TurnSeat!.Value;
                var move = Brain(seat).Decide(MemoryOf(state, seat, raises), random);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"A move the rules refuse: {move} {result.Refusal}");
                raises[seat] += move.Kind == MoveKind.Raise ? 1 : 0;
                state = result.State;
            }

            net += state.Outcome!.ResultOf(first).Net;
        }

        return net;
    }

    private static (int Wins, long Net) Against(int seats, RoundIntent intent, int rounds, int seed)
    {
        var brain = new SuperExpertBrain();
        var person = new BaselineBrain();
        var random = new SeededShuffleSource(seed);
        var wins = 0;
        long net = 0;
        for (var round = 0; round < rounds; round++)
        {
            var at = round % seats;
            var state = Dealt(seats, random);
            var raises = new int[128];
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves < 300, "A round that does not end.");
                var seat = state.TurnSeat!.Value;
                var memory = MemoryOf(state, seat, raises);
                var move = seat == at ? person.Decide(memory, random) : brain.Decide(memory, Truth(state, seat, other => other == at), intent, random);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"A move the rules refuse: {move} {result.Refusal}");
                raises[seat] += move.Kind == MoveKind.Raise ? 1 : 0;
                state = result.State;
            }

            var mine = state.Outcome!.ResultOf(at);
            net += mine.Net;
            wins += mine.Net > 0 ? 1 : 0;
        }

        return (wins, net);
    }

    // A round dealt with fifty stakes a seat and its cards turned, each seat's by its brain — the super-expert's habit without one.
    private static XiToRoundState Dealt(int seats, IShuffleSource random, Func<int, ISeatBrain>? brainOf = null)
    {
        var chips = Enumerable.Range(0, seats).ToImmutableDictionary(seat => seat, _ => 50 * Stake);
        var state = Round.Start(new RoundSetup(CappedFourStreetsRules.Rules, Deal.Shuffle([.. Enumerable.Range(0, seats)], random), chips, Stake, 200)).State;
        foreach (var seat in state.Seats)
        {
            var up = brainOf is null ? SuperExpertBrain.Reveal(seat.Cards[0], seat.Cards[1], random) : brainOf(seat.Seat).Reveal(seat.Cards[0], seat.Cards[1], random);
            state = Round.Reveal(state, seat.Seat, up.Code).State;
        }

        return state;
    }

    // The memory a seat's frames make of the round, from the rules' view of it: the host's reader is held to this.
    private static SeatMemory MemoryOf(XiToRoundState state, int seat, int[] raises)
    {
        var view = Round.ViewOf(state, seat);
        return new SeatMemory(
            view.Hole!.Value,
            view.UpCards,
            view.Remaining,
            view.StreetBet,
            view.Stake,
            view.MaxBet,
            view.Pots.Sum(pot => pot.Amount) + view.StreetBet + view.Others.Sum(other => other.StreetBet),
            [.. view.Others.Select(other => new Opponent(other.Seat, other.Remaining, other.StreetBet, other.Folded, other.UpCards))],
            raises[seat],
            state.Setup.Rules);
    }

    private static Dictionary<long, SeenHand> Truth(XiToRoundState state, int seat, Func<int, bool> isPerson) =>
        state.Seats.Where(other => other.Seat != seat).ToDictionary(
            other => (long)other.Seat,
            other => new SeenHand([other.Hole!.Value, .. other.UpCards(state.Street)], isPerson(other.Seat)));

    private static Opponent Other(ImmutableArray<Card> upCards, long streetBet = 0, long remaining = 50 * Stake, long id = 7) =>
        new(id, remaining, streetBet, Folded: false, upCards);

    private static SeatMemory Memory(ImmutableArray<Card> cards, ImmutableArray<Opponent> others, long maxBet = 0, long pot = 2 * Stake, int raises = 0) =>
        new(cards[0], [.. cards.Skip(1)], 50 * Stake, 0, Stake, maxBet, pot, others, raises, CappedFourStreetsRules.Rules);

    private static Dictionary<long, SeenHand> Sees(ImmutableArray<Card> cards) => new() { [7] = new SeenHand(cards, IsPerson: true) };
}
