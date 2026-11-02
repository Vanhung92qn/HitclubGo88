using System.Collections.Immutable;
using static Games.Poker.Tests.TestCards;

namespace Games.Poker.Tests;

/// <summary>
/// The super-expert of Poker (docs/THIET-KE-BOT-GAME-BAI.md §4.9, §5.6): what it does when every hole is known and only the board still to
/// come is not, and what that comes to through the real rules and the real settlement against the strongest brain that cannot see.
/// </summary>
public sealed class SuperExpertBrainTests(ITestOutputHelper output)
{
    private const long Stake = 100;
    private const long BigBlind = 2 * Stake;

    private static readonly ImmutableArray<Card> River = ImmutableArray.Create(Cs("2♣ 7♦ 9♥ J♠ 4♣"));
    private static readonly IShuffleSource AlwaysLow = new Scripted(_ => 0);
    private static readonly IShuffleSource AlwaysHigh = new Scripted(bound => bound - 1);

    private static SeatMemory Memory(string hole, ImmutableArray<Card> board, long toCall = 0, bool acted = true, long gathered = 2_000) => new(
        Hole(hole),
        board,
        Remaining: 100 * BigBlind,
        StreetBet: 0,
        Stake,
        MaxBet: toCall,
        Gathered: gathered,
        [new Opponent(7, 100 * BigBlind, toCall, Folded: false, LaterRaises: toCall > 0 ? 1 : 0, ActedThisStreet: acted)],
        StreetRaises: 0);

    private static Dictionary<long, SeenHole> Sees(string hole, bool person = true) => new() { [7] = new SeenHole(Hole(hole), person) };

    [Fact]
    public void Ahead_of_a_weak_hand_it_bets_a_little_of_the_pot_and_ahead_of_a_strong_one_much_more()
    {
        var brain = new SuperExpertBrain();
        var small = brain.Decide(Memory("J♦ J♣", River), Sees("3♠ 6♦"), RoundIntent.Win, AlwaysHigh);
        var big = brain.Decide(Memory("J♦ J♣", River), Sees("9♦ 9♣"), RoundIntent.Win, AlwaysHigh);
        Assert.Equal((MoveKind.Raise, MoveKind.Raise), (small.Kind, big.Kind));
        Assert.True(big.Extra > small.Extra, $"{big.Extra} against {small.Extra}");
        Assert.True(small.Extra <= 2_000 / 2, $"{small.Extra} into a pot of 2,000 against a hand that pays little");
    }

    [Fact]
    public void With_a_person_yet_to_act_the_best_hand_sometimes_checks_first_but_never_on_the_river()
    {
        var flop = ImmutableArray.Create(Cs("J♠ 7♦ 2♣"));
        var brain = new SuperExpertBrain();
        Assert.Equal(Move.Check, brain.Decide(Memory("J♦ J♣", flop, acted: false), Sees("A♠ 3♦"), RoundIntent.Win, AlwaysLow));
        Assert.Equal(MoveKind.Raise, brain.Decide(Memory("J♦ J♣", flop, acted: false), Sees("A♠ 3♦"), RoundIntent.Win, AlwaysHigh).Kind);
        Assert.Equal(MoveKind.Raise, brain.Decide(Memory("J♦ J♣", River, acted: false), Sees("A♠ 3♦"), RoundIntent.Win, AlwaysLow).Kind);
    }

    [Fact]
    public void Behind_it_follows_only_what_the_pot_pays_for_a_draw_yes_a_dead_hand_no_and_a_hand_too_good_to_fold_now_and_then()
    {
        var brain = new SuperExpertBrain();
        Assert.Equal(Move.Fold, brain.Decide(Memory("3♦ 5♦", River, toCall: 1_000), Sees("J♦ J♣"), RoundIntent.Win, AlwaysHigh));

        // A flush draw and two overcards, against a pair on the flop: well over the third the pot asks for.
        var flop = ImmutableArray.Create(Cs("K♠ 7♠ 2♦"));
        Assert.Equal(Move.Call, brain.Decide(Memory("A♠ Q♠", flop, toCall: 1_000), Sees("K♦ 3♣"), RoundIntent.Win, new SeededShuffleSource(1)));

        // Two pair, beaten by a set: too good to fold half of the time, for a small bet.
        var board = ImmutableArray.Create(Cs("K♠ 7♠ 2♦ 3♥ 9♦"));
        Assert.Equal(Move.Call, brain.Decide(Memory("K♦ 7♣", board, toCall: 500), Sees("2♠ 2♣"), RoundIntent.Win, AlwaysLow));
        Assert.Equal(Move.Fold, brain.Decide(Memory("K♦ 7♣", board, toCall: 500), Sees("2♠ 2♣"), RoundIntent.Win, AlwaysHigh));
    }

