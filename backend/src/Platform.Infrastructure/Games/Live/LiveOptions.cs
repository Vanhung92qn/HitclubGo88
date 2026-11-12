namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// Configuration section <c>Live</c> (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.2, Pha A). The seed values here are secrets: on the
/// VPS they come from the .env alone, never the repo (CLAUDE.md §1). The broker is OFF unless <see cref="Enabled"/> — a host
/// with no seed does nothing.
/// </summary>
public sealed class LiveOptions
{
    public const string SectionName = "Live";

    /// <summary>The worker's token broker runs only when this is set. Off by default: no seed, nothing to keep.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Optional outbound proxy for ALL of the lane's upstream traffic (<see cref="SunwinProxy"/>), e.g.
    /// <c>socks5://user:pass@host:port</c>. Needed on a host whose own IP the upstream does not allow (then the login
    /// capture must leave through the same proxy). Empty → the host's own IP is used.
    /// </summary>
    public string ProxyUrl { get; set; } = "";

    public SunwinOptions Sunwin { get; set; } = new();

    public void Validate()
    {
        if (!Enabled)
        {
            return;
        }

        Sunwin.Validate();
    }

    /// <summary>The Sunwin account session the broker keeps (Tài Xỉu Live 305, Xóc Đĩa Live 306).</summary>
    public sealed class SunwinOptions
    {
        /// <summary>The auth API's base, verified from the old tool and the ACS config: <c>https://api100.azhkthg1.net</c>.</summary>
        public string AuthApiBaseUrl { get; set; } = "https://api100.azhkthg1.net";

        /// <summary>
        /// The <c>Origin</c>/<c>Referer</c> the upstream expects. It rotates every few days, so it is NOT read from here at
        /// runtime — the <see cref="LiveConfigResolver"/> follows the operator's config (<see cref="ConfigUrl"/>). This stays
        /// only as the documented starting value (the resolver's own fallback is <see cref="LiveConfig.Default"/>).
        /// </summary>
        public string WebOrigin { get; set; } = "https://web.sunwin.airforce";

        /// <summary>
        /// The operator-maintained config the lane follows for the CURRENT web domain (§6). When Sunwin rotates its domain the
        /// operator publishes the new one here and the lane follows within <see cref="ConfigRefreshInterval"/>, no restart.
        /// </summary>
        public string ConfigUrl { get; set; } = LiveConfigSource.DefaultUrl;

        /// <summary>The brand key into the config's <c>web_domains</c> map (<c>sun.win</c>).</summary>
        public string Brand { get; set; } = LiveConfigSource.DefaultBrand;

        /// <summary>How often the config is re-read for a domain change.</summary>
        public TimeSpan ConfigRefreshInterval { get; set; } = TimeSpan.FromMinutes(3);

        /// <summary>SECRET (seed from .env): the long-lived refresh token captured at a browser login.</summary>
        public string RefreshToken { get; set; } = "";

        /// <summary>SECRET (seed from .env): the device id that login was bound to.</summary>
        public string DeviceId { get; set; } = "";

        /// <summary>The platform id the client sends on auth and auth-stream (4, verified from the client source).</summary>
        public int PlatformId { get; set; } = 4;

        /// <summary>How often the access token is refreshed. Well inside its ~30-minute upstream lifetime.</summary>
        public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromMinutes(25);

        /// <summary>The games whose Nanocosmos video ticket the broker keeps (305 Tài Xỉu, 306 Xóc Đĩa).</summary>
        public int[] VideoGameIds { get; set; } = [305, 306];

        /// <summary>How long before a video ticket's assumed expiry the broker renews it (overlap, no gap on the wire).</summary>
        public TimeSpan VideoTokenLifetime { get; set; } = TimeSpan.FromMinutes(25);

        /// <summary>
        /// The live-feed WebSocket connections the feed keeps (Tài Xỉu 305, Xóc Đĩa 306, verified WS URLs from the ACS
        /// config). A game whose <see cref="FeedGameOptions.AuthFrame"/> is not seeded is skipped — the lane can be brought
        /// up one feed at a time as each game's auth frame is captured.
        /// </summary>
        public FeedGameOptions[] FeedGames { get; set; } =
        [
            new() { GameId = 305, WsUrl = "wss://ws-taixiu-ls.azhkthg1.com/websocket", Plugin = "TaiXiuLivestreamPlugin" },
            new() { GameId = 306, WsUrl = "wss://ws-xocdia-ls.azhkthg1.com/websocket", Plugin = "ShakeDiskLivestreamPlugin" },
        ];

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(RefreshToken))
            {
                throw new InvalidOperationException($"{SectionName}:Sunwin:RefreshToken is required when {SectionName}:Enabled is true.");
            }

            if (string.IsNullOrWhiteSpace(DeviceId))
            {
                throw new InvalidOperationException($"{SectionName}:Sunwin:DeviceId is required when {SectionName}:Enabled is true.");
            }

            if (!Uri.TryCreate(AuthApiBaseUrl, UriKind.Absolute, out _))
            {
                throw new InvalidOperationException($"{SectionName}:Sunwin:AuthApiBaseUrl must be an absolute URL (was '{AuthApiBaseUrl}').");
            }

            if (RefreshInterval < TimeSpan.FromMinutes(1) || RefreshInterval > TimeSpan.FromMinutes(29))
            {
                throw new InvalidOperationException($"{SectionName}:Sunwin:RefreshInterval must be between 1 and 29 minutes (was {RefreshInterval}).");
            }

            if (VideoTokenLifetime < TimeSpan.FromMinutes(1) || VideoTokenLifetime > TimeSpan.FromMinutes(29))
            {
                throw new InvalidOperationException($"{SectionName}:Sunwin:VideoTokenLifetime must be between 1 and 29 minutes (was {VideoTokenLifetime}).");
            }

            foreach (var feed in FeedGames)
            {
                if (!Uri.TryCreate(feed.WsUrl, UriKind.Absolute, out var url) || (url.Scheme != "ws" && url.Scheme != "wss"))
                {
                    throw new InvalidOperationException($"{SectionName}:Sunwin:FeedGames game {feed.GameId}: WsUrl must be a ws:// or wss:// URL (was '{feed.WsUrl}').");
                }

                if (string.IsNullOrWhiteSpace(feed.Plugin))
                {
                    throw new InvalidOperationException($"{SectionName}:Sunwin:FeedGames game {feed.GameId}: Plugin is required.");
                }
            }
        }
    }

    /// <summary>One live-feed WebSocket connection: a game, its upstream socket and plugin, and the auth frame to replay.</summary>
    public sealed class FeedGameOptions
    {
        public int GameId { get; set; }

        public string WsUrl { get; set; } = "";

        /// <summary>The zone plugin the subscribe frame names: <c>TaiXiuLivestreamPlugin</c> or <c>ShakeDiskLivestreamPlugin</c>.</summary>
        public string Plugin { get; set; } = "";

        /// <summary>
        /// SECRET (seed from .env): the whole captured WS auth frame to replay verbatim, e.g.
        /// <c>[1,"Livestream","user","pass",{"info":...,"signature":"...","pid":4,"subi":true}]</c>. Empty → this game is
        /// skipped (its feed does not connect) until the frame is captured.
        /// </summary>
        public string AuthFrame { get; set; } = "";
    }
}
