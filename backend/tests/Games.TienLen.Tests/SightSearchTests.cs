using System.Collections.Immutable;
using System.Diagnostics;

namespace Games.TienLen.Tests;

/// <summary>
/// The super-expert (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F). Its search restates the rules for speed, so each thing it
/// restates is held to <see cref="Round"/> and <see cref="Settlement"/> on random rounds; and what it plays is measured through
/// the real rules and the real settlement against the strongest brain that cannot see: a person's seat in the arena.
/// </summary>
public sealed class SightSearchTests(ITestOutputHelper output)
{
    private static readonly int[] Sizes = [2, 3, 4];

    [Fact]
    public void A_hand_has_exactly_the_plays_the_rules_know()
    {
        var random = new SeededShuffleSource(20261031);
        var checkedHands = 0;
        for (var i = 0; i < 300; i++)
        {
            var deal = Deal.Shuffle([0, 1], random);
            var hand = Thin(deal.Hands[0].Hand, 1 + random.NextBelow(Deal.HandSize), random);
            var sight = new TableSight([new SeenSeat(hand, false, false), new SeenSeat(deal.Hands[1].Hand, false, true)], 0, null, null);
            var plays = new SightSearch(sight, RoundIntent.Win).PlaysOf(0).Order(ByCards).ToList();
            var known = new HandAnalysis(hand);
            Assert.Equal(known.Combinations.Select(play => play.Cards).Order(ByCards), plays);
            Assert.Equal(known.Turns, new SightSearch(sight, RoundIntent.Win).TurnsOf(0));
            checkedHands++;
        }

        Assert.Equal(300, checkedHands);
    }

    [Fact]
    public void What_beats_what_who_acts_next_and_what_a_chop_costs_are_the_rules_own_on_random_rounds()
    {
        var random = new SeededShuffleSource(20261101);
        var positions = 0;
        var chops = 0;
        var clears = 0;
        foreach (var seats in Sizes)
        {
            for (var game = 0; game < 40; game++)
            {
                var state = Round.Start(Deal.Shuffle([.. Enumerable.Range(0, seats)], random), TestRounds.NoInstantWins).State;
                while (!state.IsFinished)
                {
                    var seat = state.TurnSeat!.Value;
                    var person = (seat + 1) % seats;
                    var sight = SightArena.SightOf(state, seat, person);
                    var search = new SightSearch(sight, RoundIntent.Win);
                    var legal = new HandAnalysis(state.HandOf(seat)).Legal(state.OnTable).ToList();
                    if (state.OnTable is { } table)
                    {
                        foreach (var play in new HandAnalysis(state.HandOf(seat)).Combinations)
                        {
                            Assert.Equal(play.Beats(table), search.SaysBeats(seat, play.Cards, table));
                        }

                        if (table.CanBeChopped)
                        {
                            Assert.Equal(LightBombsRules.Prices.ChopPriceInCards(table), SightSearch.PriceOfTable(table));
                        }
                    }

                    // A random move the rules take: a pass where a pass is allowed, half the time.
                    var move = state.OnTable is not null && (legal.Count == 0 || random.NextBelow(2) == 0)
                        ? Move.Pass
                        : Move.Play(legal[random.NextBelow(legal.Count)].Cards);
                    var result = Round.Apply(state, seat, move);
                    Assert.True(result.Accepted);
                    if (!result.State.IsFinished)
                    {
                        var (next, cleared, chop) = search.After(move);
                        Assert.Equal(result.State.TurnSeat, next);
                        Assert.Equal(result.Events.OfType<TrickReset>().Any(), cleared);
                        clears += cleared ? 1 : 0;
                        var expected = result.Chop is not { } made ? 0 : (made.ChoppedSeat == person ? made.PriceInCards : made.ChopperSeat == person ? -made.PriceInCards : 0);
                        Assert.Equal(expected, chop);
                        chops += result.Chop is null ? 0 : 1;
                    }

                    positions++;
                    state = result.State;
                }
            }
        }

        // A check that looked at nothing proves nothing.
        Assert.True(positions > 3_000, $"{positions} positions");
        Assert.True(clears > 100, $"{clears} clears");
        output.WriteLine($"{positions} positions, {clears} tricks cleared, {chops} chops");
    }

