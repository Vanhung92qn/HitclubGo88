namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// Configuration section <c>Live</c> (docs/THIET-KE-LIVE.md §4). Nothing here is a secret any more: the account, its tokens and
/// the WS auth frame live only in the relogin's <c>seed.json</c> under <see cref="SeedDirectory"/> (the live monitor's, mounted
/// read-only — the owner's Q1 = A), never in the repo, the .env or the database (CLAUDE.md §1). Everything is OFF unless
/// <see cref="Enabled"/>.
/// </summary>
public sealed class LiveOptions
{
    public const string SectionName = "Live";

    /// <summary>The worker's live feeds run only when this is set. Off by default: no seed, nothing to keep.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// The directory holding the relogin's <c>seed.json</c> (<see cref="LiveSeedFile"/>), e.g. the read-only mount
    /// <c>/live-seed</c>. Required when <see cref="Enabled"/>.
    /// </summary>
    public string SeedDirectory { get; set; } = "";

    /// <summary>
    /// Optional outbound proxy for ALL of the lane's upstream traffic (<see cref="SunwinProxy"/>): the upstream allows a VN
    /// address only, so on the VPS it is the <c>live-gost</c> relay on the docker network (<c>socks5://live-gost:1080</c>, no
    /// credentials). Empty → the host's own IP is used.
    /// </summary>
    public string ProxyUrl { get; set; } = "";

    public SunwinOptions Sunwin { get; set; } = new();

    public VideoOptions Video { get; set; } = new();

    public void Validate()
    {
        if (!Enabled)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(SeedDirectory))
        {
            throw new InvalidOperationException(
                $"{SectionName}:SeedDirectory is required when {SectionName}:Enabled is true: the feeds read the relogin's seed.json there.");
        }

        Sunwin.Validate();
    }

    /// <summary>The Sunwin side of the lane (Tài Xỉu Live 305, Xóc Đĩa Live 306, and the operator config the lane follows).</summary>
    public sealed class SunwinOptions
    {
        /// <summary>
        /// Whether this host runs the Sunwin feeds (305, 306). OFF by default, and on only in ONE process: the upstream's
        /// Livestream zone feeds only the NEWEST socket of a token and leaves the older ones open but silent (prod, 2026-11-12:
        /// the worker's sockets muted the live monitor's). The owner's choice A (docs/THIET-KE-LIVE.md §4.7): the worker holds
        /// them once the monitor reads its 305/306 tiles from <c>game.live_round</c>; until then the worker runs the C5 feeds
        /// alone. The video broker is not a feed: it is not under this switch.
        /// </summary>
        public bool Enabled { get; set; }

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

        /// <summary>The platform id the client sends on auth and auth-stream (4, verified from the client source).</summary>
        public int PlatformId { get; set; } = 4;

        /// <summary>The games whose Nanocosmos video ticket the broker keeps (305 Tài Xỉu, 306 Xóc Đĩa).</summary>
        public int[] VideoGameIds { get; set; } = [305, 306];

        /// <summary>How long a video ticket is treated as good before it is renewed (overlap, no gap on the wire).</summary>
        public TimeSpan VideoTokenLifetime { get; set; } = TimeSpan.FromMinutes(25);

        /// <summary>
        /// The live-feed WebSocket connections the feed keeps: Tài Xỉu (305) and Xóc Đĩa (306), each by its zone plugin. Their
        /// socket URLs and the auth frame come from the seed (<see cref="LiveSeedFile"/>), not from here.
        /// </summary>
        public FeedGameOptions[] FeedGames { get; set; } =
        [
            new() { GameId = 305, Plugin = "TaiXiuLivestreamPlugin" },
            new() { GameId = 306, Plugin = "ShakeDiskLivestreamPlugin" },
        ];

        public void Validate()
        {
            if (!Uri.TryCreate(AuthApiBaseUrl, UriKind.Absolute, out _))
            {
                throw new InvalidOperationException($"{SectionName}:Sunwin:AuthApiBaseUrl must be an absolute URL (was '{AuthApiBaseUrl}').");
            }

            if (VideoTokenLifetime < TimeSpan.FromMinutes(1) || VideoTokenLifetime > TimeSpan.FromMinutes(29))
            {
                throw new InvalidOperationException($"{SectionName}:Sunwin:VideoTokenLifetime must be between 1 and 29 minutes (was {VideoTokenLifetime}).");
            }

            foreach (var feed in FeedGames)
            {
                if (feed.GameId is not (LiveSeedFile.TaiXiuGameId or LiveSeedFile.XocDiaGameId))
                {
                    throw new InvalidOperationException($"{SectionName}:Sunwin:FeedGames: game {feed.GameId} is not one the seed drives (305, 306).");
                }

                if (string.IsNullOrWhiteSpace(feed.Plugin))
                {
                    throw new InvalidOperationException($"{SectionName}:Sunwin:FeedGames game {feed.GameId}: Plugin is required.");
                }
            }
        }
    }

    /// <summary>One live-feed WebSocket connection: a game and the zone plugin its subscribe names.</summary>
    public sealed class FeedGameOptions
    {
        public int GameId { get; set; }

        /// <summary>The zone plugin the subscribe frame names: <c>TaiXiuLivestreamPlugin</c> or <c>ShakeDiskLivestreamPlugin</c>.</summary>
        public string Plugin { get; set; } = "";
    }

    /// <summary>
    /// The worker's video-ticket broker (docs/THIET-KE-LIVE.md §6.3): OFF until C3a has proven on our own domain that the tickets
    /// play there. It takes the seed's access token (the refresh-token path is gone: the upstream answers it 400 since 05/2026).
    /// </summary>
    public sealed class VideoOptions
    {
        public bool Enabled { get; set; }
    }
}
