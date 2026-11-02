using System.Collections.Immutable;
using System.Diagnostics;
using static Games.Poker.Tests.TestCards;

namespace Games.Poker.Tests;

/// <summary>
/// The Poker bots' rules side (docs/THIET-KE-BOT-GAME-BAI.md §5.6): how much of the pot a hole takes (<see cref="PokerOdds"/>), the
/// raises a seat may make reckoned from what everybody sees (<see cref="SeatMemory.RaiseRange"/>, the rules' own on every state
/// tried), what the brains do in the spots they are written for — and, through the real rules and settlement, that each takes money from
/// the one below it: a measurement that cannot tell them apart measures nothing.
/// </summary>
public sealed class BotBrainTests(ITestOutputHelper output)
{
    private static readonly ImmutableArray<Card> NoBoard = [];

    [Fact]
    public void A_pair_of_aces_takes_most_of_the_pot_and_seven_two_little()
    {
        Opponent[] one = [new(1, 10_000, 200, Folded: false)];
        Assert.InRange(PokerOdds.Share(Hole("A♠ A♣"), NoBoard, one, 4_000, new SeededShuffleSource(1)), 0.82, 0.88);
        Assert.InRange(PokerOdds.Share(Hole("7♠ 2♦"), NoBoard, one, 4_000, new SeededShuffleSource(2)), 0.31, 0.38);

        // Against more seats still in the same hole takes less; a seat that folded counts for nothing.
        Opponent[] two = [new(1, 10_000, 200, false), new(2, 10_000, 200, false)];
        Opponent[] oneLeft = [new(1, 10_000, 200, false), new(2, 10_000, 200, true)];
        var againstTwo = PokerOdds.Share(Hole("9♠ 9♦"), NoBoard, two, 4_000, new SeededShuffleSource(3));
        var againstOne = PokerOdds.Share(Hole("9♠ 9♦"), NoBoard, oneLeft, 4_000, new SeededShuffleSource(3));
        Assert.True(againstTwo < againstOne, $"{againstTwo} against two, {againstOne} against one");
    }

    [Fact]
    public void A_board_that_plays_for_everybody_shares_the_pot()
    {
        // A royal flush on the board: nobody's hole matters.
        var board = ImmutableArray.Create(Cs("A♠ K♠ Q♠ J♠ 10♠"));
        Opponent[] one = [new(1, 10_000, 0, false)];
        Assert.Equal(0.5, PokerOdds.Share(Hole("2♦ 3♦"), board, one, 200, new SeededShuffleSource(4)), 6);
        Assert.Equal(0.5, PokerOdds.ShareKnown(Hole("2♦ 3♦"), [Hole("4♦ 5♦")], board, 200, new SeededShuffleSource(4)), 6);
    }

    [Fact]
    public void Known_holes_on_a_finished_board_are_a_certainty_and_on_a_flop_a_fair_count()
    {
        var river = ImmutableArray.Create(Cs("2♣ 7♦ 9♥ J♠ 4♣"));
        Assert.Equal(1.0, PokerOdds.ShareKnown(Hole("J♦ J♣"), [Hole("A♠ K♠")], river, 200, new SeededShuffleSource(5)));
        Assert.Equal(0.0, PokerOdds.ShareKnown(Hole("A♠ K♠"), [Hole("J♦ J♣")], river, 200, new SeededShuffleSource(5)));

        // A set against a flush draw on the flop: about three quarters, by the deals of the two cards left.
        var flop = ImmutableArray.Create(Cs("9♠ 5♠ 2♦"));
        Assert.InRange(PokerOdds.ShareKnown(Hole("9♦ 9♣"), [Hole("A♠ K♠")], flop, 4_000, new SeededShuffleSource(6)), 0.70, 0.85);
    }

    [Fact]
    public void A_holes_place_before_the_flop_runs_from_the_worst_to_the_aces()
    {
        Assert.True(HoleStrength.Preflop(Hole("A♠ A♦")) > 0.99);
        Assert.True(HoleStrength.Preflop(Hole("K♠ K♦")) < HoleStrength.Preflop(Hole("A♠ A♦")));
        Assert.True(HoleStrength.Preflop(Hole("A♠ K♠")) > 0.9);
        Assert.True(HoleStrength.Preflop(Hole("A♠ K♠")) > HoleStrength.Preflop(Hole("A♠ K♦")));
        Assert.True(HoleStrength.Preflop(Hole("7♠ 2♦")) < 0.1);
        Assert.True(HoleStrength.Preflop(Hole("8♠ 7♠")) > HoleStrength.Preflop(Hole("8♠ 7♦")));
    }

