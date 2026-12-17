using Games.Aviator.Classic;

namespace Games.Aviator.Tests;

/// <summary>The one place a game id picks Aviator's rules (docs/cong/README.md §5): each version's own, and no version assumed for an id none has.</summary>
public sealed class AviatorVersionsTests
{
    [Fact]
    public void Each_versions_id_gives_its_own_rules()
    {
        Assert.Same(ClassicRules.Version, AviatorVersions.Of(ClassicRules.GameId));
        Assert.Equal(2506, ClassicRules.GameId);
        Assert.Equal([2506], AviatorVersions.All);

        // Classic: the plain curve and a jackpot whose open bets lose.
        Assert.False(AviatorVersions.Of(2506).Jackpot!.OpenBetsWinAtCrash);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(221)]
    [InlineData(506)]
    [InlineData(3506)]
    public void An_id_no_version_has_is_refused_and_no_version_is_assumed(int gameId)
    {
        Assert.Null(AviatorVersions.Find(gameId));
        Assert.Throws<ArgumentOutOfRangeException>(() => AviatorVersions.Of(gameId));
    }
}
