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

    /// <summary>The Volta feeds (313, 325): each its own switch, OFF by default (docs/THIET-KE-VOLTA.md §B.5.4).</summary>
    public VoltaOptions Volta { get; set; } = new();

    /// <summary>
    /// Where this worker takes the live games' rounds from (docs/THIET-KE-NGUON-LIVE-CHUNG.md §2.2, §11): the operators themselves
    /// (<see cref="LiveMode.Upstream"/>: the feeds, the seed, the proxy, the video broker), a relay's source server
    /// (<see cref="LiveMode.Relay"/>: none of those — it never holds an operator's account, so it can never take one from the source), or
    /// nowhere (<see cref="LiveMode.Off"/>). Unset, it is what the flags say today: <see cref="Enabled"/> ⇒ Upstream, else Off (production's
    /// configuration unchanged). Set, it must agree with them, or the worker stops at its start.
    /// </summary>
    public LiveMode? Mode { get; set; }

    /// <summary>The relay's source this receiving server reads (<see cref="LiveMode.Relay"/> only).</summary>
    public RelayOptions Relay { get; set; } = new();

    /// <summary>The mode in force: <see cref="Mode"/>, else what <see cref="Enabled"/> says.</summary>
    public LiveMode EffectiveMode => Mode ?? (Enabled ? LiveMode.Upstream : LiveMode.Off);

    public void Validate()
    {
        // The two modes exclude each other (the lead's Q-R5): a mode set against the flags, a relay with any of the upstream's switches on,
        // or the relay's settings under another mode — a configuration mixed up, refused before anything runs.
        if (Mode == LiveMode.Upstream && !Enabled)
        {
            throw new InvalidOperationException($"{SectionName}:Mode is Upstream but {SectionName}:Enabled is false: the feeds would not run.");
        }

        if (Mode is LiveMode.Off or LiveMode.Relay && Enabled)
        {
            throw new InvalidOperationException(
                $"{SectionName}:Mode is {Mode} but {SectionName}:Enabled is true: the operators' feeds would run beside it. Set {SectionName}:Enabled to false.");
        }

        if (EffectiveMode == LiveMode.Relay)
        {
            if (Sunwin.Enabled)
            {
                throw new InvalidOperationException(
                    $"{SectionName}:Mode is Relay but {SectionName}:Sunwin:Enabled is true: a receiving server never opens the operators' sockets (it would mute the source's).");
            }

            if (Video.Enabled)
            {
                throw new InvalidOperationException(
                    $"{SectionName}:Mode is Relay but {SectionName}:Video:Enabled is true: a receiving server's video tickets come from its relay, not from a broker of its own.");
            }

            if (!string.IsNullOrWhiteSpace(SeedDirectory) && File.Exists(Path.Combine(SeedDirectory, LiveSeedFile.FileName)))
            {
                throw new InvalidOperationException(
                    $"{SectionName}:Mode is Relay but {Path.Combine(SeedDirectory, LiveSeedFile.FileName)} exists: a receiving server holds no operator's account. Remove the seed, or run as the source.");
            }

            Relay.Validate();
        }
        else if (Relay.IsSet)
        {
            throw new InvalidOperationException(
                $"{SectionName}:Relay:Url or {SectionName}:Relay:Key is set but {SectionName}:Mode is {EffectiveMode}: set {SectionName}:Mode to Relay (and {SectionName}:Enabled to false), or remove them.");
        }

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
        Video.Validate();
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

        /// <summary>The Sunwin games whose video ticket the broker keeps (305 Tài Xỉu, 306 Xóc Đĩa); the C5 tables' are all kept.</summary>
        public int[] VideoGameIds { get; set; } = [305, 306];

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

            foreach (var gameId in VideoGameIds)
            {
                if (gameId is not (LiveSeedFile.TaiXiuGameId or LiveSeedFile.XocDiaGameId))
                {
                    throw new InvalidOperationException($"{SectionName}:Sunwin:VideoGameIds: game {gameId} has no Sunwin player page (305, 306).");
                }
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
    /// The worker's video-ticket broker (docs/THIET-KE-LIVE.md §6.3, C3a.2): the nine games' tickets, each with the operator page it
    /// plays on. OFF until the lead turns it on. It takes the seed's access token for Sunwin (the refresh-token path is gone: the
    /// upstream answers it 400 since 05/2026); the C5 mint needs none.
    /// </summary>
    public sealed class VideoOptions
    {
        public bool Enabled { get; set; }

        /// <summary>
        /// How often the broker looks for a due ticket. A C5 ticket lives about 5 minutes and is renewed with two thirds of it gone
        /// (about 100 s left), so a pass every 15 s renews it well before the Api stops handing it out.
        /// </summary>
        public TimeSpan CheckEvery { get; set; } = TimeSpan.FromSeconds(15);

        public void Validate()
        {
            if (CheckEvery < TimeSpan.FromSeconds(5) || CheckEvery > TimeSpan.FromMinutes(1))
            {
                throw new InvalidOperationException($"{SectionName}:Video:CheckEvery must be between 5 seconds and 1 minute (was {CheckEvery}).");
            }
        }
    }

    /// <summary>
    /// The Volta lane's feeds (docs/THIET-KE-VOLTA.md §B.5.4): the provider's push sockets for Volta 313 (<c>Live:Volta:Classic:Enabled</c>)
    /// and Volta S 325 (<c>Live:Volta:Balance:Enabled</c>), each OFF by default and only under <c>Live:Enabled</c>. Unlike Sunwin's, a second
    /// holder of the account's Volta sockets mutes nobody (game-live's read-only capture of 2026-11-18, both ways), so the live monitor keeps
    /// its own beside the worker's.
    /// </summary>
    public sealed class VoltaOptions
    {
        public FeedSwitch Classic { get; set; } = new();

        public FeedSwitch Balance { get; set; } = new();

        /// <summary>Whether either feed runs.</summary>
        public bool Any => Classic.Enabled || Balance.Enabled;
    }

    /// <summary>One feed's switch.</summary>
    public sealed class FeedSwitch
    {
        public bool Enabled { get; set; }
    }
}

/// <summary>Where a worker takes the live games' rounds from (<see cref="LiveOptions.Mode"/>).</summary>
public enum LiveMode
{
    /// <summary>Nowhere: no feed, no relay.</summary>
    Off,

    /// <summary>The operators themselves: the feeds, the seed, the proxy, the video broker (the relay's source, and every server of today).</summary>
    Upstream,

    /// <summary>A relay's source server: a receiving server (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11).</summary>
    Relay,
}

/// <summary>
/// The relay's source a receiving server reads (<c>Live:Relay</c>): its endpoint's address and this server's key, both from the server's own
/// .env (<c>LIVE_RELAY_URL</c>, <c>LIVE_RELAY_KEY</c>) — never the repository, never a log.
/// </summary>
public sealed class RelayOptions
{
    /// <summary>The source's origin, e.g. <c>https://varder4.online</c>: the endpoint is its <c>/gw/live-relay/v1/changes</c>.</summary>
    public string Url { get; set; } = "";

    /// <summary>This server's key, given once by the source's <c>live-relay-key add</c>.</summary>
    public string Key { get; set; } = "";

    /// <summary>Whether either is set.</summary>
    public bool IsSet => !string.IsNullOrWhiteSpace(Url) || !string.IsNullOrWhiteSpace(Key);

    public void Validate()
    {
        // https only (the key rides each call), but for the machine's own address (a test, a source on the same host).
        if (!Uri.TryCreate(Url, UriKind.Absolute, out var url)
            || !(url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback))
            || !string.IsNullOrEmpty(url.Query) || !string.IsNullOrEmpty(url.Fragment) || !string.IsNullOrEmpty(url.UserInfo))
        {
            throw new InvalidOperationException(
                $"{LiveOptions.SectionName}:Relay:Url must be the source's https origin, with no query (was '{Url}').");
        }

        if (string.IsNullOrWhiteSpace(Key) || Key.Length > 64)
        {
            throw new InvalidOperationException($"{LiveOptions.SectionName}:Relay:Key must be the key the source gave this server (live-relay-key add).");
        }
    }
}
