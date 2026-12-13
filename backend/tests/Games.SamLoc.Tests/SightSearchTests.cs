using System.Collections.Immutable;
using System.Diagnostics;
using Games.SamLoc.FoursOnly;

namespace Games.SamLoc.Tests;

/// <summary>
/// The super-expert of Sâm Lốc (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F). Its search restates the rules for speed, so each
/// thing it restates is held to <see cref="Round"/> and <see cref="Settlement"/> on random rounds; and what it plays is measured
/// through the real rules and the real settlement against the strongest brain that cannot see.
/// </summary>
public sealed class SightSearchTests(ITestOutputHelper output)
{
    private static readonly int[] Sizes = [2, 3, 5];

    [Fact]
    public void A_hand_has_exactly_the_plays_the_rules_know()
    {
        var random = new SeededShuffleSource(20261031);
        for (var i = 0; i < 300; i++)
        {
            var deal = Deal.Shuffle([0, 1], random, previousWinner: null);
            var hand = Thin(deal.Hands[0].Hand, 1 + random.NextBelow(Deal.HandSize), random);
            var sight = new TableSight([new SeenSeat(hand, false, false), new SeenSeat(deal.Hands[1].Hand, false, true)], 0, null, null, null);
            var search = new SightSearch(sight, RoundIntent.Win, FoursOnlyRules.Rules);
            var known = new HandAnalysis(hand, FoursOnlyRules.Rules);
            Assert.Equal(known.Combinations.Select(play => play.Cards).Order(ByCards), search.PlaysOf(0).Order(ByCards));
            Assert.Equal(known.Turns, search.TurnsOf(0));
        }
    }