    [Fact]
    public void A_holes_place_on_a_board_is_the_rules_order_of_the_hands_it_makes()
    {
        var board = ImmutableArray.Create(Cs("9♠ 5♠ 2♦"));
        var known = Cs("3♥ 4♥");
        var reading = HoleStrength.ReadBoard(board, known);
        Assert.True(reading.Of(Hole("9♦ 9♣")) > 0.99);
        Assert.True(reading.Of(Hole("A♠ K♠")) < reading.Of(Hole("5♦ 5♣")), "A draw is no made hand.");
        Assert.True(reading.Of(Hole("7♦ 8♣")) < 0.3, "Eight high ranks low.");

        // On pairs of holes drawn at random: the stronger by the rules is never the weaker by the reader.
        var random = new SeededShuffleSource(7);
        var pairs = 0;
        for (var i = 0; i < 2_000; i++)
        {
            var deal = Deal.Shuffle([0, 1, 2], random);
            var flop = deal.Board.Take(3).ToImmutableArray();
            var read = HoleStrength.ReadBoard(flop);
            var (a, b) = (deal.HoleOf(0), deal.HoleOf(1));
            var byRules = HandEvaluator.Evaluate([.. flop, a.First, a.Second]).CompareTo(HandEvaluator.Evaluate([.. flop, b.First, b.Second]));
            var byReader = read.Of(a).CompareTo(read.Of(b));
            Assert.Equal(Math.Sign(byRules), Math.Sign(byReader));
            pairs++;
            if (i >= 200)
            {
                break;
            }
        }

        Assert.True(pairs > 200);
    }

    [Fact]
    public void The_raises_reckoned_from_what_everybody_sees_are_the_rules_own_on_every_state_tried()
    {
        var random = new SeededShuffleSource(20261102);
        var randomMoves = new Random(20261102);
        var checkedStates = 0;
        for (var round = 0; round < 400; round++)
        {
            var setup = RandomRounds.Setup(randomMoves, 2 + randomMoves.Next(8));
            var state = Round.Start(setup).State;
            while (!state.IsFinished)
            {
                if (state.Phase == RoundPhase.RunOut)
                {
                    state = Round.RunOut(state).State;
                    continue;
                }

                var seat = state.TurnSeat!.Value;
                var memory = BrainArena.MemoryOf(state, seat, BrainArena.NoWatch);
                Assert.Equal(Round.RaiseRange(state, seat), memory.RaiseRange);
                Assert.Equal(state.Seats.Sum(s => s.Committed), memory.Pot);
                checkedStates++;

                // The novice's move stands for all of them: nothing it may choose by the memory is refused.
                var move = new NoviceBrain().Decide(memory, random);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"{move}: {result.Refusal}");
                state = result.State;
            }
        }

