using System.Collections.Immutable;
using System.Diagnostics;
using static Games.Catte.Tests.TestCards;

namespace Games.Catte.Tests;

public sealed class BotBrainTests
{
    private static readonly BaselineBrain Baseline = new();
    private static readonly NoviceBrain Novice = new();

    [Fact]
    public void The_legal_moves_are_exactly_the_moves_the_rules_take()
    {
        for (var seed = 0; seed < 1_000; seed++)
        {
            var random = new Random(seed);
            var state = Round.Start(RandomRounds.Dealt(2 + (seed % 5), seed)).State;
            while (!state.IsFinished)
            {
                var seat = state.TurnSeat!.Value;
                var legal = SuperExpertBrain.MemoryOf(state, seat).LegalMoves().ToHashSet();
                foreach (var card in state.HandOf(seat))
                {
                    foreach (var move in new[] { Move.Up(card), Move.Down(card) })
                    {
                        Assert.Equal(Round.Check(state, seat, move) is null, legal.Contains(move));
                    }
                }

                state = state.Do(seat, RandomRounds.Choose(state, random, out _));
            }
        }
    }

    [Fact]
    public void Every_brain_makes_only_moves_the_rules_take()
    {
        var expert = new SuperExpertBrain(playouts: 2);
        for (var seed = 0; seed < 300; seed++)
        {
            var random = new SeededShuffleSource(seed);
            var state = Round.Start(RandomRounds.Dealt(2 + (seed % 5), seed)).State;
            while (!state.IsFinished)
            {
                var seat = state.TurnSeat!.Value;
                var memory = SuperExpertBrain.MemoryOf(state, seat);
                Assert.Null(Round.Check(state, seat, Novice.Decide(memory, random)));
                Assert.Null(Round.Check(state, seat, Baseline.Decide(memory, random)));
                var others = OthersOf(state, seat, person: _ => seed % 2 == 0);
                var intent = seed % 3 == 0 ? RoundIntent.Give : RoundIntent.Win;
                var move = expert.Decide(memory, others, intent, random);
                Assert.Null(Round.Check(state, seat, move));
                state = state.Do(seat, move);
            }
        }
    }

    [Fact]
    public void The_baseline_beats_the_novice()
    {
        // Seat 0 plays the baseline, then the novice, on the same deals; the others play the novice throughout.
        var (baseline, novice) = (0L, 0L);
        for (var seed = 0; seed < 4_000; seed++)
        {
            var deal = Deal.Shuffle(Enumerable.Range(0, 2 + (seed % 3)).ToArray(), null, new SeededShuffleSource(seed));
            baseline += NetOfSeatZero(deal, (state, seat, random) => (seat == 0 ? (ISeatBrain)Baseline : Novice).Decide(SuperExpertBrain.MemoryOf(state, seat), random), seed);
            novice += NetOfSeatZero(deal, (state, seat, random) => Novice.Decide(SuperExpertBrain.MemoryOf(state, seat), random), seed);
        }

        Assert.True(baseline > novice + 10_000, $"Baseline {baseline} stakes, novice {novice}.");
    }

    [Fact]
    public void A_bot_that_sees_every_hand_wins_more_than_one_that_sees_its_own()
    {
        // The lead's test (2): seat 0 is a bot, the other seats people who play the baseline. On the same deals seat 0 plays once
        // the super-expert with the truth, once the baseline with its own hand.
        var expert = new SuperExpertBrain();
        var (seeing, blind) = (0L, 0L);
        var clock = Stopwatch.StartNew();
        const int rounds = 2_000;
        for (var seed = 0; seed < rounds; seed++)
        {
            var deal = Deal.Shuffle(Enumerable.Range(0, 2 + (seed % 3)).ToArray(), null, new SeededShuffleSource(seed));
            seeing += NetOfSeatZero(deal, (state, seat, random) => seat == 0
                ? expert.Decide(SuperExpertBrain.MemoryOf(state, seat), OthersOf(state, seat, person: other => other != 0), RoundIntent.Win, random)
                : Baseline.Decide(SuperExpertBrain.MemoryOf(state, seat), random), seed);
            blind += NetOfSeatZero(deal, (state, seat, random) => Baseline.Decide(SuperExpertBrain.MemoryOf(state, seat), random), seed);
        }

        Assert.True(seeing > blind + rounds, $"Seeing {seeing} stakes, blind {blind}, over {rounds} rounds in {clock.Elapsed}.");
    }

