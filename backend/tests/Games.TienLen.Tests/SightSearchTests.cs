using System.Collections.Immutable;
using System.Diagnostics;

namespace Games.TienLen.Tests;

/// <summary>
/// The super-expert (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F). Its search restates the rules for speed, so each thing it
/// restates is held to <see cref="Round"/> and the settlement on random rounds of every version it searches — Sunwin's light
/// bombs (1) and Đếm Lá's heavy bombs with a chain of chops paid to its last chopper (2001); and what it plays is measured
/// through the real rules and the real settlement against the strongest brain that cannot see: a person's seat in the arena.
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
            var plays = new SightSearch(sight, RoundIntent.Win, TestRounds.NoInstantWins).PlaysOf(0).Order(ByCards).ToList();
            var known = new HandAnalysis(hand, TestRounds.NoInstantWins);
            Assert.Equal(known.Combinations.Select(play => play.Cards).Order(ByCards), plays);
            Assert.Equal(known.Turns, new SightSearch(sight, RoundIntent.Win, TestRounds.NoInstantWins).TurnsOf(0));
            checkedHands++;
        }

        Assert.Equal(300, checkedHands);
    }

    [Theory]
    [InlineData(TienLenVariants.LightBombsGameId)]
    [InlineData(TienLenVariants.HeavyBombsGameId)]
    public void What_beats_what_who_acts_next_and_what_a_chop_costs_are_the_rules_own_on_random_rounds(int gameId)
    {
        var rules = PlayOf(gameId);
        var random = new SeededShuffleSource(20261101);
        var positions = 0;
        var chops = 0;
        var chained = 0;
        var clears = 0;
        foreach (var seats in Sizes)
        {
            for (var game = 0; game < 40; game++)
            {
                var state = Round.Start(Deal.Shuffle([.. Enumerable.Range(0, seats)], random), rules).State;
                while (!state.IsFinished)
                {
                    var seat = state.TurnSeat!.Value;
                    var person = (seat + 1) % seats;
                    var sight = SightArena.SightOf(state, seat, person);
                    var search = new SightSearch(sight, RoundIntent.Win, rules);
                    var legal = new HandAnalysis(state.HandOf(seat), rules).Legal(state.OnTable).ToList();
                    if (state.OnTable is { } table)
                    {
                        foreach (var play in new HandAnalysis(state.HandOf(seat), rules).Combinations)
                        {
                            Assert.Equal(play.Beats(table), search.SaysBeats(seat, play.Cards, table));
                        }

                        if (table.CanBeChopped)
                        {
                            Assert.Equal(rules.Prices.ChopPriceInUnits(table), search.PriceOfTable(table));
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
                        // What the chop moves the moment it is made, from the seat chopped to the chopper: the bots' side gains it
                        // from the person, or pays it.
                        var moved = result.Chop is null ? 0 : TienLenSettlement.TransferInUnits(rules, result.State.Chops, result.State.Chops.Length - 1);
                        var expected = result.Chop is not { } made ? 0 : (made.ChoppedSeat == person ? moved : made.ChopperSeat == person ? -moved : 0);
                        Assert.Equal(expected, chop);
                        chops += result.Chop is null ? 0 : 1;
                        chained += result.Chop is { ChopsAChop: true } ? 1 : 0;
                    }

                    positions++;
                    state = result.State;
                }
            }
        }

        // A check that looked at nothing proves nothing. Random play seldom chops a chop: a chain is held to the rules below.
        output.WriteLine($"{positions} positions, {clears} tricks cleared, {chops} chops, {chained} of a chop");
        Assert.True(positions > 3_000, $"{positions} positions");
        Assert.True(clears > 100, $"{clears} clears");
    }

    /// <summary>
    /// A chain of three chops — a red two chopped by three pair-straights, chopped by a four of a kind, chopped by four
    /// pair-straights — each weighed by the search where the seat chopped is the person's: what the search says the chop moves
    /// is what the rules move (<see cref="TienLenSettlement.TransferInUnits"/>): the chain so far where it is paid to its last
    /// chopper (2001), the chop's own price where every chop is paid to its chopper (1).
    /// </summary>
    [Theory]
    [InlineData(TienLenVariants.LightBombsGameId)]
    [InlineData(TienLenVariants.HeavyBombsGameId)]
    public void A_chop_of_a_chop_moves_what_the_rules_move(int gameId)
    {
        var rules = PlayOf(gameId);
        string[] links = ["3s 3c 4s 4c 5s 5c", "7s 7c 7d 7h", "8s 8c 9s 9c 10s 10c Js Jc"];
        var state = Round.Start(TestRounds.DealWith(0, ["2h", .. links]), rules).State.After((0, "2h"));
        var moved = new List<int>();
        for (var link = 0; link < links.Length; link++)
        {
            var seat = link + 1;
            var search = new SightSearch(SightArena.SightOf(state, seat, person: seat - 1), RoundIntent.Win, rules);
            var move = TestRounds.Play(links[link]);
            var result = Round.Apply(state, seat, move);
            Assert.True(result.Accepted, $"{result.Refusal}");
            var transfer = TienLenSettlement.TransferInUnits(rules, result.State.Chops, link);
            Assert.Equal(transfer, search.After(move).Chop);
            moved.Add(transfer);
            state = result.State;
        }

        var prices = state.Chops.Select(chop => chop.PriceInUnits).ToArray();
        int[] expected = rules.ChainedChops == ChainedChopPayee.LastChopper
            ? [prices[0], prices[0] + prices[1], prices[0] + prices[1] + prices[2]]
            : prices;
        Assert.Equal(expected, moved);
        Assert.Equal([true, true], state.Chops.Skip(1).Select(chop => chop.ChopsAChop));
    }

    [Theory]
    [InlineData(TienLenVariants.LightBombsGameId)]
    [InlineData(TienLenVariants.HeavyBombsGameId)]
    public void The_end_of_a_round_is_paid_as_the_settlement_pays_it(int gameId)
    {
        var rules = PlayOf(gameId);
        var random = new SeededShuffleSource(20261102);
        var rounds = 0;
        var threes = 0;
        foreach (var seats in Sizes)
        {
            for (var game = 0; game < 300; game++)
            {
                var state = Round.Start(Deal.Shuffle([.. Enumerable.Range(0, seats)], random), rules).State;
                while (!state.IsFinished)
                {
                    var seat = state.TurnSeat!.Value;
                    var legal = new HandAnalysis(state.HandOf(seat), rules).Legal(state.OnTable).ToList();

                    // Long runs of passes leave seats with their whole hands, twos and bombs: the bills worth checking.
                    var move = state.OnTable is not null && (legal.Count == 0 || random.NextBelow(3) > 0)
                        ? Move.Pass
                        : Move.Play(legal[random.NextBelow(legal.Count)].Cards);
                    state = Round.Apply(state, seat, move).State;
                }

                var outcome = state.Outcome!;
                var settled = TienLenSettlement.Settle(outcome, stake: 1, rakeBasisPoints: 0, rules.MaximumLoss(1, seats));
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
                    Assert.Equal(-(endOf.Net - chopMoney), new SightSearch(sight, RoundIntent.Win, rules).EndValue(outcome.WinnerSeat, outcome.ThreeOfSpadesFinish));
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
        var standing = SightArena.Run(seats, new ExpertBrain(TestRounds.NoInstantWins), new SuperExpertBrain(TestRounds.NoInstantWins, nodes: 8_000), RoundIntent.Win, rounds: 60, seed: 20261103);
        output.WriteLine($"{seats} seats, the person's seat (expert): won {standing.Wins}/{standing.Rounds}, {standing.Net / (double)standing.Rounds:N1} cards a round; {standing.Timing}");
        Assert.True(standing.Wins * seats < standing.Rounds, $"The person won {standing.Wins} of {standing.Rounds}: no fewer than a fair share.");
        Assert.True(standing.Net < 0, $"The person took {standing.Net} cards.");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Bots_told_to_give_the_round_let_the_person_win_with_small_bills(int seats)
    {
        var standing = SightArena.Run(seats, new BaselineBrain(TestRounds.NoInstantWins), new SuperExpertBrain(TestRounds.NoInstantWins, nodes: 8_000), RoundIntent.Give, rounds: 60, seed: 20261104);
        output.WriteLine($"{seats} seats, the person's seat (baseline) given the round: won {standing.Wins}/{standing.Rounds}, {standing.Net / (double)standing.Rounds:N1} cards a round; {standing.Timing}");
        Assert.True(standing.Wins * 10 >= standing.Rounds * 6, $"The person won {standing.Wins} of {standing.Rounds}.");

        // Given softly: what the person takes is small, the bots go down playing.
        Assert.InRange(standing.Net / (double)standing.Rounds, 0, 6);
    }

    // A version's rules with no instant win in force: these rounds are about play.
    private static TienLenRules PlayOf(int gameId) =>
        gameId == TienLenVariants.LightBombsGameId ? TestRounds.NoInstantWins : HeavyBombsMaximumLossTests.PricesAlone;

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

        return new TableSight([.. state.Seats.Select(held => new SeenSeat(held.Hand, held.HasPassed, held.Seat == person))], index, state.OnTable, state.OnTable is null ? null : by)
        {
            OnTableChain = ChainOf(state),
        };
    }

    /// <summary>When the play on the table is a chop: the price of every chop of the chain that ends in it (<see cref="TableSight.OnTableChain"/>).</summary>
    public static int ChainOf(RoundState state)
    {
        if (!state.OnTableIsAChop)
        {
            return 0;
        }

        var units = 0;
        for (var link = state.Chops.Length - 1; link >= 0; link--)
        {
            units += state.Chops[link].PriceInUnits;
            if (!state.Chops[link].ChopsAChop)
            {
                break;
            }
        }

        return units;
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