        Assert.True(checkedStates > 1_500, $"{checkedStates} states checked");
    }

    [Fact]
    public void The_baseline_raises_aces_checks_for_free_and_folds_trash_to_a_big_bet()
    {
        var brain = new BaselineBrain();
        var opponent = new Opponent(1, 50_000, 200, Folded: false);
        var aces = new SeatMemory(Hole("A♠ A♣"), NoBoard, 50_000, 200, 100, 200, 0, [opponent], StreetRaises: 0);
        Assert.Equal(MoveKind.Raise, brain.Decide(aces, new SeededShuffleSource(8)).Kind);

        var trash = new SeatMemory(Hole("7♠ 2♦"), NoBoard, 50_000, 200, 100, 200, 0, [opponent], StreetRaises: 0);
        Assert.Equal(Move.Check, brain.Decide(trash, new SeededShuffleSource(9)));

        var facing = trash with { MaxBet = 20_000, Opponents = [opponent with { StreetBet = 20_000 }] };
        Assert.Equal(Move.Fold, brain.Decide(facing, new SeededShuffleSource(10)));

        // A cheap call of a hand the pot pays for.
        var cheap = trash with { MaxBet = 300, Gathered = 5_000, Opponents = [opponent with { StreetBet = 300 }] };
        Assert.Equal(Move.Call, brain.Decide(cheap, new SeededShuffleSource(11)));

        // Twice a street at the most: then even aces call.
        var raisedTwice = aces with { MaxBet = 2_000, Opponents = [opponent with { StreetBet = 2_000 }], StreetRaises = 2 };
        Assert.Equal(Move.Call, brain.Decide(raisedTwice, new SeededShuffleSource(12)));
    }

    [Fact]
    public void A_raise_stays_on_the_steps_of_the_stake_and_near_everything_it_is_everything()
    {
        var opponent = new Opponent(1, 50_000, 0, Folded: false);
        var memory = new SeatMemory(Hole("A♠ A♣"), ImmutableArray.Create(Cs("2♣ 7♦ 9♥")), 50_000, 0, 100, 0, 3_050, [opponent], StreetRaises: 0);
        Assert.Equal(1_500, BettingFrame.Sized(memory, 50, memory.RaiseRange!.Value));

        // Before the flop: two big blinds at the least.
        var preflop = memory with { Board = NoBoard, Gathered = 0, StreetBet = 200, MaxBet = 200, Opponents = [opponent with { StreetBet = 200 }] };
        Assert.Equal(400, BettingFrame.Sized(preflop, 50, preflop.RaiseRange!.Value));

        // The most a seat may raise is short: what comes near it is all of it.
        var short_ = memory with { Remaining = 2_000 };
        Assert.Equal(2_000, BettingFrame.Sized(short_, 75, short_.RaiseRange!.Value));
    }

    [Fact]
    public void A_seat_that_raised_is_read_as_holding_more_and_a_hand_takes_less_against_it()
    {
        var hole = Hole("J♠ J♦");
        var quiet = new Opponent(1, 50_000, 200, Folded: false);
        var raised = quiet with { PreflopRaises = 1 };
        var twice = quiet with { PreflopRaises = 2 };
        double Share(Opponent opponent, int seed) =>
            PokerOdds.Share(hole, NoBoard, [opponent], 6_000, new SeededShuffleSource(seed), (seat, theirs) => ExpertBrain.Weight(seat, theirs, board: null));

        var even = PokerOdds.Share(hole, NoBoard, [quiet], 6_000, new SeededShuffleSource(13));
        Assert.Equal(even, Share(quiet, 13), 2);
        Assert.True(Share(raised, 14) < even - 0.05, $"{Share(raised, 14)} against a raise, {even} at random");
        Assert.True(Share(twice, 15) < Share(raised, 14), "Two raises read no stronger than one.");

        // After the flop: a raise is read on the hand made on that board.
        var board = ImmutableArray.Create(Cs("9♠ 5♠ 2♦"));
        var reading = HoleStrength.ReadBoard(board, hole.First, hole.Second);
        var later = quiet with { LaterRaises = 1 };
        Assert.True(ExpertBrain.Weight(later, Hole("9♦ 9♣"), reading) > 100 * ExpertBrain.Weight(later, Hole("7♦ 8♣"), reading));
    }

    [Fact]
    public void Checked_to_on_a_small_pot_the_expert_now_and_then_bets_nothing_and_never_where_it_must_not()
    {
        var board = ImmutableArray.Create(Cs("K♠ K♦ 9♥ 5♠ 2♦"));
        var checkedTo = new Opponent(1, 50_000, 0, Folded: false, ActedThisStreet: true);
        var nothing = new SeatMemory(Hole("7♠ 3♣"), board, 50_000, 0, 100, 0, 1_000, [checkedTo], StreetRaises: 0);
        var random = new SeededShuffleSource(16);
        var bets = Enumerable.Range(0, 300).Count(_ => new ExpertBrain().Decide(nothing, random).Kind == MoveKind.Raise);
        Assert.InRange(bets, 30, 100);

        // With a seat yet to act, nor with four in the pot, nor before the flop; and a brain told not to, never.
        var yetToAct = nothing with { Opponents = [checkedTo with { ActedThisStreet = false }] };
        Assert.Equal(0, Enumerable.Range(0, 100).Count(_ => new ExpertBrain().Decide(yetToAct, random).Kind == MoveKind.Raise));
        var four = nothing with { Opponents = [checkedTo, checkedTo with { PlayerId = 2 }, checkedTo with { PlayerId = 3 }] };
        Assert.Equal(0, Enumerable.Range(0, 100).Count(_ => new ExpertBrain().Decide(four, random).Kind == MoveKind.Raise));
        Assert.Equal(0, Enumerable.Range(0, 100).Count(_ => new ExpertBrain(bluffPercent: 0).Decide(nothing, random).Kind == MoveKind.Raise));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(9)]
    public void The_baseline_takes_money_from_the_novice_through_the_real_rules_and_settlement(int seats)
    {
        List<(string, ISeatBrain)> contestants = [("baseline", new BaselineBrain())];
        for (var i = 1; i < seats; i++)
        {
            contestants.Add(($"novice{i}", new NoviceBrain()));
        }

        var nets = new List<long>();
        var standings = BrainArena.Run(contestants, rounds: 120 * seats, seed: 20261102, duplicate: true, netsOf: round => nets.Add(round[0]));
        Report(seats, standings, nets, "baseline");
        Assert.True(nets.Average() > 2 * StandardError(nets), "The baseline's money is not beyond chance.");
    }

    /// <summary>
    /// The expert against the baseline, on the same deals with every seat rotated (§6): its money a round must be above 0 by more than
    /// twice its standard error at every size of table.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(9)]
    public void The_expert_beats_the_baseline_beyond_chance_through_the_real_rules_and_settlement(int seats)
    {
        List<(string, ISeatBrain)> contestants = [("expert", new ExpertBrain())];
        for (var i = 1; i < seats; i++)
        {
            contestants.Add(($"baseline{i}", new BaselineBrain()));
        }

        var nets = new List<long>();
        var standings = BrainArena.Run(contestants, rounds: 300 * seats, seed: 20261103, duplicate: true, netsOf: round => nets.Add(round[0]));
        Report(seats, standings, nets, "expert");
        Assert.True(nets.Average() > 2 * StandardError(nets), "The expert's money is not beyond chance.");
    }

    /// <summary>
    /// The expert that bluffs against the expert that does not, heads up: against a seat that reads the table, a bet is sometimes a
    /// lie worth telling. Its money a round must be above 0 by more than twice its standard error.
    /// </summary>
    [Fact]
    public void The_expert_that_bluffs_beats_the_one_that_never_does()
    {
        List<(string, ISeatBrain)> contestants = [("bluffs", new ExpertBrain()), ("never", new ExpertBrain(bluffPercent: 0))];
        var nets = new List<long>();
        var standings = BrainArena.Run(contestants, rounds: 24_000, seed: 20261105, duplicate: true, netsOf: round => nets.Add(round[0]));
        Report(2, standings, nets, "bluffs");
        Assert.True(nets.Average() > 2 * StandardError(nets), "The bluffs do not pay.");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(9)]
    public void A_decision_of_the_expert_stays_within_its_budget(int seats)
    {
        var random = new CryptoShuffleSource();
        var memoryRandom = new SeededShuffleSource(17);
        var deal = Deal.Shuffle([.. Enumerable.Range(0, seats)], memoryRandom);
        var board = deal.Board.Take(3).ToImmutableArray();
        ImmutableArray<Opponent> opponents = [.. Enumerable.Range(1, seats - 1).Select(seat => new Opponent(seat, 50_000, 400, false, PreflopRaises: 1, LaterRaises: 1, ActedThisStreet: true))];
        var memory = new SeatMemory(deal.HoleOf(0), board, 50_000, 0, 100, 400, 2_000, opponents, 0);
        var brain = new ExpertBrain();
        var times = new List<double>();
        for (var i = 0; i < 40; i++)
        {
            var clock = Stopwatch.StartNew();
            brain.Decide(memory, random);
            times.Add(clock.Elapsed.TotalMilliseconds);
        }

        times.Sort();
        output.WriteLine($"{seats} seats: p50 {times[20]:N1} ms, slowest {times[^1]:N1} ms");

        // A test build is several times slower than the release one; a bot's thinking is seconds.
        Assert.True(times[38] < 1_500, $"{times[38]:N0} ms");
    }

    private void Report(int seats, ArenaStanding[] standings, List<long> nets, string name)
    {
        foreach (var standing in standings)
        {
            output.WriteLine($"{seats} seats · {standing.Name}: won {standing.Wins}/{standing.Rounds}, net {standing.Net / (double)standing.Rounds:N0} a round");
        }

        output.WriteLine($"{name}: {nets.Average():N0} ± {StandardError(nets):N0} a round");
    }

    private static double StandardError(List<long> values)
    {
        var mean = values.Average();
        return Math.Sqrt(values.Sum(value => (value - mean) * (value - mean)) / (values.Count - 1) / values.Count);
    }
}

