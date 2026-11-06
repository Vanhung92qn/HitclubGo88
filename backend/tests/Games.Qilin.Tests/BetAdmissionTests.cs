namespace Games.Qilin.Tests;

public sealed class BetAdmissionTests
{
    private static BetRefusal? Decide(IReadOnlyList<BetStake> stakes, bool open = true, long held = 0, long balance = 1_000_000_000) =>
        BetAdmission.Decide(stakes, open, BetAdmission.LeastStake, GateLimits.Default, _ => held, balance);

    [Fact]
    public void A_chip_on_an_open_round_within_everything_is_taken() =>
        Assert.Null(Decide([new BetStake(Gate.Yellow, 10_000)]));

    [Fact]
    public void Shapes_the_client_never_sends_are_malformed()
    {
        Assert.Equal(BetRefusal.Malformed, Decide([]));
        Assert.Equal(BetRefusal.Malformed, Decide([new BetStake((Gate)7, 1_000)]));
        Assert.Equal(BetRefusal.Malformed, Decide([new BetStake(Gate.Red, 1_000), new BetStake(Gate.Red, 1_000)]));
        Assert.Equal(BetRefusal.Malformed, Decide([new BetStake(Gate.Red, 0)]));
    }

    [Fact]
    public void A_closed_round_takes_nothing() => Assert.Equal(BetRefusal.BettingClosed, Decide([new BetStake(Gate.Red, 1_000)], open: false));

    [Fact]
    public void A_chip_below_the_least_stake_is_refused() => Assert.Equal(BetRefusal.BelowMinimum, Decide([new BetStake(Gate.Red, 999)]));

    [Fact]
    public void The_limit_is_on_what_the_player_would_hold()
    {
        Assert.Null(Decide([new BetStake(Gate.Pink, 1_000)], held: BetAdmission.MostStake - 1_000));
        Assert.Equal(BetRefusal.OverLimit, Decide([new BetStake(Gate.Pink, 1_001)], held: BetAdmission.MostStake - 1_000));
    }

    [Fact]
    public void A_rebet_is_taken_whole_or_refused_whole_for_money()
    {
        IReadOnlyList<BetStake> rebet = [new BetStake(Gate.Even, 50_000), new BetStake(Gate.Blue, 50_000)];
        Assert.Null(Decide(rebet, balance: 100_000));
        Assert.Equal(BetRefusal.InsufficientFunds, Decide(rebet, balance: 99_999));
    }

    [Fact]
    public void A_limit_whose_best_return_leaves_the_javascript_range_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new GateLimits([.. Enumerable.Repeat(long.MaxValue / 4, Gates.Count)]));

    /// <summary>
    /// A stop wins its parity and its colour together: Chẵn and Vàng at L each return (2 + 10) x 1.5 = 18 L on a triple. Each gate alone
    /// fits up to (2^53 - 1) / 15; the two together only up to (2^53 - 1) / 18 = 500,399,958,596,721 — V290's cap on a round's max_stake.
    /// </summary>
    [Fact]
    public void Limits_are_bounded_by_a_parity_and_a_colour_won_together_on_a_triple()
    {
        Assert.Equal(9_007_199_254_740_991 / 18, 500_399_958_596_721);
        _ = new GateLimits([.. Enumerable.Repeat(500_399_958_596_721L, Gates.Count)]);
        Assert.Throws<ArgumentOutOfRangeException>(() => new GateLimits([.. Enumerable.Repeat(500_399_958_596_722L, Gates.Count)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GateLimits([.. Enumerable.Repeat(600_479_950_316_066L, Gates.Count)]));
    }
}
