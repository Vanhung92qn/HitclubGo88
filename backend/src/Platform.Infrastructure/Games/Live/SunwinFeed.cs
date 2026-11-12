using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// The Sunwin live feed (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3, Pha B): one <see cref="SunwinFeedClient"/> connection per
/// seeded game (Tài Xỉu 305, Xóc Đĩa 306), each keeping the round mirror current for the game host to settle against. ONE
/// process runs it, the worker. OFF unless <see cref="LiveOptions.Enabled"/>; a game whose auth frame is not seeded is
/// skipped, so the lane can be brought up one feed at a time.
/// </summary>
public sealed partial class SunwinFeed(
    IOptions<LiveOptions> options, SunwinFeedClient client, ILogger<SunwinFeed> logger) : BackgroundService
{
    private readonly LiveOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            Log.Disabled(logger);
            return;
        }

        var sunwin = _options.Sunwin;
        var seeded = new List<LiveOptions.FeedGameOptions>();
        foreach (var game in sunwin.FeedGames)
        {
            if (string.IsNullOrWhiteSpace(game.AuthFrame))
            {
                Log.Skipped(logger, game.GameId);
                continue;
            }

            seeded.Add(game);
        }

        if (seeded.Count == 0)
        {
            Log.NoneSeeded(logger);
            return;
        }

        // The worker's seed is fixed (its .env-seeded options): one generation, never changes.
        var source = new StaticFeedSeedSource(seeded.ToDictionary(game => game.GameId, game => new FeedSeed(game.AuthFrame, game.WsUrl, 0)));
        var feeds = seeded.Select(game => client.RunAsync(game, source, stoppingToken));
        await Task.WhenAll(feeds).ConfigureAwait(false);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Sunwin feed: disabled (Live:Enabled is false)")]
        public static partial void Disabled(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Sunwin feed: game {GameId} skipped (no auth frame seeded yet)")]
        public static partial void Skipped(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sunwin feed: no game has an auth frame seeded; nothing to feed")]
        public static partial void NoneSeeded(ILogger logger);
    }
}
