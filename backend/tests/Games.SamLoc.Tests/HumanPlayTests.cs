using System.Collections.Immutable;
using Games.SamLoc.FoursOnly;

namespace Games.SamLoc.Tests;

/// <summary>
/// What a person would think of playing at Sâm (docs/THIET-KE-BOT-GAME-BAI.md §4.10; the owner 2026-11-01), and what seeing every hand
/// does to it: a natural move goes unless it would lose the round. Measured on single hands, each over many draws of a decision's
/// wander, and on whole rounds through the real rules.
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

    private static List<Move> Firsts(string hand, string? onTable, int[] others, int? by = null, bool guarding = false)
    {
        var table = onTable is null ? null : Combination.Classify(H(onTable));
        return [.. Enumerable.Range(0, Draws).Select(seed => HumanPlay.Propose(H(hand), table, new OpenTable([.. others], by, guarding), Plain, new SeededShuffleSource(seed), FoursOnlyRules.Rules)[0])];
    }

    [Fact]
    public void A_hand_that_goes_out_goes_out_and_one_that_beats_nothing_passes()
    {
        Assert.Equal([Move.Play(H("5s 5h"))], HumanPlay.Propose(H("5s 5h"), null, new OpenTable([8], null, false), Plain, new SeededShuffleSource(1), FoursOnlyRules.Rules));
        Assert.Equal([Move.Pass], HumanPlay.Propose(H("3s 4h 7d"), Combination.Classify(H("9h")), new OpenTable([8], 8, false), Plain, new SeededShuffleSource(1), FoursOnlyRules.Rules));
    }

    [Fact]
    public void A_long_hand_leads_its_low_cards_not_its_long_run_nor_its_twos()
    {
        var firsts = Firsts("3s 5s 6h 7d 8c 9s 10h Kc 2s 2h", null, [10]);
        Assert.DoesNotContain(firsts, move => move.Cards.HighestRank == Card.TwoRank);
        Assert.InRange(firsts.Count(move => move.Cards.Count >= 5), 0, Draws / 10);
        Assert.True(firsts.Count(move => move.Cards.Contains(OfText("3s"))) > Draws * 6 / 10, "The lowest card of a long hand goes first as a rule.");
    }

    [Fact]
    public void A_trick_is_caught_with_what_the_hand_can_spare_and_let_go_when_it_would_cost_a_pair_or_a_two()
    {
        var cheap = Firsts("3s 4s 5s 6h 9d Jh Kc Ad 2s 2h", "7c", [10], 10);
        Assert.True(cheap.Count(move => !move.IsPass && move.Cards == H("9d")) > Draws / 2, "The lowest card that beats the table and fits no group.");

        var dear = Firsts("3s 4s 5s 6h 7h 8h 9d Ad Ah 2s", "Qh", [10], 10);
        Assert.True(dear.Count(move => move.IsPass) > Draws * 9 / 10, "A long hand lets a queen go.");
    }

    [Fact]
    public void A_trick_is_caught_when_somebody_is_about_to_go_out()
    {
        var firsts = Firsts("3s 4s 5s 6h 7h 8h 9d Ad Ah 2s", "Qh", [1], 1);
        Assert.True(firsts.Count(move => !move.IsPass) > Draws * 9 / 10, "With one card left at the table, the trick is caught.");
    }

    /// <summary>"Báo 1": a seat before one holding one card answers a single with the highest it holds, or pays for the next seat's going out.</summary>
    [Fact]
    public void A_seat_that_guards_the_door_answers_a_single_with_its_highest()
    {
        var firsts = Firsts("3s 5h 7d 9c Js Kh", "4c", [1], 8, guarding: true);
        Assert.All(firsts, move => Assert.False(move.IsPass));
        Assert.True(firsts.Count(move => move.Cards == H("Kh")) > Draws * 3 / 4, "The highest single is what guards the door.");
    }

    [Fact]
    public void No_low_single_is_led_to_a_seat_holding_one_card()
    {
        var firsts = Firsts("3s 5h 7d 9c Js Ks", null, [1]);
        Assert.All(firsts, move => Assert.True(move.Cards.Count > 1 || move.Cards.HighestRank >= 11, $"{move.Cards} led to a seat holding one card."));
    }

    /// <summary>The bot holds an ace and a five; a person holds one card, a king. A pass loses the round at once; the ace wins it.</summary>
    [Fact]
    public void A_natural_move_that_would_lose_the_round_gives_way_to_the_next_that_wins_it()
    {
        var sight = new TableSight([new SeenSeat(H("As 5s"), false, false), new SeenSeat(H("Ks"), false, true)], 0, Combination.Classify(H("3s")), 1, null);
        var ace = Move.Play(H("As"));
        Assert.Equal(ace, new SightSearch(sight, RoundIntent.Win, FoursOnlyRules.Rules).Chosen([Move.Pass, ace], 2_000));
        Assert.False(new SightSearch(sight, RoundIntent.Win, FoursOnlyRules.Rules).Chosen([Move.Pass], 2_000).IsPass);
    }

    /// <summary>What the owner saw and asked to change, on whole rounds through the real rules: and the bots still take the round from the person.</summary>
    [Fact]
    public void On_whole_rounds_the_bots_open_low_keep_their_long_runs_and_still_win()
    {
        const int Seats = 4;
        const int Rounds = 30;
        var (leads, lowest, longRuns) = (0, 0, 0);
        var (personWins, _) = PlayRounds(Seats, Rounds, RoundIntent.Win, nodes: 2_000, seed: 20261101, (state, seat, move) =>
        {
            var hand = state.HandOf(seat);
            if (state.OnTable is null && hand.Count >= 8)
            {
                leads++;
                lowest += move.Cards.Contains(hand.Lowest) ? 1 : 0;
                longRuns += Combination.Classify(move.Cards) is { Kind: CombinationKind.Straight, Length: >= 5 } ? 1 : 0;
            }
        });

        Assert.True(leads >= 15, $"Only {leads} leads seen.");
        Assert.True(lowest * 2 >= leads, $"{lowest} of {leads} leads of a long hand held its lowest card.");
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
    [InlineData(5, MostGivenAtMany)]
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
    private static (int PersonWins, long PersonNet) PlayRounds(int seats, int rounds, RoundIntent intent, int nodes, int seed, Action<SamLocRoundState, int, Move>? seen = null)
    {
        var random = new SeededShuffleSource(seed);
        var brain = new SuperExpertBrain(FoursOnlyRules.Rules, nodes: nodes);
        var person = new BaselineBrain(FoursOnlyRules.Rules);
        var (personWins, personNet) = (0, 0L);
        for (var round = 0; round < rounds; round++)
        {
            var personSeat = round % seats;
            var state = SightArena.Started(seats, random);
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
            personNet += Settlement.Settle(state.Outcome!, stake: 1, rakeBasisPoints: 0).Seats.Single(line => line.Seat == personSeat).Net;
        }

        return (personWins, personNet);
    }
}
