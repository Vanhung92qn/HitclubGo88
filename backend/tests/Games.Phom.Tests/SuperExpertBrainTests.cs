using System.Collections.Immutable;
using System.Diagnostics;
using Games.Phom.FlatEats;

namespace Games.Phom.Tests;

/// <summary>
/// The super-expert of Phỏm (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F): what it comes to through the real rules and the real
/// settlement against the strongest brain that cannot see, and what it does told to give the round.
/// </summary>
public sealed class SuperExpertBrainTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Bots_that_see_take_the_money_of_the_strongest_brain_that_cannot(int seats)
    {
        var standing = Run(seats, new ExpertBrain(FlatEatsRules.Rules, deals: 8), new SuperExpertBrain(FlatEatsRules.Rules, deals: 6), RoundIntent.Win, rounds: 60, seed: 20261105 + seats);
        output.WriteLine($"{seats} seats, the person's seat (expert): won {standing.Wins}/{standing.Rounds}, {standing.Net / (double)standing.Rounds:N1} stakes a round; {standing.Timing}");
        Assert.True(standing.Net < 0, $"The person took {standing.Net} stakes.");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Bots_told_to_give_the_round_let_the_person_win_most_of_them(int seats)
    {
        var standing = Run(seats, new BaselineBrain(), new SuperExpertBrain(FlatEatsRules.Rules, deals: 6), RoundIntent.Give, rounds: 60, seed: 20261106 + seats);
        output.WriteLine($"{seats} seats, the person's seat (baseline) given the round: won {standing.Wins}/{standing.Rounds}, {standing.Net / (double)standing.Rounds:N1} stakes a round; {standing.Timing}");
        Assert.True(standing.Wins * 10 >= standing.Rounds * 6, $"The person won {standing.Wins} of {standing.Rounds}.");
    }

    [Fact]
    public void Where_the_table_is_not_known_it_plays_as_the_baseline_does()
    {
        var random = new SeededShuffleSource(3);
        var state = Round.Start(Deal.Shuffle([0, 1], 0, random), FlatEatsRules.Rules).State;
        var memory = BrainArena.MemoryOf(state, 0) with { Table = null };
        var others = ImmutableArray.Create(new SeenHand(state.SeatOf(1).Hand, IsPerson: true));
        Assert.Equal(new BaselineBrain().Decide(memory, random), new SuperExpertBrain(FlatEatsRules.Rules).Decide(memory, others, RoundIntent.Win, random));
    }

    private static Standing Run(int seats, ISeatBrain person, SuperExpertBrain bots, RoundIntent intent, int rounds, int seed)
    {
        var random = new SeededShuffleSource(seed);
        var wins = 0;
        long net = 0;
        var times = new List<double>();
        for (var round = 0; round < rounds; round++)
        {
            var personSeat = round % seats;
            var state = Round.Start(Deal.Shuffle([.. Enumerable.Range(0, seats)], round % seats, random), FlatEatsRules.Rules).State;
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves < 400, "A round that does not end.");
                var seat = state.TurnSeat!.Value;
                var memory = BrainArena.MemoryOf(state, seat);
                Move move;
                if (seat == personSeat)
                {
                    move = person.Decide(memory, random);
                }
                else
                {
                    var others = Enumerable.Range(1, seats - 1).Select(step => (seat + step) % seats).Select(other => new SeenHand(state.SeatOf(other).Hand, other == personSeat)).ToImmutableArray();
                    var started = Stopwatch.GetTimestamp();
                    move = bots.Decide(memory, others, intent, random);
                    times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                }

                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"A move the rules refuse: {move} {result.Refusal}");
                state = result.State;
            }

            net += Settlement.Settle(state.Outcome!, stake: 1, rakeBasisPoints: 0).Seats.Single(line => line.Seat == personSeat).Net;
            wins += state.Outcome!.WinnerSeat == personSeat ? 1 : 0;
        }

        times.Sort();
        return new Standing(rounds, wins, net, $"{times.Count} decisions, p50 {times[times.Count / 2]:N1} ms, p99 {times[Math.Min(times.Count - 1, times.Count * 99 / 100)]:N1} ms, max {times[^1]:N1} ms");
    }

    private sealed record Standing(int Rounds, int Wins, long Net, string Timing);
}
