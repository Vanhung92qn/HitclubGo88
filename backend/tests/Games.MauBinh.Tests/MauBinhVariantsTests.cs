using Games.MauBinh.FlatScoops;
using Games.MauBinh.ScaledScoops;

namespace Games.MauBinh.Tests;

/// <summary>
/// The one place a canonical game id picks the rules of Mậu Binh (<see cref="MauBinhVariants"/>): Sunwin's under 4, Hitclub's and
/// Go88's under 2004, each once, both at 2% — and no version assumed for any other id.
/// </summary>
public sealed class MauBinhVariantsTests
{
    [Fact]
    public void Each_id_names_its_own_rules_and_both_take_two_percent()
    {
        Assert.Equal([4, 2004], MauBinhVariants.All.Select(variant => variant.GameId));
        Assert.Same(FlatScoopsRules.Rules, MauBinhVariants.Of(4).Rules);
        Assert.Same(ScaledScoopsRules.Rules, MauBinhVariants.Of(2004).Rules);
        Assert.Same(MauBinhVariants.Of(2004), MauBinhVariants.Find(2004));
        Assert.All(MauBinhVariants.All, variant => Assert.Equal(200, variant.RakeBasisPoints));
        Assert.Equal(Settlement.DefaultRakeBasisPoints, MauBinhVariants.Of(2004).RakeBasisPoints);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(1004)]
    [InlineData(2002)]
    [InlineData(3004)]
    [InlineData(-4)]
    public void An_id_no_version_has_is_none_and_never_a_default(int gameId)
    {
        Assert.Null(MauBinhVariants.Find(gameId));
        var refused = Assert.Throws<ArgumentOutOfRangeException>(() => MauBinhVariants.Of(gameId));
        Assert.Equal(gameId, refused.ActualValue);
    }
}
