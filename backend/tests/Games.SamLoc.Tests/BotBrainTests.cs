using System.Collections.Immutable;
using Games.SamLoc.FoursOnly;
using static Games.SamLoc.Tests.TestCards;

namespace Games.SamLoc.Tests;

/// <summary>
/// The Sâm Lốc bots' rules side (docs/THIET-KE-BOT-GAME-BAI.md §5.2): what a hand can play and how few plays it needs
/// (<see cref="HandAnalysis"/>), what another seat could beat a declarer with and the odds of a declaration
/// (<see cref="SamOdds"/>), what the hand-written bot does in the spots it is written for (<see cref="BaselineBrain"/>), and —
/// through the real rules, the asking and the real settlement — that it beats the random floor (<see cref="NoviceBrain"/>) by
/// far: a measurement that cannot tell the two apart measures nothing.
/// </summary>
public sealed class BotBrainTests(ITestOutputHelper output)
{
    private static readonly IShuffleSource NoRandom = new ScriptedShuffleSource(_ => throw new Xunit.Sdk.XunitException("The baseline drew a random number."));

    [Theory]
    [InlineData("3s 4c 5d", 1)]
    [InlineData("As 2c 3d", 1)]
    [InlineData("Ks Ac 2d", 3)]
    [InlineData("3s 3c 9d", 2)]
    [InlineData("3s 4c 5d 6h 7s 8c 9d 10h Js Qc", 1)]
    [InlineData("3s 3c 3d 3h 9s", 2)]
    [InlineData("3s 3c 3d 3h 4s 4c 4d 4h", 2)]
    [InlineData("3s 5c 7d 9h Js", 5)]
    public void A_hand_needs_the_fewest_plays_its_best_split_makes(string hand, int turns)
    {
        Assert.Equal(turns, new HandAnalysis(Cards(hand), FoursOnlyRules.Rules).Turns);
    }

    [Fact]
    public void Two_fours_of_a_kind_answer_a_pair_of_twos_and_never_lead()
    {
        var hand = new HandAnalysis(Cards("3s 3c 3d 3h 4s 4c 4d 4h 9s"), FoursOnlyRules.Rules);
        Assert.DoesNotContain(hand.Legal(null), play => play.Kind == CombinationKind.TwoFoursOfAKind);
        Assert.Equal(["3s 3c 3d 3h 4s 4c 4d 4h"], hand.Legal(Combo("2s 2c")).Select(play => Text(play.Cards)));
        Assert.Equal(2, hand.TurnsAfter(Cards("9s")));
        Assert.All(hand.FewestSplits(10), split => Assert.Equal(3, split.Length));
    }

    [Theory]
    [InlineData("Ks", "As 3c", true)]
    [InlineData("Ks", "Kc Qd 3h", false)]
    [InlineData("2s", "Ac Ad Ah", false)]
    [InlineData("2s", "5s 5c 5d 5h", true)]
    [InlineData("2s 2c", "5s 5c 5d 5h 9s", false)]
    [InlineData("2s 2c", "5s 5c 5d 5h 6s 6c 6d 6h", true)]
    [InlineData("2s 2c 2d", "5s 5c 5d 5h 6s 6c 6d 6h", false)]
    [InlineData("9s 9c", "10s 10c", true)]
    [InlineData("9s 9c", "8s 8c 8d", false)]
    [InlineData("3s 4c 5d", "4s 5c 6d", true)]
    [InlineData("3s 4c 5d", "3h 4h 5h", false)]
    [InlineData("As 2c 3d", "2s 3c 4d", true)]
    [InlineData("Qs Kc Ad", "2s 3c 4d 5s Jc Qd Kh Ac", false)]
    public void Another_seat_beats_a_play_only_with_what_the_rules_let_it_play_on_it(string play, string cards, bool beats)
    {
        Assert.Equal(beats, SamOdds.CanBeat(Cards(cards), Combo(play), FoursOnlyRules.Rules));
    }

