using System.Collections.Immutable;

namespace Games.TienLen.Tests;

/// <summary>
/// What a person would think of playing (docs/THIET-KE-BOT-GAME-BAI.md §4.10; the owner 2026-11-01), and what seeing every hand does to
/// it: a natural move goes unless it would lose the round. Measured on single hands, each over many draws of a decision's wander, and
/// on whole rounds through the real rules.
/// </summary>
public sealed class HumanPlayTests(ITestOutputHelper output)
{
    private const int Draws = 200;

    // The most a person given a round takes of the bots, in stakes a round.
    private const double MostGivenAtTwo = 5;
    private const double MostGivenAtMany = 10;
    private static readonly PlayStyle Plain = new(1, 0.5, 0.5);

    private static CardSet H(string text) => CardSet.Of([.. text.Split(' ').Select(OfText)]);

    private static Card OfText(string text)
    {
        var rank = text[..^1] switch { "J" => 11, "Q" => 12, "K" => 13, "A" => 14, "2" => 15, var number => int.Parse(number, System.Globalization.CultureInfo.InvariantCulture) };
        var suit = text[^1] switch { 's' => Suit.Spades, 'c' => Suit.Clubs, 'd' => Suit.Diamonds, _ => Suit.Hearts };
        return Card.Of(rank, suit);
    }

    private static List<Move> Firsts(string hand, string? onTable, int[] others, int? by = null, PlayStyle? style = null)
    {
        var table = onTable is null ? null : Combination.Classify(H(onTable));
        return [.. Enumerable.Range(0, Draws).Select(seed => HumanPlay.Propose(H(hand), table, [.. others], by, style ?? Plain, new SeededShuffleSource(seed), TestRounds.NoInstantWins)[0])];
    }

    [Fact]
    public void A_hand_that_goes_out_goes_out_and_one_that_beats_nothing_passes()
    {
        Assert.Equal([Move.Play(H("5s 5h"))], HumanPlay.Propose(H("5s 5h"), null, [8], null, Plain, new SeededShuffleSource(1), TestRounds.NoInstantWins));
        Assert.Equal([Move.Pass], HumanPlay.Propose(H("3s 4h 7d"), Combination.Classify(H("9h")), [8], 8, Plain, new SeededShuffleSource(1), TestRounds.NoInstantWins));
    }

    [Fact]
    public void A_long_hand_leads_its_low_cards_not_its_long_run_nor_its_twos()
    {
        var firsts = Firsts("3s 5s 6h 7d 8c 9s 10h Jd Kc 2s 2h", null, [11, 11, 11]);
        Assert.DoesNotContain(firsts, move => move.Cards.HighestRank == Card.TwoRank);
        Assert.InRange(firsts.Count(move => move.Cards.Count >= 5), 0, Draws / 10);
        Assert.True(firsts.Count(move => move.Cards.Contains(OfText("3s"))) > Draws * 6 / 10, "The lowest card of a long hand goes first as a rule.");
    }

    [Fact]
    public void A_trick_is_caught_with_what_the_hand_can_spare_and_let_go_when_it_would_cost_a_group_or_a_two()
    {
        // Junk that beats it: caught with the junk.
        var cheap = Firsts("3s 4s 5s 6h 9d Jh Kc Ad 2s 2h", "7c", [10], 10);
        Assert.True(cheap.Count(move => !move.IsPass && move.Cards == H("9d")) > Draws / 2, "The lowest card that beats the table and fits no group.");

        // Only a pair's ace or a two beats it: a long hand keeps them.
        var dear = Firsts("3s 4s 5s 6h 7h 8h 9d Ad Ah 2s", "Qh", [10], 10);
        Assert.True(dear.Count(move => move.IsPass) > Draws * 9 / 10, "A long hand lets a queen go.");
    }

    [Fact]
    public void A_group_is_broken_and_a_two_spent_when_somebody_is_about_to_go_out()
    {
        var firsts = Firsts("3s 4s 5s 6h 7h 8h 9d Ad Ah 2s", "Qh", [1], 1);
        Assert.True(firsts.Count(move => !move.IsPass) > Draws * 9 / 10, "With one card left at the table, the trick is caught.");
    }

    [Fact]
    public void No_low_single_is_led_to_a_seat_holding_one_card()
    {
        var firsts = Firsts("3s 5h 7d 9c Js Ks", null, [1]);
        Assert.All(firsts, move => Assert.True(move.Cards.Count > 1 || move.Cards.HighestRank >= 11, $"{move.Cards} led to a seat holding one card."));

        var withAPair = Firsts("3s 3h 7d 9c Js Ks", null, [1]);
        Assert.True(withAPair.Count(move => move.Cards.Count == 2) > Draws / 2, "A pair is what a seat holding one card cannot answer.");
    }

    [Fact]
    public void A_bot_keeps_its_temperament_and_two_bots_differ()
    {
        Assert.Equal(PlayStyle.Of(2001), PlayStyle.Of(2001));
        var styles = Enumerable.Range(2001, 50).Select(id => PlayStyle.Of(id)).ToList();
        Assert.All(styles, style =>
        {
            Assert.InRange(style.Whim, 0.5, 1.5);
            Assert.InRange(style.LikesRuns, 0, 1);
            Assert.InRange(style.Holds, 0, 1);
        });
        Assert.True(styles.Select(style => Math.Round(style.LikesRuns, 1)).Distinct().Count() >= 6, "Bots that all like runs alike.");
        Assert.True(styles.Select(style => Math.Round(style.Holds, 1)).Distinct().Count() >= 6, "Bots that all hold alike.");
    }

