namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// The Sunwin Type-1 live provider (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3): Tài Xỉu Live (305) and Xóc Đĩa Live (306), the
/// array-envelope WebSocket protocol. It is a thin wrapper over <see cref="SunwinFeedClient"/> — one connection per game,
/// each with its own reconnect and seed re-read — so it fits the isolated provider model without changing any feed behaviour.
/// </summary>
public sealed class SunwinLiveProvider(SunwinFeedClient feed, IFeedSeedSource seeds, IReadOnlyList<LiveOptions.FeedGameOptions> games) : ILiveStreamProvider
{
    public string Name => "Sunwin";

    public IReadOnlyList<int> GameIds { get; } = games.Select(g => g.GameId).ToList();

    public async Task RunAsync(CancellationToken cancellationToken) =>
        await Task.WhenAll(games.Select(game => feed.RunAsync(game, seeds, cancellationToken))).ConfigureAwait(false);
}
