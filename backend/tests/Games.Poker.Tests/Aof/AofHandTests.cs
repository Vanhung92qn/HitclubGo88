using System.Collections.Immutable;
using Games.Poker.Aof;

namespace Games.Poker.Tests.Aof;

/// <summary>The hand of All-in or Fold: positions, blinds, the order of the turns, who has something to decide (docs/THIET-KE-POKER-AOF.md §4).</summary>
public sealed class AofHandTests
{
    private static AofSetup Setup(long smallBlind, int button, params (int Seat, long Chips)[] seats) =>
        new(seats.ToImmutableDictionary(s => s.Seat, s => s.Chips), smallBlind, button);

    [Fact]
    public void Two_seats_the_button_is_the_small_blind_and_acts_first()
    {
        var hand = AofHand.Start(Setup(250, 0, (0, 8_000), (1, 8_000)));

        Assert.Equal(0, hand.Setup.SmallBlindSeat);
        Assert.Equal(1, hand.Setup.BigBlindSeat);
        Assert.Equal([0, 1], hand.Setup.Order);
        Assert.Equal(250, hand.SeatOf(0).Committed);
        Assert.Equal(500, hand.SeatOf(1).Committed);
        Assert.Equal(0, hand.TurnSeat);
        Assert.Equal(750, hand.Pot);
    }

    [Theory]
    [InlineData(2, new[] { 1, 2, 3, 4 }, 3, 4, new[] { 1, 2, 3, 4 })]
    [InlineData(4, new[] { 1, 2, 3, 4 }, 1, 2, new[] { 3, 4, 1, 2 })]
    [InlineData(1, new[] { 1, 2, 3 }, 2, 3, new[] { 1, 2, 3 })]
    [InlineData(3, new[] { 1, 3, 4 }, 4, 1, new[] { 3, 4, 1 })]
    public void The_turns_run_from_the_seat_after_the_big_blind_to_the_big_blind(int button, int[] seats, int small, int big, int[] order)
    {
        var setup = new AofSetup(seats.ToImmutableDictionary(s => s, _ => 8_000L), 250, button);

        Assert.Equal(small, setup.SmallBlindSeat);
        Assert.Equal(big, setup.BigBlindSeat);
        Assert.Equal(order, setup.Order);
        Assert.Equal(order[0], AofHand.Start(setup).TurnSeat);
    }

    [Fact]
    public void Every_seat_folding_to_the_big_blind_closes_the_hand_without_its_move()
    {
        var hand = AofHand.Start(Setup(250, 2, (1, 8_000), (2, 8_000), (3, 8_000), (4, 8_000)));

        hand = hand.Act(1, AofMove.Fold).Act(2, AofMove.Fold).Act(3, AofMove.Fold);

        Assert.True(hand.IsClosed);
        Assert.False(hand.Showdown);
        Assert.Equal([4], hand.Contenders);
        Assert.Equal(AofAction.None, hand.SeatOf(4).Action);
    }

    [Fact]
    public void An_all_in_answered_closes_with_a_showdown_and_every_chip_in()
    {
        var hand = AofHand.Start(Setup(250, 0, (0, 8_000), (1, 12_000)));

        hand = hand.Act(0, AofMove.AllIn);
        Assert.Equal(1, hand.TurnSeat);
        hand = hand.Act(1, AofMove.AllIn);

        Assert.True(hand.Showdown);
        Assert.Equal(8_000, hand.SeatOf(0).Committed);
        Assert.Equal(12_000, hand.SeatOf(1).Committed);
        Assert.True(hand.SeatOf(0).IsAllIn);
    }

    [Fact]
    public void A_seat_moves_once_and_only_on_its_turn()
    {
        var hand = AofHand.Start(Setup(250, 2, (1, 8_000), (2, 8_000), (3, 8_000), (4, 8_000)));

        Assert.Equal(AofRefusal.NotYourTurn, hand.Check(3));
        Assert.Equal(AofRefusal.NotInHand, hand.Check(5));
        hand = hand.Act(1, AofMove.AllIn);
        Assert.Equal(AofRefusal.NotYourTurn, hand.Check(1));
        Assert.Throws<InvalidOperationException>(() => hand.Act(1, AofMove.Fold));

        hand = hand.Act(2, AofMove.Fold).Act(3, AofMove.Fold).Act(4, AofMove.Fold);

        Assert.True(hand.IsClosed);
        Assert.Equal(AofRefusal.Closed, hand.Check(4));
        Assert.Equal([1], hand.Contenders);
    }

    [Fact]
    public void A_seat_out_of_time_is_folded_by_the_machine()
    {
        var hand = AofHand.Start(Setup(250, 0, (0, 8_000), (1, 8_000))).TimeOut();

        Assert.Equal(AofAction.TimedOut, hand.SeatOf(0).Action);
        Assert.True(hand.SeatOf(0).Folded);
        Assert.True(hand.IsClosed);
        Assert.Equal([1], hand.Contenders);
    }

    [Fact]
    public void A_big_blind_with_nothing_left_to_answer_is_not_asked()
    {
        // The small blind goes all in for less than the big blind already put in: nothing to call, nobody to raise.
        var hand = AofHand.Start(Setup(250, 0, (0, 300), (1, 8_000))).Act(0, AofMove.AllIn);

        Assert.True(hand.IsClosed);
        Assert.True(hand.Showdown);
        Assert.Equal(AofAction.None, hand.SeatOf(1).Action);
    }

    [Fact]
    public void A_blind_that_takes_the_last_chip_leaves_its_seat_all_in()
    {
        var hand = AofHand.Start(Setup(250, 0, (0, 8_000), (1, 400)));

        Assert.True(hand.SeatOf(1).IsAllIn);
        Assert.Equal(400, hand.SeatOf(1).Committed);
        Assert.True(hand.Act(0, AofMove.AllIn).Showdown);
        Assert.False(AofHand.Start(Setup(250, 0, (0, 8_000), (1, 400))).Act(0, AofMove.Fold).Showdown);
    }

    [Fact]
    public void A_hand_read_back_from_its_moves_is_the_hand_that_was_played()
    {
        var setup = Setup(500, 3, (1, 16_000), (2, 9_000), (3, 30_000), (4, 16_000));
        // Button 3: small blind 4, big blind 1, the turns 2, 3, 4, 1.
        var played = AofHand.Start(setup).Act(2, AofMove.AllIn).Act(3, AofMove.Fold).TimeOut().Act(1, AofMove.AllIn);

        var replayed = AofHand.Replay(setup, played.Seats.Where(s => s.Action != AofAction.None).OrderBy(s => setup.Order.IndexOf(s.Seat)).Select(s => (s.Seat, s.Action)));

        Assert.Equal(played.Seats, replayed.Seats);
        Assert.True(replayed.IsClosed);
    }

    [Fact]
    public void The_next_button_is_the_first_seat_after_the_last_one()
    {
        var source = new ScriptedShuffleSource(bound => bound - 1);

        Assert.Equal(4, AofSetup.NextButton([1, 2, 4], null, source));
        Assert.Equal(4, AofSetup.NextButton([1, 2, 4], 3, source));
        Assert.Equal(1, AofSetup.NextButton([1, 2, 4], 4, source));
        Assert.Equal(2, AofSetup.NextButton([1, 2, 4], 1, source));
    }
}
