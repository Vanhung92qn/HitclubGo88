using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// Keeps the live games' video tickets fresh (docs/THIET-KE-LIVE.md §6.3): every
/// <see cref="LiveOptions.SunwinOptions.VideoTokenLifetime"/> it asks auth-stream for each configured game's ticket with the
/// account's CURRENT access token — the one the relogin keeps in the seed (<see cref="IAccessTokenSource"/>; the old refresh-token
/// path is gone, the upstream answers it 400 since 05/2026) — and writes it to the vault for the game host to hand out. ONE process
/// runs it, the worker. Zero bandwidth on the VPS: each call is a few hundred bytes; the player loads the video straight from the
/// CDN. No money moves here, so a failed pass is logged and made again at the next tick. OFF unless <see cref="LiveOptions.Enabled"/>
/// and <see cref="LiveOptions.VideoOptions.Enabled"/> (C3a turns it on once the tickets are proven to play on our own domain).
/// </summary>
public sealed partial class LiveTokenBroker(
    IOptions<LiveOptions> options,
    LiveTokenVault vault,
    SunwinAuthClient sunwin,
    IAccessTokenSource tokens,
    TimeProvider time,
    ILogger<LiveTokenBroker> logger) : BackgroundService
{
    private readonly LiveOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled || !_options.Video.Enabled)
        {
            Log.Disabled(logger);
            return;
        }

        using var timer = new PeriodicTimer(_options.Sunwin.VideoTokenLifetime, time);
        do
        {
            try
            {
                await KeepAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // A ticket good for ~30 minutes survives a failed pass: reported, made again at the next tick.
                Log.KeepFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    /// <summary>One pass: each configured game's video ticket, obtained with the seed's access token and stored.</summary>
    public async Task KeepAsync(CancellationToken cancellationToken)
    {
        var sunwinOptions = _options.Sunwin;
        var accessToken = tokens.AccessToken;
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            Log.NoAccessToken(logger);
            return;
        }

        var kept = 0;
        foreach (var gameId in sunwinOptions.VideoGameIds)
        {
            // One game's failure does not stop the others: its video simply keeps the ticket it had until the next tick.
            try
            {
                var ticket = await sunwin.AuthStreamAsync(accessToken, gameId, sunwinOptions.PlatformId, cancellationToken).ConfigureAwait(false);
                var obtainedAt = time.GetUtcNow();
                await vault.WriteVideoTokenAsync(
                    new LiveVideoToken(gameId, ticket.Provider, ticket.StreamName, ticket.Token, obtainedAt, obtainedAt + sunwinOptions.VideoTokenLifetime),
                    cancellationToken).ConfigureAwait(false);
                kept++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Log.VideoFailed(logger, gameId, ex);
            }
        }

        Log.Kept(logger, kept, sunwinOptions.VideoGameIds.Length);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Live video broker: disabled (Live:Enabled and Live:Video:Enabled are not both true); no ticket is kept")]
        public static partial void Disabled(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live video broker: the seed has no access token yet; no ticket this pass")]
        public static partial void NoAccessToken(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live video broker: kept {Kept} of {Total} video ticket(s) fresh")]
        public static partial void Kept(ILogger logger, int kept, int total);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live video broker: could not keep game {GameId}'s video ticket; keeping the old one until the next tick")]
        public static partial void VideoFailed(ILogger logger, int gameId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live video broker: a pass failed; trying again at the next tick")]
        public static partial void KeepFailed(ILogger logger, Exception exception);
    }
}
