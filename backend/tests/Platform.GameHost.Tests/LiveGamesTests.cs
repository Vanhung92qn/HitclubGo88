using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// The game host's live games are the core's one list (live-core-10): <see cref="LiveBettingOptions.LiveGames"/> — the games a
/// driver and a table may run for — is <see cref="LiveFakeFeed.Games"/>, which LiveGameListTests holds to the database's CHECKs
/// (V450, V587). A gid missing here would leave its lane's game without a driver, silently: no round of ours, no bet taken.
/// </summary>
public sealed class LiveGamesTests
{
    [Fact]
    public void The_hosts_live_games_are_the_cores_list()
    {
        int[] host = [.. LiveBettingOptions.LiveGames.Select(game => (int)game).Order()];

        Assert.Equal([.. LiveFakeFeed.Games.Order()], host);
        Assert.Equal(host.Length, host.Distinct().Count());
        // The nine and Đợt Live 2's four (V450) but Sunwin's own four (305, 306, 325, 329: V736), and the gen-B portals' two (2305, 2306: V587).
        Assert.Equal(11, host.Length);
    }
}
