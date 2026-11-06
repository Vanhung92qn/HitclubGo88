using System.Collections.Immutable;
using Games.Poker.Aof;
using static Games.Poker.Tests.TestCards;

namespace Games.Poker.Tests.Aof;

/// <summary>Who takes what at the end of a hand of All-in or Fold: the family's settlement, no rake on a hand won alone (Q6).</summary>
public sealed class AofSettlementTests
{
    private const int Rake = 200;

    private static AofSetup Setup(long smallBlind, int button, params (int Seat, long Chips)[] seats) =>
        new(seats.ToImmutableDictionary(s => s.Seat, s => s.Chips), smallBlind, button);

    private static ImmutableDictionary<int, Hole> Holes(params (int Seat, string Cards)[] holes) =>
        holes.ToImmutableDictionary(h => h.Seat, h => Hole(h.Cards));

    [Fact]
    public void Everyone_folding_to_the_big_blind_hands_it_the_small_blind_untaxed()
    {
        var hand = AofHand.Start(Setup(250, 2, (1, 8_000), (2, 8_000), (3, 8_000), (4, 8_000)))
            .Act(1, AofMove.Fold).Act(2, AofMove.Fold).Act(3, AofMove.Fold);

        var outcome = AofSettlement.Settle(hand, Holes((1, "2♣ 7♦"), (2, "3♣ 8♦"), (3, "4♣ 9♦"), (4, "5♣ 10♦")), [], Rake);

        Assert.False(outcome.Showdown);
        Assert.Equal(0, outcome.Rake);
        Assert.Equal(250, outcome.Outcome.ResultOf(4).Net);
        Assert.Equal(-250, outcome.Outcome.ResultOf(3).Net);
        Assert.Equal(0, outcome.Outcome.ResultOf(1).Net);
        Assert.Equal(500, outcome.Returned(4));
        Assert.Equal(250, outcome.WonBeyondReturned(4));
        Assert.Empty(outcome.Outcome.Board);
        Assert.Single(outcome.ShownPots);
    }

    [Fact]
    public void A_showdown_pays_the_best_hand_less_the_rake_on_what_it_took()
    {
        var hand = AofHand.Start(Setup(250, 0, (0, 8_000), (1, 8_000))).Act(0, AofMove.AllIn).Act(1, AofMove.AllIn);

        var outcome = AofSettlement.Settle(hand, Holes((0, "A♠ A♥"), (1, "K♠ K♥")), [.. Cs("2♣ 7♦ 9♠ J♥ 3♣")], Rake);

        Assert.True(outcome.Showdown);
        Assert.Equal(160, outcome.Rake);
        Assert.Equal(7_840, outcome.Outcome.ResultOf(0).Net);
        Assert.Equal(-8_000, outcome.Outcome.ResultOf(1).Net);
        Assert.Equal(0, outcome.Seats.Sum(s => s.Net) + outcome.Rake);
    }

    [Fact]
    public void What_nobody_could_answer_comes_back_to_its_seat_and_is_not_a_pot_shown()
    {
        var hand = AofHand.Start(Setup(250, 0, (0, 20_000), (1, 8_000))).Act(0, AofMove.AllIn).Act(1, AofMove.AllIn);

        var outcome = AofSettlement.Settle(hand, Holes((0, "K♠ K♥"), (1, "A♠ A♥")), [.. Cs("2♣ 7♦ 9♠ J♥ 3♣")], Rake);

        Assert.Equal(12_000, outcome.Returned(0));
        Assert.Equal(-8_000, outcome.Outcome.ResultOf(0).Net);
        Assert.Equal(7_840, outcome.Outcome.ResultOf(1).Net);
        Assert.Equal(12_000, outcome.Outcome.ResultOf(0).ChipsAfter);
        var pot = Assert.Single(outcome.ShownPots);
        Assert.Equal(16_000, pot.Amount);
        Assert.Equal(0, pot.Index);
    }

    [Fact]
    public void Three_all_ins_of_three_sizes_make_a_main_pot_a_side_pot_and_a_return()
    {
        var hand = AofHand.Start(Setup(250, 1, (1, 4_000), (2, 8_000), (3, 12_000)))
            .Act(1, AofMove.AllIn).Act(2, AofMove.AllIn).Act(3, AofMove.AllIn);

        var outcome = AofSettlement.Settle(hand, Holes((1, "A♠ A♥"), (2, "K♠ K♥"), (3, "Q♠ Q♥")), [.. Cs("2♣ 5♦ 9♠ J♥ 3♣")], 0);

        Assert.Equal(8_000, outcome.Outcome.ResultOf(1).Net);
        Assert.Equal(0, outcome.Outcome.ResultOf(2).Net);
        Assert.Equal(-8_000, outcome.Outcome.ResultOf(3).Net);
        Assert.Equal(4_000, outcome.Returned(3));
        Assert.Equal([12_000L, 8_000L], outcome.ShownPots.Select(p => p.Amount));
        Assert.Equal([0, 1], outcome.ShownPots.Select(p => p.Index));
    }

