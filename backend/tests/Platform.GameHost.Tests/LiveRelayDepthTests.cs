using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.Volta;
using Platform.Infrastructure.Games.Live.Relay;

namespace Platform.GameHost.Tests;

/// <summary>
/// A relay's full read (docs/THIET-KE-NGUON-LIVE-CHUNG.md §2.1) hands a receiving server what its game hosts show from its first page on:
/// as many rounds of a live game as a live table keeps, as many matches of a Volta game as its board reads.
/// </summary>
public sealed class LiveRelayDepthTests
{
    [Fact]
    public void A_full_read_hands_as_many_rounds_and_matches_as_the_game_hosts_read()
    {
        Assert.Equal(LiveTables.ResultsKept, LiveRelaySource.RoundsPerGame);
        Assert.Equal(VoltaBoard.Rows, LiveRelaySource.MatchesPerGame);
    }
}
