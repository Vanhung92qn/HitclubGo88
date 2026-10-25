namespace Games.TaiXiu.Tests;

/// <summary>
/// Admin "auto thua" (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2): the forced result makes the side holding the least staked
/// money win, so whoever bet big loses. Pure selection (<see cref="AutoLose.Winner"/>) and the crypto roll onto that side
/// (<see cref="Dice.RollOn"/>).
/// </summary>
public sealed class AutoLoseTests
{
    [Fact]
    public void The_heavier_side_loses_so_the_lighter_side_wins()
    {
        // Tài holds far more money than Xỉu: Xỉu (the lighter side) wins, Tài (whoever bet big) loses.
        Assert.Equal(Side.Xiu, AutoLose.Winner([Bet(1, Side.Tai, 1_000_000), Bet(2, Side.Xiu, 10_000)]));
        Assert.Equal(Side.Tai, AutoLose.Winner([Bet(1, Side.Tai, 10_000), Bet(2, Side.Xiu, 1_000_000)]));
    }

    [Fact]
    public void A_side_nobody_bet_wins_at_zero()
    {
        // "Không ai đặt cửa đó thì cho kết quả về cửa đó": the empty side holds the least (zero) and wins.
        Assert.Equal(Side.Tai, AutoLose.Winner([Bet(1, Side.Xiu, 500_000), Bet(2, Side.Xiu, 300_000)]));
        Assert.Equal(Side.Xiu, AutoLose.Winner([Bet(1, Side.Tai, 500_000)]));
    }

    [Fact]
    public void A_tie_goes_to_Tai_the_outcome_being_symmetric()
    {
        Assert.Equal(Side.Tai, AutoLose.Winner([Bet(1, Side.Tai, 500_000), Bet(2, Side.Xiu, 500_000)]));
    }

    [Fact]
    public void Each_sides_money_is_summed_across_its_bets()
    {
        // Tài 300k + 300k = 600k < Xỉu 1,000k: Tài is the lighter side and wins.
        Assert.Equal(
            Side.Tai,
            AutoLose.Winner([Bet(1, Side.Tai, 300_000), Bet(2, Side.Xiu, 1_000_000), Bet(3, Side.Tai, 300_000)]));
    }

    [Fact]
    public void An_empty_round_has_no_winning_side_to_force()
    {
        // No bets: the caller (CloseAsync) does not consult auto-lose at all; Winner still sums to a tie → Tài, harmless.
        Assert.Equal(Side.Tai, AutoLose.Winner([]));
    }

    [Theory]
    [InlineData(Side.Tai)]
    [InlineData(Side.Xiu)]
    public void A_roll_on_a_side_returns_the_first_roll_that_lands_there(Side side)
    {
        // First roll lands on the wrong side and is rejected; the second lands on the asked side and is returned.
        var wrong = side == Side.Tai ? new[] { 1, 1, 1 } : new[] { 6, 6, 6 }; // Xỉu (3) / Tài (18)
        var right = side == Side.Tai ? new[] { 6, 6, 6 } : new[] { 3, 3, 3 }; // Tài (18) / Xỉu (9)
        var dice = Dice.RollOn(new FixedFaces([.. wrong, .. right]), side);

        Assert.Equal(side, dice.Winner);
        Assert.Equal((right[0], right[1], right[2]), (dice.First, dice.Second, dice.Third));
    }

    [Fact]
    public void A_roll_on_a_side_returns_at_once_when_the_first_roll_already_lands_there()
    {
        var dice = Dice.RollOn(new FixedFaces(5, 5, 1), Side.Tai); // total 11 → Tài

        Assert.Equal((5, 5, 1), (dice.First, dice.Second, dice.Third));
    }

    [Fact]
    public void A_roll_on_an_unknown_side_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Dice.RollOn(new FixedFaces(1, 1, 1), (Side)9));

    [Theory]
    [InlineData(0, 0, false)]     // off: never, whatever the roll
    [InlineData(0, 99, false)]
    [InlineData(100, 0, true)]    // every round
    [InlineData(100, 99, true)]
    [InlineData(30, 0, true)]     // roll < percent → forced
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]   // roll = percent → not forced (so exactly 30 of 100 rolls strike)
    [InlineData(30, 99, false)]
    [InlineData(-5, 50, false)]   // out of range clamps: ≤ 0 off
    [InlineData(150, 50, true)]   // ≥ 100 always
    public void Strikes_forces_the_lower_percent_of_rolls(int percent, int roll, bool forced) =>
        Assert.Equal(forced, AutoLose.Strikes(percent, roll));

    private static PlacedBet Bet(long id, Side side, long amount) => new(id, id, side, amount);

    private sealed class FixedFaces(params int[] faces) : IDieSource
    {
        private int _next;

        public int NextFace() => faces[_next++];
    }
}