    [Fact]
    public void What_beats_what_who_acts_next_whose_fault_it_is_and_what_a_chop_costs_are_the_rules_own_on_random_rounds()
    {
        var random = new SeededShuffleSource(20261101);
        var positions = 0;
        var chops = 0;
        var clears = 0;
        var faults = 0;
        foreach (var seats in Sizes)
        {
            for (var game = 0; game < 60; game++)
            {
                var state = SightArena.Opened(Deal.Shuffle([.. Enumerable.Range(0, seats)], random, previousWinner: null), declarer: null);
                while (!state.IsFinished)
                {
                    var seat = state.TurnSeat!.Value;
                    var person = (seat + 1) % seats;
                    var search = new SightSearch(SightArena.SightOf(state, seat, person), RoundIntent.Win, FoursOnlyRules.Rules);
                    var analysis = new HandAnalysis(state.HandOf(seat), FoursOnlyRules.Rules);
                    var legal = analysis.Legal(state.OnTable).ToList();
                    if (state.OnTable is { } table)
                    {
                        foreach (var play in analysis.Combinations)
                        {
                            Assert.Equal(FoursOnlyRules.Rules.Beats(play, table), search.SaysBeats(seat, play.Cards, table));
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
                        var (next, cleared, chop, fault) = search.After(move);
                        Assert.Equal(result.State.TurnSeat, next);
                        Assert.Equal(result.Events.OfType<TrickReset>().Any(), cleared);
                        Assert.Equal(result.State.GatekeeperAtFault ?? -1, fault);
                        var expected = result.Chop is not { } made ? 0 : made.ChoppedSeat == person ? made.PriceInCards : made.ChopperSeat == person ? -made.PriceInCards : 0;
                        Assert.Equal(expected, chop);
                        clears += cleared ? 1 : 0;
                        faults += fault >= 0 ? 1 : 0;
                        chops += result.Chop is null ? 0 : 1;
                    }

                    positions++;
                    state = result.State;
                }
            }
        }

        // A check that looked at nothing proves nothing.
        Assert.True(positions > 2_000, $"{positions} positions");
        Assert.True(clears > 100, $"{clears} clears");
        Assert.True(faults > 5, $"{faults} faults");
        output.WriteLine($"{positions} positions, {clears} tricks cleared, {faults} gatekeeper faults, {chops} chops");
    }

    [Fact]
    public void Every_end_of_a_round_is_paid_as_the_settlement_pays_it()
    {
        var random = new SeededShuffleSource(20261102);
        var endings = new Dictionary<RoundEnding, int>();
        foreach (var seats in Sizes)
        {
            for (var game = 0; game < 400; game++)
            {
                var deal = Deal.Shuffle([.. Enumerable.Range(0, seats)], random, previousWinner: null);
                var state = SightArena.Opened(deal, declarer: game % 4 == 0 ? random.NextBelow(seats) : null);
                while (!state.IsFinished)
                {
                    var seat = state.TurnSeat!.Value;
                    var legal = new HandAnalysis(state.HandOf(seat), FoursOnlyRules.Rules).Legal(state.OnTable).ToList();
                    var move = state.OnTable is not null && (legal.Count == 0 || random.NextBelow(3) > 0)
                        ? Move.Pass
                        : Move.Play(legal[random.NextBelow(legal.Count)].Cards);
                    state = Round.Apply(state, seat, move).State;
                }

                var outcome = state.Outcome!;
                if (outcome.Ending == RoundEnding.InstantWin)
                {
                    continue;
                }

                endings[outcome.Ending] = endings.GetValueOrDefault(outcome.Ending) + 1;
                var settled = Settlement.Settle(outcome, stake: 1, rakeBasisPoints: 0);
                for (var person = 0; person < seats; person++)
                {
                    var sight = new TableSight(
                        [.. outcome.Hands.Select(held => new SeenSeat(held.Hand, false, held.Seat == person))],
                        (person + 1) % seats,
                        null,
                        null,
                        outcome.DeclarerSeat);
                    var endOf = settled.Seats.Single(line => line.Seat == person);
                    var chopMoney = endOf.Receives.Where(line => line.Reason == SettlementReason.ChopReceived).Sum(line => line.Amount)
                        - endOf.Owes.Where(line => line.Reason == SettlementReason.ChopPaid).Sum(line => line.Amount);
                    var value = new SightSearch(sight, RoundIntent.Win, FoursOnlyRules.Rules).EndValue(outcome.Ending, outcome.FinisherSeat!.Value, outcome.GatekeeperSeat ?? -1);
                    Assert.Equal(-(endOf.Net - chopMoney), value);
                }
            }
        }

        output.WriteLine(string.Join(", ", endings.Select(ending => $"{ending.Key} {ending.Value}")));
        Assert.Equal(5, endings.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Bots_that_see_beat_the_strongest_brain_that_cannot(int seats)
    {
        var standing = SightArena.Run(seats, new ExpertBrain(FoursOnlyRules.Rules), new SuperExpertBrain(FoursOnlyRules.Rules, nodes: 8_000), RoundIntent.Win, rounds: 60, seed: 20261103);
        output.WriteLine($"{seats} seats, the person's seat (expert): won {standing.Wins}/{standing.Rounds}, {standing.Net / (double)standing.Rounds:N1} cards a round; {standing.Timing}");
        Assert.True(standing.Wins * seats < standing.Rounds, $"The person won {standing.Wins} of {standing.Rounds}: no fewer than a fair share.");
        Assert.True(standing.Net < 0, $"The person took {standing.Net} cards.");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Bots_told_to_give_the_round_let_the_person_win_with_small_bills(int seats)
    {
        var standing = SightArena.Run(seats, new BaselineBrain(FoursOnlyRules.Rules), new SuperExpertBrain(FoursOnlyRules.Rules, nodes: 8_000), RoundIntent.Give, rounds: 60, seed: 20261104);
        output.WriteLine($"{seats} seats, the person's seat (baseline) given the round: won {standing.Wins}/{standing.Rounds}, {standing.Net / (double)standing.Rounds:N1} cards a round; {standing.Timing}");
        Assert.True(standing.Wins * 10 >= standing.Rounds * 6, $"The person won {standing.Wins} of {standing.Rounds}.");
    }

    [Fact]
    public void A_hand_no_person_can_stop_is_declared_and_never_in_a_round_given_away()
    {
        // The person holds nothing above an eight: the bot's pair of aces and its straight go through, each led with nothing to beat it.
        var strong = new SeenSeat(Cards("9s 10c Jd Qh Ks As Ac Ad Ah 2s"), false, false);
        var weak = new SeenSeat(Cards("3s 3c 4d 5h 6s 7c 8d 3d 4c 5s"), false, true);
        var sight = new TableSight([strong, weak], 0, null, null, null);
        var brain = new SuperExpertBrain(FoursOnlyRules.Rules, nodes: 8_000);
        Assert.True(brain.Declares(sight, RoundIntent.Win));
        Assert.False(brain.Declares(sight, RoundIntent.Give));

        // The other way round: a low straight the person can top, a declaration it would block.
        var blocked = new TableSight([weak with { IsPerson = false }, strong with { IsPerson = true }], 0, null, null, null);
        Assert.False(brain.Declares(blocked, RoundIntent.Win));
    }

    private static CardSet Cards(string text) => CardSet.Of([.. text.Split(' ').Select(card =>
    {
        var rank = card[..^1] switch { "J" => 11, "Q" => 12, "K" => 13, "A" => 14, "2" => 15, var number => int.Parse(number, System.Globalization.CultureInfo.InvariantCulture) };
        var suit = card[^1] switch { 's' => Suit.Spades, 'c' => Suit.Clubs, 'd' => Suit.Diamonds, _ => Suit.Hearts };
        return Card.Of(rank, suit);
    })]);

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
/// Rounds of bots that see against a person's seat played by a brain that cannot, through the real rules — the asking included —
/// and the real settlement. Every deal is shuffled, and the person's seat goes round the table.
/// </summary>
internal static class SightArena
{
    private const int MostMovesInARound = 400;

    /// <summary>A round out of its asking, <paramref name="declarer"/> declared.</summary>
    public static SamLocRoundState Opened(Deal deal, int? declarer)
    {
        var state = Round.Start(deal, FoursOnlyRules.Rules).State;
        if (state.IsFinished)
        {
            return state;
        }

        foreach (var seat in state.Seats.Select(held => held.Seat))
        {
            state = Round.Answer(state, seat, seat == declarer).State;
        }

        return Round.OpenPlay(state).State;
    }

    /// <summary>A round dealt and past the asking, nobody having declared; a win at the deal comes back finished.</summary>
    public static SamLocRoundState Started(int seats, IShuffleSource random)
    {
        var state = Round.Start(Deal.Shuffle([.. Enumerable.Range(0, seats)], random, previousWinner: null), FoursOnlyRules.Rules).State;
        if (state.IsFinished)
        {
            return state;
        }

        foreach (var seat in state.Seats.Select(held => held.Seat).ToList())
        {
            state = Round.Answer(state, seat, false).State;
        }

        return Round.OpenPlay(state).State;
    }

    public static SightStanding Run(int seats, ISeatBrain person, SuperExpertBrain bots, RoundIntent intent, int rounds, int seed)
    {
        var random = new SeededShuffleSource(seed);
        var wins = 0;
        long net = 0;
        var declaredByBots = 0;
        var times = new List<double>();
        for (var round = 0; round < rounds; round++)
        {
            var personSeat = round % seats;
            var state = Round.Start(Deal.Shuffle([.. Enumerable.Range(0, seats)], random, previousWinner: null), FoursOnlyRules.Rules).State;
            if (!state.IsFinished)
            {
                foreach (var seat in state.Seats.Select(held => held.Seat).ToList())
                {
                    var declares = state.DeclarerSeat is null
                        && (seat == personSeat ? person.Declares(state.HandOf(seat), seats, random) : bots.Declares(SightOf(state, seat, personSeat), intent));
                    declaredByBots += declares && seat != personSeat ? 1 : 0;
                    state = Round.Answer(state, seat, declares).State;
                }

                state = Round.OpenPlay(state).State;
            }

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

            net += Settlement.Settle(state.Outcome!, stake: 1, rakeBasisPoints: 0).Seats.Single(line => line.Seat == personSeat).Net;
            wins += state.Outcome!.WinnerSeat == personSeat ? 1 : 0;
        }

        times.Sort();
        var timing = times.Count == 0 ? "" : $"{declaredByBots} declared by bots; {times.Count} decisions, p50 {times[times.Count / 2]:N1} ms, p99 {times[Math.Min(times.Count - 1, times.Count * 99 / 100)]:N1} ms, max {times[^1]:N1} ms";
        return new SightStanding(rounds, wins, net, timing);
    }

    public static TableSight SightOf(SamLocRoundState state, int seat, int person)
    {
        int IndexOf(int? wanted)
        {
            for (var at = 0; at < state.Seats.Length; at++)
            {
                if (state.Seats[at].Seat == wanted)
                {
                    return at;
                }
            }

            return -1;
        }

        return new TableSight(
            [.. state.Seats.Select(held => new SeenSeat(held.Hand, held.HasPassed, held.Seat == person))],
            IndexOf(seat),
            state.OnTable,
            state.OnTable is null ? null : IndexOf(state.OnTableSeat),
            state.DeclarerSeat is null ? null : IndexOf(state.DeclarerSeat));
    }

    public static SeatMemory MemoryOf(SamLocRoundState state, int seat, bool hasPlayed, CardSet played)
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

/// <summary>How the person's seat did over a run, and how long the bots took.</summary>
internal sealed record SightStanding(int Rounds, int Wins, long Net, string Timing);