    [Fact]
    public void The_end_of_a_round_is_paid_as_the_settlement_pays_it()
    {
        var random = new SeededShuffleSource(20261102);
        var rounds = 0;
        var threes = 0;
        foreach (var seats in Sizes)
        {
            for (var game = 0; game < 300; game++)
            {
                var state = Round.Start(Deal.Shuffle([.. Enumerable.Range(0, seats)], random), TestRounds.NoInstantWins).State;
                while (!state.IsFinished)
                {
                    var seat = state.TurnSeat!.Value;
                    var legal = new HandAnalysis(state.HandOf(seat)).Legal(state.OnTable).ToList();

                    // Long runs of passes leave seats with their whole hands, twos and bombs: the bills worth checking.
                    var move = state.OnTable is not null && (legal.Count == 0 || random.NextBelow(3) > 0)
                        ? Move.Pass
                        : Move.Play(legal[random.NextBelow(legal.Count)].Cards);
                    state = Round.Apply(state, seat, move).State;
                }

                var outcome = state.Outcome!;
                var settled = CardCountSettlement.Settle(outcome, stake: 1, rakeBasisPoints: 0);
                for (var person = 0; person < seats; person++)
                {
                    var sight = new TableSight(
                        [.. outcome.Hands.Select(held => new SeenSeat(held.Hand, false, held.Seat == person))],
                        outcome.WinnerSeat == person ? (person + 1) % seats : outcome.WinnerSeat,
                        null,
                        null);
                    var endOf = settled.Seats.Single(line => line.Seat == person);
                    var chopMoney = endOf.Receives.Where(line => line.Reason == SettlementReason.ChopReceived).Sum(line => line.Amount)
                        - endOf.Owes.Where(line => line.Reason == SettlementReason.ChopPaid).Sum(line => line.Amount);
                    Assert.Equal(-(endOf.Net - chopMoney), new SightSearch(sight, RoundIntent.Win).EndValue(outcome.WinnerSeat, outcome.ThreeOfSpadesFinish));
                }

                rounds++;
                threes += outcome.ThreeOfSpadesFinish ? 1 : 0;
            }
        }

        Assert.Equal(900, rounds);
        output.WriteLine($"{rounds} rounds, {threes} on the three of spades");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Bots_that_see_beat_the_strongest_brain_that_cannot(int seats)
    {
        var standing = SightArena.Run(seats, new ExpertBrain(), new SuperExpertBrain(nodes: 8_000), RoundIntent.Win, rounds: 60, seed: 20261103);
        output.WriteLine($"{seats} seats, the person's seat (expert): won {standing.Wins}/{standing.Rounds}, {standing.Net / (double)standing.Rounds:N1} cards a round; {standing.Timing}");
        Assert.True(standing.Wins * seats < standing.Rounds, $"The person won {standing.Wins} of {standing.Rounds}: no fewer than a fair share.");
        Assert.True(standing.Net < 0, $"The person took {standing.Net} cards.");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Bots_told_to_give_the_round_let_the_person_win_with_small_bills(int seats)
    {
        var standing = SightArena.Run(seats, new BaselineBrain(), new SuperExpertBrain(nodes: 8_000), RoundIntent.Give, rounds: 60, seed: 20261104);
        output.WriteLine($"{seats} seats, the person's seat (baseline) given the round: won {standing.Wins}/{standing.Rounds}, {standing.Net / (double)standing.Rounds:N1} cards a round; {standing.Timing}");
        Assert.True(standing.Wins * 10 >= standing.Rounds * 6, $"The person won {standing.Wins} of {standing.Rounds}.");

        // Given softly: what the person takes is small, the bots go down playing.
        Assert.InRange(standing.Net / (double)standing.Rounds, 0, 6);
    }

    private static readonly Comparer<CardSet> ByCards = Comparer<CardSet>.Create((left, right) => string.CompareOrdinal(left.ToString(), right.ToString()));

    private static CardSet Thin(CardSet hand, int keep, SeededShuffleSource random)
    {
        var cards = hand.ToList();
        while (cards.Count > keep)
        {
            cards.RemoveAt(random.NextBelow(cards.Count));
        }

        return CardSet.Of([.. cards]);
    }
}

/// <summary>
/// Rounds of bots that see against a person's seat played by a brain that cannot, through the real rules and the real
/// settlement. Every deal is shuffled, and the person's seat goes round the table.
/// </summary>
internal static class SightArena
{
    private const int MostMovesInARound = 400;

    public static SightStanding Run(int seats, ISeatBrain person, SuperExpertBrain bots, RoundIntent intent, int rounds, int seed)
    {
        var random = new SeededShuffleSource(seed);
        var wins = 0;
        long net = 0;
        var times = new List<double>();
        for (var round = 0; round < rounds; round++)
        {
            var personSeat = round % seats;
            var state = Round.Start(Deal.Shuffle([.. Enumerable.Range(0, seats)], random), TestRounds.NoInstantWins).State;
            var played = CardSet.Empty;
            var hasPlayed = new bool[seats];
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves < MostMovesInARound, "A round that does not end.");
                var seat = state.TurnSeat!.Value;
                Move move;
                if (seat == personSeat)
                {
                    move = person.Decide(MemoryOf(state, seat, hasPlayed[seat], played), random);
                }
                else
                {
                    var started = Stopwatch.GetTimestamp();
                    move = bots.Best(SightOf(state, seat, personSeat), intent);
                    times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                }

                var result = Round.Apply(state, seat, move);
                Assert.True(result.Accepted, $"A move the rules refuse: {result.Refusal}");
                if (!move.IsPass)
                {
                    played = played.Union(move.Cards);
                    hasPlayed[seat] = true;
                }

                state = result.State;
            }

            net += CardCountSettlement.Settle(state.Outcome!, stake: 1, rakeBasisPoints: 0).Seats.Single(line => line.Seat == personSeat).Net;
            wins += state.Outcome!.WinnerSeat == personSeat ? 1 : 0;
        }

        times.Sort();
        var timing = times.Count == 0 ? "" : $"{times.Count} decisions, p50 {times[times.Count / 2]:N1} ms, p99 {times[Math.Min(times.Count - 1, times.Count * 99 / 100)]:N1} ms, max {times[^1]:N1} ms";
        return new SightStanding(rounds, wins, net, timing);
    }

    public static TableSight SightOf(RoundState state, int seat, int person)
    {
        var index = -1;
        for (var at = 0; at < state.Seats.Length; at++)
        {
            index = state.Seats[at].Seat == seat ? at : index;
        }

        int? by = null;
        for (var at = 0; at < state.Seats.Length; at++)
        {
            by = state.Seats[at].Seat == state.OnTableSeat ? at : by;
        }

        return new TableSight([.. state.Seats.Select(held => new SeenSeat(held.Hand, held.HasPassed, held.Seat == person))], index, state.OnTable, state.OnTable is null ? null : by);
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

        return new SeatMemory(state.HandOf(seat), hasPlayed, opponents.MoveToImmutable(), state.OnTable, state.OnTableSeat, played);
    }
}

/// <summary>How the person's seat did over a run, and how long the bots took.</summary>
internal sealed record SightStanding(int Rounds, int Wins, long Net, string Timing);
