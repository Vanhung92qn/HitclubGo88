namespace Games.Blackjack.Tests;

/// <summary>What a table of a stake allows (Q3), and the client's clock.</summary>
public sealed class TableLimitsTests
{
    private static readonly TableLimits Table = new(1_000);

    [Fact]
    public void Ten_stakes_to_sit_and_a_hundred_to_bet()
    {
        Assert.Equal(10_000, Table.MinimumMoney);
        Assert.Equal(100_000, Table.MaximumBet);
        Assert.Equal(12, TableLimits.Stakes.Count);
    }

    [Theory]
    [InlineData(0, 0, BetRefusal.NotAMultiple)]
    [InlineData(0, -1_000, BetRefusal.NotAMultiple)]
    [InlineData(0, 1_500, BetRefusal.NotAMultiple)]
    [InlineData(0, 101_000, BetRefusal.OverLimit)]
    [InlineData(100_000, 1_000, BetRefusal.OverLimit)]
    public void A_bet_outside_the_table_is_refused(long placed, long amount, BetRefusal refusal) =>
        Assert.Equal(refusal, Table.CheckBet(placed, amount));

    [Theory]
    [InlineData(0, 1_000)]
    [InlineData(99_000, 1_000)]
    [InlineData(0, 100_000)]
    public void A_bet_within_it_is_taken(long placed, long amount) => Assert.Null(Table.CheckBet(placed, amount));

    [Fact]
    public void A_pair_bet_needs_a_main_bet_and_a_seat_that_has_bet()
    {
        Assert.Equal(BetRefusal.NoMainBet, Table.CheckPair(false, true, 0, 1_000));
        Assert.Equal(BetRefusal.TargetHasNoBet, Table.CheckPair(true, false, 0, 1_000));
        Assert.Equal(BetRefusal.NotAMultiple, Table.CheckPair(true, true, 0, 100));
        Assert.Equal(BetRefusal.OverLimit, Table.CheckPair(true, true, 100_000, 1_000));
        Assert.Null(Table.CheckPair(true, true, 99_000, 1_000));
    }

    [Fact]
    public void The_clock_waits_for_what_the_client_animates()
    {
        // 1.6 + 0.5 + 0.18 × (2 × 2 − 1) + 0.9 = 3.54 s for one seat and the dealer (…FullScreenGameView.ts:1056).
        Assert.Equal(3.54, BlackjackClock.DealAnimation(2).TotalSeconds, 6);
        Assert.Equal(3.54 + 7.5, BlackjackClock.Checking(2).TotalSeconds, 6);

        // 1 + (cards − 1) + 1 + 5.5 + a second of margin: the client clears the table at 1 + 3 + 1 + 5.5 = 10.5 s.
        Assert.Equal(11.5, BlackjackClock.Results(dealerCards: 4, lastMoveCards: 0, dealtInTheEnd: null).TotalSeconds, 6);
        Assert.Equal(12.5, BlackjackClock.Results(dealerCards: 4, lastMoveCards: 1, dealtInTheEnd: null).TotalSeconds, 6);
        Assert.Equal(9.5 + 3.54, BlackjackClock.Results(dealerCards: 2, lastMoveCards: 0, dealtInTheEnd: 2).TotalSeconds, 6);
    }
}
