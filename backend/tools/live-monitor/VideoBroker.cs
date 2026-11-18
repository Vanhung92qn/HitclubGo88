using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Infrastructure.Games.Live.Hit;
using Platform.Infrastructure.Games.Live.Volta;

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
    IEnumerable<VideoOperator> backups,
    IEnumerable<HitVideoOperator> hits,
    VoltaLiveState voltaState,
    VoltaBalanceLiveState voltaBalanceState,
    TimeProvider time,
    ILogger<VideoBroker> logger)
{
    /// <summary>The "Thông Báo Chính Chủ" phising dealer-notice stream — a video-only card, no rounds.</summary>
    public const int PhisingGameId = 331;

    /// <summary>Volta (Bóng Đá Ảo MD5): its video is the provider's own player page for the current match's clip.</summary>
    public const int VoltaGameId = 313;

    /// <summary>Volta S (volta_balance, gid 325): same model as gid 313 — the provider's own player page for the current clip.</summary>
    public const int VoltaBalanceGameId = 325;

    private const int PlatformId = 4; // browser, as the client sends to auth-stream.

    /// <summary>
    /// Whether this game has a Dealer video to show. The C5 video is always available (it needs no login); the Sunwin games
    /// and the phising notice need the account's access token, so they only show once the monitor is logged in.
    /// </summary>
    public bool HasVideo(int gameId) =>
        c5games.Any(g => g.GameId == gameId)
        || ((gameId is 305 or 306 or PhisingGameId) && !string.IsNullOrWhiteSpace(tokens.AccessToken))
        || (gameId == VoltaGameId && voltaState.Current is not null)
        || (gameId == VoltaBalanceGameId && voltaBalanceState.Current is not null)
        || (Backup(gameId) is { } op && !string.IsNullOrWhiteSpace(op.Tokens.AccessToken))
        || (Hit(gameId) is { } hop && !string.IsNullOrWhiteSpace(hop.Tokens.AccessToken));

    // A backup operator (789Club) serves its own copy of Tài Xỉu/Xóc Đĩa under gid + its offset (1305/1306 for offset 1000).
    private VideoOperator? Backup(int gameId) => backups.FirstOrDefault(op => gameId - op.IdOffset is 305 or 306);

    // The HITCLUB operator (v.hitclub.dealer): its Tài Xỉu Live (1310) and Xóc Đĩa Live (1311) tiles.
    private HitVideoOperator? Hit(int gameId) => hits.FirstOrDefault(op => op.GameCodeFor(gameId) is not null);

    /// <summary>Whether a game's video must open in a popup window (a top-level page) rather than an inline iframe. HITCLUB's
    /// video is domain+IP-bound and its player page is frame-locked to hitclub domains, so the dashboard opens it top-level.</summary>
    public bool PopupOnly(int gameId) => Hit(gameId) is not null || gameId == VoltaGameId || gameId == VoltaBalanceGameId;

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

            // A 789Club backup tile (1305/1306): mint from ITS operator — its own access token (atpman auth-stream). The
            // Nanocosmos ticket (stream name + JWT) is NOT origin-bound, so we play it through OUR OWN /live-player page
            // instead of the operator's: 789's own Tài Xỉu page hides the (live) video with a `opacity = "0"` bug on play.
            // Our page keeps the video visible and self-heals — see livePlayerHtml in Program.cs.
            if (Backup(gameId) is { } op)
            {
                var baseId = gameId - op.IdOffset;
                var access789 = op.Tokens.AccessToken;
                if (string.IsNullOrWhiteSpace(access789))
                {
                    return null;
                }

                var ticket = await op.Auth.AuthStreamAsync(access789, baseId, PlatformId, cancellationToken).ConfigureAwait(false);
                return OurPlayerUrl(ticket.StreamName, ticket.Token);
            }

            // A HITCLUB tile (1310/1311). HITCLUB's Nanocosmos token is bound to the v.hitclub.dealer domain AND the viewer's
            // IP, and its player page is frame-locked (X-Frame-Options + CSP frame-ancestors) to hitclub domains — so, unlike
            // Sunwin/789, we cannot mint server-side and play it in our /live-player (verified 2026-11-08). The video must be
            // minted in the viewer's OWN browser on HITCLUB's OWN page, opened TOP-LEVEL — the dashboard opens this as a popup
            // (MonitorStore marks HITCLUB video popup-only). We just hand over HITCLUB's player page with the user token; the
            // page mints via authLive (viewer's IP + the hitclub domain) and plays.
            if (Hit(gameId) is { } hop && hop.GameCodeFor(gameId) is { } gameCode)
            {
                var hitToken = hop.Tokens.AccessToken;
                if (string.IsNullOrWhiteSpace(hitToken))
                {
                    return null;
                }

                return hop.PlayerUrl(gameCode, hitToken);
            }

            // Volta: NOT a token mint and NOT our stream — we hand the viewer the provider's OWN player page for the current
            // match's clip (iuvtr.sb21.net/?link=<m3u8>&skip=<elapsed>), opened top-level. The player plays the clip in the
            // provider's own context (as the Volta client does), so nothing is fetched or relayed through us. skip puts it at
            // the live position, exactly as the client computes it.
            if (gameId == VoltaGameId && voltaState.Current is { } volta && !string.IsNullOrEmpty(volta.VideoUrl))
            {
                var elapsed = volta.StartAt == default ? 1 : (int)Math.Max(1, (time.GetUtcNow() - volta.StartAt).TotalSeconds);
                return $"{volta.VideoJsBase}/?link={Uri.EscapeDataString(volta.VideoUrl)}&skip={elapsed + 2}";
            }

            // Volta S (gid 325): identical model to gid 313, its own current-match clip through its own player page.
            if (gameId == VoltaBalanceGameId && voltaBalanceState.Current is { } voltaS && !string.IsNullOrEmpty(voltaS.VideoUrl))
            {
                var elapsed = voltaS.StartAt == default ? 1 : (int)Math.Max(1, (time.GetUtcNow() - voltaS.StartAt).TotalSeconds);
                return $"{voltaS.VideoJsBase}/?link={Uri.EscapeDataString(voltaS.VideoUrl)}&skip={elapsed + 2}";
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

    // Our own /live-player page (served by the monitor) for a Nanocosmos stream whose operator player page is broken.
    private static string OurPlayerUrl(string streamName, string token) =>
        $"/live-player?stream-name={Uri.EscapeDataString(streamName)}&jwtoken={Uri.EscapeDataString(token)}";
}

/// <summary>A backup live operator's video bits (789Club): the id offset for its games (1000 → 1305/1306), and its own
/// resolver + auth client + access-token source (atpman.net), so the broker mints its Tài Xỉu/Xóc Đĩa video exactly as Sunwin's.</summary>
public sealed record VideoOperator(int IdOffset, LiveConfigResolver Resolver, SunwinAuthClient Auth, IAccessTokenSource Tokens);

/// <summary>A hytsocesk-family operator's video bits (HITCLUB 1310/1311, B52 1320/1321): its two live tiles, the auth-verify
/// client (its own origin + verify URL + site key), the user-token source, and its player-page file names. The game code the
/// auth-verify needs is "tx"/"xd". Video is popup-only: the Nanocosmos token is domain+IP-bound and the player page is
/// frame-locked, so the dashboard opens the operator's own player page top-level (the viewer's browser mints and plays).</summary>
public sealed record HitVideoOperator(
    int TaiXiuGameId,
    int XocDiaGameId,
    HitAuthClient Auth,
    IAccessTokenSource Tokens,
    string TaiXiuPage,
    string XocDiaPage,
    string ZoneName = "MiniGame2",
    string GameCodePrefix = "")
{
    public string? GameCodeFor(int gameId) => gameId == TaiXiuGameId ? "tx" : gameId == XocDiaGameId ? "xd" : null;

    /// <summary>The auth-verify game code this operator expects: HITCLUB is plain "tx"/"xd", B52 prefixes "098-" ("098-tx").
    /// (The popup player page bakes in its own, so this is only for the inject endpoint's token-validation mint.)</summary>
    public string VerifyCodeFor(string shortCode) => GameCodePrefix + shortCode;

    /// <summary>The operator's own player-page URL (opened in a popup), carrying the user token so the viewer's browser mints
    /// the Nanocosmos ticket against <c>authLive</c> and plays.</summary>
    public string PlayerUrl(string gameCode, string token)
    {
        var page = gameCode == "xd" ? XocDiaPage : TaiXiuPage;
        return $"{Auth.WebOrigin}/livestream/{page}?token={Uri.EscapeDataString(token)}"
            + $"&authLive={Uri.EscapeDataString(Auth.VerifyUrl)}&siteKey={Auth.SiteKey}&enableSound=true&zoneName={ZoneName}";
    }
}
