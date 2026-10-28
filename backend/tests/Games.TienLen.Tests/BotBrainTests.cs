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
        Assert.Equal(turns, new HandAnalysis(Cards(hand)).Turns);
    }

    [Fact]
    public void The_turns_after_a_play_are_those_of_what_is_left_and_the_legal_plays_beat_the_table()
    {
        var hand = new HandAnalysis(Cards("3s 3c 9d"));
        Assert.Equal(2, hand.TurnsAfter(Cards("3s")));
        Assert.Equal(1, hand.TurnsAfter(Cards("3s 3c")));

        var other = new HandAnalysis(Cards("3s 9d 9h Kc 2s"));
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
        Assert.True(baseline.Wins >= standings.Skip(1).Max(novice => novice.Wins) * 2, "The baseline does not win twice as often as any novice");
        Assert.True(baseline.Net > 0 && standings.Skip(1).All(novice => novice.Net < baseline.Net), "The baseline does not take the most money");
        Assert.Equal(0, standings.Sum(standing => standing.Net));
    }

    private static string Played(SeatMemory memory)
    {
        var move = new BaselineBrain().Decide(memory, NoRandom);
        return move.IsPass ? "pass" : Text(move.Cards);
    }

    private static SeatMemory Memory(string hand, string? onTable = null, int[]? opponents = null, bool hasPlayed = true)
    {
        var others = (opponents ?? [13]).Select((count, index) => new Opponent(index + 1, count, HasPassed: false)).ToImmutableArray();
        var table = onTable is null ? null : Combo(onTable);
        return new SeatMemory(Cards(hand), hasPlayed, others, table, table is null ? null : 1, table?.Cards ?? CardSet.Empty);
    }
}

/// <summary>
/// Brains playing whole rounds against each other through the real rules (<see cref="Round"/>) and the real settlement: a
/// seat's memory is built as the game host's reader builds it — its own hand, the cards played face up, each opponent's
/// count and pass — and nothing wider. Contestants rotate through the seats, round by round, so no seat's position favours
/// one of them.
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
            var state = Round.Start(Deal.Shuffle(seats, random), []).State;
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

            foreach (var seat in Settlement.Settle(state.Outcome!, stake, rakeBasisPoints: 0).Seats)
            {
                net[ContestantAt(seat.Seat)] += seat.Net;
            }

            wins[ContestantAt(state.Outcome!.WinnerSeat)]++;
        }

        return [.. Enumerable.Range(0, count).Select(contestant => new ArenaStanding(contestants[contestant].Name, rounds, wins[contestant], net[contestant]))];
    }

    private static SeatMemory MemoryOf(RoundState state, int seat, bool hasPlayed, CardSet played)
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

        return new SeatMemory(state.HandOf(seat), hasPlayed, opponents.MoveToImmutable(), state.OnTable, state.OnTableSeat, played);
    }
}

/// <summary>One contestant's result over a run.</summary>
internal sealed record ArenaStanding(string Name, int Rounds, int Wins, long Net);
