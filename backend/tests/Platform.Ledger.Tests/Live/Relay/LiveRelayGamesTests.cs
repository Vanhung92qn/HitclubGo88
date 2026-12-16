using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Relay;

namespace Platform.Ledger.Tests.Live.Relay;

/// <summary>
/// A receiver names its own live games on every read (Live đời B, step L2d: docs/cong/THIET-KE-LIVE-DOI-B.md §5.2): a source that reads the
/// list hands only those games; one that ignores it hands every game, and the receiver passes the others over.
/// </summary>
public sealed class LiveRelayGamesTests
{
    /// <summary>A receiver names its own live games on every read, the first one too, and its cursor after them.</summary>
    [Fact]
    public void A_receiver_names_its_own_games_on_every_read()
    {
        Assert.Equal(string.Join(',', LiveFakeFeed.Games.Order()), LiveRelayGames.Declared);

        var games = $"games={Uri.EscapeDataString(LiveRelayGames.Declared)}";
        Assert.Equal($"https://source.example/gw/live-relay/v1/changes?{games}", LiveRelayClient.Address("https://source.example/", null).OriginalString);
        Assert.Equal(
            $"https://source.example/gw/live-relay/v1/changes?{games}&after=a%2Fb",
            LiveRelayClient.Address("https://source.example", "a/b").OriginalString);
    }
}