    [Fact]
    public void A_person_holding_little_is_bet_out_of_a_pot_now_and_then_and_a_monster_never()
    {
        var brain = new SuperExpertBrain();
        Assert.Equal(MoveKind.Raise, brain.Decide(Memory("3♦ 5♦", River), Sees("6♠ 8♠"), RoundIntent.Win, AlwaysLow).Kind);
        Assert.Equal(Move.Check, brain.Decide(Memory("3♦ 5♦", River), Sees("6♠ 8♠"), RoundIntent.Win, AlwaysHigh));
        Assert.Equal(Move.Check, brain.Decide(Memory("3♦ 5♦", River), Sees("J♦ J♣"), RoundIntent.Win, AlwaysLow));
    }

    [Fact]
    public void Told_to_give_it_never_raises_follows_a_small_bet_and_on_the_river_a_better_hand_folds()
    {
        var brain = new SuperExpertBrain();
        Assert.Equal(Move.Fold, brain.Decide(Memory("J♦ J♣", River), Sees("A♠ 3♦"), RoundIntent.Give, AlwaysHigh));
        Assert.Equal(Move.Check, brain.Decide(Memory("3♦ 5♦", River), Sees("J♦ J♣"), RoundIntent.Give, AlwaysHigh));
        Assert.Equal(Move.Call, brain.Decide(Memory("3♦ 5♦", River, toCall: BigBlind), Sees("J♦ J♣"), RoundIntent.Give, AlwaysHigh));
        Assert.Equal(Move.Fold, brain.Decide(Memory("3♦ 5♦", River, toCall: 50 * BigBlind), Sees("J♦ J♣"), RoundIntent.Give, AlwaysHigh));

        // Before the river a hand that is ahead has no reason yet to go: the board may still give the round away.
        var flop = ImmutableArray.Create(Cs("J♠ 7♦ 2♣"));
        Assert.Equal(Move.Check, brain.Decide(Memory("J♦ J♣", flop), Sees("A♠ 3♦"), RoundIntent.Give, AlwaysHigh));
    }

    [Fact]
    public void A_bot_keeps_out_of_the_way_of_the_bot_with_the_better_hand()
    {
        var memory = Memory("9♦ 8♣", River) with
        {
            Opponents = [new Opponent(7, 20_000, 0, false, ActedThisStreet: true), new Opponent(8, 20_000, 0, false, ActedThisStreet: true)],
        };
        Dictionary<long, SeenHole> holes = new() { [7] = new SeenHole(Hole("A♠ 3♦"), true), [8] = new SeenHole(Hole("J♦ J♣"), false) };
        Assert.Equal(Move.Check, new SuperExpertBrain().Decide(memory, holes, RoundIntent.Win, AlwaysHigh));
    }

    /// <summary>
    /// Three bots beside a person, before the flop: two of them are over a fair part of the pot among the bots. Only one bets, each bot
    /// reaching the same one on any draw of chance — two that raised each other would only feed the rake.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Of_several_bots_ahead_of_a_person_exactly_one_bets(int seed)
    {
        (string Hole, long Id)[] bots = [("Q♠ Q♦", 1), ("A♣ K♣", 2), ("7♠ 2♦", 3)];
        const long Person = 7;
        var raises = bots.Count(bot =>
        {
            ImmutableArray<Opponent> others =
            [
                new Opponent(Person, 20_000, BigBlind, false, ActedThisStreet: true),
                .. bots.Where(other => other.Id != bot.Id).Select(other => new Opponent(other.Id, 20_000, BigBlind, false, ActedThisStreet: true)),
            ];
            var memory = new SeatMemory(Hole(bot.Hole), [], 20_000, BigBlind, Stake, BigBlind, 0, others, StreetRaises: 0);
            var holes = bots.Where(other => other.Id != bot.Id).ToDictionary(other => other.Id, other => new SeenHole(Hole(other.Hole), false));
            holes[Person] = new SeenHole(Hole("9♦ 4♥"), true);
            return new SuperExpertBrain().Decide(memory, holes, RoundIntent.Win, new Sampled(seed)).Kind == MoveKind.Raise;
        });
        Assert.Equal(1, raises);
    }

