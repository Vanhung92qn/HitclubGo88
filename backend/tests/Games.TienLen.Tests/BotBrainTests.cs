using System.Collections.Immutable;
using static Games.TienLen.Tests.TestCards;

namespace Games.TienLen.Tests;

/// <summary>
/// The Tiến Lên bots' rules side (docs/THIET-KE-BOT-GAME-BAI.md §5.1): what a hand can play and how few plays it needs
/// (<see cref="HandAnalysis"/>), what the hand-written bot does in the spots it is written for (<see cref="BaselineBrain"/>),
/// and — through the real rules and the real settlement — that it beats the random floor (<see cref="NoviceBrain"/>) by far:
/// a measurement that cannot tell the two apart measures nothing.
/// </summary>
public sealed class BotBrainTests(ITestOutputHelper output)
{
    private static readonly IShuffleSource NoRandom = new ScriptedShuffleSource(_ => throw new Xunit.Sdk.XunitException("The baseline drew a random number."));

    [Theory]
    [InlineData("3s 4c 5d", 1)]
    [InlineData("3s 3c 9d", 2)]
    [InlineData("3s 3c 4s 4c 5s 5c", 1)]
    [InlineData("3s 4c 5d 6h 7s 8c 9d 10h Js Qc Kd Ah 2s", 2)]
    [InlineData("3s 3c 3d 3h 9s", 2)]
    [InlineData("3s 5c 7d 9h Js", 5)]
    public void A_hand_needs_the_fewest_plays_its_best_split_makes(string hand, int turns)
    {
        Assert.Equal(turns, new HandAnalysis(Cards(hand), TestRounds.NoInstantWins).Turns);
    }

    [Fact]
    public void The_turns_after_a_play_are_those_of_what_is_left_and_the_legal_plays_beat_the_table()
    {
        var hand = new HandAnalysis(Cards("3s 3c 9d"), TestRounds.NoInstantWins);
        Assert.Equal(2, hand.TurnsAfter(Cards("3s")));
        Assert.Equal(1, hand.TurnsAfter(Cards("3s 3c")));

        var other = new HandAnalysis(Cards("3s 9d 9h Kc 2s"), TestRounds.NoInstantWins);
        Assert.Equal(["Kc", "2s"], other.Legal(Combo("10s")).Select(play => Text(play.Cards)));
        Assert.Equal(["9d 9h"], other.Legal(Combo("8s 8c")).Select(play => Text(play.Cards)));
    }

    [Fact]
    public void The_baseline_goes_out_in_one_play_when_it_can()
    {
        Assert.Equal("5s 6c 7d", Played(Memory("5s 6c 7d")));
    }

    [Fact]
    public void The_baseline_never_leads_a_single_to_a_player_holding_one_card_when_it_holds_more()
    {
        var played = Played(Memory("3s 3c 9d Jh", opponents: [1]));
        Assert.Equal("3s 3c", played);
    }

    [Fact]
    public void The_baseline_chops_a_two_at_once()
    {
        Assert.Equal("7s 7c 7d 7h", Played(Memory("7s 7c 7d 7h 9d Jh Qs", onTable: "2s")));
    }

    [Fact]
    public void The_baseline_keeps_a_two_back_while_its_hand_is_long_and_spends_it_when_short()
    {
        Assert.Equal("pass", Played(Memory("3s 5c 8d 9h 2h", onTable: "10s")));
        Assert.Equal("2h", Played(Memory("8d 2h", onTable: "10s")));
    }

