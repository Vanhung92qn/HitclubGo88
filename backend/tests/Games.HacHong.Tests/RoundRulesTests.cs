namespace Games.HacHong.Tests;

/// <summary>Settlement, what a request may add, auto-lose and the rhythm (docs/cong/go88/HOP-DONG-HAC-HONG.md §2, §4, §5, §8.3).</summary>
public sealed class RoundRulesTests
{
    /// <summary>A♠ 2♠ 3♠: black, a straight, a flush, a straight flush — four entries pay, five do not.</summary>
    private static Outcome StraightFlush => Outcome.Of(
        [Deck.CardOf(0, Suit.Spade), Deck.CardOf(1, Suit.Spade), Deck.CardOf(2, Suit.Spade)]);

    /// <summary>7♥ 7♦ K♣: red, a pair, with a heart, a diamond and a club.</summary>
    private static Outcome PairHand => Outcome.Of(
        [Deck.CardOf(6, Suit.Heart), Deck.CardOf(6, Suit.Diamond), Deck.CardOf(12, Suit.Club)]);

    [Fact]
    public void A_settlement_pays_each_player_what_their_bets_on_the_hand_return()
    {
        PlacedBet[] bets =
        [
            new(1, BetEntry.Black, 10_000), new(1, BetEntry.Straight, 5_000),
            new(2, BetEntry.Spade, 99_999_500), new(2, BetEntry.Spade, 500),
            new(3, BetEntry.Pair, 50_000),
        ];

        var settlement = RoundRules.Settle(StraightFlush, bets);

        // 10,000 × 2 + 5,000 × 28.
        Assert.Equal(160_000, settlement.ReturnedByPlayer[1]);
        // 100,000,000 × 1.68.
        Assert.Equal(168_000_000, settlement.ReturnedByPlayer[2]);
        Assert.Equal(0, settlement.ReturnedByPlayer[3]);
        Assert.Equal(100_065_000, settlement.Staked);
        Assert.Equal(160_000 + 168_000_000, settlement.Paid);
        Assert.Equal(settlement.Staked - settlement.Paid, settlement.HouseNet);
    }

    [Fact]
    public void Even_stakes_on_black_and_red_always_come_back_whole()
    {
        // Both at 1:2 over a 50/50 split: the two together never win or lose (docs/cong/go88/HOP-DONG-HAC-HONG.md §2).
        PlacedBet[] bets = [new(1, BetEntry.Black, 100_000), new(1, BetEntry.Red, 100_000)];

        Assert.All(Outcome.Hands, hand => Assert.Equal(200_000, RoundRules.Settle(hand, bets).ReturnedByPlayer[1]));
    }

    [Fact]
    public void A_settlement_with_no_bets_pays_nothing()
    {
        var settlement = RoundRules.Settle(PairHand, []);

        Assert.Empty(settlement.ReturnedByPlayer);
        Assert.Equal((0L, 0L), (settlement.Staked, settlement.Paid));
    }

    [Fact]
    public void A_losing_bettor_still_has_a_row_in_the_settlement()
    {
        var settlement = RoundRules.Settle(PairHand, [new PlacedBet(7, BetEntry.Straight, 1_000)]);

        Assert.Equal(0, settlement.ReturnedByPlayer[7]);
        Assert.Equal(1_000, settlement.HouseNet);
    }

    [Theory]
    [InlineData(BetEntry.Red, 500, null)]
    [InlineData(BetEntry.Heart, 100_000_000, null)]
    [InlineData(BetEntry.Black, 499, BetRefusal.BelowMinimum)]
    [InlineData(BetEntry.Black, 750, BetRefusal.BelowMinimum)]
    [InlineData(BetEntry.Black, 1_001, BetRefusal.BelowMinimum)]
    [InlineData((BetEntry)9, 500, BetRefusal.Malformed)]
    [InlineData((BetEntry)(-1), 500, BetRefusal.Malformed)]
    [InlineData(BetEntry.Red, 0, BetRefusal.Malformed)]
    [InlineData(BetEntry.Red, 100_000_500, BetRefusal.Malformed)]
    public void One_stake_is_taken_from_500_in_steps_of_500_on_entries_0_to_8(BetEntry entry, long amount, BetRefusal? refusal)
    {
        Assert.Equal(refusal, BetAdmission.Check([new BetStake(entry, amount)], new long[Entries.Count]));
    }

    [Fact]
    public void An_entry_holds_at_most_100_million_per_player_per_round()
    {
        var holding = new long[Entries.Count];
        holding[(int)BetEntry.Flush] = 99_999_500;

        Assert.Null(BetAdmission.Check([new BetStake(BetEntry.Flush, 500)], holding));
        Assert.Equal(BetRefusal.OverLimit, BetAdmission.Check([new BetStake(BetEntry.Flush, 1_000)], holding));
    }

