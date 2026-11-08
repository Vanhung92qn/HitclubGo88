using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;

namespace LiveMonitor;

/// <summary>
/// Mints a Dealer-video player URL on demand (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.5). The dashboard's iframe points at a
/// stable per-game endpoint (<c>/api/live/video/{gid}</c>); this resolves that to a fresh upstream player URL at load time,
/// then the endpoint redirects to it. Minting lazily (not into the state JSON) matters because the C5 video token lives only
/// ~5 minutes: a stable iframe src keeps every already-connected player streaming (no blip), while each fresh page load still
/// gets a fresh token. Three families: Sunwin 305/306 (auth-stream → Nanocosmos), the 7 C5 games (unauthenticated token mint),
/// and the gid-331 "Thông Báo Chính Chủ" phising notice (auth-stream → JStream, needs the stream account id).
/// </summary>
public sealed class VideoBroker(
    LiveConfigResolver resolver,
    SunwinAuthClient auth,
    C5VideoClient c5video,
    IAccessTokenSource tokens,
    IReadOnlyList<C5GameOptions> c5games,
    ILogger<VideoBroker> logger)
{
    /// <summary>The "Thông Báo Chính Chủ" phising dealer-notice stream — a video-only card, no rounds.</summary>
    public const int PhisingGameId = 331;

    private const int PlatformId = 4; // browser, as the client sends to auth-stream.

    /// <summary>
    /// Whether this game has a Dealer video to show. The C5 video is always available (it needs no login); the Sunwin games
    /// and the phising notice need the account's access token, so they only show once the monitor is logged in.
    /// </summary>
    public bool HasVideo(int gameId) =>
        c5games.Any(g => g.GameId == gameId)
        || ((gameId is 305 or 306 or PhisingGameId) && !string.IsNullOrWhiteSpace(tokens.AccessToken));

    /// <summary>Mints the upstream player URL for a game, or null when it is unavailable (not logged in, or the mint failed).</summary>
    public async Task<string?> ResolvePlayerUrlAsync(int gameId, CancellationToken cancellationToken)
    {
        try
        {
            var c5 = c5games.FirstOrDefault(g => g.GameId == gameId);
            if (c5 is not null)
            {
                var token = await c5video.GetStreamTokenAsync(c5.GroupId, c5.StreamName, resolver.Current.WebHost, cancellationToken).ConfigureAwait(false);
                return c5.VideoPlayerUrl(resolver.Current.WebBase, token);
            }

            var access = tokens.AccessToken;
            if (string.IsNullOrWhiteSpace(access))
            {
                return null;
            }

            if (gameId is 305 or 306)
            {
                var ticket = await auth.AuthStreamAsync(access, gameId, PlatformId, cancellationToken).ConfigureAwait(false);
                return resolver.Current.PlayerUrl(gameId, ticket.StreamName, ticket.Token);
            }

            if (gameId == PhisingGameId)
            {
                var ticket = await auth.AuthStreamAsync(access, PhisingGameId, PlatformId, cancellationToken).ConfigureAwait(false);
                return resolver.Current.PhisingPlayerUrl(ticket.StreamName, ticket.StreamAccountId, ticket.Token);
            }

            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Live monitor: could not mint video for game {GameId}: {Message}", gameId, ex.Message);
            return null;
        }
    }
}