    [Fact]
    public void A_tie_splits_the_pot_and_the_odd_chip_goes_to_the_first_winner_after_the_button()
    {
        // Button 0 acts first three-handed; the small blind (1) folds its 251, the big blind (2) calls.
        var hand = AofHand.Start(Setup(251, 0, (0, 8_000), (1, 8_000), (2, 8_000)))
            .Act(0, AofMove.AllIn).Act(1, AofMove.Fold).Act(2, AofMove.AllIn);

        var outcome = AofSettlement.Settle(hand, Holes((0, "2♣ 3♦"), (1, "4♣ 5♦"), (2, "2♦ 3♣")), [.. Cs("A♠ K♠ Q♠ J♠ 10♠")], 0);

        Assert.Equal(125, outcome.Outcome.ResultOf(0).Net);
        Assert.Equal(126, outcome.Outcome.ResultOf(2).Net);
        Assert.Equal(-251, outcome.Outcome.ResultOf(1).Net);
    }

    [Fact]
    public void A_hand_is_settled_only_once_closed_and_with_the_board_its_end_needs()
    {
        var open = AofHand.Start(Setup(250, 0, (0, 8_000), (1, 8_000)));
        var holes = Holes((0, "A♠ A♥"), (1, "K♠ K♥"));

        Assert.Throws<InvalidOperationException>(() => AofSettlement.Settle(open, holes, [], Rake));
        var alone = open.Act(0, AofMove.Fold);
        Assert.Throws<ArgumentException>(() => AofSettlement.Settle(alone, holes, [.. Cs("2♣ 7♦ 9♠ J♥ 3♣")], Rake));
        var called = open.Act(0, AofMove.AllIn).Act(1, AofMove.AllIn);
        Assert.Throws<ArgumentException>(() => AofSettlement.Settle(called, holes, [], Rake));
        Assert.Throws<ArgumentException>(() => AofSettlement.Settle(called, Holes((0, "A♠ A♥")), [.. Cs("2♣ 7♦ 9♠ J♥ 3♣")], Rake));
    }

    [Fact]
    public void Random_hands_never_make_or_lose_a_chip()
    {
        var random = new Random(426);
        for (var round = 0; round < 3_000; round++)
        {
            var players = random.Next(2, 5);
            var seats = Enumerable.Range(1, 4).OrderBy(_ => random.Next()).Take(players).ToArray();
            var smallBlind = new[] { 250L, 1_000L, 100_000L }[random.Next(3)];
            var chips = seats.ToImmutableDictionary(s => s, _ => (smallBlind * 2 * random.Next(1, 40)) + random.Next(0, 500));
            var button = AofSetup.NextButton(seats, random.Next(3) == 0 ? null : seats[random.Next(players)], new SeededShuffleSource(random.Next()));
            var hand = AofHand.Start(new AofSetup(chips, smallBlind, button));
            while (hand.TurnSeat is { } seat)
            {
                hand = random.Next(10) switch
                {
                    0 => hand.TimeOut(),
                    < 6 => hand.Act(seat, AofMove.AllIn),
                    _ => hand.Act(seat, AofMove.Fold),
                };
            }

            var deal = Deal.Shuffle(seats, new SeededShuffleSource(random.Next()));
            var holes = deal.Holes.ToImmutableDictionary(h => h.Seat, h => h.Hole);
            var outcome = AofSettlement.Settle(hand, holes, hand.Showdown ? deal.Board : [], random.Next(0, 501));

            Assert.Equal(0, outcome.Seats.Sum(s => s.Net) + outcome.Rake);
            Assert.All(outcome.Seats, s => Assert.True(s.ChipsAfter >= 0 && s.Net >= -s.Committed));
            Assert.All(outcome.Seats.Where(s => s.Folded), s => Assert.Equal(-s.Committed, s.Net));
            Assert.True(outcome.Showdown || outcome.Rake == 0);
            Assert.All(outcome.Seats, s => Assert.True(outcome.Returned(s.Seat) <= s.Committed));
        }
    }
}
