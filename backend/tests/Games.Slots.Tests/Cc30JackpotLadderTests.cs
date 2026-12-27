using Games.Slots.Cc30;

namespace Games.Slots.Tests;

/// <summary>
/// The family's jackpot ladder, and the one a version with NO jackpot carries (<see cref="JackpotLadder.None"/>, brought in for
/// Khủng Long 633, whose client reads no pool key at all). An empty ladder has to be asked for by name: a version that MEANT to
/// run a jackpot and passed an empty list is still refused, which is what keeps a typo from quietly turning a jackpot off.
/// </summary>
public sealed class Cc30JackpotLadderTests
{
    [Fact]
    public void A_version_with_no_jackpot_carries_the_empty_ladder_and_an_empty_list_is_still_refused()
    {
        Assert.Empty(JackpotLadder.None.Tiers);
        Assert.Same(JackpotLadder.None, JackpotLadder.None);
        Assert.Throws<ArgumentException>(() => new JackpotLadder([]));
    }

    [Fact]
    public void A_ladder_seeds_in_coins_of_the_bet_level_and_feeds_its_share_rounded_down()
    {
        var ladder = new JackpotLadder([(JackpotTier.Grand, 10_000, 100), (JackpotTier.Major, 1_000, 37)]);
        Assert.Equal([JackpotTier.Major, JackpotTier.Grand], ladder.Tiers);

        // A coin of 5,000, twenty coins a spin: a total bet of 100,000.
        var bet = new CoinBet(7, 0, 5_000, 20);
        Assert.Equal(50_000_000, ladder.Seed(JackpotTier.Grand, bet));
        Assert.Equal(10_000, ladder.SeedCoins(JackpotTier.Grand));
        Assert.Equal(1_000, ladder.Contribution(JackpotTier.Grand, bet));

        // 0.37 % of 100,000 is 370 exactly; of 99,999 it is 369.99, and the pool takes 369 — what the rounding leaves stays
        // with the house (CLAUDE.md §3.2 rule 8).
        Assert.Equal(370, ladder.Contribution(JackpotTier.Major, bet));
        Assert.Equal(369, ladder.Contribution(JackpotTier.Major, bet with { Coin = 99_999, Coins = 1 }));
    }

    [Fact]
    public void A_ladder_refuses_a_tier_twice_a_seed_of_nothing_and_a_share_of_the_whole_bet()
    {
        Assert.Throws<ArgumentException>(() => new JackpotLadder([(JackpotTier.Grand, 1, 1), (JackpotTier.Grand, 2, 1)]));
        Assert.Throws<ArgumentException>(() => new JackpotLadder([(JackpotTier.Grand, 0, 1)]));
        Assert.Throws<ArgumentException>(() => new JackpotLadder([(JackpotTier.Grand, 1, -1)]));
        Assert.Throws<ArgumentException>(() => new JackpotLadder([(JackpotTier.Grand, 1, PayRates.Scale)]));
    }
}
