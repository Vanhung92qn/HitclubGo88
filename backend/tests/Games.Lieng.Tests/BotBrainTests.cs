using System.Collections.Immutable;
using Games.Lieng.OneBettingRound;
using static Games.Lieng.Tests.TestCards;

namespace Games.Lieng.Tests;

/// <summary>
/// The Liêng bots' rules side (docs/THIET-KE-BOT-GAME-BAI.md §5.4): how often a hand wins against the seats still in
/// (<see cref="LiengOdds"/>), the raises a seat may make reckoned from what everybody sees (<see cref="SeatMemory.RaiseRange"/>,
/// the rules' own on every state tried), what the baseline does in the spots it is written for — and, through the real
/// rules and settlement, that it takes money from the random floor: a measurement that cannot tell them apart measures nothing.
/// </summary>
public sealed class BotBrainTests(ITestOutputHelper output)
{
    [Fact]
    public void A_triple_of_aces_nearly_always_wins_and_points_of_nothing_rarely()
    {
        var one = new[] { new Opponent(1, 10_000, 1_000, Folded: false, []) };
        Assert.True(LiengOdds.WinChance(H("A♠ A♣ A♦"), one, 2_000, new SeededShuffleSource(1)) > 0.99);
        Assert.True(LiengOdds.WinChance(H("2♠ 3♦ 5♣"), one, 2_000, new SeededShuffleSource(2)) < 0.3);

        // Against more seats still in, the same hand wins less; a seat that folded counts for nothing.
        var middling = H("9♠ 9♦ 2♣");
        var two = LiengOdds.WinChance(middling, [new(1, 10_000, 1_000, false, []), new(2, 10_000, 1_000, false, [])], 2_000, new SeededShuffleSource(3));
        var oneLeft = LiengOdds.WinChance(middling, [new(1, 10_000, 1_000, false, []), new(2, 10_000, 1_000, true, [])], 2_000, new SeededShuffleSource(3));
        Assert.True(two < oneLeft, $"{two} against two, {oneLeft} against one");
    }

    [Fact]
    public void The_raises_reckoned_from_what_everybody_sees_are_the_rules_own_on_every_state_tried()
    {
        var random = new SeededShuffleSource(20261028);
        var checkedStates = 0;
        for (var round = 0; round < 200; round++)
        {
            var seats = 2 + random.NextBelow(4);
            var deal = Deal.Shuffle([.. Enumerable.Range(0, seats)], random);
            var chips = Enumerable.Range(0, seats).ToImmutableDictionary(seat => seat, _ => 1_000L * (2 + random.NextBelow(60)));
            var state = Round.OpenBetting(Round.Start(new RoundSetup(OneBettingRoundRules.Rules, deal, chips, 1_000, 0, 0)).State).State;
            while (!state.IsFinished)
            {
                var seat = state.TurnSeat!.Value;
                Assert.Equal(Round.RaiseRange(state, seat), BrainArena.MemoryOf(state, seat, raises: 0).RaiseRange);
                checkedStates++;
                state = Round.Apply(state, seat, new NoviceBrain().Decide(BrainArena.MemoryOf(state, seat, 0), random)).State;
            }
        }

        Assert.True(checkedStates > 300, $"{checkedStates} states checked");
    }

    [Fact]
    public void The_baseline_raises_a_hand_that_wins_checks_for_free_and_folds_trash_against_a_big_bet()
    {
        var brain = new BaselineBrain();
        var opponent = new Opponent(1, 50_000, 1_000, Folded: false, []);
        var strong = new SeatMemory(H("A♠ A♣ A♦"), 50_000, 1_000, 1_000, 1_000, [opponent], Raises: 0);
        Assert.Equal(MoveKind.Raise, brain.Decide(strong, new SeededShuffleSource(4)).Kind);

        var middling = new SeatMemory(H("8♠ 4♦ 3♣"), 50_000, 1_000, 1_000, 1_000, [opponent], Raises: 0);
        Assert.Equal(Move.Check, brain.Decide(middling, new SeededShuffleSource(5)));

        var facing = new SeatMemory(H("2♠ 3♦ 5♣"), 50_000, 1_000, 1_000, 20_000, [opponent with { Bet = 20_000 }], Raises: 0);
        Assert.Equal(Move.Fold, brain.Decide(facing, new SeededShuffleSource(6)));

        // Twice in a round at the most: then a strong hand calls.
        Assert.Equal(Move.Call, brain.Decide(strong with { MaxBet = 3_000, Opponents = [opponent with { Bet = 3_000 }], Raises = 2 }, new SeededShuffleSource(7)));
    }

