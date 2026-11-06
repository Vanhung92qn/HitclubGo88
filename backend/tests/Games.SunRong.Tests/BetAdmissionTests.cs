using Platform.Core.Ledger;

namespace Games.SunRong.Tests;

/// <summary>A request is taken whole or refused whole, on what its transaction read under its locks.</summary>
public sealed class BetAdmissionTests
{
    private static readonly Func<Gem, long> HoldsNothing = _ => 0;

    [Fact]
    public void A_chip_on_an_open_round_within_the_balance_is_taken()
    {
        Assert.Null(Decide([new(Gem.Red, 10_000)], balance: 10_000));
    }

    [Fact]
    public void A_rebet_of_every_colour_is_taken_whole()
    {
        BetStake[] rebet = [.. Gems.All.Select(gem => new BetStake(gem, 2_000))];

        Assert.Null(Decide(rebet, balance: 14_000));
        Assert.Equal(BetRefusal.InsufficientFunds, Decide(rebet, balance: 13_999));
    }

    private static readonly BetStake[][] MalformedRequests =
    [
        [],
        [new(Gem.Red, 1_000), new(Gem.Red, 1_000)],
        [new((Gem)0, 1_000)],
        [new((Gem)8, 1_000)],
        [new(Gem.Red, 0)],
        [new(Gem.Red, -1_000)],
        [new(Gem.Red, MoneyLimits.MaxAbsoluteAmount + 1)],
        [.. Gems.All.Select(gem => new BetStake(gem, 1_000)), new((Gem)0, 1_000)],
    ];

    [Fact]
    public void A_request_the_client_never_sends_is_malformed()
    {
        foreach (var stakes in MalformedRequests)
        {
            Assert.False(BetAdmission.IsWellFormed(stakes));
            Assert.Equal(BetRefusal.Malformed, Decide(stakes, balance: long.MaxValue / 2));
        }
    }

    [Fact]
    public void A_closed_round_refuses_even_a_good_request()
    {
        Assert.Equal(BetRefusal.BettingClosed, Decide([new(Gem.Red, 10_000)], balance: 10_000, open: false));
    }

    [Fact]
    public void An_amount_below_the_least_stake_is_refused()
    {
        Assert.Equal(BetRefusal.BelowMinimum, Decide([new(Gem.Red, 999)], balance: 10_000));
        Assert.Equal(BetRefusal.BelowMinimum, Decide([new(Gem.Red, 5_000), new(Gem.Green, 500)], balance: 10_000));
    }

    [Fact]
    public void The_limit_counts_what_the_player_already_holds_on_the_colour()
    {
        long Held(Gem gem) => gem == Gem.White ? 99_999_000 : 0;

        Assert.Null(Decide([new(Gem.White, 1_000)], balance: long.MaxValue / 2, held: Held));
        Assert.Equal(BetRefusal.OverLimit, Decide([new(Gem.White, 2_000)], balance: long.MaxValue / 2, held: Held));
        Assert.Equal(
            BetRefusal.OverLimit,
            Decide([new(Gem.Red, 1_000), new(Gem.White, 2_000)], balance: long.MaxValue / 2, held: Held));
    }

    [Fact]
    public void One_colour_over_its_limit_refuses_the_whole_rebet()
    {
        BetStake[] rebet = [new(Gem.Red, 1_000), new(Gem.Yellow, BetAdmission.MostStake + 1_000)];

        Assert.Equal(BetRefusal.OverLimit, Decide(rebet, balance: long.MaxValue / 2));
    }

    [Fact]
    public void The_limits_are_the_owners_cap_on_every_colour()
    {
        foreach (var gem in Gems.All)
        {
            Assert.Equal(100_000_000, GateLimits.Default.Of(gem));
        }
    }

    [Fact]
    public void A_limit_whose_return_is_not_javascript_safe_is_refused()
    {
        var safest = MoneyLimits.MaxAbsoluteAmount / Paytable.HighestReturn;

        Assert.Equal(safest, new GateLimits([.. Enumerable.Repeat(safest, Gems.Count)]).Of(Gem.Yellow));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GateLimits([.. Enumerable.Repeat(safest + 1, Gems.Count)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GateLimits([.. Enumerable.Repeat(0L, Gems.Count)]));
        Assert.Throws<ArgumentException>(() => new GateLimits([1_000]));
    }

    private static BetRefusal? Decide(BetStake[] stakes, long balance, bool open = true, Func<Gem, long>? held = null) =>
        BetAdmission.Decide(stakes, open, BetAdmission.LeastStake, GateLimits.Default, held ?? HoldsNothing, balance);
}