    [Fact]
    public void A_hand_that_goes_through_is_declared_and_one_that_cannot_is_not()
    {
        var brain = new BaselineBrain(FoursOnlyRules.Rules);

        // A straight of nine nobody holds the like of, and a two that comes last: the round is over when it is down.
        var strong = Cards("5s 6c 7d 8h 9s 10c Jd Qh Ks 2s");
        var plan = SamOdds.Best(strong, CardSet.FullDeck.Except(strong), opponents: 3, deals: 300, new SeededShuffleSource(1), FoursOnlyRules.Rules);
        Assert.True(plan.Odds > 0.9, $"Odds {plan.Odds}");
        Assert.Equal("2s", Text(plan.Plays[^1].Cards));
        Assert.True(brain.Declares(strong, players: 4, new SeededShuffleSource(2)));

        // Four plays and more, or three plays anybody beats (two low straights of three and a short one): never declared.
        Assert.False(brain.Declares(Cards("3s 3c 5d 7h 9s Jc Kd 4h 8s 10c"), players: 4, new SeededShuffleSource(3)));
        var weak = Cards("3s 3c 4d 4h 5s 5c 7d 8h 9s 10c");
        Assert.True(SamOdds.Best(weak, CardSet.FullDeck.Except(weak), opponents: 4, deals: 300, new SeededShuffleSource(4), FoursOnlyRules.Rules).Odds < 0.2);
        Assert.False(brain.Declares(weak, players: 5, new SeededShuffleSource(4)));
        Assert.False(new NoviceBrain(FoursOnlyRules.Rules).Declares(strong, players: 4, new SeededShuffleSource(5)));
    }

    [Fact]
    public void The_baseline_goes_out_in_one_play_when_it_can()
    {
        Assert.Equal("5s 6c 7d", Played(Memory("5s 6c 7d")));
    }

    [Fact]
    public void The_baseline_goes_out_on_a_two_only_when_holding_it_costs_more()
    {
        // A two left alone, two other seats: out on it is 15 to each, held it is 1 + 10 to the one who goes out.
        Assert.Equal("pass", Played(Memory("2s", onTable: "Ks", opponents: [6, 6])));

        // A pair of twos, one other seat: out on them is 15, held they are 2 + 20.
        Assert.Equal("2s 2c", Played(Memory("2s 2c", onTable: "Ks Kc", opponents: [6])));
    }

    [Fact]
    public void Near_the_end_the_baseline_leads_its_two_first_while_something_else_is_left_to_go_out_on()
    {
        Assert.Equal("2s", Played(Memory("9d 2s", opponents: [6])));
    }

    [Fact]
    public void The_baseline_never_leads_a_single_to_a_player_holding_one_card_when_it_holds_more()
    {
        Assert.Equal("3s 3c", Played(Memory("3s 3c 9d Jh", opponents: [1])));

        // Singles only: its highest ("Báo 1": a lower single led to the seat after it is this seat's to pay).
        Assert.Equal("Jh", Played(Memory("3s 9d Jh", opponents: [1])));
    }

    [Fact]
    public void The_baseline_beats_a_single_with_its_highest_when_the_seat_after_it_holds_one_card()
    {
        Assert.Equal("Kh", Played(Memory("3c 5s 7h 10d Kh", onTable: "9s", opponents: [1, 6])));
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
        // Only the two beats the king; kept back while the hand is long — but fifteen cards for "cóng" outweigh it.
        const string Ten = "3s 3c 4d 5h 6s 7c 8d 9h 10s 2h";
        Assert.Equal("pass", Played(Memory(Ten, onTable: "Ks", opponents: [8], hasPlayed: false)));
        Assert.Equal("2h", Played(Memory(Ten, onTable: "Ks", opponents: [3], hasPlayed: false)));
    }

    [Fact]
    public void Against_a_declaration_the_baseline_beats_the_declarer_the_moment_it_can()
    {
        Assert.Equal("As", Played(Memory("3c 5d As 2h", onTable: "Ks", declared: Declaration.Another)));
        Assert.Equal("pass", Played(Memory("3c 5d 9s", onTable: "Ks", declared: Declaration.Another)));
    }