    [Fact]
    public void A_seat_that_never_played_plays_anything_once_somebody_is_nearly_out()
    {
        // Only the two beats the king; kept back while the hand is long — but 26 cards for "cóng" outweigh it.
        const string Thirteen = "3s 3c 4d 5h 6s 7c 8d 9h 10s Jc Qd 4h 2h";
        Assert.Equal("pass", Played(Memory(Thirteen, onTable: "Ks", opponents: [8], hasPlayed: false)));
        Assert.Equal("2h", Played(Memory(Thirteen, onTable: "Ks", opponents: [2], hasPlayed: false)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void The_baseline_beats_the_novice_by_far_through_the_real_rules_and_settlement(int seats)
    {
        List<(string, ISeatBrain)> contestants = [("baseline", new BaselineBrain(TestRounds.NoInstantWins))];
        for (var i = 1; i < seats; i++)
        {
            contestants.Add(($"novice{i}", new NoviceBrain(TestRounds.NoInstantWins)));
        }

        var standings = BrainArena.Run(contestants, rounds: 300, seed: 20261028);
        foreach (var standing in standings)
        {
            output.WriteLine($"{seats} seats · {standing.Name}: won {standing.Wins}/{standing.Rounds}, net {standing.Net / (double)standing.Rounds:N0} a round");
        }

        var baseline = standings[0];
        Assert.True(baseline.Wins >= standings.Skip(1).Max(novice => novice.Wins) * 2, "The baseline does not win twice as often as any novice");
        Assert.True(baseline.Net > 0 && standings.Skip(1).All(novice => novice.Net < baseline.Net), "The baseline does not take the most money");
        Assert.Equal(0, standings.Sum(standing => standing.Net));
    }

    /// <summary>
    /// The expert against the baseline it plays its rounds out with, on the same deals with every seat rotated (§6): its
    /// money a round must be above 0 by more than twice its standard error at both sizes of table — and its decisions, timed,
    /// well inside a bot's think time. (Its budget is a count; the clock bound only catches a blow-up: a Debug build under a
    /// full test run is several times slower than the host's Release build — p99 about 120 ms there on the machine that wrote it.)
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void The_expert_beats_the_baseline_beyond_chance_through_the_real_rules_and_settlement(int seats)
    {
        var timed = new TimedBrain(new ExpertBrain(TestRounds.NoInstantWins));
        List<(string, ISeatBrain)> contestants = [("expert", timed)];
        for (var i = 1; i < seats; i++)
        {
            contestants.Add(($"baseline{i}", new BaselineBrain(TestRounds.NoInstantWins)));
        }

        var expertNets = new List<long>();
        var standings = BrainArena.Run(contestants, rounds: 120, seed: 20261029, duplicate: true, netsOf: nets => expertNets.Add(nets[0]));
        var mean = expertNets.Average();
        var error = Math.Sqrt(expertNets.Sum(net => (net - mean) * (net - mean)) / (expertNets.Count - 1) / expertNets.Count);
        foreach (var standing in standings)
        {
            output.WriteLine($"{seats} seats · {standing.Name}: won {standing.Wins}/{standing.Rounds}, net {standing.Net / (double)standing.Rounds:N0} a round");
        }

        output.WriteLine($"expert: {mean:N0} ± {error:N0} a round; {timed.Times.Count} decisions, p50 {timed.Percentile(0.50):N1} ms, " +
            $"p99 {timed.Percentile(0.99):N1} ms, max {timed.Times.Max():N1} ms");
        Assert.True(mean > 2 * error, $"The expert's {mean:N0} a round is not beyond chance (± {error:N0}).");
        Assert.True(standings.Skip(1).All(baseline => baseline.Net < standings[0].Net), "The expert does not take the most money.");
        Assert.True(timed.Percentile(0.99) < 3_000, $"The expert's p99 is {timed.Percentile(0.99):N0} ms.");
    }

    [Fact]
    public void The_expert_goes_out_at_once_and_leaves_to_the_baseline_a_trick_it_cannot_rebuild()
    {
        var expert = new ExpertBrain(TestRounds.NoInstantWins);
        var random = new SeededShuffleSource(7);
        Assert.Equal("5s 6c 7d", Text(expert.Decide(Memory("5s 6c 7d", opponents: [5]), random).Cards));

        // Back in a round, the seat does not know who played the ten: the baseline's move, whatever the deals would say.
        var resumed = Memory("3s 5c 8d 9h 2h", onTable: "10s", opponents: [6, 9]) with { OnTableBy = null };
        Assert.Equal(new BaselineBrain(TestRounds.NoInstantWins).Decide(resumed, NoRandom), expert.Decide(resumed, NoRandom));
    }

    private static string Played(SeatMemory memory)
    {
        var move = new BaselineBrain(TestRounds.NoInstantWins).Decide(memory, NoRandom);
        return move.IsPass ? "pass" : Text(move.Cards);
    }

    /// <summary>A brain whose every decision is timed.</summary>
    private sealed class TimedBrain(ISeatBrain inner) : ISeatBrain
    {
        public List<double> Times { get; } = [];

        public Move Decide(SeatMemory memory, IShuffleSource random)
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var move = inner.Decide(memory, random);
            Times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return move;
        }

        public double Percentile(double share)
        {
            var sorted = Times.Order().ToArray();
            return sorted[Math.Min(sorted.Length - 1, (int)Math.Floor(share * sorted.Length))];
        }
    }

    private static SeatMemory Memory(string hand, string? onTable = null, int[]? opponents = null, bool hasPlayed = true)
    {
        var others = (opponents ?? [13]).Select((count, index) => new Opponent(index + 1, count, HasPassed: false)).ToImmutableArray();
        var table = onTable is null ? null : Combo(onTable);
        return new SeatMemory(Cards(hand), hasPlayed, others, table, table is null ? null : 1, table?.Cards ?? CardSet.Empty);
    }
}

/// <summary>
/// Brains playing whole rounds against each other through the real rules (<see cref="Round"/>) and the real settlement
/// (<see cref="TienLenSettlement"/>): a seat's memory is built as the game host's reader builds it — its own hand, the cards
/// played face up, each opponent's count and pass, the places taken — and nothing wider. Contestants rotate through the seats,
/// round by round, so no seat's position favours one of them.
/// </summary>
internal static class BrainArena
{
    private const int MostMovesInARound = 400;

    /// <param name="duplicate">Each deal is played as many times as there are contestants, each time with every contestant one
    /// seat further on — the same cards for all of them, so what tells them apart is their play (docs/THIET-KE-BOT-GAME-BAI.md §6).</param>
    /// <param name="netsOf">Told each round's net of every contestant, in their order.</param>
    /// <param name="rules">The rules the rounds are dealt, played and settled under: by default LightBombs' with no instant win.</param>
    public static ArenaStanding[] Run(
        IReadOnlyList<(string Name, ISeatBrain Brain)> contestants, int rounds, int seed, long stake = 1_000, bool duplicate = false, Action<long[]>? netsOf = null,
        TienLenRules? rules = null)
    {
        rules ??= TestRounds.NoInstantWins;
        var count = contestants.Count;
        var seats = Enumerable.Range(0, count).ToArray();
        var wins = new int[count];
        var net = new long[count];
        var random = new SeededShuffleSource(seed);
        Deal? deal = null;
        for (var round = 0; round < rounds; round++)
        {
            int ContestantAt(int seat) => (((seat - round) % count) + count) % count;
            if (!duplicate || round % count == 0)
            {
                deal = Deal.Shuffle(seats, random);
            }

            var state = Round.Start(deal!, rules).State;
            var played = CardSet.Empty;
            var hasPlayed = new bool[count];
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves < MostMovesInARound, "A round that does not end.");
                var seat = state.TurnSeat!.Value;
                var (name, brain) = contestants[ContestantAt(seat)];
                var move = brain.Decide(MemoryOf(state, seat, hasPlayed[seat], played), random);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"{name} made a move the rules refuse: {result.Refusal}");
                if (!move.IsPass)
                {
                    played = played.Union(move.Cards);
                    hasPlayed[seat] = true;
                }

                state = result.State;
            }

            var nets = new long[count];
            foreach (var seat in TienLenSettlement.Settle(state.Outcome!, stake, rakeBasisPoints: 0, rules.MaximumLoss(stake, count)).Seats)
            {
                nets[ContestantAt(seat.Seat)] += seat.Net;
            }

            for (var contestant = 0; contestant < count; contestant++)
            {
                net[contestant] += nets[contestant];
            }

            netsOf?.Invoke(nets);
            wins[ContestantAt(state.Outcome!.WinnerSeat)]++;
        }

        return [.. Enumerable.Range(0, count).Select(contestant => new ArenaStanding(contestants[contestant].Name, rounds, wins[contestant], net[contestant]))];
    }

    public static SeatMemory MemoryOf(RoundState state, int seat, bool hasPlayed, CardSet played)
    {
        var index = 0;
        while (state.Seats[index].Seat != seat)
        {
            index++;
        }

        var opponents = ImmutableArray.CreateBuilder<Opponent>(state.Seats.Length - 1);
        for (var step = 1; step < state.Seats.Length; step++)
        {
            var other = state.Seats[(index + step) % state.Seats.Length];
            opponents.Add(new Opponent(other.Seat, other.Hand.Count, other.HasPassed));
        }

        return new SeatMemory(state.HandOf(seat), hasPlayed, opponents.MoveToImmutable(), state.OnTable, state.OnTableSeat, played)
        {
            Placed = [.. state.Placed.Select(placed => (long)placed)],
            FirstPlacePlay = state.FirstPlacePlay,
        };
    }
}

/// <summary>One contestant's result over a run.</summary>
internal sealed record ArenaStanding(string Name, int Rounds, int Wins, long Net);
