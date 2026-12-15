using Games.Lieng.OneBettingRound;
using Games.Lieng.ThreeBettingRounds;

namespace Games.Lieng.Tests;

/// <summary>The versions of Liêng by canonical game id (docs/cong/README.md §5): one place picks the rules.</summary>
public sealed class LiengVariantsTests
{
    [Fact]
    public void Sunwins_five_plays_one_betting_round_and_hitclubs_and_go88s_2005_three_both_raked_two_percent()
    {
        Assert.Equal([5, 2005], LiengVariants.All.Select(v => v.GameId));
        Assert.Same(OneBettingRoundRules.Rules, LiengVariants.Of(5).Rules);
        Assert.Same(ThreeBettingRoundsRules.Rules, LiengVariants.Of(2005).Rules);
        Assert.Equal((1, 3), (LiengVariants.Of(5).Rules.BettingRounds, LiengVariants.Of(2005).Rules.BettingRounds));
        Assert.All(LiengVariants.All, v => Assert.Equal(200, v.RakeBasisPoints));
    }

    [Fact]
    public void A_game_id_no_version_has_is_never_given_one()
    {
        Assert.Null(LiengVariants.Find(4));
        Assert.Throws<ArgumentOutOfRangeException>(() => LiengVariants.Of(3005));
    }
}