/// <summary>
/// Brains betting whole rounds against each other through the real rules (<see cref="Round"/>) and settlement, every seat dealt in
/// with the same chips and a rake as at a real table: a seat's memory is built as the game host's reader builds it — its own hole, the
/// board, what every seat has left, bet and how — and nothing wider. Contestants rotate through the seats.
/// </summary>
internal static class BrainArena
{
    public const long Stake = 1_000;
    private const long Chips = 130 * Stake;
    private const int RakeBasisPoints = 200;
    private const int MostMovesInARound = 400;

    /// <summary>How each seat has bet so far, as every other seat saw it.</summary>
    public sealed class TableWatch(int seats)
    {
        public readonly int[] Preflop = new int[seats];
        public readonly int[] Later = new int[seats];
        public readonly bool[] Called = new bool[seats];
        public readonly bool[] Acted = new bool[seats];
        public readonly int[] StreetRaises = new int[seats];
    }

    public static readonly TableWatch NoWatch = new(128);

    /// <param name="duplicate">Each deal is played as many times as there are contestants, each time with every contestant one seat
    /// further on and the same button — the same cards for all of them (docs/THIET-KE-BOT-GAME-BAI.md §6).</param>
    /// <param name="netsOf">Told each round's net of every contestant, in their order.</param>
    /// <param name="seeing">Told the whole round before each decision: only for a brain that is meant to see it.</param>
    public static ArenaStanding[] Run(
        IReadOnlyList<(string Name, ISeatBrain Brain)> contestants, int rounds, int seed, bool duplicate = false, Action<long[]>? netsOf = null, Action<PokerRoundState>? seeing = null)
    {
        var count = contestants.Count;
        var wins = new int[count];
        var net = new long[count];
        var random = new SeededShuffleSource(seed);
        Deal? deal = null;
        for (var round = 0; round < rounds; round++)
        {
            int ContestantAt(int seat) => (((seat - round) % count) + count) % count;
            if (!duplicate || round % count == 0)
            {
                deal = Deal.Shuffle([.. Enumerable.Range(0, count)], random);
            }

            var button = duplicate ? round / count % count : round % count;
            var chips = Enumerable.Range(0, count).ToImmutableDictionary(seat => seat, _ => Chips);
            var state = Round.Start(new RoundSetup(deal!, chips, Stake, RakeBasisPoints, button)).State;
            var table = new TableWatch(count);
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves < MostMovesInARound, "A round that does not end.");
                if (state.Phase == RoundPhase.RunOut)
                {
                    state = Round.RunOut(state).State;
                    continue;
                }

                var seat = state.TurnSeat!.Value;
                var (name, brain) = contestants[ContestantAt(seat)];
                seeing?.Invoke(state);
                var move = brain.Decide(MemoryOf(state, seat, table), random);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"{name} made a move the rules refuse: {move} {result.Refusal}");
                Watch(table, state, result.State, seat, move);
                state = result.State;
            }

            var nets = new long[count];
            foreach (var seat in state.Outcome!.Seats)
            {
                nets[ContestantAt(seat.Seat)] += seat.ChipsAfter - Chips;
            }

            for (var contestant = 0; contestant < count; contestant++)
            {
                net[contestant] += nets[contestant];
            }

            netsOf?.Invoke(nets);
            wins[ContestantAt(state.Outcome.Seats.MaxBy(seat => seat.ChipsAfter).Seat)]++;
        }

        return [.. Enumerable.Range(0, count).Select(contestant => new ArenaStanding(contestants[contestant].Name, rounds, wins[contestant], net[contestant]))];
    }

    public static SeatMemory MemoryOf(PokerRoundState state, int seat, TableWatch watch)
    {
        var own = state.SeatOf(seat);
        ImmutableArray<Opponent> opponents = [.. state.Seats.Where(other => other.Seat != seat)
            .Select(other => new Opponent(other.Seat, other.Remaining, other.StreetBet, other.Folded, watch.Preflop[other.Seat], watch.Later[other.Seat], watch.Called[other.Seat], watch.Acted[other.Seat]))];
        var gathered = state.Seats.Sum(s => s.Committed - s.StreetBet);
        return new SeatMemory(own.Hole, Board(state), own.Remaining, own.StreetBet, state.Setup.Stake, state.MaxBet, gathered, opponents, watch.StreetRaises[seat]);
    }

    private static ImmutableArray<Card> Board(PokerRoundState state) => [.. state.Setup.Deal.Board.Take(Round.Revealed(state.Street))];

    // What every other seat saw of a move: did it put the bet up, did it follow one. A new street starts the street's marks over.
    private static void Watch(TableWatch watch, PokerRoundState before, PokerRoundState after, int seat, Move move)
    {
        if (after.MaxBet > before.MaxBet && after.Street == before.Street)
        {
            (before.Street == Street.Preflop ? watch.Preflop : watch.Later)[seat]++;
        }
        else if (move.Kind == MoveKind.Call && before.MaxBet > (before.Street == Street.Preflop ? before.Setup.BigBlind : 0))
        {
            watch.Called[seat] = true;
        }

        if (move.Kind == MoveKind.Raise)
        {
            watch.StreetRaises[seat]++;
        }

        watch.Acted[seat] = true;
        if (after.Street != before.Street)
        {
            Array.Clear(watch.Acted);
            Array.Clear(watch.StreetRaises);
        }
    }
}

/// <summary>One contestant's result over a run.</summary>
internal sealed record ArenaStanding(string Name, int Rounds, int Wins, long Net);
