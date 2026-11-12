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

    /// <summary>The newest resolved config. Starts at <see cref="LiveConfig.Default"/> until the first refresh succeeds.</summary>
    public LiveConfig Current => _current;

    /// <summary>Forces the current config. For a one-shot tool that tests a specific domain without the background refresh.</summary>
    public void Seed(LiveConfig config) => _current = config;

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
            XocDiaPlayerPath: Trim(config.XocDiaVideoUrl) ?? LiveConfig.Default.XocDiaPlayerPath);

        var changed = next != _current;
        _current = next;
        if (changed)
        {
            Log.Changed(logger, next.WebOrigin);
        }

        return changed;
    }

    private static string? Trim(string? path) => string.IsNullOrWhiteSpace(path) ? null : path.TrimStart('/');

    private sealed record SwebConfig(
        [property: JsonPropertyName("web_domains")] Dictionary<string, string>? WebDomains,
        [property: JsonPropertyName("tx_livestream_video_url")] string? TaiXiuVideoUrl,
        [property: JsonPropertyName("xd_livestream_video_url")] string? XocDiaVideoUrl);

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

/// <summary>The live web domain the lane uses right now, and the live games' player page paths under it.</summary>
public sealed record LiveConfig(string WebOrigin, string WebBase, string TaiXiuPlayerPath, string XocDiaPlayerPath)
{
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

    /// <summary>The web domain's bare host (e.g. <c>web.sunwin.airforce</c>) — the <c>site</c> a C5 video token is minted for.</summary>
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