    [Fact]
    public void Among_bots_alone_a_round_goes_on_cheaply_to_the_river()
    {
        var brain = new SuperExpertBrain();
        Assert.Equal(Move.Check, brain.Decide(Memory("3♦ 5♦", River), Sees("J♦ J♣", person: false), RoundIntent.Win, AlwaysHigh));
        Assert.Equal(Move.Call, brain.Decide(Memory("3♦ 5♦", River, toCall: BigBlind), Sees("J♦ J♣", person: false), RoundIntent.Win, AlwaysHigh));
        Assert.Equal(Move.Raise(Stake), brain.Decide(Memory("J♦ J♣", River), Sees("3♦ 5♦", person: false), RoundIntent.Win, AlwaysLow));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void Seeing_it_takes_money_from_the_expert_and_told_to_give_the_expert_takes_it_back(int seats)
    {
        var win = Measure(seats, RoundIntent.Win, seed: 20261106);
        var give = Measure(seats, RoundIntent.Give, seed: 20261106);
        output.WriteLine($"{seats} seats, to win: {win.Mean:N0} ± {win.Error:N0} a round; won {win.Rounds}");
        output.WriteLine($"{seats} seats, to give: {give.Mean:N0} ± {give.Error:N0} a round; won {give.Rounds}");
        Assert.True(win.Mean > 2 * win.Error, $"{win.Mean:N0} ± {win.Error:N0}: seeing does not pay.");
        Assert.True(give.Mean < win.Mean - (2 * (win.Error + give.Error)), $"Giving takes {give.Mean:N0}, playing to win {win.Mean:N0}.");
        Assert.True(give.Mean < 0, $"A round given away takes {give.Mean:N0} from the people.");
    }

    // One super-expert, the others experts that do not see (people to it), on the same deals with every seat rotated.
    private static (double Mean, double Error, int Rounds) Measure(int seats, RoundIntent intent, int seed)
    {
        var seeing = new SeatsThatSee(intent);
        List<(string, ISeatBrain)> contestants = [("sees", seeing)];
        for (var i = 1; i < seats; i++)
        {
            contestants.Add(($"expert{i}", new ExpertBrain()));
        }

        var nets = new List<long>();
        var standings = BrainArena.Run(contestants, 300 * seats, seed, duplicate: true, netsOf: round => nets.Add(round[0]), seeing: seeing.Watch);
        var mean = nets.Average();
        var error = Math.Sqrt(nets.Sum(net => (net - mean) * (net - mean)) / (nets.Count - 1) / nets.Count);
        return (mean, error, standings[0].Wins);
    }

    // Stands in a seat of the arena: the arena tells it the round before each decision; every other seat is a person.
    private sealed class SeatsThatSee(RoundIntent intent) : ISeatBrain
    {
        private readonly SuperExpertBrain _brain = new();
        private PokerRoundState? _state;

        public void Watch(PokerRoundState state) => _state = state;

        public Move Decide(SeatMemory memory, IShuffleSource random)
        {
            var holes = _state!.Seats.ToDictionary(seat => (long)seat.Seat, seat => new SeenHole(seat.Hole, IsPerson: true));
            return _brain.Decide(memory, holes, intent, random);
        }
    }

    // Chance for the boards, and never the check first a strong hand sometimes makes: this asks who bets, not when.
    private sealed class Sampled(int seed) : IShuffleSource
    {
        private readonly Random _random = new(seed);

        public int NextBelow(int exclusiveUpperBound) => exclusiveUpperBound == 100 ? 99 : _random.Next(exclusiveUpperBound);
    }

    private sealed class Scripted(Func<int, int> answer) : IShuffleSource
    {
        public int NextBelow(int exclusiveUpperBound) => answer(exclusiveUpperBound);
    }
}
