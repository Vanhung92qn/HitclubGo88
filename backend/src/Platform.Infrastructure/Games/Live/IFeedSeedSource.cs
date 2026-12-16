namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// A game's current feed seed: the WS auth frame to replay and the full WS URL. The <see cref="Generation"/> bumps whenever
/// either changes, so a running feed can notice a token refresh (the relogin rewriting the seed) and reconnect with the fresh
/// seed — no process restart, no blip (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3).
/// </summary>
public readonly record struct FeedSeed(string AuthFrame, string WsUrl, long Generation);

/// <summary>Supplies the current <see cref="FeedSeed"/> for a game (the HITCLUB feed's, <see cref="Hit.HitFeedClient"/>).</summary>
public interface IFeedSeedSource
{
    /// <summary>The current seed for the game, or null if none is available yet (the feed waits and retries).</summary>
    FeedSeed? Current(int gameId);
}
