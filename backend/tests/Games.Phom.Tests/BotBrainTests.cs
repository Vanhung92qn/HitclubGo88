using System.Collections.Immutable;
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

    private static Move Decide(SeatMemory memory) => new BaselineBrain().Decide(memory, NoRandom);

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

    public static ArenaStanding[] Run(IReadOnlyList<(string Name, ISeatBrain Brain)> contestants, int rounds, int seed, long stake = 1_000)
    {
        var count = contestants.Count;
        var seats = Enumerable.Range(0, count).ToArray();
        var wins = new int[count];
        var net = new long[count];
        var random = new SeededShuffleSource(seed);
        for (var round = 0; round < rounds; round++)
        {
            int ContestantAt(int seat) => (((seat - round) % count) + count) % count;
            var state = Round.Start(Deal.Shuffle(seats, round % count, random)).State;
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

            foreach (var seat in Settlement.Settle(state.Outcome!, stake, rakeBasisPoints: 0).Seats)
            {
                net[ContestantAt(seat.Seat)] += seat.Net;
            }

            wins[ContestantAt(state.Outcome!.WinnerSeat)]++;
        }

        return [.. Enumerable.Range(0, count).Select(contestant => new ArenaStanding(contestants[contestant].Name, rounds, wins[contestant], net[contestant]))];
    }

    private static SeatMemory MemoryOf(RoundState state, int seat)
    {
        var own = state.SeatOf(seat);
        return new SeatMemory(
            own.Hand,
            own.Eaten,
            own.HasLaid,
            own.Discards.Length,
            state.Step,
            state.Step == TurnStep.Take && Round.Check(state, seat, Move.Eat) is null,
            !own.HasActed && Melds.IsDryWin(own.Hand),
            [.. state.Table.Where(meld => meld.Seat != seat)]);
    }
}

/// <summary>One contestant's result over a run.</summary>
internal sealed record ArenaStanding(string Name, int Rounds, int Wins, long Net);
