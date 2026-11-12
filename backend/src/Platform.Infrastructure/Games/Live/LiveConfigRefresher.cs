using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Games.Live;

/// <summary>Where the resolver reads the live web domain from, and how often it re-reads it.</summary>
public sealed record LiveConfigSource(string Url, string Brand, TimeSpan Interval)
{
    /// <summary>
    /// The operator-maintained config the client itself reads (docs/NHIEM-VU-GAME-LIVESTREAM.md §6). The repository was renamed
    /// from <c>dev-yon</c> (GitHub still redirects the old name; both served the same file, same SHA-256, on 2026-11-12).
    /// </summary>
    public const string DefaultUrl = "https://raw.githubusercontent.com/code-ngay-code-dem/web_s_config/refs/heads/main/swebv363.json";

    /// <summary>The brand whose web domain the lane follows — the key into the config's <c>web_domains</c> map.</summary>
    public const string DefaultBrand = "sun.win";

    /// <summary>The values at the time of writing: poll the config every 3 minutes (the domain rotates every few days).</summary>
    public static LiveConfigSource Default { get; } = new(DefaultUrl, DefaultBrand, TimeSpan.FromMinutes(3));
}

/// <summary>
/// Keeps <see cref="LiveConfigResolver.Current"/> fresh (docs/NHIEM-VU-GAME-LIVESTREAM.md §6): one read at startup, then
/// every few minutes. This is the "smart" part — when the upstream rotates its web domain (every few days, or when an ISP
/// blocks it) the operator publishes the new one in the config file, and within one interval the feed's Origin, the
/// auth-stream Origin and the iframe player base all follow it, with no code change and no restart.
/// </summary>
public sealed partial class LiveConfigRefresher(
    LiveConfigResolver resolver, LiveConfigSource source, ILogger<LiveConfigRefresher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Log.Starting(logger, source.Url, source.Brand, source.Interval);
        await resolver.RefreshAsync(source.Url, source.Brand, stoppingToken).ConfigureAwait(false);

        using var timer = new PeriodicTimer(source.Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await resolver.RefreshAsync(source.Url, source.Brand, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping with the host; nothing to do.
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Live config: watching {Url} (brand {Brand}) every {Interval}")]
        public static partial void Starting(ILogger logger, string url, string brand, TimeSpan interval);
    }
}