    [Fact]
    public void Bots_told_to_give_the_round_let_the_person_win_it_more_often()
    {
        // The lead's test (3): seat 0 is a person who plays the baseline, every other seat a super-expert bot.
        var expert = new SuperExpertBrain(playouts: 2);
        var (given, taken) = (0, 0);
        const int rounds = 1_500;
        for (var seed = 0; seed < rounds; seed++)
        {
            var deal = Deal.Shuffle(Enumerable.Range(0, 2 + (seed % 3)).ToArray(), null, new SeededShuffleSource(seed));
            given += WinnerOf(deal, Bots(expert, RoundIntent.Give), seed) == 0 ? 1 : 0;
            taken += WinnerOf(deal, Bots(expert, RoundIntent.Win), seed) == 0 ? 1 : 0;
        }

        Assert.True(given > taken * 5, $"The person won {given} rounds given, {taken} not, of {rounds}.");
    }

    [Fact]
    public void A_truth_that_does_not_fit_what_the_seat_knows_leaves_the_baseline_to_decide()
    {
        var state = Started(DealOf(0, new Dictionary<int, string>
        {
            [0] = "As 7s 9h 4d 8c 2c",
            [1] = "Ks 10h Jd 6c 3s 5h",
            [2] = "Qs 8h Kd 5c 4s 6d",
        })).Up(0, "As");
        var memory = SuperExpertBrain.MemoryOf(state, 1);
        var random = new SeededShuffleSource(1);
        var right = OthersOf(state, 1, person: _ => true);
        Assert.NotNull(SuperExpertBrain.Rebuild(memory, right));

        // A hand of the wrong size, a card the seat holds itself, a seat missing.
        Assert.Null(SuperExpertBrain.Rebuild(memory, right.SetItem(0, right[0] with { Hand = right[0].Hand.Union(S("2d")) })));
        Assert.Null(SuperExpertBrain.Rebuild(memory, right.SetItem(1, right[1] with { Hand = right[1].Hand.Without(C("4s")).With(C("Ks")) })));
        Assert.Null(SuperExpertBrain.Rebuild(memory, right.RemoveAt(1)));
        Assert.Equal(Baseline.Decide(memory, random), new SuperExpertBrain().Decide(memory, right.RemoveAt(1), RoundIntent.Win, random));
    }

    [Fact]
    public void A_rebuilt_round_is_the_round_as_it_stands()
    {
        for (var seed = 0; seed < 500; seed++)
        {
            var random = new Random(seed);
            var state = Round.Start(RandomRounds.Dealt(2 + (seed % 5), seed)).State;
            while (!state.IsFinished)
            {
                var seat = state.TurnSeat!.Value;
                var rebuilt = SuperExpertBrain.Rebuild(SuperExpertBrain.MemoryOf(state, seat), OthersOf(state, seat, person: _ => false))!;
                Assert.Equal(state.TurnSeat, rebuilt.TurnSeat);
                Assert.Equal(state.Highest, rebuilt.Highest);
                Assert.Equal(state.Seats.Select(other => (other.Hand, other.TricksWon, other.ShutOut, other.Played.Length)), rebuilt.Seats.Select(other => (other.Hand, other.TricksWon, other.ShutOut, other.Played.Length)));

                // The same moves from here end both the same way.
                var (left, right) = (state, rebuilt);
                var play = new Random(seed);
                while (!left.IsFinished)
                {
                    var move = RandomRounds.Choose(left, play, out _);
                    (left, right) = (left.Do(left.TurnSeat!.Value, move), right.Do(right.TurnSeat!.Value, move));
                }

                Assert.Equal(left.Outcome!.Seats.Select(result => result.Bill), right.Outcome!.Seats.Select(result => result.Bill));
                state = state.Do(seat, RandomRounds.Choose(state, random, out _));
            }
        }
    }

    private static ImmutableArray<SeenHand> OthersOf(RoundState state, int seat, Func<int, bool> person) =>
        [.. state.Seats.Where(other => other.Seat != seat).Select(other => new SeenHand(other.Seat, other.Hand, person(other.Seat)))];

    private static Func<RoundState, int, IShuffleSource, Move> Bots(SuperExpertBrain expert, RoundIntent intent) =>
        (state, seat, random) => seat == 0
            ? Baseline.Decide(SuperExpertBrain.MemoryOf(state, seat), random)
            : expert.Decide(SuperExpertBrain.MemoryOf(state, seat), OthersOf(state, seat, person: other => other == 0), intent, random);

    private static long NetOfSeatZero(Deal deal, Func<RoundState, int, IShuffleSource, Move> choose, int seed) =>
        Settlement.Settle(PlayOut(deal, choose, seed), 1, 0).Seats.Single(seat => seat.Seat == 0).Net;

    private static int WinnerOf(Deal deal, Func<RoundState, int, IShuffleSource, Move> choose, int seed) => PlayOut(deal, choose, seed).WinnerSeat;

    private static RoundOutcome PlayOut(Deal deal, Func<RoundState, int, IShuffleSource, Move> choose, int seed)
    {
        var random = new SeededShuffleSource(seed);
        var state = Round.Start(deal).State;
        while (!state.IsFinished)
        {
            var seat = state.TurnSeat!.Value;
            state = state.Do(seat, choose(state, seat, random));
        }

        return state.Outcome!;
    }
}
