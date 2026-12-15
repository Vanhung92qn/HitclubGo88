using System.Collections.Immutable;
using Games.Lieng.OneBettingRound;

namespace Games.Lieng.Tests;

/// <summary>
/// The super-expert of Liêng (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F): what it does when the showdown holds no secret, and what
/// that comes to through the real rules and the real settlement against the strongest brain that cannot see.
/// </summary>
public sealed class SuperExpertBrainTests(ITestOutputHelper output)
{
    private const long Stake = 1_000;

    // A triple, the best of all hands but a few; a straight; points.
    private static readonly Hand Monster = Hand.Of(Card.Of(1, Suit.Spades), Card.Of(1, Suit.Clubs), Card.Of(1, Suit.Diamonds));
    private static readonly Hand Weak = Hand.Of(Card.Of(2, Suit.Spades), Card.Of(4, Suit.Clubs), Card.Of(5, Suit.Hearts));
    private static readonly Hand Weaker = Hand.Of(Card.Of(2, Suit.Clubs), Card.Of(3, Suit.Clubs), Card.Of(5, Suit.Diamonds));
    private static readonly IShuffleSource AlwaysLow = new ScriptedShuffleSource(_ => 0);
    private static readonly IShuffleSource AlwaysHigh = new ScriptedShuffleSource(bound => bound - 1);

    private static SeatMemory Memory(Hand hand, long toCall = 0, Hand? other = null, int raises = 0) => new(
        hand,
        Chips: 100 * Stake,
        Bet: Stake,
        Stake,
        MaxBet: Stake + toCall,
        [new Opponent(7, 100 * Stake, Stake + toCall, Folded: false, [], toCall > 0 ? 1 : 0)],
        raises);

    private static Dictionary<long, SeenHand> Sees(Hand hand, bool person = true) => new() { [7] = new SeenHand(hand, person) };

    [Fact]
    public void Against_a_weak_hand_the_winner_bets_small_and_against_a_monster_everything()
    {
        var brain = new SuperExpertBrain();
        var small = brain.Decide(Memory(Monster), Sees(Weak), RoundIntent.Win, AlwaysLow);
        Assert.Equal(MoveKind.Raise, small.Kind);
        Assert.InRange(small.Extra, Stake, 3 * Stake);

        var straight = Hand.Of(Card.Of(11, Suit.Spades), Card.Of(12, Suit.Spades), Card.Of(13, Suit.Clubs));
        var bigger = Hand.Of(Card.Of(1, Suit.Hearts), Card.Of(12, Suit.Clubs), Card.Of(13, Suit.Hearts));
        var big = brain.Decide(Memory(bigger), Sees(straight), RoundIntent.Win, AlwaysHigh);
        Assert.Equal(MoveKind.Raise, big.Kind);
        Assert.True(big.Extra > small.Extra, $"{big.Extra} against {small.Extra}");
    }

    [Fact]
    public void Facing_a_bet_with_the_worse_hand_a_bot_folds_and_with_the_better_it_never_does()
    {
        var brain = new SuperExpertBrain();
        Assert.Equal(MoveKind.Fold, brain.Decide(Memory(Weaker, toCall: Stake), Sees(Monster), RoundIntent.Win, AlwaysHigh).Kind);
        Assert.NotEqual(MoveKind.Fold, brain.Decide(Memory(Monster, toCall: 5 * Stake), Sees(Weak), RoundIntent.Win, AlwaysHigh).Kind);
    }

    [Fact]
    public void A_person_holding_little_is_bet_out_of_a_pot_now_and_then_and_a_monster_never()
    {
        var brain = new SuperExpertBrain();
        Assert.Equal(MoveKind.Raise, brain.Decide(Memory(Weaker), Sees(Weak), RoundIntent.Win, AlwaysLow).Kind);
        Assert.Equal(MoveKind.Check, brain.Decide(Memory(Weaker), Sees(Weak), RoundIntent.Win, AlwaysHigh).Kind);
        Assert.Equal(MoveKind.Check, brain.Decide(Memory(Weak), Sees(Monster), RoundIntent.Win, AlwaysLow).Kind);
    }