    [Fact]
    public void A_hands_strength_is_its_place_in_the_rules_own_order()
    {
        Assert.Equal(1.0, HandStrength.Of(H("A♠ A♣ A♦")), 3);
        Assert.True(HandStrength.Of(H("2♠ 3♦ 5♣")) < 0.15);

        // On pairs of hands drawn at random: the stronger by the rules is never the weaker by the table.
        var random = new SeededShuffleSource(11);
        var pairs = 0;
        for (var i = 0; i < 3_000; i++)
        {
            var deal = Deal.Shuffle([0, 1], random);
            var (a, b) = (deal.Hands[0].Hand, deal.Hands[1].Hand);
            var byRules = Math.Sign(Hand.Compare(a, b));
            var byTable = Math.Sign(HandStrength.Of(a).CompareTo(HandStrength.Of(b)));
            Assert.True(byRules == byTable || byTable == 0, $"{a.Kind} {a.Height} vs {b.Kind} {b.Height}");
            pairs++;
        }

        Assert.Equal(3_000, pairs);
    }

    [Fact]
    public void A_seat_that_raised_is_read_as_holding_more_and_a_hand_wins_less_against_it()
    {
        var hand = H("Q♠ Q♣ 9♦");
        var quiet = new Opponent(1, 50_000, 1_000, Folded: false, []);
        var raised = quiet with { Bet = 4_000, Raises = 1 };
        var twice = quiet with { Bet = 8_000, Raises = 2 };
        double Chance(Opponent opponent, int seed) =>
            LiengOdds.WinChance(hand, [opponent], 4_000, new SeededShuffleSource(seed), (seat, theirs) => ExpertBrain.Weight(seat, theirs, ante: 1_000));

        var even = LiengOdds.WinChance(hand, [quiet], 4_000, new SeededShuffleSource(12));
        Assert.Equal(even, Chance(quiet, 12), 2);
        Assert.True(Chance(raised, 13) < even - 0.15, $"{Chance(raised, 13)} against a raise, {even} at random");
        Assert.True(Chance(twice, 14) < Chance(raised, 13), "Two raises read no stronger than one.");
    }

    /// <summary>
    /// The expert against the baseline, on the same deals with every seat rotated (§6): its money a round must be above 0 by
    /// more than twice its standard error at two seats and at five.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void The_expert_beats_the_baseline_beyond_chance_through_the_real_rules_and_settlement(int seats)
    {
        List<(string, ISeatBrain)> contestants = [("expert", new ExpertBrain())];
        for (var i = 1; i < seats; i++)
        {
            contestants.Add(($"baseline{i}", new BaselineBrain()));
        }

        var expertNets = new List<long>();
        var standings = BrainArena.Run(contestants, rounds: 600, seed: 20261029, duplicate: true, netsOf: nets => expertNets.Add(nets[0]));
        var mean = expertNets.Average();
        var error = Math.Sqrt(expertNets.Sum(net => (net - mean) * (net - mean)) / (expertNets.Count - 1) / expertNets.Count);
        foreach (var standing in standings)
        {
            output.WriteLine($"{seats} seats · {standing.Name}: won {standing.Wins}/{standing.Rounds}, net {standing.Net / (double)standing.Rounds:N0} a round");
        }

        output.WriteLine($"expert: {mean:N0} ± {error:N0} a round");
        Assert.True(mean > 2 * error, $"The expert's {mean:N0} a round is not beyond chance (± {error:N0}).");
        Assert.True(standings.Skip(1).All(baseline => baseline.Net < standings[0].Net), "The expert does not take the most money.");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void The_baseline_takes_money_from_the_novice_through_the_real_rules_and_settlement(int seats)
    {
        List<(string, ISeatBrain)> contestants = [("baseline", new BaselineBrain())];
        for (var i = 1; i < seats; i++)
        {
            contestants.Add(($"novice{i}", new NoviceBrain()));
        }

        var standings = BrainArena.Run(contestants, rounds: 300, seed: 20261028);
        foreach (var standing in standings)
        {
            output.WriteLine($"{seats} seats · {standing.Name}: won {standing.Wins}/{standing.Rounds}, net {standing.Net / (double)standing.Rounds:N0} a round");
        }

        var baseline = standings[0];
        Assert.True(baseline.Net > 0 && standings.Skip(1).All(novice => novice.Net < baseline.Net), "The baseline does not take the most money");
        Assert.Equal(0, standings.Sum(standing => standing.Net));
    }
}

/// <summary>
/// Brains betting whole rounds against each other through the real rules (<see cref="Round"/>) and settlement, every seat
/// dealt in with the same chips: a seat's memory is built as the game host's reader builds it — its own hand, every seat's
/// chips, bet, fold and shown cards, the table's bet — and nothing wider. Contestants rotate through the seats.
/// </summary>
internal static class BrainArena
{
    private const long Stake = 1_000;
    private const long Chips = 50 * Stake;
    private const int MostMovesInARound = 200;

