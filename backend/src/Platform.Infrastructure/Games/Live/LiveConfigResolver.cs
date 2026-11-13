using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// The upstream's own config, as a brand picks it up (docs/NHIEM-VU-GAME-LIVESTREAM.md §6, "smart" domain resilience).
/// The web domain (<c>web.sunwin.airforce</c>) dies or gets DNS-blocked every few days and the operator moves to a new one;
/// they publish the new one in a config file on GitHub (<c>web_domains[brand]</c>), which the client reads. We read the same
/// file, so when the domain changes the whole system follows WITHOUT a code change or restart — the video token's Origin, the
/// iframe player base and the player paths all come from here.
/// </summary>
public sealed partial class LiveConfigResolver(IHttpClientFactory clients, ILogger<LiveConfigResolver> logger)
{
    /// <summary>The named HttpClient (<see cref="LiveServiceCollectionExtensions"/>): a short timeout, a browser-ish UA.</summary>
    public const string ClientName = "live-config";

    private volatile LiveConfig _current = LiveConfig.Default;

    // Written after _current (both volatile): whoever reads it true reads the config it was set with.
    private volatile bool _resolved;

    /// <summary>The newest resolved config. Starts at <see cref="LiveConfig.Default"/> until the first refresh succeeds.</summary>
    public LiveConfig Current => _current;

    /// <summary>
    /// Whether <see cref="Current"/> is the operator's own config — read at least once, or forced by <see cref="Seed"/>. Until then it is
    /// the <see cref="LiveConfig.Default"/> written in the code, whose web domain the operator may have left long ago (live-core-5: the
    /// video broker waits for it, so a restart does not mint every ticket on a dead domain).
    /// </summary>
    public bool HasResolved => _resolved;

    /// <summary>Forces the current config. For a one-shot tool that tests a specific domain without the background refresh.</summary>
    public void Seed(LiveConfig config)
    {
        _current = config;
        _resolved = true;
    }

    /// <summary>
    /// Fetches the config and updates <see cref="Current"/> with the brand's live web domain and the live games' player
    /// paths. Returns whether it changed anything. A failed fetch keeps the last good config (said and logged) — a dead
    /// config source must never blank out a working domain.
    /// </summary>
    public async Task<bool> RefreshAsync(string configUrl, string brand, CancellationToken cancellationToken)
    {
        SwebConfig? config;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, configUrl);
            using var response = await clients.CreateClient(ClientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                Log.Failed(logger, (int)response.StatusCode);
                return false;
            }

            config = await response.Content.ReadFromJsonAsync<SwebConfig>(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.Error(logger, ex);
            return false;
        }

        var webBase = config?.WebDomains?.GetValueOrDefault(brand);
        if (string.IsNullOrWhiteSpace(webBase) || !Uri.TryCreate(webBase, UriKind.Absolute, out var webUri))
        {
            Log.NoDomain(logger, brand);
            return false;
        }

        var next = new LiveConfig(
            WebOrigin: webUri.GetLeftPart(UriPartial.Authority),
            WebBase: webBase.TrimEnd('/'),
            TaiXiuPlayerPath: Trim(config!.TaiXiuVideoUrl) ?? LiveConfig.Default.TaiXiuPlayerPath,
            XocDiaPlayerPath: Trim(config.XocDiaVideoUrl) ?? LiveConfig.Default.XocDiaPlayerPath)
        {
            Stream = PathsOf(config.StreamUrls is { } stream ? stream.GetValueOrDefault("stream") : config.TopLevel),
            JStream = PathsOf(config.StreamUrls is { } jstream ? jstream.GetValueOrDefault("j_stream") : config.TopLevel),
        };

        var changed = next != _current;
        _current = next;
        _resolved = true;
        if (changed)
        {
            Log.Changed(logger, next.WebOrigin);
        }

