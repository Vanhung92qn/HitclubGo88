using System.Collections.Immutable;
using Games.Phom.FlatEats;
using static Games.Phom.Tests.TestCards;

namespace Games.Phom.Tests;

/// <summary>
/// The Phỏm bots' rules side (docs/THIET-KE-BOT-GAME-BAI.md §5.5): what the hand-written bot does in the spots it is written
/// for (<see cref="BaselineBrain"/>) and — through the real rules and the real settlement — that it takes money from the
/// random floor (<see cref="NoviceBrain"/>): a measurement that cannot tell them apart measures nothing.
/// </summary>
public sealed class BotBrainTests(ITestOutputHelper output)
{
    private static readonly IShuffleSource NoRandom = new ScriptedShuffleSource(_ => throw new Xunit.Sdk.XunitException("The baseline drew a random number."));

    [Fact]
    public void It_declares_a_dry_win_eats_when_it_may_and_draws_otherwise()
    {
        Assert.Equal(Move.Declare, Decide(Memory("As 4c 7d 10h Ks", mayDeclareDry: true)));
        Assert.Equal(Move.Eat, Decide(Memory("3s 4s 9d", step: TurnStep.Take, mayEat: true)));
        Assert.Equal(Move.Draw, Decide(Memory("3s 4s 9d", step: TurnStep.Take)));
    }

    [Fact]
    public void It_declares_a_winning_hand_lays_in_its_laying_turn_and_throws_the_highest_card_out_of_a_meld()
    {
        // Three melds of three and a card over: "ù".
        Assert.Equal(Move.Declare, Decide(Memory("As 2s 3s 5c 5d 5h 9h 10h Jh Kd")));

        // The laying turn: the melds that leave the fewest points.
        var lay = Decide(Memory("As 2s 3s 9c 10d Kh", discards: 3));
        Assert.Equal(MoveKind.Lay, lay.Kind);
        Assert.Equal(S("As 2s 3s"), lay.Cards);

        // Not yet the laying turn: the king, the highest card out of a meld.
        Assert.Equal(Move.Discard(C("Kh")), Decide(Memory("As 2s 3s 9c 10d Kh", discards: 1)));
    }

