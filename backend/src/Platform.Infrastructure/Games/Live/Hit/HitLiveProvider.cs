namespace Platform.Infrastructure.Games.Live.Hit;

/// <summary>
/// The HITCLUB live provider (v.hitclub.dealer): Tài Xỉu Live and Xóc Đĩa Live on HITCLUB's own dealer tables, a fully
/// isolated third operator for the aggregator (after Sunwin and 789Club). A thin wrapper over <see cref="HitFeedClient"/> —
/// one WebSocket connection per game, each with its own reconnect and seed re-read — so it fits the isolated provider model.
/// </summary>
public sealed class HitLiveProvider(HitFeedClient feed, IFeedSeedSource seeds, IReadOnlyList<HitGame> games) : ILiveStreamProvider
{
    public string Name => "HITCLUB";

    public IReadOnlyList<int> GameIds { get; } = games.Select(g => g.GameId).ToList();

    public async Task RunAsync(CancellationToken cancellationToken) =>
        await Task.WhenAll(games.Select(game => feed.RunAsync(game, seeds, cancellationToken))).ConfigureAwait(false);
}
