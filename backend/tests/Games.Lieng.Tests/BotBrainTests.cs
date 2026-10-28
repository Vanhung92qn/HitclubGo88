using System.Collections.Immutable;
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
            var state = Round.OpenBetting(Round.Start(new RoundSetup(deal, chips, 1_000, 0, 0)).State).State;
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

    public static ArenaStanding[] Run(IReadOnlyList<(string Name, ISeatBrain Brain)> contestants, int rounds, int seed)
    {
        var count = contestants.Count;
        var wins = new int[count];
        var net = new long[count];
        var random = new SeededShuffleSource(seed);
        for (var round = 0; round < rounds; round++)
        {
            int ContestantAt(int seat) => (((seat - round) % count) + count) % count;
            var deal = Deal.Shuffle([.. Enumerable.Range(0, count)], random);
            var chips = Enumerable.Range(0, count).ToImmutableDictionary(seat => seat, _ => Chips);
            var state = Round.OpenBetting(Round.Start(new RoundSetup(deal, chips, Stake, 0, round % count)).State).State;
            var raises = new int[count];
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves < MostMovesInARound, "A round that does not end.");
                var seat = state.TurnSeat!.Value;
                var (name, brain) = contestants[ContestantAt(seat)];
                var move = brain.Decide(MemoryOf(state, seat, raises[seat]), random);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"{name} made a move the rules refuse: {move} {result.Refusal}");
                raises[seat] += move.Kind == MoveKind.Raise ? 1 : 0;
                state = result.State;
            }

            foreach (var seat in state.Outcome!.Seats)
            {
                net[ContestantAt(seat.Seat)] += seat.Net;
            }

            wins[ContestantAt(state.Outcome.Winner)]++;
        }

        return [.. Enumerable.Range(0, count).Select(contestant => new ArenaStanding(contestants[contestant].Name, rounds, wins[contestant], net[contestant]))];
    }

    public static SeatMemory MemoryOf(LiengRoundState state, int seat, int raises)
    {
        var own = state.SeatOf(seat);
        ImmutableArray<Opponent> opponents = [.. state.Seats.Where(other => other.Seat != seat).Select(other => new Opponent(other.Seat, other.Chips, other.Bet, other.Folded, other.Shown))];
        return new SeatMemory(own.Hand, own.Chips, own.Bet, state.Setup.Stake, state.MaxBet, opponents, raises);
    }
}

/// <summary>One contestant's result over a run.</summary>
internal sealed record ArenaStanding(string Name, int Rounds, int Wins, long Net);