        return changed;
    }

    private static string? Trim(string? path) => string.IsNullOrWhiteSpace(path) ? null : path.TrimStart('/');

    /// <summary>
    /// The four pages of one provider as the client picks them (GameConfigManager.ts:494-524): the config's
    /// <c>streamUrls[stream|j_stream]</c> when it has a <c>streamUrls</c>, its top level when not, and for each key it lacks the
    /// client's own default (the Nanocosmos page, whatever the provider). A path that is not a plain relative path (a query, a
    /// scheme, a <c>..</c>) is taken as missing: the page is built under the operator's web base and must stay there.
    /// </summary>
    private static LivePlayerPaths PathsOf(SwebStreamUrls? urls) => new(
        TaiXiu: PagePath(urls?.TaiXiu) ?? LivePlayerPaths.ClientDefault.TaiXiu,
        TaiXiuNoSound: PagePath(urls?.TaiXiuNoSound) ?? LivePlayerPaths.ClientDefault.TaiXiuNoSound,
        XocDia: PagePath(urls?.XocDia) ?? LivePlayerPaths.ClientDefault.XocDia,
        XocDiaNoSound: PagePath(urls?.XocDiaNoSound) ?? LivePlayerPaths.ClientDefault.XocDiaNoSound);

    private static string? PagePath(string? path) =>
        Trim(path) is { } trimmed && LivePlayerPaths.IsPagePath(trimmed) ? trimmed : null;

    private sealed record SwebConfig(
        [property: JsonPropertyName("web_domains")] Dictionary<string, string>? WebDomains,
        [property: JsonPropertyName("tx_livestream_video_url")] string? TaiXiuVideoUrl,
        [property: JsonPropertyName("tx_livestream_video_url_nosound")] string? TaiXiuNoSoundVideoUrl,
        [property: JsonPropertyName("xd_livestream_video_url")] string? XocDiaVideoUrl,
        [property: JsonPropertyName("xd_livestream_video_url_nosound")] string? XocDiaNoSoundVideoUrl,
        [property: JsonPropertyName("streamUrls")] Dictionary<string, SwebStreamUrls?>? StreamUrls)
    {
        /// <summary>The top level's four keys: where the client looks when the config has no <c>streamUrls</c>.</summary>
        public SwebStreamUrls TopLevel => new(TaiXiuVideoUrl, TaiXiuNoSoundVideoUrl, XocDiaVideoUrl, XocDiaNoSoundVideoUrl);
    }

    private sealed record SwebStreamUrls(
        [property: JsonPropertyName("tx_livestream_video_url")] string? TaiXiu,
        [property: JsonPropertyName("tx_livestream_video_url_nosound")] string? TaiXiuNoSound,
        [property: JsonPropertyName("xd_livestream_video_url")] string? XocDia,
        [property: JsonPropertyName("xd_livestream_video_url_nosound")] string? XocDiaNoSound);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Live config: the web domain is now {Origin}")]
        public static partial void Changed(ILogger logger, string origin);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live config: fetch returned HTTP {Status}; keeping the last good config")]
        public static partial void Failed(ILogger logger, int status);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live config: could not fetch; keeping the last good config")]
        public static partial void Error(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live config: no web domain for brand {Brand}; keeping the last good config")]
        public static partial void NoDomain(ILogger logger, string brand);
    }
}

/// <summary>
/// The live web domain the lane uses right now, and the live games' player page paths under it. <see cref="TaiXiuPlayerPath"/> and
/// <see cref="XocDiaPlayerPath"/> are the config's top-level keys (the live monitor's iframe); <see cref="Stream"/> and
/// <see cref="JStream"/> are the pages as the client itself picks them, the ones the video tickets are handed out with (C3a.2).
/// </summary>
public sealed record LiveConfig(string WebOrigin, string WebBase, string TaiXiuPlayerPath, string XocDiaPlayerPath)
{
    /// <summary>Tài Xỉu's and Xóc Đĩa's pages for a Nanocosmos ticket (the config's <c>streamUrls.stream</c>).</summary>
    public LivePlayerPaths Stream { get; init; } = LivePlayerPaths.ClientDefault;

    /// <summary>Their pages for a JStream ticket (the config's <c>streamUrls.j_stream</c>), the Dolby Millicast fallback.</summary>
    public LivePlayerPaths JStream { get; init; } = LivePlayerPaths.JStreamAtWriting;

    /// <summary>
    /// The operator's absolute player page (no query) for a Tài Xỉu or Xóc Đĩa ticket of a provider, with sound or without; null
    /// for any other game. A ticket the auth-stream says is <c>JStream</c> plays on the JStream pages, as the client reads it
    /// (TaiXiuLiveStreamController.ts:1008-1010).
    /// </summary>
    public string? SunwinPageOf(int gameId, string provider, bool sound)
    {
        var paths = provider == "JStream" ? JStream : Stream;
        var path = (gameId, sound) switch
        {
            (305, true) => paths.TaiXiu,
            (305, false) => paths.TaiXiuNoSound,
            (306, true) => paths.XocDia,
            (306, false) => paths.XocDiaNoSound,
            _ => null,
        };
        return path is null ? null : $"{WebBase}/{path}";
    }

