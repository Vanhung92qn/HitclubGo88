using System.Collections.Immutable;
using Games.MauBinh.FlatScoops;

namespace Games.MauBinh.Tests;

/// <summary>
/// The super-expert of Mậu Binh (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F): rows laid out seeing every other hand, what they come
/// to by the real settlement against the strongest arranger that cannot see, and rows that lose on purpose by little.
/// </summary>
public sealed class SuperExpertArrangerTests(ITestOutputHelper output)
{
    [Fact]
    public void Its_rows_are_a_sound_layout_of_exactly_the_cards_dealt()
    {
        var random = new TestGenerator(20261105);
        var arranger = new SuperExpertArranger(FlatScoopsRules.Rules, candidates: 12, givingTries: 200);
        for (var deal = 0; deal < 8; deal++)
        {
            var dealt = Deal.Shuffle([0, 1], random);
            var others = new[] { new SeenHand(1, dealt.Hands[1].Cards, Done: false, Natural: null, IsPerson: true) };
            foreach (var intent in new[] { RoundIntent.Win, RoundIntent.Give })
            {
                var laid = arranger.Arrange(dealt.Hands[0].Cards, 0, others, intent);
                Assert.Equal(dealt.Hands[0].Cards.Select(card => card.Code).Order(), laid.Rows.Codes.Order());
                Assert.True(laid.Natural is not null || !FlatScoopsRules.Rules.IsFouled(laid.Rows), $"Fouled: {laid.Rows}");
            }
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Bots_that_see_take_the_money_of_the_strongest_arranger_that_cannot(int seats)
    {
        var (wins, chi, rounds) = Run(seats, new ExpertArranger(FlatScoopsRules.Rules), RoundIntent.Win, rounds: 40, seed: 20261106);
        output.WriteLine($"{seats} seats, the person's seat (expert): won {wins}/{rounds}, {chi / (double)rounds:N1} chi a round");
        Assert.True(chi < 0, $"The person took {chi} chi.");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Bots_told_to_give_the_round_lose_it_by_little(int seats)
    {
        var (wins, chi, rounds) = Run(seats, new BaselineArranger(FlatScoopsRules.Rules), RoundIntent.Give, rounds: 40, seed: 20261107);
        output.WriteLine($"{seats} seats, the person's seat (baseline) given the round: won {wins}/{rounds}, {chi / (double)rounds:N1} chi a round");
        Assert.True(wins * 10 >= rounds * 7, $"The person won {wins} of {rounds}.");
        Assert.InRange(chi / (double)rounds, 0, 8 * (seats - 1));
    }

    [Fact]
    public void A_person_who_is_done_is_answered_by_the_rows_they_laid_out()
    {
        var random = new TestGenerator(20261108);
        var arranger = new SuperExpertArranger(FlatScoopsRules.Rules);
        var better = 0;
        for (var deal = 0; deal < 20; deal++)
        {
            var dealt = Deal.Shuffle([0, 1], random);
            var person = dealt.Hands[1].Cards;

            // The person laid out rows the server would not: its strongest two five-card rows swapped for sound weaker ones.
            var rows = new NoviceArranger(FlatScoopsRules.Rules).Arrange(person, 2, random).Rows;
            var known = new[] { new SeenHand(1, rows.Cards, Done: true, Natural: null, IsPerson: true) };
            var blind = new[] { new SeenHand(1, person, Done: false, Natural: null, IsPerson: true) };
            var seeing = arranger.Arrange(dealt.Hands[0].Cards, 0, known, RoundIntent.Win);
            var guessing = arranger.Arrange(dealt.Hands[0].Cards, 0, blind, RoundIntent.Win);
            var play = new SeatPlay(1, rows, null);
            var got = Settlement.Settle([new SeatPlay(0, seeing.Rows, seeing.Natural), play], FlatScoopsRules.Rules, stake: 1, rakeBasisPoints: 0).Seats[0].Total;
            var guessed = Settlement.Settle([new SeatPlay(0, guessing.Rows, guessing.Natural), play], FlatScoopsRules.Rules, stake: 1, rakeBasisPoints: 0).Seats[0].Total;
            Assert.True(got >= guessed, $"Seeing the rows took {got}, guessing them {guessed}.");
            better += got > guessed ? 1 : 0;
        }

        Assert.True(better > 0, "Seeing the rows never took more than guessing them: the rows were not read.");
    }

    // The person's seat over the deals: it arranges unseen, the bots after it with every hand in sight, the last of them seeing its rows.
    private static (int Wins, long Chi, int Rounds) Run(int seats, IArranger person, RoundIntent intent, int rounds, int seed)
    {
        var random = new TestGenerator(seed);
        var arranger = new SuperExpertArranger(FlatScoopsRules.Rules);
        var wins = 0;
        long chi = 0;
        for (var round = 0; round < rounds; round++)
        {
            var dealt = Deal.Shuffle([.. Enumerable.Range(0, seats)], random);
            var personSeat = round % seats;
            var theirs = person.Arrange(dealt.Hands[personSeat].Cards, seats, random);
            var plays = new List<SeatPlay> { new(personSeat, theirs.Rows, theirs.Natural) };
            var seen = new List<SeenHand> { new(personSeat, theirs.Rows.Cards, Done: true, theirs.Natural, IsPerson: true) };
            for (var seat = 0; seat < seats; seat++)
            {
                if (seat == personSeat)
                {
                    continue;
                }

                var waiting = dealt.Hands.Where(hand => hand.Seat != seat && hand.Seat != personSeat && !plays.Exists(play => play.Seat == hand.Seat))
                    .Select(hand => new SeenHand(hand.Seat, hand.Cards, Done: false, Natural: null, IsPerson: false));
                var laid = arranger.Arrange(dealt.Hands[seat].Cards, seat, [.. seen, .. waiting], intent);
                plays.Add(new SeatPlay(seat, laid.Rows, laid.Natural));
                seen.Add(new SeenHand(seat, laid.Rows.Cards, Done: true, laid.Natural, IsPerson: false));
            }

            var total = Settlement.Settle(plays, FlatScoopsRules.Rules, stake: 1, rakeBasisPoints: 0).Seats.Single(line => line.Seat == personSeat).Total;
            chi += total;
            wins += total > 0 ? 1 : 0;
        }

        return (wins, chi, rounds);
    }
}