    /// <param name="duplicate">Each deal is played as many times as there are contestants, each time with every contestant one
    /// seat further on and the same seat first to act — the same cards for all of them (docs/THIET-KE-BOT-GAME-BAI.md §6).</param>
    /// <param name="netsOf">Told each round's net of every contestant, in their order.</param>
    public static ArenaStanding[] Run(
        IReadOnlyList<(string Name, ISeatBrain Brain)> contestants, int rounds, int seed, bool duplicate = false, Action<long[]>? netsOf = null)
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

            var first = duplicate ? round / count % count : round % count;
            var chips = Enumerable.Range(0, count).ToImmutableDictionary(seat => seat, _ => Chips);
            var state = Round.OpenBetting(Round.Start(new RoundSetup(OneBettingRoundRules.Rules, deal!, chips, Stake, 0, first)).State).State;

            // A seat's own raises, as its reader counts them (its raise commands), and the moves of every seat that put the
            // table's bet up — a raise or an all-in above it — as every other seat sees them.
            var raises = new int[count];
            var betUps = new int[count];
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves < MostMovesInARound, "A round that does not end.");
                var seat = state.TurnSeat!.Value;
                var (name, brain) = contestants[ContestantAt(seat)];
                var move = brain.Decide(MemoryOf(state, seat, raises[seat], betUps), random);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"{name} made a move the rules refuse: {move} {result.Refusal}");
                raises[seat] += move.Kind == MoveKind.Raise ? 1 : 0;
                betUps[seat] += result.State.MaxBet > state.MaxBet ? 1 : 0;
                state = result.State;
            }

            var nets = new long[count];
            foreach (var seat in state.Outcome!.Seats)
            {
                nets[ContestantAt(seat.Seat)] += seat.Net;
            }

            for (var contestant = 0; contestant < count; contestant++)
            {
                net[contestant] += nets[contestant];
            }

            netsOf?.Invoke(nets);
            wins[ContestantAt(state.Outcome.Winner)]++;
        }

        return [.. Enumerable.Range(0, count).Select(contestant => new ArenaStanding(contestants[contestant].Name, rounds, wins[contestant], net[contestant]))];
    }

    public static SeatMemory MemoryOf(LiengRoundState state, int seat, int raises, int[]? betUps = null)
    {
        var own = state.SeatOf(seat);
        ImmutableArray<Opponent> opponents = [.. state.Seats.Where(other => other.Seat != seat)
            .Select(other => new Opponent(other.Seat, other.Chips, other.Bet, other.Folded, other.Shown, betUps?[other.Seat] ?? 0))];
        return new SeatMemory(own.Hand, own.Chips, own.Bet, state.Setup.Stake, state.MaxBet, opponents, raises);
    }
}

/// <summary>One contestant's result over a run.</summary>
internal sealed record ArenaStanding(string Name, int Rounds, int Wins, long Net);
