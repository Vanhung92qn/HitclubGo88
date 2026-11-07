using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// Keeps the Live lane's tokens fresh (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.2, Pha A). Every
/// <see cref="LiveOptions.SunwinOptions.RefreshInterval"/> — well inside the ~30-minute upstream lifetime — it renews the
/// Sunwin account's access token and each configured game's video ticket, and writes them to the vault for the feed and the
/// game host to read. ONE process runs it, the worker (<see cref="LiveServiceCollectionExtensions.AddLiveTokenBroker"/>).
/// <para>
/// Zero bandwidth on the VPS: each call is a few hundred bytes; the video itself the player loads straight from the CDN. No
/// money moves here, so a failed pass is logged and made again at the next tick — a token good for ~30 minutes outlives many
/// failed passes. The broker does nothing unless <see cref="LiveOptions.Enabled"/> (a host with no seed stays quiet).
/// </para>
/// </summary>
public sealed partial class LiveTokenBroker(
    IOptions<LiveOptions> options,
    LiveTokenVault vault,
    SunwinAuthClient sunwin,
    TimeProvider time,
    ILogger<LiveTokenBroker> logger) : BackgroundService
{
    private const string SunwinKey = "sunwin";

    private readonly LiveOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            Log.Disabled(logger);
            return;
        }

        using var timer = new PeriodicTimer(_options.Sunwin.RefreshInterval, time);
        do
        {
            try
            {
                await KeepAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // A token good for ~30 minutes survives a failed pass: reported, made again at the next tick.
                Log.KeepFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    /// <summary>
    /// One pass: refresh the Sunwin access token (using the refresh token in the vault if it was rotated, else the seed from
    /// configuration), store it, then obtain and store each configured game's video ticket with it.
    /// </summary>
    public async Task KeepAsync(CancellationToken cancellationToken)
    {
        var sunwinOptions = _options.Sunwin;

        var stored = await vault.ReadAccessTokenAsync(SunwinKey, cancellationToken).ConfigureAwait(false);
        var refreshToken = stored?.RefreshToken ?? sunwinOptions.RefreshToken;

        var refreshed = await sunwin.RefreshAccessTokenAsync(
            refreshToken, sunwinOptions.DeviceId, sunwinOptions.PlatformId, cancellationToken).ConfigureAwait(false);

        var now = time.GetUtcNow();
        await vault.WriteAccessTokenAsync(
            SunwinKey, refreshed.AccessToken, refreshed.RotatedRefreshToken, now, cancellationToken).ConfigureAwait(false);
        Log.AccessRefreshed(logger, SunwinKey, refreshed.RotatedRefreshToken is not null);

        var kept = 0;
        foreach (var gameId in sunwinOptions.VideoGameIds)
        {
            // One game's failure does not stop the others: its video simply keeps the ticket it had until the next tick.
            try
            {
                var ticket = await sunwin.AuthStreamAsync(
                    refreshed.AccessToken, gameId, sunwinOptions.PlatformId, cancellationToken).ConfigureAwait(false);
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
        [LoggerMessage(Level = LogLevel.Information, Message = "Live token broker: disabled (Live:Enabled is false); no token is kept")]
        public static partial void Disabled(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live token broker: refreshed the {Key} access token (refresh token rotated: {Rotated})")]
        public static partial void AccessRefreshed(ILogger logger, string key, bool rotated);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live token broker: kept {Kept} of {Total} video ticket(s) fresh")]
        public static partial void Kept(ILogger logger, int kept, int total);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live token broker: could not keep game {GameId}'s video ticket; keeping the old one until the next tick")]
        public static partial void VideoFailed(ILogger logger, int gameId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live token broker: a pass failed; trying again at the next tick")]
        public static partial void KeepFailed(ILogger logger, Exception exception);
    }
}
