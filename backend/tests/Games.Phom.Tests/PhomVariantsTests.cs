using Games.Phom.FlatEats;
using Games.Phom.RisingEats;

namespace Games.Phom.Tests;

/// <summary>
/// The one place a canonical game id picks the rules of Phỏm (<see cref="PhomVariants"/>): Sunwin's under 8, Hitclub's and Go88's
/// under 2008, each once, both at 2% — and no version assumed for any other id.
/// </summary>
public sealed class PhomVariantsTests
{
    [Fact]
    public void Each_id_names_its_own_rules_and_both_take_two_percent()
    {
        Assert.Equal([8, 2008], PhomVariants.All.Select(variant => variant.GameId));
        Assert.Same(FlatEatsRules.Rules, PhomVariants.Of(8).Rules);
        Assert.Same(RisingEatsRules.Rules, PhomVariants.Of(2008).Rules);
        Assert.Same(PhomVariants.Of(2008), PhomVariants.Find(2008));
        Assert.All(PhomVariants.All, variant => Assert.Equal(200, variant.RakeBasisPoints));
        Assert.Equal(Settlement.DefaultRakeBasisPoints, PhomVariants.Of(2008).RakeBasisPoints);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(1008)]
    [InlineData(2002)]
    [InlineData(2004)]
    [InlineData(3008)]
    [InlineData(-8)]
    public void An_id_no_version_has_is_none_and_never_a_default(int gameId)
    {
        Assert.Null(PhomVariants.Find(gameId));
        var refused = Assert.Throws<ArgumentOutOfRangeException>(() => PhomVariants.Of(gameId));
        Assert.Equal(gameId, refused.ActualValue);
    }
}