    [Fact]
    public void A_request_with_no_stake_or_an_entry_twice_is_refused_whole()
    {
        var holding = new long[Entries.Count];

        Assert.Equal(BetRefusal.Malformed, BetAdmission.Check([], holding));
        Assert.Equal(
            BetRefusal.Malformed,
            BetAdmission.Check([new BetStake(BetEntry.Red, 500), new BetStake(BetEntry.Red, 500)], holding));
        Assert.Null(BetAdmission.Check([new BetStake(BetEntry.Red, 500), new BetStake(BetEntry.Black, 500)], holding));
    }

    [Fact]
    public void Nine_entries_at_once_are_fine_and_a_tenth_stake_is_not()
    {
        var holding = new long[Entries.Count];
        var all = Entries.All.Select(entry => new BetStake(entry, 500)).ToArray();

        Assert.Null(BetAdmission.Check(all, holding));
        Assert.Equal(BetRefusal.Malformed, BetAdmission.Check([.. all, new BetStake(BetEntry.Red, 500)], holding));
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-5, 0, false)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    [InlineData(100, 99, true)]
    [InlineData(100, 0, true)]
    public void Auto_lose_strikes_when_the_roll_falls_under_the_standing_percentage(int percent, int roll, bool strikes)
    {
        Assert.Equal(strikes, AutoLose.Strikes(percent, roll));
    }

    [Fact]
    public void Auto_lose_deals_the_hand_the_house_keeps_most_on()
    {
        // Everything on the straight: any hand that is not a straight pays nothing, and there are 22,100 − 768 of them.
        var worst = AutoLose.Worst([new PlacedBet(1, BetEntry.Straight, 1_000_000)]);

        Assert.Equal(Outcome.HandCount - 768, worst.Count);
        Assert.All(worst, hand => Assert.False(hand.IsStraight));
    }

    [Fact]
    public void Auto_lose_weighs_the_entries_by_what_they_would_pay_not_by_their_stakes()
    {
        // A small stake on the straight (×28) costs more than a large one on a suit (×1.68) when both would win.
        PlacedBet[] bets = [new(1, BetEntry.Straight, 500_000), new(2, BetEntry.Heart, 5_000_000)];

        var worst = AutoLose.Worst(bets);

        Assert.All(worst, hand => Assert.False(hand.IsStraight));
        Assert.All(worst, hand => Assert.False(hand.Wins(BetEntry.Heart)));
        // Nothing beats paying nothing at all, and such hands exist: no straight, no heart.
        Assert.All(worst, hand => Assert.Equal(0, RoundRules.Settle(hand, bets).Paid));
    }

    [Fact]
    public void Auto_lose_with_bets_on_every_entry_still_finds_the_least_it_can_pay()
    {
        var bets = Entries.All.Select(entry => new PlacedBet(1, entry, 1_000_000)).ToArray();

        var worst = AutoLose.Worst(bets);
        var paid = RoundRules.Settle(worst[0], bets).Paid;

        Assert.NotEmpty(worst);
        Assert.All(Outcome.Hands, hand => Assert.True(RoundRules.Settle(hand, bets).Paid >= paid));
    }

    [Fact]
    public void Auto_lose_draws_one_of_the_worst_hands_and_the_order_it_deals_them_in()
    {
        // One draw picks the hand, two more shuffle the three cards.
        var source = new ScriptedSource(0, 0, 0);

        var hand = AutoLose.Worst([new PlacedBet(1, BetEntry.Straight, 1_000_000)], source);

        Assert.Equal(3, source.Asked);
        Assert.Equal(Outcome.HandCount - 768, source.Bounds[0]);
        Assert.False(hand.IsStraight);
    }

    [Fact]
    public void The_rhythm_is_fifteen_seconds_of_betting_and_a_thirty_second_round()
    {
        var schedule = RoundSchedule.Game;

        Assert.Equal(TimeSpan.FromSeconds(12), schedule.Closes);
        Assert.Equal(TimeSpan.FromSeconds(15), schedule.Settles);
        Assert.Equal(TimeSpan.FromSeconds(30), schedule.Ends);
        Assert.Equal(TimeSpan.FromSeconds(5), schedule.JackpotExtra);
        Assert.Equal(TimeSpan.FromSeconds(3), schedule.ClearsBefore);
        Assert.Equal(TimeSpan.FromSeconds(15), schedule.Betting);
        Assert.Equal(TimeSpan.FromSeconds(3), schedule.Denies);
        Assert.Equal(TimeSpan.FromSeconds(15), schedule.Shows);
    }

    [Fact]
    public void A_rhythm_out_of_order_is_refused()
    {
        var ok = TimeSpan.FromSeconds(10);

        Assert.Throws<ArgumentException>(() => new RoundSchedule(TimeSpan.Zero, ok, ok + ok, ok, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentException>(() => new RoundSchedule(ok, ok, ok + ok, ok, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentException>(() => new RoundSchedule(ok, ok + ok, ok + ok, ok, TimeSpan.FromSeconds(1)));
        // The sweep must fall between the settlement and the next round.
        Assert.Throws<ArgumentException>(() => new RoundSchedule(ok, ok + ok, ok + ok + ok, ok, ok));
    }
}
