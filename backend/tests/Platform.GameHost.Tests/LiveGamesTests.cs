using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// The game host's live games are the core's one list (live-core-10): <see cref="LiveBettingOptions.LiveGames"/> — the games a
/// driver and a table may run for — is <see cref="LiveFakeFeed.Games"/>, which LiveGameListTests holds to the database's CHECKs
/// (V450). A gid missing here would leave its lane's game without a driver, silently: no round of ours, no bet taken.
/// </summary>
public sealed class LiveGamesTests
{
    [Fact]
    public void The_hosts_live_games_are_the_cores_list()
    {
        int[] host = [.. LiveBettingOptions.LiveGames.Select(game => (int)game).Order()];

        Assert.Equal([.. LiveFakeFeed.Games.Order()], host);
        Assert.Equal(host.Length, host.Distinct().Count());
        Assert.Equal(13, host.Length);
    }
}