    [Fact]
    public void A_declarer_leads_its_way_through_with_the_play_most_often_beaten_last()
    {
        var memory = Memory("5s 6c 7d 8h 9s 10c Jd Qh Ks 2s", opponents: [10, 10, 10], declared: Declaration.Mine);
        var move = new BaselineBrain(FoursOnlyRules.Rules).Decide(memory, new SeededShuffleSource(7));
        Assert.Equal("5s 6c 7d 8h 9s 10c Jd Qh Ks", Text(move.Cards));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void The_baseline_beats_the_novice_by_far_through_the_real_rules_and_settlement(int seats)
    {
        List<(string, ISeatBrain)> contestants = [("baseline", new BaselineBrain(FoursOnlyRules.Rules))];
        for (var i = 1; i < seats; i++)
        {
            contestants.Add(($"novice{i}", new NoviceBrain(FoursOnlyRules.Rules)));
        }

        var standings = BrainArena.Run(contestants, rounds: 300, seed: 20261028);
        foreach (var standing in standings)
        {
            output.WriteLine($"{seats} seats · {standing.Name}: won {standing.Wins}/{standing.Rounds}, declared {standing.Declared} (through {standing.DeclaredThrough}), net {standing.Net / (double)standing.Rounds:N0} a round");
        }

        var baseline = standings[0];
        Assert.True(baseline.Wins >= standings.Skip(1).Max(novice => novice.Wins) * 2, "The baseline does not win twice as often as any novice");
        Assert.True(baseline.Net > 0 && standings.Skip(1).All(novice => novice.Net < baseline.Net), "The baseline does not take the most money");
        Assert.Equal(0, standings.Sum(standing => standing.Net));
    }

    /// <summary>
    /// The expert against the baseline it plays its rounds out with, on the same deals with every seat rotated (§6): its
    /// money a round must be above 0 by more than twice its standard error at two seats and at five — and its decisions, timed,
    /// well inside a bot's think time (the clock bound only catches a blow-up; the budget is a count).
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void The_expert_beats_the_baseline_beyond_chance_through_the_real_rules_and_settlement(int seats)
    {
        var timed = new TimedBrain(new ExpertBrain(FoursOnlyRules.Rules));
        List<(string, ISeatBrain)> contestants = [("expert", timed)];
        for (var i = 1; i < seats; i++)
        {
            contestants.Add(($"baseline{i}", new BaselineBrain(FoursOnlyRules.Rules)));
        }

        var expertNets = new List<long>();
        var standings = BrainArena.Run(contestants, rounds: 150, seed: 20261029, duplicate: true, netsOf: nets => expertNets.Add(nets[0]));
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
    public void The_expert_plays_a_declared_round_and_a_trick_it_cannot_rebuild_as_the_baseline_does()
    {
        var expert = new ExpertBrain(FoursOnlyRules.Rules);
        foreach (var memory in new[]
        {
            Memory("3s 3c 9d Jh 2h", onTable: "8s", opponents: [9], declared: Declaration.Another),
            Memory("3s 5c 8d 9h 2h", onTable: "10s", opponents: [6, 9]) with { OnTableBy = null },
        })
        {
            Assert.Equal(new BaselineBrain(FoursOnlyRules.Rules).Decide(memory, NoRandom), expert.Decide(memory, NoRandom));
        }
    }

    private static string Played(SeatMemory memory)
    {
        var move = new BaselineBrain(FoursOnlyRules.Rules).Decide(memory, NoRandom);
        return move.IsPass ? "pass" : Text(move.Cards);
    }

    /// <summary>A brain whose every decision of a play is timed.</summary>
    private sealed class TimedBrain(ISeatBrain inner) : ISeatBrain
    {
        public List<double> Times { get; } = [];

        public bool Declares(CardSet hand, int players, IShuffleSource random) => inner.Declares(hand, players, random);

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

    private static SeatMemory Memory(string hand, string? onTable = null, int[]? opponents = null, bool hasPlayed = true, Declaration declared = Declaration.None)
    {
        var others = (opponents ?? [10]).Select((count, index) => new Opponent(index + 1, count, HasPassed: false)).ToImmutableArray();
        var table = onTable is null ? null : Combo(onTable);
        return new SeatMemory(Cards(hand), hasPlayed, others, table, table is null ? null : 1, table?.Cards ?? CardSet.Empty, declared);
    }
}

/// <summary>
/// Brains playing whole rounds against each other through the real rules (<see cref="Round"/>) — the asking included — and
/// the real settlement: a seat's memory is built as the game host's reader builds it — its own hand, the cards played face
/// up, each opponent's count and pass, who declared — and nothing wider. Contestants rotate through the seats, round by
/// round, so no seat's position favours one of them.
/// </summary>
internal static class BrainArena
{
    private const int MostMovesInARound = 400;

    /// <param name="duplicate">Each deal is played as many times as there are contestants, each time with every contestant one
    /// seat further on — the same cards for all of them, so what tells them apart is their play (docs/THIET-KE-BOT-GAME-BAI.md §6).</param>
    /// <param name="netsOf">Told each round's net of every contestant, in their order.</param>
    public static ArenaStanding[] Run(
        IReadOnlyList<(string Name, ISeatBrain Brain)> contestants, int rounds, int seed, long stake = 1_000, bool duplicate = false, Action<long[]>? netsOf = null)
    {
        var count = contestants.Count;
        var seats = Enumerable.Range(0, count).ToArray();
        var wins = new int[count];
        var net = new long[count];
        var declared = new int[count];
        var through = new int[count];
        var random = new SeededShuffleSource(seed);
        Deal? deal = null;
        for (var round = 0; round < rounds; round++)
        {
            int ContestantAt(int seat) => (((seat - round) % count) + count) % count;
            if (!duplicate || round % count == 0)
            {
                deal = Deal.Shuffle(seats, random, previousWinner: null);
            }

            var state = Round.Start(deal!, FoursOnlyRules.Rules).State;
            if (!state.IsFinished)
            {
                foreach (var seat in seats)
                {
                    var declares = state.DeclarerSeat is null && contestants[ContestantAt(seat)].Brain.Declares(state.HandOf(seat), count, random);
                    state = Accepted(Round.Answer(state, seat, declares), contestants[ContestantAt(seat)].Name).State;
                    declared[ContestantAt(seat)] += declares ? 1 : 0;
                }

                state = Round.OpenPlay(state).State;
            }

            var played = CardSet.Empty;
            var hasPlayed = new bool[count];
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves < MostMovesInARound, "A round that does not end.");
                var seat = state.TurnSeat!.Value;
                var (name, brain) = contestants[ContestantAt(seat)];
                var move = brain.Decide(MemoryOf(state, seat, hasPlayed[seat], played), random);
                state = Accepted(Round.Apply(state, seat, move), name).State;
                if (!move.IsPass)
                {
                    played = played.Union(move.Cards);
                    hasPlayed[seat] = true;
                }
            }

            var nets = new long[count];
            foreach (var seat in Settlement.Settle(state.Outcome!, stake, rakeBasisPoints: 0).Seats)
            {
                nets[ContestantAt(seat.Seat)] += seat.Net;
            }

            for (var contestant = 0; contestant < count; contestant++)
            {
                net[contestant] += nets[contestant];
            }

            netsOf?.Invoke(nets);
            if (state.Outcome!.WinnerSeat is { } winner)
            {
                wins[ContestantAt(winner)]++;
            }

            if (state.Outcome.Ending == RoundEnding.SamWon)
            {
                through[ContestantAt(state.Outcome.DeclarerSeat!.Value)]++;
            }
        }

        return [.. Enumerable.Range(0, count).Select(contestant => new ArenaStanding(contestants[contestant].Name, rounds, wins[contestant], net[contestant], declared[contestant], through[contestant]))];
    }

    private static MoveResult Accepted(MoveResult result, string name)
    {
        Assert.True(result.Accepted, $"{name} made a move the rules refuse: {result.Refusal}");
        return result;
    }

    private static SeatMemory MemoryOf(SamLocRoundState state, int seat, bool hasPlayed, CardSet played)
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

        var declared = state.DeclarerSeat is not { } declarer ? Declaration.None : declarer == seat ? Declaration.Mine : Declaration.Another;
        return new SeatMemory(state.HandOf(seat), hasPlayed, opponents.MoveToImmutable(), state.OnTable, state.OnTableSeat, played, declared);
    }
}

/// <summary>One contestant's result over a run.</summary>
internal sealed record ArenaStanding(string Name, int Rounds, int Wins, long Net, int Declared, int DeclaredThrough);