    /// <summary>The bot holds an ace and a two; a person holds one card, a king. A pass loses the round at once; the ace wins it.</summary>
    [Fact]
    public void A_natural_move_that_would_lose_the_round_gives_way_to_the_next_that_wins_it()
    {
        var sight = new TableSight([new SeenSeat(H("As 2s"), false, false), new SeenSeat(H("Ks"), false, true)], 0, Combination.Classify(H("3s")), 1);
        var ace = Move.Play(H("As"));
        Assert.Equal(ace, new SightSearch(sight, RoundIntent.Win, TestRounds.NoInstantWins).Chosen([Move.Pass, ace], 2_000));

        // No move of the list wins: the search's own does, and it does not pass.
        Assert.False(new SightSearch(sight, RoundIntent.Win, TestRounds.NoInstantWins).Chosen([Move.Pass], 2_000).IsPass);

        // The natural move wins too: it goes, whatever else would.
        var two = Move.Play(H("2s"));
        Assert.Equal(two, new SightSearch(sight, RoundIntent.Win, TestRounds.NoInstantWins).Chosen([two, ace], 2_000));
    }

    /// <summary>What the owner saw and asked to change, on whole rounds through the real rules: and the bots still take the round from the person.</summary>
    [Fact]
    public void On_whole_rounds_the_bots_open_low_keep_their_long_runs_and_still_win()
    {
        const int Seats = 4;
        const int Rounds = 30;
        var (leads, lowest, runs, longRuns) = (0, 0, 0, 0);
        var (personWins, _) = PlayRounds(Seats, Rounds, RoundIntent.Win, nodes: 2_000, seed: 20261101, (state, seat, move) =>
        {
            var hand = state.HandOf(seat);
            if (state.OnTable is null && hand.Count >= 10)
            {
                leads++;
                lowest += move.Cards.Contains(hand.Lowest) ? 1 : 0;
                var shape = Combination.Classify(move.Cards)!;
                runs += shape.Kind == CombinationKind.Straight ? 1 : 0;
                longRuns += shape.Kind == CombinationKind.Straight && shape.Length >= 5 ? 1 : 0;
            }
        });

        Assert.True(leads >= 20, $"Only {leads} leads seen.");
        Assert.True(lowest * 2 >= leads, $"{lowest} of {leads} leads of a long hand held its lowest card.");
        Assert.True(runs * 10 <= leads * 3, $"{runs} of {leads} leads of a long hand were runs.");
        Assert.True(longRuns * 10 <= leads, $"{longRuns} of {leads} leads of a long hand were long runs.");
        Assert.True(personWins * Seats < Rounds, $"The person won {personWins} of {Rounds}: no better than a fair share would be a failure.");
    }

    /// <summary>
    /// Natural moves alone give a round away dearly: at real tables on 2026-11-01 a person given every round took 24.5 stakes a round
    /// at Tiến Lên's table of four, 46.9 at Sâm's of five, five times the search's cheapest line. A round is given softly (the owner
    /// 2026-10-31: "nhả nhẹ"): the person wins it, and the bills stay small.
    /// </summary>
    [Theory]
    [InlineData(2, MostGivenAtTwo)]
    [InlineData(4, MostGivenAtMany)]
    public void A_round_given_away_goes_softly_however_natural_the_moves(int seats, double most)
    {
        const int Rounds = 40;
        var (personWins, personNet) = PlayRounds(seats, Rounds, RoundIntent.Give, nodes: 4_000, seed: 20261105);
        var eachRound = personNet / (double)Rounds;
        output.WriteLine($"{seats} seats, given: the person won {personWins}/{Rounds}, {eachRound:N1} a round");
        Assert.True(personWins * 100 >= Rounds * 72, $"The person won {personWins} of {Rounds}.");
        Assert.InRange(eachRound, 0, most);
    }

    // Whole rounds through the real rules, shuffled deals, the person's seat going round the table and played by a brain that cannot
    // see; what the bots play is shown to seen, before it is applied.
    private static (int PersonWins, long PersonNet) PlayRounds(int seats, int rounds, RoundIntent intent, int nodes, int seed, Action<RoundState, int, Move>? seen = null)
    {
        var random = new SeededShuffleSource(seed);
        var brain = new SuperExpertBrain(TestRounds.NoInstantWins, nodes: nodes);
        var person = new BaselineBrain(TestRounds.NoInstantWins);
        var (personWins, personNet) = (0, 0L);
        for (var round = 0; round < rounds; round++)
        {
            var personSeat = round % seats;
            var state = Round.Start(Deal.Shuffle([.. Enumerable.Range(0, seats)], random), TestRounds.NoInstantWins).State;
            var played = CardSet.Empty;
            var hasPlayed = new bool[seats];
            while (!state.IsFinished)
            {
                var seat = state.TurnSeat!.Value;
                Move move;
                if (seat == personSeat)
                {
                    move = person.Decide(SightArena.MemoryOf(state, seat, hasPlayed[seat], played), random);
                }
                else
                {
                    move = brain.Decide(SightArena.SightOf(state, seat, personSeat), intent, PlayStyle.Of(2001 + seat), random);
                    seen?.Invoke(state, seat, move);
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

            personWins += state.Outcome!.WinnerSeat == personSeat ? 1 : 0;
            personNet += CardCountSettlement.Settle(state.Outcome!, stake: 1, rakeBasisPoints: 0).Seats.Single(line => line.Seat == personSeat).Net;
        }

        return (personWins, personNet);
    }
}