    [Fact]
    public void It_never_throws_an_eaten_card_nor_one_its_meld_needs_and_sends_onto_another_seats_meld_once_laid()
    {
        // The eaten 5♠ needs 3♠ 4♠: neither is thrown, whatever their points.
        var eaten = Decide(Memory("3s 4s 5s 2d Qc", eaten: "5s"));
        Assert.Equal(Move.Discard(C("Qc")), eaten);

        // Laid: the 6♠ extends another seat's 3♠ 4♠ 5♠ — sent before anything is thrown.
        var others = ImmutableArray.Create(new LaidMeld(1, 1, Meld.Classify(S("3s 4s 5s"))!));
        Assert.Equal(Move.Send(S("6s")), Decide(Memory("6s 9d Kh", hasLaid: true, discards: 3) with { OthersMelds = others }));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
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

    [Fact]
    public void The_unseen_cards_add_up_to_the_other_hands_and_the_stock_at_every_state_tried()
    {
        var random = new SeededShuffleSource(20261029);
        var states = 0;
        for (var round = 0; round < 60; round++)
        {
            var seats = Enumerable.Range(0, 2 + (round % 3)).ToArray();
            var state = Round.Start(Deal.Shuffle(seats, round % seats.Length, random), FlatEatsRules.Rules).State;
            while (!state.IsFinished)
            {
                var seat = state.TurnSeat!.Value;
                var memory = BrainArena.MemoryOf(state, seat);
                var unseen = ExpertBrain.Unseen(memory, memory.Table!);
                Assert.NotNull(unseen);

                // The other hands but what they ate, the stock — and at a table of fewer than four, the cards never dealt.
                var hidden = state.Stock.Length + state.Seats.Where(other => other.Seat != seat).Sum(other => other.Hand.Count - other.Eaten.Count);
                Assert.Equal(hidden + Card.DeckSize - (13 * seats.Length), unseen.Value.Count);
                states++;
                state = Round.Apply(state, seat, new BaselineBrain().Decide(memory, random)).State;
            }
        }

        Assert.True(states > 1_000, $"{states} states tried");
    }

    [Fact]
    public void A_seat_that_does_not_know_the_whole_table_plays_as_the_baseline()
    {
        var memory = Memory("As 2s 3s 9c 10d Kh", discards: 1);
        Assert.Null(memory.Table);
        Assert.Equal(Decide(memory), new ExpertBrain(FlatEatsRules.Rules).Decide(memory, NoRandom));
    }

    /// <summary>
    /// The expert against the baseline it plays its rounds out with, on the same deals with every seat rotated (§6): its
    /// money a round must be above 0 by more than twice its standard error at two seats and at four. A round of two seats is
    /// short (a stock of seven) and luck rules it: the expert's edge there is small and takes four times the rounds to see.
    /// </summary>
    [Theory]
    [InlineData(2, 1_200)]
    [InlineData(4, 600)]
    public void The_expert_beats_the_baseline_beyond_chance_through_the_real_rules_and_settlement(int seats, int rounds)
    {
        var timed = new TimedBrain(new ExpertBrain(FlatEatsRules.Rules));
        List<(string, ISeatBrain)> contestants = [("expert", timed)];
        for (var i = 1; i < seats; i++)
        {
            contestants.Add(($"baseline{i}", new BaselineBrain()));
        }

        var expertNets = new List<long>();
        var standings = BrainArena.Run(contestants, rounds, seed: 20261029, duplicate: true, netsOf: nets => expertNets.Add(nets[0]));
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

    private static Move Decide(SeatMemory memory) => new BaselineBrain().Decide(memory, NoRandom);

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

    private static SeatMemory Memory(
        string hand, string eaten = "", bool hasLaid = false, int discards = 0, TurnStep step = TurnStep.Act, bool mayEat = false, bool mayDeclareDry = false) =>
        new(S(hand), S(eaten), hasLaid, discards, step, mayEat, mayDeclareDry, []);
}

/// <summary>
/// Brains playing whole rounds against each other through the real rules (<see cref="Round"/>) and settlement: a seat's
/// memory is built as the game host's reader builds it — its own hand and eaten cards, its discards on the table, the other
/// seats' melds, the server's word on whether it may eat or declare a dry win — and nothing wider. Contestants rotate.
/// </summary>
internal static class BrainArena
{
    private const int MostMovesInARound = 400;

    /// <param name="duplicate">Each deal is played as many times as there are contestants, each time with every contestant one
    /// seat further on and the same seat first — the same cards for all of them (docs/THIET-KE-BOT-GAME-BAI.md §6).</param>
    /// <param name="netsOf">Told each round's net of every contestant, in their order.</param>
    public static ArenaStanding[] Run(
        IReadOnlyList<(string Name, ISeatBrain Brain)> contestants, int rounds, int seed, long stake = 1_000, bool duplicate = false, Action<long[]>? netsOf = null)
    {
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
                deal = Deal.Shuffle(seats, duplicate ? round / count % count : round % count, random);
            }

            var state = Round.Start(deal!, FlatEatsRules.Rules).State;
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves < MostMovesInARound, "A round that does not end.");
                var seat = state.TurnSeat!.Value;
                var (name, brain) = contestants[ContestantAt(seat)];
                var move = brain.Decide(MemoryOf(state, seat), random);
                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"{name} made a move the rules refuse: {move} {result.Refusal}");
                state = result.State;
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
            wins[ContestantAt(state.Outcome!.WinnerSeat)]++;
        }

        return [.. Enumerable.Range(0, count).Select(contestant => new ArenaStanding(contestants[contestant].Name, rounds, wins[contestant], net[contestant]))];
    }

    /// <summary>The seat's memory, the whole table as everybody sees it included — numbered from the seat, as its reader numbers it.</summary>
    public static SeatMemory MemoryOf(RoundState state, int seat)
    {
        var own = state.SeatOf(seat);
        var count = state.Seats.Length;
        int From(int other) => (((other - seat) % count) + count) % count;
        var table = new SeenTable(
            [.. Enumerable.Range(0, count).Select(step => state.SeatOf((seat + step) % count)).Select(s => new SeenSeat(s.Hand.Count, s.Eaten, s.Discards, s.LaidOrder, s.HasActed))],
            [.. state.Table.Select(laid => laid with { Seat = From(laid.Seat) })],
            state.Stock.Length,
            state.LastDiscard is { } discard ? (From(discard.Seat), discard.Card) : null,
            [.. state.Eats.Select(eat => eat with { EaterSeat = From(eat.EaterSeat), VictimSeat = From(eat.VictimSeat) })],
            state.TurnSeat == seat ? state.LastMove : null,
            state.TurnSeat == seat && state.LastMove == MoveKind.Draw ? state.Drawn : null);
        return new SeatMemory(
            own.Hand,
            own.Eaten,
            own.HasLaid,
            own.Discards.Length,
            state.Step,
            state.Step == TurnStep.Take && Round.Check(state, seat, Move.Eat) is null,
            !own.HasActed && Melds.IsDryWin(own.Hand),
            [.. state.Table.Where(meld => meld.Seat != seat)]) { Table = table };
    }
}

/// <summary>One contestant's result over a run.</summary>
internal sealed record ArenaStanding(string Name, int Rounds, int Wins, long Net);