    /// <summary>A C5 table's absolute player page (no query) on the current web domain: its ticket is minted for that domain.</summary>
    public string C5PageOf(C5.C5GameOptions game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return $"{WebBase}/{game.VideoPage.TrimStart('/')}";
    }

    /// <summary>The values at the time of writing (the fallback until the first config fetch, and if every fetch fails).</summary>
    public static LiveConfig Default { get; } = new(
        "https://web.sunwin.airforce",
        "https://web.sunwin.airforce",
        "internal/livestream_page/taixiulive_withautoplay_213_017d.html",
        "internal/livestream_page/xocdialive_withautoplay_213_017d.html");

    /// <summary>This config with a given web domain (and the default player paths): for a tool that pins one origin.</summary>
    public static LiveConfig FromOrigin(string webOrigin)
    {
        var trimmed = webOrigin.TrimEnd('/');
        return Default with { WebOrigin = trimmed, WebBase = trimmed };
    }

    /// <summary>The full upstream player URL for a game (the iframe src), with the stream name and token.</summary>
    public string? PlayerUrl(int gameId, string streamName, string jwtoken)
    {
        var path = gameId switch { 305 => TaiXiuPlayerPath, 306 => XocDiaPlayerPath, _ => null };
        return path is null ? null : $"{WebBase}/{path}?stream-name={Uri.EscapeDataString(streamName)}&jwtoken={Uri.EscapeDataString(jwtoken)}";
    }

    /// <summary>The web domain's bare host (e.g. <c>web.sunwin.report</c>) — the <c>site</c> a C5 video token is minted for.</summary>
    public string WebHost => Uri.TryCreate(WebOrigin, UriKind.Absolute, out var u) ? u.Host : WebOrigin;

    /// <summary>
    /// The "Thông Báo Chính Chủ" phising-notice player URL (gid 331): a JStream dealer page, exactly as the client builds it
    /// (GameConfigManager.getIdolVideoURL with the phising page) — stream name, stream account id, token, muted and dealer
    /// name. The page is served from the current web domain, so it follows a domain rotation like the others (§6).
    /// </summary>
    public string PhisingPlayerUrl(string streamName, string? streamAccountId, string jwtoken) =>
        $"{WebBase}/internal/livestream_page/phising_livestream_jstream_07w.html" +
        $"?stream-name={Uri.EscapeDataString(streamName)}" +
        $"&streamAccountId={Uri.EscapeDataString(streamAccountId ?? "")}" +
        $"&jwtoken={Uri.EscapeDataString(jwtoken)}&muted=0&platform=browser&hasDealerName=true";
}

/// <summary>
/// Tài Xỉu's and Xóc Đĩa's player pages of one provider, relative to the operator's web base, with sound and without (the no-sound
/// page plays the second table of the dual mode: TaiXiuLiveStreamController.ts:957-975).
/// </summary>
public sealed record LivePlayerPaths(string TaiXiu, string TaiXiuNoSound, string XocDia, string XocDiaNoSound)
{
    /// <summary>The client's own defaults, used for a key the config lacks (GameConfigManager.ts:498, 505, 512, 521).</summary>
    public static LivePlayerPaths ClientDefault { get; } = new(
        "internal/livestream_page/taixiulive_withautoplay_213_017d.html",
        "internal/livestream_page/taixiulive_nosound_213_017d.html",
        "internal/livestream_page/xocdialive_withautoplay_213_017d.html",
        "internal/livestream_page/xocdialive_nosound_213_017d.html");

    /// <summary>The JStream pages of the operator's config at the time of writing (13/11), until the first fetch.</summary>
    public static LivePlayerPaths JStreamAtWriting { get; } = new(
        "internal/livestream_page/txlive_withautoplay_jstream_01w.html",
        "internal/livestream_page/txlive_nosound_jstream_01w.html",
        "internal/livestream_page/xdlive_withautoplay_jstream_01w.html",
        "internal/livestream_page/xdlive_nosound_jstream_01w.html");

    /// <summary>
    /// A plain relative page path: letters, digits, <c>. _ - /</c>, no <c>..</c>, no leading slash. Nothing that could leave the
    /// web base (a scheme, <c>//</c>) or carry a query of its own (V387 holds the stored page to the same shape).
    /// </summary>
    public static bool IsPagePath(string path) =>
        path.Length is > 0 and <= 300
        && !path.StartsWith('/')
        && !path.Contains("..", StringComparison.Ordinal)
        && !path.Contains("//", StringComparison.Ordinal)
        && path.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '/');
}