    [Fact]
    public void Told_to_give_the_round_a_better_hand_folds_and_a_worse_one_stays_in_cheaply()
    {
        var brain = new SuperExpertBrain();
        Assert.Equal(MoveKind.Fold, brain.Decide(Memory(Monster), Sees(Weak), RoundIntent.Give, AlwaysHigh).Kind);
        Assert.Equal(MoveKind.Check, brain.Decide(Memory(Weaker), Sees(Monster), RoundIntent.Give, AlwaysHigh).Kind);
        Assert.Equal(MoveKind.Call, brain.Decide(Memory(Weaker, toCall: Stake), Sees(Monster), RoundIntent.Give, AlwaysHigh).Kind);
        Assert.Equal(MoveKind.Fold, brain.Decide(Memory(Weaker, toCall: 20 * Stake), Sees(Monster), RoundIntent.Give, AlwaysHigh).Kind);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(9)]
    public void Bots_that_see_take_the_money_of_the_strongest_brain_that_cannot_and_every_move_is_a_legal_one(int seats)
    {
        var (wins, net, rounds) = Run(seats, new ExpertBrain(), RoundIntent.Win, rounds: 400, seed: 20261105 + seats);
        output.WriteLine($"{seats} seats, the person's seat (expert): won {wins}/{rounds}, {net / (double)rounds / Stake:N1} stakes a round");
        Assert.True(net < 0, $"The person took {net}.");

        // Who wins a pot is the cards': the bots take the money, and the deal's lever decides the rest (TableDealer).
        Assert.True(wins * seats < rounds * 1.2, $"The person won {wins} of {rounds}: more than a fair share.");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void Bots_told_to_give_the_round_let_the_person_win_for_little(int seats)
    {
        var (wins, net, rounds) = Run(seats, new ExpertBrain(), RoundIntent.Give, rounds: 400, seed: 20261106 + seats);
        output.WriteLine($"{seats} seats, the person's seat (expert) given the round: won {wins}/{rounds}, {net / (double)rounds / Stake:N1} stakes a round");
        Assert.True(wins * 10 >= rounds * 9, $"The person won {wins} of {rounds}.");
        Assert.InRange(net / (double)rounds / Stake, 0, 8 * seats);
    }

    private static (int Wins, long Net, int Rounds) Run(int seats, ExpertBrain personBrain, RoundIntent intent, int rounds, int seed)
    {
        var brain = new SuperExpertBrain();
        var random = new SeededShuffleSource(seed);
        var wins = 0;
        long net = 0;
        for (var round = 0; round < rounds; round++)
        {
            var person = round % seats;
            var chips = Enumerable.Range(0, seats).ToImmutableDictionary(seat => seat, _ => 50 * Stake);
            var state = Round.OpenBetting(Round.Start(new RoundSetup(OneBettingRoundRules.Rules, Deal.Shuffle([.. Enumerable.Range(0, seats)], random), chips, Stake, 0, round % seats)).State).State;
            var raises = new int[seats];
            var betUps = new int[seats];
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves < 200, "A round that does not end.");
                var seat = state.TurnSeat!.Value;
                var memory = BrainArena.MemoryOf(state, seat, raises[seat], betUps);
                var move = seat == person
                    ? personBrain.Decide(memory, random)
                    : brain.Decide(memory, state.Seats.Where(other => other.Seat != seat).ToDictionary(other => (long)other.Seat, other => new SeenHand(other.Hand, other.Seat == person)), intent, random);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"A move the rules refuse: {move} {result.Refusal}");
                raises[seat] += move.Kind == MoveKind.Raise ? 1 : 0;
                betUps[seat] += result.State.MaxBet > state.MaxBet ? 1 : 0;
                state = result.State;
            }

            net += state.Outcome!.Seats.Single(line => line.Seat == person).Net;
            wins += state.Outcome.Winner == person ? 1 : 0;
        }

        return (wins, net, rounds);
    }
}
